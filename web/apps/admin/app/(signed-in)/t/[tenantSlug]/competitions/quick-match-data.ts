"use client";

// Quick match (S10 D20): one contest from nothing in a single dialog. The API has no single command for all of it, so this
// runs its steps in turn (the edition, its fixture, the date, publishing) and remembers how far it got: a retry goes on from
// there, and a failure can say what exists.
import type { components } from "@msp/api-client";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { call, isApiProblem } from "@/lib/api";
import type { RulesetTemplate } from "@/lib/rulesets";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { publishConflicts, type VenueRule } from "./[competitionId]/editions/fixture-commands";
import { fixtureReadAction, readDrafts, type Fixture } from "./[competitionId]/editions/fixture-data";
import { competitionQueryKey, type Edition } from "./competitions-data";

type Schemas = components["schemas"];
export type TeamCandidate = Schemas["TeamCandidateResponse"];

/** What Quick match needs from its first step to its last. */
export const quickMatchActions: readonly string[] = [
  "edition.quick_create",
  "edition.team_candidates",
  "fixture.generate",
  "fixture.schedule",
  "fixture.publish",
  fixtureReadAction,
];

/** The format a quick match is played in (S10 D20). */
const singleContest = "SINGLE_CONTEST";

/** The rules a quick match of a sport can take: those that allow a single contest. */
export const quickMatchTemplates = (templates: readonly RulesetTemplate[], variant: string) =>
  templates.filter((template) => template.sport.variant === variant && template.formats.includes(singleContest));

/** How many teams a search lists: type more of the name to find others. */
export const teamLimit = 20;

/** The teams of the competition's sport that aren't archived; "" asks nothing. */
export function useTeamCandidates(competitionId: string, q: string) {
  const { tenant, client, can } = useTenantWorkspace();
  const text = q.trim();
  return useQuery({
    queryKey: ["team-candidates", tenant.tenantId, competitionId, text],
    queryFn: () =>
      call(
        client.GET("/api/admin/v1/competitions/{competitionId}/team-candidates", {
          params: { path: { competitionId }, query: { q: text, limit: String(teamLimit) } },
        }),
      ),
    enabled: competitionId !== "" && text !== "" && can("edition.team_candidates"),
    placeholderData: keepPreviousData,
  });
}

export type QuickMatch = {
  templateCode: string;
  date: string;
  time: string;
  homeTeamId: string;
  awayTeamId: string;
  /** `KEEP`: a new fixture has none, so it is to be confirmed. */
  venue: VenueRule;
  venueId: string;
  label: string;
};

/** How far a quick match got: its edition exists, and `next` is the step to do; `fixture` once it was read. */
export type QuickMatchProgress = {
  edition: Edition;
  next: "generate" | "schedule" | "publish";
  fixture: Fixture | null;
};

/** Runs the steps left, and answers the edition once its fixture is published. */
export function useQuickMatch(competitionId: string) {
  const { tenant, client } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const [progress, setProgress] = useState<QuickMatchProgress | null>(null);
  const run = useMutation({
    mutationFn: async ({ match, conflictsReviewed }: { match: QuickMatch; conflictsReviewed: boolean }): Promise<Edition> => {
      let at = progress;
      const reach = (reached: QuickMatchProgress) => {
        at = reached;
        setProgress(reached);
        return reached;
      };
      if (at === null) {
        const edition = await call(
          client.POST("/api/admin/v1/competitions/{competitionId}/editions/single-contest", {
            params: { path: { competitionId } },
            body: {
              date: match.date,
              homeTeamId: match.homeTeamId,
              awayTeamId: match.awayTeamId,
              template: { code: match.templateCode },
              label: match.label.trim() || null,
            },
          }),
        );
        at = reach({ edition, next: "generate", fixture: null });
        void queryClient.invalidateQueries({ queryKey: competitionQueryKey(tenant.tenantId, competitionId) });
        void queryClient.invalidateQueries({ queryKey: ["competitions", tenant.tenantId] });
      }
      const { edition } = at;
      const ref = { id: edition.id, competitionId };
      const params = { path: { competitionId, editionId: edition.id } };
      if (at.next === "generate") {
        await call(client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures/generate", { params }));
        at = reach({ edition, next: "schedule", fixture: null });
      }
      if (at.next === "schedule") {
        const [fixture] = await readDrafts(client, ref);
        // No draft left: someone finished it meanwhile, and its Fixtures tab shows how.
        if (!fixture) return edition;
        await call(
          client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures/schedule", {
            params,
            body: {
              stageId: fixture.stage.id,
              fromRound: fixture.round.number,
              toRound: fixture.round.number,
              firstDate: match.date,
              intervalDays: 1,
              kickOffs: [match.time],
              venue: match.venue,
              venueId: match.venue === "VENUE" ? match.venueId : null,
              overwrite: false,
            },
          }),
        );
        reach({ edition, next: "publish", fixture });
      }
      await call(
        client.POST("/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures/publish", {
          params,
          body: { conflictsReviewed },
        }),
      );
      return edition;
    },
  });
  return { progress, run };
}

/** What exists after a failure, in words, and what is still missing. */
export function progressWords({ edition, next }: QuickMatchProgress): string {
  const made = `${edition.label} was created, with both teams in it.`;
  switch (next) {
    case "generate":
      return `${made} Its fixture still has to be made.`;
    case "schedule":
      return `${made} Its fixture is a draft that still needs its date and venue.`;
    case "publish":
      return `${made} Its fixture has its date and still has to be published.`;
  }
}

/**
 * Whether the same step can work when sent again: a failure on the way, someone else's change at the same moment, or
 * conflicts to confirm; not another refusal.
 */
export function canRetry(error: unknown): boolean {
  return (
    !isApiProblem(error) ||
    error.status >= 500 ||
    error.problem.code === "CONTEST_CONCURRENCY_CONFLICT" ||
    publishConflicts(error)?.confirmable === true
  );
}

/** The edition that has the label (`EDITION_LABEL_TAKEN`), else null. */
export function labelHolder(error: unknown): Schemas["EditionHolderResponse"] | null {
  return isApiProblem(error, "EDITION_LABEL_TAKEN") ? ((error.problem as Schemas["EditionConflictProblem"]).heldBy ?? null) : null;
}
