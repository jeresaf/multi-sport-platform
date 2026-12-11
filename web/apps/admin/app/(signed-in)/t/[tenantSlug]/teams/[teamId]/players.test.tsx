// Registry → Teams → a team → Players (S08-T5a1; D5, D17, D20): the current players with number, position named from
// the definition, since, loan and status; past players with their days and end reason; suspend (reason required),
// reinstate (reason optional), end (reason, last day, note) and "added in error" for a past membership, each sending
// the version it opened on; a conflict offers Reload; a viewer sees no change control, a read-only tenant sees them
// disabled with the reason; a disbanded team says its players stay members.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities } from "@/test/capabilities";
import { akello, mukasa, ochieng, okot, ssekandi } from "@/test/memberships";
import { fakeApi, problem, renderWithQuery, type Answers, type RecordedRequest } from "@/test/render";
import { ringball } from "@/test/sport-definitions";
import { created, meteors, team, teamAnswers } from "@/test/teams";
import TenantWorkspaceLayout from "../../layout";
import type { Team } from "../teams-data";
import TeamPage from "./page";

const navigation = vi.hoisted(() => ({ teamId: "", search: "tab=players" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: navigation.teamId }),
  usePathname: () => `/t/kmsa/teams/${navigation.teamId}`,
  useSearchParams: () => new URLSearchParams(navigation.search),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const reads = ["team.read", "sport.read", "tenant.settings.read", "person.read", "player_membership.read"];
const changes = ["player_membership.suspend", "player_membership.reinstate", "player_membership.end"];
const registrar = [...reads, ...changes];
const listPath = `/api/admin/v1/teams/${meteors.id}/player-memberships`;
const membershipPath = (id: string, change: string) => `${listPath}/${id}/${change}`;

function open(capabilities: Parameters<typeof teamAnswers>[0] = registrar, answers: Answers = {}, shown: Team = meteors) {
  navigation.teamId = shown.id;
  const requests = fakeApi({
    ...teamAnswers(capabilities),
    [`GET /api/admin/v1/teams/${shown.id}`]: { status: 200, body: shown },
    [`GET /api/admin/v1/teams/${shown.id}/status-changes`]: { status: 200, body: { items: [created] } },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    [`GET /api/admin/v1/teams/${shown.id}/player-memberships`]: (request) => ({
      status: 200,
      body: { items: request.search.includes("status=ENDED") ? [okot, mukasa] : [ssekandi, ochieng, akello] },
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
const row = (name: string) => screen.getAllByRole("row").find((item) => within(item).queryByText(name) !== null)!;
const openMenu = (name: string) =>
  fireEvent.pointerDown(screen.getByRole("button", { name: `Change ${name}'s membership` }), {
    button: 0,
    ctrlKey: false,
    pointerType: "mouse",
  });
const choose = async (name: string, item: string) => {
  openMenu(name);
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
const loaded = () => screen.findByText("John Ssekandi");

// 9:00 in Kampala on 11 Dec 2026: the tenant's today.
beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true, now: new Date("2026-12-11T06:00:00Z") });
});

afterEach(() => {
  vi.useRealTimers();
  navigation.search = "tab=players";
  cleanup();
  vi.unstubAllGlobals();
});

describe("Players", () => {
  it("lists the current players with number, position from the definition, since, loan and status", async () => {
    open();
    await loaded();
    const current = within(section("Current players"));
    const john = within(row("John Ssekandi"));
    expect(john.getByText("9")).toBeTruthy();
    // The definition's words (AR-29), not the code.
    expect((await john.findAllByText("Wing ringer")).length).toBeGreaterThan(0);
    expect(john.getAllByText("1 Mar 2026").length).toBeGreaterThan(0);
    const peter = within(row("Peter Ochieng"));
    expect(peter.getAllByText("Suspended").length).toBeGreaterThan(0);
    expect(peter.getAllByText("On loan").length).toBeGreaterThan(0);
    const brenda = within(row("Brenda Akello"));
    expect(brenda.getByText("Minor")).toBeTruthy();
    expect(brenda.getAllByText("None").length).toBeGreaterThan(0);
    // The API's order is kept: numbers first, then names.
    expect(current.getAllByRole("link").map((link) => link.textContent)).toEqual([
      "John Ssekandi",
      "Peter Ochieng",
      "Brenda Akello",
    ]);
    expect(current.getByRole("link", { name: "John Ssekandi" }).getAttribute("href")).toBe(
      `/t/kmsa/people/${ssekandi.person.id}`,
    );
  });

  it("lists past players with their days and why each ended, a void one as added in error", async () => {
    open();
    await loaded();
    const past = within(section("Past players"));
    expect(past.getAllByText("1 Feb 2025 to 30 Jun 2026").length).toBeGreaterThan(0);
    expect(past.getAllByText("Released").length).toBeGreaterThan(0);
    expect(past.getAllByText("Added in error").length).toBeGreaterThan(0);
    // A void membership takes no further change; a past one can still be marked as added in error.
    expect(screen.queryByRole("button", { name: "Change Ivan Mukasa's membership" })).toBeNull();
    expect(screen.getByRole("button", { name: "Change Peter Ochieng Okot's membership" })).toBeTruthy();
  });

  it("says when the team has no players", async () => {
    open(registrar, { [`GET ${listPath}`]: { status: 200, body: { items: [] } } });
    expect(await screen.findByText("Mutundwe Meteors FC has no players yet.")).toBeTruthy();
  });

  it("names people without links when the user can't read people", async () => {
    open(registrar.filter((action) => action !== "person.read"));
    await loaded();
    expect(within(section("Current players")).queryAllByRole("link")).toHaveLength(0);
  });

  it("says a disbanded team's players stay members", async () => {
    open(registrar, {}, team({ status: "DISBANDED" }));
    expect(
      await screen.findByText("Mutundwe Meteors FC is disbanded. Its players stay members until each membership is ended."),
    ).toBeTruthy();
  });

  it("offers each status's moves: suspend or end an active member, reinstate or end a suspended one", async () => {
    open();
    await loaded();
    openMenu("John Ssekandi");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual(["Suspend", "End membership"]);
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("menu")).toBeNull());
    openMenu("Peter Ochieng");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual([
      "Reinstate",
      "End membership",
    ]);
  });

  it.each(["Cancel", "Escape"])("gives the focus back to the row's menu after %s", async (how) => {
    open();
    await loaded();
    const trigger = screen.getByRole("button", { name: "Change John Ssekandi's membership" });
    trigger.focus();
    const dialog = await choose("John Ssekandi", "Suspend");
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
      [`POST ${membershipPath(ssekandi.id, "suspend")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("John Ssekandi", "Suspend");
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    expect(await dialog.findByText(/Give a reason/)).toBeTruthy();
    const readsBefore = listReads(requests);
    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "Registration fee unpaid" } });
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    const sent = await posted(requests, membershipPath(ssekandi.id, "suspend"));
    expect(sent.headers.get("If-Match")).toBe('"3"');
    expect(sent.body).toEqual({ reason: "Registration fee unpaid" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(screen.getByRole("status").textContent).toBe("John Ssekandi: suspended.");
    // Both lists are read again.
    await waitFor(() => expect(listReads(requests)).toBeGreaterThanOrEqual(readsBefore + 2));
  });

  it("reinstates without a reason when none is given", async () => {
    const requests = open(registrar, {
      [`POST ${membershipPath(ochieng.id, "reinstate")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("Peter Ochieng", "Reinstate");
    expect(dialog.getByLabelText("Reason (optional)")).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Reinstate" }));
    const sent = await posted(requests, membershipPath(ochieng.id, "reinstate"));
    expect(sent.headers.get("If-Match")).toBe('"7"');
    expect(sent.body).toEqual({ reason: null });
  });

  it("ends a membership with its reason, last day and note, then focuses Past players", async () => {
    const requests = open(registrar, {
      [`POST ${membershipPath(ssekandi.id, "end")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("John Ssekandi", "End membership");
    // Today in the tenant's zone by default.
    const lastDay = dialog.getByLabelText("Last day as a member") as HTMLInputElement;
    expect(lastDay.value).toBe("2026-12-11");
    const reasons = dialog.getByLabelText("Why it ends") as HTMLSelectElement;
    expect([...reasons.options].map((option) => option.textContent)).toEqual([
      "Choose a reason",
      "Released",
      "Transferred out",
      "Contract expired",
      "Retired",
      "Loan returned",
      "Other",
      "Added in error",
    ]);
    fireEvent.click(dialog.getByRole("button", { name: "End membership" }));
    expect(await dialog.findByText("Choose why the membership ends.")).toBeTruthy();

    fireEvent.change(reasons, { target: { value: "TRANSFERRED_OUT" } });
    fireEvent.change(lastDay, { target: { value: "2026-11-30" } });
    fireEvent.change(dialog.getByLabelText("Note (optional)"), { target: { value: "Moved to Bukoto Comets FC" } });
    fireEvent.click(dialog.getByRole("button", { name: "End membership" }));
    const sent = await posted(requests, membershipPath(ssekandi.id, "end"));
    expect(sent.headers.get("If-Match")).toBe('"3"');
    expect(sent.body).toEqual({ endReason: "TRANSFERRED_OUT", endDate: "2026-11-30", note: "Moved to Bukoto Comets FC" });
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { name: "Past players" })));
    expect(screen.getByRole("status").textContent).toBe("John Ssekandi: membership ended.");
  });

  it("checks the last day and asks for a note with Other, before sending", async () => {
    const requests = open();
    await loaded();
    const dialog = await choose("John Ssekandi", "End membership");
    fireEvent.change(dialog.getByLabelText("Why it ends"), { target: { value: "OTHER" } });
    fireEvent.change(dialog.getByLabelText("Last day as a member"), { target: { value: "2026-02-28" } });
    fireEvent.click(dialog.getByRole("button", { name: "End membership" }));
    expect(await dialog.findByText('Say why: "Other" needs a note.')).toBeTruthy();
    expect(dialog.getByText("The last day can't be before the membership started (1 Mar 2026).")).toBeTruthy();
    fireEvent.change(dialog.getByLabelText("Last day as a member"), { target: { value: "2026-12-12" } });
    fireEvent.click(dialog.getByRole("button", { name: "End membership" }));
    expect(await dialog.findByText("The last day can't be after today.")).toBeTruthy();
    expect(requests.some((request) => request.method === "POST")).toBe(false);
  });

  it("voids an open membership added in error without asking for a last day", async () => {
    const requests = open(registrar, {
      [`POST ${membershipPath(ochieng.id, "end")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("Peter Ochieng", "End membership");
    fireEvent.change(dialog.getByLabelText("Why it ends"), { target: { value: "ADDED_IN_ERROR" } });
    expect(dialog.queryByLabelText("Last day as a member")).toBeNull();
    // The dialog names what it does now (review #156 R3).
    expect(dialog.getByRole("heading", { name: "Added in error: Peter Ochieng" })).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Mark as added in error" }));
    const sent = await posted(requests, membershipPath(ochieng.id, "end"));
    expect(sent.body).toEqual({ endReason: "ADDED_IN_ERROR", endDate: null, note: null });
  });

  it("marks a past membership as added in error, keeping its last day, then focuses Past players", async () => {
    const requests = open(registrar, {
      [`POST ${membershipPath(okot.id, "end")}`]: { status: 200, body: {} },
    });
    await loaded();
    const dialog = await choose("Peter Ochieng Okot", "Mark as added in error");
    expect(dialog.getByText(/1 Feb 2025 to 30 Jun 2026/)).toBeTruthy();
    fireEvent.change(dialog.getByLabelText("Note (optional)"), { target: { value: "Recorded for the wrong team" } });
    fireEvent.click(dialog.getByRole("button", { name: "Mark as added in error" }));
    const sent = await posted(requests, membershipPath(okot.id, "end"));
    expect(sent.headers.get("If-Match")).toBe('"4"');
    expect(sent.body).toEqual({ endReason: "ADDED_IN_ERROR", endDate: null, note: "Recorded for the wrong team" });
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("heading", { name: "Past players" })));
  });

  it("shows a refused last day under its field and keeps the dialog open", async () => {
    open(registrar, {
      [`POST ${membershipPath(ssekandi.id, "end")}`]: {
        status: 422,
        body: problem("PLAYER_MEMBERSHIP_DATES_INVALID", 422, {
          errors: [{ field: "endDate", code: "PLAYER_MEMBERSHIP_DATES_INVALID" }],
        }),
      },
    });
    await loaded();
    const dialog = await choose("John Ssekandi", "End membership");
    fireEvent.change(dialog.getByLabelText("Why it ends"), { target: { value: "RELEASED" } });
    fireEvent.click(dialog.getByRole("button", { name: "End membership" }));
    await waitFor(() =>
      expect(dialog.getByLabelText("Last day as a member").getAttribute("aria-invalid")).toBe("true"),
    );
    expect(screen.getByRole("dialog")).toBeTruthy();
  });

  it("offers Reload after a concurrency conflict and reads the players again", async () => {
    const requests = open(registrar, {
      [`POST ${membershipPath(ssekandi.id, "suspend")}`]: {
        status: 409,
        body: problem("PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT", 409),
      },
    });
    await loaded();
    const dialog = await choose("John Ssekandi", "Suspend");
    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "Registration fee unpaid" } });
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    const reload = await dialog.findByRole("button", { name: /Reload/ });
    const readsBefore = listReads(requests);
    fireEvent.click(reload);
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(listReads(requests)).toBeGreaterThan(readsBefore));
  });

  it("offers only the moves whose action the user holds", async () => {
    // Suspend and reinstate without end (review #156 R1): no End membership item, and no menu on past rows.
    open([...reads, "player_membership.suspend", "player_membership.reinstate"]);
    await loaded();
    openMenu("John Ssekandi");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual(["Suspend"]);
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("menu")).toBeNull());
    openMenu("Peter Ochieng");
    expect((await screen.findAllByRole("menuitem")).map((item) => item.textContent)).toEqual(["Reinstate"]);
    expect(screen.queryByRole("button", { name: "Change Peter Ochieng Okot's membership" })).toBeNull();
  });

  it("gives a viewer the lists without a change control", async () => {
    open(reads);
    await loaded();
    expect(screen.queryAllByRole("button", { name: /membership$/ })).toHaveLength(0);
  });

  it("disables the changes with the reason in a read-only tenant", async () => {
    open(readOnlyCapabilities(reads, changes));
    await loaded();
    const menu = screen.getByRole("button", { name: "Change John Ssekandi's membership" }) as HTMLButtonElement;
    expect(menu.disabled).toBe(true);
    const note = document.getElementById(menu.getAttribute("aria-describedby")!);
    expect(note?.textContent).toMatch(/read-only/i);
  });
});
