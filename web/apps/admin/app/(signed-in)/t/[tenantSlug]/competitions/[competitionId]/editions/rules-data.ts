// An edition's rules (S09 D5–D7, D21): the read (the draft's snapshot, or every frozen version newest first), what
// changed from one version to the next, when an amendment is taken, and the amendment itself.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import type { ParameterValue } from "@/lib/parameters";
import type { RulesetTemplate } from "@/lib/rulesets";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { editionQueryKey, type Edition, type EditionStatus, type OpenedEdition } from "./edition-data";

type Schemas = components["schemas"];
export type EditionRules = Schemas["EditionRulesReadResponse"];
export type RulesVersion = Schemas["EditionRulesVersionResponse"];
export type Overrides = Readonly<Record<string, ParameterValue>>;

export const amendAction = "edition.rules.amend";

export function editionRulesQueryKey(tenantId: string, competitionId: string, editionId: string) {
  return [...editionQueryKey(tenantId, competitionId, editionId), "rules"] as const;
}

/** The edition's rules: a draft's snapshot as its rules resolve now, or its frozen versions, newest first. */
export function useEditionRules(competitionId: string, editionId: string, enabled = true) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: editionRulesQueryKey(tenant.tenantId, competitionId, editionId),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rules", {
          params: { path: { competitionId, editionId } },
        }),
      ),
    enabled: enabled && can("edition.read"),
  });
}

/** The statuses an amendment is taken in (state-machines.md, Edition: `TakesAmendments`). */
const amendable: ReadonlySet<EditionStatus> = new Set(["REGISTRATION_OPEN", "REGISTRATION_CLOSED", "IN_PROGRESS"]);

/** Whether the edition takes an amendment now: frozen rules, in a status that takes one (D7). */
export function takesAmendment(edition: Pick<Edition, "status" | "rules">): boolean {
  return edition.rules.currentVersion !== null && amendable.has(edition.status);
}

/**
 * Why the rules can't be amended now, in words, or null when they can: a draft's rules change with Edit edition; a
 * finished or cancelled edition's stay as they are.
 */
export function amendClosedNote(edition: Pick<Edition, "status" | "rules">): string | null {
  if (takesAmendment(edition)) return null;
  if (edition.rules.currentVersion === null) {
    return "A draft: the rules change with Edit edition until the edition leaves draft, when they freeze as version 1.";
  }
  if (edition.status === "DRAFT") {
    return "Frozen as version 1 when the structure was published: they can be amended once the edition starts.";
  }
  return edition.status === "CANCELLED"
    ? "The edition is cancelled: its rules stay as they are."
    : "The edition is finished: its rules stay as they are.";
}

/** One rule that differs between two sets of overrides: its path, and the value before and after (null: the template's). */
export type RuleChange = { path: string; before: ParameterValue | undefined; after: ParameterValue | undefined };

/**
 * The template's parameters whose value differs between `before` and `after` (each a version's overrides, the
 * template's own value where a path isn't overridden), in the template's order. Paths the template doesn't list are
 * left out: they can't be named.
 */
export function rulesChanged(template: Pick<RulesetTemplate, "parameters">, before: Overrides, after: Overrides): RuleChange[] {
  return Object.keys(template.parameters).flatMap((path) => {
    const was = Object.hasOwn(before, path) ? before[path] : undefined;
    const is = Object.hasOwn(after, path) ? after[path] : undefined;
    return JSON.stringify(was) === JSON.stringify(is) ? [] : [{ path, before: was, after: is }];
  });
}

/**
 * Stores the next rules version (D7): the overrides replacing the current version's whole, and the reason, from the
 * version the dialog opened on (`If-Match`). The edition answered is kept, and its rules are read again.
 */
export function useAmendRules(opened: OpenedEdition) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ overrides, reason }: { overrides: Overrides; reason: string }) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/rules/amendments", {
          params: { path: { competitionId: opened.competitionId, editionId: opened.id }, header: ifMatch(opened.version) },
          body: { overrides: { ...overrides }, reason },
        }),
      ),
    onSuccess: (amended) => {
      queryClient.setQueryData(editionQueryKey(tenant.tenantId, amended.competitionId, amended.id), amended);
      void queryClient.invalidateQueries({
        queryKey: editionRulesQueryKey(tenant.tenantId, amended.competitionId, amended.id),
      });
    },
  });
}
