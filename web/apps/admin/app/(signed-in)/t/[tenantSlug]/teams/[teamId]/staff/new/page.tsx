"use client";

import { useParams } from "next/navigation";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { BackLink } from "@/components/viewer/facts";
import { actionAccess } from "@/lib/action-access";
import { isApiProblem } from "@/lib/api";
import { teamCategoryLabel } from "@msp/ui/lib/team-category";
import { todayIn, useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { addCapabilityActions, addStaffActions } from "../../../staff-data";
import { useTeam } from "../../../teams-data";
import { AddStaffForm } from "./add-staff-form";

/**
 * Registry → Teams → a team → Staff → **Add staff** (S08 D3, D10, D17, D20; owner, T5b2 plan): the role first, then the
 * person found among those who hold it, the first day, or a past assignment ("They no longer work here"). A registrar
 * can widen the search to anyone with a staff role in the sport and give the person the role on the way (**Add
 * capability**). Saved, it returns to the team's Staff tab.
 */
export default function AddStaffPage() {
  const { teamId } = useParams<{ teamId: string }>();
  const { tenant, can, canTenantWide, unavailable } = useTenantWorkspace();
  const team = useTeam(teamId);
  const zone = useTenantTimeZoneOnceRead();
  const { allowed, reason } = actionAccess(addStaffActions, can, unavailable);
  const teamHref = `${tenantPath(tenant.slug)}/teams/${teamId}`;
  const staffHref = `${teamHref}?tab=staff`;

  if (!allowed && !reason) {
    return <ForbiddenView />;
  }
  if (isApiProblem(team.error, "TEAM_NOT_FOUND")) {
    return <NotFoundView />;
  }

  const data = team.data;
  const ready = allowed && data && !zone.isLoading;
  const canWiden = addCapabilityActions.every((action) => can(action));
  const personHref = (personId: string) => (canTenantWide("person.read") ? `${tenantPath(tenant.slug)}/people/${personId}` : null);

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <BackLink href={staffHref}>{data ? `${data.name}: staff` : "Staff"}</BackLink>
      <header className="grid gap-1">
        <h1 className="text-2xl font-semibold">Add staff</h1>
        <p className="text-muted-foreground">
          {`${data ? `To ${data.name} (${teamCategoryLabel(data)}). ` : ""}Choose the role, then find the person by name: the birth year and current roles tell two people of one name apart. To hold a role, their staff profile needs it for the team's sport.`}
        </p>
      </header>
      {reason ? <UnavailableNote id="add-staff-unavailable" reason={reason} /> : null}
      {team.isError ? <ProblemAlert error={team.error} /> : null}
      {ready ? (
        <AddStaffForm
          team={data}
          today={todayIn(zone.timeZone)}
          staffHref={staffHref}
          canWiden={canWiden}
          personHref={personHref}
        />
      ) : null}
      {allowed && !team.isError && (!data || zone.isLoading) ? <Loading /> : null}
    </section>
  );
}
