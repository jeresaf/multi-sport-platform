// Staff assignment test data (S08 D10, D17): KMSA's people from pilot-customer.md on Mutundwe Meteors FC's staff
// (teams.ts), in the test-only sport (sport-definitions.ts, whose staff roles are Head coach and Kit keeper).
import type { components } from "@msp/api-client";

type Schemas = components["schemas"];
type StaffAssignment = Schemas["StaffAssignmentSummaryResponse"];
type MemberPerson = Schemas["MemberPersonResponse"];

function memberPerson(id: string, displayName: string): MemberPerson {
  return { id, displayName, status: "ACTIVE", ageStatus: "ADULT" };
}

const charles = memberPerson("0199a3f0-0000-7000-8000-0000000000e1", "Charles Mwesigwa");

export function staffAssignment(overrides: Partial<StaffAssignment> = {}): StaffAssignment {
  return {
    id: "0199a3f0-0000-7000-8000-000000000c01",
    person: charles,
    role: "HEAD_COACH",
    startDate: "2026-01-15",
    endDate: null,
    status: "ACTIVE",
    endReason: null,
    version: 2,
    ...overrides,
  };
}

/** Head coach since 15 Jan 2026. */
export const mwesigwaCoach = staffAssignment();

/** The same person in a second role (one person may hold several roles in one team, D10). */
export const mwesigwaKit = staffAssignment({
  id: "0199a3f0-0000-7000-8000-000000000c02",
  role: "KIT_KEEPER",
  startDate: "2026-04-01",
  version: 1,
});

/** Suspended. */
export const opoka = staffAssignment({
  id: "0199a3f0-0000-7000-8000-000000000c03",
  person: memberPerson("0199a3f0-0000-7000-8000-0000000000e2", "Denis Opoka"),
  role: "KIT_KEEPER",
  startDate: "2026-06-01",
  status: "SUSPENDED",
  version: 5,
});

/** Left when the contract expired. */
export const akurut = staffAssignment({
  id: "0199a3f0-0000-7000-8000-000000000c04",
  person: memberPerson("0199a3f0-0000-7000-8000-0000000000e3", "Florence Akurut"),
  role: "KIT_KEEPER",
  startDate: "2025-01-10",
  endDate: "2025-12-31",
  status: "ENDED",
  endReason: "CONTRACT_EXPIRED",
  version: 3,
});

/** A past assignment recorded by mistake (Q68). */
export const ekwaro = staffAssignment({
  id: "0199a3f0-0000-7000-8000-000000000c05",
  person: memberPerson("0199a3f0-0000-7000-8000-0000000000e4", "Richard Ekwaro"),
  startDate: "2025-08-01",
  endDate: "2025-08-01",
  status: "ENDED",
  endReason: "ADDED_IN_ERROR",
  version: 2,
});
