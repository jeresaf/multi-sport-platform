// An edition's rosters (S09 T6d1, D9, D11): the decisions a roster's status allows, why a roster is closed, the reasons
// in words, which entries can be overridden, and what Lock all would lock.
import { describe, expect, it } from "vitest";
import { editionDetail } from "@/test/competitions";
import { akelloEntry, eligibility, kestrelsRoster, mukasaEntry, ochiengEntry, rosterEntry, rosterList, ssekandiEntry } from "@/test/rosters";
import { eligibilitySummary } from "./[editionId]/rosters-tab";
import {
  lockableCount,
  overrideRefusal,
  reasonWords,
  rosterClosedNote,
  rosterMovesFrom,
  type RosterStatus,
} from "./roster-data";

const open = editionDetail();

describe("rosterMovesFrom", () => {
  it.each<[RosterStatus, string[]]>([
    ["DRAFT", []],
    ["SUBMITTED", ["approve", "return"]],
    ["APPROVED", ["lock"]],
    ["LOCKED", ["reopen"]],
    ["REOPENED", []],
  ])("offers a %s roster %j", (status, moves) => {
    expect(rosterMovesFrom({ status, registrationStatus: "APPROVED" }, open)).toEqual(moves);
  });

  it("offers nothing for an entrant no longer entered or in a cancelled edition", () => {
    expect(rosterMovesFrom({ status: "SUBMITTED", registrationStatus: "WITHDRAWN" }, open)).toEqual([]);
    expect(rosterMovesFrom({ status: "SUBMITTED", registrationStatus: "DISQUALIFIED" }, open)).toEqual([]);
    expect(rosterMovesFrom({ status: "APPROVED", registrationStatus: "APPROVED" }, { status: "CANCELLED" })).toEqual([]);
  });

  it("works in every other edition status", () => {
    expect(rosterMovesFrom({ status: "APPROVED", registrationStatus: "APPROVED" }, { status: "IN_PROGRESS" })).toEqual([
      "lock",
    ]);
    expect(rosterMovesFrom({ status: "SUBMITTED", registrationStatus: "APPROVED" }, { status: "DRAFT" })).toEqual([
      "approve",
      "return",
    ]);
  });
});

describe("rosterClosedNote", () => {
  it("says why a roster takes no change", () => {
    expect(rosterClosedNote(kestrelsRoster, open)).toBeNull();
    expect(rosterClosedNote(kestrelsRoster, { status: "CANCELLED" })).toBe(
      "The edition is cancelled: its rosters stay as they are.",
    );
    expect(rosterClosedNote({ ...kestrelsRoster, registrationStatus: "DISQUALIFIED" }, open)).toBe(
      "Kisaasi Kestrels FC is no longer an entrant (disqualified): its roster stays as it is.",
    );
  });
});

describe("reasonWords", () => {
  const checked = eligibility({ evaluatedOn: "2027-02-06" });

  it("says each reason in words", () => {
    expect(reasonWords("MEMBERSHIP_MISSING", checked)).toBe("No current membership in the team on 6 Feb 2027.");
    expect(reasonWords("MEMBERSHIP_SUSPENDED", checked)).toBe("The membership in the team is suspended.");
    expect(reasonWords("AGE_OUT_OF_RANGE", checked)).toBe("Outside the edition's age limits.");
    expect(reasonWords("AGE_UNKNOWN", checked)).toBe("No date of birth recorded, and the edition has an age limit.");
  });

  it("says whether a minor's consent is required or recommended", () => {
    expect(reasonWords("CONSENT_MISSING", checked)).toMatch(/the consent is required\.$/);
    expect(reasonWords("CONSENT_MISSING", { ...checked, consentRequirement: "RECOMMENDED" })).toMatch(
      /the consent is recommended\.$/,
    );
  });
});

describe("overrideRefusal", () => {
  it("allows a conditional or not eligible entry, and one already overridden", () => {
    expect(overrideRefusal(ochiengEntry)).toBeNull();
    const overAge = rosterEntry({ eligibility: eligibility({ result: "INELIGIBLE", reasons: ["AGE_OUT_OF_RANGE"] }) });
    expect(overrideRefusal(overAge)).toBeNull();
    const overridden = rosterEntry({
      eligibility: eligibility({
        result: "OVERRIDDEN",
        reasons: ["AGE_OUT_OF_RANGE"],
        override: {
          overriddenResult: "INELIGIBLE",
          reason: "Birth certificate under review by the league",
          overriddenBy: "0199a3f0-0000-7000-8000-000000000001",
          overriddenAt: "2027-01-21T09:00:00Z",
          expiresOn: null,
        },
      }),
    });
    expect(overrideRefusal(overridden)).toBeNull();
  });

  it("refuses an eligible entry, one never checked, a removed one and a required consent", () => {
    expect(overrideRefusal(ssekandiEntry)).toBe("Eligible: there is nothing to override.");
    expect(overrideRefusal(rosterEntry({ eligibility: null }))).toBe("Not checked yet: check the roster again first.");
    expect(overrideRefusal(mukasaEntry)).toBe("The entry was removed.");
    expect(overrideRefusal(akelloEntry)).toBe("A guardian's consent is required by law and can't be overridden.");
    const recommended = rosterEntry({
      eligibility: eligibility({ result: "CONDITIONAL", reasons: ["CONSENT_MISSING"], consentRequirement: "RECOMMENDED" }),
    });
    expect(overrideRefusal(recommended)).toBeNull();
  });
});

describe("the list", () => {
  it("counts the approved rosters of entrants still entered", () => {
    expect(lockableCount(rosterList)).toBe(1);
    expect(lockableCount([{ status: "APPROVED", registrationStatus: "WITHDRAWN" }])).toBe(0);
  });

  it("says the eligibility counts that aren't zero", () => {
    expect(eligibilitySummary(rosterList[0]!.eligibility)).toBe("1 eligible, 1 conditional, 1 not eligible");
    expect(eligibilitySummary({ eligible: 0, conditional: 0, ineligible: 0, overridden: 2, notEvaluated: 1 })).toBe(
      "2 overridden, 1 not checked yet",
    );
    expect(eligibilitySummary(rosterList[2]!.eligibility)).toBe("No entries");
  });
});
