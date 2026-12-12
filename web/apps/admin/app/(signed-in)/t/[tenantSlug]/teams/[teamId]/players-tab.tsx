"use client";

import { Badge } from "@msp/ui/components/badge";
import { Button } from "@msp/ui/components/button";
import { UserPlus } from "lucide-react";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@msp/ui/components/dropdown-menu";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { MoreHorizontal } from "lucide-react";
import Link from "next/link";
import { useRef, useState } from "react";
import { Loading } from "@/components/loading";
import { AgeBadge } from "@/components/people/person-badges";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { formatDay } from "@/lib/entitlements";
import { todayIn, useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useSportLabels } from "../../people/[personId]/sport-labels";
import { actionAccess } from "@/lib/action-access";
import {
  addPlayerActions,
  endReasonLabels,
  playerMembershipActions,
  useTeamPlayers,
  type PlayerMembership,
} from "../players-data";
import type { Team } from "../teams-data";
import { recordDays } from "../membership-words";
import { MembershipDialog, type MembershipDialogKind } from "./membership-dialogs";

const menuLabels: Readonly<Record<MembershipDialogKind, string>> = {
  edit: "Edit",
  suspend: "Suspend",
  reinstate: "Reinstate",
  end: "End membership",
  void: "Mark as added in error",
};

const actionOf: Readonly<Record<MembershipDialogKind, string>> = {
  edit: playerMembershipActions.update,
  suspend: playerMembershipActions.suspend,
  reinstate: playerMembershipActions.reinstate,
  end: playerMembershipActions.end,
  void: playerMembershipActions.end,
};

/** The changes the state machine allows from a membership's status (D5; Q70 for a past one). */
function changesFor(membership: PlayerMembership): MembershipDialogKind[] {
  switch (membership.status) {
    case "ACTIVE":
      return ["edit", "suspend", "end"];
    case "SUSPENDED":
      return ["edit", "reinstate", "end"];
    case "ENDED":
      return membership.endReason === "ADDED_IN_ERROR" ? [] : ["void"];
  }
}

const noteId = "players-unavailable";
const addNoteId = "add-player-unavailable";
const pastHeadingId = "past-players";

/**
 * Players (S08 D17, D20): the open memberships (shirt number, then name, as the API sorts them) with position (named
 * from the team's variant's definition, AR-29), since when, loan and status; then **Past players** with their days and
 * end reason, void ones marked "Added in error". Each row's menu offers the moves its status allows to a holder of
 * the action; when the actions are only unavailable now (a read-only tenant), the menus are disabled with the reason.
 * A team's status never changes its memberships: a disbanded team's stay open, and the tab says so (D5).
 */
export function PlayersTab({ team }: Readonly<{ team: Team }>) {
  const { tenant, can, canTenantWide, unavailable } = useTenantWorkspace();
  const current = useTeamPlayers(team.id);
  const past = useTeamPlayers(team.id, true);
  const labels = useSportLabels([team.variant]);
  // The last day defaults to the tenant's today: the menus wait for its time zone, never showing a day in UTC first.
  const zone = useTenantTimeZoneOnceRead();
  const today = todayIn(zone.timeZone);
  const [open, setOpen] = useState<{ kind: MembershipDialogKind; membership: PlayerMembership } | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const ended = useRef(false);

  const kinds = Object.keys(actionOf) as MembershipDialogKind[];
  const allowed = (kind: MembershipDialogKind) => can(actionOf[kind]);
  const refusal = kinds.some(allowed) ? null : (kinds.map((kind) => unavailable(actionOf[kind])).find((reason) => reason) ?? null);
  const adding = actionAccess(addPlayerActions, can, unavailable);
  const addHref = `${tenantPath(tenant.slug)}/teams/${team.id}/players/new`;
  // A disbanded or archived team takes no new current members (D3); a past one can still be recorded.
  const addNote = team.status === "ARCHIVED" || team.status === "DISBANDED" ? " Only past players can be added." : "";
  const personHref = (membership: PlayerMembership) =>
    canTenantWide("person.read") ? `${tenantPath(tenant.slug)}/people/${membership.person.id}` : null;

  const menu = (membership: PlayerMembership) => {
    const offered = changesFor(membership).filter((kind) => allowed(kind) || refusal !== null);
    if (offered.length === 0) {
      return null;
    }
    const label = `Change ${membership.person.displayName}'s membership`;
    if (refusal !== null) {
      return (
        <Button variant="ghost" size="icon" aria-label={label} disabled aria-describedby={noteId}>
          <MoreHorizontal aria-hidden="true" />
        </Button>
      );
    }
    return (
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button variant="ghost" size="icon" aria-label={label} disabled={zone.isLoading}>
            <MoreHorizontal aria-hidden="true" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          {offered.map((kind) => (
            <DropdownMenuItem
              key={kind}
              variant={kind === "reinstate" || kind === "edit" ? "default" : "destructive"}
              onSelect={() => setOpen({ kind, membership })}
            >
              {menuLabels[kind]}
            </DropdownMenuItem>
          ))}
        </DropdownMenuContent>
      </DropdownMenu>
    );
  };

  const name = (membership: PlayerMembership) => {
    const href = personHref(membership);
    return (
      <span className="inline-flex flex-wrap items-center gap-2">
        {href ? (
          <Link href={href} className="break-words text-primary underline-offset-4 hover:underline">
            {membership.person.displayName}
          </Link>
        ) : (
          membership.person.displayName
        )}
        <AgeBadge ageStatus={membership.person.ageStatus} />
      </span>
    );
  };
  const position = (membership: PlayerMembership) =>
    membership.position ? labels.position(team.variant, membership.position) : "None";

  const currentItems = current.data?.items ?? [];
  const pastItems = past.data?.items ?? [];

  return (
    <>
      <p role="status" className="sr-only">
        {announcement}
      </p>
      {team.status === "DISBANDED" ? (
        <p className="rounded-md border bg-muted p-3 text-sm">
          {team.name} is disbanded. Its players stay members until each membership is ended.
        </p>
      ) : null}
      {refusal ? <UnavailableNote id={noteId} reason={refusal} /> : null}

      {adding.allowed ? (
        <div className="flex flex-wrap items-center gap-3">
          <Button asChild>
            <Link href={addHref}>
              <UserPlus aria-hidden="true" />
              Add player
            </Link>
          </Button>
          {addNote ? <span className="text-sm text-muted-foreground">{addNote.trim()}</span> : null}
        </div>
      ) : adding.reason ? (
        <div>
          <Button disabled aria-describedby={refusal ? noteId : addNoteId}>
            <UserPlus aria-hidden="true" />
            Add player
          </Button>
          {refusal ? null : <UnavailableNote id={addNoteId} reason={adding.reason} />}
        </div>
      ) : null}

      <ViewerSection title="Current players">
        {current.isPending ? <Loading /> : null}
        {current.isError ? <ProblemAlert error={current.error} /> : null}
        {current.isSuccess && currentItems.length === 0 ? (
          <p className="text-muted-foreground">{team.name} has no players yet.</p>
        ) : null}
        {currentItems.length > 0 ? (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead className="w-16">No.</TableHead>
                <TableHead>Player</TableHead>
                <TableHead className={wide}>Position</TableHead>
                <TableHead className={wide}>Since</TableHead>
                <TableHead className={wide}>Status</TableHead>
                <TableHead>
                  <span className="sr-only">Changes</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {currentItems.map((membership) => {
                const since = formatDay(membership.startDate);
                const status = (
                  <span className="inline-flex flex-wrap gap-2">
                    <StatusBadge status={membership.status} />
                    {membership.isLoan ? <Badge variant="outline">On loan</Badge> : null}
                  </span>
                );
                return (
                  <TableRow key={membership.id}>
                    <TableCell className="align-top font-medium tabular-nums">{membership.shirtNumber ?? ""}</TableCell>
                    <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                      <RowName
                        name={name(membership)}
                        details={[
                          ["Position", position(membership)],
                          ["Since", since],
                          ["Status", status],
                        ]}
                      />
                    </TableHead>
                    <TableCell className={`${wide} whitespace-normal`}>{position(membership)}</TableCell>
                    <TableCell className={wide}>{since}</TableCell>
                    <TableCell className={wide}>{status}</TableCell>
                    <TableCell className="w-12 text-right align-top">{menu(membership)}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        ) : null}
      </ViewerSection>

      <ViewerSection title="Past players" headingId={pastHeadingId}>
        {past.isPending ? <Loading /> : null}
        {past.isError ? <ProblemAlert error={past.error} /> : null}
        {past.isSuccess && pastItems.length === 0 ? <p className="text-muted-foreground">None</p> : null}
        {pastItems.length > 0 ? (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Player</TableHead>
                <TableHead className={wide}>Member</TableHead>
                <TableHead className={wide}>Why it ended</TableHead>
                <TableHead>
                  <span className="sr-only">Changes</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {pastItems.map((membership) => {
                const days = recordDays(membership);
                const reason = membership.endReason ? endReasonLabels[membership.endReason] : "None";
                return (
                  <TableRow key={membership.id}>
                    <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                      <RowName
                        name={name(membership)}
                        details={[
                          ["Member", days],
                          ["Why it ended", reason],
                        ]}
                      />
                    </TableHead>
                    <TableCell className={`${wide} whitespace-normal`}>{days}</TableCell>
                    <TableCell className={wide}>{reason}</TableCell>
                    <TableCell className="w-12 text-right align-top">{menu(membership)}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        ) : null}
      </ViewerSection>

      {open ? (
        <MembershipDialog
          kind={open.kind}
          teamId={team.id}
          variant={team.variant}
          membership={open.membership}
          today={today}
          onOpenChange={(value) => !value && setOpen(null)}
          onSaved={(message) => {
            // An ended membership leaves the current list, and a voided one loses its menu: the focus goes to Past players.
            ended.current = open.kind === "end" || open.kind === "void";
            setAnnouncement(message);
            setOpen(null);
          }}
          onCloseAutoFocus={(event) => {
            const target = ended.current ? document.getElementById(pastHeadingId) : null;
            ended.current = false;
            if (target) {
              event.preventDefault();
              target.focus();
            }
          }}
        />
      ) : null}
    </>
  );
}
