// An edition's rules data (S09 D7): when an amendment is taken, why not otherwise, and what changed between versions.
import { describe, expect, it } from "vitest";
import { editionDetail } from "@/test/competitions";
import { ringLeague } from "@/test/ruleset-templates";
import type { EditionStatus } from "./edition-data";
import { amendClosedNote, rulesChanged, takesAmendment } from "./rules-data";

const frozenRules = editionDetail().rules;
const draftRules = { ...frozenRules, currentVersion: null };

describe("takesAmendment", () => {
  it.each<[EditionStatus, boolean]>([
    ["DRAFT", false],
    ["REGISTRATION_OPEN", true],
    ["REGISTRATION_CLOSED", true],
    ["IN_PROGRESS", true],
    ["CANCELLED", false],
  ])("frozen rules in %s: %s", (status, expected) => {
    expect(takesAmendment({ status, rules: frozenRules })).toBe(expected);
  });

  it("never for rules not frozen yet", () => {
    expect(takesAmendment({ status: "DRAFT", rules: draftRules })).toBe(false);
  });
});

describe("amendClosedNote", () => {
  it("is null when an amendment is taken, and says why otherwise", () => {
    expect(amendClosedNote({ status: "IN_PROGRESS", rules: frozenRules })).toBeNull();
    expect(amendClosedNote({ status: "DRAFT", rules: draftRules })).toMatch(/change with Edit edition/);
    expect(amendClosedNote({ status: "DRAFT", rules: frozenRules })).toMatch(/once the edition starts/);
    expect(amendClosedNote({ status: "CANCELLED", rules: frozenRules })).toMatch(/cancelled/);
  });
});

describe("rulesChanged", () => {
  it("lists the template's rules whose value differs, in the template's order, the template's own value as undefined", () => {
    expect(
      rulesChanged(
        ringLeague,
        { "standings.points.win": 4, "standings.h2h_reapply": true },
        { "contest.period_seconds.FIRST_SPELL": 720, "standings.h2h_reapply": true },
      ),
    ).toEqual([
      { path: "standings.points.win", before: 4, after: undefined },
      { path: "contest.period_seconds.FIRST_SPELL", before: undefined, after: 720 },
    ]);
  });

  it("compares lists by their order, and leaves out paths the template doesn't list", () => {
    expect(
      rulesChanged(
        ringLeague,
        { "standings.tiebreakers": ["POINTS", "COIN_TOSS"], "lineup.unknown": 1 },
        { "standings.tiebreakers": ["COIN_TOSS", "POINTS"], "lineup.unknown": 2 },
      ).map((change) => change.path),
    ).toEqual(["standings.tiebreakers"]);
  });
});
