// The edition's Fixtures tab (S10 D23, T6a1): the rounds with their counts, a round's fixtures by day with its byes, the
// conflicts in words, Generate saying first what it deletes, who generates and why it is refused, and the checklist's steps.
import type { components } from "@msp/api-client";
import { act, cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { useSyncExternalStore } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { competitionAnswers, editionDetail, herons, kestrels, series } from "@/test/competitions";
import { conflicting, fixture, fixtureRound, fixtureSide, slot } from "@/test/fixtures";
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
    ["the edition is cancelled", { shown: { ...edition2027, status: "CANCELLED" as const } }, /^The edition is cancelled: no fixtures can be generated/],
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
