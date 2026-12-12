// Registry → Teams → a team → Staff (S08-T5b1; D10, D17, D20): the current staff in role order with the role named
// from the definition, since and status, one row per role a person holds; past staff with their days and end reason;
// suspend (reason required), reinstate (reason optional), end (reason without "Loan returned", last day, note) and
// "added in error" for a past assignment, each sending the version it opened on; a conflict offers Reload; a viewer
// sees no change control, a read-only tenant sees them disabled with the reason; a disbanded team says its staff stay.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities } from "@/test/capabilities";
import { fakeApi, problem, renderWithQuery, type Answers, type RecordedRequest } from "@/test/render";
import { ringball } from "@/test/sport-definitions";
import { akurut, ekwaro, mwesigwaCoach, mwesigwaKit, opoka } from "@/test/staff-assignments";
import { created, meteors, team, teamAnswers } from "@/test/teams";
import TenantWorkspaceLayout from "../../layout";
import type { Team } from "../teams-data";
import TeamPage from "./page";

const navigation = vi.hoisted(() => ({ teamId: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: navigation.teamId }),
  usePathname: () => `/t/kmsa/teams/${navigation.teamId}`,
  useSearchParams: () => new URLSearchParams("tab=staff"),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const reads = ["team.read", "sport.read", "tenant.settings.read", "person.read", "staff_assignment.read"];
const changes = ["staff_assignment.suspend", "staff_assignment.reinstate", "staff_assignment.end"];
const registrar = [...reads, ...changes];
const listPath = `/api/admin/v1/teams/${meteors.id}/staff-assignments`;
// Labels the codes' words can't give (review #159 R1): a row named "Lead trainer" read the definition (AR-29).
const definition = {
  ...ringball,
  staffRoles: [
    { code: "HEAD_COACH", label: "Lead trainer" },
    { code: "KIT_KEEPER", label: "Equipment steward" },
  ],
};
const assignmentPath = (id: string, change: string) => `${listPath}/${id}/${change}`;

function open(capabilities: Parameters<typeof teamAnswers>[0] = registrar, answers: Answers = {}, shown: Team = meteors) {
  navigation.teamId = shown.id;
  const requests = fakeApi({
    ...teamAnswers(capabilities),
    [`GET /api/admin/v1/teams/${shown.id}`]: { status: 200, body: shown },
    [`GET /api/admin/v1/teams/${shown.id}/status-changes`]: { status: 200, body: { items: [created] } },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: definition },
    [`GET /api/admin/v1/teams/${shown.id}/staff-assignments`]: (request) => ({
      status: 200,
      body: { items: request.search.includes("status=ENDED") ? [akurut, ekwaro] : [mwesigwaCoach, mwesigwaKit, opoka] },
    }),
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <TeamPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const section = (title: string) => screen.getByRole("heading", { level: 3, name: title }).closest("section")!;
const menuName = (name: string, role: string) => `Change ${name}'s assignment as ${role}`;
const openMenu = (name: string, role: string) =>
  fireEvent.pointerDown(screen.getByRole("button", { name: menuName(name, role) }), {
    button: 0,
    ctrlKey: false,
    pointerType: "mouse",
  });
const choose = async (name: string, role: string, item: string) => {
  openMenu(name, role);
  fireEvent.click(await screen.findByRole("menuitem", { name: item }));
  return within(await screen.findByRole("dialog"));
};
const posted = async (requests: RecordedRequest[], path: string) => {
  let found: RecordedRequest | undefined;
  await waitFor(() => {
    found = requests.find((request) => request.method === "POST" && request.path === path);
    expect(found).toBeTruthy();
  });
  return found!;
};
const listReads = (requests: RecordedRequest[]) =>
  requests.filter((request) => request.method === "GET" && request.path === listPath).length;
// The roles are named once the definition is read (its labels differ from the codes' words).
const loaded = async () => {
  await screen.findByText("Denis Opoka");
  await waitFor(() => expect(screen.getAllByText("Lead trainer").length).toBeGreaterThan(0));
};

// 9:00 in Kampala on 11 Dec 2026: the tenant's today.
beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true, now: new Date("2026-12-11T06:00:00Z") });
});

afterEach(() => {
  vi.useRealTimers();
  cleanup();
  vi.unstubAllGlobals();
});

describe("Staff", () => {
  it("lists the current staff in the API's role order, each role a person holds on its own row", async () => {
    open();
    await loaded();
    const current = within(section("Current staff"));
    // The definition's words (AR-29), not the codes.
    const rows = current.getAllByRole("row").slice(1);
    expect(rows.map((row) => within(row).getByRole("link").textContent)).toEqual([
      "Charles Mwesigwa",
      "Charles Mwesigwa",
      "Denis Opoka",
    ]);
    expect(within(rows[0]!).getAllByText("Lead trainer").length).toBeGreaterThan(0);
    expect(within(rows[0]!).getAllByText("15 Jan 2026").length).toBeGreaterThan(0);
    expect(within(rows[1]!).getAllByText("Equipment steward").length).toBeGreaterThan(0);
    expect(within(rows[2]!).getAllByText("Suspended").length).toBeGreaterThan(0);
    expect(current.getAllByRole("link")[0]!.getAttribute("href")).toBe(`/t/kmsa/people/${mwesigwaCoach.person.id}`);
  });

  it("writes a role's code as words while the definition can't be read", async () => {
    open(registrar, {
      "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) },
    });
    await screen.findByText("Denis Opoka");
    expect(screen.getByRole("button", { name: menuName("Charles Mwesigwa", "Head coach") })).toBeTruthy();
    expect(screen.queryAllByText("Lead trainer")).toHaveLength(0);
  });

  it("lists past staff with role, days and why each ended, a void one as added in error", async () => {
    open();
    await loaded();
    const past = within(section("Past staff"));
    expect(past.getAllByText("10 Jan 2025 to 31 Dec 2025").length).toBeGreaterThan(0);
    expect(past.getAllByText("Contract expired").length).toBeGreaterThan(0);
    expect(past.getAllByText("Added in error").length).toBeGreaterThan(0);
    // A void assignment takes no further change; a past one can still be marked as added in error.
    expect(screen.queryByRole("button", { name: menuName("Richard Ekwaro", "Lead trainer") })).toBeNull();
    expect(screen.getByRole("button", { name: menuName("Florence Akurut", "Equipment steward") })).toBeTruthy();
  });

  it("says when the team has no staff", async () => {
    open(registrar, { [`GET ${listPath}`]: { status: 200, body: { items: [] } } });
    expect(await screen.findByText("Mutundwe Meteors FC has no staff yet.")).toBeTruthy();
  });

  it("names people without links when the user can't read people", async () => {
    open(registrar.filter((action) => action !== "person.read"));
    await loaded();
    expect(within(section("Current staff")).queryAllByRole("link")).toHaveLength(0);
  });

  it("says a disbanded team's staff stay assigned", async () => {
    open(registrar, {}, team({ status: "DISBANDED" }));
    expect(
      await screen.findByText("Mutundwe Meteors FC is disbanded. Its staff stay assigned until each assignment is ended."),
    ).toBeTruthy();
  });

  it("offers each status's moves: suspend or end an active assignment, reinstate or end a suspended one", async () => {
    open();
    await loaded();
    openMenu("Charles Mwesigwa", "Lead trainer");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual(["Suspend", "End assignment"]);
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("menu")).toBeNull());
    openMenu("Denis Opoka", "Equipment steward");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual([
      "Reinstate",
      "End assignment",
    ]);
  });

  it.each(["Cancel", "Escape"])("gives the focus back to the row's menu after %s", async (how) => {
    open();
    await loaded();
    const trigger = screen.getByRole("button", { name: menuName("Charles Mwesigwa", "Lead trainer") });
    trigger.focus();
    const dialog = await choose("Charles Mwesigwa", "Lead trainer", "Suspend");
    if (how === "Cancel") {
      fireEvent.click(dialog.getByRole("button", { name: "Cancel" }));
    } else {
      fireEvent.keyDown(screen.getByRole("dialog"), { key: "Escape" });
    }
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(trigger));
  });

  it("asks for a reason before suspending, then sends it with the version the dialog opened on", async () => {
    const requests = open(registrar, {
      [`POST ${assignmentPath(mwesigwaKit.id, "suspend")}`]: { status: 200, body: {} },
    });
    await loaded();
    // The person's second role: the dialog names it.
    const dialog = await choose("Charles Mwesigwa", "Equipment steward", "Suspend");
    expect(dialog.getByRole("heading", { name: "Suspend: Charles Mwesigwa (Equipment steward)" })).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    expect(await dialog.findByText(/Give a reason/)).toBeTruthy();
    const readsBefore = listReads(requests);
    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "Registration fee unpaid" } });
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    const sent = await posted(requests, assignmentPath(mwesigwaKit.id, "suspend"));
    expect(sent.headers.get("If-Match")).toBe('"1"');
    expect(sent.body).toEqual({ reason: "Registration fee unpaid" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(screen.getByRole("status").textContent).toBe("Charles Mwesigwa (Equipment steward): suspended.");
    // Both lists are read again.
    await waitFor(() => expect(listReads(requests)).toBeGreaterThanOrEqual(readsBefore + 2));
  });

  it("reinstates without a reason when none is given", async () => {
    const requests = open(registrar, {
      [`POST ${assignmentPath(opoka.id, "reinstate")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("Denis Opoka", "Equipment steward", "Reinstate");
    expect(dialog.getByLabelText("Reason (optional)")).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Reinstate" }));
    const sent = await posted(requests, assignmentPath(opoka.id, "reinstate"));
    expect(sent.headers.get("If-Match")).toBe('"5"');
    expect(sent.body).toEqual({ reason: null });
  });

  it("ends an assignment with its reason, last day and note, then focuses Past staff", async () => {
    const requests = open(registrar, {
      [`POST ${assignmentPath(mwesigwaCoach.id, "end")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("Charles Mwesigwa", "Lead trainer", "End assignment");
    // He also holds another role here: the assignment moves, not the person (pre-review).
    expect(dialog.getByText(/Since 15 Jan 2026\. The assignment moves to the team's past staff/)).toBeTruthy();
    // Today in the tenant's zone by default.
    const lastDay = dialog.getByLabelText("Last day on the staff") as HTMLInputElement;
    expect(lastDay.value).toBe("2026-12-11");
    const reasons = dialog.getByLabelText("Why it ends") as HTMLSelectElement;
    // Staff aren't loaned: no "Loan returned".
    expect([...reasons.options].map((option) => option.textContent)).toEqual([
      "Choose a reason",
      "Released",
      "Transferred out",
      "Contract expired",
      "Retired",
      "Other",
      "Added in error",
    ]);
    fireEvent.click(dialog.getByRole("button", { name: "End assignment" }));
    expect(await dialog.findByText("Choose why the assignment ends.")).toBeTruthy();

    fireEvent.change(reasons, { target: { value: "CONTRACT_EXPIRED" } });
    fireEvent.change(lastDay, { target: { value: "2026-11-30" } });
    fireEvent.change(dialog.getByLabelText("Note (optional)"), { target: { value: "Season contract" } });
    fireEvent.click(dialog.getByRole("button", { name: "End assignment" }));
    const sent = await posted(requests, assignmentPath(mwesigwaCoach.id, "end"));
    expect(sent.headers.get("If-Match")).toBe('"2"');
    expect(sent.body).toEqual({ endReason: "CONTRACT_EXPIRED", endDate: "2026-11-30", note: "Season contract" });
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { name: "Past staff" })));
    expect(screen.getByRole("status").textContent).toBe("Charles Mwesigwa (Lead trainer): assignment ended.");
  });

  it("checks the last day and asks for a note with Other, before sending", async () => {
    const requests = open();
    await loaded();
    const dialog = await choose("Charles Mwesigwa", "Lead trainer", "End assignment");
    fireEvent.change(dialog.getByLabelText("Why it ends"), { target: { value: "OTHER" } });
    fireEvent.change(dialog.getByLabelText("Last day on the staff"), { target: { value: "2026-01-14" } });
    fireEvent.click(dialog.getByRole("button", { name: "End assignment" }));
    expect(await dialog.findByText('Say why: "Other" needs a note.')).toBeTruthy();
    expect(dialog.getByText("The last day can't be before the assignment started (15 Jan 2026).")).toBeTruthy();
    fireEvent.change(dialog.getByLabelText("Last day on the staff"), { target: { value: "2026-12-12" } });
    fireEvent.click(dialog.getByRole("button", { name: "End assignment" }));
    expect(await dialog.findByText("The last day can't be after today.")).toBeTruthy();
    expect(requests.some((request) => request.method === "POST")).toBe(false);
  });

  it("voids an open assignment added in error without asking for a last day", async () => {
    const requests = open(registrar, {
      [`POST ${assignmentPath(opoka.id, "end")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("Denis Opoka", "Equipment steward", "End assignment");
    fireEvent.change(dialog.getByLabelText("Why it ends"), { target: { value: "ADDED_IN_ERROR" } });
    expect(dialog.queryByLabelText("Last day on the staff")).toBeNull();
    expect(dialog.getByRole("heading", { name: "Added in error: Denis Opoka (Equipment steward)" })).toBeTruthy();
    expect(dialog.getByText(/puts no one on the staff, on any day/)).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Mark as added in error" }));
    const sent = await posted(requests, assignmentPath(opoka.id, "end"));
    expect(sent.body).toEqual({ endReason: "ADDED_IN_ERROR", endDate: null, note: null });
  });

  it("marks a past assignment as added in error, keeping its last day, then focuses Past staff", async () => {
    const requests = open(registrar, {
      [`POST ${assignmentPath(akurut.id, "end")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("Florence Akurut", "Equipment steward", "Mark as added in error");
    expect(dialog.getByText(/10 Jan 2025 to 31 Dec 2025/)).toBeTruthy();
    fireEvent.change(dialog.getByLabelText("Note (optional)"), { target: { value: "Recorded for the wrong team" } });
    fireEvent.click(dialog.getByRole("button", { name: "Mark as added in error" }));
    const sent = await posted(requests, assignmentPath(akurut.id, "end"));
    expect(sent.headers.get("If-Match")).toBe('"3"');
    expect(sent.body).toEqual({ endReason: "ADDED_IN_ERROR", endDate: null, note: "Recorded for the wrong team" });
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { name: "Past staff" })));
  });

  it("shows a refused last day under its field and keeps the dialog open", async () => {
    open(registrar, {
      [`POST ${assignmentPath(mwesigwaCoach.id, "end")}`]: {
        status: 422,
        body: problem("STAFF_ASSIGNMENT_DATES_INVALID", 422, {
          errors: [{ field: "endDate", code: "STAFF_ASSIGNMENT_DATES_INVALID" }],
        }),
      },
    });
    await loaded();
    const dialog = await choose("Charles Mwesigwa", "Lead trainer", "End assignment");
    fireEvent.change(dialog.getByLabelText("Why it ends"), { target: { value: "RELEASED" } });
    fireEvent.click(dialog.getByRole("button", { name: "End assignment" }));
    await waitFor(() =>
      expect(dialog.getByLabelText("Last day on the staff").getAttribute("aria-invalid")).toBe("true"),
    );
    expect(screen.getByRole("dialog")).toBeTruthy();
  });

  it("offers Reload after a concurrency conflict and reads the staff again", async () => {
    const requests = open(registrar, {
      [`POST ${assignmentPath(mwesigwaCoach.id, "suspend")}`]: {
        status: 409,
        body: problem("STAFF_ASSIGNMENT_CONCURRENCY_CONFLICT", 409),
      },
    });
    await loaded();
    const dialog = await choose("Charles Mwesigwa", "Lead trainer", "Suspend");
    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "Registration fee unpaid" } });
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    const reload = await dialog.findByRole("button", { name: /Reload/ });
    const readsBefore = listReads(requests);
    fireEvent.click(reload);
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(listReads(requests)).toBeGreaterThan(readsBefore));
  });

  it("offers only the moves whose action the user holds", async () => {
    open([...reads, "staff_assignment.suspend", "staff_assignment.reinstate"]);
    await loaded();
    openMenu("Charles Mwesigwa", "Lead trainer");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual(["Suspend"]);
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("menu")).toBeNull());
    openMenu("Denis Opoka", "Equipment steward");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual(["Reinstate"]);
    expect(screen.queryByRole("button", { name: menuName("Florence Akurut", "Equipment steward") })).toBeNull();
  });

  it("gives a viewer the lists without a change control", async () => {
    open(reads);
    await loaded();
    expect(screen.queryAllByRole("button", { name: /assignment as/ })).toHaveLength(0);
  });

  it("disables the changes with the reason in a read-only tenant", async () => {
    open(readOnlyCapabilities(reads, changes));
    await loaded();
    const menu = screen.getByRole("button", { name: menuName("Charles Mwesigwa", "Lead trainer") }) as HTMLButtonElement;
    expect(menu.disabled).toBe(true);
    const note = document.getElementById(menu.getAttribute("aria-describedby")!);
    expect(note?.textContent).toMatch(/read-only/i);
  });

  it("links Add staff for holders of the create and the candidate search", async () => {
    open([...registrar, "staff_assignment.create", "staff_assignment.candidates"]);
    await loaded();
    expect(screen.getByRole("link", { name: "Add staff" }).getAttribute("href")).toBe(`/t/kmsa/teams/${meteors.id}/staff/new`);
  });

  it.each(["DISBANDED", "ARCHIVED"] as const)("says a %s team's Add staff records past staff only", async (status) => {
    open([...registrar, "staff_assignment.create", "staff_assignment.candidates"], {}, team({ status }));
    await loaded();
    expect(screen.getByRole("link", { name: "Add staff" })).toBeTruthy();
    expect(screen.getByText("Only past staff can be added.")).toBeTruthy();
  });

  it("offers no Add staff without the create", async () => {
    open([...registrar, "staff_assignment.candidates"]);
    await loaded();
    expect(screen.queryByRole("link", { name: "Add staff" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Add staff" })).toBeNull();
  });

  it("disables Add staff with the reason in a read-only tenant", async () => {
    open(readOnlyCapabilities(reads, ["staff_assignment.create", "staff_assignment.candidates"]));
    await loaded();
    const add = screen.getByRole("button", { name: "Add staff" }) as HTMLButtonElement;
    expect(add.disabled).toBe(true);
    expect(document.getElementById(add.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
  });
});
