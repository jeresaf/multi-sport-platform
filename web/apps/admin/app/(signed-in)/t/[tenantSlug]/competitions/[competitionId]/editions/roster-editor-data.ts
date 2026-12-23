// Building a roster (S09 D9, D10, D11, D21): the team's players on the roster's day as candidates, adding one with a
// number and a position, changing an entry's number and position, removing an entry with a reason, and submitting the
// roster from the version the page showed. The editor is the same on each door; a door says which routes it calls
// (the competition's here, the team's with T6d2b). Every change keeps the answer as the roster read.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call, isApiProblem } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import type { EditionRef } from "./registration-data";
import {
  reasonWords,
  rosterQueryKey,
  rostersQueryKey,
  useRecheckRoster,
  useRosterSaved,
  type EligibilityReason,
  type OpenedRoster,
  type Roster,
} from "./roster-data";

type Schemas = components["schemas"];
export type RosterCandidate = Schemas["RosterCandidateResponse"];
export type RosterHolder = Schemas["RosterHolderResponse"];

/** Where the editor reaches the roster: through the competition's routes. */
export type RosterDoor = { kind: "competition"; edition: EditionRef };

/** The actions that change a roster's entries or submit it, in the order the page offers them. */
export const editorActions = {
  candidates: "roster.candidates",
  add: "roster.entry.add",
  update: "roster.entry.update",
  remove: "roster.entry.remove",
  submit: "roster.submit",
} as const;

/** Entries change, and a roster is submitted, only while it is a draft or reopened (D9). */
export function takesEntries(roster: Pick<Roster, "status">): boolean {
  return roster.status === "DRAFT" || roster.status === "REOPENED";
}

/**
 * Why the roster can't be submitted yet, or null: fewer active entries than the rules' minimum ("Add 1 more entry to
 * submit: the rules ask for at least 3.").
 */
export function shortfallNote(roster: Pick<Roster, "entries" | "limits">): string | null {
  const missing = roster.limits.min - roster.entries.length;
  if (missing <= 0) {
    return null;
  }
  return `Add ${missing === 1 ? "1 more entry" : `${missing} more entries`} to submit: the rules ask for at least ${roster.limits.min}.`;
}

/** Whether the roster has as many active entries as the rules allow (adding is refused). */
export function isFull(roster: Pick<Roster, "entries" | "limits">): boolean {
  return roster.entries.length >= roster.limits.max;
}

/** What submitting does under the edition's rules. */
export function submitDescription(roster: Pick<Roster, "limits" | "team">): string {
  return roster.limits.requiresApproval
    ? `The competition then approves ${roster.team.name}'s roster or returns it with notes. Entries can't change while it is submitted.`
    : `The edition's rules don't ask for approval: ${roster.team.name}'s roster is approved at once. Entries then change only if the competition reopens it.`;
}

/** The roster or entry a refusal names (`heldBy`): the person wearing a number, or the team holding a person. */
export function rosterHolder(error: unknown): RosterHolder | null {
  if (!isApiProblem(error)) {
    return null;
  }
  return (error.problem as Schemas["RosterConflictProblem"]).heldBy ?? null;
}

/**
 * The shirt number field's words for a refusal, or undefined when the refusal isn't the number's. Adding can't leave the
 * number out (an empty field takes the membership's, D10), so its words don't offer none; changing an entry can.
 */
export function shirtNumberRefusal(error: unknown, number: string, form: "add" | "edit"): string | undefined {
  if (!isApiProblem(error, "ROSTER_SHIRT_NUMBER_TAKEN")) {
    return undefined;
  }
  const holder = rosterHolder(error)?.name ?? "Another player on the roster";
  return form === "edit"
    ? `${holder} wears ${number}. Choose another number, or none.`
    : `${holder} wears ${number}. Choose another number: an empty field takes the membership's.`;
}

/** The person's refusal in words (on another roster, already on this one, not a player of the team), or undefined. */
export function personRefusal(error: unknown, person: string): string | undefined {
  if (isApiProblem(error, "ROSTER_PERSON_ON_ANOTHER_ROSTER")) {
    const team = rosterHolder(error)?.name;
    return team
      ? `${person} is already on ${team}'s roster in this edition. A player can be on one roster of an edition.`
      : `${person} is already on another team's roster in this edition.`;
  }
  if (isApiProblem(error, "ROSTER_PERSON_ALREADY_ADDED")) {
    return `${person} is already on this roster.`;
  }
  if (isApiProblem(error, "ROSTER_PERSON_NOT_A_MEMBER")) {
    return `${person} isn't one of the team's players on the roster's day.`;
  }
  return undefined;
}

/** The codes the editor's forms answer beside a field: never repeated in the form's alert. */
export const answeredEntryCodes: readonly string[] = [
  "ROSTER_SHIRT_NUMBER_TAKEN",
  "ROSTER_PERSON_ON_ANOTHER_ROSTER",
  "ROSTER_PERSON_ALREADY_ADDED",
  "ROSTER_PERSON_NOT_A_MEMBER",
  "ROSTER_POSITION_UNKNOWN",
];

/** A not-eligible entry a refused submit lists, named from the roster, with its reasons in words. */
export type IneligibleListed = { entryId: string; name: string; reasons: string[] };

/**
 * The entries a refused submit names (`ROSTER_INELIGIBLE_ENTRIES`), by the roster's names; the reasons in words read the
 * day and consent rule from the entry's evaluation as the roster now shows it, else from `fallbackDay`. Empty for any
 * other refusal.
 */
export function ineligibleListed(error: unknown, roster: Pick<Roster, "entries">, fallbackDay: string): IneligibleListed[] {
  if (!isApiProblem(error, "ROSTER_INELIGIBLE_ENTRIES")) {
    return [];
  }
  const listed = (error.problem as Schemas["RosterIneligibleProblem"]).ineligibleEntries ?? [];
  return listed.map((item) => {
    const entry = roster.entries.find((candidate) => candidate.id === item.entryId);
    const eligibility = entry?.eligibility ?? { evaluatedOn: fallbackDay, consentRequirement: "REQUIRED" as const };
    return {
      entryId: item.entryId,
      name: entry?.person.displayName ?? "A player no longer on the roster",
      reasons: item.reasons.map((reason: EligibilityReason) => reasonWords(reason, eligibility)),
    };
  });
}

function rosterKey(tenantId: string, door: RosterDoor, rosterId: string) {
  return ["roster-candidates", tenantId, door.kind, door.edition.competitionId, door.edition.id, rosterId] as const;
}

function competitionPath(door: RosterDoor, rosterId: string) {
  return { competitionId: door.edition.competitionId, editionId: door.edition.id, rosterId };
}

/** The team's players on the roster's day, each with the membership's number and position as defaults (D10). */
export function useRosterCandidates(door: RosterDoor, rosterId: string, enabled: boolean) {
  const { tenant, client } = useTenantWorkspace();
  return useQuery({
    queryKey: rosterKey(tenant.tenantId, door, rosterId),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/candidates", {
          params: { path: competitionPath(door, rosterId) },
        }),
      ),
    enabled,
  });
}

/** Keeps the changed roster as read and marks its candidates (who is on it) stale. */
function useEntrySaved(door: RosterDoor, rosterId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const saved = useRosterSaved(door.edition);
  return (roster: Roster) => {
    saved(roster);
    void queryClient.invalidateQueries({ queryKey: rosterKey(tenant.tenantId, door, rosterId) });
  };
}

export type EntryValues = { shirtNumber: string | null; position: string | null };

/** Adds a candidate; a number or position left null takes the membership's (D10). */
export function useAddRosterEntry(door: RosterDoor, rosterId: string) {
  const { client } = useTenantWorkspace();
  const saved = useEntrySaved(door, rosterId);
  return useMutation({
    mutationFn: ({ personId, ...values }: EntryValues & { personId: string }) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/entries", {
          params: { path: competitionPath(door, rosterId) },
          body: { personId, ...values },
        }),
      ),
    onSuccess: saved,
  });
}

/** Replaces an active entry's number and position (null clears them). */
export function useUpdateRosterEntry(door: RosterDoor, rosterId: string, entryId: string) {
  const { client } = useTenantWorkspace();
  const saved = useEntrySaved(door, rosterId);
  return useMutation({
    mutationFn: (values: EntryValues) =>
      call(
        client.PUT("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/entries/{entryId}", {
          params: { path: { ...competitionPath(door, rosterId), entryId } },
          body: values,
        }),
      ),
    onSuccess: saved,
  });
}

/** Removes an active entry with a reason; the entry stays among the removed ones (AR-18). */
export function useRemoveRosterEntry(door: RosterDoor, rosterId: string, entryId: string) {
  const { client } = useTenantWorkspace();
  const saved = useEntrySaved(door, rosterId);
  return useMutation({
    mutationFn: (reason: string) =>
      call(
        client.POST(
          "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/entries/{entryId}/remove",
          { params: { path: { ...competitionPath(door, rosterId), entryId } }, body: { reason } },
        ),
      ),
    onSuccess: saved,
  });
}

/**
 * Submits the roster from the version its dialog opened on (`If-Match`). A refused submit saves nothing, though it
 * checked every entry: on a refusal for not-eligible entries the roster is checked again (which saves the results), so
 * the page shows what the refusal lists; without the recheck's action it is only read again.
 */
export function useSubmitRoster(door: RosterDoor, opened: OpenedRoster) {
  const { client, can } = useTenantWorkspace();
  const saved = useEntrySaved(door, opened.id);
  const recheck = useRecheckRoster(door.edition, opened.id);
  const reload = useReloadEditorRoster(door, opened.id);
  return useMutation({
    mutationFn: () =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/submit", {
          params: { path: competitionPath(door, opened.id), header: ifMatch(opened.version) },
        }),
      ),
    onSuccess: saved,
    onError: (error) => {
      if (!isApiProblem(error, "ROSTER_INELIGIBLE_ENTRIES")) {
        return;
      }
      if (can("roster.eligibility.recheck")) {
        recheck.mutate();
      } else {
        void reload();
      }
    },
  });
}

/** Reads the roster, its door's lists and its candidates again (after a conflict or a refused submit). */
export function useReloadEditorRoster(door: RosterDoor, rosterId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const { competitionId, id: editionId } = door.edition;
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: rosterQueryKey(tenant.tenantId, competitionId, editionId, rosterId) }),
      queryClient.invalidateQueries({ queryKey: rostersQueryKey(tenant.tenantId, competitionId, editionId) }),
      queryClient.invalidateQueries({ queryKey: rosterKey(tenant.tenantId, door, rosterId) }),
    ]);
}
