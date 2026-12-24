// Competition test data (S09 T6a): KMSA's competitions from pilot-customer.md, playing the test-only sport
// (sport-definitions.ts), and the answers the competition screens need. Each test file mocks `next/navigation` itself.
import type { components } from "@msp/api-client";
import type { Answer } from "./render";
import { ringLeague } from "./ruleset-templates";
import { listPage, me, tenantId, venueAnswers } from "./venues";

const ringLeagueValues = ringLeague.values;

type Schemas = components["schemas"];
type Competition = Schemas["CompetitionResponse"];
type CompetitionListItem = Schemas["CompetitionListItem"];
type EditionSummary = Schemas["EditionSummaryResponse"];
type StatusChange = Schemas["CompetitionStatusChangeResponse"];
type EditionDetail = Schemas["EditionResponse"];

export { listPage, me };

export const competitionAnswers = venueAnswers;

export function edition(overrides: Partial<EditionSummary> = {}): EditionSummary {
  return {
    id: "0199a3f0-0000-7000-8000-0000000009e1",
    label: "2027",
    slug: "2027",
    startDate: "2027-02-06",
    endDate: "2027-11-27",
    entryMode: "REGISTRATION",
    status: "REGISTRATION_OPEN",
    ...overrides,
  };
}

/**
 * An edition as its dashboard reads it (D18): the Metro Sevens Series' 2027 season with registration open, six teams
 * approved and two waiting, their rosters still drafts, no draw yet.
 */
export function editionDetail(overrides: Partial<EditionDetail> = {}): EditionDetail {
  return {
    id: "0199a3f0-0000-7000-8000-0000000009e1",
    competitionId: "0199a3f0-0000-7000-8000-0000000009c1",
    label: "2027",
    slug: "2027",
    startDate: "2027-02-06",
    endDate: "2027-11-27",
    registrationOpensOn: "2027-01-04",
    registrationClosesOn: "2027-01-29",
    entryMode: "REGISTRATION",
    status: "REGISTRATION_OPEN",
    rules: {
      template: { code: "RING_LEAGUE", version: 2 },
      format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3 } },
      overrides: { "standings.points.win": 4 },
      hash: "sha256:9a8b7c6d5e4f30211f2e3d4c5b6a79881f2e3d4c5b6a79881f2e3d4c5b6a7988",
      currentVersion: 1,
    },
    registrations: { approved: 6, submitted: 1, waitlisted: 1 },
    rosters: { draft: 6, submitted: 0, approved: 0, locked: 0, reopened: 0 },
    structure: { status: "NONE", stale: false },
    version: 4,
    ...overrides,
  };
}

export const season2027 = edition();
export const season2026 = edition({
  id: "0199a3f0-0000-7000-8000-0000000009e0",
  label: "2026",
  slug: "2026",
  startDate: "2026-02-07",
  endDate: "2026-11-28",
  entryMode: "DIRECT",
  status: "IN_PROGRESS",
});

export function competition(overrides: Partial<Competition> = {}): Competition {
  return {
    id: "0199a3f0-0000-7000-8000-0000000009c1",
    variant: "RINGBALL_SEVENS",
    name: "Metro Sevens Series",
    shortName: "Sevens Series",
    slug: "metro-sevens-series",
    governingOrganisation: null,
    description: "Senior men's league of the Kampala Metro clubs.\nSaturdays, February to November.",
    status: "ACTIVE",
    logo: null,
    editions: [season2027, season2026],
    version: 3,
    ...overrides,
  };
}

export const series = competition();
export const underSeventeen = competition({
  id: "0199a3f0-0000-7000-8000-0000000009c2",
  name: "Metro Under-17 Cup",
  shortName: null,
  slug: "metro-under-17-cup",
  status: "INACTIVE",
  editions: [edition({ id: "0199a3f0-0000-7000-8000-0000000009e2", status: "CANCELLED" })],
});
export const womens = competition({
  id: "0199a3f0-0000-7000-8000-0000000009c3",
  name: "Metro Women's League",
  shortName: null,
  slug: "metro-womens-league",
  description: null,
  editions: [],
});

/** A competition as the directory lists it, with its current edition (the first not cancelled, else the first). */
export function listItem(shown: Competition): CompetitionListItem {
  const { id, variant, name, shortName, slug, status, editions } = shown;
  const current = editions.find((item) => item.status !== "CANCELLED") ?? editions[0];
  return {
    id,
    variant,
    name,
    shortName,
    slug,
    status,
    currentEdition: current ? { id: current.id, label: current.label, status: current.status } : null,
  };
}

export const createdStatus: StatusChange = {
  id: "0199a3f0-0000-7000-8000-0000000009d1",
  fromStatus: null,
  toStatus: "ACTIVE",
  reason: null,
  actorKind: "USER",
  actorId: "0199a3f0-0000-7000-8000-000000000001",
  occurredAt: "2026-12-01T07:30:00Z",
};

export const madeInactive: StatusChange = {
  ...createdStatus,
  id: "0199a3f0-0000-7000-8000-0000000009d2",
  fromStatus: "ACTIVE",
  toStatus: "INACTIVE",
  reason: "Not held in 2027",
  occurredAt: "2026-12-10T09:00:00Z",
};

/** Moses Okello, competition manager of one competition only. */
export const moses: Answer = {
  status: 200,
  body: {
    id: "0199a3f0-0000-7000-8000-000000000009",
    email: "moses.okello@kmsa.example",
    platformRoles: [],
    tenants: [
      {
        tenantId,
        slug: "kmsa",
        displayName: "Kampala Metro Sports Association",
        status: "ACTIVE",
        roles: ["COMPETITION_MANAGER"],
        assignments: [{ roleCode: "COMPETITION_MANAGER", scopeType: "COMPETITION", scopeId: series.id }],
      },
    ],
  },
};

type Registration = Schemas["RegistrationResponse"];
type EntrantCandidate = Schemas["EntrantCandidateResponse"];

/** A user of KMSA who decided or applied (the registrations' history doesn't name them). */
const actor = { actorKind: "USER" as const, actorId: "0199a3f0-0000-7000-8000-000000000001" };

/**
 * A registration for the 2027 season of the Metro Sevens Series (D8): Ntinda Swifts FC, applied and submitted,
 * waiting for a decision.
 */
export function registration(overrides: Partial<Registration> = {}): Registration {
  return {
    id: "0199a3f0-0000-7000-8000-0000000009a1",
    editionId: "0199a3f0-0000-7000-8000-0000000009e1",
    team: { id: "0199a3f0-0000-7000-8000-0000000000a1", name: "Ntinda Swifts FC", shortName: "Swifts", code: "NSW", status: "ACTIVE" },
    status: "SUBMITTED",
    source: "APPLIED",
    submittedAt: "2027-01-06T08:15:00Z",
    decidedAt: null,
    decisionReason: null,
    note: null,
    history: [
      { fromStatus: null, toStatus: "DRAFT", reason: null, ...actor, occurredAt: "2027-01-05T17:40:00Z" },
      { fromStatus: "DRAFT", toStatus: "SUBMITTED", reason: null, ...actor, occurredAt: "2027-01-06T08:15:00Z" },
    ],
    version: 2,
    ...overrides,
  };
}

export const swifts = registration();
/** Kisaasi Kestrels FC, entered directly: an entrant. */
export const kestrels = registration({
  id: "0199a3f0-0000-7000-8000-0000000009a2",
  team: { id: "0199a3f0-0000-7000-8000-0000000000a2", name: "Kisaasi Kestrels FC", shortName: null, code: null, status: "ACTIVE" },
  status: "APPROVED",
  source: "DIRECT",
  submittedAt: null,
  decidedAt: "2027-01-04T09:00:00Z",
  history: [{ fromStatus: null, toStatus: "APPROVED", reason: null, ...actor, occurredAt: "2027-01-04T09:00:00Z" }],
  version: 1,
});
/** Bukoto Comets FC, waitlisted. */
export const comets = registration({
  id: "0199a3f0-0000-7000-8000-0000000009a3",
  team: { id: "0199a3f0-0000-7000-8000-0000000000a3", name: "Bukoto Comets FC", shortName: null, code: "BUK", status: "ACTIVE" },
  status: "WAITLISTED",
  decidedAt: "2027-01-08T10:00:00Z",
  version: 3,
});
/** Kyebando Ravens FC, rejected with a reason. */
export const ravens = registration({
  id: "0199a3f0-0000-7000-8000-0000000009a4",
  team: { id: "0199a3f0-0000-7000-8000-0000000000a4", name: "Kyebando Ravens FC", shortName: null, code: null, status: "ACTIVE" },
  status: "REJECTED",
  decidedAt: "2027-01-09T11:30:00Z",
  decisionReason: "Applied for the women's competition by mistake",
  history: [
    { fromStatus: null, toStatus: "DRAFT", reason: null, ...actor, occurredAt: "2027-01-05T17:40:00Z" },
    { fromStatus: "DRAFT", toStatus: "SUBMITTED", reason: null, ...actor, occurredAt: "2027-01-06T08:15:00Z" },
    {
      fromStatus: "SUBMITTED",
      toStatus: "REJECTED",
      reason: "Applied for the women's competition by mistake",
      ...actor,
      occurredAt: "2027-01-09T11:30:00Z",
    },
  ],
  version: 3,
});

/** A team the entrant search finds (D16): Nakawa Nomads FC, with no registration for the edition. */
export function entrantCandidate(overrides: Partial<EntrantCandidate> = {}): EntrantCandidate {
  return {
    id: "0199a3f0-0000-7000-8000-0000000000a5",
    name: "Nakawa Nomads FC",
    shortName: null,
    code: null,
    genderCategory: "MEN",
    ageGroup: "SENIOR",
    level: "FIRST",
    status: "ACTIVE",
    registration: null,
    ...overrides,
  };
}

type RulesSnapshot = Schemas["RulesSnapshotResponse"];
type RulesVersion = Schemas["EditionRulesVersionResponse"];

/**
 * The Ring league (test/ruleset-templates.ts) resolved with these changes: points for a win and the first spell's length
 * are the only ones its values reflect here, enough for a test to see which version it reads.
 */
export function rulesSnapshot(overrides: Readonly<Record<string, unknown>> = {}, hash = "sha256:aa11"): RulesSnapshot {
  const win = (overrides["standings.points.win"] as number | undefined) ?? 3;
  const firstSpell = (overrides["contest.period_seconds.FIRST_SPELL"] as number | undefined) ?? 600;
  return {
    sport: { variant: "RINGBALL_SEVENS", version: 2, hash: "sha256:5e5e" },
    format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3, open_ladder: false, starting_order: "BY_ENTRY_TIME" } },
    template: { code: "RING_LEAGUE", version: 2 },
    values: {
      ...ringLeagueValues,
      contest: { ...ringLeagueValues.contest, periodSeconds: { ...ringLeagueValues.contest.periodSeconds, FIRST_SPELL: firstSpell } },
      standings: { ...ringLeagueValues.standings, points: { ...ringLeagueValues.standings.points, win } },
    },
    hash,
  };
}

/** A frozen rules version of the 2027 season (the edition's template and format, these changes). */
export function rulesVersion(
  version: number,
  overrides: Record<string, number | boolean | string | string[] | null>,
  reason: string | null,
  effectiveFrom: string,
): RulesVersion {
  const hash = `sha256:${String(version).repeat(8)}`;
  return {
    version,
    template: { code: "RING_LEAGUE", version: 2 },
    format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3 } },
    overrides,
    hash,
    reason,
    effectiveFrom,
    actorKind: "USER",
    actorId: "0199a3f0-0000-7000-8000-000000000009",
    snapshot: rulesSnapshot(overrides, hash),
  };
}

/** Version 1, frozen when registration opened, with 4 points for a win (as `editionDetail`'s rules). */
export const rulesV1 = rulesVersion(1, { "standings.points.win": 4 }, null, "2027-01-04T06:00:00Z");
/** Version 2: back to the template's points, and a longer first spell. */
export const rulesV2 = rulesVersion(
  2,
  { "contest.period_seconds.FIRST_SPELL": 720 },
  "Board decision, 12 January",
  "2027-01-12T09:30:00Z",
);

/** Nakawa Nomads FC, approved after applying. */
export const nomads = registration({
  id: "0199a3f0-0000-7000-8000-0000000009a5",
  team: { id: "0199a3f0-0000-7000-8000-0000000000a5", name: "Nakawa Nomads FC", shortName: null, code: "NAK", status: "ACTIVE" },
  status: "APPROVED",
  decidedAt: "2027-01-09T10:00:00Z",
  version: 3,
});
/** Bweyogerere Herons FC, approved after applying. */
export const herons = registration({
  id: "0199a3f0-0000-7000-8000-0000000009a6",
  team: { id: "0199a3f0-0000-7000-8000-0000000000a6", name: "Bweyogerere Herons FC", shortName: null, code: "BWE", status: "ACTIVE" },
  status: "APPROVED",
  decidedAt: "2027-01-10T10:00:00Z",
  version: 3,
});

type Structure = components["schemas"]["StructureResponse"];
type DrawSide = components["schemas"]["PairingSideResponse"];

const side = (entrant: Registration): DrawSide => ({
  kind: "ENTRANT",
  entrant: { registrationId: entrant.id, status: entrant.status, team: entrant.team },
  pairing: null,
});

/** A draw of Kisaasi Kestrels FC, Nakawa Nomads FC and Bweyogerere Herons FC at random, with its seed. */
export function draw(overrides: Partial<components["schemas"]["DrawResponse"]> = {}): components["schemas"]["DrawResponse"] {
  return {
    id: "0199a3f0-0000-7000-8000-000000000d01",
    kind: "RUN",
    seeding: "RANDOM",
    seed: "18446744073709551557",
    entrants: [kestrels.id, nomads.id, herons.id],
    parameters: { seeding: "RANDOM" },
    formatCode: "CIRCUIT_TABLE",
    formatVersion: 2,
    outputHash: "sha256:d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4",
    reason: null,
    drawnBy: "0199a3f0-0000-7000-8000-0000000000f1",
    drawnAt: "2027-01-30T07:00:00Z",
    current: true,
    ...overrides,
  };
}

/** The structure the draw made: a table of three rounds, one entrant resting (a bye) in each. */
export function drawnStructure(overrides: Partial<Structure> = {}): Structure {
  const bye: DrawSide = { kind: "BYE", entrant: null, pairing: null };
  const round = (number: number, home: Registration, away: Registration, resting: Registration) => ({
    number,
    code: `ROUND_${number}`,
    bracketPlaces: null,
    pairings: [
      { code: `ROUND_${number}_1`, home: side(home), away: side(away), bye: false },
      { code: `ROUND_${number}_2`, home: side(resting), away: bye, bye: true },
    ],
  });
  return {
    editionId: "0199a3f0-0000-7000-8000-0000000009e1",
    status: "DRAFT",
    stale: false,
    staleReasons: [],
    draw: draw(),
    stages: [
      {
        code: "TABLE",
        type: "LEAGUE",
        rounds: [round(1, kestrels, nomads, herons), round(2, herons, kestrels, nomads), round(3, nomads, herons, kestrels)],
      },
    ],
    ...overrides,
  };
}

export const notDrawn: Structure = {
  editionId: "0199a3f0-0000-7000-8000-0000000009e1",
  status: "NONE",
  stale: false,
  staleReasons: [],
  draw: null,
  stages: [],
};
