// The team's door's moves on a registration (S09 D21; state-machines.md, Registration): Submit for a draft while
// registration is open, Withdraw from a draft, submitted, waitlisted or approved registration, nothing in a cancelled
// edition; and what each does, in words.
import { describe, expect, it } from "vitest";
import { teamMoveDescription, teamMovesFrom } from "./competitions-data";

const edition = (status: "REGISTRATION_OPEN" | "REGISTRATION_CLOSED" | "IN_PROGRESS" | "CANCELLED") => ({ status });

describe("teamMovesFrom", () => {
  it("submits a draft only while registration is open", () => {
    expect(teamMovesFrom({ status: "DRAFT", edition: edition("REGISTRATION_OPEN") })).toEqual(["submit", "withdraw"]);
    expect(teamMovesFrom({ status: "DRAFT", edition: edition("REGISTRATION_CLOSED") })).toEqual(["withdraw"]);
  });

  it("withdraws a registration still in play, whatever the edition's status but cancelled", () => {
    for (const status of ["SUBMITTED", "WAITLISTED", "APPROVED"] as const) {
      expect(teamMovesFrom({ status, edition: edition("IN_PROGRESS") })).toEqual(["withdraw"]);
      expect(teamMovesFrom({ status, edition: edition("CANCELLED") })).toEqual([]);
    }
  });

  it("offers nothing once decided against or withdrawn", () => {
    for (const status of ["REJECTED", "WITHDRAWN", "DISQUALIFIED"] as const) {
      expect(teamMovesFrom({ status, edition: edition("REGISTRATION_OPEN") })).toEqual([]);
    }
  });
});

describe("teamMoveDescription", () => {
  it("says an entrant's roster stays when it withdraws", () => {
    expect(teamMoveDescription({ status: "APPROVED" }, "withdraw", "Kisaasi Kestrels FC")).toMatch(/roster stays as it is/);
    expect(teamMoveDescription({ status: "SUBMITTED" }, "withdraw", "Kisaasi Kestrels FC")).not.toMatch(/roster/);
  });
});
