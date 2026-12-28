import { createApiClient } from "@msp/api-client";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  fetchFixtureDay,
  fetchSchedule,
  fetchSports,
  groupByDay,
  groupFixtures,
  sideName,
  startWords,
  statusTone,
  statusWords,
  type Fixture,
  type Tone,
} from "./fixtures";
import { fixture, sports, team } from "./fixtures.samples";

const kampala = "Africa/Kampala";

function clientAnswering(status: number, body: unknown) {
  const requests: Request[] = [];
  const client = createApiClient({
    baseUrl: "http://api.test",
    fetch: (request) => {
      requests.push(request);
      return Promise.resolve(
        new Response(JSON.stringify(body), {
          status,
          headers: { "content-type": status < 400 ? "application/json" : "application/problem+json" },
        }),
      );
    },
  });
  return { client, requests };
}

afterEach(() => vi.restoreAllMocks());

describe("fetchFixtureDay", () => {
  const day = { date: "2027-02-06", previousDate: null, nextDate: "2027-02-13" };
  const page = { nextCursor: null, hasMore: false };

  it("asks for the day of the site's host, or for its today without one", async () => {
    const { client, requests } = clientAnswering(200, { day, items: [fixture()], page });
    expect(await fetchFixtureDay(client, "kmsa.localhost", "2027-02-06")).toEqual({ ...day, fixtures: [fixture()] });
    await fetchFixtureDay(client, "kmsa.localhost", null);
    expect(requests.map((request) => request.url)).toEqual([
      "http://api.test/api/public/v1/fixtures?date=2027-02-06",
      "http://api.test/api/public/v1/fixtures",
    ]);
    expect(requests[0]!.headers.get("x-forwarded-host")).toBe("kmsa.localhost");
  });

  it("fails with what support needs, so the page is an error and not an empty day", async () => {
    const { client } = clientAnswering(500, { type: "x", title: "x", status: 500, code: "UNEXPECTED", correlationId: "abc.1" });
    await expect(fetchFixtureDay(client, "kmsa.localhost", null)).rejects.toThrow("API status 500, correlation ID: abc.1");
  });
});

describe("fetchSchedule", () => {
  /** Answers each address with its page; anything else is a 400, as an unknown cursor is. */
  function clientWith(pages: Record<string, { items: unknown[]; nextCursor?: string }>) {
    const asked: string[] = [];
    const client = createApiClient({
      baseUrl: "http://api.test",
      fetch: (request) => {
        const search = new URL(request.url).searchParams;
        expect(search.get("editionId")).toBe("e1");
        const key = [search.get("from") ?? "all", search.get("cursor")].filter(Boolean).join("+");
        asked.push(key);
        const found = pages[key];
        const nextCursor = found?.nextCursor ?? null;
        return Promise.resolve(
          Response.json(found ? { day: null, items: found.items, page: { nextCursor, hasMore: nextCursor !== null } } : {}, {
            status: found ? 200 : 400,
          }),
        );
      },
    });
    const read = (all: boolean, cursor: string | null = null) =>
      fetchSchedule(client, "kmsa.localhost", { editionId: "e1" }, { today: "2027-02-06", all, cursor });
    return { asked, read };
  }

  it("shows fixtures from today, and leads to the rest", async () => {
    const { asked, read } = clientWith({ "2027-02-06": { items: [fixture()], nextCursor: "c2" }, "2027-02-06+c2": { items: [fixture({ id: "f2" })] } });
    expect(await read(false)).toEqual({ fixtures: [fixture()], shows: "UPCOMING", nextCursor: "c2" });
    expect(await read(false, "c2")).toEqual({ fixtures: [fixture({ id: "f2" })], shows: "UPCOMING", nextCursor: null });
    expect(asked).toEqual(["2027-02-06", "2027-02-06+c2"]);
  });

  it("shows all when asked, and when none is coming", async () => {
    const { read } = clientWith({ "2027-02-06": { items: [] }, all: { items: [fixture()] } });
    expect((await read(true)).shows).toBe("ALL");
    expect(await read(false)).toEqual({ fixtures: [fixture()], shows: "NONE_UPCOMING", nextCursor: null });
  });

  it("starts from the first when nothing is left after the cursor", async () => {
    const { read } = clientWith({ "2027-02-06": { items: [fixture()] }, "2027-02-06+c2": { items: [] } });
    expect(await read(false, "c2")).toEqual({ fixtures: [fixture()], shows: "UPCOMING", nextCursor: null });
  });

  it("starts from the first when the cursor isn't one, and fails when the read does", async () => {
    expect((await clientWith({ all: { items: [fixture()] } }).read(true, "nonsense")).fixtures).toHaveLength(1);
    await expect(clientWith({}).read(true)).rejects.toThrow("API status 400");
  });
});

describe("fetchSports", () => {
  it("does without the names when the read fails, and logs it", async () => {
    const log = vi.spyOn(console, "error").mockImplementation(() => {});
    expect(await fetchSports(clientAnswering(500, {}).client, "kmsa.localhost")).toEqual([]);
    const broken = createApiClient({ baseUrl: "http://api.test", fetch: () => Promise.reject(new Error("no route")) });
    expect(await fetchSports(broken, "kmsa.localhost")).toEqual([]);
    expect(log).toHaveBeenCalledTimes(2);
  });
});

describe("groupFixtures", () => {
  const cup = { id: "c2", name: "Metro Cup", shortName: null, slug: "metro-cup", variant: "FOOTBALL_11" };
  const sevens = { id: "c3", name: "Metro Sevens", shortName: null, slug: "metro-sevens", variant: "RUGBY_7" };
  const cupEdition = { id: "e2", label: "2027", slug: "2027" };

  it("puts fixtures under their sport, competition and round", () => {
    const groups = groupFixtures(
      [
        fixture({ id: "1", competition: sevens, edition: { id: "e3", label: "2027", slug: "2027" } }),
        fixture({ id: "2" }),
        fixture({ id: "3", competition: cup, edition: cupEdition, roundCode: "SEMI_FINALS" }),
        fixture({ id: "4", roundCode: "ROUND_3" }),
        fixture({ id: "5" }),
      ],
      sports,
    );
    expect(
      groups.map(({ name, rounds }) => [name, rounds.map((r) => [r.competition, r.edition, r.round, r.fixtures.map((f) => f.id).join()])]),
    ).toEqual([
      [
        "Football",
        [
          ["Metro League", "2027", "Round 2", "2,5"],
          ["Metro League", "2027", "Round 3", "4"],
          ["Metro Cup", "2027", "Semi finals", "3"],
        ],
      ],
      ["Rugby 7s", [["Metro Sevens", "2027", "Round 2", "1"]]],
    ]);
  });

  it("names the stage only when the day has several of one edition, and a sport without a name by its code, last", () => {
    const groups = groupFixtures(
      [
        fixture({ id: "1", competition: { ...cup, variant: "BASKETBALL_5" }, edition: cupEdition }),
        fixture({ id: "2", stageCode: "LEAGUE" }),
        fixture({ id: "3", stageCode: "PLAYOFFS", roundCode: "FINAL" }),
      ],
      sports,
    );
    expect(groups.map((group) => group.name)).toEqual(["Football", "Basketball 5"]);
    expect(groups[0]!.rounds.map((round) => round.round)).toEqual(["League: Round 2", "Playoffs: Final"]);
    expect(groups[1]!.rounds.map((round) => round.round)).toEqual(["Round 2"]);
  });
});

describe("groupByDay", () => {
  it("puts fixtures under their day and round, naming the stage when several are shown", () => {
    const words = (fixtures: Parameters<typeof groupByDay>[0]) =>
      groupByDay(fixtures).map((group) => [group.day, group.round, group.fixtures.map((f) => f.id).join()]);
    const nextDay = { localDate: "2027-02-07" };
    expect(words([fixture({ id: "1" }), fixture({ id: "2", roundCode: "ROUND_3" }), fixture({ id: "3" }), fixture({ id: "4", ...nextDay })])).toEqual([
      ["Sat 6 Feb 2027", "Round 2", "1,3"],
      ["Sat 6 Feb 2027", "Round 3", "2"],
      ["Sun 7 Feb 2027", "Round 2", "4"],
    ]);
    expect(words([fixture({ id: "1" }), fixture({ id: "2", ...nextDay, stageCode: "PLAYOFFS", roundCode: "FINAL" })])).toEqual([
      ["Sat 6 Feb 2027", "League: Round 2", "1"],
      ["Sun 7 Feb 2027", "Playoffs: Final", "2"],
    ]);
  });
});

describe("a fixture in words", () => {
  it("names a side by its team, or by who takes the place", () => {
    expect(sideName(team("Bukoto Comets FC"))).toBe("Bukoto Comets FC");
    expect(sideName({ kind: "WINNER_OF", team: null, sourcePairingCode: "SEMI_FINALS_1" })).toBe("Winner of Semi finals, pairing 1");
  });

  it("gives its start by its own clocks, naming the zone when it isn't the organisation's", () => {
    expect(startWords(fixture(), kampala)).toBe("15:00");
    expect(startWords(fixture({ timeZone: "Africa/Kigali" }), kampala)).toBe("14:00 (Africa/Kigali)");
    expect(startWords(fixture({ startsAt: null }), kampala)).toBeNull();
  });

  it.each([
    [{}, null],
    [{ status: "POSTPONED", startsAt: null, previousStartsAt: "2027-02-06T12:00:00Z" }, "Postponed, was Sat 6 Feb, 15:00"],
    [{ status: "CANCELLED", rescheduled: true, previousStartsAt: "2027-02-06T09:00:00Z" }, "Cancelled"],
    [{ rescheduled: true, previousStartsAt: "2027-02-05T09:00:00Z" }, "Moved from Fri 5 Feb, 12:00"],
    // Only its venue changed.
    [{ rescheduled: true }, "Rescheduled"],
    [{ startingSoon: true }, "Starting soon"],
    [{ startingSoon: true, rescheduled: true, previousStartsAt: "2027-02-05T09:00:00Z" }, "Starting soon · Moved from Fri 5 Feb, 12:00"],
    [{ status: "DELAYED", rescheduled: true, previousStartsAt: "2027-02-05T09:00:00Z" }, "Delayed · Moved from Fri 5 Feb, 12:00"],
    // Once it has started, that it was moved is no news.
    [{ status: "LIVE", rescheduled: true, previousStartsAt: "2027-02-05T09:00:00Z" }, "Live"],
  ] as const)("says what changed: %o", (change, words) => {
    expect(statusWords(fixture(change))).toBe(words);
  });

  // A new status fails the type check until it has its words and its tone here (S11 D23).
  const statuses: Record<Fixture["status"], [string | null, Tone]> = {
    NOT_STARTED: [null, "warning"],
    DELAYED: ["Delayed", "warning"],
    POSTPONED: ["Postponed", "danger"],
    CANCELLED: ["Cancelled", "danger"],
    LIVE: ["Live", "live"],
    INTERRUPTED: ["Interrupted", "warning"],
    SUSPENDED: ["Suspended", "warning"],
    ABANDONED: ["Abandoned", "danger"],
    ENDED: ["Ended", "neutral"],
    CLOSED: ["Ended", "neutral"],
  };

  it.each(Object.entries(statuses))("has words and a tone for %s", (status, [words, tone]) => {
    const shown = fixture({ status: status as Fixture["status"] });
    expect([statusWords(shown), statusTone(shown)]).toEqual([words, tone]);
  });

  it("colours one that starts soon as information", () => expect(statusTone(fixture({ startingSoon: true }))).toBe("info"));
});
