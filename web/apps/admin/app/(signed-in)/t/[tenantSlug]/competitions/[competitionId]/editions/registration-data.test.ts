// An edition's registrations (S09 D8): the moves a registration's status and its edition's allow (state-machines.md,
// Registration, as built), the sections, what an entrant's removal says about the structure, and which teams can't be
// entered.
import { describe, expect, it } from "vitest";
import { comets, editionDetail, entrantCandidate, kestrels, ravens, swifts } from "@/test/competitions";
import {
  candidateRefusal,
  groupRegistrations,
  moveDescription,
  registrationMovesFrom,
  takesDirectEntry,
  type RegistrationStatus,
} from "./registration-data";
import type { EditionStatus } from "./edition-data";

describe("registrationMovesFrom", () => {
  it.each([
    ["DRAFT", ["withdraw"]],
    ["SUBMITTED", ["approve", "waitlist", "reject", "withdraw"]],
    ["WAITLISTED", ["approve", "withdraw"]],
    ["APPROVED", ["withdraw", "disqualify"]],
    ["REJECTED", []],
    ["WITHDRAWN", []],
    ["DISQUALIFIED", []],
  ] as const)("offers a %s registration, registration open, %j", (status, expected) => {
    expect(registrationMovesFrom(status, "REGISTRATION_OPEN")).toEqual(expected);
    expect(registrationMovesFrom(status, "REGISTRATION_CLOSED")).toEqual(expected);
  });

  it.each(["DRAFT", "IN_PROGRESS"] as const)("decides nothing in an edition %s, but withdraws and disqualifies", (edition) => {
    const moves = (status: RegistrationStatus) => registrationMovesFrom(status, edition);
    expect(moves("SUBMITTED")).toEqual(["withdraw"]);
    expect(moves("WAITLISTED")).toEqual(["withdraw"]);
    expect(moves("APPROVED")).toEqual(["withdraw", "disqualify"]);
  });

  it("offers nothing in a cancelled edition", () => {
    for (const status of ["DRAFT", "SUBMITTED", "WAITLISTED", "APPROVED"] as const) {
      expect(registrationMovesFrom(status, "CANCELLED")).toEqual([]);
    }
  });
});

describe("groupRegistrations", () => {
  it("puts submitted and waitlisted first, then the entrants, then the rest, each in the list's order", () => {
    const draft = { ...swifts, id: "draft", status: "DRAFT" as const };
    expect(groupRegistrations([ravens, swifts, kestrels, draft, comets])).toEqual({
      waiting: [swifts, comets],
      entrants: [kestrels],
      others: [ravens, draft],
    });
  });
});

describe("moveDescription", () => {
  const base = "The team leaves the edition and can't register for it again.";
  it("says nothing of the structure before a draw", () => {
    expect(moveDescription(kestrels, "disqualify", editionDetail())).toBe(base);
  });

  it("says a drawn structure goes stale and a published one stays", () => {
    expect(moveDescription(kestrels, "disqualify", editionDetail({ structure: { status: "DRAFT", stale: false } }))).toBe(
      `${base} The draw will need to be run again.`,
    );
    expect(
      moveDescription(kestrels, "withdraw", editionDetail({ structure: { status: "PUBLISHED", stale: false } })),
    ).toBe(
      "The registration ends and frees the team's place. The published structure stays as it is and shows the team as withdrawn.",
    );
  });

  it("says nothing of the structure for a registration that isn't an entrant", () => {
    expect(moveDescription(swifts, "withdraw", editionDetail({ structure: { status: "PUBLISHED", stale: false } }))).toBe(
      "The registration ends and frees the team's place.",
    );
  });
});

describe("takesDirectEntry", () => {
  it.each([
    ["DRAFT", true],
    ["REGISTRATION_OPEN", true],
    ["REGISTRATION_CLOSED", true],
    ["IN_PROGRESS", false],
    ["CANCELLED", false],
  ] as const)("is %s → %s", (status: EditionStatus, expected) => {
    expect(takesDirectEntry({ status })).toBe(expected);
  });
});

describe("candidateRefusal", () => {
  it("lets an active or inactive team without a registration be entered", () => {
    expect(candidateRefusal(entrantCandidate())).toBeNull();
    expect(candidateRefusal(entrantCandidate({ status: "INACTIVE" }))).toBeNull();
  });

  it("names the registration holding the team's place", () => {
    expect(candidateRefusal(entrantCandidate({ registration: { id: swifts.id, status: "WAITLISTED" } }))).toBe(
      "Already registered: waitlisted.",
    );
  });

  it("refuses a suspended, disbanded or archived team", () => {
    expect(candidateRefusal(entrantCandidate({ status: "SUSPENDED" }))).toBe(
      "Suspended: only an active or inactive team can be entered.",
    );
  });
});
