// A team's Fixtures tab (S10 D19, D23, T6c1): its published fixtures by day, from today or all, with what changed and the public
// note; read at the team with fixture.read, which a team manager holds there.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { tenantCapabilities } from "@/test/capabilities";
import { kestrels, nomads } from "@/test/competitions";
import { fixtureTeam, schedule } from "@/test/fixtures";
import { fakeApi, problem, renderWithQuery, type Answer, type RecordedRequest } from "@/test/render";
import { ringball } from "@/test/sport-definitions";
import { created, team, teamAnswers } from "@/test/teams";
import { listPage } from "@/test/venues";
import TenantWorkspaceLayout from "../../layout";
import TeamLayout from "./layout";
import TeamPage from "./page";
import { changeWords, plannedTime, type TeamFixture } from "./team-fixtures-data";

const navigation = vi.hoisted(() => ({ teamId: "", search: "tab=fixtures" }));
vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: navigation.teamId }),
  usePathname: () => `/t/kmsa/teams/${navigation.teamId}`,
  useSearchParams: () => new URLSearchParams(navigation.search),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const shown = team({ id: kestrels.team.id, name: kestrels.team.name });
const teamPath = `/api/admin/v1/teams/${shown.id}`;
const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read", "team.read"];

const teamFixture = (overrides: Partial<TeamFixture> = {}): TeamFixture => ({
  id: "0199a3f0-0000-7000-8000-000000000c01",
  competition: { id: "0199a3f0-0000-7000-8000-000000000a01", name: "Metro Sevens Series", shortName: null },
  edition: { id: "0199a3f0-0000-7000-8000-000000000a02", label: "2027" },
  stageCode: "TABLE",
  roundCode: "ROUND_1",
  home: { kind: "ENTRANT", team: fixtureTeam(kestrels), sourcePairingCode: null },
  away: { kind: "ENTRANT", team: fixtureTeam(nomads), sourcePairingCode: null },
  localDate: "2027-02-06",
  timeZone: "Africa/Kampala",
  schedule: { ...schedule("2027-02-06", "15:00"), plannedEndAt: "2027-02-06T13:55:00Z" },
  venue: { id: "0199a3f0-0000-7000-8000-000000000e01", name: "Bukoto Community Stadium", shortName: null, city: "Kampala", status: "ACTIVE" },
  status: "NOT_STARTED",
  rescheduled: false,
  previousStartsAt: null,
  publicNote: null,
  ...overrides,
});
const postponed = teamFixture({
  id: "0199a3f0-0000-7000-8000-000000000c02",
  localDate: "2027-02-13",
  home: { kind: "WINNER_OF", team: null, sourcePairingCode: "SEMI_FINALS_1" },
  schedule: null,
  venue: null,
  status: "POSTPONED",
  previousStartsAt: "2027-02-13T12:00:00Z",
  publicNote: "New date soon.",
});

function render(fixtures: Answer | ((request: RecordedRequest) => Answer), atTeam = ["fixture.read"]) {
  navigation.teamId = shown.id;
  const requests = fakeApi({
    ...teamAnswers(everyMember),
    "GET /api/admin/v1/me/capabilities": ({ search }) => {
      const scoped = new URLSearchParams(search).get("scopeId") === shown.id;
      return {
        status: 200,
        body: tenantCapabilities([...everyMember, ...(scoped ? atTeam : [])], { scope: scoped ? { type: "TEAM", id: shown.id } : null }),
      };
    },
    [`GET ${teamPath}`]: { status: 200, body: shown },
    [`GET ${teamPath}/status-changes`]: { status: 200, body: { items: [created] } },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    [`GET ${teamPath}/fixtures`]: fixtures,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <TeamLayout>
        <TeamPage />
      </TeamLayout>
    </TenantWorkspaceLayout>,
  );
  return () =>
    requests.filter((request) => request.path === `${teamPath}/fixtures`).map((request) => new URLSearchParams(request.search));
}

afterEach(() => {
  navigation.search = "tab=fixtures";
  cleanup();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe("a team's Fixtures", () => {
  it("lists them by day, with what changed and the public note", async () => {
    render(listPage([teamFixture(), postponed]));
    const first = (await screen.findByRole("heading", { level: 4, name: "Sat, 6 Feb 2027" })).closest("section")!;
    expect(within(first).getByRole("listitem").textContent).toBe(
      "Kisaasi Kestrels FC v Nakawa Nomads FC15:00 to about 16:55 · Bukoto Community Stadium, KampalaMetro Sevens Series 2027 · Round 1",
    );
    const second = screen.getByRole("heading", { level: 4, name: "Sat, 13 Feb 2027" }).closest("section")!;
    expect(within(second).getByRole("listitem").textContent).toBe(
      "Winner of Semi finals, pairing 1 v Nakawa Nomads FCPostponedNo date · Venue to be confirmedMetro Sevens Series 2027 · Round 1Was to start on 13 Feb 2027, 15:00.Public note: New date soon.",
    );
  });

  it("promises a cancelled fixture no venue", async () => {
    render(listPage([teamFixture({ status: "CANCELLED", venue: null })]));
    expect(await screen.findByText("Cancelled")).toBeTruthy();
    expect(screen.getByText("15:00 to about 16:55")).toBeTruthy();
  });

  it("asks from the organisation's today, then for all of them", async () => {
    vi.useFakeTimers({ toFake: ["Date"], now: new Date("2027-02-05T21:30:00Z") });
    const asked = render(({ search }) => listPage(new URLSearchParams(search).has("from") ? [] : [teamFixture()]));
    expect(await screen.findByText("The team has no published fixture from today on.")).toBeTruthy();
    expect(asked().map((query) => query.get("from"))).toEqual(["2027-02-06"]);

    const toggle = screen.getByRole("button", { name: "All fixtures" });
    expect(toggle.getAttribute("aria-pressed")).toBe("false");
    fireEvent.click(toggle);
    expect(await screen.findByRole("heading", { level: 4, name: "Sat, 6 Feb 2027" })).toBeTruthy();
    expect(toggle.getAttribute("aria-pressed")).toBe("true");
    expect(asked().at(-1)!.has("from")).toBe(false);
  });

  it("shows more from the next page", async () => {
    const asked = render(({ search }) =>
      new URLSearchParams(search).has("cursor") ? listPage([postponed]) : listPage([teamFixture()], "next"),
    );
    fireEvent.click(await screen.findByRole("button", { name: "Show more" }));
    await screen.findByRole("heading", { level: 4, name: "Sat, 13 Feb 2027" });
    expect(asked().at(-1)!.get("cursor")).toBe("next");
    expect(screen.queryByRole("button", { name: "Show more" })).toBeNull();
  });

  it("says why they can't be read", async () => {
    render({ status: 404, body: problem("FIXTURE_TEAM_NOT_FOUND", 404) });
    expect(await screen.findByRole("alert")).toBeTruthy();
  });

  it("isn't shown without fixture.read at the team", async () => {
    const asked = render(listPage([]), []);
    await waitFor(() => expect(screen.getByRole("tab", { name: "Overview", selected: true })).toBeTruthy());
    expect(screen.queryByRole("tab", { name: "Fixtures" })).toBeNull();
    expect(asked()).toEqual([]);
  });
});

it("names a zone that isn't the organisation's, and says what a reschedule changed", () => {
  const kigali = teamFixture({
    timeZone: "Africa/Kigali",
    schedule: { ...schedule("2027-02-06", "15:00", "Africa/Kigali"), plannedEndAt: "2027-02-06T14:55:00Z" },
    rescheduled: true,
    previousStartsAt: "2027-02-05T13:00:00Z",
  });
  expect(plannedTime(kigali, "Africa/Kampala")).toBe("15:00 (Africa/Kigali) to about 16:55");
  expect(changeWords(kigali, "Africa/Kampala")).toBe("Moved from 5 Feb 2027, 15:00 (Africa/Kigali).");
  expect(changeWords({ ...kigali, previousStartsAt: null }, "Africa/Kampala")).toBe("Rescheduled.");
  expect(changeWords(teamFixture(), "Africa/Kampala")).toBeNull();
});
