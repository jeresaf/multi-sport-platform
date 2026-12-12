"use client";

// A person's teams (S08 D17): their player memberships and staff assignments in every team, newest first (the API's
// order), each team named as it was on the record's first day. Tenant-wide reads: a person spans teams, so a team
// manager never reads them (Q65). Void records (ended as added in error, Q68) are in the lists.
import type { components } from "@msp/api-client";
import { useQuery } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type PersonPlayerMembership = Schemas["PersonPlayerMembershipResponse"];
export type PersonStaffAssignment = Schemas["PersonStaffAssignmentResponse"];

export const personMembershipActions = {
  players: "player_membership.read",
  staff: "staff_assignment.read",
} as const;

export function usePersonPlayerMemberships(personId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: ["person-player-memberships", tenant.tenantId, personId],
    queryFn: () =>
      call(client.GET("/api/admin/v1/people/{personId}/player-memberships", { params: { path: { personId } } })),
    enabled: can(personMembershipActions.players),
  });
}

export function usePersonStaffAssignments(personId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: ["person-staff-assignments", tenant.tenantId, personId],
    queryFn: () =>
      call(client.GET("/api/admin/v1/people/{personId}/staff-assignments", { params: { path: { personId } } })),
    enabled: can(personMembershipActions.staff),
  });
}
