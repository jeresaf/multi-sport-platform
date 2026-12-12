// A team's pages decide with the capabilities for that team (S08-T5d1, D20): a team manager, whose only role is at
// their team, gets the team page with Players and Staff and their controls, the logo and badge, and none of the
// registrar's team changes (Q65); the team's address asks the capabilities with `scopeType=TEAM&scopeId=`; the back
// link to the Teams directory is shown only to those who may open it; a viewer sees the tabs without change controls;
// an address whose team ID isn't one is "Page not found".
import { cleanup, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Answer } from "@/test/render";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { ssekandi } from "@/test/memberships";
import { fakeApi, problem, renderWithQuery, type RecordedRequest } from "@/test/render";
import { ringball } from "@/test/sport-definitions";
import { mwesigwaCoach } from "@/test/staff-assignments";
import { created, meteors, teamAnswers } from "@/test/teams";
import { tenantId } from "@/test/venues";
import TenantWorkspaceLayout from "../../layout";
import TeamLayout from "./layout";
import TeamPage from "./page";

const navigation = vi.hoisted(() => ({ teamId: "", search: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: navigation.teamId }),
  usePathname: () => `/t/kmsa/teams/${navigation.teamId}`,
  useSearchParams: () => new URLSearchParams(navigation.search),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

/** What every member reads (S08-T3b): the shell, the settings, the sports' words, their capabilities. */
const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read"];
/** What `TEAM_MANAGER` grants at its team (Q65). */
const teamManager = [
  "team.read",
  "team.logo.set",
  "team.logo.remove",
  "team.badge.set",
  "team.badge.remove",
  "player_membership.read",
  "player_membership.create",
  "player_membership.candidates",
  "player_membership.update",
  "player_membership.suspend",
  "player_membership.reinstate",
  "player_membership.end",
  "staff_assignment.read",
  "staff_assignment.create",
  "staff_assignment.candidates",
  "staff_assignment.suspend",
  "staff_assignment.reinstate",
  "staff_assignment.end",
];
const viewer = [...everyMember, "team.read", "organisation.read", "venue.read", "player_membership.read", "staff_assignment.read"];

/** Joan Nansubuga, team manager of one team only (Mutundwe Meteors FC unless another is named). */
const joanOf = (teamId: string): Answer => ({
  status: 200,
  body: {
    id: "0199a3f0-0000-7000-8000-000000000007",
    email: "joan.nansubuga@kmsa.example",
    platformRoles: [],
    tenants: [
      {
        tenantId,
        slug: "kmsa",
        displayName: "Kampala Metro Sports Association",
        status: "ACTIVE",
        roles: ["TEAM_MANAGER"],
        assignments: [{ roleCode: "TEAM_MANAGER", scopeType: "TEAM", scopeId: teamId }],
      },
    ],
  },
});
const joan = joanOf(meteors.id);
const anotherTeamId = "0199a3f0-0000-7000-8000-0000000007ff";

/** The writes the team manager's role grants, unavailable on a read-only tenant (S04 D19). */
const teamManagerWrites = teamManager.filter((action) => !action.endsWith(".read"));
const teamManagerReads = teamManager.filter((action) => action.endsWith(".read"));

/**
 * The tenant-wide capabilities, and the team's when asked with its scope; `readOnly` answers the team's as a read-only
 * tenant does: the reads allowed, the role's writes unavailable with the reason.
 */
function capabilities(tenantWide: string[], atTeam: string[], readOnly = false) {
  return (request: RecordedRequest): Answer => {
    const query = new URLSearchParams(request.search);
    const scoped = query.get("scopeType") === "TEAM" && query.get("scopeId") === meteors.id;
    const scope = scoped ? { type: "TEAM" as const, id: meteors.id } : null;
    if (readOnly) {
      return {
        status: 200,
        body: { ...readOnlyCapabilities(scoped ? [...tenantWide, ...atTeam] : tenantWide, scoped ? teamManagerWrites : []), scope },
      };
    }
    return {
      status: 200,
      body: tenantCapabilities(scoped ? [...tenantWide, ...atTeam] : tenantWide, { scope }),
    };
  };
}

function open(tenantWide: string[], atTeam: string[], me?: Answer, teamId = meteors.id, readOnly = false) {
  navigation.teamId = teamId;
  const requests = fakeApi({
    ...teamAnswers(tenantWide),
    ...(me ? { "GET /api/account/v1/me": me } : {}),
    "GET /api/admin/v1/me/capabilities": (request) =>
      new URLSearchParams(request.search).get("scopeId") === "not-a-team"
        ? { status: 400, body: problem("VALIDATION_INVALID_QUERY", 400) }
        : capabilities(tenantWide, atTeam, readOnly)(request),
    [`GET /api/admin/v1/teams/${meteors.id}`]: { status: 200, body: meteors },
    [`GET /api/admin/v1/teams/${meteors.id}/status-changes`]: { status: 200, body: { items: [created] } },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    [`GET /api/admin/v1/teams/${meteors.id}/player-memberships`]: (request) => ({
      status: 200,
      body: { items: request.search.includes("status=ENDED") ? [] : [ssekandi] },
    }),
    [`GET /api/admin/v1/teams/${meteors.id}/staff-assignments`]: (request) => ({
      status: 200,
      body: { items: request.search.includes("status=ENDED") ? [] : [mwesigwaCoach] },
    }),
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <TeamLayout>
        <TeamPage />
      </TeamLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const loaded = () => screen.findByRole("heading", { level: 1, name: meteors.name });
const tabs = () => screen.getAllByRole("tab").map((tab) => tab.textContent);
const header = () => screen.getByRole("heading", { level: 1, name: meteors.name }).closest("header")!;

afterEach(() => {
  navigation.search = "";
  cleanup();
  vi.unstubAllGlobals();
});

describe("A team's pages with the team's capabilities", () => {
  it("asks for the capabilities at the team", async () => {
    const requests = open(everyMember, teamManager, joan);
    await loaded();
    const scoped = requests.find(
      (request) => request.path === "/api/admin/v1/me/capabilities" && request.search.includes("scopeType=TEAM"),
    );
    expect(new URLSearchParams(scoped?.search).get("scopeId")).toBe(meteors.id);
    expect(scoped?.headers.get("X-Tenant-Id")).toBe(tenantId);
  });

  it("gives a team manager their team's page: Players and Staff with their controls, the logo and badge", async () => {
    open(everyMember, teamManager, joan);
    await loaded();
    expect(tabs()).toEqual(["Overview", "Players", "Staff", "History", "Names & IDs"]);
    expect(within(header()).getByRole("button", { name: "Add logo" })).toBeTruthy();
    expect(within(header()).getByRole("button", { name: "Add badge" })).toBeTruthy();
  });

  it("gives a team manager Add player and each player's changes", async () => {
    navigation.search = "tab=players";
    open(everyMember, teamManager, joan);
    expect(await screen.findByRole("button", { name: "Change John Ssekandi's membership" })).toBeTruthy();
    expect(screen.getByRole("link", { name: "Add player" }).getAttribute("href")).toBe(
      `/t/kmsa/teams/${meteors.id}/players/new`,
    );
  });

  it("gives a team manager Add staff and each assignment's changes", async () => {
    navigation.search = "tab=staff";
    open(everyMember, teamManager, joan);
    await screen.findByText("Charles Mwesigwa");
    expect(screen.getByRole("link", { name: "Add staff" })).toBeTruthy();
    expect(screen.getAllByRole("button", { name: /^Change / }).length).toBeGreaterThan(0);
  });

  it("gives a team manager none of the registrar's team changes, and no way into the Teams directory", async () => {
    open(everyMember, teamManager, joan);
    await loaded();
    expect(within(header()).queryByText("Edit details")).toBeNull();
    expect(within(header()).queryByText("Rename")).toBeNull();
    expect(within(header()).queryByRole("button", { name: "Disband" })).toBeNull();
    expect(within(header()).queryByRole("link", { name: "Teams" })).toBeNull();
  });

  it("names the people without links for someone who can't read people", async () => {
    navigation.search = "tab=players";
    open(everyMember, teamManager, joan);
    await screen.findByText("John Ssekandi");
    expect(screen.queryByRole("link", { name: "John Ssekandi" })).toBeNull();
  });

  it("shows a viewer the tabs without a change control, and the way back to Teams", async () => {
    open(viewer, []);
    await loaded();
    expect(tabs()).toEqual(["Overview", "Players", "Staff", "History", "Names & IDs"]);
    expect(within(header()).queryAllByRole("button")).toEqual([]);
    expect(within(header()).getByRole("link", { name: "Teams" }).getAttribute("href")).toBe("/t/kmsa/teams");
  });

  it("shows a viewer the players without a change control", async () => {
    navigation.search = "tab=players";
    open(viewer, []);
    await screen.findByText("John Ssekandi");
    expect(screen.queryByRole("link", { name: "Add player" })).toBeNull();
    expect(screen.queryAllByRole("button", { name: /membership$/ })).toHaveLength(0);
  });

  it("shows a viewer the staff without a change control", async () => {
    navigation.search = "tab=staff";
    open(viewer, []);
    await screen.findByText("Charles Mwesigwa");
    expect(screen.queryByRole("link", { name: "Add staff" })).toBeNull();
    expect(screen.queryAllByRole("button", { name: /^Change / })).toHaveLength(0);
  });

  it("on a read-only tenant, shows a team manager their team's changes disabled with the reason", async () => {
    navigation.search = "tab=players";
    open(everyMember, teamManagerReads, joan, meteors.id, true);
    const menu = (await screen.findByRole("button", { name: "Change John Ssekandi's membership" })) as HTMLButtonElement;
    expect(menu.disabled).toBe(true);
    expect(document.getElementById(menu.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
    const add = screen.getByRole("button", { name: "Add player" }) as HTMLButtonElement;
    expect(add.disabled).toBe(true);
    expect(document.getElementById(add.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
    const logo = within(header()).getByRole("button", { name: "Add logo" }) as HTMLButtonElement;
    expect(logo.disabled).toBe(true);
  });

  it("refuses another team's page to a team manager, without asking for the team", async () => {
    const requests = open(everyMember, [], joanOf(anotherTeamId));
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
    expect(requests.some((request) => request.path === `/api/admin/v1/teams/${meteors.id}`)).toBe(false);
  });

  it("answers an address whose team ID isn't one with Page not found", async () => {
    open(viewer, [], undefined, "not-a-team");
    await waitFor(() => expect(screen.getByText(/not found/i)).toBeTruthy());
  });
});
