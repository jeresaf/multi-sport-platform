"use client";

// The organisation's fixture rules (S10 D11): one record, the defaults at version 0 until the first change. A change replaces
// every rule from the version read (`If-Match`).
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type FixturePolicy = Schemas["FixturePolicyResponse"];
export type ConflictHandling = Schemas["ConflictHandling"];
export type FixtureRules = Omit<FixturePolicy, "version">;

export const fixturePolicyActions = { read: "fixture_policy.read", update: "fixture_policy.update" } as const;

const queryKey = (tenantId: string) => ["fixture-policy", tenantId] as const;

export function useFixturePolicy() {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: queryKey(tenant.tenantId),
    queryFn: () => call(client.GET("/api/admin/v1/fixture-policies")),
    enabled: can(fixturePolicyActions.read),
  });
}

export function useSaveFixturePolicy(version: number) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (rules: FixtureRules) =>
      call(client.PUT("/api/admin/v1/fixture-policies", { params: { header: ifMatch(version) }, body: rules })),
    onSuccess: (saved) => queryClient.setQueryData(queryKey(tenant.tenantId), saved),
  });
}
