"use client";

// A member's or an invitation's roles: tenant-wide ones as badges, each team role on its own line as "Team manager —
// Kisaasi Kestrels FC Senior Men" with a link to the team for those who can read it (S08 D20). Every word here is
// generic (AR-11).
import { Badge } from "@msp/ui/components/badge";
import Link from "next/link";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useTeamNames } from "../../teams/teams-data";

export type ListedRole = { roleCode: string; scopeType: string; scopeId: string | null };

/** The teams the roles are held at, each once, for one read of their names. */
export function teamIdsOf(roles: readonly ListedRole[]): string[] {
  return [...new Set(roles.flatMap((role) => (role.scopeType === "TEAM" && role.scopeId !== null ? [role.scopeId] : [])))];
}

/**
 * The team names of the roles shown on a page, read once per team (`useTeamNames`) when the user may read teams;
 * otherwise each is "Team (name not available)", as nothing would be answered.
 */
export function useRoleTeamNames(roles: readonly ListedRole[]): (teamId: string) => string {
  const { tenant, can } = useTenantWorkspace();
  const teams = useTeamNames(tenant.tenantId, teamIdsOf(roles), can("team.read"));
  return (teamId) => teams.find((team) => team.id === teamId)?.name ?? "Loading team…";
}

export function RoleList({
  roles,
  teamName,
}: Readonly<{ roles: readonly ListedRole[]; teamName: (teamId: string) => string }>) {
  const { tenant, can } = useTenantWorkspace();
  if (roles.length === 0) {
    return <span className="text-muted-foreground">No roles</span>;
  }
  const tenantWide = roles.filter((role) => role.scopeType === "TENANT");
  const elsewhere = roles.filter((role) => role.scopeType !== "TENANT");
  return (
    <div className="grid gap-1">
      {tenantWide.length > 0 ? (
        <div className="flex flex-wrap gap-1">
          {tenantWide.map((role) => (
            <Badge key={role.roleCode} variant="outline">
              {humanizeCode(role.roleCode)}
            </Badge>
          ))}
        </div>
      ) : null}
      {elsewhere.length > 0 ? (
        <ul className="grid gap-1 text-sm whitespace-normal" aria-label="Roles for part of the organisation">
          {elsewhere.map((role, index) => (
            <li key={`${role.roleCode}-${role.scopeType}-${role.scopeId ?? ""}-${index}`} className="break-words">
              {humanizeCode(role.roleCode)}
              {" — "}
              {role.scopeType === "TEAM" && role.scopeId !== null ? (
                can("team.read") ? (
                  <Link
                    href={`${tenantPath(tenant.slug)}/teams/${role.scopeId}`}
                    className="font-medium underline underline-offset-4"
                  >
                    {teamName(role.scopeId)}
                  </Link>
                ) : (
                  <span className="font-medium">{teamName(role.scopeId)}</span>
                )
              ) : (
                `one ${humanizeCode(role.scopeType).toLowerCase()}`
              )}
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
