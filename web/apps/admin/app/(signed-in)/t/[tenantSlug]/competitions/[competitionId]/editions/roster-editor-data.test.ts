// Building a roster (S09 T6d2a, D9, D10, D11): when entries change, what a roster still needs to be submitted, what
// submitting does, and refusals in words: who wears a number, which team holds a player, and the players a refused
// submit lists with their reasons.
import { describe, expect, it } from "vitest";
import { ApiProblem } from "@/lib/api";
import { problem } from "@/test/render";
import { akelloEntry, draftRoster, eligibility, kestrelsRoster, ochiengEntry } from "@/test/rosters";
import type { RosterStatus } from "./roster-data";
import {
  ineligibleListed,
  isFull,
  personRefusal,
  shirtNumberRefusal,
  shortfallNote,
  submitDescription,
  takesEntries,
} from "./roster-editor-data";

const refusal = (code: string, status: number, extra: Record<string, unknown> = {}) =>
  new ApiProblem(problem(code, status, extra), status);

describe("takesEntries", () => {
  it.each<[RosterStatus, boolean]>([
    ["DRAFT", true],
    ["SUBMITTED", false],
    ["APPROVED", false],
    ["LOCKED", false],
    ["REOPENED", true],
  ])("a %s roster takes entries: %s", (status, expected) => {
    expect(takesEntries({ status })).toBe(expected);
  });
});

describe("what a roster still needs", () => {
  it("says how many entries are missing below the minimum", () => {
    expect(shortfallNote(draftRoster)).toBe("Add 1 more entry to submit: the rules ask for at least 3.");
    expect(shortfallNote({ ...draftRoster, entries: [] })).toBe("Add 3 more entries to submit: the rules ask for at least 3.");
  });

  it("says nothing at or above the minimum", () => {
    expect(shortfallNote(kestrelsRoster)).toBeNull();
  });

  it("is full at the rules' maximum", () => {
    expect(isFull(kestrelsRoster)).toBe(false);
    expect(isFull({ ...kestrelsRoster, limits: { ...kestrelsRoster.limits, max: 3 } })).toBe(true);
  });

  it("says what submitting does, with and without the competition's approval", () => {
    expect(submitDescription(draftRoster)).toMatch(/^The competition then approves Kisaasi Kestrels FC's roster or returns it/);
    expect(submitDescription({ ...draftRoster, limits: { ...draftRoster.limits, requiresApproval: false } })).toMatch(
      /don't ask for approval: Kisaasi Kestrels FC's roster is approved at once/,
    );
  });
});

describe("refusals in words", () => {
  it("names who wears a taken number", () => {
    const taken = refusal("ROSTER_SHIRT_NUMBER_TAKEN", 409, {
      heldBy: { rosterId: draftRoster.id, entryId: ochiengEntry.id, name: "Peter Ochieng" },
    });
    expect(shirtNumberRefusal(taken, "15", "edit")).toBe("Peter Ochieng wears 15. Choose another number, or none.");
    // Adding can't leave the number out: an empty field takes the membership's.
    expect(shirtNumberRefusal(taken, "15", "add")).toBe(
      "Peter Ochieng wears 15. Choose another number: an empty field takes the membership's.",
    );
    expect(shirtNumberRefusal(refusal("ROSTER_FULL", 409), "15", "add")).toBeUndefined();
  });

  it("names the team holding a player on another roster", () => {
    const held = refusal("ROSTER_PERSON_ON_ANOTHER_ROSTER", 409, {
      heldBy: { rosterId: "0199a3f0-0000-7000-8000-000000000d02", entryId: null, name: "Ntinda Swifts FC" },
    });
    expect(personRefusal(held, "Brenda Akello")).toBe(
      "Brenda Akello is already on Ntinda Swifts FC's roster in this edition. A player can be on one roster of an edition.",
    );
    expect(personRefusal(refusal("ROSTER_PERSON_ALREADY_ADDED", 409), "Brenda Akello")).toBe(
      "Brenda Akello is already on this roster.",
    );
    expect(personRefusal(refusal("ROSTER_PERSON_NOT_A_MEMBER", 422), "Brenda Akello")).toMatch(/isn't one of the team's players/);
    expect(personRefusal(refusal("ROSTER_FULL", 409), "Brenda Akello")).toBeUndefined();
  });

  it("lists a refused submit's players by name, with their reasons in words", () => {
    const refused = refusal("ROSTER_INELIGIBLE_ENTRIES", 422, {
      ineligibleEntries: [
        { entryId: akelloEntry.id, personId: akelloEntry.person.id, reasons: ["CONSENT_MISSING"] },
        { entryId: ochiengEntry.id, personId: ochiengEntry.person.id, reasons: ["MEMBERSHIP_MISSING"] },
      ],
    });
    const roster = {
      ...kestrelsRoster,
      entries: [akelloEntry, { ...ochiengEntry, eligibility: eligibility({ evaluatedOn: "2027-02-06" }) }],
    };
    expect(ineligibleListed(refused, roster, "2027-01-20")).toEqual([
      {
        entryId: akelloEntry.id,
        name: "Brenda Akello",
        reasons: ["A minor without a guardian's consent to data processing: the consent is required."],
      },
      { entryId: ochiengEntry.id, name: "Peter Ochieng", reasons: ["No current membership in the team on 6 Feb 2027."] },
    ]);
  });

  it("names the day it was given for an entry not checked yet, and nothing for other refusals", () => {
    const refused = refusal("ROSTER_INELIGIBLE_ENTRIES", 422, {
      ineligibleEntries: [{ entryId: akelloEntry.id, personId: akelloEntry.person.id, reasons: ["MEMBERSHIP_MISSING"] }],
    });
    const roster = { ...kestrelsRoster, entries: [{ ...akelloEntry, eligibility: null }] };
    expect(ineligibleListed(refused, roster, "2027-01-20")[0]?.reasons).toEqual([
      "No current membership in the team on 20 Jan 2027.",
    ]);
    expect(ineligibleListed(refusal("ROSTER_TOO_SMALL", 422), roster, "2027-01-20")).toEqual([]);
  });
});
