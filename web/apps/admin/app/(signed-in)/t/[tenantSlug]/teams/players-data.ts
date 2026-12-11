"use client";

// A team's player memberships (S08 D2–D5, D17): the open ones (`ACTIVE` and `SUSPENDED`) and the past ones (`ENDED`,
// void ones included), each read whole (a squad is a few dozen rows, not paged), and the status changes: suspend
// (reason required), reinstate (reason optional) and end (reason, last day, note), each sending the version its
// dialog opened on. A void membership (ended as added in error, Q68) is kept in the past list and made no one a member.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type PlayerMembership = Schemas["PlayerMembershipSummaryResponse"];
export type MembershipEndReason = NonNullable<PlayerMembership["endReason"]>;

export const playerMembershipActions = {
  read: "player_membership.read",
  suspend: "player_membership.suspend",
  reinstate: "player_membership.reinstate",
  end: "player_membership.end",
} as const;

/** The end reasons in the order the End membership form offers them; "Loan returned" only for a loan. */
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
