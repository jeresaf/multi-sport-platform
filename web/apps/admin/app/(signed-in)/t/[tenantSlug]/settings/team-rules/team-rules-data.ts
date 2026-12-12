"use client";

// The tenant's team rules (S08 D11): one record per tenant, the defaults at version 0 until the first change. The
// change replaces both rules with the version the page read as `If-Match`; the saved rules replace the cached ones.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type TeamPolicy = Schemas["TeamPolicyResponse"];
export type MembershipConcurrency = Schemas["MembershipConcurrency"];
export type ShirtNumberClash = Schemas["ShirtNumberClash"];
export type TeamRules = Pick<TeamPolicy, "membershipConcurrency" | "shirtNumberClash">;

export const teamPolicyActions = { read: "team_policy.read", update: "team_policy.update" } as const;

export function teamPolicyQueryKey(tenantId: string) {
  return ["team-policy", tenantId] as const;
}

export function useTeamPolicy() {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: teamPolicyQueryKey(tenant.tenantId),
    queryFn: () => call(client.GET("/api/admin/v1/team-policies")),
    enabled: can(teamPolicyActions.read),
  });
}

export function useSaveTeamPolicy(version: number) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (rules: TeamRules) =>
      call(client.PUT("/api/admin/v1/team-policies", { params: { header: ifMatch(version) }, body: rules })),
    onSuccess: (saved) => queryClient.setQueryData(teamPolicyQueryKey(tenant.tenantId), saved),
  });
}
