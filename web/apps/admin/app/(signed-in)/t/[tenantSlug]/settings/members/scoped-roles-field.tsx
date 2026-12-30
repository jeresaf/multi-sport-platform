"use client";

// Roles held at one record (S08 D14, D20; S09 D21, D24), for the roles dialog and the invitation: one field per kind of
// record a role can be held at (a team, a competition), each with the ones chosen, each with **Remove**, and a record
// found in its directory with **Add**. The roles offered are the catalogue's roles assignable at that kind (at a team:
// Team manager; at a competition: Competition manager, Results officer, Scorer, Data entry); a choice of role appears
// only when there is more than one, the chosen role's description under it. Adding or removing takes
// away the button that did it: the focus moves to the search (after Add) or to the next role or the empty list (after
// Remove), and the change is announced. Every word here is generic (AR-11).
import { rolesAssignableAt } from "@msp/api-client/roles";
import { Button } from "@msp/ui/components/button";
import type { UseQueryResult } from "@tanstack/react-query";
import { Plus, X } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { SelectField } from "@/components/select-field";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useCompetitionChoices, type CompetitionListItem } from "../../competitions/competitions-data";
import { teamWithCategory } from "../../teams/membership-words";
import { useTeamChoices, type TeamListItem } from "../../teams/teams-data";

/** The kinds of record a role can be held at besides the whole tenant. */
export type RoleScope = "TEAM" | "COMPETITION";
export const roleScopes: readonly RoleScope[] = ["TEAM", "COMPETITION"];

/** A role at one record; `name` is the record's name as shown (a team's with its category). */
export type ScopedRole = { roleCode: string; scopeType: RoleScope; scopeId: string; name: string };

/** "Team manager — Kisaasi Kestrels FC Senior Men", "Competition manager — Metro League". */
export function scopedRoleLabel(roleCode: string, name: string): string {
  return `${humanizeCode(roleCode)} — ${name}`;
}

type RoleKey = Pick<ScopedRole, "roleCode" | "scopeType" | "scopeId">;

export function sameScopedRole(a: RoleKey, b: RoleKey) {
  return a.roleCode === b.roleCode && a.scopeType === b.scopeType && a.scopeId === b.scopeId;
}

export function isRoleScope(scopeType: string): scopeType is RoleScope {
  return (roleScopes as readonly string[]).includes(scopeType);
}

type Found = { id: string; status: string };

/** What a field says and searches for one kind of record. */
type ScopeWords<T extends Found> = {
  /** "team": the record's noun. */
  noun: string;
  legend: string;
  /** "A team role applies to that team only." */
  applies: string;
  readAction: string;
  noAccess: string;
  hint: string;
  /** What the search matches. */
  placeholder: string;
  useChoices: (q: string) => UseQueryResult<{ items: readonly T[] }>;
  nameOf: (item: T) => string;
  facts: (item: T) => string;
  /** Why a found record can't take a role (null: it can). */
  refusal: (item: T) => string | null;
};

const teamWords: ScopeWords<TeamListItem> = {
  noun: "team",
  legend: "Roles for one team",
  applies: "A team role applies to that team only.",
  readAction: "team.read",
  noAccess: "Choosing a team needs access to the teams.",
  // The directory leaves archived teams out (no `status` asked); the server refuses one anyway (`ExistsAsync`).
  hint: "Archived teams aren't listed.",
  placeholder: "Name, alias or identifier",
  useChoices: useTeamChoices,
  nameOf: teamWithCategory,
  facts: (item) => item.organisation?.displayName ?? "Independent team",
  refusal: () => null,
};

const competitionWords: ScopeWords<CompetitionListItem> = {
  noun: "competition",
  legend: "Roles for one competition",
  applies: "A competition role applies to that competition only.",
  readAction: "competition.read",
  noAccess: "Choosing a competition needs access to the competitions.",
  hint: "An archived competition takes no new role.",
  // The competitions' search reads the name only.
  placeholder: "Name",
  useChoices: useCompetitionChoices,
  nameOf: (item) => item.name,
  facts: (item) => (item.currentEdition ? `Current edition: ${item.currentEdition.label}` : "No edition yet"),
  // A competition that is archived doesn't exist for roles (T1b: `CompetitionScopeChain`), so it can't be chosen.
  refusal: (item) => (item.status === "ARCHIVED" ? "Archived: unarchive it to give a role there." : null),
};

export function ScopedRolesField({
  scope,
  ...props
}: Readonly<{
  scope: RoleScope;
  id: string;
  /** Every role chosen, of every kind: the field shows its own kind's. */
  value: readonly ScopedRole[];
  onAdd: (role: ScopedRole) => void;
  onRemove: (role: ScopedRole) => void;
  /** The server's refusal of one chosen role. */
  errorOf?: (role: ScopedRole) => string | undefined;
  disabled?: boolean;
}>) {
  return scope === "TEAM" ? (
    <RolesField scope={scope} words={teamWords} {...props} />
  ) : (
    <RolesField scope={scope} words={competitionWords} {...props} />
  );
}

type FocusAfter = { kind: "search" } | { kind: "row"; index: number } | null;

function RolesField<T extends Found>({
  scope,
  words,
  id,
  value: all,
  onAdd,
  onRemove,
  errorOf,
  disabled,
}: Readonly<{
  scope: RoleScope;
  words: ScopeWords<T>;
  id: string;
  value: readonly ScopedRole[];
  onAdd: (role: ScopedRole) => void;
  onRemove: (role: ScopedRole) => void;
  errorOf?: (role: ScopedRole) => string | undefined;
  disabled?: boolean;
}>) {
  const { can } = useTenantWorkspace();
  const roles = rolesAssignableAt(scope);
  const value = all.filter((role) => role.scopeType === scope);
  const [roleCode, setRoleCode] = useState(roles[0]?.code ?? "");
  const [record, setRecord] = useState<T | null>(null);
  // A new key empties the search once a record is added.
  const [round, setRound] = useState(0);
  const [said, setSaid] = useState("");
  const focusAfter = useRef<FocusAfter>(null);
  const list = useRef<HTMLDivElement>(null);
  const searchId = `${id}-${words.noun}-search`;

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

  if (roles.length === 0) {
    return null;
  }

  // The search refuses a record that already has the role; the role may be changed after the record is chosen.
  const isHeld = (id: string) => value.some((role) => sameScopedRole(role, { roleCode, scopeType: scope, scopeId: id }));
  const held = record !== null && isHeld(record.id);
  const add = () => {
    if (record && !held) {
      const role: ScopedRole = { roleCode, scopeType: scope, scopeId: record.id, name: words.nameOf(record) };
      focusAfter.current = { kind: "search" };
      onAdd(role);
      setRecord(null);
      setRound((current) => current + 1);
      setSaid(`${scopedRoleLabel(role.roleCode, role.name)} added.`);
    }
  };
  const remove = (role: ScopedRole, index: number) => {
    focusAfter.current = { kind: "row", index };
    onRemove(role);
    setSaid(`${scopedRoleLabel(role.roleCode, role.name)} removed.`);
  };

  return (
    <fieldset className="grid gap-3" disabled={disabled}>
      <legend className="mb-2 text-sm font-medium">{words.legend}</legend>
      <p className="text-sm text-muted-foreground">
        {roles.length === 1 ? `${humanizeCode(roles[0]?.code ?? "")}: ${roles[0]?.description} ` : null}
        {words.applies}
      </p>
      <p role="status" className="sr-only">
        {said}
      </p>
      <div ref={list} tabIndex={-1} className="rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring">
        {value.length > 0 ? (
          <ul className="grid gap-2" aria-label={`${humanizeCode(scope)} roles chosen`}>
            {value.map((role, index) => {
              const label = scopedRoleLabel(role.roleCode, role.name);
              const roleError = errorOf?.(role);
              const errorId = `${id}-role-${index}-error`;
              return (
                <li key={`${role.roleCode}-${role.scopeId}`} className="grid gap-1">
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
          <p className="text-sm">{`No ${words.noun} roles.`}</p>
        )}
      </div>
      {roles.length > 1 ? (
        <SelectField
          id={`${id}-role`}
          label="Role"
          hint={roles.find((role) => role.code === roleCode)?.description}
          value={roleCode}
          onChange={(event) => setRoleCode(event.target.value)}
        >
          {roles.map((role) => (
            <option key={role.code} value={role.code}>
              {humanizeCode(role.code)}
            </option>
          ))}
        </SelectField>
      ) : null}
      <RecordSearchField<T>
        key={round}
        id={`${id}-${words.noun}`}
        noun={words.noun}
        legend={humanizeCode(scope)}
        hint={words.hint}
        value={record?.id ?? ""}
        onChange={(_, chosen) => setRecord(chosen)}
        canSearch={can(words.readAction)}
        noAccess={words.noAccess}
        placeholder={words.placeholder}
        useChoices={words.useChoices}
        nameOf={words.nameOf}
        describe={(item) => ({
          facts: words.facts(item),
          unavailable:
            words.refusal(item) ??
            (isHeld(item.id)
              ? `Already chosen as ${humanizeCode(roleCode)}.`
              : null),
        })}
        clearLabel={`No ${words.noun}`}
        chosenMessage={(name) => `${name} chosen.`}
      />
      <div>
        <Button
          type="button"
          variant="outline"
          disabled={record === null || held}
          aria-describedby={held ? `${id}-${words.noun}-held` : undefined}
          onClick={add}
        >
          <Plus aria-hidden="true" />
          {record ? `Add ${scopedRoleLabel(roleCode, words.nameOf(record))}` : `Add ${words.noun} role`}
        </Button>
        {held ? (
          <p id={`${id}-${words.noun}-held`} role="status" className="mt-1 text-sm text-muted-foreground">
            Already chosen as {humanizeCode(roleCode)}.
          </p>
        ) : null}
      </div>
    </fieldset>
  );
}
