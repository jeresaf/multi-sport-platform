// A competition's page (S09 T6a1, D21): it decides with the capabilities for that competition, so a competition manager
// whose only role is at it gets the page without the back link to the directory; the header (logo or initials, name,
// status, sport and governing organisation); the tabs Overview, Editions and History in the address; an unknown
// competition, or an address whose ID isn't one, is "Page not found"; without `competition.read` it is refused.
import { cleanup, fireEvent, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { tenantCapabilities } from "@/test/capabilities";
import { competition, competitionAnswers, createdStatus, madeInactive, series, womens } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { tenantId } from "@/test/venues";
import TenantWorkspaceLayout from "../../layout";
import CompetitionLayout from "./layout";
import CompetitionPage from "./page";

const navigation = vi.hoisted(() => ({ competitionId: "", search: "", replace: vi.fn() }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}`,
  useSearchParams: () => new URLSearchParams(navigation.search),
  useRouter: () => ({ replace: navigation.replace, push: vi.fn() }),
}));

/** What every member reads (S08-T3b): the settings, the sports' words, their capabilities. */
const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read"];
const viewer = [...everyMember, "competition.read", "organisation.read"];

/** Moses Okello, competition manager of one competition only. */
const moses: Answer = {
  status: 200,
  body: {
    id: "0199a3f0-0000-7000-8000-000000000009",
    email: "moses.okello@kmsa.example",
    platformRoles: [],
    tenants: [
      {
        tenantId,
        slug: "kmsa",
        displayName: "Kampala Metro Sports Association",
        status: "ACTIVE",
        roles: ["COMPETITION_MANAGER"],
        assignments: [{ roleCode: "COMPETITION_MANAGER", scopeType: "COMPETITION", scopeId: series.id }],
      },
    ],
  },
};

/** The tenant-wide capabilities, and the competition's when asked with its scope. */
function capabilities(tenantWide: string[], atCompetition: string[]) {
  return (request: RecordedRequest): Answer => {
    const query = new URLSearchParams(request.search);
    if (query.get("scopeId") === "not-a-competition") {
      return { status: 400, body: problem("VALIDATION_INVALID_QUERY", 400) };
    }
    const scoped = query.get("scopeType") === "COMPETITION" && query.get("scopeId") === navigation.competitionId;
    const scope = scoped ? { type: "COMPETITION" as const, id: navigation.competitionId } : null;
    return { status: 200, body: tenantCapabilities(scoped ? [...tenantWide, ...atCompetition] : tenantWide, { scope }) };
  };
}

function open(
  { tenantWide = viewer, atCompetition = [], me, shown = series, answers = {} }: {
    tenantWide?: string[];
    atCompetition?: string[];
    me?: Answer;
    shown?: typeof series;
    answers?: Answers;
  } = {},
) {
  navigation.competitionId ||= shown.id;
  const requests = fakeApi({
    ...competitionAnswers(tenantWide),
    ...(me ? { "GET /api/account/v1/me": me } : {}),
    "GET /api/admin/v1/me/capabilities": capabilities(tenantWide, atCompetition),
    [`GET /api/admin/v1/competitions/${shown.id}`]: { status: 200, body: shown },
    [`GET /api/admin/v1/competitions/${shown.id}/status-changes`]: {
      status: 200,
      body: { items: [madeInactive, createdStatus] },
    },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <CompetitionPage />
      </CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const loaded = (name = series.name) => screen.findByRole("heading", { level: 1, name });
const header = (name = series.name) => screen.getByRole("heading", { level: 1, name }).closest("header")!;
const panel = () => screen.getByRole("tabpanel");

afterEach(() => {
  navigation.competitionId = "";
  navigation.search = "";
  navigation.replace.mockReset();
  cleanup();
  vi.unstubAllGlobals();
});

describe("A competition's page", () => {
  it("asks for the capabilities at the competition", async () => {
    const requests = open();
    await loaded();
    const scoped = requests.find(
      (request) => request.path === "/api/admin/v1/me/capabilities" && request.search.includes("scopeType=COMPETITION"),
    );
    expect(new URLSearchParams(scoped?.search).get("scopeId")).toBe(series.id);
    expect(scoped?.headers.get("X-Tenant-Id")).toBe(tenantId);
  });

  it("shows the header with the initials, status, sport and governing organisation, and links back to the directory", async () => {
    open({
      shown: competition({
        governingOrganisation: { id: "0199a3f0-0000-7000-8000-0000000000e1", displayName: "Ntinda Swifts SC", status: "ACTIVE" },
      }),
    });
    await loaded();
    expect(within(header()).getByRole("img", { name: "No logo for Metro Sevens Series" })).toBeTruthy();
    expect(within(header()).getByText("Active")).toBeTruthy();
    expect(await within(header()).findByText("Ringball sevens · Ntinda Swifts SC")).toBeTruthy();
    expect(within(header()).getByRole("link", { name: "Competitions" }).getAttribute("href")).toBe("/t/kmsa/competitions");
    expect(screen.getAllByRole("tab").map((tab) => tab.textContent)).toEqual(["Overview", "Editions", "History"]);
  });

  it("shows the logo when the competition has one", async () => {
    open({
      shown: competition({
        logo: {
          thumbnailUrl: "https://api.kmsa.example/media/logo-thumb",
          mediumUrl: "https://api.kmsa.example/media/logo-medium",
          expiresAt: "2026-12-22T10:00:00Z",
        },
      }),
    });
    await loaded();
    expect(within(header()).getByRole("img", { name: "Logo of Metro Sevens Series" }).getAttribute("src")).toBe(
      "https://api.kmsa.example/media/logo-medium",
    );
  });

  it("gives Overview the competition's facts and its description", async () => {
    open();
    await loaded();
    const overview = within(panel());
    expect(await overview.findByText("Ringball sevens")).toBeTruthy();
    expect(overview.getByText("Sevens Series")).toBeTruthy();
    expect(overview.getByText("metro-sevens-series")).toBeTruthy();
    expect(overview.getByText(/Senior men's league of the Kampala Metro clubs/)).toBeTruthy();
    // No governing organisation: "None" for it (and the short name is set, so it is the only one).
    expect(overview.getAllByText("None")).toHaveLength(1);
  });

  it("names a governing organisation that isn't active with its status, linked for whoever reads organisations", async () => {
    const governed = competition({
      governingOrganisation: { id: "0199a3f0-0000-7000-8000-0000000000e1", displayName: "Ntinda Swifts SC", status: "DISSOLVED" },
    });
    open({ shown: governed });
    await loaded();
    expect(within(panel()).getByRole("link", { name: "Ntinda Swifts SC (dissolved)" }).getAttribute("href")).toBe(
      "/t/kmsa/organisations/0199a3f0-0000-7000-8000-0000000000e1",
    );
    cleanup();

    open({ shown: governed, tenantWide: [...everyMember, "competition.read"] });
    await loaded();
    expect(within(panel()).getByText("Ntinda Swifts SC (dissolved)").closest("a")).toBeNull();
  });

  it("lists the editions, latest start first, with their dates, entry and status", async () => {
    navigation.search = "tab=editions";
    open();
    await loaded();
    const rows = within(panel()).getAllByRole("row").slice(1);
    expect(rows.map((row) => within(row).getAllByRole("cell").map((cell) => cell.textContent))).toEqual([
      ["6 Feb 2027 to 27 Nov 2027", "Registration", "Registration open"],
      ["7 Feb 2026 to 28 Nov 2026", "Direct entry", "In progress"],
    ]);
    expect(within(rows[0]!).getByRole("rowheader").textContent).toContain("2027");
    // The dashboard comes with T6c and New edition with T6b: no link for either yet.
    expect(within(panel()).queryByRole("link")).toBeNull();
  });

  it("says when a competition has no edition yet", async () => {
    navigation.search = "tab=editions";
    open({ shown: womens });
    await loaded(womens.name);
    expect(within(panel()).getByText("Metro Women's League has no edition yet.")).toBeTruthy();
  });

  it("shows the status history, newest first, with the reasons", async () => {
    navigation.search = "tab=history";
    open();
    await loaded();
    // Twice: the wide column and the phone's stacked details.
    expect(await within(panel()).findAllByText("Not held in 2027")).toHaveLength(2);
  });

  it("keeps the tab in the address", async () => {
    open();
    await loaded();
    fireEvent.mouseDown(screen.getByRole("tab", { name: "History" }));
    expect(navigation.replace).toHaveBeenLastCalledWith(`/t/kmsa/competitions/${series.id}?tab=history`, {
      scroll: false,
    });
  });

  it("gives a competition manager their competition's page, without the link to the directory they can't open", async () => {
    open({ tenantWide: everyMember, atCompetition: ["competition.read"], me: moses });
    await loaded();
    expect(within(header()).queryByRole("link", { name: "Competitions" })).toBeNull();
    expect(screen.getAllByRole("tab")).toHaveLength(3);
  });

  it("is refused to whoever can't read the competition", async () => {
    const requests = open({ tenantWide: everyMember });
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
    expect(requests.some((request) => request.path === `/api/admin/v1/competitions/${series.id}`)).toBe(false);
  });

  it("says why the competition couldn't be read, keeping the back link", async () => {
    open({
      answers: {
        [`GET /api/admin/v1/competitions/${series.id}`]: {
          status: 500,
          body: problem("PLATFORM_UNEXPECTED_ERROR", 500),
        },
      },
    });
    const alert = await screen.findByRole("alert");
    expect(within(alert.closest("section")!).getByRole("link", { name: "Competitions" }).getAttribute("href")).toBe(
      "/t/kmsa/competitions",
    );
  });

  it("is not found for an unknown competition or an address whose ID isn't one", async () => {
    open({
      answers: {
        [`GET /api/admin/v1/competitions/${series.id}`]: { status: 404, body: problem("COMPETITION_NOT_FOUND", 404) },
      },
    });
    expect(await screen.findByText("Page not found")).toBeTruthy();
    cleanup();

    navigation.competitionId = "not-a-competition";
    open();
    expect(await screen.findByText("Page not found")).toBeTruthy();
  });
});
