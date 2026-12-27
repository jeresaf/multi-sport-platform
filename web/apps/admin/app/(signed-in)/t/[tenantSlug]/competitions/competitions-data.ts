"use client";

// Competitions data (S09 D18, D21): the directory with each competition's current edition, a competition with its
// editions, its status history, the changes the competition page makes (D2's status moves, D20's logo), and the New
// competition wizard's calls (the rules preview, then the competition and its edition). Every
// field the list answers is public (D19); the competition's read adds internal ones (the description, the logo's
// signed URLs, the version). None is personal.
import type { components } from "@msp/api-client";
import {
  keepPreviousData,
  useInfiniteQuery,
  useMutation,
  useQueries,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { useMemo } from "react";
import type { RecordImageApi } from "@/components/registry/image-control";
import { call, isApiProblem, tenantApi } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { ifMatch } from "@/lib/concurrency";
import type { MyCompetition } from "@/lib/navigation";
import { useTenantWorkspace } from "@/lib/tenant-workspace";

type Schemas = components["schemas"];
export type CompetitionListItem = Schemas["CompetitionListItem"];
export type Competition = Schemas["CompetitionResponse"];
export type CompetitionStatus = Schemas["CompetitionStatus"];
export type EditionSummary = Schemas["EditionSummaryResponse"];
export type CompetitionHolder = Schemas["CompetitionHolderResponse"];
export type Edition = Schemas["EditionResponse"];

/** What New competition needs: the competition, then its edition (S09 D14), both tenant-wide there. */
export const newCompetitionActions: readonly string[] = ["competition.create", "edition.create"];

/** The sports a competition can be for: those the organisation has enabled, named from their definitions (AR-29). */
export function enabledSports(
  variants: ReadonlyArray<{ variant: string; name?: string | null; enabled: boolean }>,
  published: ReadonlyArray<{ variant: string; name: string }>,
): Array<{ variant: string; name: string }> {
  return variants
    .filter((variant) => variant.enabled)
    .map(({ variant, name }) => ({
      variant,
      name: published.find((item) => item.variant === variant)?.name ?? name ?? humanizeCode(variant),
    }));
}

/** New edition on a competition (S09 D21): held at the competition, so a competition manager has it. */
export const newEditionAction = "edition.create";

/** Edit details (S09 D2): held at the competition, as New edition. */
export const editCompetitionAction = "competition.update";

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

/**
 * One competition with its editions (latest start first). Under the competition's layout, `can` is for it. `fresh` reads
 * it again on arrival even when cached (Edit details starts from the latest version).
 */
export function useCompetition(competitionId: string, fresh = false) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: competitionQueryKey(tenant.tenantId, competitionId),
    queryFn: () =>
      call(client.GET("/api/admin/v1/competitions/{competitionId}", { params: { path: { competitionId } } })),
    refetchOnMount: fresh ? "always" : true,
    enabled: can("competition.read"),
  });
}

export type NamedCompetition = MyCompetition & { known: boolean };

/**
 * Competitions named for My competitions and the competition roles in Members & roles (S09 D21, D24). Each is read with
 * the competition's own read (which a competition manager may perform at their competition) under the competition
 * page's key, so one read serves both; it takes its own client, as the workspace layout asks it outside the pages'
 * context. A name not read yet, or that can't be, is said so (`known` false). Not `enabled`: nothing is read.
 */
export function useCompetitionNames(
  tenantId: string,
  competitionIds: readonly string[],
  enabled = true,
): NamedCompetition[] {
  const client = useMemo(() => tenantApi(tenantId), [tenantId]);
  const competitions = useQueries({
    queries: competitionIds.map((competitionId) => ({
      queryKey: competitionQueryKey(tenantId, competitionId),
      queryFn: () =>
        call(client.GET("/api/admin/v1/competitions/{competitionId}", { params: { path: { competitionId } } })),
      enabled,
    })),
  });
  return competitionIds.map((id, index) => {
    const competition = competitions[index];
    const data = competition?.data;
    const name = data
      ? data.name
      : competition?.isError || !enabled
        ? "Competition (name not available)"
        : "Loading competition…";
    return { id, name, known: data !== undefined };
  });
}

/** The directory's first page for a choice of competition (Members & roles: the competition a role is given for). */
export function useCompetitionChoices(q: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: ["competitions", tenant.tenantId, { q, purpose: "competition-role" }],
    queryFn: () => call(client.GET("/api/admin/v1/competitions", { params: { query: { q } } })),
    enabled: q !== "" && can("competition.read"),
    placeholderData: keepPreviousData,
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

/**
 * Why the competition takes no new edition (only an active one does: `COMPETITION_UNAVAILABLE`), or null when it takes
 * one.
 */
export function newEditionClosedNote(competition: Pick<Competition, "name" | "status">): string | null {
  switch (competition.status) {
    case "ACTIVE":
      return null;
    case "INACTIVE":
      return `${competition.name} is inactive: reactivate it before adding an edition.`;
    case "ARCHIVED":
      return `${competition.name} is archived: unarchive and reactivate it before adding an edition.`;
  }
}

/** Why the competition's editions can't move (an archived one: `COMPETITION_ARCHIVED`), or null when they can. */
export function editionsClosedNote(competition: Pick<Competition, "name" | "status">): string | null {
  return competition.status === "ARCHIVED"
    ? `${competition.name} is archived: unarchive it before changing its editions.`
    : null;
}

/** Why the competition's details can't change (an archived one: `COMPETITION_ARCHIVED`), or null when they can. */
export function editClosedNote(competition: Pick<Competition, "name" | "status">): string | null {
  return competition.status === "ARCHIVED"
    ? `${competition.name} is archived: unarchive it before changing its details.`
    : null;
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

/**
 * The resolver's answer for a template's version, its format and what was changed (`POST
 * /ruleset-templates/{code}/preview`, `ruleset.read`): the snapshot an edition would store, or a `422` naming each
 * problem's field. An answer is kept per body, so going back to values already asked shows their answer at once; while
 * a new one is asked the last one stays shown. `body` null asks nothing.
 */
export function useRulesPreview(template: { code: string; version: number } | null, body: Schemas["PreviewRulesetRequest"] | null) {
  const { client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: ["ruleset-preview", template?.code, template?.version, body],
    queryFn: () =>
      call(
        client.POST("/api/admin/v1/ruleset-templates/{code}/preview", {
          params: { path: { code: template!.code }, query: { version: template!.version } },
          body: body!,
        }),
      ),
    enabled: template !== null && body !== null && can("ruleset.read"),
    placeholderData: keepPreviousData,
    staleTime: Infinity,
  });
}

/** A new competition (`competition.create`); the directory is marked stale. */
export function useCreateCompetition() {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (body: Schemas["CreateCompetitionRequest"]) =>
      call(client.POST("/api/admin/v1/competitions", { body })),
    onSuccess: (created) => {
      queryClient.setQueryData(competitionQueryKey(tenant.tenantId, created.id), created);
      void queryClient.invalidateQueries({ queryKey: ["competitions", tenant.tenantId] });
    },
  });
}

/**
 * A new edition of a competition (`edition.create`, `MAX_ACTIVE_EDITIONS`); the competition (its Editions tab) and the
 * directory (its current edition) are marked stale.
 */
export function useCreateEdition() {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ competitionId, body }: { competitionId: string; body: Schemas["CreateEditionRequest"] }) =>
      call(client.POST("/api/admin/v1/competitions/{competitionId}/editions", { params: { path: { competitionId } }, body })),
    onSuccess: (_, { competitionId }) => {
      void queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, competitionId) });
      void queryClient.invalidateQueries({ queryKey: ["competitions", tenant.tenantId] });
    },
  });
}

/**
 * Edit details (`competition.update`): every detail replaced from the version the page opened on (`If-Match`). A new
 * name is checked against the sport's other competitions (`COMPETITION_NAME_TAKEN` names the one holding it).
 */
export function useUpdateCompetition(opened: OpenedCompetition) {
  const { client } = useTenantWorkspace();
  const keep = useKeepCompetition();
  return useMutation({
    mutationFn: (body: Schemas["UpdateCompetitionRequest"]) =>
      call(
        client.PUT("/api/admin/v1/competitions/{competitionId}", {
          params: { path: { competitionId: opened.id }, header: ifMatch(opened.version) },
          body,
        }),
      ),
    onSuccess: (saved) => keep(saved),
  });
}
