// Competition test data (S09 T6a): KMSA's competitions from pilot-customer.md, playing the test-only sport
// (sport-definitions.ts), and the answers the competition screens need. Each test file mocks `next/navigation` itself.
import type { components } from "@msp/api-client";
import type { Answer } from "./render";
import { listPage, me, tenantId, venueAnswers } from "./venues";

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
