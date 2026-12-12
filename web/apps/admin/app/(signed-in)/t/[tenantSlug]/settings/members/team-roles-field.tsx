"use client";

// Roles held at one team (S08 D14, D20), for the roles dialog and the invitation: the ones chosen, each with
// **Remove**, and a team found in the directory with **Add**. The roles offered are the catalogue's roles assignable
// at a team (today only Team manager); a choice of role appears only when there is more than one. Adding or removing
// takes away the button that did it: the focus moves to the search (after Add) or to the next role or the empty list
// (after Remove), and the change is announced. Every word here is generic (AR-11).
import { rolesAssignableAt } from "@msp/api-client/roles";
import { Button } from "@msp/ui/components/button";
import { Plus, X } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { SelectField } from "@/components/select-field";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { teamWithCategory } from "../../teams/membership-words";
import { useTeamChoices, type TeamListItem } from "../../teams/teams-data";

export const teamRoles = rolesAssignableAt("TEAM");

/** A role at one team; `name` is the team's name with its category, as shown. */
export type TeamRole = { roleCode: string; teamId: string; name: string };

/** "Team manager — Kisaasi Kestrels FC Senior Men". */
export function teamRoleLabel(roleCode: string, teamName: string): string {
  return `${humanizeCode(roleCode)} — ${teamName}`;
}

export function sameTeamRole(a: Pick<TeamRole, "roleCode" | "teamId">, b: Pick<TeamRole, "roleCode" | "teamId">) {
  return a.roleCode === b.roleCode && a.teamId === b.teamId;
}

type FocusAfter = { kind: "search" } | { kind: "row"; index: number } | null;

export function TeamRolesField({
  id,
  value,
  onAdd,
  onRemove,
  errors,
  disabled,
}: Readonly<{
  id: string;
  value: readonly TeamRole[];
  onAdd: (role: TeamRole) => void;
  onRemove: (role: TeamRole) => void;
  /** The server's refusal of one chosen role, by its place in `value`. */
  errors?: Readonly<Record<number, string | undefined>>;
  disabled?: boolean;
}>) {
  const { can } = useTenantWorkspace();
  const [roleCode, setRoleCode] = useState(teamRoles[0]?.code ?? "");
  const [team, setTeam] = useState<TeamListItem | null>(null);
  // A new key empties the search once a team is added.
  const [round, setRound] = useState(0);
  const [said, setSaid] = useState("");
  const focusAfter = useRef<FocusAfter>(null);
  const list = useRef<HTMLDivElement>(null);
  const searchId = `${id}-team-search`;

  useEffect(() => {
    const target = focusAfter.current;
    focusAfter.current = null;
    if (target?.kind === "search") {
      document.getElementById(searchId)?.focus();
    } else if (target?.kind === "row") {
      const removes = list.current?.querySelectorAll<HTMLButtonElement>("button[data-remove]") ?? [];
      (removes[Math.min(target.index, removes.length - 1)] ?? list.current)?.focus();
    }
  }, [value.length, round, searchId]);

  if (teamRoles.length === 0) {
    return null;
  }

  const add = () => {
    if (team) {
      const role = { roleCode, teamId: team.id, name: teamWithCategory(team) };
      focusAfter.current = { kind: "search" };
      onAdd(role);
      setTeam(null);
      setRound((current) => current + 1);
      setSaid(`${teamRoleLabel(role.roleCode, role.name)} added.`);
    }
  };
  const remove = (role: TeamRole, index: number) => {
    focusAfter.current = { kind: "row", index };
    onRemove(role);
    setSaid(`${teamRoleLabel(role.roleCode, role.name)} removed.`);
  };

  return (
    <fieldset className="grid gap-3" disabled={disabled}>
      <legend className="mb-2 text-sm font-medium">Roles for one team</legend>
      <p className="text-sm text-muted-foreground">
        {teamRoles.length === 1 ? `${humanizeCode(teamRoles[0]?.code ?? "")}: ${teamRoles[0]?.description} ` : null}A
        team role applies to that team only.
      </p>
      <p role="status" className="sr-only">
        {said}
      </p>
      <div ref={list} tabIndex={-1} className="rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring">
        {value.length > 0 ? (
          <ul className="grid gap-2" aria-label="Team roles chosen">
            {value.map((role, index) => {
              const label = teamRoleLabel(role.roleCode, role.name);
              const roleError = errors?.[index];
              const errorId = `${id}-role-${index}-error`;
              return (
                <li key={`${role.roleCode}-${role.teamId}`} className="grid gap-1">
                  <div className="flex min-h-11 flex-wrap items-center gap-2">
                    <span className="text-sm font-medium break-words">{label}</span>
                    <Button
                      type="button"
                      variant="outline"
                      data-remove
                      aria-label={`Remove ${label}`}
                      aria-describedby={roleError ? errorId : undefined}
                      onClick={() => remove(role, index)}
                    >
                      <X aria-hidden="true" />
                      Remove
                    </Button>
                  </div>
                  {roleError ? (
                    <p id={errorId} role="alert" className="text-sm text-destructive">
                      {roleError}
                    </p>
                  ) : null}
                </li>
              );
            })}
          </ul>
        ) : (
          <p className="text-sm">No team roles.</p>
        )}
      </div>
      {teamRoles.length > 1 ? (
        <SelectField id={`${id}-role`} label="Role" value={roleCode} onChange={(event) => setRoleCode(event.target.value)}>
          {teamRoles.map((role) => (
            <option key={role.code} value={role.code}>
              {humanizeCode(role.code)}
            </option>
          ))}
        </SelectField>
      ) : null}
      <RecordSearchField<TeamListItem>
        key={round}
        id={`${id}-team`}
        noun="team"
        legend="Team"
        hint="Archived teams can't be chosen."
        value={team?.id ?? ""}
        onChange={(_, chosen) => setTeam(chosen)}
        canSearch={can("team.read")}
        noAccess="Choosing a team needs access to the teams."
        useChoices={useTeamChoices}
        nameOf={teamWithCategory}
        describe={(item) => ({
          facts: item.organisation?.displayName ?? "Independent team",
          unavailable:
            item.status === "ARCHIVED"
              ? "Archived: it can't be given a role."
              : value.some((role) => sameTeamRole(role, { roleCode, teamId: item.id }))
                ? `Already chosen as ${humanizeCode(roleCode)}.`
                : null,
        })}
        clearLabel="No team"
        chosenMessage={(name) => `${name} chosen.`}
      />
      <div>
        <Button type="button" variant="outline" disabled={team === null} onClick={add}>
          <Plus aria-hidden="true" />
          {team ? `Add ${teamRoleLabel(roleCode, teamWithCategory(team))}` : "Add team role"}
        </Button>
      </div>
    </fieldset>
  );
}
