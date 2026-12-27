// Quick match (S10 T6c2, D20): from the Competitions list it takes a competition that exists or creates one, and from a
// competition's page it starts there; then the edition, its fixture, the date and publishing, in turn. A failure part-way
// says what exists and links to the edition's Fixtures tab; conflicts are reviewed as in Publish fixtures; a label that is
// taken asks for another; only whoever holds every action gets it, disabled with the reason where it can't be used now.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities } from "@/test/capabilities";
import { competition, competitionAnswers, editionDetail, listItem, series, underSeventeen } from "@/test/competitions";
import { conflicting, fixture } from "@/test/fixtures";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import { tenantSport, tenantSports } from "@/test/teams";
import { bukoto, listItem as venueItem, listPage } from "@/test/venues";
import TenantWorkspaceLayout from "../layout";
import CompetitionLayout from "./[competitionId]/layout";
import CompetitionPage from "./[competitionId]/page";
import CompetitionsPage from "./page";

const navigation = vi.hoisted(() => ({ competitionId: "", push: vi.fn() }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId }),
  usePathname: () => "/t/kmsa/competitions",
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: navigation.push }),
}));

const quick = [
  "edition.quick_create",
  "edition.team_candidates",
  "fixture.generate",
  "fixture.schedule",
  "fixture.publish",
  "fixture.read",
];
const reads = ["competition.read", "sport.read", "ruleset.read", "tenant.sport.read", "tenant.settings.read"];
const manager = [...reads, ...quick, "competition.create", "venue.read"];

const draft = fixture({ schedule: null, venue: null });
const [kestrels, nomads] = [draft.home.team!, draft.away.team!];
const candidate = (team: typeof kestrels, status = "ACTIVE") => ({
  ...team,
  genderCategory: "MEN",
  ageGroup: "SENIOR",
  level: "FIRST",
  status,
});
const suspended = { ...candidate(kestrels, "SUSPENDED"), id: "0199a3f0-0000-7000-8000-0000000000af", name: "Kestrels Reserves" };
const single = { ...quickBout, formats: ["SINGLE_CONTEST"] };
const friendlies = competition({ id: "0199a3f0-0000-7000-8000-0000000009cf", name: "Friendlies", editions: [] });
const made = editionDetail({ id: "0199a3f0-0000-7000-8000-0000000009ef", label: "Kestrels v Nomads, 6 Feb 2027" });

/** The quick match's own answers at a competition: all of its steps work. */
function steps(id: string): Answers {
  const base = `/api/admin/v1/competitions/${id}`;
  const fixtures = `${base}/editions/${made.id}/fixtures`;
  return {
    [`GET ${base}/team-candidates`]: {
      status: 200,
      body: { items: [candidate(kestrels), candidate(nomads), suspended], hasMore: false },
    },
    [`POST ${base}/editions/single-contest`]: { status: 201, body: { ...made, competitionId: id } },
    [`POST ${fixtures}/generate`]: {
      status: 200,
      body: { drawId: draft.id, created: 1, removedGenerated: 0, removedManual: 0 },
    },
    [`GET ${fixtures}`]: { status: 200, body: { items: [draft], page: { nextCursor: null, hasMore: false } } },
    [`POST ${fixtures}/schedule`]: { status: 200, body: { scheduled: 1, alreadyDated: 0, withoutHomeVenue: [] } },
    [`POST ${fixtures}/publish`]: { status: 200, body: { published: 1, withRemovedEntrant: [] } },
  };
}

const answersAt = (actions: string[], answers: Answers): Answers => ({
  ...competitionAnswers(actions),
  "GET /api/admin/v1/competitions": listPage([series, underSeventeen].map(listItem)),
  "GET /api/admin/v1/tenant/sports": tenantSports([tenantSport("RINGBALL_SEVENS", "Ringball sevens")]),
  "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague, single] } },
  "GET /api/admin/v1/venues": listPage([venueItem(bukoto)]),
  "POST /api/admin/v1/competitions": { status: 201, body: friendlies },
  ...steps(series.id),
  ...steps(friendlies.id),
  ...answers,
});

async function openList(answers: Answers = {}, actions = manager) {
  const requests = fakeApi(answersAt(actions, answers));
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionsPage />
    </TenantWorkspaceLayout>,
  );
  await screen.findByRole("link", { name: series.name });
  return requests;
}

/** The competition's own page, with Quick match open on it. */
async function openOnCompetition(answers: Answers = {}) {
  const requests = await openCompetition(series, answers);
  fireEvent.click(quickButton()!);
  await dialog().findByLabelText("Rules");
  return requests;
}

async function openCompetition(shown: typeof series, answers: Answers = {}, actions = manager) {
  navigation.competitionId = shown.id;
  const requests = fakeApi({
    ...answersAt(actions, answers),
    [`GET /api/admin/v1/competitions/${shown.id}`]: { status: 200, body: shown },
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <CompetitionPage />
      </CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  await screen.findByRole("heading", { level: 1, name: shown.name });
  return requests;
}

type Requests = ReturnType<typeof fakeApi>;
const quickButton = () => screen.queryByRole("button", { name: "Quick match" });
const dialog = () => within(screen.getByRole("dialog"));
const press = (name: string) => fireEvent.click(dialog().getByRole("button", { name }));
const button = (name: string) => dialog().getByRole("button", { name });
const type = (label: string, value: string) => fireEvent.change(dialog().getByLabelText(label), { target: { value } });
const posts = (requests: Requests) =>
  requests.filter((request) => request.method === "POST").map(({ path, body }) => [path.split("/").at(-1), body]);
const fixturesTab = (id = series.id) => `/t/kmsa/competitions/${id}/editions/${made.id}?tab=fixtures`;
const stepPath = (step: string) => `POST /api/admin/v1/competitions/${series.id}/editions/${made.id}/fixtures/${step}`;

async function choose(group: string, search: string, name: string) {
  const field = within(dialog().getByRole("group", { name: group }));
  fireEvent.change(field.getByRole("searchbox"), { target: { value: search } });
  fireEvent.click(await field.findByRole("button", { name: `Choose ${name}` }));
}

/** The contest: Kisaasi Kestrels FC v Nakawa Nomads FC on 6 February at 15:00. */
async function fillMatch() {
  await dialog().findByLabelText("Rules");
  await choose("Home team", "k", kestrels.name);
  await choose("Away team", "n", nomads.name);
  type("Date", "2027-02-06");
  type("Start time", "15:00");
}

const editionBody = {
  date: "2027-02-06",
  homeTeamId: kestrels.id,
  awayTeamId: nomads.id,
  template: { code: "QUICK_BOUT" },
  label: null,
};
const scheduleBody = {
  stageId: draft.stage.id,
  fromRound: 1,
  toRound: 1,
  firstDate: "2027-02-06",
  intervalDays: 1,
  kickOffs: ["15:00"],
  venue: "HOME",
  venueId: null,
  overwrite: false,
};

beforeEach(() => navigation.push.mockReset());
afterEach(() => {
  navigation.competitionId = "";
  cleanup();
  vi.unstubAllGlobals();
});

describe("Quick match", () => {
  it("creates a competition, then makes and publishes the contest, and opens its fixtures", async () => {
    const requests = await openList();
    fireEvent.click(quickButton()!);
    fireEvent.click(dialog().getByLabelText("A new one"));
    press("Create and continue");
    expect(await dialog().findByText("Enter the competition's name.")).toBeTruthy();
    await dialog().findByRole("option", { name: "Ringball sevens" });
    type("Sport", "RINGBALL_SEVENS");
    type("Name", " Friendlies ");
    press("Create and continue");

    const intro = await dialog().findByText("Friendlies was created. Now its first contest.");
    await waitFor(() => expect(document.activeElement).toBe(intro));
    await fillMatch();
    press("Create and publish");
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(fixturesTab(friendlies.id)));
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(posts(requests)).toEqual([
      [
        "competitions",
        { variant: "RINGBALL_SEVENS", name: "Friendlies", shortName: null, governingOrganisationId: null, description: null },
      ],
      ["single-contest", editionBody],
      ["generate", undefined],
      ["schedule", scheduleBody],
      ["publish", { conflictsReviewed: false }],
    ]);
  });

  it("takes an active competition that exists, only rules for a single contest, and teams that can be entered", async () => {
    const requests = await openList();
    fireEvent.click(quickButton()!);
    press("Next");
    expect(await dialog().findByText("Choose the competition.")).toBeTruthy();
    fireEvent.change(dialog().getByRole("searchbox"), { target: { value: "metro" } });
    expect(await dialog().findByRole("button", { name: `Choose ${underSeventeen.name}` })).toHaveProperty("disabled", true);
    await choose("Which competition", "metro s", series.name);
    press("Next");

    const rules = await dialog().findByLabelText("Rules");
    expect(within(rules).getAllByRole("option").map((option) => option.textContent)).toEqual(["Choose…", "Quick bout"]);
    await waitFor(() => expect(rules).toHaveProperty("value", "QUICK_BOUT"));
    press("Create and publish");
    for (const missing of ["Choose the home team.", "Choose the away team.", "Give the day.", "Give the start time."]) {
      expect(await dialog().findByText(missing)).toBeTruthy();
    }
    await choose("Home team", "k", kestrels.name);
    const away = within(dialog().getByRole("group", { name: "Away team" }));
    fireEvent.change(away.getByRole("searchbox"), { target: { value: "k" } });
    expect(await away.findByRole("button", { name: `Choose ${kestrels.name}` })).toHaveProperty("disabled", true);
    expect(away.getByRole("button", { name: "Choose Kestrels Reserves" })).toHaveProperty("disabled", true);
    expect(away.getByText("Chosen as the other team.")).toBeTruthy();
    expect(posts(requests)).toEqual([]);
  });

  it.each([
    ["to be confirmed", "KEEP", null],
    ["another one", "VENUE", bukoto.id],
  ])("dates the fixture with the venue %s", async (_, venue, venueId) => {
    const requests = await openOnCompetition();
    await fillMatch();
    type("Venue", venue);
    if (venueId) await choose("Which venue", "bukoto", bukoto.name);
    press("Create and publish");
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(fixturesTab()));
    expect(posts(requests)[2]).toEqual(["schedule", { ...scheduleBody, venue, venueId }]);
  });

  it("asks for the venue, or the competition, again after another option was taken meanwhile", async () => {
    await openList();
    fireEvent.click(quickButton()!);
    await choose("Which competition", "metro s", series.name);
    fireEvent.click(dialog().getByLabelText("A new one"));
    fireEvent.click(dialog().getByLabelText("One you have"));
    press("Next");
    expect(await dialog().findByText("Choose the competition.")).toBeTruthy();
    await choose("Which competition", "metro s", series.name);
    press("Next");
    await fillMatch();
    type("Venue", "VENUE");
    await choose("Which venue", "bukoto", bukoto.name);
    type("Venue", "KEEP");
    type("Venue", "VENUE");
    press("Create and publish");
    expect(await dialog().findByText("Choose the venue.")).toBeTruthy();
  });

  it("offers no other venue without the venues", async () => {
    await openCompetition(series, {}, [...reads, ...quick]);
    fireEvent.click(quickButton()!);
    const venue = await dialog().findByLabelText("Venue");
    expect(within(venue).getAllByRole("option").map((option) => option.textContent)).toEqual([
      "The home team's own venue",
      "To be confirmed",
    ]);
  });

  it("says that no rules allow a single contest", async () => {
    await openCompetition(series, { "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague] } } });
    fireEvent.click(quickButton()!);
    expect(await dialog().findByText(/^No rules for a single contest/)).toBeTruthy();
    expect(button("Create and publish")).toHaveProperty("disabled", true);
  });

  it("keeps what was typed when the label is taken, and sends another", async () => {
    const taken = { id: "0199a3f0-0000-7000-8000-0000000009ee", label: made.label };
    const create = `POST /api/admin/v1/competitions/${series.id}/editions/single-contest`;
    const requests = await openOnCompetition({
      [create]: ({ body }): Answer =>
        (body as { label: string | null }).label
          ? { status: 201, body: made }
          : {
              status: 409,
              body: problem("EDITION_LABEL_TAKEN", 409, {
                heldBy: taken,
                errors: [{ field: "label", code: "EDITION_LABEL_TAKEN" }],
              }),
            },
    });
    await fillMatch();
    press("Create and publish");
    const holder = await dialog().findByRole("link", { name: taken.label });
    expect(holder.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}/editions/${taken.id}?tab=fixtures`);
    expect(dialog().getByLabelText("Edition label (optional)").getAttribute("aria-invalid")).toBe("true");
    type("Edition label (optional)", "Second leg");
    press("Create and publish");
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(fixturesTab()));
    expect(posts(requests)[1]).toEqual(["single-contest", { ...editionBody, label: "Second leg" }]);
  });

  it("names the competition that has the new one's name", async () => {
    await openList({
      "POST /api/admin/v1/competitions": {
        status: 409,
        body: problem("COMPETITION_NAME_TAKEN", 409, { heldBy: { id: friendlies.id, name: "Friendlies" } }),
      },
    });
    fireEvent.click(quickButton()!);
    fireEvent.click(dialog().getByLabelText("A new one"));
    await dialog().findByRole("option", { name: "Ringball sevens" });
    type("Sport", "RINGBALL_SEVENS");
    type("Name", "friendlies");
    press("Create and continue");
    expect(await dialog().findByText("Friendlies exists already: choose it instead of creating it.")).toBeTruthy();
  });

  it.each([
    ["generate", "Its fixture still has to be made."],
    ["schedule", "Its fixture is a draft that still needs its date and venue."],
    ["publish", "Its fixture has its date and still has to be published."],
  ])("says what exists when %s is refused, and leads to where to finish it", async (step, words) => {
    const requests = await openOnCompetition({
      [stepPath(step)]: { status: 409, body: problem("FIXTURE_COMPETITION_ARCHIVED", 409) },
    });
    await fillMatch();
    press("Create and publish");
    const summary = await dialog().findByText(`${made.label} was created, with both teams in it. ${words}`);
    expect(summary.getAttribute("role")).toBe("status");
    expect(dialog().getByRole("link", { name: /^Finish it/ }).getAttribute("href")).toBe(fixturesTab());
    expect(dialog().getByRole("alert")).toBeTruthy();
    expect(button("Try again")).toHaveProperty("disabled", true);
    expect(posts(requests).at(-1)![0]).toBe(step);
    expect(navigation.push).not.toHaveBeenCalled();
  });

  it.each([
    ["a failure on the way", 500, "PLATFORM_UNEXPECTED_ERROR"],
    ["someone else's change", 409, "CONTEST_CONCURRENCY_CONFLICT"],
  ])("goes on from the step that failed after %s, without a second edition", async (_, status, code) => {
    let failed = false;
    const requests = await openOnCompetition({
      [stepPath("schedule")]: () => {
        if (failed) return { status: 200, body: { scheduled: 1, alreadyDated: 0, withoutHomeVenue: [] } };
        failed = true;
        return { status, body: problem(code, status) };
      },
    });
    await fillMatch();
    press("Create and publish");
    await dialog().findByText(/still needs its date and venue\.$/);
    press("Try again");
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(fixturesTab()));
    expect(posts(requests).map(([step]) => step)).toEqual(["single-contest", "generate", "schedule", "schedule", "publish"]);
  });

  const overlap = (severity: "WARN" | "REFUSE") => ({
    conflicts: [{ id: draft.id, conflicts: [{ code: "VENUE_OVERLAP", severity, other: conflicting() }] }],
  });

  it("publishes over conflicts that only warn once they are ticked as reviewed", async () => {
    const requests = await openOnCompetition({
      [stepPath("publish")]: ({ body }): Answer =>
        (body as { conflictsReviewed: boolean }).conflictsReviewed
          ? { status: 200, body: { published: 1, withRemovedEntrant: [] } }
          : { status: 422, body: problem("FIXTURE_CONFLICT_REVIEW_REQUIRED", 422, overlap("WARN")) },
    });
    await fillMatch();
    press("Create and publish");
    const conflicts = await dialog().findByRole("list", { name: `Conflicts of ${kestrels.name} v ${nomads.name}` });
    expect(conflicts.textContent).toMatch(/^Check: The venue has another fixture too close to it: /);
    expect(button("Publish fixture")).toHaveProperty("disabled", true);
    fireEvent.click(dialog().getByRole("checkbox"));
    press("Publish fixture");
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(fixturesTab()));
    expect(posts(requests).slice(-2)).toEqual([
      ["publish", { conflictsReviewed: false }],
      ["publish", { conflictsReviewed: true }],
    ]);
  });

  it("stops at conflicts the organisation refuses: the edition and the draft stay", async () => {
    await openOnCompetition({
      [stepPath("publish")]: { status: 409, body: problem("FIXTURE_CONFLICT", 409, overlap("REFUSE")) },
    });
    await fillMatch();
    press("Create and publish");
    expect((await dialog().findByRole("list", { name: /^Conflicts of/ })).textContent).toMatch(/^Fix before publishing: /);
    expect(dialog().queryByRole("checkbox")).toBeNull();
    expect(button("Publish fixture")).toHaveProperty("disabled", true);
    expect(dialog().getByRole("link", { name: /^Finish it/ }).getAttribute("href")).toBe(fixturesTab());
  });

  it("is offered only to whoever holds every action, and says why it can't be used now", async () => {
    await openList({}, [...reads, ...quick.filter((action) => action !== "fixture.publish")]);
    expect(quickButton()).toBeNull();
    cleanup();

    await openCompetition(underSeventeen);
    expect(quickButton()).toHaveProperty("disabled", true);
    expect(document.getElementById(quickButton()!.getAttribute("aria-describedby")!)!.textContent).toMatch(/is inactive: reactivate it/);
    cleanup();

    const writes = manager.filter((action) => !action.endsWith(".read"));
    const readOnly = readOnlyCapabilities([...reads, "fixture.read"], writes);
    await openList({ "GET /api/admin/v1/me/capabilities": { status: 200, body: readOnly } });
    expect(quickButton()).toHaveProperty("disabled", true);
    expect(document.getElementById(quickButton()!.getAttribute("aria-describedby")!)!.textContent).toBeTruthy();
  });
});
