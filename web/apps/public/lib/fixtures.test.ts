import { createApiClient } from "@msp/api-client";
import { afterEach, describe, expect, it, vi } from "vitest";
import { fetchFixtureDay, fetchSports, groupFixtures, sideName, startWords, statusWords } from "./fixtures";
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
  ] as const)("says what changed: %o", (change, words) => {
    expect(statusWords(fixture(change))).toBe(words);
  });
});
