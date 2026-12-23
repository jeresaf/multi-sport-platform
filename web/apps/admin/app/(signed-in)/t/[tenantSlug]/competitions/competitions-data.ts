"use client";

// Competitions data (S09 D18, D21): the directory with each competition's current edition, a competition with its
// editions, its status history, and the changes the competition page makes (D2's status moves, D20's logo). Every
// field the list answers is public (D19); the competition's read adds internal ones (the description, the logo's
// signed URLs, the version). None is personal.
import type { components } from "@msp/api-client";
import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import type { RecordImageApi } from "@/components/registry/image-control";
import { call, isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type CompetitionListItem = Schemas["CompetitionListItem"];
export type Competition = Schemas["CompetitionResponse"];
export type CompetitionStatus = Schemas["CompetitionStatus"];
export type EditionSummary = Schemas["EditionSummaryResponse"];
export type CompetitionHolder = Schemas["CompetitionHolderResponse"];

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

/**
 * The statuses a competition can move to from its own (state-machines.md, Competition, as built): `ACTIVE ⇄ INACTIVE`,
 * either to `ARCHIVED`, and `ARCHIVED → INACTIVE` (unarchive).
 */
export function competitionMovesFrom(status: CompetitionStatus): CompetitionStatus[] {
  switch (status) {
    case "ACTIVE":
      return ["INACTIVE", "ARCHIVED"];
    case "INACTIVE":
      return ["ACTIVE", "ARCHIVED"];
    case "ARCHIVED":
      return ["INACTIVE"];
  }
}

/** Why the competition takes no new logo (D2: an archived one), or null when it takes one; removing works in any status. */
export function competitionClosedNote(competition: Pick<Competition, "name" | "status">): string | null {
  return competition.status === "ARCHIVED"
    ? `${competition.name} is ${humanizeCode(competition.status).toLowerCase()}: no new logo can be added.`
    : null;
}

/** The competition that holds the name an unarchive would bring back (`COMPETITION_NAME_TAKEN`), else null. */
export function nameHolder(error: unknown): CompetitionHolder | null {
  if (!isApiProblem(error, "COMPETITION_NAME_TAKEN")) {
    return null;
  }
  return (error.problem as Schemas["CompetitionConflictProblem"]).heldBy ?? null;
}

/** The competition as a dialog first showed it: what a change is based on. */
export type OpenedCompetition = Pick<Competition, "id" | "version">;

/**
 * Keeps the competition a change answered and marks stale the directory (status and logo show there) and its status
 * history.
 */
export function useKeepCompetition() {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return (competition: Competition) => {
    queryClient.setQueryData(competitionQueryKey(tenant.tenantId, competition.id), competition);
    void queryClient.invalidateQueries({ queryKey: ["competitions", tenant.tenantId] });
    void queryClient.invalidateQueries({ queryKey: competitionStatusChangesQueryKey(tenant.tenantId, competition.id) });
  };
}

export function useReloadCompetition(competitionId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () => queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, competitionId) });
}

/**
 * Moves the status from the version the dialog opened on (`competition.status.change`, a reason required). Unarchiving
 * checks the name again: `COMPETITION_NAME_TAKEN` names the competition that holds it.
 */
export function useChangeCompetitionStatus(competition: OpenedCompetition) {
  const { client } = useTenantWorkspace();
  const keep = useKeepCompetition();
  return useMutation({
    mutationFn: ({ status, reason }: { status: CompetitionStatus; reason: string }) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/status", {
          params: { path: { competitionId: competition.id }, header: ifMatch(competition.version) },
          body: { status, reason },
        }),
      ),
    onSuccess: (changed) => keep(changed),
  });
}

/** The logo's calls (D20: `competition.logo.set`, `.remove`), each from the version its dialog opened on. */
export function useCompetitionLogoApi(competitionId: string): RecordImageApi<Competition> {
  const { client } = useTenantWorkspace();
  const keep = useKeepCompetition();
  const reload = useReloadCompetition(competitionId);
  const params = (opened: OpenedCompetition) => ({
    path: { competitionId: opened.id },
    header: ifMatch(opened.version),
  });
  return {
    set: (opened, file) => {
      const form = new FormData();
      form.append("file", file);
      // FormData goes as it is: the browser sets the multipart Content-Type and its boundary.
      return call(
        client.PUT("/api/admin/v1/competitions/{competitionId}/logo", {
          params: params(opened),
          body: {},
          bodySerializer: () => form,
        }),
      );
    },
    remove: (opened) => call(client.DELETE("/api/admin/v1/competitions/{competitionId}/logo", { params: params(opened) })),
    keep,
    reload,
  };
}
