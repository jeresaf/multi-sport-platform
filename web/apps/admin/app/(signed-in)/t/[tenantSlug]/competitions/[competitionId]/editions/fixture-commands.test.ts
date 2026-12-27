// The fixture commands' words and rules (S10 D8, T6a2): start times as people type them, the plan's days, and what it did.
import { describe, expect, it } from "vitest";
import { conflicting, fixture, fixtureRound } from "@/test/fixtures";
import { firstToDate, parseKickOffs, plannedWords, planWords, scheduledWords } from "./fixture-commands";

describe("parseKickOffs", () => {
  it.each([
    ["09:00, 11:30", ["09:00", "11:30"]],
    ["9:00 11:30;14:00", ["09:00", "11:30", "14:00"]],
    ["23:59", ["23:59"]],
  ])("reads %s", (text, times) => expect(parseKickOffs(text)).toEqual(times));

  it.each([
    ["nothing", " "],
    ["a word", "noon"],
    ["no such time", "24:00"],
    ["one time twice", "9:00, 09:00"],
    ["a later one first", "11:30, 09:00"],
    ["thirteen", Array.from({ length: 13 }, (_, index) => `${8 + index}:00`).join(", ")],
  ])("refuses %s", (_, text) => expect(parseKickOffs(text)).toBeNull());
});

describe("planWords", () => {
  const edition = { startDate: "2027-02-06", endDate: "2027-06-05" };
  const plan = { fromRound: 1, toRound: 18, firstDate: "2027-02-06", intervalDays: 7 };

  it("says the plan's first and last day", () => {
    expect(planWords(plan, edition)).toBe("18 rounds, from Sat, 6 Feb 2027 to Sat, 5 Jun 2027.");
    expect(planWords({ ...plan, fromRound: 3, toRound: 3 }, edition)).toBe("1 round, on Sat, 6 Feb 2027.");
  });

  it("warns when it leaves the edition's dates", () => {
    expect(planWords({ ...plan, intervalDays: 8 }, edition)).toMatch(/The edition runs from 6 Feb 2027 to 5 Jun 2027: fixtures outside it show a conflict\.$/);
  });

  it.each([
    ["no day", { firstDate: "" }],
    ["rounds in the wrong order", { fromRound: 4, toRound: 2 }],
    ["no interval", { intervalDays: 0 }],
  ])("says nothing with %s", (_, change) => expect(planWords({ ...plan, ...change }, edition)).toBeNull());
});

it("the plan starts from the first round with a draft to date, else with any draft", () => {
  const dated = fixtureRound(2);
  const undated = fixtureRound(3, { undated: 1 });
  expect(firstToDate([fixtureRound(1, { drafts: 0, published: 1 }), dated, undated])).toBe(undated);
  expect(firstToDate([fixtureRound(1, { drafts: 0, published: 1 }), dated])).toBe(dated);
});

it("says what the plan did and couldn't", () => {
  expect(plannedWords({ scheduled: 5, alreadyDated: 1, withoutHomeVenue: ["a"] })).toBe(
    "Set the date of 5 drafts. 1 of the drafts dated got no venue: the home side isn't known yet, or has no open home venue. " +
      "1 draft already had a date and stays as it was.",
  );
  expect(plannedWords({ scheduled: 0, alreadyDated: 0, withoutHomeVenue: [] })).toBe("No draft was changed.");
});

it("says a draft's schedule after a change, with its conflicts counted", () => {
  const detail = (overrides: Parameters<typeof fixture>[0] = {}) => ({ ...fixture(overrides), scheduleVersions: [], statusChanges: [] });
  expect(scheduledWords(detail({ conflicts: [{ code: "VENUE_OVERLAP", severity: "WARN", other: conflicting() }] }), "Africa/Kampala")).toBe(
    "Kisaasi Kestrels FC v Nakawa Nomads FC: Sat, 6 Feb 2027, 15:00, at Bukoto Community Stadium. It has 1 conflict, shown with it.",
  );
  expect(scheduledWords(detail({ schedule: null, venue: null }), "Africa/Kampala")).toBe(
    "Kisaasi Kestrels FC v Nakawa Nomads FC: no date yet, venue to be confirmed.",
  );
});
