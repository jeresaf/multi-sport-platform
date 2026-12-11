// Player membership test data (S08 D17): KMSA's people from pilot-customer.md in Mutundwe Meteors FC (teams.ts),
// playing the test-only sport (sport-definitions.ts, whose positions are Hoop guard, Wing ringer and Centre ringer).
import type { components } from "@msp/api-client";

type Schemas = components["schemas"];
type PlayerMembership = Schemas["PlayerMembershipSummaryResponse"];
type MemberPerson = Schemas["MemberPersonResponse"];

function memberPerson(id: string, displayName: string, ageStatus: MemberPerson["ageStatus"] = "ADULT"): MemberPerson {
  return { id, displayName, status: "ACTIVE", ageStatus };
}

export function playerMembership(overrides: Partial<PlayerMembership> = {}): PlayerMembership {
  return {
    id: "0199a3f0-0000-7000-8000-000000000a01",
    person: memberPerson("0199a3f0-0000-7000-8000-0000000000f1", "John Ssekandi"),
    startDate: "2026-03-01",
    endDate: null,
    status: "ACTIVE",
    endReason: null,
    position: "WING_RINGER",
    shirtNumber: "9",
    isLoan: false,
    version: 3,
    ...overrides,
  };
}

export const ssekandi = playerMembership();

/** Suspended, on loan, number 15. */
export const ochieng = playerMembership({
  id: "0199a3f0-0000-7000-8000-000000000a02",
  person: memberPerson("0199a3f0-0000-7000-8000-0000000000c2", "Peter Ochieng"),
  startDate: "2026-07-15",
  status: "SUSPENDED",
  position: "HOOP_GUARD",
  shirtNumber: "15",
  isLoan: true,
  version: 7,
});

/** A minor without a number or a position. */
export const akello = playerMembership({
  id: "0199a3f0-0000-7000-8000-000000000a03",
  person: memberPerson("0199a3f0-0000-7000-8000-0000000000b1", "Brenda Akello", "MINOR"),
  startDate: "2026-09-01",
  position: null,
  shirtNumber: null,
  version: 1,
});

/** Released last season. */
export const okot = playerMembership({
  id: "0199a3f0-0000-7000-8000-000000000a04",
  person: memberPerson("0199a3f0-0000-7000-8000-0000000000c3", "Peter Ochieng Okot"),
  startDate: "2025-02-01",
  endDate: "2026-06-30",
  status: "ENDED",
  endReason: "RELEASED",
  shirtNumber: "4",
  version: 4,
});

/** A past membership recorded by mistake (Q68). */
export const mukasa = playerMembership({
  id: "0199a3f0-0000-7000-8000-000000000a05",
  person: memberPerson("0199a3f0-0000-7000-8000-0000000000c4", "Ivan Mukasa"),
  startDate: "2026-01-10",
  endDate: "2026-01-10",
  status: "ENDED",
  endReason: "ADDED_IN_ERROR",
  shirtNumber: null,
  version: 2,
});
