// The changes to a published fixture (S10 D7, D13, D14, D23; T6b2): reschedule, postpone, cancel, a replacement for a cancelled
// one; and its history, when and why (never who: the owner's choice).
import type { components } from "@msp/api-client";
import { useMutation, useQuery } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useFixtureCommandSettled } from "./fixture-commands";
import { fixturesQueryKey, formatWeekday, startTime, type Fixture } from "./fixture-data";
import type { EditionRef } from "./registration-data";

type Schemas = components["schemas"];
export type FixtureDetail = Schemas["FixtureDetailResponse"];

export const rescheduleAction = "fixture.reschedule";
export const postponeAction = "contest.postpone";
export const cancelAction = "contest.cancel";

export const publicNoteMaxLength = 200;

const fixturePath = "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures/{contestId}" as const;
type Opened = Pick<Fixture, "id" | "version">;
const pathOf = (edition: EditionRef, contestId: string) => ({ competitionId: edition.competitionId, editionId: edition.id, contestId });

export type Reschedule = {
  date: string;
  time: string;
  venueId: string | null;
  reason: string;
  publicNote: string | null;
  conflictsReviewed: boolean;
};

/** Moves a published fixture, or puts a postponed one back on, from the version its dialog opened on. */
export function useRescheduleFixture(edition: EditionRef, opened: Opened) {
  const { client } = useTenantWorkspace();
  return useMutation({
    mutationFn: (body: Reschedule) =>
      call(
        client.POST(`${fixturePath}/reschedule`, {
          params: { path: pathOf(edition, opened.id), header: ifMatch(opened.version) },
          body,
        }),
      ),
    ...useFixtureCommandSettled(edition),
  });
}

/** Postpones or cancels a published fixture. */
export function useMoveFixture(edition: EditionRef, opened: Opened, move: "postpone" | "cancel") {
  const { client } = useTenantWorkspace();
  return useMutation({
    mutationFn: (body: { reason: string; publicNote: string | null }) => {
      const request = { params: { path: pathOf(edition, opened.id), header: ifMatch(opened.version) }, body };
      return call(
        move === "postpone" ? client.POST(`${fixturePath}/postpone`, request) : client.POST(`${fixturePath}/cancel`, request),
      );
    },
    ...useFixtureCommandSettled(edition),
  });
}

/** Adds a draft in place of a pairing's cancelled fixture (D7). */
export function useReplaceFixture(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  return useMutation({
    mutationFn: (pairingId: string) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
          body: { pairingId },
        }),
      ),
    ...useFixtureCommandSettled(edition),
  });
}

/** One fixture with its history. */
export function useFixture(edition: EditionRef, contestId: string) {
  const { tenant, client } = useTenantWorkspace();
  return useQuery({
    queryKey: [...fixturesQueryKey(tenant.tenantId, edition.competitionId, edition.id), "one", contestId],
    queryFn: () => call(client.GET(fixturePath, { params: { path: pathOf(edition, contestId) } })),
  });
}

/**
 * The cancelled fixtures of a round that can be replaced: the last of a pairing whose fixtures are all cancelled, in the
 * published draw. An extra fixture has no pairing: another is added instead.
 */
export function replaceable(round: readonly Fixture[]): Set<string> {
  const last = new Map<string, Fixture>();
  const taken = new Set<string>();
  for (const fixture of round) {
    if (fixture.pairingId === null || fixture.structureChanged) continue;
    last.set(fixture.pairingId, fixture);
    if (fixture.status !== "CANCELLED") taken.add(fixture.pairingId);
  }
  return new Set([...last].filter(([pairing]) => !taken.has(pairing)).map(([, fixture]) => fixture.id));
}

type Status = Fixture["status"];

/** A change of status in words; what a contest goes back to depends on where it was (docs/domain/state-machines.md). */
export function moveWords(from: Status, to: Status): string {
  if (to === "LIVE") return from === "ENDED" ? "Reopened" : from === "INTERRUPTED" || from === "SUSPENDED" ? "Resumed" : "Started";
  if (to === "ENDED" && from === "CLOSED") return "Result reopened";
  return humanizeCode(to);
}

export type HistoryEntry = { key: string; occurredAt: string; what: string; reason: string | null; publicNote: string | null };

/** A published fixture's history, newest first: its publication, each reschedule, and each change of its status. */
export function fixtureHistory({ scheduleVersions, statusChanges }: FixtureDetail, tenantTimeZone: string): HistoryEntry[] {
  const schedules = scheduleVersions.map(({ version, schedule, venue, reason, publicNote, occurredAt }) => ({
    key: `schedule-${version}`,
    occurredAt,
    what: `${version === 1 ? "Published for" : "Rescheduled to"} ${formatWeekday(schedule.localDate)}, ${startTime(schedule, tenantTimeZone)}, ${
      venue ? `at ${venue.name}` : "venue to be confirmed"
    }`,
    reason,
    publicNote,
  }));
  // Back on (to NOT_STARTED) is its reschedule, listed with the same reason and note.
  const moves = statusChanges
    .filter((change) => change.to !== "NOT_STARTED")
    .map(({ from, to, reason, publicNote, occurredAt }) => ({
      key: `status-${to}-${occurredAt}`,
      occurredAt,
      what: moveWords(from, to),
      reason,
      publicNote,
    }));
  return [...schedules, ...moves].sort((a, b) => Date.parse(b.occurredAt) - Date.parse(a.occurredAt));
}
