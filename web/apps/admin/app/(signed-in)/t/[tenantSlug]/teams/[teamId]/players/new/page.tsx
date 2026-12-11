"use client";

import { useParams } from "next/navigation";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { BackLink } from "@/components/viewer/facts";
import { actionAccess } from "@/lib/action-access";
import { isApiProblem } from "@/lib/api";
import { teamCategoryLabel } from "@/lib/team-category";
import { todayIn, useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { addPlayerActions } from "../../../players-data";
import { useTeam } from "../../../teams-data";
import { AddPlayerForm } from "./add-player-form";

/**
 * Registry → Teams → a team → Players → **Add player** (S08 D3, D4, D6–D8, D20): the person found by name, the first day,
 * position, shirt number and loan, or a past membership ("They no longer play here"). The rules' refusals come back as
 * choices: end the membership in the way and add here, another number, or "Use it anyway" when the team rules allow a
 * shared number. Saved, it returns to the team's Players tab.
 */
export default function AddPlayerPage() {
  const { teamId } = useParams<{ teamId: string }>();
  const { tenant, can, unavailable } = useTenantWorkspace();
  const team = useTeam(teamId);
  const zone = useTenantTimeZoneOnceRead();
  const { allowed, reason } = actionAccess(addPlayerActions, can, unavailable);
  const teamHref = `${tenantPath(tenant.slug)}/teams/${teamId}`;
  const playersHref = `${teamHref}?tab=players`;

  if (!allowed && !reason) {
    return <ForbiddenView />;
  }
  if (isApiProblem(team.error, "TEAM_NOT_FOUND")) {
    return <NotFoundView />;
  }

  const data = team.data;
  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <BackLink href={playersHref}>{data ? `${data.name}: players` : "Players"}</BackLink>
      <header className="grid gap-1">
        <h1 className="text-2xl font-semibold">Add player</h1>
        <p className="text-muted-foreground">
          {data ? `To ${data.name} (${teamCategoryLabel(data)}). ` : ""}
          Find the person by name: the birth year and current team tell two people of one name apart. To play, they need an
          athlete profile for the team&apos;s sport.
        </p>
      </header>
      {reason ? <UnavailableNote id="add-player-unavailable" reason={reason} /> : null}
      {team.isError ? <ProblemAlert error={team.error} /> : null}
      {allowed && data && !zone.isLoading ? (
        <AddPlayerForm team={data} today={todayIn(zone.timeZone)} playersHref={playersHref} />
      ) : null}
      {allowed && !team.isError && (!data || zone.isLoading) ? <Loading /> : null}
    </section>
  );
}
