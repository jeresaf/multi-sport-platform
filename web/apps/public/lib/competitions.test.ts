import { createApiClient } from "@msp/api-client";
import { describe, expect, it } from "vitest";
import { competitionHref, fetchCompetition, fetchCompetitions, openingEdition, type Edition } from "./competitions";
import { fetchTeam } from "./teams";

const edition = (label: string, startDate: string, endDate: string, status: Edition["status"] = "IN_PROGRESS"): Edition => ({
  id: label,
  label,
  slug: label,
  startDate,
  endDate,
  status,
});

describe("openingEdition", () => {
  const today = "2027-06-15";
  // The latest start first, as the API gives them.
  const y2029 = edition("2029", "2029-02-01", "2029-11-30");
  const y2028 = edition("2028", "2028-02-01", "2028-11-30");
  const y2027 = edition("2027", "2027-02-01", "2027-11-30");
  const y2026 = edition("2026", "2026-02-01", "2026-11-30");
  const y2025 = edition("2025", "2025-02-01", "2025-11-30");
  const cancelled = (one: Edition): Edition => ({ ...one, status: "CANCELLED" });

  it.each([
    ["the one running today", [y2029, y2028, y2027, y2026], y2027],
    ["one that ends today", [y2028, edition("spring", "2027-03-01", today)], edition("spring", "2027-03-01", today)],
    ["else the next to start", [y2029, y2028, y2026], y2028],
    ["else the latest", [y2026, y2025], y2026],
    ["never a cancelled one", [y2028, cancelled(y2027), y2026], y2028],
    ["none when all are cancelled", [cancelled(y2027), cancelled(y2026)], null],
  ])("opens %s", (_, editions, opens) => {
    expect(openingEdition(editions, today)).toEqual(opens);
  });
});

describe("the reads of a competition and a team", () => {
  const answering = (status: number, body: unknown = {}) => {
    const asked: string[] = [];
    const client = createApiClient({
      baseUrl: "http://api.test",
      fetch: (request) => {
        asked.push(request.url.replace("http://api.test/api/public/v1", ""));
        return Promise.resolve(Response.json(body, { status: request.url.includes("cursor=bad") ? 400 : status }));
      },
    });
    return { client, asked };
  };

  it("find nothing at an unknown address, and fail when the API does", async () => {
    const { client, asked } = answering(404);
    expect(await fetchCompetition(client, "kmsa.localhost", "no-such")).toBeNull();
    expect(await fetchTeam(client, "kmsa.localhost", "no-such")).toBeNull();
    expect(asked).toEqual(["/competitions/no-such", "/teams/no-such"]);
    await expect(fetchCompetition(answering(500).client, "kmsa.localhost", "x")).rejects.toThrow("API status 500");
    await expect(fetchTeam(answering(500).client, "kmsa.localhost", "x")).rejects.toThrow("API status 500");
  });

  it("list competitions from the first when the cursor isn't one", async () => {
    const { client, asked } = answering(200, { items: [], page: { nextCursor: null, hasMore: false } });
    expect(await fetchCompetitions(client, "kmsa.localhost", "bad")).toEqual({ competitions: [], nextCursor: null });
    expect(asked).toEqual(["/competitions?limit=100&cursor=bad", "/competitions?limit=100"]);
  });
});

it("links a competition, with its edition", () => {
  expect(competitionHref("metro-league")).toBe("/competitions/metro-league");
  expect(competitionHref("metro-league", "2027")).toBe("/competitions/metro-league?edition=2027");
});
