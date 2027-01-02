// An edition's structure (S09 D13, D21): the read (status, staleness, the current draw, stages, rounds and pairings) and
// the draws' history; how the format draws (its `seeding` parameter) and so what the draw needs (an order, byes); and
// the commands: run the draw, override it with a manual order, publish, reopen. None takes `If-Match`: the structure
// has a status of its own, and publish names the draw it read.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import type { FormatDefinition } from "@/components/formats/format-view";
import { call } from "@/lib/api";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { competitionQueryKey } from "../../competitions-data";
import { editionQueryKey, type Edition } from "./edition-data";
import { fixturesQueryKey } from "./fixture-data";
import { registrationsQueryKey, type EditionRef } from "./registration-data";
import { editionRulesQueryKey } from "./rules-data";

type Schemas = components["schemas"];
export type Structure = Schemas["StructureResponse"];
export type Draw = Schemas["DrawResponse"];
export type PairingSide = Schemas["PairingSideResponse"];
export type StaleReason = Schemas["StaleReason"];

export const drawAction = "stage.draw.run";
export const overrideAction = "stage.draw.override";
export const publishAction = "stage.publish";
export const reopenAction = "stage.reopen";

export function structureQueryKey(tenantId: string, competitionId: string, editionId: string) {
  return [...editionQueryKey(tenantId, competitionId, editionId), "structure"] as const;
}

function drawsQueryKey(tenantId: string, competitionId: string, editionId: string) {
  return [...editionQueryKey(tenantId, competitionId, editionId), "draws"] as const;
}

/** The edition's structure: NONE until a draw runs, then the current draw's stages, rounds and pairings. */
export function useStructure(edition: EditionRef) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: structureQueryKey(tenant.tenantId, edition.competitionId, edition.id),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/structure", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
        }),
      ),
    enabled: can("stage.read"),
  });
}

/** Every draw of the edition, newest first (each is kept, D13). */
export function useDraws(edition: EditionRef) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: drawsQueryKey(tenant.tenantId, edition.competitionId, edition.id),
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/draws", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
        }),
      ),
    enabled: can("stage.read"),
  });
}

/** The format parameter that says how a format draws (formats.md): SEEDED, RANDOM or MANUAL. */
export const seedingParameter = "seeding";
export type Seeding = "SEEDED" | "RANDOM" | "MANUAL";

/**
 * How the edition's format draws: its `seeding` as the rules have it (only a value changed from the format's default is
 * stored), else the format's default; null for a format without one (it takes the registration order).
 */
export function seedingOf(edition: Pick<Edition, "rules">, format: FormatDefinition): Seeding | null {
  const parameter = format.parameters[seedingParameter];
  if (!parameter) return null;
  const value = edition.rules.format.parameters[seedingParameter] ?? parameter.default;
  return value === "SEEDED" || value === "RANDOM" || value === "MANUAL" ? value : null;
}

export const seedingWords: Readonly<Record<Seeding, string>> = {
  SEEDED: "Seeded: the order you give is the seeding",
  RANDOM: "At random, with a seed that is kept",
  MANUAL: "Manual: the order you give is used as it is",
};

/** Whether a draw of this format needs an order: seeded or manual. */
export const drawTakesOrder = (seeding: Seeding | null) => seeding === "SEEDED" || seeding === "MANUAL";

/** Whether the format's draw can be overridden with a manual order: it seeds or draws at random (D13). */
export const drawOverridable = (seeding: Seeding | null) => seeding === "SEEDED" || seeding === "RANDOM";

/** Whether the format's draw is a bracket (a knockout generator), whose manual order is its lines with the byes. */
export const bracketFormat = (format: FormatDefinition) => format.stages.some((stage) => stage.generator === "KNOCKOUT");

/** A bracket's size for `entrants`: the next power of two (formats.md, KNOCKOUT). */
export function bracketSize(entrants: number): number {
  let size = 1;
  while (size < entrants) size *= 2;
  return size;
}

/** How many byes a manual order holds: a bracket's lines beyond its entrants; none for any other format. */
export function byesFor(format: FormatDefinition, entrants: number, manual: boolean): number {
  return manual && bracketFormat(format) && entrants > 1 ? bracketSize(entrants) - entrants : 0;
}

/** An order's line: an entrant (its registration and team name) or a bye. */
export type OrderLine = { key: string; registrationId: string | null; name: string };

/** A bracket's seeds in their lines (formats.md, KNOCKOUT): `1, 8, 4, 5, 2, 7, 3, 6` for 8, as the server places them. */
export function seedLines(size: number): number[] {
  let lines = [1];
  while (lines.length < size) {
    const next = lines.length * 2 + 1;
    lines = lines.flatMap((seed) => [seed, next - seed]);
  }
  return lines;
}

/**
 * The order a draw starts from: the entrants as registered. With byes (a bracket's manual order) the entrants take the
 * standard seed lines in registration order and the byes the lines of the missing seeds, so no pair starts as two byes.
 */
export function startingOrder(entrants: ReadonlyArray<{ id: string; name: string }>, byes: number): OrderLine[] {
  const lines = entrants.map((entrant) => ({ key: entrant.id, registrationId: entrant.id, name: entrant.name }));
  if (byes === 0) return lines;
  let bye = 0;
  return seedLines(entrants.length + byes).map((seed) => {
    if (seed <= lines.length) return lines[seed - 1]!;
    bye += 1;
    return { key: `bye-${bye}`, registrationId: null, name: "Bye" };
  });
}

/** The first pair of a bracket order (lines 1 and 2, 3 and 4, …) that is two byes, by its first line (1-based); else null. */
export function byePair(order: readonly OrderLine[]): number | null {
  for (let line = 0; line + 1 < order.length; line += 2) {
    if (order[line]!.registrationId === null && order[line + 1]!.registrationId === null) return line + 1;
  }
  return null;
}

/** The order with the line at `from` moved one place up (-1) or down (+1); unchanged at an end. */
export function moveLine<T>(order: readonly T[], from: number, step: -1 | 1): T[] {
  const to = from + step;
  if (from < 0 || from >= order.length || to < 0 || to >= order.length) return [...order];
  const next = [...order];
  [next[from], next[to]] = [next[to]!, next[from]!];
  return next;
}

export const staleWords: Readonly<Record<StaleReason, string>> = {
  ENTRANTS_CHANGED: "The approved entrants changed since the draw.",
  RULES_CHANGED: "The rules' format or its settings changed since the draw.",
};

/** The structure a command answered: kept, and the edition, its rules (publish freezes a draft's) and draws read again. */
function useStructureSaved(edition: EditionRef) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return (saved: Structure) => {
    const key = editionQueryKey(tenant.tenantId, edition.competitionId, edition.id);
    queryClient.setQueryData(structureQueryKey(tenant.tenantId, edition.competitionId, edition.id), saved);
    void queryClient.invalidateQueries({ queryKey: key, exact: true });
    void queryClient.invalidateQueries({ queryKey: drawsQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
    void queryClient.invalidateQueries({
      queryKey: editionRulesQueryKey(tenant.tenantId, edition.competitionId, edition.id),
    });
    // Which fixtures are of the published draw changes with it.
    void queryClient.invalidateQueries({ queryKey: fixturesQueryKey(tenant.tenantId, edition.competitionId, edition.id) });
    void queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, edition.competitionId) });
  };
}

const orderBody = (order: readonly OrderLine[] | null) => (order ? order.map((line) => line.registrationId) : null);

/** Runs the draw: the order for a seeded or manual format, none for one that draws at random. */
export function useRunDraw(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  const saved = useStructureSaved(edition);
  return useMutation({
    mutationFn: (order: readonly OrderLine[] | null) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/structure/draw", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
          body: { order: orderBody(order) },
        }),
      ),
    onSuccess: saved,
  });
}

/** Overrides the format's draw with a manual order and the reason. */
export function useOverrideDraw(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  const saved = useStructureSaved(edition);
  return useMutation({
    mutationFn: ({ order, reason }: { order: readonly OrderLine[]; reason: string }) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/structure/draw/override", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
          body: { order: orderBody(order), reason },
        }),
      ),
    onSuccess: saved,
  });
}

/** Publishes the draw that was read (`drawId`): another draw since is `STAGE_DRAW_NOT_CURRENT`. */
export function usePublishStructure(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  const saved = useStructureSaved(edition);
  return useMutation({
    mutationFn: (drawId: string) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/structure/publish", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
          body: { drawId },
        }),
      ),
    onSuccess: saved,
  });
}

/** Reopens a published structure with the reason; the rules stay frozen. */
export function useReopenStructure(edition: EditionRef) {
  const { client } = useTenantWorkspace();
  const saved = useStructureSaved(edition);
  return useMutation({
    mutationFn: (reason: string) =>
      call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/structure/reopen", {
          params: { path: { competitionId: edition.competitionId, editionId: edition.id } },
          body: { reason },
        }),
      ),
    onSuccess: saved,
  });
}

/**
 * Reads the structure, the entrants and the edition again (after a refusal that says another draw replaced the one shown,
 * or that the order isn't of the entrants now).
 */
export function useReloadStructure(edition: EditionRef) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: structureQueryKey(tenant.tenantId, edition.competitionId, edition.id) }),
      queryClient.invalidateQueries({ queryKey: registrationsQueryKey(tenant.tenantId, edition.competitionId, edition.id) }),
      queryClient.invalidateQueries({
        queryKey: editionQueryKey(tenant.tenantId, edition.competitionId, edition.id),
        exact: true,
      }),
    ]);
}
