"use client";

import { Badge } from "@msp/ui/components/badge";
import Link from "next/link";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { competitionScopes, teamScopes, tenantPath } from "@/lib/workspace";
import { useCompetitionNames } from "./competitions/competitions-data";
import { useMyTeams } from "./teams/teams-data";

/**
 * The tenant workspace's first page: the organisation and the user's roles in it, tenant-wide and where else they are
 * held (S08 D20: "Team manager — Kisaasi Kestrels FC Senior Men", a link to the team; S09 D24: "Competition manager —
 * Metro League", a link to the competition).
 */
export default function TenantOverviewPage() {
  const { tenant } = useTenantWorkspace();
  const teams = useMyTeams(tenant.tenantId, teamScopes(tenant));
  const competitions = useCompetitionNames(tenant.tenantId, competitionScopes(tenant));
  const recordOf = (scopeType: string, id: string) =>
    scopeType === "TEAM"
      ? { name: teams.find((team) => team.id === id)?.name, path: `teams/${id}` }
      : scopeType === "COMPETITION"
        ? { name: competitions.find((competition) => competition.id === id)?.name, path: `competitions/${id}` }
        : null;

  const tenantWide = tenant.assignments.filter((assignment) => assignment.scopeType === "TENANT");
  const elsewhere = tenant.assignments.filter((assignment) => assignment.scopeType !== "TENANT");

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="text-2xl font-semibold">{tenant.displayName}</h1>
        {tenant.status === "ACTIVE" ? null : <Badge variant="outline">{humanizeCode(tenant.status)}</Badge>}
      </div>
      <p className="text-muted-foreground">
        {tenantWide.length > 0
          ? `Your roles: ${tenantWide.map((role) => humanizeCode(role.roleCode)).join(", ")}${elsewhere.length > 0 ? " across the organisation, and:" : ""}`
          : elsewhere.length > 0
            ? "Your roles:"
            : "Your roles: none"}
      </p>
      {elsewhere.length > 0 ? (
        <ul aria-label="Your roles for part of the organisation" className="grid gap-1">
          {elsewhere.map((role, index) => {
            const record = role.scopeId !== null ? recordOf(role.scopeType, role.scopeId) : null;
            return (
              // `me` lists each assignment once; the index keeps keys apart if it ever didn't.
              <li key={`${role.roleCode}-${role.scopeType}-${role.scopeId ?? ""}-${index}`}>
                {humanizeCode(role.roleCode)}
                {" — "}
                {record ? (
                  <Link
                    href={`${tenantPath(tenant.slug)}/${record.path}`}
                    className="font-medium underline underline-offset-4"
                  >
                    {record.name}
                  </Link>
                ) : (
                  `one ${humanizeCode(role.scopeType).toLowerCase()}`
                )}
              </li>
            );
          })}
        </ul>
      ) : null}
    </section>
  );
}
