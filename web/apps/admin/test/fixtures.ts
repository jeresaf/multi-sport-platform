// Fixture test data (S10 T6a1): the 2027 season's fixtures (test/competitions.ts), as the Fixtures tab reads them.
import type { components } from "@msp/api-client";
import { editionDetail, herons, kestrels, nomads, series } from "./competitions";

type Schemas = components["schemas"];
type Fixture = Schemas["FixtureResponse"];
type Round = Schemas["FixtureRoundSummaryResponse"];
type Side = Schemas["FixtureSideResponse"];

const id = (suffix: string) => `0199a3f0-0000-7000-8000-000000000${suffix}`;
const stage = { id: id("b00"), position: 1, code: "TABLE" };

export const fixtureTeam = (entrant: typeof kestrels) => ({
  id: entrant.team.id,
  name: entrant.team.name,
  shortName: entrant.team.shortName,
  code: entrant.team.code,
});

export const fixtureSide = (entrant: typeof kestrels, removed = false): Side => ({
  kind: "ENTRANT",
  registrationId: entrant.id,
  team: fixtureTeam(entrant),
  removed,
  sourcePairingCode: null,
});

export const slot = (kind: "WINNER_OF" | "LOSER_OF", sourcePairingCode: string): Side => ({
  kind,
  registrationId: null,
  team: null,
  removed: false,
  sourcePairingCode,
});

export const schedule = (localDate: string, localTime: string, timeZone = "Africa/Kampala"): Schemas["FixtureScheduleResponse"] => ({
  startsAt: `${localDate}T${localTime}:00+03:00`,
  localDate,
  localTime,
  timeZone,
  plannedEndAt: `${localDate}T23:00:00+03:00`,
});

/** Round 1's draft: Kisaasi Kestrels FC v Nakawa Nomads FC, on 6 February at 15:00 at Bukoto Community Stadium. */
export function fixture(overrides: Partial<Fixture> = {}): Fixture {
  return {
    id: id("c01"),
    source: "GENERATED",
    stage,
    round: { id: id("b01"), number: 1, code: "ROUND_1" },
    pairingId: id("a01"),
    pairingCode: "ROUND_1_1",
    sequence: 1,
    publication: "DRAFT",
    status: "NOT_STARTED",
    home: fixtureSide(kestrels),
    away: fixtureSide(nomads),
    schedule: schedule("2027-02-06", "15:00"),
    venue: { id: id("e01"), name: "Bukoto Community Stadium", shortName: null, city: "Kampala", status: "ACTIVE" },
    structureChanged: false,
    entrantRemoved: false,
    conflicts: [],
    version: 1,
    ...overrides,
  };
}

/** Round `number` with one draft on its Saturday in February and Bweyogerere Herons FC resting. */
export function fixtureRound(number: number, overrides: Partial<Round> = {}): Round {
  const day = `2027-02-${String(6 + (number - 1) * 7).padStart(2, "0")}`;
  return {
    stage,
    round: { id: id(`b0${number}`), number, code: `ROUND_${number}` },
    structureChanged: false,
    byes: [{ pairingCode: `ROUND_${number}_2`, registrationId: herons.id, team: fixtureTeam(herons), removed: false }],
    drafts: 1,
    published: 0,
    postponed: 0,
    cancelled: 0,
    abandoned: 0,
    undated: 0,
    conflicts: 0,
    firstDay: day,
    lastDay: day,
    ...overrides,
  };
}

/** The other fixture of a conflict: Nakawa Nomads FC v Bweyogerere Herons FC, the same afternoon, in this edition. */
export function conflicting(
  overrides: Partial<Schemas["ConflictingFixtureResponse"]> = {},
): Schemas["ConflictingFixtureResponse"] {
  const named = (entrant: typeof kestrels) => ({ kind: "ENTRANT" as const, team: fixtureTeam(entrant), sourcePairingCode: null });
  return {
    id: id("c09"),
    competitionId: series.id,
    competitionName: series.name,
    editionId: editionDetail().id,
    editionLabel: "2027",
    home: named(nomads),
    away: named(herons),
    schedule: schedule("2027-02-06", "16:00"),
    ...overrides,
  };
}
