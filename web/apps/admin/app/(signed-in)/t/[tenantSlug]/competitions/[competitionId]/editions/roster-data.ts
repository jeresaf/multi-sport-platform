// An edition's rosters on the competition's side (S09 D9, D11, D14, D21): the list by entrant, one roster, the
// decisions a roster's status allows (approve, return, lock, reopen; lock all), eligibility in words, a recheck and an
// override. A change keeps the answer as the roster read and marks the list and the edition stale, so the tab's counts
// and the dashboard's checklist follow.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { formatDay } from "@/lib/entitlements";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { editionQueryKey, type Edition } from "./edition-data";
import type { EditionRef } from "./registration-data";

type Schemas = components["schemas"];
export type Roster = Schemas["RosterResponse"];
export type RosterSummary = Schemas["RosterSummaryResponse"];
export type RosterStatus = Schemas["RosterStatus"];
export type RosterEntry = Schemas["RosterEntryResponse"];
export type EntryEligibility = Schemas["RosterEntryEligibilityResponse"];
export type EligibilityStatus = Schemas["EntryEligibilityStatus"];
export type EligibilityReason = Schemas["EligibilityReason"];

export function rostersQueryKey(tenantId: string, competitionId: string, editionId: string) {
  return ["edition-rosters", tenantId, competitionId, editionId] as const;
}

export function rosterQueryKey(tenantId: string, competitionId: string, editionId: string, rosterId: string) {
  return ["edition-roster", tenantId, competitionId, editionId, rosterId] as const;
}

/** The rosters of the edition's entrants. Under the competition's layout, `can` is for it. */
export function useRosters(edition: EditionRef) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: rostersQueryKey(tenant.tenantId, edition.competitionId, edition.id),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
        }),
      ),
    enabled: can("roster.read"),
  });
}

/** One roster with its entries, their eligibility, the removed entries and its history. */
export function useRoster(edition: EditionRef, rosterId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: rosterQueryKey(tenant.tenantId, edition.competitionId, edition.id, rosterId),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id, rosterId } },
        }),
      ),
    enabled: can("roster.read"),
  });
}

/** A roster's status in words, as the list, the page and the moves say it. */
export const rosterStatusWords: Readonly<Record<RosterStatus, string>> = {
  DRAFT: "Draft",
  SUBMITTED: "Submitted",
  APPROVED: "Approved",
  LOCKED: "Locked",
  REOPENED: "Reopened",
};

/** A decision on a roster through the competition's door (D9), named as the page offers it. */
export type RosterMove = "approve" | "return" | "lock" | "reopen";

type MoveWords = {
  label: string;
  action: string;
  description: string;
  done: string;
  /** Return asks for notes, reopen for a reason (`REQUIRED_WITH_REASON`). */
  reason?: { label: string; hint: string };
  destructive?: boolean;
};

export const rosterMoves: Readonly<Record<RosterMove, MoveWords>> = {
  approve: {
    label: "Approve",
    action: "roster.approve",
    description:
      "The roster is approved as it is. Its entries are checked again; a player who isn't eligible stays on it, flagged.",
    done: "approved",
  },
  return: {
    label: "Return",
    action: "roster.return",
    description: "The roster goes back to the team as a draft, with your notes, so it can be changed and submitted again.",
    done: "returned to the team",
    reason: {
      label: "Notes for the team",
      hint: "The team reads them in the roster's history; they are kept in the audit trail with your name. Don't include personal details.",
    },
  },
  lock: {
    label: "Lock",
    action: "roster.lock",
    description: "The roster takes no change until it is reopened with a reason. Its entries are checked again.",
    done: "locked",
  },
  reopen: {
    label: "Reopen",
    action: "roster.reopen",
    description:
      "The team can change the roster again. It then has to be submitted, and approved if the rules say so, before it can be locked.",
    done: "reopened",
    destructive: true,
    reason: {
      label: "Reason",
      hint: "Kept in the roster's history and the audit trail with your name. Don't include personal details.",
    },
  },
};

const moveOrder: readonly RosterMove[] = ["approve", "return", "lock", "reopen"];

/**
 * The decisions a roster's status allows (state-machines.md, Roster, as built): approve or return a submitted one,
 * lock an approved one, reopen a locked one; none for an entrant withdrawn or disqualified (`ROSTER_ENTRANT_REMOVED`)
 * or in a cancelled edition.
 */
export function rosterMovesFrom(
  roster: Pick<Roster, "status" | "registrationStatus">,
  edition: Pick<Edition, "status">,
): RosterMove[] {
  if (edition.status === "CANCELLED" || roster.registrationStatus !== "APPROVED") {
    return [];
  }
  const allowed: Record<RosterMove, boolean> = {
    approve: roster.status === "SUBMITTED",
    return: roster.status === "SUBMITTED",
    lock: roster.status === "APPROVED",
    reopen: roster.status === "LOCKED",
  };
  return moveOrder.filter((move) => allowed[move]);
}

/** Why the roster takes no decision, change or recheck (its entrant is gone, the edition is cancelled), or null. */
export function rosterClosedNote(
  roster: Pick<Roster, "registrationStatus" | "team">,
  edition: Pick<Edition, "status">,
): string | null {
  if (edition.status === "CANCELLED") {
    return "The edition is cancelled: its rosters stay as they are.";
  }
  if (roster.registrationStatus !== "APPROVED") {
    return `${roster.team.name} is no longer an entrant (${roster.registrationStatus === "DISQUALIFIED" ? "disqualified" : "withdrawn"}): its roster stays as it is.`;
  }
  return null;
}

/** An entry's eligibility as a badge says it. */
export const eligibilityWords: Readonly<Record<EligibilityStatus | "NOT_EVALUATED", string>> = {
  ELIGIBLE: "Eligible",
  CONDITIONAL: "Conditional",
  INELIGIBLE: "Not eligible",
  OVERRIDDEN: "Overridden",
  NOT_EVALUATED: "Not checked yet",
};

/**
 * A reason in words (state-machines.md, Eligibility evaluation): what was missing or wrong on the day the entry was
 * checked, and, for consent, whether the rule requires it or only recommends it.
 */
export function reasonWords(reason: EligibilityReason, eligibility: Pick<EntryEligibility, "evaluatedOn" | "consentRequirement">): string {
  switch (reason) {
    case "MEMBERSHIP_MISSING":
      return `No current membership in the team on ${formatDay(eligibility.evaluatedOn)}.`;
    case "MEMBERSHIP_SUSPENDED":
      return "The membership in the team is suspended.";
    case "AGE_OUT_OF_RANGE":
      return "Outside the edition's age limits.";
    case "AGE_UNKNOWN":
      return "No date of birth recorded, and the edition has an age limit.";
    case "CONSENT_MISSING":
      return eligibility.consentRequirement === "REQUIRED"
        ? "A minor without a guardian's consent to data processing: the consent is required."
        : "A minor without a guardian's consent to data processing: the consent is recommended.";
  }
}

/** The result an override replaced, or the entry's own when there is none. */
export function judgedResult(eligibility: EntryEligibility): Schemas["EligibilityResult"] {
  return eligibility.override?.overriddenResult ?? (eligibility.result === "OVERRIDDEN" ? "INELIGIBLE" : eligibility.result);
}

/**
 * Why an entry's eligibility can't be overridden (D11, as built), or null when it can: an entry never checked, one that
 * is eligible, and a minor's missing consent under `REQUIRED` (a legal requirement, ADR-0015). An overridden entry can
 * be overridden again: the new override replaces the old.
 */
export function overrideRefusal(entry: Pick<RosterEntry, "status" | "eligibility">): string | null {
  const eligibility = entry.eligibility;
  if (entry.status !== "ACTIVE") {
    return "The entry was removed.";
  }
  if (!eligibility) {
    return "Not checked yet: check the roster again first.";
  }
  if (judgedResult(eligibility) === "ELIGIBLE") {
    return "Eligible: there is nothing to override.";
  }
  if (eligibility.consentRequirement === "REQUIRED" && eligibility.reasons.includes("CONSENT_MISSING")) {
    return "A guardian's consent is required by law and can't be overridden.";
  }
  return null;
}

/** The roster as a dialog first showed it: what a decision is based on (`If-Match`). */
export type OpenedRoster = Pick<Roster, "id" | "version">;

/** Keeps a changed roster as read and marks the list and the edition (the checklist's counts) stale. */
export function useRosterSaved(edition: EditionRef) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return (saved: Roster) => {
    queryClient.setQueryData(rosterQueryKey(tenant.tenantId, edition.competitionId, edition.id, saved.id), saved);
    void queryClient.invalidateQueries({ queryKey: rostersQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
    void queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
  };
}

const movePaths = {
  approve: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/approve",
  return: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/return",
  lock: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/lock",
  reopen: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/reopen",
} as const;

/** A decision from the version the dialog opened on (`If-Match`); return sends its notes, reopen its reason. */
export function useMoveRoster(edition: EditionRef, opened: OpenedRoster) {
  const { client } = useTenantWorkspace();
  const saved = useRosterSaved(edition);
  return useMutation({
    mutationFn: ({ move, reason }: { move: RosterMove; reason?: string }) => {
      const params = {
        path: { competitionId: edition.competitionId, editionId: edition.id, rosterId: opened.id },
        header: ifMatch(opened.version),
      };
      switch (move) {
        case "return":
          return call(client.POST(movePaths.return, { params, body: { notes: reason ?? "" } }));
        case "reopen":
          return call(client.POST(movePaths.reopen, { params, body: { reason: reason ?? "" } }));
        default:
          return call(client.POST(movePaths[move], { params }));
      }
    },
    onSuccess: saved,
  });
}

/** Checks every active entry again (D11); it decides nothing, so it takes no `If-Match`. */
export function useRecheckRoster(edition: EditionRef, rosterId: string) {
  const { client } = useTenantWorkspace();
  const saved = useRosterSaved(edition);
  return useMutation({
    mutationFn: () =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/eligibility/recheck", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id, rosterId } },
        }),
      ),
    onSuccess: saved,
  });
}

/** Overrides an entry's eligibility with a reason and an optional last day (D11). */
export function useOverrideEligibility(edition: EditionRef, rosterId: string, entryId: string) {
  const { client } = useTenantWorkspace();
  const saved = useRosterSaved(edition);
  return useMutation({
    mutationFn: ({ reason, expiresOn }: { reason: string; expiresOn: string | null }) =>
      call(
        client.POST(
          "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}/entries/{entryId}/eligibility/override",
          {
            params: { path: { competitionId: edition.competitionId, editionId: edition.id, rosterId, entryId } },
            body: { reason, expiresOn },
          },
        ),
      ),
    onSuccess: saved,
  });
}

/** Locks every approved roster of the edition (`edition.rosters.lock`); answers the edition's rosters. */
export function useLockAllRosters(edition: EditionRef) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rosters/lock", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
        }),
      ),
    onSuccess: (list) => {
      queryClient.setQueryData(rostersQueryKey(tenant.tenantId, edition.competitionId, edition.id), list);
      void queryClient.invalidateQueries({ queryKey: ["edition-roster", tenant.tenantId, edition.competitionId, edition.id] });
      void queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
    },
  });
}

/** Reads a roster, the list and the edition again (after a conflict). */
export function useReloadRoster(edition: EditionRef, rosterId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: rosterQueryKey(tenant.tenantId, edition.competitionId, edition.id, rosterId) }),
      queryClient.invalidateQueries({ queryKey: rostersQueryKey(tenant.tenantId, edition.competitionId, edition.id) }),
      queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id) }),
    ]);
}

/** How many of the listed rosters are approved: what Lock all would lock. */
export function lockableCount(rosters: readonly Pick<RosterSummary, "status" | "registrationStatus">[]): number {
  return rosters.filter((roster) => roster.status === "APPROVED" && roster.registrationStatus === "APPROVED").length;
}
