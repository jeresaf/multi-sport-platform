// Fixtures for the tests, with the pilot customer's teams (docs/product/pilot-customer.md).
import type { Fixture, Side, Sport } from "./fixtures";

export const sports: Sport[] = [
  { variant: "FOOTBALL_11", name: "Football" },
  { variant: "RUGBY_7", name: "Rugby 7s" },
];

export const team = (name: string, badge = false): Side => ({
  kind: "ENTRANT",
  team: {
    id: name,
    name,
    shortName: null,
    slug: "a-team",
    badge: badge ? { thumbnailUrl: "/api/public/v1/assets/b1/thumbnail", mediumUrl: "/api/public/v1/assets/b1/medium" } : null,
  },
  sourcePairingCode: null,
});

/** Saturday 6 February 2027, 15:00 in Kampala, as announced. */
export const fixture = (change: Partial<Fixture> = {}): Fixture => ({
  id: "f1",
  competition: { id: "c1", name: "Metro League", shortName: null, slug: "metro-league", variant: "FOOTBALL_11" },
  edition: { id: "e1", label: "2027", slug: "2027" },
  stageCode: "LEAGUE",
  roundCode: "ROUND_2",
  home: team("Bukoto Comets FC", true),
  away: team("Ntinda Swifts FC"),
  localDate: "2027-02-06",
  startsAt: "2027-02-06T12:00:00Z",
  timeZone: "Africa/Kampala",
  venue: { id: "v1", name: "Seeta Hill Sports Field", slug: "seeta-hill-sports-field", city: "Mukono" },
  status: "NOT_STARTED",
  startingSoon: false,
  rescheduled: false,
  previousStartsAt: null,
  publicNote: null,
  ...change,
});
