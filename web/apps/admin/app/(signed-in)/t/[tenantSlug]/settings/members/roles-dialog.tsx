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
import { useCompetitionNames } from "../../competitions/competitions-data";
import { useTeamNames } from "../../teams/teams-data";
import { ownerRole, useRefreshMembership, type Member } from "./members-data";
import {
  isRoleScope,
  roleScopes,
  sameScopedRole,
  ScopedRolesField,
  scopedRoleLabel,
  type RoleScope,
  type ScopedRole,
} from "./scoped-roles-field";

const tenantRoles = rolesAssignableAt("TENANT");

/** A grant: tenant-wide when `scope` is null, else at that record; `label` names it as the dialog shows it. */
export type RoleGrant = { roleCode: string; scope: { type: RoleScope; id: string } | null; label: string };
export type RoleRevoke = { roleCode: string; assignmentId: string; label: string };
export type RoleChanges = { assign: RoleGrant[]; revoke: RoleRevoke[] };

/** Names a record a role is held at (a team or a competition). */
export type ScopeName = (scopeType: RoleScope, scopeId: string) => string;

/** The member's roles held at a team or a competition (S08 D14, S09 D24), each record named by `nameOf`. */
export function heldScopedRoles(member: Member, nameOf: ScopeName): ScopedRole[] {
  return member.roles.flatMap((role) =>
    isRoleScope(role.scopeType) && role.scopeId !== null
      ? [{ roleCode: role.roleCode, scopeType: role.scopeType, scopeId: role.scopeId, name: nameOf(role.scopeType, role.scopeId) }]
      : [],
  );
}

/**
 * The roles to grant and to take away to go from the member's roles to the ones chosen: tenant-wide roles by code,
 * roles at a team or a competition by role and record (unchanged when `chosenScoped` is left out).
 */
export function roleChanges(
  member: Member,
  chosen: ReadonlySet<string>,
  chosenScoped?: readonly ScopedRole[],
  nameOf: ScopeName = (scopeType) => `a ${scopeType.toLowerCase()}`,
): RoleChanges {
  const heldTenantWide = member.roles.filter((role) => role.scopeType === "TENANT");
  const heldCodes = new Set(heldTenantWide.map((role) => role.roleCode));
  const heldScoped = heldScopedRoles(member, nameOf);
  const kept = chosenScoped ?? heldScoped;
  const assignment = (role: ScopedRole) =>
    member.roles.find(
      (held) => held.scopeType === role.scopeType && held.roleCode === role.roleCode && held.scopeId === role.scopeId,
    );
  return {
    assign: [
      ...tenantRoles
        .map((role) => role.code)
        .filter((code) => chosen.has(code) && !heldCodes.has(code))
        .map((roleCode) => ({ roleCode, scope: null, label: humanizeCode(roleCode) })),
      ...kept
        .filter((role) => !heldScoped.some((held) => sameScopedRole(held, role)))
        .map((role) => ({
          roleCode: role.roleCode,
          scope: { type: role.scopeType, id: role.scopeId },
          label: scopedRoleLabel(role.roleCode, role.name),
        })),
    ],
    revoke: [
      ...heldTenantWide
        .filter((role) => !chosen.has(role.roleCode))
        .map(({ roleCode, assignmentId }) => ({ roleCode, assignmentId, label: humanizeCode(roleCode) })),
      ...heldScoped
        .filter((held) => !kept.some((role) => sameScopedRole(held, role)))
        .flatMap((held) => {
          const found = assignment(held);
          return found
            ? [{ roleCode: held.roleCode, assignmentId: found.assignmentId, label: scopedRoleLabel(held.roleCode, held.name) }]
            : [];
        }),
    ],
  };
}

/**
 * Changes a member's roles, tenant-wide and at teams or competitions (S08 D20, S09 D24). Each grant or removal is its own request, sent one after another with the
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
  // Roles at a team or a competition are kept by role and record; their names follow the records' reads.
  const heldIds = (scopeType: RoleScope) => [
    ...new Set(
      heldScopedRoles(member, () => "")
        .filter((role) => role.scopeType === scopeType)
        .map((role) => role.scopeId),
    ),
  ];
  const heldTeams = useTeamNames(tenant.tenantId, heldIds("TEAM"), can("team.read"));
  const heldCompetitions = useCompetitionNames(tenant.tenantId, heldIds("COMPETITION"), can("competition.read"));
  const named = (scopeType: RoleScope, scopeId: string) =>
    (scopeType === "TEAM" ? heldTeams : heldCompetitions).find((record) => record.id === scopeId);
  const recordName: ScopeName = (scopeType, scopeId) =>
    named(scopeType, scopeId)?.name ?? `Loading ${scopeType.toLowerCase()}…`;
  // What "Already saved" says: a name not known (yet) is "a team", not "Loading team…".
  const savedName: ScopeName = (scopeType, scopeId) => {
    const record = named(scopeType, scopeId);
    return record?.known ? record.name : `a ${scopeType.toLowerCase()}`;
  };
  const [chosenScoped, setChosenScoped] = useState<(Omit<ScopedRole, "name"> & { name?: string })[]>(() =>
    heldScopedRoles(member, () => "").map(({ roleCode, scopeType, scopeId }) => ({ roleCode, scopeType, scopeId })),
  );
  const chosenRoles: ScopedRole[] = chosenScoped.map((role) => ({
    ...role,
    name: role.name ?? recordName(role.scopeType, role.scopeId),
  }));
  const otherScopes = member.roles.filter((role) => role.scopeType !== "TENANT" && !isRoleScope(role.scopeType));
  const changes = roleChanges(
    member,
    chosen,
    // A role added here carries its record's name from the search; one held before is named as the record's read says.
    chosenScoped.map((role) => ({ ...role, name: role.name ?? savedName(role.scopeType, role.scopeId) })),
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
        for (const { roleCode, scope, label } of assign) {
          const updated = await call(
            client.POST("/api/admin/v1/members/{membershipId}/roles", {
              params: { path, header: ifMatch(version) },
              body: scope === null ? { roleCode } : { roleCode, scopeType: scope.type, scopeId: scope.id },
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
              Organisation-wide roles apply across the whole organisation; a team or competition role applies to that
              team or competition only.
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
          {roleScopes.map((scope) => (
            <ScopedRolesField
              key={scope}
              scope={scope}
              id={`roles-${scope.toLowerCase()}`}
              value={chosenRoles}
              disabled={save.isPending || save.isError}
              onAdd={(role) => setChosenScoped((current) => [...current, role])}
              onRemove={(role) => setChosenScoped((current) => current.filter((kept) => !sameScopedRole(kept, role)))}
            />
          ))}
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
