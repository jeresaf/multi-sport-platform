// A roster on the team's door (S09 T6d2b, D21): the roster view under the team's capabilities with the team's routes:
// a team manager adds a player and submits from the version shown; the competition's decisions (approve, override)
// aren't on this door even for someone who holds them; a refused submit checks the roster again through the team's
// route; a roster that isn't one of the team's entries is "Page not found"; without `roster.read`, "Forbidden".
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { tenantCapabilities } from "@/test/capabilities";
import { kestrels } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { akelloEntry, draftCandidates, draftRoster, kestrelsEntry, rosterEntry } from "@/test/rosters";
import { ringball } from "@/test/sport-definitions";
import { team, teamAnswers } from "@/test/teams";
import TenantWorkspaceLayout from "../../layout";
import type { Roster } from "../../competitions/[competitionId]/editions/roster-data";
import TeamLayout from "./layout";
import TeamRosterPage from "./rosters/[rosterId]/page";

const navigation = vi.hoisted(() => ({ teamId: "", rosterId: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: navigation.teamId, rosterId: navigation.rosterId }),
  usePathname: () => `/t/kmsa/teams/${navigation.teamId}/rosters/${navigation.rosterId}`,
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const kestrelsTeam = team({ id: kestrels.team.id, name: kestrels.team.name, variant: ringball.variant });
const teamPath = `/api/admin/v1/teams/${kestrelsTeam.id}`;
const rosterPath = `${teamPath}/rosters/${draftRoster.id}`;

const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read", "team.read"];
/** What `TEAM_MANAGER` grants for rosters at its team (D21). */
const teamManager = [
  "registration.read",
  "roster.read",
  "roster.candidates",
  "roster.entry.add",
  "roster.entry.update",
  "roster.entry.remove",
  "roster.submit",
  "roster.eligibility.recheck",
];

type Options = { roster?: Roster; atTeam?: string[]; answers?: Answers };

function render(options: Options = {}) {
  const roster = options.roster ?? draftRoster;
  const atTeam = options.atTeam ?? teamManager;
  navigation.teamId = kestrelsTeam.id;
  navigation.rosterId = roster.id;
  const requests = fakeApi({
    ...teamAnswers(everyMember),
    "GET /api/admin/v1/me/capabilities": (request: RecordedRequest): Answer => {
      const query = new URLSearchParams(request.search);
      const scoped = query.get("scopeType") === "TEAM" && query.get("scopeId") === kestrelsTeam.id;
      const scope = scoped ? { type: "TEAM" as const, id: kestrelsTeam.id } : null;
      return { status: 200, body: tenantCapabilities(scoped ? [...everyMember, ...atTeam] : everyMember, { scope }) };
    },
    [`GET ${teamPath}`]: { status: 200, body: kestrelsTeam },
    [`GET ${teamPath}/competition-entries`]: { status: 200, body: { items: [kestrelsEntry] } },
    [`GET ${rosterPath}`]: { status: 200, body: roster },
    [`GET ${rosterPath}/candidates`]: { status: 200, body: { onDate: "2027-02-06", items: draftCandidates } },
    [`GET /api/admin/v1/sports/${ringball.variant}`]: { status: 200, body: ringball },
    ...options.answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <TeamLayout>
        <TeamRosterPage />
      </TeamLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const dialog = () => screen.getByRole("dialog");
const press = (name: string) => fireEvent.click(within(dialog()).getByRole("button", { name }));
const loaded = () => screen.findByRole("heading", { level: 1, name: "Kisaasi Kestrels FC: roster" });
const sent = async (requests: RecordedRequest[], method: string, path: string) => {
  let found: RecordedRequest | undefined;
  await waitFor(() => {
    found = requests.find((request) => request.method === method && request.path === path);
    expect(found).toBeTruthy();
  });
  return found!;
};

/** The draft roster with a third entry: big enough to submit. */
const ready: Roster = { ...draftRoster, entries: [...draftRoster.entries, akelloEntry] };

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("A roster on the team's door", () => {
  it("names the edition, links back to the team's competitions and adds a player through the team's route", async () => {
    const added: Roster = { ...draftRoster, entries: [...draftRoster.entries, rosterEntry({ ...akelloEntry })], version: 3 };
    const requests = render({ answers: { [`POST ${rosterPath}/entries`]: { status: 200, body: added } } });
    await loaded();
    expect(screen.getByText("Metro Sevens Series · 2027")).toBeTruthy();
    expect(screen.getByRole("link", { name: "Kisaasi Kestrels FC: competitions" }).getAttribute("href")).toBe(
      `/t/kmsa/teams/${kestrelsTeam.id}?tab=competitions`,
    );
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Brenda Akello/));
    press("Add to roster");
    expect((await sent(requests, "POST", `${rosterPath}/entries`)).body).toEqual({
      personId: akelloEntry.person.id,
      shirtNumber: null,
      position: null,
    });
    expect(await within(dialog()).findByText("Brenda Akello added to Kisaasi Kestrels FC's roster.")).toBeTruthy();
  });

  it("submits from the version shown through the team's route", async () => {
    const requests = render({
      roster: ready,
      answers: { [`POST ${rosterPath}/submit`]: { status: 200, body: { ...ready, status: "SUBMITTED", version: 3 } } },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Submit roster" }));
    press("Submit");
    expect((await sent(requests, "POST", `${rosterPath}/submit`)).headers.get("If-Match")).toBe('"2"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await screen.findByText("Submitted: entries change again if the competition returns the roster.")).toBeTruthy();
  });

  it("checks the roster again through the team's route when a submit is refused for players who aren't eligible", async () => {
    const requests = render({
      roster: ready,
      answers: {
        [`POST ${rosterPath}/eligibility/recheck`]: { status: 200, body: ready },
        [`POST ${rosterPath}/submit`]: {
          status: 422,
          body: problem("ROSTER_INELIGIBLE_ENTRIES", 422, {
            ineligibleEntries: [{ entryId: akelloEntry.id, personId: akelloEntry.person.id, reasons: ["CONSENT_MISSING"] }],
          }),
        },
      },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Submit roster" }));
    press("Submit");
    await sent(requests, "POST", `${rosterPath}/eligibility/recheck`);
  });

  it("offers none of the competition's decisions, even to someone who holds them", async () => {
    render({
      roster: { ...ready, status: "SUBMITTED", version: 3 },
      atTeam: [...teamManager, "roster.approve", "roster.return", "roster.lock", "roster.reopen", "roster.eligibility.override"],
    });
    await loaded();
    expect(screen.queryByRole("button", { name: /^Approve/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /^Return/ })).toBeNull();
    // A submitted roster takes no entry change on this door, and no override: its entries have no menu.
    expect(screen.queryByRole("button", { name: "John Ssekandi's entry" })).toBeNull();
    cleanup();

    render({ roster: ready, atTeam: [...teamManager, "roster.eligibility.override"] });
    await loaded();
    fireEvent.pointerDown(screen.getByRole("button", { name: "John Ssekandi's entry" }), { button: 0, ctrlKey: false });
    expect(await screen.findByRole("menuitem", { name: "Number and position" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Override eligibility" })).toBeNull();
  });

  it("is Page not found for a roster that isn't one of the team's entries, and Forbidden without roster.read or registration.read", async () => {
    render({ answers: { [`GET ${teamPath}/competition-entries`]: { status: 200, body: { items: [] } } } });
    expect(await screen.findByRole("heading", { level: 1, name: "Page not found" })).toBeTruthy();
    cleanup();
    render({ atTeam: ["registration.read"] });
    expect(await screen.findByRole("heading", { level: 1, name: "You can't open this page" })).toBeTruthy();
    cleanup();
    render({ atTeam: teamManager.filter((action) => action !== "registration.read") });
    expect(await screen.findByRole("heading", { level: 1, name: "You can't open this page" })).toBeTruthy();
  });
});
