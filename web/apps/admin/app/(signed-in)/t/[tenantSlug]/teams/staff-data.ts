"use client";

// A team's staff assignments (S08 D10, D17): the open ones (`ACTIVE` and `SUSPENDED`) and the past ones (`ENDED`, void
// ones included), each read whole (a staff is a handful of rows, not paged) in the definition's staff-role order, then
// by name; and the status changes: suspend (reason required), reinstate (reason optional) and end (reason, last day,
// note), each sending the version its dialog opened on. A void assignment (ended as added in error, Q68) is kept in the
// past list and put no one on the staff.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { endReasons, type MembershipEndReason } from "./players-data";

type Schemas = components["schemas"];
export type StaffAssignment = Schemas["StaffAssignmentSummaryResponse"];

export const staffAssignmentActions = {
  read: "staff_assignment.read",
  create: "staff_assignment.create",
  candidates: "staff_assignment.candidates",
  suspend: "staff_assignment.suspend",
  reinstate: "staff_assignment.reinstate",
  end: "staff_assignment.end",
} as const;

/** The end reasons a staff assignment takes, in the form's order: players' without "Loan returned" (staff aren't loaned). */
export const staffEndReasons: readonly MembershipEndReason[] = endReasons.filter((reason) => reason !== "LOAN_RETURNED");

export function staffAssignmentsQueryKey(tenantId: string, teamId: string) {
  return ["staff-assignments", tenantId, teamId] as const;
}

/** `past`: the ended assignments; otherwise the open ones (the API's default). */
export function useTeamStaff(teamId: string, past = false) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: [...staffAssignmentsQueryKey(tenant.tenantId, teamId), past ? "past" : "open"],
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/teams/{teamId}/staff-assignments", {
          params: { path: { teamId }, query: past ? { status: "ENDED" } : {} },
        }),
      ),
    enabled: can(staffAssignmentActions.read),
  });
}

/** Reads both lists again: a change moves an assignment between them, and a conflict means another change came first. */
export function useReloadTeamStaff(teamId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () => queryClient.invalidateQueries({ queryKey: staffAssignmentsQueryKey(tenant.tenantId, teamId) });
}

export type OpenedAssignment = Pick<StaffAssignment, "id" | "version">;

export type AssignmentChange =
  | { kind: "suspend"; reason: string }
  | { kind: "reinstate"; reason?: string }
  | { kind: "end"; endReason: MembershipEndReason; endDate?: string; note?: string };

export function useChangeAssignmentStatus(teamId: string, assignment: OpenedAssignment) {
  const { client } = useTenantWorkspace();
  const reload = useReloadTeamStaff(teamId);
  return useMutation({
    mutationFn: (change: AssignmentChange) => {
      const params = { path: { teamId, assignmentId: assignment.id }, header: ifMatch(assignment.version) };
      switch (change.kind) {
        case "suspend":
          return call(
            client.POST("/api/admin/v1/teams/{teamId}/staff-assignments/{assignmentId}/suspend", {
              params,
              body: { reason: change.reason },
            }),
          );
        case "reinstate":
          return call(
            client.POST("/api/admin/v1/teams/{teamId}/staff-assignments/{assignmentId}/reinstate", {
              params,
              body: { reason: change.reason ?? null },
            }),
          );
        case "end":
          return call(
            client.POST("/api/admin/v1/teams/{teamId}/staff-assignments/{assignmentId}/end", {
              params,
              body: { endReason: change.endReason, endDate: change.endDate ?? null, note: change.note ?? null },
            }),
          );
      }
    },
    onSuccess: () => void reload(),
  });
}
