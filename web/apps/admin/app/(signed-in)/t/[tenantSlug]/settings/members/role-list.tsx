"use client";

// A member's or an invitation's roles: tenant-wide ones as badges, each role at a team or a competition on its own line
// as "Team manager — Kisaasi Kestrels FC Senior Men" or "Competition manager — Metro League", with a link to the record
// for those who can read it (S08 D20, S09 D24). Every word here is generic (AR-11).
import { Badge } from "@msp/ui/components/badge";
import Link from "next/link";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useCompetitionNames } from "../../competitions/competitions-data";
import { useTeamNames } from "../../teams/teams-data";
import type { ScopeName } from "./roles-dialog";
import { isRoleScope, type RoleScope } from "./scoped-roles-field";

export type ListedRole = { roleCode: string; scopeType: string; scopeId: string | null };

/** The records of one kind the roles are held at, each once, for one read of their names. */
export function scopeIdsOf(roles: readonly ListedRole[], scopeType: RoleScope): string[] {
  return [
    ...new Set(roles.flatMap((role) => (role.scopeType === scopeType && role.scopeId !== null ? [role.scopeId] : []))),
  ];
}

const readAction: Readonly<Record<RoleScope, string>> = { TEAM: "team.read", COMPETITION: "competition.read" };
const pathOf: Readonly<Record<RoleScope, string>> = { TEAM: "teams", COMPETITION: "competitions" };

/**
 * The names of the teams and competitions the roles shown on a page are held at, read once per record when the user may
 * read that kind; otherwise each is "Team (name not available)" or "Competition (name not available)", as nothing would
 * be answered.
 */
export function useRoleNames(roles: readonly ListedRole[]): ScopeName {
  const { tenant, can } = useTenantWorkspace();
  const teams = useTeamNames(tenant.tenantId, scopeIdsOf(roles, "TEAM"), can("team.read"));
  const competitions = useCompetitionNames(tenant.tenantId, scopeIdsOf(roles, "COMPETITION"), can("competition.read"));
  return (scopeType, scopeId) =>
    (scopeType === "TEAM" ? teams : competitions).find((record) => record.id === scopeId)?.name ??
    `Loading ${scopeType.toLowerCase()}…`;
}

export function RoleList({ roles, nameOf }: Readonly<{ roles: readonly ListedRole[]; nameOf: ScopeName }>) {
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
          {elsewhere.map((role, index) => {
            const scopeType = role.scopeType;
            return (
              <li key={`${role.roleCode}-${scopeType}-${role.scopeId ?? ""}-${index}`} className="break-words">
                {humanizeCode(role.roleCode)}
                {" — "}
                {isRoleScope(scopeType) && role.scopeId !== null ? (
                  can(readAction[scopeType]) ? (
                    <Link
                      href={`${tenantPath(tenant.slug)}/${pathOf[scopeType]}/${role.scopeId}`}
                      className="font-medium underline underline-offset-4"
                    >
                      {nameOf(scopeType, role.scopeId)}
                    </Link>
                  ) : (
                    <span className="font-medium">{nameOf(scopeType, role.scopeId)}</span>
                  )
                ) : (
                  `one ${humanizeCode(scopeType).toLowerCase()}`
                )}
              </li>
            );
          })}
        </ul>
      ) : null}
    </div>
  );
}
