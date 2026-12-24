// Roster test data (S09 T6d, D9, D11): rosters of the Metro Sevens Series' 2027 season (competitions.ts), filled with
// KMSA's people (memberships.ts), playing the test-only sport (sport-definitions.ts: Hoop guard, Wing ringer and Centre
// ringer).
import type { components } from "@msp/api-client";
import { editionDetail, kestrels, ravens, series, swifts } from "./competitions";
import { akello, mukasa, ochieng, ssekandi } from "./memberships";

type Schemas = components["schemas"];
type Roster = Schemas["RosterResponse"];
type RosterSummary = Schemas["RosterSummaryResponse"];
type RosterEntry = Schemas["RosterEntryResponse"];
type Eligibility = Schemas["RosterEntryEligibilityResponse"];
type TeamDoorEdition = Schemas["TeamDoorEditionResponse"];
type CompetitionEntry = Schemas["CompetitionEntryResponse"];
type OpenEdition = Schemas["OpenEditionResponse"];

/** A user of KMSA who decided (the roster's history doesn't name them). */
const actor = { actorKind: "USER" as const, actorId: "0199a3f0-0000-7000-8000-000000000001" };

export function eligibility(overrides: Partial<Eligibility> = {}): Eligibility {
  return {
    result: "ELIGIBLE",
    reasons: [],
    consentRequirement: "REQUIRED",
    rulesVersion: 1,
    evaluatedOn: "2027-02-06",
    evaluatedAt: "2027-01-20T10:00:00Z",
    override: null,
    ...overrides,
  };
}

export function rosterEntry(overrides: Partial<RosterEntry> = {}): RosterEntry {
  return {
    id: "0199a3f0-0000-7000-8000-000000000e01",
    person: { id: ssekandi.person.id, displayName: ssekandi.person.displayName },
    membershipId: ssekandi.id,
    shirtNumber: "9",
    position: "WING_RINGER",
    status: "ACTIVE",
    addedOn: "2027-01-15",
    removedOn: null,
    removalReason: null,
    eligibility: eligibility(),
    ...overrides,
  };
}

/** John Ssekandi, number 9: eligible. */
export const ssekandiEntry = rosterEntry();
/** Peter Ochieng, number 15, suspended: conditional. */
export const ochiengEntry = rosterEntry({
  id: "0199a3f0-0000-7000-8000-000000000e02",
  person: { id: ochieng.person.id, displayName: ochieng.person.displayName },
  membershipId: ochieng.id,
  shirtNumber: "15",
  position: "HOOP_GUARD",
  eligibility: eligibility({ result: "CONDITIONAL", reasons: ["MEMBERSHIP_SUSPENDED"] }),
});
/** Brenda Akello, a minor without a number or a position, without consent under REQUIRED: not eligible. */
export const akelloEntry = rosterEntry({
  id: "0199a3f0-0000-7000-8000-000000000e03",
  person: { id: akello.person.id, displayName: akello.person.displayName },
  membershipId: akello.id,
  shirtNumber: null,
  position: null,
  eligibility: eligibility({ result: "INELIGIBLE", reasons: ["CONSENT_MISSING"] }),
});
/** Ivan Mukasa, removed with a reason. */
export const mukasaEntry = rosterEntry({
  id: "0199a3f0-0000-7000-8000-000000000e04",
  person: { id: mukasa.person.id, displayName: mukasa.person.displayName },
  membershipId: mukasa.id,
  shirtNumber: "21",
  position: "CENTRE_RINGER",
  status: "REMOVED",
  removedOn: "2027-01-18",
  removalReason: "Moved to the under-17 squad",
  eligibility: null,
});

/** Kisaasi Kestrels FC's roster, submitted and waiting for the competition's approval. */
export function roster(overrides: Partial<Roster> = {}): Roster {
  return {
    id: "0199a3f0-0000-7000-8000-000000000d01",
    editionId: "0199a3f0-0000-7000-8000-0000000009e1",
    registrationId: kestrels.id,
    team: kestrels.team,
    status: "SUBMITTED",
    registrationStatus: "APPROVED",
    checkedRulesVersion: 1,
    limits: { min: 3, max: 12, requiresApproval: true },
    entries: [ssekandiEntry, ochiengEntry, akelloEntry],
    removedEntries: [mukasaEntry],
    history: [
      { fromStatus: null, toStatus: "DRAFT", reason: null, ...actor, occurredAt: "2027-01-04T09:00:00Z" },
      { fromStatus: "DRAFT", toStatus: "SUBMITTED", reason: null, ...actor, occurredAt: "2027-01-20T10:00:00Z" },
    ],
    version: 5,
    ...overrides,
  };
}

export function rosterSummary(shown: Roster, eligibilityCounts: RosterSummary["eligibility"]): RosterSummary {
  const { id, registrationId, team, status, registrationStatus, entries, version } = shown;
  return {
    id,
    registrationId,
    team,
    status,
    registrationStatus,
    activeEntries: entries.length,
    eligibility: eligibilityCounts,
    version,
  };
}

export const kestrelsRoster = roster();
/** Ntinda Swifts FC's roster, approved (the registration was approved after the list's fixture was read). */
export const swiftsRoster = roster({
  id: "0199a3f0-0000-7000-8000-000000000d02",
  registrationId: swifts.id,
  team: swifts.team,
  status: "APPROVED",
  entries: [rosterEntry({ id: "0199a3f0-0000-7000-8000-000000000e11", shirtNumber: "4" })],
  removedEntries: [],
  version: 3,
});
/** Kyebando Ravens FC's roster, still a draft, its entrant withdrawn. */
export const ravensRoster = roster({
  id: "0199a3f0-0000-7000-8000-000000000d03",
  registrationId: ravens.id,
  team: ravens.team,
  status: "DRAFT",
  registrationStatus: "WITHDRAWN",
  checkedRulesVersion: null,
  entries: [],
  removedEntries: [],
  history: [{ fromStatus: null, toStatus: "DRAFT", reason: null, ...actor, occurredAt: "2027-01-04T09:00:00Z" }],
  version: 1,
});

export const rosterList: RosterSummary[] = [
  rosterSummary(kestrelsRoster, { eligible: 1, conditional: 1, ineligible: 1, overridden: 0, notEvaluated: 0 }),
  rosterSummary(swiftsRoster, { eligible: 1, conditional: 0, ineligible: 0, overridden: 0, notEvaluated: 0 }),
  rosterSummary(ravensRoster, { eligible: 0, conditional: 0, ineligible: 0, overridden: 0, notEvaluated: 0 }),
];

type RosterCandidate = Schemas["RosterCandidateResponse"];

/** A player of the team on the roster's day (D10), with the membership's number and position. */
export function rosterCandidate(overrides: Partial<RosterCandidate> = {}): RosterCandidate {
  return {
    person: { id: ssekandi.person.id, displayName: ssekandi.person.displayName },
    membershipId: ssekandi.id,
    shirtNumber: "9",
    position: "WING_RINGER",
    isLoan: false,
    entryId: null,
    ...overrides,
  };
}

/** Kisaasi Kestrels FC's roster still being built: John Ssekandi and Peter Ochieng, one short of the minimum of 3. */
export const draftRoster = roster({
  status: "DRAFT",
  checkedRulesVersion: null,
  entries: [ssekandiEntry, ochiengEntry],
  removedEntries: [],
  history: [{ fromStatus: null, toStatus: "DRAFT", reason: null, ...actor, occurredAt: "2027-01-04T09:00:00Z" }],
  version: 2,
});

/** Kestrels' players on the roster's day: two on the draft roster, Brenda Akello and Ivan Mukasa (on loan) not yet. */
export const draftCandidates: RosterCandidate[] = [
  rosterCandidate({ entryId: ssekandiEntry.id }),
  rosterCandidate({
    person: { id: ochieng.person.id, displayName: ochieng.person.displayName },
    membershipId: ochieng.id,
    shirtNumber: "15",
    position: "HOOP_GUARD",
    entryId: ochiengEntry.id,
  }),
  rosterCandidate({
    person: { id: akello.person.id, displayName: akello.person.displayName },
    membershipId: akello.id,
    shirtNumber: null,
    position: null,
  }),
  rosterCandidate({
    person: { id: mukasa.person.id, displayName: mukasa.person.displayName },
    membershipId: mukasa.id,
    shirtNumber: "21",
    position: "CENTRE_RINGER",
    isLoan: true,
  }),
];

/** An edition as the team's door shows it: the Metro Sevens Series 2027, open for registration, unless overridden. */
export function teamDoorEdition(overrides: Partial<TeamDoorEdition> = {}): TeamDoorEdition {
  const edition = editionDetail();
  return {
    id: edition.id,
    label: edition.label,
    status: edition.status,
    startDate: edition.startDate,
    endDate: edition.endDate,
    registrationOpensOn: edition.registrationOpensOn,
    registrationClosesOn: edition.registrationClosesOn,
    competition: { id: series.id, name: series.name, shortName: series.shortName },
    ...overrides,
  };
}

/** The Metro Under-17 Cup's 2027 edition, also open (the team has no registration there). */
export const underSeventeenEdition = teamDoorEdition({
  id: "0199a3f0-0000-7000-8000-0000000009e7",
  registrationClosesOn: null,
  competition: { id: "0199a3f0-0000-7000-8000-0000000009c2", name: "Metro Under-17 Cup", shortName: null },
});

/** Kisaasi Kestrels FC's entry in the Series 2027, approved, with its draft roster. */
export function competitionEntry(overrides: Partial<CompetitionEntry> = {}): CompetitionEntry {
  return {
    id: kestrels.id,
    status: "APPROVED",
    source: "DIRECT",
    submittedAt: null,
    decidedAt: "2027-01-04T09:00:00Z",
    decisionReason: null,
    note: null,
    version: 1,
    edition: teamDoorEdition(),
    roster: { id: draftRoster.id, status: "DRAFT", activeEntries: 2 },
    ...overrides,
  };
}

export const kestrelsEntry = competitionEntry();

/** Kestrels' earlier entry in the Under-17 Cup's 2026 edition: rejected with a reason, no roster. */
export const rejectedEntry = competitionEntry({
  id: "0199a3f0-0000-7000-8000-0000000009a9",
  status: "REJECTED",
  source: "APPLIED",
  submittedAt: "2026-01-10T08:00:00Z",
  decidedAt: "2026-01-14T08:00:00Z",
  decisionReason: "The squad's players are over the age limit.",
  version: 3,
  edition: teamDoorEdition({
    id: "0199a3f0-0000-7000-8000-0000000009e6",
    label: "2026",
    status: "IN_PROGRESS",
    startDate: "2026-02-07",
    endDate: "2026-11-28",
    competition: { id: "0199a3f0-0000-7000-8000-0000000009c2", name: "Metro Under-17 Cup", shortName: null },
  }),
  roster: null,
});

/** The editions open to Kestrels: the Series, where it is an entrant, and the Under-17 Cup, where it isn't yet. */
export const openEditions: OpenEdition[] = [
  { edition: teamDoorEdition(), registration: { id: kestrels.id, status: "APPROVED" } },
  { edition: underSeventeenEdition, registration: null },
];
