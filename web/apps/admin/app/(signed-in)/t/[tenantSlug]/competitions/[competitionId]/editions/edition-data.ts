// An edition's dashboard data (S09 D4, D18, D21): the edition read, its status moves and the next-actions checklist.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call, isApiProblem } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { competitionQueryKey } from "../../competitions-data";

type Schemas = components["schemas"];
export type Edition = Schemas["EditionResponse"];
export type EditionStatus = Schemas["EditionStatus"];

export function editionQueryKey(tenantId: string, competitionId: string, editionId: string) {
  return ["edition", tenantId, competitionId, editionId] as const;
}

/** One edition of the competition with the checklist's counts. Under the competition's layout, `can` is for it. */
export function useEdition(competitionId: string, editionId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: editionQueryKey(tenant.tenantId, competitionId, editionId),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}", {
          params: { path: { competitionId, editionId } },
        }),
      ),
    enabled: can("edition.read"),
  });
}

export function useReloadEdition(competitionId: string, editionId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () =>
    queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, competitionId, editionId) });
}

/** A status move (D4), named as the header offers it. */
export type EditionMove = "open" | "close" | "start" | "cancel";

type MoveWords = {
  label: string;
  action: string;
  description: string;
  done: string;
  /** Cancel asks for a reason (`REQUIRED_WITH_REASON`). */
  reason?: boolean;
  destructive?: boolean;
};

const frozen = "Its rules are frozen as version 1: from then on they change only by an amendment with a reason.";

export const editionMoves: Readonly<Record<EditionMove, MoveWords>> = {
  open: {
    label: "Open registration",
    action: "edition.registration.open",
    description: "Teams can apply and submit their registrations.",
    done: "registration opened",
  },
  close: {
    label: "Close registration",
    action: "edition.registration.close",
    description:
      "Teams can no longer apply or submit. Registrations already submitted can still be decided, and teams can still be entered directly.",
    done: "registration closed",
  },
  start: {
    label: "Start",
    action: "edition.start",
    description: "The edition is in progress. It needs at least two approved entrants and a published structure.",
    done: "started",
  },
  cancel: {
    label: "Cancel edition",
    action: "edition.cancel",
    description:
      "It stops for good and keeps everything it had; its label can be used again. It no longer counts toward your plan's editions.",
    done: "cancelled",
    reason: true,
    destructive: true,
  },
};

/** The moves the status and the entry mode allow (D4; state-machines.md, Edition, as built), in the header's order. */
export function editionMovesFrom(edition: Pick<Edition, "status" | "entryMode">): EditionMove[] {
  switch (edition.status) {
    case "DRAFT":
      return edition.entryMode === "REGISTRATION" ? ["open", "cancel"] : ["start", "cancel"];
    case "REGISTRATION_OPEN":
      return ["close", "cancel"];
    case "REGISTRATION_CLOSED":
      return ["start", "cancel"];
    case "IN_PROGRESS":
      return ["cancel"];
    case "CANCELLED":
      return [];
  }
}

/**
 * A move's words. Leaving a draft whose rules aren't frozen yet says they freeze (D6); a draft's rules may already be
 * frozen (publishing the structure freezes them), and then nothing is said about them.
 */
export function moveDescription(edition: Pick<Edition, "status" | "rules">, move: EditionMove): string {
  const words = editionMoves[move].description;
  if (edition.status !== "DRAFT" || edition.rules.currentVersion !== null) {
    return words;
  }
  return move === "cancel" ? `${words} Its rules are frozen as they are.` : `${words} ${frozen}`;
}

const paths = {
  open: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registration/open",
  close: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registration/close",
  start: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/start",
  cancel: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/cancel",
} as const;

/** The edition as a dialog first showed it: what a move is based on. */
export type OpenedEdition = Pick<Edition, "id" | "competitionId" | "version">;

/**
 * Moves the status from the version the dialog opened on (`If-Match`). The answer is kept; the competition (its
 * Editions tab) and the directory (its current edition) are marked stale.
 */
export function useMoveEdition(opened: OpenedEdition) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ move, reason }: { move: EditionMove; reason?: string }) => {
      const params = {
        path: { competitionId: opened.competitionId, editionId: opened.id },
        header: ifMatch(opened.version),
      };
      return call(
        move === "cancel"
          ? client.POST(paths.cancel, { params, body: { reason: reason ?? "" } })
          : client.POST(paths[move], { params }),
      );
    },
    onSuccess: (moved) => {
      const key = editionQueryKey(tenant.tenantId, moved.competitionId, moved.id);
      queryClient.setQueryData(key, moved);
      // Leaving the draft freezes the rules (D6).
      void queryClient.invalidateQueries({ queryKey: [...key, "rules"] });
      // Cancelling cancels its fixtures too, soon after.
      void queryClient.invalidateQueries({ queryKey: [...key, "fixtures"] });
      void queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, moved.competitionId) });
      void queryClient.invalidateQueries({ queryKey: ["competitions", tenant.tenantId] });
    },
  });
}

/**
 * Replaces the edition's details and, while they aren't frozen, its rules (D5, D6), from the version the page opened on
 * (`If-Match`). The answer is kept; the rules, the competition and the directory are marked stale.
 */
export function useUpdateEdition(opened: OpenedEdition) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (body: Schemas["UpdateEditionRequest"]) =>
      call(
        client.PUT("/api/admin/v1/competitions/{competitionId}/editions/{editionId}", {
          params: { path: { competitionId: opened.competitionId, editionId: opened.id }, header: ifMatch(opened.version) },
          body,
        }),
      ),
    onSuccess: (saved) => {
      const key = editionQueryKey(tenant.tenantId, saved.competitionId, saved.id);
      queryClient.setQueryData(key, saved);
      void queryClient.invalidateQueries({ queryKey: [...key, "rules"] });
      // A fixture outside the edition's dates is a conflict.
      void queryClient.invalidateQueries({ queryKey: [...key, "fixtures"] });
      void queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, saved.competitionId) });
      void queryClient.invalidateQueries({ queryKey: ["competitions", tenant.tenantId] });
    },
  });
}

/** Whether an edition can be edited: any status but cancelled (`EDITION_STATUS_INVALID`). */
export const editEditionAction = "edition.update";
export function editionEditable(edition: Pick<Edition, "status">): boolean {
  return edition.status !== "CANCELLED";
}

const missingWords: Readonly<Record<string, string>> = {
  ENTRANTS: "at least two approved entrants",
  STRUCTURE: "a published structure",
};

/** What a refused start (`422 EDITION_NOT_READY`) says is missing, in words, or null for another refusal. */
export function notReadyDetail(error: unknown): string | null {
  if (!isApiProblem(error, "EDITION_NOT_READY")) {
    return null;
  }
  const missing = (error.problem as Schemas["EditionNotReadyProblem"]).missing ?? [];
  const words = missing.map((item) => missingWords[item] ?? item.toLowerCase());
  return words.length > 0 ? `It still needs ${words.join(" and ")}.` : null;
}

export type ChecklistStep = {
  key: "registration" | "entry" | "approve" | "rosters" | "structure" | "generate" | "schedule" | "start" | "publishFixtures";
  label: string;
  done: boolean;
  /** The facts that say how far it is, such as "6 approved, 2 waiting". */
  facts: string;
};

const count = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/**
 * The next-actions checklist (D21) from the edition's counts: open registration (or enter teams, for direct entry),
 * approve entrants, rosters approved, run the draw and publish, then start. The fixtures' steps (S10 D23), for whoever
 * reads them, stand around Start: generate and dates before it, publish after, since a draft edition publishes none.
 * Officials (S11) aren't listed until they exist (AR-30). A cancelled edition has no checklist.
 */
export function editionChecklist(edition: Edition, fixtures: readonly ChecklistStep[] = []): ChecklistStep[] {
  if (edition.status === "CANCELLED") {
    return [];
  }
  const { approved, submitted, waitlisted } = edition.registrations;
  const rosters = edition.rosters;
  const waiting = submitted + waitlisted;
  const notApproved = rosters.draft + rosters.submitted + rosters.reopened;
  const ready = rosters.approved + rosters.locked;
  const started = edition.status === "IN_PROGRESS";
  const first: ChecklistStep =
    edition.entryMode === "REGISTRATION"
      ? {
          key: "registration",
          label: "Open registration",
          done: edition.status !== "DRAFT",
          facts:
            edition.status === "DRAFT"
              ? "Not open yet"
              : edition.status === "REGISTRATION_OPEN"
                ? "Open: close it before starting"
                : "Closed",
        }
      : {
          key: "entry",
          label: "Enter teams",
          done: approved >= 2,
          facts: count(approved, "team entered", "teams entered"),
        };
  return [
    first,
    {
      key: "approve",
      label: "Approve entrants",
      done: approved >= 2 && waiting === 0,
      facts: `${approved} approved, ${waiting} waiting`,
    },
    {
      key: "rosters",
      label: "Rosters approved",
      done: approved > 0 && notApproved === 0,
      // An entrant's roster is made with its approval (D9): none yet means no entrant yet.
      facts: ready + notApproved === 0 ? "No rosters yet" : `${ready} of ${ready + notApproved} approved`,
    },
    {
      key: "structure",
      label: "Run the draw and publish",
      done: edition.structure.status === "PUBLISHED",
      facts:
        edition.structure.status === "PUBLISHED"
          ? "Published"
          : edition.structure.status === "DRAFT"
            ? edition.structure.stale
              ? "Drawn, but it no longer matches the edition: run it again"
              : "Drawn, not published"
            : "Not drawn",
    },
    ...fixtures.filter((step) => step.key !== "publishFixtures"),
    {
      key: "start",
      label: "Start",
      done: started,
      facts: started
        ? "In progress"
        : edition.status === "REGISTRATION_OPEN"
          ? "Not started: close registration first"
          : "Not started",
    },
    ...fixtures.filter((step) => step.key === "publishFixtures"),
  ];
}
