// An edition's fixtures (S10 D19, D23): its rounds with their counts, one round's fixtures or every one with a conflict,
// and Generate, with what it deletes first. Under the edition's query key, so whatever changes its entrants reads them again.
import type { components } from "@msp/api-client";
import { slotWords } from "@msp/ui/lib/words";
import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { formatDay } from "@/lib/entitlements";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { competitionQueryKey } from "../../competitions-data";
import { editionQueryKey } from "./edition-data";
import type { EditionRef } from "./registration-data";

type Schemas = components["schemas"];
export type Fixture = Schemas["FixtureResponse"];
export type FixtureRounds = Schemas["ListFixtureRoundsResponse"];
export type FixtureRound = Schemas["FixtureRoundSummaryResponse"];
export type FixtureConflict = Schemas["FixtureConflictResponse"];
type Generated = Schemas["GenerateFixturesResponse"];
type Schedule = Schemas["FixtureScheduleResponse"];
type NamedSide = Pick<Schemas["ConflictingSideResponse"], "kind" | "team" | "sourcePairingCode">;

export const fixtureReadAction = "fixture.read";
export const generateAction = "fixture.generate";

export function fixturesQueryKey(tenantId: string, competitionId: string, editionId: string) {
  return [...editionQueryKey(tenantId, competitionId, editionId), "fixtures"] as const;
}

const listPath = "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures" as const;
/** The API's largest page: a round fits in one. */
const pageSize = 100;

/** The edition's rounds in playing order, with their byes and their fixtures counted. */
export function useFixtureRounds(edition: EditionRef) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: [...fixturesQueryKey(tenant.tenantId, edition.competitionId, edition.id), "rounds"],
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures/rounds", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
        }),
      ),
    enabled: can(fixtureReadAction),
  });
}

/** What the list shows: a round's fixtures, or every fixture of the edition with a conflict. */
export type FixtureFilter = { roundId: string } | { conflicts: true };

export function useFixtures(edition: EditionRef, filter: FixtureFilter) {
  const { tenant, client } = useTenantWorkspace();
  const query = "roundId" in filter ? { roundId: filter.roundId } : { conflicts: "true" as const };
  return useInfiniteQuery({
    queryKey: [...fixturesQueryKey(tenant.tenantId, edition.competitionId, edition.id), "list", query],
    queryFn: ({ pageParam }) =>
      call(
        client.GET(listPath, {
          params: {
            path: { competitionId: edition.competitionId, editionId: edition.id },
            query: { ...query, limit: pageSize, cursor: pageParam ?? undefined },
          },
        }),
      ),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => (last.page.hasMore ? last.page.nextCursor : undefined),
  });
}

/**
 * The drafts of an earlier draw, which generating deletes (D4), and how many of them were added by hand. Read from the
 * fixtures themselves: the rounds shown may be older than another person's new draw.
 */
export function useReplacedDrafts(edition: EditionRef) {
  const { tenant, client } = useTenantWorkspace();
  return useQuery({
    queryKey: [...fixturesQueryKey(tenant.tenantId, edition.competitionId, edition.id), "replaced"],
    queryFn: async () => {
      const replaced = { total: 0, manual: 0 };
      let cursor: string | undefined;
      do {
        const page = await call(
          client.GET(listPath, {
            params: {
              path: { competitionId: edition.competitionId, editionId: edition.id },
              query: { publication: "DRAFT", limit: pageSize, cursor },
            },
          }),
        );
        const earlier = page.items.filter((fixture) => fixture.structureChanged);
        replaced.total += earlier.length;
        replaced.manual += earlier.filter((fixture) => fixture.source === "MANUAL").length;
        cursor = page.page.hasMore ? (page.page.nextCursor ?? undefined) : undefined;
      } while (cursor);
      return replaced;
    },
  });
}

/** Makes a draft for each pairing without a fixture; the drafts of an earlier draw are deleted first. */
export function useGenerateFixtures(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const reload = useReloadFixtures(edition);
  return useMutation({
    mutationFn: () =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures/generate", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
        }),
      ),
    onSuccess: () => void reload(),
    // A refusal means that the edition (its fixtures with it) or the competition isn't as shown.
    onError: () => {
      void queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
      void queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, edition.competitionId) });
    },
  });
}

export function useReloadFixtures(edition: EditionRef) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () =>
    queryClient.invalidateQueries({ queryKey: fixturesQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
}

export const count = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** "6 drafts of an earlier draw, 1 of them added by hand". */
export function replacedWords(total: number, manual: number): string {
  const drafts = `${count(total, "draft", "drafts")} of an earlier draw`;
  if (manual === 0) return drafts;
  return total === 1 ? `${drafts}, added by hand` : `${drafts}, ${manual} of them added by hand`;
}

/** What generating did, in words. */
export function generatedWords({ created, removedGenerated, removedManual }: Generated): string {
  const removed = removedGenerated + removedManual;
  return [
    ...(removed > 0 ? [`Deleted ${replacedWords(removed, removedManual)}.`] : []),
    created > 0
      ? `Made ${count(created, "draft fixture", "draft fixtures")}.`
      : "Every pairing already has its fixture: none was made.",
  ].join(" ");
}

/** How many fixtures a round has. */
export const totalOf = (round: FixtureRound) => round.drafts + round.published + round.postponed + round.cancelled;

/** A round's counts: "2 drafts, 1 published, 2 without a date, 1 in conflict", or that it has none. */
export function roundCounts(round: FixtureRound): string {
  const parts = [
    ...(round.drafts > 0 ? [count(round.drafts, "draft", "drafts")] : []),
    ...(round.published > 0 ? [`${round.published} published`] : []),
    ...(round.postponed > 0 ? [`${round.postponed} postponed`] : []),
    ...(round.cancelled > 0 ? [`${round.cancelled} cancelled`] : []),
    ...(round.undated > 0 ? [`${round.undated} without a date`] : []),
    ...(round.conflicts > 0 ? [`${round.conflicts} in conflict`] : []),
  ];
  return parts.length > 0 ? parts.join(", ") : "No fixtures yet";
}

/** A round's days: "6 Feb 2027", "6 Feb 2027 to 7 Feb 2027", or null while none has one. */
export function roundDays({ firstDay, lastDay }: Pick<FixtureRound, "firstDay" | "lastDay">): string | null {
  if (firstDay === null || lastDay === null) return null;
  return firstDay === lastDay ? formatDay(firstDay) : `${formatDay(firstDay)} to ${formatDay(lastDay)}`;
}

/** A round by its name, with its stage's when the edition has several, and whether it is of another draw than the published one. */
export function roundName(
  { stage, round, structureChanged }: Pick<FixtureRound, "stage" | "round" | "structureChanged">,
  severalStages: boolean,
): string {
  const name = severalStages ? `${humanizeCode(stage.code)}: ${humanizeCode(round.code)}` : humanizeCode(round.code);
  return structureChanged ? `${name} (not of the published draw)` : name;
}

export function sideName(side: NamedSide): string {
  return side.team?.name ?? slotWords(side.kind, side.sourcePairingCode) ?? "Not known yet";
}

export const fixtureName = ({ home, away }: { home: NamedSide; away: NamedSide }) => `${sideName(home)} v ${sideName(away)}`;

/** A start by its own clocks, its time zone named when it isn't the organisation's: "15:00", "15:00 (Africa/Kigali)". */
export function startTime(schedule: Pick<Schedule, "localTime" | "timeZone">, tenantTimeZone: string): string {
  return schedule.timeZone === tenantTimeZone ? schedule.localTime : `${schedule.localTime} (${schedule.timeZone})`;
}

/** A day with its weekday: "Sat, 6 Feb 2027". */
export function formatWeekday(day: string): string {
  return new Intl.DateTimeFormat("en-GB", {
    weekday: "short",
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  }).format(new Date(`${day}T00:00:00Z`));
}

/** Items in groups of one key, each group where its first item stands. */
export function groupBy<T>(items: readonly T[], keyOf: (item: T) => string): Array<{ key: string; items: T[] }> {
  const groups = new Map<string, T[]>();
  for (const item of items) {
    const key = keyOf(item);
    const group = groups.get(key);
    if (group) group.push(item);
    else groups.set(key, [item]);
  }
  return [...groups].map(([key, members]) => ({ key, items: members }));
}

/** A conflict in words, naming the other fixture where there is one, and its edition when it isn't this one. */
export function conflictWords(
  conflict: FixtureConflict,
  fixture: Pick<Fixture, "pairingCode">,
  editionId: string,
  tenantTimeZone: string,
): string {
  const { code, other } = conflict;
  const named = other
    ? `: ${fixtureName(other)}, ${formatWeekday(other.schedule.localDate)}, ${startTime(other.schedule, tenantTimeZone)}${
        other.editionId === editionId ? "" : ` (${other.competitionName}, ${other.editionLabel})`
      }`
    : "";
  switch (code) {
    case "ENTRANT_OVERLAP":
      return `One of its teams plays another fixture too close to it${named}.`;
    case "VENUE_OVERLAP":
      return `The venue has another fixture too close to it${named}.`;
    case "VENUE_UNAVAILABLE":
      return "The venue is temporarily unavailable, closed or archived.";
    case "VENUE_VARIANT_UNLISTED":
      return "The venue doesn't list the edition's sport variant.";
    case "OUTSIDE_EDITION":
      return "Its day is outside the edition's dates.";
    case "BEFORE_FEEDER": {
      const decides =
        fixture.pairingCode !== null &&
        [other?.home, other?.away].some((side) => side?.sourcePairingCode === fixture.pairingCode);
      return decides
        ? `The fixture waiting for its result starts before it should be over${named}.`
        : `It starts before the fixture that decides one of its sides should be over${named}.`;
    }
  }
}

export type FixtureStep = { key: "generate" | "schedule" | "publishFixtures"; label: string; done: boolean; facts: string };

/**
 * The checklist's fixture steps (D23): generate, set dates, publish. `rounds` is null while they are read and undefined when
 * they couldn't be, and then no step claims anything.
 */
export function fixtureSteps(rounds: FixtureRounds | null | undefined): FixtureStep[] {
  const steps = (generate: Facts, schedule: Facts, publish: Facts): FixtureStep[] => [
    { key: "generate", label: "Generate fixtures", ...generate },
    { key: "schedule", label: "Set dates", ...schedule },
    { key: "publishFixtures", label: "Publish fixtures", ...publish },
  ];
  const todo = (facts: string): Facts => ({ done: false, facts });
  if (!rounds) {
    const facts = todo(rounds === null ? "Reading the fixtures…" : "The fixtures couldn't be read");
    return steps(facts, facts, facts);
  }

  const sum = (of: (round: FixtureRound) => number, items = current) => items.reduce((total, round) => total + of(round), 0);
  // What isn't of the published draw is deleted by the next generation, or cancelled already: it completes no step.
  const current = rounds.items.filter((round) => !round.structureChanged);
  const earlier = sum((round) => round.drafts, rounds.items.filter((round) => round.structureChanged));
  const total = sum(totalOf);
  const drafts = sum((round) => round.drafts);
  const undated = sum((round) => round.undated);
  // Cancelled fixtures are neither dated nor published any more.
  const live = total - sum((round) => round.cancelled);
  // Every round of the published structure has at least one pairing that isn't a bye. A round with only fixtures added by
  // hand counts as generated: the counts don't tell them apart.
  const generated = rounds.structurePublished && earlier === 0 && current.length > 0 && current.every((round) => totalOf(round) > 0);
  const none = todo("None for the published draw yet");
  return steps(
    generated
      ? { done: true, facts: count(total, "fixture", "fixtures") }
      : todo(
          !rounds.structurePublished
            ? "Publish the draw first"
            : earlier > 0
              ? `${replacedWords(earlier, 0)}: generate again`
              : total === 0
                ? "Not generated"
                : "Some rounds have none: generate again",
        ),
    live === 0
      ? none
      : undated > 0
        ? todo(`${undated} of ${count(drafts, "draft", "drafts")} without a date`)
        : { done: true, facts: drafts === 0 ? "No drafts left to date" : "Every draft has a date" },
    live === 0 ? none : { done: drafts === 0, facts: `${live - drafts} of ${live} published` },
  );
}

type Facts = Pick<FixtureStep, "done" | "facts">;
