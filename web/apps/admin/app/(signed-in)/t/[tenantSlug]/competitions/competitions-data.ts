"use client";

// Competitions data (S09 D18, D21): the directory with each competition's current edition, a competition with its
// editions, and its status history. Every field the list answers is public (D19); the competition's read adds internal
// ones (the description, the logo's signed URLs, the version). None is personal.
import type { components } from "@msp/api-client";
import { useInfiniteQuery, useQuery } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type CompetitionListItem = Schemas["CompetitionListItem"];
export type Competition = Schemas["CompetitionResponse"];
export type CompetitionStatus = Schemas["CompetitionStatus"];
export type EditionSummary = Schemas["EditionSummaryResponse"];

export const competitionStatuses: readonly CompetitionStatus[] = ["ACTIVE", "INACTIVE", "ARCHIVED"];

/** The directory's search and filters, as the address holds them; a missing one is the API's default. */
export type CompetitionFilters = {
  q?: string;
  variant?: string;
  status?: CompetitionStatus;
};

/**
 * The filters from the address (`?q=&variant=&status=`); an unknown status is left out. The sport is kept as it is:
 * the API answers no competition for a variant it doesn't know.
 */
export function competitionFilters(params: URLSearchParams): CompetitionFilters {
  return {
    q: params.get("q")?.trim() || undefined,
    variant: params.get("variant")?.trim() || undefined,
    status: competitionStatuses.find((status) => status === params.get("status")),
  };
}

/**
 * The directory, 25 a page. Not asked without `competition.read` held tenant-wide: a competition manager's role at one
 * competition doesn't open the directory (S09 D24), so the request would only be refused.
 */
export function useCompetitions(filters: CompetitionFilters) {
  const { tenant, client, can } = useTenantWorkspace();
  return useInfiniteQuery({
    queryKey: ["competitions", tenant.tenantId, filters],
    queryFn: ({ pageParam }) =>
      call(
        client.GET("/api/admin/v1/competitions", { params: { query: { ...filters, cursor: pageParam ?? undefined } } }),
      ),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => (last.page.hasMore ? last.page.nextCursor : undefined),
    enabled: can("competition.read"),
  });
}

export function competitionQueryKey(tenantId: string, competitionId: string) {
  return ["competition", tenantId, competitionId] as const;
}

/** One competition with its editions (latest start first). Under the competition's layout, `can` is for it. */
export function useCompetition(competitionId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: competitionQueryKey(tenant.tenantId, competitionId),
    queryFn: () =>
      call(client.GET("/api/admin/v1/competitions/{competitionId}", { params: { path: { competitionId } } })),
    enabled: can("competition.read"),
  });
}

export function competitionStatusChangesQueryKey(tenantId: string, competitionId: string) {
  return ["competition-status-changes", tenantId, competitionId] as const;
}

export function useCompetitionStatusChanges(competitionId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: competitionStatusChangesQueryKey(tenant.tenantId, competitionId),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/status-changes", { params: { path: { competitionId } } }),
      ),
    enabled: can("competition.read"),
  });
}
