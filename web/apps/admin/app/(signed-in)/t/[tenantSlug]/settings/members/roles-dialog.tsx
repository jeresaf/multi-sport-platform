"use client";

import { rolesAssignableAt } from "@msp/api-client/roles";
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@msp/ui/components/dialog";
import { Label } from "@msp/ui/components/label";
import { useMutation } from "@tanstack/react-query";
import { useState } from "react";
import { ConflictAlert } from "@/components/conflict-alert";
import { ProblemAlert } from "@/components/problem-alert";
import { call } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { ifMatch, isConcurrencyConflict } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useTeamNames } from "../../teams/teams-data";
import { ownerRole, useRefreshMembership, type Member } from "./members-data";
import { sameTeamRole, TeamRolesField, teamRoleLabel, type TeamRole } from "./team-roles-field";

const tenantRoles = rolesAssignableAt("TENANT");

/** A grant: tenant-wide when `teamId` is null, else at that team; `label` names it as the dialog shows it. */
export type RoleGrant = { roleCode: string; teamId: string | null; label: string };
export type RoleRevoke = { roleCode: string; assignmentId: string; label: string };
export type RoleChanges = { assign: RoleGrant[]; revoke: RoleRevoke[] };

/** The member's roles held at a team (S08 D14), each team named by `teamName`. */
export function heldTeamRoles(member: Member, teamName: (teamId: string) => string): TeamRole[] {
  return member.roles.flatMap((role) =>
    role.scopeType === "TEAM" && role.scopeId !== null
      ? [{ roleCode: role.roleCode, teamId: role.scopeId, name: teamName(role.scopeId) }]
      : [],
  );
}

/**
 * The roles to grant and to take away to go from the member's roles to the ones chosen: tenant-wide roles by code,
 * team roles by role and team (unchanged when `chosenTeamRoles` is left out). Roles at other scopes stay as they are.
 */
export function roleChanges(
  member: Member,
  chosen: ReadonlySet<string>,
  chosenTeamRoles?: readonly TeamRole[],
  teamName: (teamId: string) => string = () => "a team",
): RoleChanges {
  const heldTenantWide = member.roles.filter((role) => role.scopeType === "TENANT");
  const heldCodes = new Set(heldTenantWide.map((role) => role.roleCode));
  const heldAtTeams = heldTeamRoles(member, teamName);
  const keptAtTeams = chosenTeamRoles ?? heldAtTeams;
  const teamAssignment = (role: TeamRole) =>
    member.roles.find(
      (held) => held.scopeType === "TEAM" && held.roleCode === role.roleCode && held.scopeId === role.teamId,
    );
  return {
    assign: [
      ...tenantRoles
        .map((role) => role.code)
        .filter((code) => chosen.has(code) && !heldCodes.has(code))
        .map((roleCode) => ({ roleCode, teamId: null, label: humanizeCode(roleCode) })),
      ...keptAtTeams
        .filter((role) => !heldAtTeams.some((held) => sameTeamRole(held, role)))
        .map((role) => ({ roleCode: role.roleCode, teamId: role.teamId, label: teamRoleLabel(role.roleCode, role.name) })),
    ],
    revoke: [
      ...heldTenantWide
        .filter((role) => !chosen.has(role.roleCode))
        .map(({ roleCode, assignmentId }) => ({ roleCode, assignmentId, label: humanizeCode(roleCode) })),
      ...heldAtTeams
        .filter((held) => !keptAtTeams.some((role) => sameTeamRole(held, role)))
        .flatMap((held) => {
          const assignment = teamAssignment(held);
          return assignment
            ? [{ roleCode: held.roleCode, assignmentId: assignment.assignmentId, label: teamRoleLabel(held.roleCode, held.name) }]
            : [];
        }),
    ],
  };
}

/**
 * Changes a member's roles, tenant-wide and at teams (S08 D20). Each grant or removal is its own request, sent one after another with the
 * version the previous one returned; if one is refused, the ones before it stay and the dialog says which.
 */
export function RolesDialog({
  member,
  isOwner,
  isSelf,
  onOpenChange,
}: Readonly<{ member: Member; isOwner: boolean; isSelf: boolean; onOpenChange: (open: boolean) => void }>) {
  const { tenant, client, can } = useTenantWorkspace();
  const refresh = useRefreshMembership();
  const [chosen, setChosen] = useState(
    () => new Set(member.roles.filter((role) => role.scopeType === "TENANT").map((role) => role.roleCode)),
  );
  const [applied, setApplied] = useState<string[]>([]);
  // Team roles are kept by role and team; their names follow the team reads.
  const heldTeamIds = [...new Set(heldTeamRoles(member, () => "").map((role) => role.teamId))];
  const heldTeams = useTeamNames(tenant.tenantId, heldTeamIds, can("team.read"));
  const teamName = (teamId: string) => heldTeams.find((team) => team.id === teamId)?.name ?? "Loading team…";
  // What "Already saved" says: a name not known (yet) is "a team", not "Loading team…".
  const savedName = (teamId: string) => {
    const team = heldTeams.find((held) => held.id === teamId);
    return team?.known ? team.name : "a team";
  };
  const [chosenAtTeams, setChosenAtTeams] = useState<{ roleCode: string; teamId: string; name?: string }[]>(() =>
    heldTeamRoles(member, () => "").map(({ roleCode, teamId }) => ({ roleCode, teamId })),
  );
  const chosenTeamRoles: TeamRole[] = chosenAtTeams.map((role) => ({ ...role, name: role.name ?? teamName(role.teamId) }));
  const otherScopes = member.roles.filter((role) => role.scopeType !== "TENANT" && role.scopeType !== "TEAM");
  const changes = roleChanges(
    member,
    chosen,
    // A role added here carries its team's name from the search; one held before is named as the team read says.
    chosenAtTeams.map((role) => ({ ...role, name: role.name ?? savedName(role.teamId) })),
    savedName,
  );
  const unchanged = changes.assign.length === 0 && changes.revoke.length === 0;

  const save = useMutation({
    mutationFn: async ({ assign, revoke }: RoleChanges) => {
      const done: string[] = [];
      setApplied(done);
      let version = member.version;
      const path = { membershipId: member.membershipId };
      try {
        // Grants first: taking the last owner role away before another owner exists would be refused.
        for (const { roleCode, teamId, label } of assign) {
          const updated = await call(
            client.POST("/api/admin/v1/members/{membershipId}/roles", {
              params: { path, header: ifMatch(version) },
              body: teamId === null ? { roleCode } : { roleCode, scopeType: "TEAM", scopeId: teamId },
            }),
          );
          version = updated.version;
          done.push(`${label} granted`);
        }
        for (const { assignmentId, label } of revoke) {
          const updated = await call(
            client.POST("/api/admin/v1/members/{membershipId}/roles/{assignmentId}/revoke", {
              params: { path: { ...path, assignmentId }, header: ifMatch(version) },
            }),
          );
          version = updated.version;
          done.push(`${label} taken away`);
        }
      } finally {
        setApplied([...done]);
        await refresh();
      }
    },
    onSuccess: () => onOpenChange(false),
  });

  const alreadySaved = applied.length > 0 ? <p>Already saved: {applied.join(", ")}.</p> : null;
  const toggle = (code: string, on: boolean) =>
    setChosen((current) => {
      const next = new Set(current);
      if (on) {
        next.add(code);
      } else {
        next.delete(code);
      }
      return next;
    });

  return (
    <Dialog open onOpenChange={(open) => !save.isPending && onOpenChange(open)}>
      <DialogContent className="max-h-[90vh] overflow-y-auto">
        <form
          className="grid gap-4"
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            save.mutate(changes);
          }}
        >
          <DialogHeader>
            <DialogTitle>Roles of {member.email}</DialogTitle>
            <DialogDescription>
              Organisation-wide roles apply across the whole organisation; a team role applies to that team only.
              {isSelf ? (
                <>
                  {" "}
                  <strong>These are your own roles:</strong> taking one away takes away what it lets you do here.
                </>
              ) : null}
            </DialogDescription>
          </DialogHeader>
          {isConcurrencyConflict(save.error) ? (
            <ConflictAlert onReload={() => onOpenChange(false)}>{alreadySaved}</ConflictAlert>
          ) : save.isError ? (
            <ProblemAlert error={save.error}>{alreadySaved}</ProblemAlert>
          ) : null}
          <fieldset className="grid gap-1" disabled={save.isPending || save.isError}>
            <legend className="mb-2 text-sm font-medium">Organisation-wide roles</legend>
            {tenantRoles.map((role) => {
              const ownerOnly = role.code === ownerRole && !isOwner;
              const id = `role-${role.code}`;
              return (
                <div key={role.code} className="flex min-h-11 items-start gap-3 py-1">
                  <Checkbox
                    id={id}
                    className="mt-0.5"
                    checked={chosen.has(role.code)}
                    disabled={ownerOnly}
                    onCheckedChange={(checked) => toggle(role.code, checked === true)}
                    aria-describedby={`${id}-description`}
                  />
                  <div className="grid gap-0.5">
                    <Label htmlFor={id}>{humanizeCode(role.code)}</Label>
                    <p id={`${id}-description`} className="text-sm text-muted-foreground">
                      {ownerOnly ? "Only an owner can give or take away this role." : role.description}
                    </p>
                  </div>
                </div>
              );
            })}
          </fieldset>
          <TeamRolesField
            id="roles-team"
            value={chosenTeamRoles}
            disabled={save.isPending || save.isError}
            onAdd={(role) => setChosenAtTeams((current) => [...current, role])}
            onRemove={(role) => setChosenAtTeams((current) => current.filter((kept) => !sameTeamRole(kept, role)))}
          />
          {otherScopes.length > 0 ? (
            <p className="text-sm text-muted-foreground">
              Also holds {otherScopes.map((role) => humanizeCode(role.roleCode)).join(", ")} for part of the
              organisation; those roles can&apos;t be changed here yet.
            </p>
          ) : null}
          <DialogFooter>
            <Button variant="outline" disabled={save.isPending} onClick={() => onOpenChange(false)}>
              {save.isError ? "Close" : "Cancel"}
            </Button>
            {save.isError ? null : (
              <Button type="submit" disabled={unchanged || save.isPending}>
                {save.isPending ? "Saving…" : "Save roles"}
              </Button>
            )}
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
