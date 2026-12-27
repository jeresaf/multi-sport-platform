// An edition's registrations (S09 D8, D18, D21): the list, the moves a registration's status and the edition's allow,
// the team search for a direct entry, and the changes. A change keeps the answer in the list and marks the edition
// stale, so the dashboard's checklist counts follow.
import type { components } from "@msp/api-client";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call, isApiProblem } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { editionQueryKey, type Edition, type EditionStatus } from "./edition-data";

type Schemas = components["schemas"];
export type Registration = Schemas["RegistrationResponse"];
export type RegistrationStatus = Schemas["RegistrationStatus"];
export type EntrantCandidate = Schemas["EntrantCandidateResponse"];

/** The edition a registration belongs to, as the routes name it. */
export type EditionRef = Pick<Edition, "id" | "competitionId">;

export function registrationsQueryKey(tenantId: string, competitionId: string, editionId: string) {
  return ["edition-registrations", tenantId, competitionId, editionId] as const;
}

/** Every registration of the edition, oldest first. Under the competition's layout, `can` is for it. */
export function useRegistrations(edition: EditionRef) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: registrationsQueryKey(tenant.tenantId, edition.competitionId, edition.id),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
        }),
      ),
    enabled: can("registration.read"),
  });
}

/** How many teams a search lists: type more of the name to find others. */
export const candidateLimit = 20;

/** Teams that could be entered (D16), each with the registration holding its place; "" asks nothing. */
export function useEntrantCandidates(edition: EditionRef, q: string) {
  const { tenant, client, can } = useTenantWorkspace();
  const text = q.trim();
  return useQuery({
    queryKey: ["entrant-candidates", tenant.tenantId, edition.competitionId, edition.id, text] as const,
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/entrant-candidates", {
          params: {
            path: { competitionId: edition.competitionId, editionId: edition.id },
            query: { q: text, limit: String(candidateLimit) },
          },
        }),
      ),
    enabled: text.length > 0 && can("registration.candidates"),
    placeholderData: keepPreviousData,
  });
}

/** Why a team can't be entered (D8), or null: it holds a place already, or it isn't active or inactive. */
export function candidateRefusal(candidate: EntrantCandidate): string | null {
  if (candidate.registration) {
    return `Already registered: ${registrationStatusWords[candidate.registration.status].toLowerCase()}.`;
  }
  return teamStatusRefusal(candidate.status);
}

/** Why a team's status keeps it out of an edition, or null. */
export function teamStatusRefusal(status: EntrantCandidate["status"]): string | null {
  return status === "ACTIVE" || status === "INACTIVE"
    ? null
    : `${statusWord(status)}: only an active or inactive team can be entered.`;
}

const statusWord = (code: string) => code.charAt(0) + code.slice(1).toLowerCase();

/** A registration's status in words, as the list and the refusals say it. */
export const registrationStatusWords: Readonly<Record<RegistrationStatus, string>> = {
  DRAFT: "Draft",
  SUBMITTED: "Submitted",
  APPROVED: "Approved",
  REJECTED: "Rejected",
  WAITLISTED: "Waitlisted",
  WITHDRAWN: "Withdrawn",
  DISQUALIFIED: "Disqualified",
};

/** The tab's sections, in order: what waits for a decision, the entrants, then the rest. */
export type RegistrationGroup = "waiting" | "entrants" | "others";

export function registrationGroup(status: RegistrationStatus): RegistrationGroup {
  switch (status) {
    case "SUBMITTED":
    case "WAITLISTED":
      return "waiting";
    case "APPROVED":
      return "entrants";
    default:
      return "others";
  }
}

/** The registrations by section, each keeping the list's order (oldest first). */
export function groupRegistrations(items: readonly Registration[]): Record<RegistrationGroup, Registration[]> {
  const groups: Record<RegistrationGroup, Registration[]> = { waiting: [], entrants: [], others: [] };
  for (const item of items) {
    groups[registrationGroup(item.status)].push(item);
  }
  return groups;
}

/** A decision on a registration (D8), named as its menu offers it. */
export type RegistrationMove = "approve" | "waitlist" | "reject" | "withdraw" | "disqualify";

type MoveWords = {
  label: string;
  action: string;
  description: string;
  done: string;
  /** Reject and disqualify ask for a reason (`REQUIRED_WITH_REASON`). */
  reason?: boolean;
  destructive?: boolean;
};

export const registrationMoves: Readonly<Record<RegistrationMove, MoveWords>> = {
  approve: {
    label: "Approve",
    action: "registration.approve",
    description: "The team becomes an entrant and gets a roster to fill.",
    done: "approved",
  },
  waitlist: {
    label: "Waitlist",
    action: "registration.waitlist",
    description: "The registration waits for a place: it can be approved later, or the team can withdraw.",
    done: "waitlisted",
  },
  reject: {
    label: "Reject",
    action: "registration.reject",
    description: "The team isn't entered. It can apply again while registration is open.",
    done: "rejected",
    reason: true,
    destructive: true,
  },
  withdraw: {
    label: "Withdraw",
    action: "registration.withdraw",
    description: "The registration ends and frees the team's place.",
    done: "withdrawn",
    destructive: true,
  },
  disqualify: {
    label: "Disqualify",
    action: "registration.disqualify",
    description: "The team leaves the edition and can't register for it again.",
    done: "disqualified",
    reason: true,
    destructive: true,
  },
};

/** The order the menu offers the moves in. */
const moveOrder: readonly RegistrationMove[] = ["approve", "waitlist", "reject", "withdraw", "disqualify"];

const deciding: readonly EditionStatus[] = ["REGISTRATION_OPEN", "REGISTRATION_CLOSED"];

/**
 * The moves a registration's status and its edition's allow (state-machines.md, Registration, as built): approve a
 * submitted or waitlisted one, reject or waitlist a submitted one, while registration is open or closed; withdraw a
 * draft, submitted, waitlisted or approved one, and disqualify an entrant, in an edition that isn't cancelled.
 */
export function registrationMovesFrom(status: RegistrationStatus, editionStatus: EditionStatus): RegistrationMove[] {
  if (editionStatus === "CANCELLED") {
    return [];
  }
  const decides = deciding.includes(editionStatus);
  const allowed: Record<RegistrationMove, boolean> = {
    approve: decides && (status === "SUBMITTED" || status === "WAITLISTED"),
    waitlist: decides && status === "SUBMITTED",
    reject: decides && status === "SUBMITTED",
    withdraw: status === "DRAFT" || status === "SUBMITTED" || status === "WAITLISTED" || status === "APPROVED",
    disqualify: status === "APPROVED",
  };
  return moveOrder.filter((move) => allowed[move]);
}

/** Withdrawing an entrant once the structure is published leaves it as it is (D8); before that the draw goes stale. */
export function moveDescription(registration: Registration, move: RegistrationMove, edition: Edition): string {
  const words = registrationMoves[move].description;
  const removesEntrant = registration.status === "APPROVED" && (move === "withdraw" || move === "disqualify");
  if (!removesEntrant || edition.structure.status === "NONE") {
    return words;
  }
  return edition.structure.status === "PUBLISHED"
    ? `${words} The published structure stays as it is and shows the team as withdrawn.`
    : `${words} The draw will need to be run again.`;
}

/** An edition that takes direct entries (D8): a draft, or registration open or closed. */
export function takesDirectEntry(edition: Pick<Edition, "status">): boolean {
  return edition.status === "DRAFT" || deciding.includes(edition.status);
}

const movePaths = {
  approve: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations/{registrationId}/approve",
  waitlist: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations/{registrationId}/waitlist",
  reject: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations/{registrationId}/reject",
  withdraw: "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations/{registrationId}/withdraw",
  disqualify:
    "/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations/{registrationId}/disqualify",
} as const;

/** The registration as a dialog first showed it: what a move is based on. */
export type OpenedRegistration = Pick<Registration, "id" | "version">;

/** Keeps a changed registration in the list and marks the edition (its checklist counts) stale. */
function useRegistrationSaved(edition: EditionRef) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return (saved: Registration) => {
    queryClient.setQueryData<Schemas["RegistrationListResponse"]>(
      registrationsQueryKey(tenant.tenantId, edition.competitionId, edition.id),
      (list) => {
        if (!list) {
          return list;
        }
        const known = list.items.some((item) => item.id === saved.id);
        return {
          ...list,
          items: known ? list.items.map((item) => (item.id === saved.id ? saved : item)) : [...list.items, saved],
        };
      },
    );
    void queryClient.invalidateQueries({
      queryKey: registrationsQueryKey(tenant.tenantId, edition.competitionId, edition.id),
    });
    void queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
    void queryClient.invalidateQueries({ queryKey: ["entrant-candidates", tenant.tenantId, edition.competitionId, edition.id] });
  };
}

/** A decision from the version the dialog opened on (`If-Match`); reject and disqualify send their reason. */
export function useMoveRegistration(edition: EditionRef, opened: OpenedRegistration) {
  const { client } = useTenantWorkspace();
  const saved = useRegistrationSaved(edition);
  return useMutation({
    mutationFn: ({ move, reason }: { move: RegistrationMove; reason?: string }) => {
      const params = {
        path: { competitionId: edition.competitionId, editionId: edition.id, registrationId: opened.id },
        header: ifMatch(opened.version),
      };
      return call(
        move === "reject" || move === "disqualify"
          ? client.POST(movePaths[move], { params, body: { reason: reason ?? "" } })
          : client.POST(movePaths[move], { params }),
      );
    },
    onSuccess: saved,
  });
}

/** A direct entry (D8): the team, approved at once, with an optional internal note. */
export function useEnterTeam(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  const saved = useRegistrationSaved(edition);
  return useMutation({
    mutationFn: ({ teamId, note }: { teamId: string; note: string | null }) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/registrations", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
          body: { teamId, note },
        }),
      ),
    onSuccess: saved,
  });
}

/** Reads the registrations again (after a conflict). */
export function useReloadRegistrations(edition: EditionRef) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({
        queryKey: registrationsQueryKey(tenant.tenantId, edition.competitionId, edition.id),
      }),
      queryClient.invalidateQueries({ queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id) }),
    ]);
}

/**
 * What to do about a refusal, under the catalogue's message (which says what happened): make a place in a full
 * edition, or decide the registration that holds the team's place. Null for any other refusal.
 */
export function refusalDetail(error: unknown): string | null {
  if (isApiProblem(error, "EDITION_ENTRANTS_FULL")) {
    return "Withdraw or disqualify an entrant first to make a place.";
  }
  if (isApiProblem(error, "REGISTRATION_EXISTS")) {
    return "Decide that registration on this tab instead.";
  }
  return null;
}
