"use client";

// A team → a roster (S09 D21), the team's door: the roster view with the team's routes, read under the team's
// capabilities (its layout's), so a team manager builds and submits their team's roster; the competition's decisions
// stay on its door. The edition comes from the team's competition entries (the roster's registration), and positions
// are in the team's sport's words, which is the competition's.
import { useParams } from "next/navigation";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { BackLink } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { rosterClosedNote } from "../../../../competitions/[competitionId]/editions/roster-data";
import { useTeamRoster } from "../../../../competitions/[competitionId]/editions/roster-editor-data";
import { RosterView } from "../../../../competitions/[competitionId]/editions/[editionId]/rosters/[rosterId]/roster-view";
import { useTeam } from "../../../teams-data";
import { useCompetitionEntries } from "../../competitions-data";

export default function TeamRosterPage() {
  const { teamId, rosterId } = useParams<{ teamId: string; rosterId: string }>();
  const { tenant, can } = useTenantWorkspace();
  const team = useTeam(teamId);
  const roster = useTeamRoster(teamId, rosterId);
  const entries = useCompetitionEntries(teamId);

  // The edition is named from the team's entries (`registration.read`); every role with one holds the other.
  if (!can("roster.read") || !can("registration.read")) {
    return <ForbiddenView />;
  }
  if (
    isApiProblem(roster.error, "ROSTER_NOT_FOUND") ||
    isApiProblem(roster.error, "COMPETITION_TEAM_NOT_FOUND") ||
    isApiProblem(team.error, "TEAM_NOT_FOUND")
  ) {
    return <NotFoundView />;
  }
  const entry = roster.data ? entries.data?.items.find((item) => item.id === roster.data.registrationId) : undefined;
  const back = (
    <BackLink href={`${tenantPath(tenant.slug)}/teams/${teamId}?tab=competitions`}>
      {team.data ? `${team.data.name}: competitions` : "Back"}
    </BackLink>
  );
  // The edition is the roster's registration's, from the team's entries: a roster of another team's isn't among them.
  const missingEntry = entries.data !== undefined && entry === undefined;
  if (!roster.data || !team.data || (!entry && !missingEntry && !entries.isError)) {
    const error = roster.error ?? team.error ?? entries.error;
    return (
      <section className="grid gap-4">
        {back}
        {error ? <ProblemAlert error={error} /> : <Loading />}
      </section>
    );
  }
  if (!entry) {
    return entries.isError ? (
      <section className="grid gap-4">
        {back}
        <ProblemAlert error={entries.error} />
      </section>
    ) : (
      <NotFoundView />
    );
  }

  return (
    <RosterView
      door={{ kind: "team", teamId }}
      roster={roster.data}
      editionStatus={entry.edition.status}
      variant={team.data.variant}
      context={`${entry.edition.competition.name} · ${entry.edition.label}`}
      back={back}
      closed={rosterClosedNote(roster.data, entry.edition)}
      loaded
      alerts={null}
    />
  );
}
