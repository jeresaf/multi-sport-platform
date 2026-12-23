"use client";

import { Button } from "@msp/ui/components/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@msp/ui/components/dropdown-menu";
import { Label } from "@msp/ui/components/label";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { Textarea } from "@msp/ui/components/textarea";
import { MoreHorizontal } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { ActionDialog, reasonMaxLength } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { formatDay } from "@/lib/entitlements";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { registrationStatusWords } from "../../competitions/[competitionId]/editions/registration-data";
import { rosterStatusWords } from "../../competitions/[competitionId]/editions/roster-data";
import type { Team } from "../teams-data";
import {
  teamMoveActions,
  teamMoveDescription,
  teamMovesFrom,
  useCompetitionEntries,
  useMoveTeamRegistration,
  useOpenEditions,
  useRegisterTeam,
  useReloadTeamEntries,
  type CompetitionEntry,
  type OpenEdition,
  type TeamDoorEdition,
  type TeamRegistrationMove,
} from "./competitions-data";

const registerActions = ["registration.create", "registration.submit"] as const;
const registerNoteId = "register-unavailable";
const moveNoteId = "registration-moves-unavailable";

const moveLabels: Readonly<Record<TeamRegistrationMove, string>> = { submit: "Submit", withdraw: "Withdraw" };

/** "Metro League 2027". */
function editionName(edition: TeamDoorEdition): string {
  return `${edition.competition.name} ${edition.label}`;
}

function editionDays(edition: TeamDoorEdition): string {
  return `${formatDay(edition.startDate)} to ${formatDay(edition.endDate)}`;
}

/**
 * Competitions & Rosters (S09 D21), the team's door: **Open for registration** lists the editions of the team's sport
 * whose registration is open, with **Register** where the team has no registration there (a draft, then submitted for
 * the competition's decision); **Entries** lists the team's registrations, newest first, with their status, the
 * decision's reason and, for an entrant, its roster (status and entries) linking to the roster's page, where the team
 * builds and submits it. Each row's menu offers Submit (a draft, while registration is open) and Withdraw, from the
 * version shown. Only an active or inactive team can register (D7); a read-only tenant disables the changes with the
 * reason; a holder of `registration.read` alone reads.
 */
export function CompetitionsTab({ team }: Readonly<{ team: Team }>) {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const entries = useCompetitionEntries(team.id);
  const open = useOpenEditions(team.id);
  const [registering, setRegistering] = useState<OpenEdition | null>(null);
  const [moving, setMoving] = useState<{ entry: CompetitionEntry; move: TeamRegistrationMove } | null>(null);
  const [announcement, setAnnouncement] = useState("");

  const offered = (action: string) => can(action) || unavailable(action) !== null;
  const registerOffered = registerActions.every(offered);
  const registerRefusal = registerActions.map((action) => (can(action) ? null : unavailable(action))).find(Boolean) ?? null;
  const teamRefusal = team.status === "ACTIVE" || team.status === "INACTIVE" ? null : "Only an active or inactive team can register.";
  const canRegister = registerActions.every(can) && teamRefusal === null;
  const moveRefusal =
    Object.values(teamMoveActions)
      .map((action) => (can(action) ? null : unavailable(action)))
      .find(Boolean) ?? null;
  const rosterLink = (rosterId: string) => `${tenantPath(tenant.slug)}/teams/${team.id}/rosters/${rosterId}`;

  return (
    <>
      <p role="status" className="sr-only">
        {announcement}
      </p>

      <ViewerSection title={`Open for registration${open.data ? ` (${open.data.items.length})` : ""}`} level={3}>
        {registerOffered && (registerRefusal || teamRefusal) ? (
          registerRefusal ? (
            <UnavailableNote id={registerNoteId} reason={registerRefusal} />
          ) : (
            <p id={registerNoteId} className="text-sm text-muted-foreground">
              {teamRefusal}
            </p>
          )
        ) : null}
        {open.isPending ? <Loading /> : null}
        {open.isError ? <ProblemAlert error={open.error} /> : null}
        {open.data && open.data.items.length === 0 ? (
          <p className="text-muted-foreground">{"No edition of the team's sport is open for registration."}</p>
        ) : null}
        {open.data && open.data.items.length > 0 ? (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Edition</TableHead>
                <TableHead className={wide}>Dates</TableHead>
                <TableHead className={wide}>Registration closes</TableHead>
                <TableHead>
                  <span className="sr-only">Registration</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {open.data.items.map((item) => {
                const closes = item.edition.registrationClosesOn ? formatDay(item.edition.registrationClosesOn) : "Not set";
                return (
                  <TableRow key={item.edition.id}>
                    <TableHead scope="row" className="h-auto py-2 align-top whitespace-normal">
                      <RowName
                        name={editionName(item.edition)}
                        details={[
                          ["Dates", editionDays(item.edition)],
                          ["Registration closes", closes],
                        ]}
                      />
                    </TableHead>
                    <TableCell className={wide}>{editionDays(item.edition)}</TableCell>
                    <TableCell className={wide}>{closes}</TableCell>
                    <TableCell className="text-right">
                      {item.registration ? (
                        <span className="text-sm text-muted-foreground">
                          {`Registered: ${registrationStatusWords[item.registration.status].toLowerCase()}`}
                        </span>
                      ) : registerOffered ? (
                        <Button
                          variant="outline"
                          aria-label={`Register for ${editionName(item.edition)}`}
                          onClick={() => setRegistering(item)}
                          {...(canRegister ? {} : { disabled: true, "aria-describedby": registerNoteId })}
                        >
                          Register
                        </Button>
                      ) : null}
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        ) : null}
      </ViewerSection>

      <ViewerSection title={`Entries${entries.data ? ` (${entries.data.items.length})` : ""}`} level={3}>
        {moveRefusal && entries.data?.items.some((entry) => teamMovesFrom(entry).length > 0) ? (
          <UnavailableNote id={moveNoteId} reason={moveRefusal} />
        ) : teamRefusal && entries.data?.items.some((entry) => teamMovesFrom(entry).includes("submit")) ? (
          // The API checks the team again on submit (D7): a draft of a suspended or disbanded team waits, withdrawable.
          <p id={moveNoteId} className="text-sm text-muted-foreground">
            {`${teamRefusal} A draft is submitted once the team is.`}
          </p>
        ) : null}
        {entries.isPending ? <Loading /> : null}
        {entries.isError ? <ProblemAlert error={entries.error} /> : null}
        {entries.data && entries.data.items.length === 0 ? (
          <p className="text-muted-foreground">No registrations yet: register for an edition above.</p>
        ) : null}
        {entries.data && entries.data.items.length > 0 ? (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Edition</TableHead>
                <TableHead>Status</TableHead>
                <TableHead className={wide}>Roster</TableHead>
                <TableHead>
                  <span className="sr-only">Changes</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {entries.data.items.map((entry) => {
                const name = editionName(entry.edition);
                const rosterWords = entry.roster
                  ? `${rosterStatusWords[entry.roster.status]}, ${entry.roster.activeEntries === 1 ? "1 entry" : `${entry.roster.activeEntries} entries`}`
                  : null;
                // The name starts with the words shown (WCAG 2.5.3) and says whose roster, for a list of links.
                const roster = entry.roster ? (
                  <Link
                    className="text-primary underline-offset-4 hover:underline"
                    href={rosterLink(entry.roster.id)}
                    aria-label={`${rosterWords}: ${name} roster`}
                  >
                    {rosterWords}
                  </Link>
                ) : (
                  <span className="text-muted-foreground">After approval</span>
                );
                const moves = teamMovesFrom(entry).filter((move) => offered(teamMoveActions[move]));
                const allowed = moves.filter(
                  (move) => can(teamMoveActions[move]) && !(move === "submit" && teamRefusal !== null),
                );
                return (
                  <TableRow key={entry.id}>
                    <TableHead scope="row" className="h-auto py-2 align-top whitespace-normal">
                      <RowName
                        name={name}
                        details={[
                          ["Dates", editionDays(entry.edition)],
                          ["Roster", roster],
                        ]}
                      />
                      {entry.edition.status === "CANCELLED" ? (
                        <p className="text-sm text-muted-foreground">The edition is cancelled.</p>
                      ) : null}
                    </TableHead>
                    <TableCell className="align-top whitespace-normal">
                      <div className="grid gap-1">
                        <StatusBadge status={entry.status} />
                        {entry.decisionReason ? (
                          <p className="max-w-80 text-sm break-words text-muted-foreground">{entry.decisionReason}</p>
                        ) : null}
                      </div>
                    </TableCell>
                    <TableCell className={`${wide} align-top`}>{roster}</TableCell>
                    <TableCell className="w-12 text-right align-top">
                      {moves.length > 0 ? (
                        <DropdownMenu>
                          <DropdownMenuTrigger asChild>
                            <Button
                              variant="ghost"
                              size="icon"
                              aria-label={`${name} registration`}
                              {...(allowed.length > 0 ? {} : { disabled: true, "aria-describedby": moveNoteId })}
                            >
                              <MoreHorizontal aria-hidden="true" />
                            </Button>
                          </DropdownMenuTrigger>
                          <DropdownMenuContent align="end">
                            {allowed.map((move) => (
                              <DropdownMenuItem key={move} onSelect={() => setMoving({ entry, move })}>
                                {moveLabels[move]}
                              </DropdownMenuItem>
                            ))}
                          </DropdownMenuContent>
                        </DropdownMenu>
                      ) : null}
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        ) : null}
      </ViewerSection>

      {registering ? (
        <RegisterDialog
          team={team}
          edition={registering}
          onOpenChange={(value) => !value && setRegistering(null)}
          onSaved={(message) => {
            setAnnouncement(message);
            setRegistering(null);
          }}
        />
      ) : null}
      {moving ? (
        <MoveDialog
          team={team}
          entry={moving.entry}
          move={moving.move}
          onOpenChange={(value) => !value && setMoving(null)}
          onSaved={(message) => {
            setAnnouncement(message);
            setMoving(null);
          }}
        />
      ) : null}
    </>
  );
}

type DialogHandlers = Readonly<{ onOpenChange: (open: boolean) => void; onSaved: (message: string) => void }>;

/**
 * Registers the team: a draft, then submitted for the competition's decision, with an optional internal note. When
 * the submit is refused, the draft stays: the dialog says so and the draft can be submitted from Entries.
 */
function RegisterDialog({ team, edition, onOpenChange, onSaved }: DialogHandlers & Readonly<{ team: Team; edition: OpenEdition }>) {
  const register = useRegisterTeam(team.id);
  const [note, setNote] = useState("");
  const name = editionName(edition.edition);
  const draftKept = register.data?.submitRefusal ? register.data.submitRefusal : null;
  const error = register.error ?? draftKept;
  return (
    <CommandDialog
      title={`Register: ${name}`}
      description={`${team.name} applies to ${name}. The competition then approves the registration, puts it on the waiting list or rejects it.`}
      submitLabel="Register"
      pending={register.isPending}
      error={error}
      showAlert={error !== null}
      confirmDisabled={draftKept !== null}
      errorDetail={
        draftKept !== null ? "The registration is saved as a draft: submit it from Entries while registration is open." : undefined
      }
      onSubmit={() =>
        register.mutate(
          { editionId: edition.edition.id, note: note.trim() || null },
          {
            onSuccess: ({ submitRefusal }) => {
              if (!submitRefusal) {
                onSaved(`${team.name} registered for ${name}: waiting for the competition's decision.`);
              }
            },
          },
        )
      }
      onOpenChange={onOpenChange}
    >
      <div className="grid gap-2">
        <Label htmlFor="register-note">Note (optional)</Label>
        <Textarea
          id="register-note"
          maxLength={reasonMaxLength}
          aria-describedby="register-note-hint"
          value={note}
          onChange={(event) => setNote(event.target.value)}
        />
        <p id="register-note-hint" className="text-sm text-muted-foreground">
          {"For the organisation's staff only. Don't include personal details."}
        </p>
      </div>
    </CommandDialog>
  );
}

/** Submits or withdraws a registration from the version the row showed (`If-Match`). */
function MoveDialog({
  team,
  entry,
  move,
  onOpenChange,
  onSaved,
}: DialogHandlers & Readonly<{ team: Team; entry: CompetitionEntry; move: TeamRegistrationMove }>) {
  const [opened] = useState(() => ({ id: entry.id, version: entry.version }));
  const change = useMoveTeamRegistration(team.id, opened);
  const reload = useReloadTeamEntries(team.id);
  const name = editionName(entry.edition);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`${moveLabels[move]}: ${name}`}
      description={teamMoveDescription(entry, move, team.name)}
      confirmLabel={moveLabels[move]}
      destructive={move === "withdraw"}
      pending={change.isPending}
      error={change.error}
      onConfirm={() =>
        change.mutate(move, {
          onSuccess: () =>
            onSaved(move === "submit" ? `${team.name}'s registration for ${name} submitted.` : `${team.name} withdrawn from ${name}.`),
        })
      }
      onReload={() => {
        reload();
        onOpenChange(false);
      }}
    />
  );
}
