// The roster editor on the competition's door (S09 T6d2a, D9, D10, D21): adding the team's players one at a time with
// their number and position (only what differs from the membership is sent), the refusals beside their fields (who
// wears a number, which team holds a player), changing and removing an entry, submitting from the version shown (and
// a refusal listing the players who aren't eligible), read-only once submitted, a read-only tenant, a viewer and a
// competition manager.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { competitionAnswers, createdStatus, editionDetail, series } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { akelloEntry, draftCandidates, draftRoster, kestrelsRoster, ochiengEntry, rosterEntry } from "@/test/rosters";
import { ringball } from "@/test/sport-definitions";
import TenantWorkspaceLayout from "../../../../layout";
import CompetitionLayout from "../../layout";
import type { Roster } from "../roster-data";
import RosterPage from "./rosters/[rosterId]/page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", editionId: "", rosterId: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({
    tenantSlug: "kmsa",
    competitionId: navigation.competitionId,
    editionId: navigation.editionId,
    rosterId: navigation.rosterId,
  }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}/editions/${navigation.editionId}`,
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read"];
const viewer = [...everyMember, "competition.read", "edition.read", "registration.read", "roster.read"];
const editor = ["roster.candidates", "roster.entry.add", "roster.entry.update", "roster.entry.remove", "roster.submit"];
const manager = [...viewer, ...editor, "roster.eligibility.recheck", "roster.eligibility.override"];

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
const rosterPath = `${editionPath}/rosters/${draftRoster.id}`;

type Options = { roster?: Roster; tenantWide?: TenantCapabilities; atCompetition?: string[]; answers?: Answers };

function render(options: Options = {}) {
  const roster = options.roster ?? draftRoster;
  const tenantWide = options.tenantWide ?? tenantCapabilities(manager);
  navigation.competitionId = series.id;
  navigation.editionId = editionDetail().id;
  navigation.rosterId = roster.id;
  const requests: RecordedRequest[] = fakeApi({
    ...competitionAnswers(tenantWide.actions),
    "GET /api/admin/v1/me/capabilities": capabilities(tenantWide, options.atCompetition ?? []),
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: series },
    [`GET /api/admin/v1/competitions/${series.id}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    [`GET ${editionPath}`]: { status: 200, body: editionDetail() },
    [`GET ${rosterPath}`]: { status: 200, body: roster },
    [`GET ${rosterPath}/candidates`]: { status: 200, body: { onDate: "2027-02-06", items: draftCandidates } },
    [`GET /api/admin/v1/sports/${ringball.variant}`]: { status: 200, body: ringball },
    ...options.answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <RosterPage />
      </CompetitionLayout>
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
const loaded = () => screen.findByRole("heading", { level: 1, name: "Kisaasi Kestrels FC: roster" });
const openMenu = async (name: string, item: string) => {
  fireEvent.pointerDown(screen.getByRole("button", { name: `${name}'s entry` }), { button: 0, ctrlKey: false, pointerType: "mouse" });
  fireEvent.click(await screen.findByRole("menuitem", { name: item }));
};
const announced = () => screen.getAllByRole("status").map((item) => item.textContent);

/** The draft roster with a third entry: big enough to submit. */
const ready: Roster = { ...draftRoster, entries: [...draftRoster.entries, akelloEntry] };
const akelloAdded: Roster = { ...draftRoster, entries: [...draftRoster.entries, rosterEntry({ ...akelloEntry, shirtNumber: "7" })], version: 3 };

afterEach(() => {
  navigation.competitionId = "";
  navigation.editionId = "";
  navigation.rosterId = "";
  cleanup();
  vi.unstubAllGlobals();
});

describe("The roster editor", () => {
  it("offers Add players and Submit on a draft, and says how many entries a submit still needs", async () => {
    render();
    await loaded();
    expect(screen.getByRole("button", { name: "Add players" }).hasAttribute("disabled")).toBe(false);
    const submit = screen.getByRole("button", { name: "Submit roster" });
    expect(submit.hasAttribute("disabled")).toBe(true);
    expect(document.getElementById(submit.getAttribute("aria-describedby")!)?.textContent).toBe(
      "Add 1 more entry to submit: the rules ask for at least 3.",
    );
  });

  it("adds a player with a number of their own, and stays open for the next", async () => {
    const requests = render({ answers: { [`POST ${rosterPath}/entries`]: { status: 200, body: akelloAdded } } });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    const players = within(dialog()).getByRole("group", { name: "Player" });
    expect((await within(players).findByLabelText(/John Ssekandi/)).hasAttribute("disabled")).toBe(true);
    expect(within(players).getByText("Number 9 · Wing ringer · On the roster")).toBeTruthy();
    expect(within(players).getByText("Number 21 · Centre ringer · On loan")).toBeTruthy();
    press("Add to roster");
    expect(await within(dialog()).findByText("Choose a player.")).toBeTruthy();
    fireEvent.click(within(players).getByLabelText(/Brenda Akello/));
    fireEvent.change(within(dialog()).getByLabelText("Shirt number (optional)"), { target: { value: "7" } });
    press("Add to roster");
    const request = await sent(requests, "POST", `${rosterPath}/entries`);
    expect(request.body).toEqual({ personId: akelloEntry.person.id, shirtNumber: "7", position: null });
    await waitFor(() => expect(announced()).toContain("Brenda Akello added to Kisaasi Kestrels FC's roster."));
    expect(screen.getByRole("dialog")).toBeTruthy();
    expect((within(dialog()).getByLabelText("Shirt number (optional)") as HTMLInputElement).value).toBe("");
  });

  it("sends neither number nor position when the membership's are kept", async () => {
    const requests = render({ answers: { [`POST ${rosterPath}/entries`]: { status: 200, body: akelloAdded } } });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Ivan Mukasa/));
    expect((within(dialog()).getByLabelText("Shirt number (optional)") as HTMLInputElement).value).toBe("21");
    expect((within(dialog()).getByLabelText("Position (optional)") as HTMLSelectElement).value).toBe("CENTRE_RINGER");
    press("Add to roster");
    const request = await sent(requests, "POST", `${rosterPath}/entries`);
    expect(request.body).toEqual({ personId: draftCandidates[3]!.person.id, shirtNumber: null, position: null });
  });

  it("says who wears a taken number beside the field", async () => {
    render({
      answers: {
        [`POST ${rosterPath}/entries`]: {
          status: 409,
          body: problem("ROSTER_SHIRT_NUMBER_TAKEN", 409, {
            heldBy: { rosterId: draftRoster.id, entryId: ochiengEntry.id, name: "Peter Ochieng" },
          }),
        },
      },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Brenda Akello/));
    fireEvent.change(within(dialog()).getByLabelText("Shirt number (optional)"), { target: { value: "15" } });
    press("Add to roster");
    expect(
      await within(dialog()).findByText("Peter Ochieng wears 15. Choose another number: an empty field takes the membership's."),
    ).toBeTruthy();
    expect(within(dialog()).queryByRole("alert")).toBeNull();
  });

  it("says an empty number or position keeps the membership's, and sends neither when cleared", async () => {
    const requests = render({ answers: { [`POST ${rosterPath}/entries`]: { status: 200, body: akelloAdded } } });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Ivan Mukasa/));
    expect(within(dialog()).getByText("The membership's number is 21: an empty field keeps it. This roster's may differ.")).toBeTruthy();
    expect(within(dialog()).getByRole("option", { name: "The membership's: Centre ringer" })).toBeTruthy();
    fireEvent.change(within(dialog()).getByLabelText("Shirt number (optional)"), { target: { value: "" } });
    fireEvent.change(within(dialog()).getByLabelText(/^Position/), { target: { value: "" } });
    press("Add to roster");
    const request = await sent(requests, "POST", `${rosterPath}/entries`);
    expect(request.body).toEqual({ personId: draftCandidates[3]!.person.id, shirtNumber: null, position: null });
  });

  it("puts an unknown position beside its field, and a full roster under the alert", async () => {
    render({
      answers: {
        [`POST ${rosterPath}/entries`]: { status: 422, body: problem("ROSTER_POSITION_UNKNOWN", 422) },
      },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Brenda Akello/));
    press("Add to roster");
    expect(await within(dialog()).findByText("Choose one of the sport's positions, or none.")).toBeTruthy();
    expect(within(dialog()).queryByRole("alert")).toBeNull();
  });

  it("says the rules' maximum when the roster filled up meanwhile", async () => {
    render({ answers: { [`POST ${rosterPath}/entries`]: { status: 409, body: problem("ROSTER_FULL", 409) } } });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Brenda Akello/));
    press("Add to roster");
    expect(await within(dialog()).findByRole("alert")).toBeTruthy();
    expect(within(dialog()).getByText("The rules allow at most 12 entries: remove one first.")).toBeTruthy();
  });

  it("disables Add players without the action that reads the team's players", async () => {
    render({ tenantWide: tenantCapabilities(manager.filter((action) => action !== "roster.candidates")) });
    await loaded();
    expect(screen.getByRole("button", { name: "Add players" }).hasAttribute("disabled")).toBe(true);
  });

  it("names the team holding a player on another roster of the edition", async () => {
    render({
      answers: {
        [`POST ${rosterPath}/entries`]: {
          status: 409,
          body: problem("ROSTER_PERSON_ON_ANOTHER_ROSTER", 409, {
            heldBy: { rosterId: "0199a3f0-0000-7000-8000-000000000d02", entryId: null, name: "Ntinda Swifts FC" },
          }),
        },
      },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Brenda Akello/));
    press("Add to roster");
    expect(await within(dialog()).findByText(/Brenda Akello is already on Ntinda Swifts FC's roster in this edition\./)).toBeTruthy();
  });

  it("says why a full roster takes no one, and disables Add players", async () => {
    render({ roster: { ...draftRoster, limits: { ...draftRoster.limits, max: 2 } } });
    await loaded();
    const add = screen.getByRole("button", { name: "Add players" });
    expect(add.hasAttribute("disabled")).toBe(true);
    expect(document.getElementById(add.getAttribute("aria-describedby")!)?.textContent).toMatch(
      /^The roster is full: the rules allow at most 2 entries\./,
    );
  });

  it("changes an entry's number and position for this roster", async () => {
    const path = `${rosterPath}/entries/${ochiengEntry.id}`;
    const requests = render({ answers: { [`PUT ${path}`]: { status: 200, body: draftRoster } } });
    await loaded();
    await openMenu("Peter Ochieng", "Number and position");
    expect((within(dialog()).getByLabelText("Shirt number (optional)") as HTMLInputElement).value).toBe("15");
    fireEvent.change(within(dialog()).getByLabelText("Shirt number (optional)"), { target: { value: "10" } });
    fireEvent.change(within(dialog()).getByLabelText("Position (optional)"), { target: { value: "" } });
    press("Save");
    const request = await sent(requests, "PUT", path);
    expect(request.body).toEqual({ shirtNumber: "10", position: null });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(announced()).toContain("Peter Ochieng's entry saved.");
  });

  it("offers none when a changed number is taken", async () => {
    const path = `${rosterPath}/entries/${ochiengEntry.id}`;
    render({
      answers: {
        [`PUT ${path}`]: {
          status: 409,
          body: problem("ROSTER_SHIRT_NUMBER_TAKEN", 409, {
            heldBy: { rosterId: draftRoster.id, entryId: draftRoster.entries[0]!.id, name: "John Ssekandi" },
          }),
        },
      },
    });
    await loaded();
    await openMenu("Peter Ochieng", "Number and position");
    fireEvent.change(within(dialog()).getByLabelText("Shirt number (optional)"), { target: { value: "9" } });
    press("Save");
    expect(await within(dialog()).findByText("John Ssekandi wears 9. Choose another number, or none.")).toBeTruthy();
  });

  it("removes an entry with a reason", async () => {
    const path = `${rosterPath}/entries/${ochiengEntry.id}/remove`;
    const removed: Roster = { ...draftRoster, entries: [draftRoster.entries[0]!], version: 3 };
    const requests = render({ answers: { [`POST ${path}`]: { status: 200, body: removed } } });
    await loaded();
    await openMenu("Peter Ochieng", "Remove from the roster");
    press("Remove");
    expect(await within(dialog()).findByText(/Give a reason/)).toBeTruthy();
    fireEvent.change(within(dialog()).getByLabelText("Reason"), { target: { value: "Moved to the reserve squad" } });
    press("Remove");
    const request = await sent(requests, "POST", path);
    expect(request.body).toEqual({ reason: "Moved to the reserve squad" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(announced()).toContain("Peter Ochieng removed from Kisaasi Kestrels FC's roster.");
  });

  it("submits from the version shown, and says when it is approved at once", async () => {
    const approved: Roster = { ...ready, status: "APPROVED", version: 4 };
    const requests = render({
      roster: { ...ready, limits: { ...ready.limits, requiresApproval: false } },
      answers: { [`POST ${rosterPath}/submit`]: { status: 200, body: approved } },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Submit roster" }));
    expect(within(dialog()).getByText(/don't ask for approval: Kisaasi Kestrels FC's roster is approved at once/)).toBeTruthy();
    press("Submit");
    const request = await sent(requests, "POST", `${rosterPath}/submit`);
    expect(request.headers.get("If-Match")).toBe('"2"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(announced()).toContain("Kisaasi Kestrels FC's roster submitted and approved.");
  });

  it("lists the players who aren't eligible when a submit is refused, and checks the roster again to save the results", async () => {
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
    expect(await within(dialog()).findByText(/Remove these players, or ask the competition to override/)).toBeTruthy();
    expect(within(dialog()).getByText("Brenda Akello")).toBeTruthy();
    expect(
      within(dialog()).getByText("A minor without a guardian's consent to data processing: the consent is required."),
    ).toBeTruthy();
    expect(within(dialog()).getByRole("button", { name: "Submit" }).hasAttribute("disabled")).toBe(true);
    // A refused submit saves nothing: the recheck saves the results the refusal lists.
    await sent(requests, "POST", `${rosterPath}/eligibility/recheck`);
  });

  it("says how many entries the rules ask for when the roster shrank meanwhile", async () => {
    render({
      roster: ready,
      answers: { [`POST ${rosterPath}/submit`]: { status: 422, body: problem("ROSTER_TOO_SMALL", 422) } },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Submit roster" }));
    press("Submit");
    expect(await within(dialog()).findByText("The rules ask for at least 3 entries.")).toBeTruthy();
  });

  it("says how many entries the rules take when an amendment lowered the limit", async () => {
    render({
      roster: ready,
      answers: { [`POST ${rosterPath}/submit`]: { status: 422, body: problem("ROSTER_TOO_LARGE", 422) } },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Submit roster" }));
    press("Submit");
    expect(
      await within(dialog()).findByText(`The rules take at most ${ready.limits.max} entries: remove some, then submit again.`),
    ).toBeTruthy();
  });

  it("offers Reload when the roster changed since the page showed it", async () => {
    render({
      roster: ready,
      answers: { [`POST ${rosterPath}/submit`]: { status: 409, body: problem("ROSTER_CONCURRENCY_CONFLICT", 409) } },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Submit roster" }));
    press("Submit");
    expect(await within(dialog()).findByText("This record changed since you opened it")).toBeTruthy();
    press("Reload");
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("reads once submitted: no Add players or Submit, and entries keep only the override", async () => {
    render({ roster: kestrelsRoster });
    await loaded();
    expect(screen.queryByRole("button", { name: "Add players" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Submit roster" })).toBeNull();
    expect(screen.getByText("Submitted: entries change again if the competition returns the roster.")).toBeTruthy();
    fireEvent.pointerDown(screen.getByRole("button", { name: "Peter Ochieng's entry" }), {
      button: 0,
      ctrlKey: false,
      pointerType: "mouse",
    });
    expect(await screen.findByRole("menuitem", { name: "Override eligibility" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Remove from the roster" })).toBeNull();
  });

  it("disables the editor in a read-only tenant, with the reason", async () => {
    render({ tenantWide: readOnlyCapabilities(viewer, editor) });
    await loaded();
    const add = screen.getByRole("button", { name: "Add players" });
    expect(add.hasAttribute("disabled")).toBe(true);
    expect(document.getElementById(add.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
    expect(screen.queryByRole("button", { name: "Peter Ochieng's entry" })).toBeNull();
  });

  it("lets a viewer read without the editor", async () => {
    render({ tenantWide: tenantCapabilities(viewer) });
    await loaded();
    expect(screen.queryByRole("button", { name: "Add players" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Submit roster" })).toBeNull();
    expect(screen.queryByText(/Submitted: entries change/)).toBeNull();
  });

  it("lets a competition manager build the roster at their competition", async () => {
    const requests = render({
      tenantWide: tenantCapabilities(everyMember),
      atCompetition: manager,
      answers: { [`POST ${rosterPath}/entries`]: { status: 200, body: akelloAdded } },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Add players" }));
    fireEvent.click(await within(dialog()).findByLabelText(/Brenda Akello/));
    press("Add to roster");
    await sent(requests, "POST", `${rosterPath}/entries`);
  });
});
