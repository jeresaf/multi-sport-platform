// An edition's Rosters tab and a roster's page, the competition's side (S09 T6d1, D9, D11, D21): the rosters with
// their counts and Lock all; the roster's entries with positions in the definition's words and eligibility with reasons
// in words; the decisions from the version their dialog opened on (return with notes, reopen with a reason), a
// conflict offering Reload, a recheck, an override with a reason and a last day (and none where it can't be); a
// read-only tenant, an archived competition and a withdrawn entrant disable the changes with the reason, a viewer
// reads, a competition manager decides at their competition; the checklist links to the tab.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { competitionAnswers, createdStatus, editionDetail, series } from "@/test/competitions";
import { ladder, showdown } from "@/test/formats";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import { akelloEntry, kestrelsRoster, ochiengEntry, ravensRoster, rosterList, rosterSummary } from "@/test/rosters";
import { ringball } from "@/test/sport-definitions";
import TenantWorkspaceLayout from "../../../../layout";
import CompetitionLayout from "../../layout";
import type { Edition } from "../edition-data";
import type { Roster } from "../roster-data";
import EditionPage from "./page";
import RosterPage from "./rosters/[rosterId]/page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", editionId: "", rosterId: "", tab: "rosters" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({
    tenantSlug: "kmsa",
    competitionId: navigation.competitionId,
    editionId: navigation.editionId,
    rosterId: navigation.rosterId,
  }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}/editions/${navigation.editionId}`,
  useSearchParams: () => new URLSearchParams(navigation.tab ? { tab: navigation.tab } : {}),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const everyMember = [
  "tenant.capabilities.read",
  "tenant.settings.read",
  "sport.read",
  "tenant.sport.read",
  "format.read",
  "ruleset.read",
];
const viewer = [...everyMember, "competition.read", "edition.read", "registration.read", "roster.read"];
const decisions = [
  "roster.approve",
  "roster.return",
  "roster.lock",
  "roster.reopen",
  "roster.eligibility.recheck",
  "roster.eligibility.override",
  "edition.rosters.lock",
];
const manager = [...viewer, ...decisions];

function capabilities(tenantWide: TenantCapabilities, atCompetition: string[]) {
  return (request: RecordedRequest): Answer => {
    const query = new URLSearchParams(request.search);
    if (query.get("scopeType") !== "COMPETITION" || query.get("scopeId") !== navigation.competitionId) {
      return { status: 200, body: tenantWide };
    }
    const scope = { type: "COMPETITION" as const, id: navigation.competitionId };
    return { status: 200, body: { ...tenantWide, actions: [...tenantWide.actions, ...atCompetition], scope } };
  };
}

const editionPath = `/api/admin/v1/competitions/${series.id}/editions/${editionDetail().id}`;
const rostersPath = `${editionPath}/rosters`;
const rosterPath = `${rostersPath}/${kestrelsRoster.id}`;

function answersFor({
  shown,
  tenantWide,
  atCompetition,
  roster,
  competition,
}: {
  shown: Edition;
  tenantWide: TenantCapabilities;
  atCompetition: string[];
  roster: Roster;
  competition: typeof series;
}): Answers {
  return {
    ...competitionAnswers(tenantWide.actions),
    "GET /api/admin/v1/me/capabilities": capabilities(tenantWide, atCompetition),
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: competition },
    [`GET /api/admin/v1/competitions/${series.id}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    [`GET ${editionPath}`]: { status: 200, body: shown },
    [`GET ${editionPath}/registrations`]: { status: 200, body: { items: [] } },
    [`GET ${rostersPath}`]: { status: 200, body: { items: rosterList } },
    [`GET ${rostersPath}/${roster.id}`]: { status: 200, body: roster },
    [`GET /api/admin/v1/sports/${ringball.variant}`]: { status: 200, body: ringball },
    "GET /api/admin/v1/formats": { status: 200, body: { items: [ladder, showdown] } },
    "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague, quickBout] } },
  };
}

type Options = {
  shown?: Edition;
  tenantWide?: TenantCapabilities;
  atCompetition?: string[];
  roster?: Roster;
  competition?: typeof series;
  answers?: Answers;
};

function render(page: "tab" | "roster", options: Options = {}) {
  const shown = options.shown ?? editionDetail();
  const roster = options.roster ?? kestrelsRoster;
  navigation.competitionId = series.id;
  navigation.editionId = shown.id;
  navigation.rosterId = roster.id;
  const requests: RecordedRequest[] = fakeApi({
    ...answersFor({
      shown,
      roster,
      tenantWide: options.tenantWide ?? tenantCapabilities(manager),
      atCompetition: options.atCompetition ?? [],
      competition: options.competition ?? series,
    }),
    ...options.answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>{page === "tab" ? <EditionPage /> : <RosterPage />}</CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const dialog = () => screen.getByRole("dialog");
const press = (name: string) => fireEvent.click(within(dialog()).getByRole("button", { name }));
const sent = async (requests: RecordedRequest[], method: string, path: string) => {
  let found: RecordedRequest | undefined;
  await waitFor(() => {
    found = requests.find((request) => request.method === method && request.path === path);
    expect(found).toBeTruthy();
  });
  return found!;
};
const rosterLoaded = () => screen.findByRole("heading", { level: 1, name: "Kisaasi Kestrels FC: roster" });
const entriesSection = () => screen.getByRole("heading", { level: 2, name: /^Entries/ }).closest("section")!;
const entryRow = (name: string) => within(entriesSection()).getByRole("rowheader", { name: new RegExp(name) }).closest("tr")!;

afterEach(() => {
  navigation.competitionId = "";
  navigation.editionId = "";
  navigation.rosterId = "";
  navigation.tab = "rosters";
  cleanup();
  vi.unstubAllGlobals();
});

describe("The Rosters tab", () => {
  const listed = () => screen.findByRole("heading", { level: 3, name: "Rosters (3)" });

  it("lists each entrant's roster with its status, entries and eligibility, linking to the roster", async () => {
    render("tab");
    await listed();
    const panel = screen.getByRole("tabpanel");
    const link = within(panel).getByRole("link", { name: "Kisaasi Kestrels FC" });
    expect(link.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}/editions/${editionDetail().id}/rosters/${kestrelsRoster.id}`);
    expect(within(panel).getAllByText("1 eligible, 1 conditional, 1 not eligible").length).toBeGreaterThan(0);
    expect(within(panel).getAllByText("3 entries").length).toBeGreaterThan(0);
    expect(within(panel).getAllByText("Entrant withdrawn").length).toBeGreaterThan(0);
  });

  it("says when there are no rosters yet", async () => {
    render("tab", { answers: { [`GET ${rostersPath}`]: { status: 200, body: { items: [] } } } });
    expect(await screen.findByText(/No rosters yet: each entrant gets one/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Lock all approved rosters" })).toBeNull();
  });

  it("locks every approved roster at once", async () => {
    const locked = rosterList.map((item) => (item.status === "APPROVED" ? { ...item, status: "LOCKED" as const } : item));
    const requests = render("tab", { answers: { [`POST ${rostersPath}/lock`]: { status: 200, body: { items: locked } } } });
    await listed();
    expect(screen.getByText("1 roster is approved and can be locked.")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Lock all approved rosters" }));
    expect(within(dialog()).getByText(/1 approved roster is locked and checked again\./)).toBeTruthy();
    press("Lock all");
    const lock = await sent(requests, "POST", `${rostersPath}/lock`);
    expect(lock.headers.get("If-Match")).toBeNull();
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(screen.getAllByRole("status").map((item) => item.textContent)).toContain("1 roster locked.");
    await waitFor(() => expect(screen.getByText("No roster is approved yet.")).toBeTruthy());
  });

  it("disables Lock all in a read-only tenant, with the reason", async () => {
    render("tab", { tenantWide: readOnlyCapabilities(viewer, decisions) });
    await listed();
    const button = screen.getByRole("button", { name: "Lock all approved rosters" });
    expect(button.hasAttribute("disabled")).toBe(true);
    expect(document.getElementById(button.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
  });

  it("lets a viewer read without Lock all", async () => {
    render("tab", { tenantWide: tenantCapabilities(viewer) });
    await listed();
    expect(screen.queryByRole("button", { name: "Lock all approved rosters" })).toBeNull();
  });

  it("isn't there without roster.read", async () => {
    render("tab", { tenantWide: tenantCapabilities(viewer.filter((action) => action !== "roster.read")) });
    await screen.findByRole("tab", { name: "Overview" });
    expect(screen.queryByRole("tab", { name: "Rosters" })).toBeNull();
  });

  it("is linked from the checklist's Rosters approved step", async () => {
    navigation.tab = "";
    render("tab");
    const link = await screen.findByRole("link", { name: "Go to rosters" });
    expect(link.getAttribute("href")).toBe(
      `/t/kmsa/competitions/${series.id}/editions/${editionDetail().id}?tab=rosters`,
    );
  });
});

describe("A roster's page", () => {
  it("shows the entries by number with positions in the definition's words and eligibility in words", async () => {
    render("roster");
    await rosterLoaded();
    const rows = within(entriesSection())
      .getAllByRole("row")
      .slice(1)
      .map((row) => within(row).getAllByRole("cell")[0]!.textContent);
    expect(rows).toEqual(["9", "15", "—"]);
    expect(within(entryRow("John Ssekandi")).getAllByText("Wing ringer").length).toBeGreaterThan(0);
    expect(within(entryRow("Peter Ochieng")).getAllByText("Conditional").length).toBeGreaterThan(0);
    expect(within(entryRow("Peter Ochieng")).getAllByText("The membership in the team is suspended.").length).toBeGreaterThan(0);
    expect(within(entryRow("Brenda Akello")).getAllByText("Not eligible").length).toBeGreaterThan(0);
    expect(within(entryRow("Brenda Akello")).getAllByText(/the consent is required\./).length).toBeGreaterThan(0);
    expect(screen.getByText("3 to 12 entries")).toBeTruthy();
    const removed = screen.getByRole("heading", { level: 2, name: "Removed entries (1)" }).closest("section")!;
    expect(within(removed).getAllByText("Moved to the under-17 squad").length).toBeGreaterThan(0);
  });

  it("offers a submitted roster Approve and Return, and returns it with notes from the version it opened on", async () => {
    const returned: Roster = { ...kestrelsRoster, status: "DRAFT", version: 6 };
    const requests = render("roster", { answers: { [`POST ${rosterPath}/return`]: { status: 200, body: returned } } });
    await rosterLoaded();
    expect(screen.getByRole("button", { name: "Approve" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Lock" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Return" }));
    press("Return");
    expect(await within(dialog()).findByText("Give a reason: it is kept in the audit trail.")).toBeTruthy();
    fireEvent.change(within(dialog()).getByLabelText("Notes for the team"), {
      target: { value: "Add the second hoop guard before resubmitting" },
    });
    press("Return");
    const request = await sent(requests, "POST", `${rosterPath}/return`);
    expect(request.body).toEqual({ notes: "Add the second hoop guard before resubmitting" });
    expect(request.headers.get("If-Match")).toBe('"5"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(screen.getAllByRole("status").map((item) => item.textContent)).toContain(
      "Kisaasi Kestrels FC's roster: returned to the team.",
    );
    expect(await screen.findByText("Draft")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Approve" })).toBeNull();
  });

  it("approves, then reads the list and the edition again", async () => {
    const approved: Roster = { ...kestrelsRoster, status: "APPROVED", version: 6 };
    const requests = render("roster", { answers: { [`POST ${rosterPath}/approve`]: { status: 200, body: approved } } });
    await rosterLoaded();
    fireEvent.click(screen.getByRole("button", { name: "Approve" }));
    press("Approve");
    const request = await sent(requests, "POST", `${rosterPath}/approve`);
    expect(request.headers.get("If-Match")).toBe('"5"');
    expect(await screen.findByRole("button", { name: "Lock" })).toBeTruthy();
    await waitFor(() => expect(requests.some((item) => item.method === "GET" && item.path === editionPath)).toBe(true));
  });

  it("reopens a locked roster with a reason", async () => {
    const lockedRoster: Roster = { ...kestrelsRoster, status: "LOCKED", version: 8 };
    const requests = render("roster", {
      roster: lockedRoster,
      answers: { [`POST ${rosterPath}/reopen`]: { status: 200, body: { ...lockedRoster, status: "REOPENED", version: 9 } } },
    });
    await rosterLoaded();
    fireEvent.click(screen.getByRole("button", { name: "Reopen" }));
    fireEvent.change(within(dialog()).getByLabelText("Reason"), { target: { value: "Late transfer agreed by the league" } });
    press("Reopen");
    const request = await sent(requests, "POST", `${rosterPath}/reopen`);
    expect(request.body).toEqual({ reason: "Late transfer agreed by the league" });
    expect(request.headers.get("If-Match")).toBe('"8"');
  });

  it("locks an approved roster from the version it opened on", async () => {
    const approved: Roster = { ...kestrelsRoster, status: "APPROVED", version: 7 };
    const requests = render("roster", {
      roster: approved,
      answers: { [`POST ${rosterPath}/lock`]: { status: 200, body: { ...approved, status: "LOCKED", version: 8 } } },
    });
    await rosterLoaded();
    expect(screen.queryByRole("button", { name: "Approve" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Lock" }));
    press("Lock");
    const request = await sent(requests, "POST", `${rosterPath}/lock`);
    expect(request.headers.get("If-Match")).toBe('"7"');
    expect(await screen.findByRole("button", { name: "Reopen" })).toBeTruthy();
    expect(screen.getAllByRole("status").map((item) => item.textContent)).toContain("Kisaasi Kestrels FC's roster: locked.");
  });

  it("says a roster submitted before the rules were frozen wasn't checked against a version", async () => {
    render("roster", { roster: { ...kestrelsRoster, checkedRulesVersion: null } });
    await rosterLoaded();
    expect(screen.getByText("Submitted before the edition's rules were frozen")).toBeTruthy();
  });

  it("offers Reload when the roster changed since the dialog opened, and reads it again", async () => {
    const requests = render("roster", {
      answers: { [`POST ${rosterPath}/approve`]: { status: 409, body: problem("ROSTER_CONCURRENCY_CONFLICT", 409) } },
    });
    await rosterLoaded();
    fireEvent.click(screen.getByRole("button", { name: "Approve" }));
    press("Approve");
    expect(await within(dialog()).findByText("This record changed since you opened it")).toBeTruthy();
    const reads = () => requests.filter((request) => request.method === "GET" && request.path === rosterPath).length;
    const before = reads();
    press("Reload");
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(reads()).toBeGreaterThan(before));
  });

  it("checks the roster again without If-Match and shows the new results", async () => {
    const rechecked: Roster = {
      ...kestrelsRoster,
      entries: kestrelsRoster.entries.map((entry) =>
        entry.id === ochiengEntry.id ? { ...entry, eligibility: { ...entry.eligibility!, result: "ELIGIBLE", reasons: [] } } : entry,
      ),
    };
    const requests = render("roster", {
      answers: { [`POST ${rosterPath}/eligibility/recheck`]: { status: 200, body: rechecked } },
    });
    await rosterLoaded();
    fireEvent.click(screen.getByRole("button", { name: "Check eligibility again" }));
    const request = await sent(requests, "POST", `${rosterPath}/eligibility/recheck`);
    expect(request.headers.get("If-Match")).toBeNull();
    await waitFor(() => expect(within(entryRow("Peter Ochieng")).queryAllByText("Conditional")).toEqual([]));
    expect(screen.getAllByRole("status").map((item) => item.textContent)).toContain(
      "Kisaasi Kestrels FC's roster checked again.",
    );
  });

  it("overrides a conditional entry with a reason and a last day", async () => {
    const overridden: Roster = {
      ...kestrelsRoster,
      entries: kestrelsRoster.entries.map((entry) =>
        entry.id === ochiengEntry.id
          ? {
              ...entry,
              eligibility: {
                ...entry.eligibility!,
                result: "OVERRIDDEN",
                override: {
                  overriddenResult: "CONDITIONAL",
                  reason: "Suspension served in the cup",
                  overriddenBy: "0199a3f0-0000-7000-8000-000000000001",
                  overriddenAt: "2027-01-21T09:00:00Z",
                  expiresOn: "2099-03-31",
                },
              },
            }
          : entry,
      ),
    };
    const path = `${rosterPath}/entries/${ochiengEntry.id}/eligibility/override`;
    const requests = render("roster", { answers: { [`POST ${path}`]: { status: 200, body: overridden } } });
    await rosterLoaded();
    fireEvent.pointerDown(screen.getByRole("button", { name: "Peter Ochieng's entry" }), {
      button: 0,
      ctrlKey: false,
      pointerType: "mouse",
    });
    fireEvent.click(await screen.findByRole("menuitem", { name: "Override eligibility" }));
    expect(within(dialog()).getByText("The membership in the team is suspended.")).toBeTruthy();
    press("Override");
    expect(await within(dialog()).findByText("Give a reason: it is kept in the audit trail.")).toBeTruthy();
    fireEvent.change(within(dialog()).getByLabelText("Reason"), { target: { value: "Suspension served in the cup" } });
    fireEvent.change(within(dialog()).getByLabelText("Last day (optional)"), { target: { value: "2099-03-31" } });
    press("Override");
    const request = await sent(requests, "POST", path);
    expect(request.body).toEqual({ reason: "Suspension served in the cup", expiresOn: "2099-03-31" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(within(entryRow("Peter Ochieng")).getAllByText("Overridden").length).toBeGreaterThan(0);
    expect(within(entryRow("Peter Ochieng")).getAllByText(/Suspension served in the cup/).length).toBeGreaterThan(0);
  });

  it("offers no override for an eligible entry or a minor's required consent", async () => {
    render("roster");
    await rosterLoaded();
    expect(screen.queryByRole("button", { name: "John Ssekandi's entry" })).toBeNull();
    expect(screen.queryByRole("button", { name: `${akelloEntry.person.displayName}'s entry` })).toBeNull();
  });

  it("shows the roster's history, newest first", async () => {
    render("roster");
    await rosterLoaded();
    fireEvent.click(screen.getByRole("button", { name: "History" }));
    const rows = within(dialog()).getAllByRole("rowheader").map((cell) => within(cell).getAllByText(/./)[0]!.textContent);
    expect(rows).toEqual(["Draft → Submitted", "Recorded as draft"]);
  });

  it("disables the decisions in a read-only tenant, with the reason", async () => {
    render("roster", { tenantWide: readOnlyCapabilities(viewer, decisions) });
    await rosterLoaded();
    const approve = screen.getByRole("button", { name: "Approve" });
    expect(approve.hasAttribute("disabled")).toBe(true);
    expect(document.getElementById(approve.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
    expect(screen.getByRole("button", { name: "Check eligibility again" }).hasAttribute("disabled")).toBe(true);
    expect(screen.queryByRole("button", { name: "Peter Ochieng's entry" })).toBeNull();
  });

  it("disables the decisions for an archived competition, with the reason", async () => {
    render("roster", { competition: { ...series, status: "ARCHIVED" } });
    await rosterLoaded();
    expect(await screen.findByText(/is archived: unarchive it before changing its editions\./)).toBeTruthy();
    expect(screen.getByRole("button", { name: "Approve" }).hasAttribute("disabled")).toBe(true);
  });

  it("offers nothing for a withdrawn entrant's roster, and says why", async () => {
    render("roster", {
      roster: ravensRoster,
      answers: { [`GET ${rostersPath}`]: { status: 200, body: { items: [rosterSummary(ravensRoster, rosterList[2]!.eligibility)] } } },
    });
    await screen.findByRole("heading", { level: 1, name: "Kyebando Ravens FC: roster" });
    expect(screen.getByText("Kyebando Ravens FC is no longer an entrant (withdrawn): its roster stays as it is.")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Check eligibility again" }).hasAttribute("disabled")).toBe(true);
    expect(screen.getByText(/No entries yet/)).toBeTruthy();
  });

  it("lets a viewer read without decisions", async () => {
    render("roster", { tenantWide: tenantCapabilities(viewer) });
    await rosterLoaded();
    expect(screen.queryByRole("button", { name: "Approve" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Check eligibility again" })).toBeNull();
    expect(screen.getByRole("button", { name: "History" })).toBeTruthy();
  });

  it("lets a competition manager decide at their competition", async () => {
    const requests = render("roster", {
      tenantWide: tenantCapabilities(everyMember),
      atCompetition: manager,
      answers: {
        [`POST ${rosterPath}/approve`]: { status: 200, body: { ...kestrelsRoster, status: "APPROVED", version: 6 } },
      },
    });
    await rosterLoaded();
    fireEvent.click(screen.getByRole("button", { name: "Approve" }));
    press("Approve");
    await sent(requests, "POST", `${rosterPath}/approve`);
  });

  it("is 'Page not found' for an unknown roster", async () => {
    render("roster", { answers: { [`GET ${rosterPath}`]: { status: 404, body: problem("ROSTER_NOT_FOUND", 404) } } });
    expect(await screen.findByText(/Page not found/i)).toBeTruthy();
  });
});

describe("after Lock all", () => {
  it("gives the focus to the list, since its own button is disabled", async () => {
    let locked = false;
    const after = () => rosterList.map((item) => (item.status === "APPROVED" ? { ...item, status: "LOCKED" as const } : item));
    render("tab", {
      answers: {
        [`GET ${rostersPath}`]: () => ({ status: 200, body: { items: locked ? after() : rosterList } }),
        [`POST ${rostersPath}/lock`]: () => {
          locked = true;
          return { status: 200, body: { items: after() } };
        },
      },
    });
    const button = await screen.findByRole("button", { name: "Lock all approved rosters" });
    await waitFor(() => expect(button.hasAttribute("disabled")).toBe(false));
    button.focus();
    fireEvent.click(button);
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Lock all" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement?.id).toBe("rosters-list"));
  });
});
