// The changes to an edition's draft fixtures (S10 D4, D7, D8, D23): generate, dates and venues for many rounds or for one draft, an
// extra fixture, deleting one added by hand, publishing (D12); the venue search; and what each did, in words.
import type { components } from "@msp/api-client";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call, isApiProblem } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { formatDay } from "@/lib/entitlements";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { competitionQueryKey } from "../../competitions-data";
import { editionQueryKey } from "./edition-data";
import {
  count,
  fixtureName,
  fixturesQueryKey,
  formatWeekday,
  readDrafts,
  startTime,
  useReloadFixtures,
  type Fixture,
  type FixtureRound,
} from "./fixture-data";
import { registrationsQueryKey, type EditionRef } from "./registration-data";

type Schemas = components["schemas"];
export type VenueCandidate = Schemas["VenueCandidateResponse"];
export type VenueRule = "HOME" | "KEEP" | "VENUE";
type FixtureDetail = Schemas["FixtureDetailResponse"];
type PublishAnswer = Schemas["PublishFixturesResponse"];
export type ConflictedFixture = Schemas["ConflictedFixtureResponse"];
type PlanAnswer = Schemas["ScheduleRoundsResponse"];

export const generateAction = "fixture.generate";
export const scheduleAction = "fixture.schedule";
export const createAction = "fixture.create";
export const discardAction = "fixture.discard";
export const publishAction = "fixture.publish";

const fixturesPath = "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures" as const;
const pathOf = (edition: EditionRef) => ({ competitionId: edition.competitionId, editionId: edition.id });

/** After a command: the fixtures are read again; after a refusal the edition and its competition too, as it isn't as shown. */
export function useFixtureCommandSettled(edition: EditionRef) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const reload = useReloadFixtures(edition);
  return {
    // Waited for, so the dialog closes on what was read again: a next change starts from the fixture's new version.
    onSuccess: () => reload(),
    onError: () => {
      void queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
      void queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, edition.competitionId) });
    },
  };
}

/** Makes a draft for each pairing without a fixture; the drafts of an earlier draw are deleted first. */
export function useGenerateFixtures(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  return useMutation({
    mutationFn: () => call(client.POST(`${fixturesPath}/generate`, { params: { path: pathOf(edition) } })),
    ...useFixtureCommandSettled(edition),
  });
}

export type SchedulePlan = {
  stageId: string;
  fromRound: number;
  toRound: number;
  firstDate: string;
  intervalDays: number;
  kickOffs: string[];
  venue: VenueRule;
  venueId: string | null;
  overwrite: boolean;
};

/** What the plan did; `withoutVenue` is null when the fixtures left without a venue couldn't be read to name them. */
export type PlanResult = PlanAnswer & { withoutVenue: Fixture[] | null };

/** Dates the drafts of many rounds (D8), then reads the ones that got no venue, which the answer gives by ID only. */
export function useScheduleRounds(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  const settled = useFixtureCommandSettled(edition);
  return useMutation({
    mutationFn: async (plan: SchedulePlan): Promise<PlanResult> => {
      const answer = await call(client.POST(`${fixturesPath}/schedule`, { params: { path: pathOf(edition) }, body: plan }));
      const missing = new Set(answer.withoutHomeVenue);
      if (missing.size === 0) return { ...answer, withoutVenue: [] };
      try {
        const drafts = await readDrafts(client, edition, plan.stageId);
        return { ...answer, withoutVenue: drafts.filter((fixture) => missing.has(fixture.id)) };
      } catch {
        // The dates are set: failing here would say that they aren't.
        return { ...answer, withoutVenue: null };
      }
    },
    ...settled,
  });
}

/** Sets or clears one draft's date, time and venue, from the version its dialog opened on. */
export function useScheduleFixture(edition: EditionRef, opened: Pick<Fixture, "id" | "version">) {
  const { client } = useTenantWorkspace();
  return useMutation({
    mutationFn: (body: { date: string | null; time: string | null; venueId: string | null }) =>
      call(
        client.PUT(`${fixturesPath}/{contestId}/schedule`, {
          params: { path: { ...pathOf(edition), contestId: opened.id }, header: ifMatch(opened.version) },
          body,
        }),
      ),
    ...useFixtureCommandSettled(edition),
  });
}

/** Adds an extra draft between two entrants to a league round (D7). */
export function useAddFixture(edition: EditionRef) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const settled = useFixtureCommandSettled(edition);
  return useMutation({
    mutationFn: (body: { roundId: string; homeRegistrationId: string; awayRegistrationId: string }) =>
      call(client.POST(fixturesPath, { params: { path: pathOf(edition) }, body })),
    ...settled,
    onError: () => {
      settled.onError();
      // An entrant can have left meanwhile.
      void queryClient.invalidateQueries({ queryKey: registrationsQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
    },
  });
}

/** Deletes a draft that was added by hand. */
export function useDiscardFixture(edition: EditionRef, opened: Pick<Fixture, "id" | "version">) {
  const { client } = useTenantWorkspace();
  return useMutation({
    mutationFn: () =>
      call(
        client.DELETE(`${fixturesPath}/{contestId}`, {
          params: { path: { ...pathOf(edition), contestId: opened.id }, header: ifMatch(opened.version) },
        }),
      ),
    ...useFixtureCommandSettled(edition),
  });
}

/** Publishes a round's drafts, or every draft when `roundId` is null; `conflictsReviewed` confirms the ones that only warn. */
export function usePublishFixtures(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  return useMutation({
    mutationFn: ({ roundId, conflictsReviewed }: { roundId: string | null; conflictsReviewed: boolean }) =>
      call(
        client.POST(`${fixturesPath}/publish`, {
          params: { path: pathOf(edition) },
          body: { ...(roundId === null ? {} : { roundIds: [roundId] }), conflictsReviewed },
        }),
      ),
    ...useFixtureCommandSettled(edition),
  });
}

/** The conflicts a publish was refused for, and whether confirming them is enough (they only warn); null for another refusal. */
export function publishConflicts(error: unknown): { confirmable: boolean; items: ConflictedFixture[] } | null {
  const confirmable = isApiProblem(error, "FIXTURE_CONFLICT_REVIEW_REQUIRED");
  if (!confirmable && !isApiProblem(error, "FIXTURE_CONFLICT")) return null;
  return { confirmable, items: (error.problem as Schemas["FixtureConflictProblem"]).conflicts ?? [] };
}

/**
 * What publishing a round's drafts, or every draft (null), comes to: those it publishes, those it leaves out for naming a
 * removed entrant, and those that stop it: without a date, or of an earlier draw.
 */
export function publishPlan(drafts: readonly Fixture[], roundId: string | null) {
  const chosen = drafts.filter((fixture) => roundId === null || fixture.round.id === roundId);
  const publishes = chosen.filter((fixture) => !fixture.entrantRemoved);
  return {
    publishes,
    leftOut: chosen.filter((fixture) => fixture.entrantRemoved),
    undated: publishes.filter((fixture) => fixture.schedule === null),
    earlier: chosen.filter((fixture) => fixture.structureChanged),
  };
}

/** What a publish did, in words, naming the drafts left out where they are known. */
export function publishedWords({ published, withRemovedEntrant }: PublishAnswer, drafts: readonly Fixture[]): string {
  const left = withRemovedEntrant.length;
  const names = drafts.filter((fixture) => withRemovedEntrant.includes(fixture.id)).map(fixtureName);
  return [
    published > 0 ? `Published ${count(published, "fixture", "fixtures")}.` : "No fixture was published.",
    ...(left > 0
      ? [
          `${count(left, "draft was", "drafts were")} left out, with a team no longer in the edition${
            names.length > 0 ? `: ${names.join("; ")}` : ""
          }.`,
        ]
      : []),
  ].join(" ");
}

/** How many venues a search lists: type more of the name to find others. */
export const venueLimit = 20;

/** The venues a fixture could be played at, those that list the sport first; "" asks nothing. */
export function useVenueCandidates(edition: EditionRef, q: string) {
  const { tenant, client, can } = useTenantWorkspace();
  const text = q.trim();
  return useQuery({
    queryKey: [...fixturesQueryKey(tenant.tenantId, edition.competitionId, edition.id), "venue-candidates", text],
    queryFn: () =>
      call(
        client.GET(`${fixturesPath}/venue-candidates`, {
          params: { path: pathOf(edition), query: { q: text, limit: venueLimit } },
        }),
      ),
    enabled: text.length > 0 && can("fixture.venue_candidates"),
    placeholderData: keepPreviousData,
  });
}

export const maxKickOffs = 12;
export const maxIntervalDays = 60;

/** Kick-offs as people type them ("9:00, 11:30") as the API takes them, or null: 1 to 12 times of day, earliest first. */
export function parseKickOffs(text: string): string[] | null {
  const times = text.split(/[\s,;]+/).filter(Boolean);
  if (times.length === 0 || times.length > maxKickOffs) return null;
  const parsed = times.map((time) => /^(\d|[01]\d|2[0-3]):([0-5]\d)$/.exec(time)?.[0].padStart(5, "0") ?? null);
  if (!parsed.every((time) => time !== null)) return null;
  return parsed.every((time, index) => index === 0 || time > parsed[index - 1]!) ? parsed : null;
}

/** The day `days` after a day ("2027-02-06"). */
export function addDays(day: string, days: number): string {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

/** What the plan's rounds and days come to, and whether they leave the edition's: "3 rounds, from … to …". */
export function planWords(
  { fromRound, toRound, firstDate, intervalDays }: Pick<SchedulePlan, "fromRound" | "toRound" | "firstDate" | "intervalDays">,
  edition: { startDate: string; endDate: string },
): string | null {
  const rounds = toRound - fromRound + 1;
  const complete =
    /^\d{4}-\d{2}-\d{2}$/.test(firstDate) && rounds >= 1 && Number.isInteger(intervalDays) && intervalDays >= 1 && intervalDays <= maxIntervalDays;
  if (!complete) return null;
  const last = addDays(firstDate, (rounds - 1) * intervalDays);
  const days = rounds === 1 ? `1 round, on ${formatWeekday(firstDate)}` : `${rounds} rounds, from ${formatWeekday(firstDate)} to ${formatWeekday(last)}`;
  const outside = firstDate < edition.startDate || last > edition.endDate;
  return outside
    ? `${days}. The edition runs from ${formatDay(edition.startDate)} to ${formatDay(edition.endDate)}: fixtures outside it show a conflict.`
    : `${days}.`;
}

/** The rounds the bulk plan starts from: from the first with a draft without a date (else with any draft) to the last. */
export function firstToDate(rounds: readonly FixtureRound[]): FixtureRound | undefined {
  return rounds.find((round) => round.undated > 0) ?? rounds.find((round) => round.drafts > 0) ?? rounds[0];
}

/** What the bulk plan did, in words; the fixtures without a venue are named apart. */
export function plannedWords({ scheduled, alreadyDated, withoutHomeVenue }: PlanAnswer): string {
  const without = withoutHomeVenue.length;
  return [
    scheduled > 0 ? `Set the date of ${count(scheduled, "draft", "drafts")}.` : "No draft was changed.",
    ...(without > 0
      ? [`${without} of the drafts dated got no venue: the home side isn't known yet, or has no open home venue.`]
      : []),
    ...(alreadyDated > 0
      ? [`${count(alreadyDated, "draft", "drafts")} already had a date and ${alreadyDated === 1 ? "stays as it was" : "stay as they were"}.`]
      : []),
  ].join(" ");
}

/** A draft's schedule after a change, in words, with its conflicts counted. */
export function scheduledWords(fixture: FixtureDetail, tenantTimeZone: string): string {
  const { schedule, venue, conflicts } = fixture;
  const when = schedule ? `${formatWeekday(schedule.localDate)}, ${startTime(schedule, tenantTimeZone)}` : "no date yet";
  const where = venue ? `at ${venue.name}` : "venue to be confirmed";
  const wrong = conflicts.length > 0 ? ` It has ${count(conflicts.length, "conflict", "conflicts")}, shown with it.` : "";
  return `${fixtureName(fixture)}: ${when}, ${where}.${wrong}`;
}
