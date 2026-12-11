"use client";

// A team's player memberships (S08 D2–D5, D17): the open ones (`ACTIVE` and `SUSPENDED`) and the past ones (`ENDED`,
// void ones included), each read whole (a squad is a few dozen rows, not paged), and the status changes: suspend
// (reason required), reinstate (reason optional) and end (reason, last day, note), each sending the version its
// dialog opened on. A void membership (ended as added in error, Q68) is kept in the past list and made no one a member.
// Add player (D3, D4, D6, D7, D17): the candidate search, the create (a move with `endCurrent`, a past membership) and
// the details a refusal carries (`current`, `heldBy`); Edit (D9) replaces an open membership's start, position and
// number from the version its dialog opened on.
import type { components } from "@msp/api-client";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call, isApiProblem } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type PlayerMembership = Schemas["PlayerMembershipSummaryResponse"];
export type MembershipEndReason = NonNullable<PlayerMembership["endReason"]>;
export type PlayerCandidate = Schemas["CandidateResponse"];
export type CurrentMembership = Schemas["CurrentMembershipResponse"];
export type ShirtNumberHolder = Schemas["ShirtNumberHolderResponse"];
export type AddPlayerRequest = Schemas["CreatePlayerMembershipRequest"];
export type UpdateMembershipRequest = Schemas["UpdatePlayerMembershipRequest"];

export const playerMembershipActions = {
  read: "player_membership.read",
  create: "player_membership.create",
  candidates: "player_membership.candidates",
  update: "player_membership.update",
  suspend: "player_membership.suspend",
  reinstate: "player_membership.reinstate",
  end: "player_membership.end",
} as const;

/** Adding a player needs the create and the candidate search (granted together, D13, D17). */
export const addPlayerActions: readonly string[] = [playerMembershipActions.create, playerMembershipActions.candidates];

/** The end reasons in the order the End membership form offers them (D5, Q68). */
export const endReasons: readonly MembershipEndReason[] = [
  "RELEASED",
  "TRANSFERRED_OUT",
  "CONTRACT_EXPIRED",
  "RETIRED",
  "LOAN_RETURNED",
  "OTHER",
  "ADDED_IN_ERROR",
];

export const endReasonLabels: Readonly<Record<MembershipEndReason, string>> = {
  RELEASED: "Released",
  TRANSFERRED_OUT: "Transferred out",
  CONTRACT_EXPIRED: "Contract expired",
  RETIRED: "Retired",
  LOAN_RETURNED: "Loan returned",
  OTHER: "Other",
  ADDED_IN_ERROR: "Added in error",
};

/** The reasons a move or a past membership may give (a past membership and `endCurrent` can't be "added in error", Q68). */
export const closingReasons: readonly MembershipEndReason[] = endReasons.filter((reason) => reason !== "ADDED_IN_ERROR");

/** A shirt number as the API takes it (D7): one to three digits, compared exactly ("0" and "00" differ). */
export const shirtNumberPattern = /^[0-9]{1,3}$/;

/** The end note's limit (the API's `EndNoteMaxLength`). */
export const endNoteMaxLength = 500;

export function playerMembershipsQueryKey(tenantId: string, teamId: string) {
  return ["player-memberships", tenantId, teamId] as const;
}

/** `past`: the ended memberships; otherwise the open ones (the API's default). */
export function useTeamPlayers(teamId: string, past = false) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: [...playerMembershipsQueryKey(tenant.tenantId, teamId), past ? "past" : "open"],
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/teams/{teamId}/player-memberships", {
          params: { path: { teamId }, query: past ? { status: "ENDED" } : {} },
        }),
      ),
    enabled: can(playerMembershipActions.read),
  });
}

/** Reads both lists again: a change moves a membership between them, and a conflict means another change came first. */
export function useReloadTeamPlayers(teamId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () => queryClient.invalidateQueries({ queryKey: playerMembershipsQueryKey(tenant.tenantId, teamId) });
}

export type OpenedMembership = Pick<PlayerMembership, "id" | "version">;

export type MembershipChange =
  | { kind: "suspend"; reason: string }
  | { kind: "reinstate"; reason?: string }
  | { kind: "end"; endReason: MembershipEndReason; endDate?: string; note?: string };

export function useChangeMembershipStatus(teamId: string, membership: OpenedMembership) {
  const { client } = useTenantWorkspace();
  const reload = useReloadTeamPlayers(teamId);
  return useMutation({
    mutationFn: (change: MembershipChange) => {
      const params = { path: { teamId, membershipId: membership.id }, header: ifMatch(membership.version) };
      switch (change.kind) {
        case "suspend":
          return call(
            client.POST("/api/admin/v1/teams/{teamId}/player-memberships/{membershipId}/suspend", {
              params,
              body: { reason: change.reason },
            }),
          );
        case "reinstate":
          return call(
            client.POST("/api/admin/v1/teams/{teamId}/player-memberships/{membershipId}/reinstate", {
              params,
              body: { reason: change.reason ?? null },
            }),
          );
        case "end":
          return call(
            client.POST("/api/admin/v1/teams/{teamId}/player-memberships/{membershipId}/end", {
              params,
              body: { endReason: change.endReason, endDate: change.endDate ?? null, note: change.note ?? null },
            }),
          );
      }
    },
    onSuccess: () => void reload(),
  });
}

/** A candidate as the record search shows it: the person's ID and status beside the candidate. */
export type PlayerChoice = PlayerCandidate & { id: string; status: string };

/**
 * The people who could join the team (D17): `q` among those with an athlete profile for its variant, or, for a past
 * membership (`past`), anyone, archived people included (D3). At most 20, each with their open memberships in the
 * variant and their profile's status and primary position.
 */
export function usePlayerCandidates(teamId: string, q: string, past: boolean) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: ["player-candidates", tenant.tenantId, teamId, { q, past }],
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/teams/{teamId}/player-candidates", {
          params: { path: { teamId }, query: past ? { q, past: "true" } : { q } },
        }),
      ),
    select: (data) => ({
      ...data,
      items: data.items.map((candidate): PlayerChoice => ({
        ...candidate,
        id: candidate.person.id,
        status: candidate.person.status,
      })),
    }),
    enabled: q !== "" && can(playerMembershipActions.candidates),
    placeholderData: keepPreviousData,
  });
}

export function useAddPlayer(teamId: string) {
  const { client } = useTenantWorkspace();
  const reload = useReloadTeamPlayers(teamId);
  return useMutation({
    mutationFn: (body: AddPlayerRequest) =>
      call(client.POST("/api/admin/v1/teams/{teamId}/player-memberships", { params: { path: { teamId } }, body })),
    onSuccess: () => void reload(),
  });
}

export function useUpdateMembership(teamId: string, membership: OpenedMembership) {
  const { client } = useTenantWorkspace();
  const reload = useReloadTeamPlayers(teamId);
  return useMutation({
    mutationFn: (body: Omit<UpdateMembershipRequest, "version">) =>
      call(
        client.PUT("/api/admin/v1/teams/{teamId}/player-memberships/{membershipId}", {
          params: { path: { teamId, membershipId: membership.id }, header: ifMatch(membership.version) },
          body,
        }),
      ),
    onSuccess: () => void reload(),
  });
}

/**
 * What a create or update refused with a membership rule names (`PlayerMembershipConflictProblem`): the membership in
 * the way (`current`, with `PLAYER_MEMBERSHIP_CONFLICT` and `PLAYER_MEMBERSHIP_EXISTS`) and the member wearing the
 * number (`heldBy`, with the two shirt number codes).
 */
export function membershipRefusal(error: unknown): { current: CurrentMembership | null; heldBy: ShirtNumberHolder | null } {
  if (!isApiProblem(error)) {
    return { current: null, heldBy: null };
  }
  const problem = error.problem as Schemas["PlayerMembershipConflictProblem"];
  return { current: problem.current ?? null, heldBy: problem.heldBy ?? null };
}
