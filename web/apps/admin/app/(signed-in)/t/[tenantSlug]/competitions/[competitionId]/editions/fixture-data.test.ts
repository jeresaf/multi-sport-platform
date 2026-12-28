// The words and facts of an edition's fixtures (S10 D23): the checklist's steps, a round's counts, and conflicts.
import { describe, expect, it } from "vitest";
import { editionDetail } from "@/test/competitions";
import { conflicting, fixture, fixtureRound, slot } from "@/test/fixtures";
import { editionChecklist } from "./edition-data";
import {
  conflictWords,
  fixtureName,
  fixtureSteps,
  generatedWords,
  roundCounts,
  roundDays,
  roundName,
  startTime,
  type FixtureConflict,
  type FixtureRound,
} from "./fixture-data";

const editionId = editionDetail().id;
const nothing = { drafts: 0, firstDay: null, lastDay: null };
const steps = (items: FixtureRound[], structurePublished = true) =>
  fixtureSteps({ structurePublished, items }).map(({ done, facts }) => [done, facts]);

describe("The checklist's fixture steps", () => {
  it("say how far the fixtures are", () => {
    expect(steps([], false)).toEqual([
      [false, "Publish the draw first"],
      [false, "None for the published draw yet"],
      [false, "None for the published draw yet"],
    ]);
    expect(steps([fixtureRound(1, nothing), fixtureRound(2, nothing)])[0]).toEqual([false, "Not generated"]);
    expect(steps([fixtureRound(1), fixtureRound(2, nothing)])[0]).toEqual([false, "Some rounds have none: generate again"]);
    expect(steps([fixtureRound(1, { drafts: 2, undated: 1 }), fixtureRound(2, { drafts: 0, published: 1, postponed: 1 })])).toEqual([
      [true, "4 fixtures"],
      [false, "1 of 2 drafts without a date"],
      [false, "2 of 4 published"],
    ]);
    expect(steps([fixtureRound(1, { drafts: 0, published: 1 })])).toEqual([
      [true, "1 fixture"],
      [true, "No drafts left to date"],
      [true, "1 of 1 published"],
    ]);
  });

  it("ask to generate again while drafts of an earlier draw are left", () => {
    // Dated or published before the new draw, they complete nothing.
    const earlier = { structureChanged: true, drafts: 0 };
    expect(steps([fixtureRound(1, nothing), fixtureRound(2, { ...earlier, drafts: 3 })])).toEqual([
      [false, "3 drafts of an earlier draw: generate again"],
      [false, "None for the published draw yet"],
      [false, "None for the published draw yet"],
    ]);
    expect(steps([fixtureRound(1, nothing), fixtureRound(2, { ...earlier, cancelled: 3 })])).toEqual([
      [false, "Not generated"],
      [false, "None for the published draw yet"],
      [false, "None for the published draw yet"],
    ]);
  });

  it("leave cancelled fixtures out of the dates and the publishing", () => {
    expect(steps([fixtureRound(1, { drafts: 1, published: 2, cancelled: 1 })])).toEqual([
      [true, "4 fixtures"],
      [true, "Every draft has a date"],
      [false, "2 of 3 published"],
    ]);
  });

  it("claim nothing while the fixtures aren't read", () => {
    expect(fixtureSteps(null).map((step) => step.facts)).toEqual(Array(3).fill("Reading the fixtures…"));
    expect(fixtureSteps(undefined).every((step) => !step.done && step.facts === "The fixtures couldn't be read")).toBe(true);
  });

  it("stand after the draw and around Start, and only when they are given", () => {
    const keys = (fixtures: ReturnType<typeof fixtureSteps>) => editionChecklist(editionDetail(), fixtures).map((step) => step.key);
    expect(keys(fixtureSteps(null)).slice(3)).toEqual(["structure", "generate", "schedule", "start", "publishFixtures"]);
    expect(keys([]).slice(3)).toEqual(["structure", "start"]);
    expect(editionChecklist(editionDetail({ status: "CANCELLED" }), fixtureSteps(null))).toEqual([]);
  });
});

describe("A round's words", () => {
  it("count its fixtures and give its days", () => {
    expect(roundCounts(fixtureRound(1, nothing))).toBe("No fixtures yet");
    expect(roundCounts(fixtureRound(1, { drafts: 2, published: 3, postponed: 1, cancelled: 1, abandoned: 1, undated: 1, conflicts: 1 }))).toBe(
      "2 drafts, 3 published, 1 postponed, 1 cancelled, 1 abandoned, 1 without a date, 1 in conflict",
    );
    expect(roundDays(fixtureRound(1))).toBe("6 Feb 2027");
    expect(roundDays({ firstDay: "2027-02-06", lastDay: "2027-02-07" })).toBe("6 Feb 2027 to 7 Feb 2027");
    expect(roundDays({ firstDay: null, lastDay: null })).toBeNull();
    expect(roundName(fixtureRound(2), false)).toBe("Round 2");
    expect(roundName(fixtureRound(2, { structureChanged: true }), true)).toBe("Table: Round 2 (not of the published draw)");
  });
});

describe("A fixture's words", () => {
  it("name a side not decided yet by its pairing, and the time zone only when it isn't the organisation's", () => {
    expect(fixtureName({ home: slot("WINNER_OF", "SEMI_FINALS_1"), away: slot("LOSER_OF", "SEMI_FINALS_2") })).toBe(
      "Winner of Semi finals, pairing 1 v Loser of Semi finals, pairing 2",
    );
    expect(startTime({ localTime: "15:00", timeZone: "Africa/Kampala" }, "Africa/Kampala")).toBe("15:00");
    expect(startTime({ localTime: "15:00", timeZone: "Africa/Kigali" }, "Africa/Kampala")).toBe("15:00 (Africa/Kigali)");
  });

  const other = conflicting();
  const elsewhere = conflicting({ editionId: "0199a3f0-0000-7000-8000-0000000009e9", competitionName: "Metro Cup" });
  const waiting = conflicting({ home: { kind: "WINNER_OF", team: null, sourcePairingCode: "ROUND_1_1" } });
  const named = "Nakawa Nomads FC v Bweyogerere Herons FC, Sat, 6 Feb 2027, 16:00";
  it.each([
    ["ENTRANT_OVERLAP", other, `One of its teams plays another fixture too close to it: ${named}.`],
    ["VENUE_OVERLAP", elsewhere, `The venue has another fixture too close to it: ${named} (Metro Cup, 2027).`],
    ["VENUE_UNAVAILABLE", null, "The venue is temporarily unavailable, closed or archived."],
    ["VENUE_VARIANT_UNLISTED", null, "The venue doesn't list the edition's sport variant."],
    ["OUTSIDE_EDITION", null, "Its day is outside the edition's dates."],
    ["BEFORE_FEEDER", other, `It starts before the fixture that decides one of its sides should be over: ${named}.`],
    [
      "BEFORE_FEEDER",
      waiting,
      "The fixture waiting for its result starts before it should be over: Winner of Round 1, pairing 1 v Bweyogerere Herons FC, Sat, 6 Feb 2027, 16:00.",
    ],
  ] as const)("say what is wrong: %s", (code, clash, words) => {
    const conflict: FixtureConflict = { code, severity: "WARN", other: clash };
    expect(conflictWords(conflict, fixture(), editionId, "Africa/Kampala")).toBe(words);
  });

  it("say what generating did", () => {
    const drawId = "0199a3f0-0000-7000-8000-000000000d01";
    expect(generatedWords({ drawId, created: 3, removedGenerated: 0, removedManual: 0 })).toBe("Made 3 draft fixtures.");
    expect(generatedWords({ drawId, created: 0, removedGenerated: 0, removedManual: 0 })).toBe(
      "Every pairing already has its fixture: none was made.",
    );
    expect(generatedWords({ drawId, created: 1, removedGenerated: 5, removedManual: 1 })).toBe(
      "Deleted 6 drafts of an earlier draw, 1 of them added by hand. Made 1 draft fixture.",
    );
  });
});
