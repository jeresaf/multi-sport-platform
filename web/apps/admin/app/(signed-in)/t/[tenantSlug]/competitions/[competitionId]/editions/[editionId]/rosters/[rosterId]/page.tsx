"use client";

// A competition → an edition → a roster (S09 D9, D11, D21), the competition's door: the roster view (roster-view.tsx)
// with the competition and the edition it belongs to, read under the competition's capabilities, so a competition
// manager builds, submits and decides at their competition. The team's door is `/teams/{teamId}/rosters/{rosterId}`.
import { useParams } from "next/navigation";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { BackLink } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { editionsClosedNote, useCompetition } from "../../../../../competitions-data";
import { useEdition } from "../../../edition-data";
import { rosterClosedNote, useRoster } from "../../../roster-data";
import { RosterView } from "./roster-view";

export default function RosterPage() {
  const { competitionId, editionId, rosterId } = useParams<{
    competitionId: string;
    editionId: string;
    rosterId: string;
  }>();
  const { tenant, can } = useTenantWorkspace();
  const competition = useCompetition(competitionId);
  const edition = useEdition(competitionId, editionId);
  const roster = useRoster({ id: editionId, competitionId }, rosterId);

  if (!can("roster.read")) {
    return <ForbiddenView />;
  }
  if (
    isApiProblem(roster.error, "ROSTER_NOT_FOUND") ||
    isApiProblem(edition.error, "EDITION_NOT_FOUND") ||
    isApiProblem(competition.error, "COMPETITION_NOT_FOUND")
  ) {
    return <NotFoundView />;
  }
  const back = (
    <BackLink href={`${tenantPath(tenant.slug)}/competitions/${competitionId}/editions/${editionId}?tab=rosters`}>
      {edition.data ? `${edition.data.label}: rosters` : "Back"}
    </BackLink>
  );
  if (!roster.data || !edition.data) {
    const error = roster.error ?? edition.error;
    return (
      <section className="grid gap-4">
        {back}
        {error ? <ProblemAlert error={error} /> : <Loading />}
      </section>
    );
  }

  return (
    <RosterView
      door={{ kind: "competition", edition: { id: editionId, competitionId } }}
      roster={roster.data}
      editionStatus={edition.data.status}
      variant={competition.data?.variant}
      context={`${competition.data ? `${competition.data.name} · ` : ""}${edition.data.label}`}
      back={back}
      closed={(competition.data ? editionsClosedNote(competition.data) : null) ?? rosterClosedNote(roster.data, edition.data)}
      loaded={competition.data !== undefined}
      alerts={competition.isError ? <ProblemAlert error={competition.error} /> : null}
    />
  );
}
