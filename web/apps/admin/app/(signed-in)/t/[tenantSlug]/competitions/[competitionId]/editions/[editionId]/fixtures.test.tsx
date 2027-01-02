// The edition's Fixtures tab (S10 D23, T6a1): the rounds with their counts, a round's fixtures by day with its byes, the
// conflicts in words, Generate saying first what it deletes, who generates and why it is refused, and the checklist's steps.
import type { components } from "@msp/api-client";
import { act, cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { useSyncExternalStore } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { competitionAnswers, drawnStructure, editionDetail, herons, kestrels, nomads, series, swifts } from "@/test/competitions";
import { conflicting, fixture, fixtureRound, fixtureSide, schedule, slot } from "@/test/fixtures";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import TenantWorkspaceLayout from "../../../../layout";
import CompetitionLayout from "../../layout";
import type { Edition } from "../edition-data";
import type { Fixture, FixtureRounds } from "../fixture-data";
import EditionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const edition2027 = editionDetail({ status: "REGISTRATION_CLOSED", structure: { status: "PUBLISHED", stale: false } });
const editionPath = `/api/admin/v1/competitions/${series.id}/editions/${edition2027.id}`;
const fixturesPath = `${editionPath}/fixtures`;

/** An address that `router.replace` changes, as the app's does. */
const address = vi.hoisted(() => {
  const listeners = new Set<() => void>();
  return {
    search: "",
    listeners,
    go(search: string) {
      this.search = search;
      listeners.forEach((listener) => listener());
    },
  };
});

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: series.id, editionId: edition2027.id }),
  usePathname: () => `/t/kmsa/competitions/${series.id}/editions/${edition2027.id}`,
  useSearchParams: () =>
    new URLSearchParams(
      useSyncExternalStore(
        (listener) => {
          address.listeners.add(listener);
          return () => address.listeners.delete(listener);
        },
        () => address.search,
      ),
    ),
  useRouter: () => ({ replace: (href: string) => address.go(href.split("?")[1] ?? ""), push: vi.fn() }),
}));

const viewer = ["tenant.capabilities.read", "tenant.settings.read", "competition.read", "edition.read", "fixture.read"];
const manager = [...viewer, "fixture.generate"];
const planner = [
  ...manager,
  "fixture.schedule",
  "fixture.publish",
  "fixture.create",
  "fixture.discard",
  "fixture.venue_candidates",
  "stage.read",
  "registration.read",
];
const published: FixtureRounds = { structurePublished: true, items: [fixtureRound(1), fixtureRound(2, { drafts: 0, published: 1 })] };

/** Renders the edition and waits for its tabs. */
async function open({
  shown = edition2027,
  competition = series,
  rounds = published,
  fixtures = [fixture()],
  tenantWide = tenantCapabilities(manager),
  answers = {},
  search = "tab=fixtures",
}: {
  shown?: Edition;
  competition?: typeof series;
  rounds?: FixtureRounds;
  fixtures?: Fixture[];
  tenantWide?: TenantCapabilities;
  answers?: Answers;
  search?: string;
} = {}) {
  address.search = search;
  const requests = fakeApi({
    ...competitionAnswers(tenantWide.actions),
    "GET /api/admin/v1/me/capabilities": { status: 200, body: tenantWide },
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: competition },
    [`GET ${editionPath}`]: { status: 200, body: shown },
    [`GET ${fixturesPath}/rounds`]: { status: 200, body: rounds },
    [`GET ${fixturesPath}`]: (request) => page(select(fixtures, request)),
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <EditionPage />
      </CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  await screen.findByRole("tabpanel");
  return requests;
}

/** The fixtures a request's filters keep, as the API does. */
function select(fixtures: Fixture[], { search }: RecordedRequest) {
  const query = new URLSearchParams(search);
  return fixtures.filter(
    (item) =>
      (!query.has("roundId") || item.round.id === query.get("roundId")) &&
      (!query.has("publication") || item.publication === query.get("publication")) &&
      (!query.has("conflicts") || item.conflicts.length > 0),
  );
}
const page = (items: Fixture[], nextCursor: string | null = null): Answer => ({
  status: 200,
  body: { items, page: { nextCursor, hasMore: nextCursor !== null } },
});

const panel = () => within(screen.getByRole("tabpanel"));
const round = (name: RegExp) => within(screen.getByRole("list", { name: "Rounds" })).getByRole("button", { name });
const dialog = () => within(screen.getByRole("dialog"));
const generateButton = () => panel().findByRole("button", { name: "Generate fixtures" });
const reasonOf = (button: HTMLElement) =>
  button
    .getAttribute("aria-describedby")!
    .split(" ")
    .map((id) => document.getElementById(id)?.textContent)
    .join(" ");

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("The edition's Fixtures tab", () => {
  it("shows the rounds with their counts, and the first round with drafts by day with its byes", async () => {
    await open({
      fixtures: [
        fixture(),
        fixture({ id: "0199a3f0-0000-7000-8000-000000000c02", home: fixtureSide(herons), schedule: null, venue: null, source: "MANUAL" }),
      ],
    });
    expect(await panel().findByRole("heading", { level: 3, name: "Round 1" })).toBeTruthy();
    expect(within(screen.getByRole("list", { name: "Rounds" })).getAllByRole("button").map((item) => item.textContent)).toEqual([
      "Round 1 6 Feb 2027 1 draft",
      "Round 2 13 Feb 2027 1 published",
    ]);
    expect(round(/Round 1/).getAttribute("aria-current")).toBe("true");
    expect(panel().getByRole("list", { name: "Byes of Round 1" }).textContent).toBe("Bweyogerere Herons FC: a bye");

    const saturday = within(await panel().findByRole("list", { name: "Sat, 6 Feb 2027" }));
    expect(saturday.getByText("Kisaasi Kestrels FC v Nakawa Nomads FC")).toBeTruthy();
    expect(saturday.getByText("15:00 · Bukoto Community Stadium, Kampala")).toBeTruthy();
    expect(saturday.getByText("Draft")).toBeTruthy();
    const undated = within(panel().getByRole("list", { name: "Without a date" }));
    expect(undated.getByText("Bweyogerere Herons FC v Nakawa Nomads FC")).toBeTruthy();
    expect(undated.getByText("No date yet · Venue to be confirmed · added by hand")).toBeTruthy();
  });

  it("opens another round, keeps it in the address and focuses its heading", async () => {
    const secondRound = fixtureRound(2).round;
    await open({
      fixtures: [
        fixture(),
        fixture({
          id: "0199a3f0-0000-7000-8000-000000000c03",
          round: secondRound,
          publication: "PUBLISHED",
          status: "POSTPONED",
          schedule: null,
          home: slot("WINNER_OF", "ROUND_1_1"),
          away: fixtureSide(kestrels, true),
        }),
      ],
    });
    await panel().findByText("Kisaasi Kestrels FC v Nakawa Nomads FC");
    fireEvent.click(round(/Round 2/));
    expect(await panel().findByText("Winner of Round 1, pairing 1 v Kisaasi Kestrels FC")).toBeTruthy();
    expect(new URLSearchParams(address.search).get("round")).toBe(secondRound.id);
    expect(new URLSearchParams(address.search).get("tab")).toBe("fixtures");
    expect(document.activeElement).toBe(panel().getByRole("heading", { level: 3, name: "Round 2" }));
    expect(panel().getByText("Postponed")).toBeTruthy();
    expect(panel().getByText("Kisaasi Kestrels FC is no longer in the edition.")).toBeTruthy();
    expect(panel().queryByText("Kisaasi Kestrels FC v Nakawa Nomads FC")).toBeNull();
  });

  it("shows only the fixtures with conflicts, in words that say which stop publishing", async () => {
    const requests = await open({
      rounds: { ...published, items: [fixtureRound(1, { drafts: 2, conflicts: 1 }), fixtureRound(2)] },
      fixtures: [
        fixture({ id: "0199a3f0-0000-7000-8000-000000000c04", home: fixtureSide(herons) }),
        fixture({
          conflicts: [
            { code: "ENTRANT_OVERLAP", severity: "REFUSE", other: conflicting() },
            { code: "OUTSIDE_EDITION", severity: "WARN", other: null },
          ],
        }),
      ],
    });
    fireEvent.click(await panel().findByRole("button", { name: "Only fixtures with conflicts (1)" }));
    expect(await panel().findByRole("heading", { level: 3, name: "Fixtures with conflicts" })).toBeTruthy();
    const conflicts = await panel().findByRole("list", { name: "Conflicts of Kisaasi Kestrels FC v Nakawa Nomads FC" });
    expect(within(conflicts).getAllByRole("listitem").map((item) => item.textContent)).toEqual([
      "Fix before publishing: One of its teams plays another fixture too close to it: Nakawa Nomads FC v Bweyogerere Herons FC, Sat, 6 Feb 2027, 16:00.",
      "Check: Its day is outside the edition's dates.",
    ]);
    expect(panel().queryByText("Bweyogerere Herons FC v Nakawa Nomads FC")).toBeNull();
    expect(panel().getByRole("heading", { level: 4, name: "Round 1" })).toBeTruthy();
    expect(requests.some((request) => request.path === fixturesPath && request.search.includes("conflicts=true"))).toBe(true);

    // Pressed again, it goes back to a round.
    fireEvent.click(panel().getByRole("button", { name: "Only fixtures with conflicts (1)", pressed: true }));
    expect(await panel().findByText("Bweyogerere Herons FC v Nakawa Nomads FC")).toBeTruthy();
  });

  it("shows more of a long list", async () => {
    await open({
      answers: {
        [`GET ${fixturesPath}`]: ({ search }) =>
          new URLSearchParams(search).get("cursor") === "next"
            ? page([fixture({ id: "0199a3f0-0000-7000-8000-000000000c05", home: fixtureSide(herons) })])
            : page([fixture()], "next"),
      },
    });
    fireEvent.click(await panel().findByRole("button", { name: "Show more" }));
    expect(await panel().findByText("Bweyogerere Herons FC v Nakawa Nomads FC")).toBeTruthy();
    expect(panel().getByText("Kisaasi Kestrels FC v Nakawa Nomads FC")).toBeTruthy();
    expect(panel().queryByRole("button", { name: "Show more" })).toBeNull();
  });

  it("shows a refusal of the rounds instead of an empty tab", async () => {
    await open({ answers: { [`GET ${fixturesPath}/rounds`]: { status: 404, body: problem("FIXTURE_EDITION_NOT_FOUND", 404) } } });
    expect(await panel().findByRole("alert")).toBeTruthy();
    expect(panel().queryByRole("list", { name: "Rounds" })).toBeNull();
  });
});

describe("Generate fixtures", () => {
  const empty = { drafts: 0, firstDay: null, lastDay: null };
  /** The dialog counts what it deletes before it can be confirmed. */
  const ready = () =>
    waitFor(() => expect(dialog().getByRole("button", { name: "Generate fixtures" })).toHaveProperty("disabled", false));
  const drawId = "0199a3f0-0000-7000-8000-000000000d01";

  it("makes the drafts, says how many and reads the rounds again", async () => {
    let generated = false;
    await open({
      fixtures: [],
      answers: {
        [`GET ${fixturesPath}/rounds`]: () => ({
          status: 200,
          body: { structurePublished: true, items: [generated ? fixtureRound(1, { undated: 1 }) : fixtureRound(1, empty)] },
        }),
        [`POST ${fixturesPath}/generate`]: () => {
          generated = true;
          return { status: 200, body: { drawId, created: 1, removedGenerated: 0, removedManual: 0 } };
        },
      },
    });
    fireEvent.click(await generateButton());
    await ready();
    expect(dialog().queryByText(/deletes/)).toBeNull();
    fireEvent.click(dialog().getByRole("button", { name: "Generate fixtures" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await panel().findByText("Made 1 draft fixture.")).toBeTruthy();
    await waitFor(() => expect(round(/Round 1/).textContent).toContain("1 draft, 1 without a date"));
    expect(document.activeElement).toBe(panel().getByRole("heading", { name: "Rounds" }));
  });

  it("first says how many drafts of an earlier draw it deletes, the ones added by hand apart", async () => {
    // The rounds on screen were read before someone else drew again: they show no earlier draw, and the dialog still warns.
    const earlier = fixtureRound(3);
    const stale = (suffix: string, overrides: Partial<Fixture> = {}) =>
      fixture({ id: `0199a3f0-0000-7000-8000-000000000c${suffix}`, round: earlier.round, structureChanged: true, ...overrides });
    let release: () => void = () => {};
    await open({
      rounds: { structurePublished: true, items: [fixtureRound(1), earlier] },
      answers: {
        // Two pages: every draft is counted.
        [`GET ${fixturesPath}`]: ({ search }) => {
          const query = new URLSearchParams(search);
          if (query.get("publication") !== "DRAFT") return page([fixture()]);
          return query.get("cursor") === "next" ? page([stale("13", { source: "MANUAL" })]) : page([fixture(), stale("11"), stale("12")], "next");
        },
        [`POST ${fixturesPath}/generate`]: { status: 200, body: { drawId, created: 0, removedGenerated: 2, removedManual: 1 } },
      },
    });
    const fetchNow = globalThis.fetch;
    const held = new Promise<void>((resolve) => (release = resolve));
    vi.stubGlobal("fetch", async (request: Request) => {
      if (request.url.includes("publication=DRAFT")) await held;
      return fetchNow(request);
    });
    fireEvent.click(await generateButton());
    const confirm = () => dialog().getByRole("button", { name: "Generate fixtures" });
    expect(confirm()).toHaveProperty("disabled", true);
    await act(async () => release());
    expect(await dialog().findByText("First it deletes 3 drafts of an earlier draw, 1 of them added by hand.")).toBeTruthy();
    expect(confirm()).toHaveProperty("disabled", false);
    fireEvent.click(confirm());
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await panel().findByText(/^Deleted 3 drafts of an earlier draw, 1 of them added by hand\./)).toBeTruthy();
  });

  it("can't be confirmed when what it deletes couldn't be counted", async () => {
    await open({
      rounds: { structurePublished: true, items: [fixtureRound(1, { structureChanged: true })] },
      answers: {
        [`GET ${fixturesPath}`]: ({ search }) =>
          search.includes("publication=DRAFT") ? { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) } : page([fixture()]),
      },
    });
    fireEvent.click(await generateButton());
    expect(await dialog().findByRole("alert")).toBeTruthy();
    expect(dialog().getByRole("button", { name: "Generate fixtures" })).toHaveProperty("disabled", true);
  });

  it("keeps the refusal in the dialog", async () => {
    await open({ answers: { [`POST ${fixturesPath}/generate`]: { status: 409, body: problem("FIXTURE_STRUCTURE_NOT_PUBLISHED", 409) } } });
    fireEvent.click(await generateButton());
    await ready();
    fireEvent.click(dialog().getByRole("button", { name: "Generate fixtures" }));
    expect(await dialog().findByRole("alert")).toBeTruthy();
  });

  it.each([
    ["the draw isn't published", { rounds: { structurePublished: false, items: [] } }, /^Publish the draw on the Structure tab first/],
    ["the competition is archived", { competition: { ...series, status: "ARCHIVED" as const } }, /is archived: unarchive it/],
    ["the edition is cancelled", { shown: { ...edition2027, status: "CANCELLED" as const } }, /^The edition is cancelled: its fixtures can't be changed/],
    ["the tenant is read-only", { tenantWide: readOnlyCapabilities(viewer, ["fixture.generate"]) }, /read-only/i],
  ])("is disabled with the reason when %s", async (_, setup, reason) => {
    await open(setup);
    const button = await generateButton();
    expect(button).toHaveProperty("disabled", true);
    expect(reasonOf(button)).toMatch(reason);
  });

  it("isn't offered to who only reads, and there is no tab without reading fixtures", async () => {
    await open({ tenantWide: tenantCapabilities(viewer) });
    await panel().findByText("Kisaasi Kestrels FC v Nakawa Nomads FC");
    expect(panel().queryByRole("button", { name: "Generate fixtures" })).toBeNull();
    cleanup();

    const requests = await open({ tenantWide: tenantCapabilities(viewer.filter((action) => action !== "fixture.read")) });
    await screen.findByRole("list", { name: "Next actions" });
    expect(screen.queryByRole("tab", { name: "Fixtures" })).toBeNull();
    expect(screen.queryByText(/Generate fixtures/)).toBeNull();
    expect(requests.some((request) => request.path.startsWith(fixturesPath))).toBe(false);
  });
});

const league = drawnStructure({ status: "PUBLISHED" });
const openAsPlanner = (setup: Parameters<typeof open>[0] = {}) =>
  open({
    tenantWide: tenantCapabilities(planner),
    ...setup,
    answers: {
      [`GET ${editionPath}/structure`]: { status: 200, body: league },
      [`GET ${editionPath}/registrations`]: { status: 200, body: { items: [nomads, kestrels, { ...swifts, status: "WITHDRAWN" }] } },
      ...setup.answers,
    },
  });
const press = async (name: string) => fireEvent.click(await panel().findByRole("button", { name }));
const type = (label: string, value: string) => fireEvent.change(dialog().getByLabelText(label), { target: { value } });
const submit = (name: string) => fireEvent.click(dialog().getByRole("button", { name }));
const closed = () => waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
const sent = (requests: RecordedRequest[], method: string) => requests.filter((request) => request.method === method);

const kestrelsNomads = "Kisaasi Kestrels FC v Nakawa Nomads FC";

describe("Dates, venues and extra fixtures", () => {

  it("dates many rounds, then says what it changed and names what got no venue", async () => {
    const without = fixture({ id: "0199a3f0-0000-7000-8000-000000000c21", home: fixtureSide(herons), round: fixtureRound(2).round, venue: null });
    const requests = await openAsPlanner({
      rounds: { ...published, items: [fixtureRound(1, { undated: 1 }), fixtureRound(2), fixtureRound(3, { structureChanged: true })] },
      fixtures: [fixture(), without],
      answers: {
        [`POST ${fixturesPath}/schedule`]: { status: 200, body: { scheduled: 2, alreadyDated: 1, withoutHomeVenue: [without.id] } },
      },
    });
    await press("Set dates and venues");
    // Another draw's rounds aren't offered; the edition's first day is the first round's.
    expect(within(dialog().getByLabelText("To")).getAllByRole("option").map((option) => option.textContent)).toEqual(["Round 1", "Round 2"]);
    expect(dialog().getByText("2 rounds, from Sat, 6 Feb 2027 to Sat, 13 Feb 2027.")).toBeTruthy();
    submit("Set dates and venues");
    expect(await dialog().findByText(/^Give 1 to 12 different times/)).toBeTruthy();
    expect(sent(requests, "POST")).toHaveLength(0);

    type("Start times", "9:00, 11:30");
    submit("Set dates and venues");
    await closed();
    expect(sent(requests, "POST")[0]!.body).toEqual({
      stageId: fixtureRound(1).stage.id,
      fromRound: 1,
      toRound: 2,
      firstDate: "2027-02-06",
      intervalDays: 7,
      kickOffs: ["09:00", "11:30"],
      venue: "HOME",
      venueId: null,
      overwrite: false,
    });
    expect(panel().getByText(/^Set the date of 2 drafts\. 1 of the drafts dated got no venue/)).toBeTruthy();
    const list = within(panel().getByRole("list", { name: "Fixtures without a venue" }));
    expect(list.getByRole("listitem").textContent).toBe("Round 2: Bweyogerere Herons FC v Nakawa Nomads FC");
    fireEvent.click(list.getByRole("button", { name: "Round 2" }));
    expect(await panel().findByRole("heading", { level: 3, name: "Round 2" })).toBeTruthy();
  });

  it("still says that the dates are set when the ones without a venue can't be read", async () => {
    await openAsPlanner({
      answers: {
        [`POST ${fixturesPath}/schedule`]: { status: 200, body: { scheduled: 1, alreadyDated: 0, withoutHomeVenue: [fixture().id] } },
        [`GET ${fixturesPath}`]: ({ search }) =>
          search.includes("publication=DRAFT") ? { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) } : page([fixture()]),
      },
    });
    await press("Set dates and venues");
    type("Start times", "15:00");
    submit("Set dates and venues");
    await closed();
    expect(panel().getByText(/^Set the date of 1 draft\./)).toBeTruthy();
    expect(panel().getByText(/^Those without a venue couldn't be listed/)).toBeTruthy();
  });

  it("keeps the refusal in the dialog when the draw was reopened meanwhile", async () => {
    let reopened = false;
    await openAsPlanner({
      answers: {
        [`GET ${fixturesPath}/rounds`]: () => ({
          status: 200,
          body: reopened
            ? { structurePublished: false, items: published.items.map((item) => ({ ...item, structureChanged: true })) }
            : published,
        }),
        [`POST ${fixturesPath}/schedule`]: () => {
          reopened = true;
          return { status: 409, body: problem("FIXTURE_STRUCTURE_NOT_PUBLISHED", 409) };
        },
      },
    });
    await press("Set dates and venues");
    type("Start times", "15:00");
    submit("Set dates and venues");
    expect(await dialog().findByRole("alert")).toBeTruthy();
    // The rounds behind it were read again.
    await waitFor(() => expect(document.body.textContent).toContain("Round 1 (not of the published draw)"));
    expect(dialog().getByRole("alert")).toBeTruthy();
    expect(dialog().getByLabelText("From")).toHaveProperty("value", "1");
  });

  it("follows the stage chosen, and guesses no later round's day", async () => {
    const cup = { id: "0199a3f0-0000-7000-8000-000000000b90", position: 2, code: "PLAYOFFS" };
    const last = (number: number) =>
      fixtureRound(number, { stage: cup, round: { id: `0199a3f0-0000-7000-8000-000000000b9${number}`, number, code: `PLAYOFF_${number}` } });
    const requests = await openAsPlanner({
      rounds: { ...published, items: [fixtureRound(1), fixtureRound(2), last(1), last(2), last(3)] },
      answers: { [`POST ${fixturesPath}/schedule`]: { status: 200, body: { scheduled: 1, alreadyDated: 0, withoutHomeVenue: [] } } },
    });
    await press("Set dates and venues");
    type("From", "2");
    expect(dialog().getByLabelText("First round's day")).toHaveProperty("value", "");
    type("Stage", cup.id);
    expect(dialog().getByLabelText("From")).toHaveProperty("value", "1");
    expect(dialog().getByLabelText("To")).toHaveProperty("value", "3");
    type("First round's day", "2027-05-01");
    type("From", "2");
    expect(dialog().getByLabelText("First round's day")).toHaveProperty("value", "2027-05-01");
    type("Start times", "15:00");
    submit("Set dates and venues");
    await closed();
    expect(sent(requests, "POST")[0]!.body).toMatchObject({ stageId: cup.id, fromRound: 2, toRound: 3, firstDate: "2027-05-01" });
  });

  it("asks for the venue when one is for all, and for rounds in order", async () => {
    const requests = await openAsPlanner();
    await press("Set dates and venues");
    type("Start times", "15:00");
    type("Venue", "VENUE");
    type("From", "2");
    type("To", "1");
    submit("Set dates and venues");
    expect(await dialog().findByText("Choose the venue.")).toBeTruthy();
    expect(dialog().getByText("Choose a round that isn't before the first one.")).toBeTruthy();
    expect(sent(requests, "POST")).toHaveLength(0);
  });

  it("sets one draft's date and a venue found by its name, from the version it opened on", async () => {
    const candidate = {
      id: "0199a3f0-0000-7000-8000-000000000e02",
      name: "Lakeside Arena",
      shortName: null,
      city: "Kigali",
      timeZone: "Africa/Kigali",
      status: "ACTIVE",
      listsVariant: false,
    };
    const saved = { ...fixture({ version: 5, conflicts: [{ code: "VENUE_VARIANT_UNLISTED", severity: "WARN", other: null }] }), scheduleVersions: [], statusChanges: [] };
    const requests = await openAsPlanner({
      fixtures: [fixture({ version: 4 })],
      answers: {
        [`GET ${fixturesPath}/venue-candidates`]: { status: 200, body: { items: [candidate], hasMore: false } },
        [`PUT ${fixturesPath}/${fixture().id}/schedule`]: { status: 200, body: saved },
      },
    });
    await press(`Set date and venue: ${kestrelsNomads}`);
    expect(dialog().getByLabelText("Date")).toHaveProperty("value", "2027-02-06");
    expect(dialog().getByText("By the clocks of Africa/Kampala.")).toBeTruthy();
    fireEvent.change(dialog().getByRole("searchbox"), { target: { value: "lake" } });
    fireEvent.click(await dialog().findByRole("button", { name: "Choose Lakeside Arena" }));
    expect(dialog().getByText("By the clocks of Africa/Kigali.")).toBeTruthy();
    type("Start time", "");
    submit("Save");
    expect(await dialog().findByText("Give the time too.")).toBeTruthy();
    type("Start time", "16:30");
    submit("Save");
    await closed();
    const put = sent(requests, "PUT")[0]!;
    expect(put.body).toEqual({ date: "2027-02-06", time: "16:30", venueId: candidate.id });
    expect(put.headers.get("If-Match")).toBe('"4"');
    expect(panel().getByText(/It has 1 conflict, shown with it\.$/)).toBeTruthy();
    expect(document.activeElement).toBe(panel().getByRole("heading", { level: 3, name: "Round 1" }));
  });

  it("clears a draft's date and venue", async () => {
    const requests = await openAsPlanner({
      answers: {
        [`PUT ${fixturesPath}/${fixture().id}/schedule`]: {
          status: 200,
          body: { ...fixture({ schedule: null, venue: null }), scheduleVersions: [], statusChanges: [] },
        },
      },
    });
    await press(`Set date and venue: ${kestrelsNomads}`);
    type("Date", "");
    type("Start time", "");
    fireEvent.click(dialog().getByRole("button", { name: "To be confirmed" }));
    submit("Save");
    await closed();
    expect(sent(requests, "PUT")[0]!.body).toEqual({ date: null, time: null, venueId: null });
  });

  it("offers to reload a draft someone else changed", async () => {
    await openAsPlanner({
      answers: { [`PUT ${fixturesPath}/${fixture().id}/schedule`]: { status: 409, body: problem("CONTEST_CONCURRENCY_CONFLICT", 409) } },
    });
    await press(`Set date and venue: ${kestrelsNomads}`);
    submit("Save");
    fireEvent.click(await dialog().findByRole("button", { name: /reload/i }));
    await closed();
  });

  it("adds an extra fixture between two approved entrants and shows its round", async () => {
    const second = fixtureRound(2).round;
    const added = { ...fixture({ id: "0199a3f0-0000-7000-8000-000000000c31", round: second, source: "MANUAL", schedule: null, venue: null }), scheduleVersions: [], statusChanges: [] };
    const requests = await openAsPlanner({ answers: { [`POST ${fixturesPath}`]: { status: 201, body: added } } });
    await press("Add a fixture");
    const home = await dialog().findByLabelText("Home");
    expect(within(home).getAllByRole("option").map((option) => option.textContent)).toEqual([
      "Choose…",
      "Kisaasi Kestrels FC",
      "Nakawa Nomads FC",
    ]);
    type("Round", second.id);
    type("Home", kestrels.id);
    type("Away", kestrels.id);
    submit("Add fixture");
    expect(await dialog().findByText("Choose another entrant than the home side.")).toBeTruthy();
    type("Away", nomads.id);
    submit("Add fixture");
    await closed();
    expect(sent(requests, "POST")[0]!.body).toEqual({ roundId: second.id, homeRegistrationId: kestrels.id, awayRegistrationId: nomads.id });
    expect(panel().getByText(`Added ${kestrelsNomads} to Round 2, as a draft without a date.`)).toBeTruthy();
    expect(new URLSearchParams(address.search).get("round")).toBe(second.id);
  });

  it("takes extra fixtures in a league stage only", async () => {
    await openAsPlanner({
      answers: {
        [`GET ${editionPath}/structure`]: {
          status: 200,
          body: { ...league, stages: league.stages.map((stage) => ({ ...stage, type: "KNOCKOUT" })) },
        },
      },
    });
    await panel().findByText(kestrelsNomads);
    expect(panel().getByRole("button", { name: "Set dates and venues" })).toBeTruthy();
    expect(panel().queryByRole("button", { name: "Add a fixture" })).toBeNull();
  });

  it("deletes only a draft added by hand", async () => {
    const manual = fixture({ id: "0199a3f0-0000-7000-8000-000000000c32", source: "MANUAL", home: fixtureSide(herons), version: 3 });
    const requests = await openAsPlanner({
      fixtures: [fixture(), manual],
      answers: { [`DELETE ${fixturesPath}/${manual.id}`]: { status: 204 } },
    });
    const name = "Delete fixture: Bweyogerere Herons FC v Nakawa Nomads FC";
    await panel().findByRole("button", { name });
    expect(panel().getAllByRole("button", { name: /^Delete fixture/ })).toHaveLength(1);
    await press(name);
    submit("Delete fixture");
    await closed();
    expect(sent(requests, "DELETE")[0]!.headers.get("If-Match")).toBe('"3"');
    expect(panel().getByText("Deleted Bweyogerere Herons FC v Nakawa Nomads FC.")).toBeTruthy();
  });

  it("changes no published fixture", async () => {
    await openAsPlanner({ fixtures: [fixture({ publication: "PUBLISHED", source: "MANUAL" })] });
    await panel().findByText(kestrelsNomads);
    expect(panel().queryByRole("button", { name: /^(Set date and venue|Delete)/ })).toBeNull();
  });

  it.each([
    ["the edition is cancelled", { shown: { ...edition2027, status: "CANCELLED" as const } }, /^The edition is cancelled/],
    [
      "the tenant is read-only",
      { tenantWide: readOnlyCapabilities([...viewer, "stage.read", "registration.read"], planner.filter((action) => !viewer.includes(action))) },
      /read-only/i,
    ],
  ])("disables every change with the reason when %s", async (_, setup, reason) => {
    await openAsPlanner(setup);
    for (const name of ["Set dates and venues", "Add a fixture", `Set date and venue: ${kestrelsNomads}`]) {
      const button = await panel().findByRole("button", { name });
      expect(button).toHaveProperty("disabled", true);
      expect(reasonOf(button)).toMatch(reason);
    }
  });

  it("offers no change to who only reads", async () => {
    await openAsPlanner({ tenantWide: tenantCapabilities([...viewer, "stage.read"]) });
    await panel().findByText(kestrelsNomads);
    expect(panel().queryByRole("button", { name: /Set date|Add a fixture|Delete/ })).toBeNull();
  });
});

describe("The checklist", () => {
  it("has the fixtures' steps around Start and leads to the tab", async () => {
    await open({ search: "" });
    const steps = within(await screen.findByRole("list", { name: "Next actions" }));
    await steps.findByText("2 fixtures");
    expect(steps.getAllByRole("listitem").slice(3).map((item) => item.querySelector("p")!.textContent)).toEqual([
      "4. Run the draw and publish: done",
      "5. Generate fixtures: done",
      "6. Set dates: done",
      "7. Start: to do",
      "8. Publish fixtures: to do",
    ]);
    const link = within(steps.getAllByRole("listitem")[4]!).getByRole("link", { name: "Go to fixtures" });
    expect(new URL(link.getAttribute("href")!, "https://kmsa.example").searchParams.get("tab")).toBe("fixtures");
  });
});

describe("Publish fixtures", () => {
  const publishPath = `${fixturesPath}/publish`;
  const heronsNomads = fixture({ id: "0199a3f0-0000-7000-8000-000000000c31", home: fixtureSide(herons), round: fixtureRound(2).round });
  const twoRounds = { ...published, items: [fixtureRound(1), fixtureRound(2)] };
  const button = () => dialog().getByRole("button", { name: "Publish fixtures" });
  const ready = () => waitFor(() => expect(button()).toHaveProperty("disabled", false));
  const overlap = (severity: "WARN" | "REFUSE") => ({ code: "VENUE_OVERLAP" as const, severity, other: conflicting() });

  it("publishes the round shown, and says so", async () => {
    let done = false;
    const requests = await openAsPlanner({
      fixtures: [fixture({ venue: null }), heronsNomads],
      answers: {
        [`GET ${fixturesPath}/rounds`]: () => ({
          status: 200,
          body: { ...twoRounds, items: [fixtureRound(1, done ? { drafts: 0, published: 1 } : {}), fixtureRound(2)] },
        }),
        [`POST ${publishPath}`]: () => {
          done = true;
          return { status: 200, body: { published: 1, withRemovedEntrant: [] } };
        },
      },
    });
    await press("Publish fixtures");
    await ready();
    expect(dialog().getByLabelText("What to publish")).toHaveProperty("value", fixtureRound(1).round.id);
    expect(dialog().getByRole("status").textContent).toBe('Publishes 1 fixture. 1 has no venue yet and reads "Venue to be confirmed".');
    submit("Publish fixtures");
    await closed();
    expect(sent(requests, "POST")[0]!.body).toEqual({ contestIds: [fixture().id], conflictsReviewed: false });
    expect(panel().getByText("Published 1 fixture.")).toBeTruthy();
    await waitFor(() => expect(round(/Round 1/).textContent).toContain("1 published"));
    expect(document.activeElement).toBe(panel().getByRole("heading", { name: "Rounds" }));
  });

  it("publishes every draft, naming the ones it leaves out", async () => {
    const left = fixture({ id: "0199a3f0-0000-7000-8000-000000000c32", away: fixtureSide(herons, true), entrantRemoved: true, schedule: null });
    const requests = await openAsPlanner({
      rounds: twoRounds,
      fixtures: [fixture(), left, heronsNomads],
      answers: { [`POST ${publishPath}`]: { status: 200, body: { published: 2, withRemovedEntrant: [] } } },
    });
    await press("Publish fixtures");
    type("What to publish", "all");
    await ready();
    expect(dialog().getByText("Publishes 2 fixtures.")).toBeTruthy();
    const names = within(dialog().getByRole("list", { name: "Left out, with a team no longer in the edition" }));
    expect(names.getByRole("listitem").textContent).toBe("Round 1: Kisaasi Kestrels FC v Bweyogerere Herons FC");
    submit("Publish fixtures");
    await closed();
    expect(sent(requests, "POST")[0]!.body).toEqual({ contestIds: [fixture().id, heronsNomads.id], conflictsReviewed: false });
    expect(
      panel().getByText(
        "Published 2 fixtures. 1 draft was left out, with a team no longer in the edition: Kisaasi Kestrels FC v Bweyogerere Herons FC.",
      ),
    ).toBeTruthy();
  });

  it.each([
    ["without a date", { schedule: null }, "1 draft has no date yet: set it first."],
    ["of an earlier draw", { structureChanged: true }, "1 draft is of an earlier draw: generate the fixtures again first."],
    ["with a team that left", { entrantRemoved: true }, "There is no draft to publish here."],
  ])("waits for a draft %s", async (_, change, why) => {
    const requests = await openAsPlanner({ fixtures: [fixture(change)] });
    await press("Publish fixtures");
    expect(await dialog().findByText(why)).toBeTruthy();
    expect(button()).toHaveProperty("disabled", true);
    expect(reasonOf(button())).toBe(why);
    submit("Publish fixtures");
    expect(sent(requests, "POST")).toHaveLength(0);
  });

  it("lists the conflicts that only warn, and publishes once they are ticked as reviewed", async () => {
    const requests = await openAsPlanner({
      answers: {
        [`POST ${publishPath}`]: ({ body }) =>
          (body as { conflictsReviewed: boolean }).conflictsReviewed
            ? { status: 200, body: { published: 1, withRemovedEntrant: [] } }
            : {
                status: 422,
                body: problem("FIXTURE_CONFLICT_REVIEW_REQUIRED", 422, { conflicts: [{ id: fixture().id, conflicts: [overlap("WARN")] }] }),
              },
      },
    });
    await press("Publish fixtures");
    await ready();
    submit("Publish fixtures");
    const listed = within(await dialog().findByRole("list", { name: "Conflicts of Kisaasi Kestrels FC v Nakawa Nomads FC" }));
    expect(listed.getByRole("listitem").textContent).toMatch(/^Check: The venue has another fixture too close to it: Nakawa Nomads FC v/);
    expect(button()).toHaveProperty("disabled", true);
    // Another choice starts the review again.
    fireEvent.click(dialog().getByRole("checkbox"));
    type("What to publish", "all");
    expect(dialog().queryByRole("checkbox")).toBeNull();
    await ready();
    submit("Publish fixtures");
    expect((await dialog().findByRole("checkbox")).getAttribute("aria-checked")).toBe("false");
    fireEvent.click(dialog().getByRole("checkbox"));
    await ready();
    submit("Publish fixtures");
    await closed();
    expect(sent(requests, "POST").map((request) => request.body)).toEqual([
      { contestIds: [fixture().id], conflictsReviewed: false },
      { contestIds: [fixture().id], conflictsReviewed: false },
      { contestIds: [fixture().id], conflictsReviewed: true },
    ]);
  });

  it("names a team that left between the read and the publish", async () => {
    await openAsPlanner({
      rounds: twoRounds,
      fixtures: [fixture(), heronsNomads],
      answers: { [`POST ${publishPath}`]: { status: 200, body: { published: 1, withRemovedEntrant: [heronsNomads.id] } } },
    });
    await press("Publish fixtures");
    type("What to publish", "all");
    await ready();
    submit("Publish fixtures");
    await closed();
    expect(panel().getByText(/^Published 1 fixture\. 1 draft was left out/)).toBeTruthy();
  });

  it("reads the drafts again after a refusal, and names the one that has no date any more", async () => {
    let refused = false;
    const undated = fixture({ schedule: null });
    await openAsPlanner({
      answers: {
        [`GET ${fixturesPath}`]: () => page([refused ? undated : fixture()]),
        [`POST ${publishPath}`]: () => {
          refused = true;
          return { status: 422, body: problem("FIXTURE_NOT_SCHEDULED", 422, { fixtures: [undated.id] }) };
        },
      },
    });
    await press("Publish fixtures");
    await ready();
    submit("Publish fixtures");
    const names = within(await dialog().findByRole("list", { name: "Without a date" }));
    expect(names.getByRole("listitem").textContent).toBe(kestrelsNomads);
    expect(dialog().getByRole("alert")).toBeTruthy();
    expect(button()).toHaveProperty("disabled", true);
    expect(reasonOf(button())).toBe("1 draft has no date yet: set it first.");
  });

  it("takes no tick for a fixture that is gone meanwhile, and asks again", async () => {
    const requests = await openAsPlanner({
      answers: {
        [`POST ${publishPath}`]: {
          status: 422,
          body: problem("FIXTURE_CONFLICT_REVIEW_REQUIRED", 422, { conflicts: [{ id: heronsNomads.id, conflicts: [overlap("WARN")] }] }),
        },
      },
    });
    await press("Publish fixtures");
    await ready();
    submit("Publish fixtures");
    expect(await dialog().findByText(/^Some of these fixtures changed meanwhile/)).toBeTruthy();
    expect(dialog().queryByRole("checkbox")).toBeNull();
    await ready();
    submit("Publish fixtures");
    await waitFor(() => expect(sent(requests, "POST")).toHaveLength(2));
    expect(sent(requests, "POST")[1]!.body).toMatchObject({ conflictsReviewed: false });
  });

  it("cuts a long list of drafts without a date until asked", async () => {
    await openAsPlanner({
      fixtures: Array.from({ length: 12 }, (_, index) => fixture({ id: `0199a3f0-0000-7000-8000-000000000d${10 + index}`, schedule: null })),
    });
    await press("Publish fixtures");
    const names = within(await dialog().findByRole("list", { name: "Without a date" }));
    expect(names.getAllByRole("listitem")).toHaveLength(10);
    submit("Show all 12");
    expect(names.getAllByRole("listitem")).toHaveLength(12);
  });

  it("offers no tick for conflicts that must be fixed, and cuts a long list until asked", async () => {
    const many = Array.from({ length: 7 }, (_, index) => ({
      code: "ENTRANT_OVERLAP" as const,
      severity: "REFUSE" as const,
      other: conflicting({ id: `0199a3f0-0000-7000-8000-000000000f0${index}` }),
    }));
    await openAsPlanner({
      answers: {
        [`POST ${publishPath}`]: { status: 409, body: problem("FIXTURE_CONFLICT", 409, { conflicts: [{ id: fixture().id, conflicts: many }] }) },
      },
    });
    await press("Publish fixtures");
    await ready();
    submit("Publish fixtures");
    const lines = async () =>
      within(await dialog().findByRole("list", { name: "Conflicts of Kisaasi Kestrels FC v Nakawa Nomads FC" })).getAllByRole("listitem");
    expect(await lines()).toHaveLength(5);
    expect((await lines())[0]!.textContent).toMatch(/^Fix before publishing: /);
    expect(dialog().getByText("And 2 more.")).toBeTruthy();
    expect(dialog().queryByRole("checkbox")).toBeNull();
    submit("Show every conflict");
    expect(await lines()).toHaveLength(7);
  });

  it.each([
    ["registration opens", {}, "Fixtures can be published once registration opens."],
    ["the edition starts", { entryMode: "DIRECT" as const }, "Fixtures can be published once the edition starts."],
  ])("waits until %s, while drafts can still be dated", async (_, change, why) => {
    await openAsPlanner({ shown: { ...edition2027, status: "DRAFT", ...change } });
    const open = await panel().findByRole("button", { name: "Publish fixtures" });
    expect(open).toHaveProperty("disabled", true);
    expect(reasonOf(open)).toBe(why);
    expect(panel().getByRole("button", { name: "Set dates and venues" })).toHaveProperty("disabled", false);
  });

  it("isn't offered without the action, nor without a draft", async () => {
    await openAsPlanner({ tenantWide: tenantCapabilities(planner.filter((action) => action !== "fixture.publish")) });
    await panel().findByRole("button", { name: "Set dates and venues" });
    expect(panel().queryByRole("button", { name: "Publish fixtures" })).toBeNull();
    cleanup();
    await openAsPlanner({ rounds: { ...published, items: [fixtureRound(1, { drafts: 0, published: 1 })] } });
    await panel().findByRole("button", { name: "Add a fixture" });
    expect(panel().queryByRole("button", { name: "Publish fixtures" })).toBeNull();
  });
});

describe("Changes to a published fixture", () => {
  const changer = tenantCapabilities([...planner, "fixture.reschedule", "contest.postpone", "contest.cancel"]);
  const shown = fixture({ publication: "PUBLISHED", version: 7 });
  const oneFixture = `${fixturesPath}/${shown.id}`;
  const detail = (overrides: Partial<Fixture> = {}) => ({ ...shown, version: 8, scheduleVersions: [], statusChanges: [], ...overrides });
  const openPublished = (published_: Partial<Fixture> = {}, answers: Answers = {}, setup: Parameters<typeof open>[0] = {}) =>
    openAsPlanner({
      tenantWide: changer,
      rounds: { ...published, items: [fixtureRound(1, { drafts: 0, published: 1 })] },
      fixtures: [{ ...shown, ...published_ }],
      ...setup,
      answers,
    });
  const confirm = (name: string) => dialog().getByRole("button", { name });

  it("reschedules from the version read, with a reason and a public note", async () => {
    const requests = await openPublished({}, {
      [`POST ${oneFixture}/reschedule`]: { status: 200, body: detail({ schedule: schedule("2027-02-07", "16:00") }) },
    });
    await press(`Reschedule: ${kestrelsNomads}`);
    expect(dialog().getByText("By the clocks of Africa/Kampala.")).toBeTruthy();
    type("Date", "");
    submit("Reschedule");
    expect(await dialog().findByText("Give the day.")).toBeTruthy();
    expect(dialog().getByText("Give a reason: it is kept in the fixture's history.")).toBeTruthy();
    expect(sent(requests, "POST")).toHaveLength(0);

    type("Date", "2027-02-07");
    type("Start time", "16:00");
    type("Reason", "The venue is booked on Saturday");
    type("Public note (optional)", "Moved to Sunday");
    submit("Reschedule");
    await closed();
    const [request] = sent(requests, "POST");
    expect(request!.headers.get("If-Match")).toBe('"7"');
    expect(request!.body).toEqual({
      date: "2027-02-07",
      time: "16:00",
      venueId: shown.venue!.id,
      reason: "The venue is booked on Saturday",
      publicNote: "Moved to Sunday",
      conflictsReviewed: false,
    });
    expect(panel().getByText(`Rescheduled ${kestrelsNomads}: Sun, 7 Feb 2027, 16:00, at Bukoto Community Stadium.`)).toBeTruthy();
  });

  it("reviews the new time's conflicts, and again once the time changes", async () => {
    const warned = problem("FIXTURE_CONFLICT_REVIEW_REQUIRED", 422, {
      conflicts: [{ id: shown.id, conflicts: [{ code: "VENUE_OVERLAP", severity: "WARN", other: conflicting() }] }],
    });
    const requests = await openPublished({ status: "POSTPONED", schedule: null }, {
      [`POST ${oneFixture}/reschedule`]: ({ body }) =>
        (body as { conflictsReviewed: boolean }).conflictsReviewed
          ? { status: 200, body: detail() }
          : { status: 422, body: warned },
    });
    await press(`Reschedule: ${kestrelsNomads}`);
    expect(dialog().getByText(/^The fixture is postponed: a day and time put it back on/)).toBeTruthy();
    type("Date", "2027-02-06");
    type("Start time", "15:00");
    type("Reason", "The pitch dried");
    submit("Reschedule");
    expect(await dialog().findByText(/^: The venue has another fixture too close to it/, { exact: false })).toBeTruthy();
    expect(confirm("Reschedule")).toHaveProperty("disabled", true);

    type("Start time", "15:30");
    await waitFor(() => expect(dialog().queryByRole("checkbox")).toBeNull());
    expect(dialog().queryByRole("alert")).toBeNull();
    submit("Reschedule");
    fireEvent.click(await dialog().findByRole("checkbox"));
    submit("Reschedule");
    await closed();
    expect(sent(requests, "POST").map((request) => request.body)).toMatchObject([
      { time: "15:00", conflictsReviewed: false },
      { time: "15:30", conflictsReviewed: false },
      { time: "15:30", conflictsReviewed: true },
    ]);
  });

  it("offers no tick for a conflict that must be fixed", async () => {
    await openPublished({}, {
      [`POST ${oneFixture}/reschedule`]: {
        status: 409,
        body: problem("FIXTURE_CONFLICT", 409, {
          conflicts: [{ id: shown.id, conflicts: [{ code: "ENTRANT_OVERLAP", severity: "REFUSE", other: conflicting() }] }],
        }),
      },
    });
    await press(`Reschedule: ${kestrelsNomads}`);
    type("Reason", "The venue is booked");
    submit("Reschedule");
    expect(await dialog().findByText("Fix before rescheduling")).toBeTruthy();
    expect(dialog().queryByRole("checkbox")).toBeNull();
  });

  it.each([
    ["Postpone", "postpone", "Postponed"],
    ["Cancel fixture", "cancel", "Cancelled"],
  ])("%s takes a reason, and a note only when given", async (label, move, done) => {
    const requests = await openPublished({}, { [`POST ${oneFixture}/${move}`]: { status: 200, body: detail() } });
    await press(`${label}: ${kestrelsNomads}`);
    submit(label);
    expect(await dialog().findByText("Give a reason: it is kept in the fixture's history.")).toBeTruthy();
    expect(sent(requests, "POST")).toHaveLength(0);
    type("Reason", "Waterlogged pitch");
    submit(label);
    await closed();
    const [request] = sent(requests, "POST");
    expect(request!.headers.get("If-Match")).toBe('"7"');
    expect(request!.body).toEqual({ reason: "Waterlogged pitch", publicNote: null });
    expect(panel().getByText(`${done} ${kestrelsNomads}.`)).toBeTruthy();
    expect(document.activeElement).toBe(panel().getByRole("heading", { name: "Round 1" }));
  });

  it("closes once the fixtures are read again, so the next change starts from the new version", async () => {
    let version = 7;
    let release: () => void = () => {};
    const held = new Promise<void>((resolve) => (release = resolve));
    const requests = await openPublished({}, {
      [`GET ${fixturesPath}`]: () => page([{ ...shown, version }]),
      [`POST ${oneFixture}/reschedule`]: () => {
        version = 8;
        return { status: 200, body: detail() };
      },
      [`POST ${oneFixture}/postpone`]: { status: 200, body: detail() },
    });
    await press(`Reschedule: ${kestrelsNomads}`);
    const fetchNow = globalThis.fetch;
    vi.stubGlobal("fetch", async (request: Request) => {
      if (version === 8 && request.method === "GET") await held;
      return fetchNow(request);
    });
    type("Reason", "The venue is booked");
    submit("Reschedule");
    await waitFor(() => expect(sent(requests, "POST")).toHaveLength(1));
    expect(dialog().getByRole("button", { name: "Saving…" })).toBeTruthy();
    await act(async () => release());
    await closed();
    await press(`Postpone: ${kestrelsNomads}`);
    type("Reason", "Waterlogged pitch");
    submit("Postpone");
    await closed();
    expect(sent(requests, "POST")[1]!.headers.get("If-Match")).toBe('"8"');
  });

  it("offers to read again a fixture that someone else changed", async () => {
    await openPublished({}, { [`POST ${oneFixture}/postpone`]: { status: 409, body: problem("CONTEST_CONCURRENCY_CONFLICT", 409) } });
    await press(`Postpone: ${kestrelsNomads}`);
    type("Reason", "Waterlogged pitch");
    submit("Postpone");
    expect(await dialog().findByRole("button", { name: /reload/i })).toBeTruthy();
    expect(confirm("Postpone")).toHaveProperty("disabled", true);
  });

  it("replaces a cancelled fixture by its pairing", async () => {
    const requests = await openPublished({ status: "CANCELLED" }, {
      [`POST ${fixturesPath}`]: { status: 201, body: detail({ publication: "DRAFT", source: "MANUAL", schedule: null }) },
    });
    await press(`Add a replacement: ${kestrelsNomads}`);
    expect(screen.queryByRole("button", { name: /^(Reschedule|Postpone|Cancel fixture): / })).toBeNull();
    submit("Add replacement");
    await closed();
    expect(sent(requests, "POST")[0]!.body).toEqual({ pairingId: shown.pairingId });
    expect(panel().getByText(`Added a replacement for ${kestrelsNomads} to Round 1, as a draft without a date.`)).toBeTruthy();
  });

  it("offers a postponed fixture a new date or its cancellation, not a second postponement", async () => {
    await openPublished({ status: "POSTPONED", schedule: null });
    await panel().findByRole("button", { name: `Reschedule: ${kestrelsNomads}` });
    expect(panel().getByRole("button", { name: `Cancel fixture: ${kestrelsNomads}` })).toBeTruthy();
    expect(panel().queryByRole("button", { name: /^Postpone: / })).toBeNull();
    expect(panel().queryByRole("button", { name: /^Add a replacement: / })).toBeNull();
  });

  it("shows the history to every reader, with no names, and only that", async () => {
    const history = {
      ...detail(),
      scheduleVersions: [],
      statusChanges: [
        {
          from: "NOT_STARTED",
          to: "POSTPONED",
          reason: "Waterlogged pitch",
          publicNote: "New date soon",
          actorKind: "USER",
          actorId: "0199a3f0-0000-7000-8000-000000000001",
          occurredAt: "2027-02-05T09:00:00Z",
        },
      ],
    };
    await openPublished({}, { [`GET ${oneFixture}`]: { status: 200, body: history } }, { tenantWide: tenantCapabilities(viewer) });
    await press(`History: ${kestrelsNomads}`);
    const [entry] = within(await dialog().findByRole("list", { name: "History" })).getAllByRole("listitem");
    expect(entry!.textContent).toBe("Postponed5 Feb 2027, 12:00Reason: Waterlogged pitchPublic note: New date soon");
    fireEvent.click(dialog().getAllByRole("button", { name: "Close" })[0]!);
    await closed();
    expect(panel().queryByRole("button", { name: /^(Reschedule|Postpone|Cancel fixture): / })).toBeNull();
  });

  it("is disabled with the reason in a cancelled edition, its history aside", async () => {
    await openPublished({}, {}, { shown: { ...edition2027, status: "CANCELLED" } });
    const button = await panel().findByRole("button", { name: `Reschedule: ${kestrelsNomads}` });
    expect(button).toHaveProperty("disabled", true);
    expect(reasonOf(button)).toMatch(/^The edition is cancelled/);
    expect(panel().getByRole("button", { name: `History: ${kestrelsNomads}` })).toHaveProperty("disabled", false);
  });
});

describe("what is being typed, when the page is read again behind it", () => {
  const changer = tenantCapabilities([...planner, "fixture.reschedule", "contest.postpone", "contest.cancel"]);
  const base = {
    [`GET ${editionPath}/structure`]: { status: 200, body: drawnStructure({ status: "PUBLISHED" }) },
    [`GET ${editionPath}/registrations`]: { status: 200, body: { items: [nomads, kestrels, swifts] } },
  };
  it("keeps a typed reason when a reconnect's read of the rounds fails", async () => {
    let fail = false;
    const shown = fixture({ publication: "PUBLISHED", version: 7 });
    await open({
      tenantWide: changer,
      fixtures: [shown],
      answers: {
        ...base,
        [`GET ${fixturesPath}/rounds`]: () =>
          fail
            ? { status: 503, body: problem("PLATFORM_UNAVAILABLE", 503) }
            : { status: 200, body: { ...published, items: [fixtureRound(1, { drafts: 0, published: 1 })] } },
      },
    });
    await press("Reschedule: Kisaasi Kestrels FC v Nakawa Nomads FC");
    type("Reason", "The venue is booked on Saturday");
    fail = true;
    await reconnect();
    fail = false;
    await reconnect();
    const reason = screen.queryByRole("dialog") ? (dialog().getByLabelText("Reason") as HTMLTextAreaElement).value : "(dialog gone)";
    expect(reason).toBe("The venue is booked on Saturday");
  });
});

describe("a cancelled fixture without a venue", () => {
  it("doesn't say a cancelled fixture's venue is to be confirmed", async () => {
    await open({ fixtures: [fixture({ publication: "PUBLISHED", status: "CANCELLED", schedule: null, venue: null })] });
    const item = (await panel().findByText("Kisaasi Kestrels FC v Nakawa Nomads FC")).closest("li")!;
    expect(item.textContent).not.toContain("Venue to be confirmed");
  });
});
