"use client";

// A team's staff assignments (S08 D10, D17): the open ones (`ACTIVE` and `SUSPENDED`) and the past ones (`ENDED`, void
// ones included), each read whole (a staff is a handful of rows, not paged) in the definition's staff-role order, then
// by name; and the status changes: suspend (reason required), reinstate (reason optional) and end (reason, last day,
// note), each sending the version its dialog opened on. A void assignment (ended as added in error, Q68) is kept in the
// past list and put no one on the staff. Add staff (D10, D17): the candidate search (for a role, or anyone with a staff
// role in the sport), the create (current or past) and the assignment a refusal names (`current`).
import type { components } from "@msp/api-client";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call, isApiProblem } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { endReasons, type MembershipEndReason } from "./end-reasons";

type Schemas = components["schemas"];
export type StaffAssignment = Schemas["StaffAssignmentSummaryResponse"];
export type StaffCandidate = Schemas["CandidateResponse"];
export type CurrentStaffAssignment = Schemas["CurrentStaffAssignmentResponse"];
export type AddStaffRequest = Schemas["CreateStaffAssignmentRequest"];

export const staffAssignmentActions = {
  read: "staff_assignment.read",
  create: "staff_assignment.create",
  candidates: "staff_assignment.candidates",
  suspend: "staff_assignment.suspend",
  reinstate: "staff_assignment.reinstate",
  end: "staff_assignment.end",
} as const;

/** Add staff needs both: the search and the create. */
export const addStaffActions: readonly string[] = [staffAssignmentActions.create, staffAssignmentActions.candidates];

/**
 * Widening the search to anyone with a staff role in the sport and **Add capability** (owner, S08-T5b2 plan): for those
 * who can read the person and change their staff profile (a registrar or an admin, not a team manager, Q65).
 */
export const addCapabilityActions: readonly string[] = ["person.read", "staff_profile.create", "staff_profile.update"];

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

/** A candidate as the record search shows it: the person's ID and status beside the candidate. */
export type StaffChoice = StaffCandidate & { id: string; status: string };

/**
 * The people who could join the staff (D17): `q` among those whose staff profile holds `role` for the team's variant,
 * or any staff role of it when `role` is null (the widened search); for a past assignment (`past`), anyone, archived
 * people included (D3). At most 20, each with their open assignments in the variant and their staff profile's status.
 */
export function useStaffCandidates(teamId: string, q: string, role: string | null, past: boolean) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: ["staff-candidates", tenant.tenantId, teamId, { q, role, past }],
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/teams/{teamId}/staff-candidates", {
          params: {
            path: { teamId },
            query: { q, ...(role && !past ? { role } : {}), ...(past ? { past: "true" } : {}) },
          },
        }),
      ),
    select: (data) => ({
      ...data,
      items: data.items.map((candidate): StaffChoice => ({
        ...candidate,
        id: candidate.person.id,
        status: candidate.person.status,
      })),
    }),
    enabled: q !== "" && can(staffAssignmentActions.candidates),
    placeholderData: keepPreviousData,
  });
}

export function useAddStaff(teamId: string) {
  const { client } = useTenantWorkspace();
  const reload = useReloadTeamStaff(teamId);
  return useMutation({
    mutationFn: (body: AddStaffRequest) =>
      call(client.POST("/api/admin/v1/teams/{teamId}/staff-assignments", { params: { path: { teamId } }, body })),
    onSuccess: () => void reload(),
  });
}

/** The assignment a create's `STAFF_ASSIGNMENT_EXISTS` names (`StaffAssignmentConflictProblem.current`), or null. */
export function staffAssignmentRefusal(error: unknown): CurrentStaffAssignment | null {
  if (!isApiProblem(error)) {
    return null;
  }
  return (error.problem as Schemas["StaffAssignmentConflictProblem"]).current ?? null;
}
