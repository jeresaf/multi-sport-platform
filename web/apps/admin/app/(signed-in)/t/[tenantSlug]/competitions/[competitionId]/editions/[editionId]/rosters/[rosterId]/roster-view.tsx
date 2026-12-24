"use client";

// A roster (S09 D9, D10, D11, D21), the same on each door: the entrant's team, the roster's status with the decisions
// the door's capabilities allow (approve, return, lock, reopen: the competition's), the limits from the edition's rules,
// and its active entries by number with their position in the sport definition's words and their eligibility (the
// result, its reasons in words, an override). While the roster is a draft or reopened, the editor adds the team's
// players, changes an entry's number and position, removes an entry with a reason and submits the roster; once
// submitted it reads. **Check eligibility again** evaluates every active entry; an entry's **Override** takes a reason.
// Removed entries are listed with their day and reason; the history is a dialog. A read-only tenant, an archived
// competition, a cancelled edition or an entrant no longer entered disables the changes with the reason; a viewer reads.
import type { components } from "@msp/api-client";
import { Button } from "@msp/ui/components/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@msp/ui/components/dropdown-menu";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import {
  CircleCheck,
  CircleDashed,
  CircleX,
  History,
  MoreHorizontal,
  Plus,
  RefreshCw,
  Send,
  ShieldCheck,
  TriangleAlert,
} from "lucide-react";
import { useState, type ReactNode } from "react";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { Facts, RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { formatDay } from "@/lib/entitlements";
import { formatDateTime, useTenantTimeZone } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useSportLabels } from "../../../../../../people/[personId]/sport-labels";
import {
  eligibilityWords,
  overrideRefusal,
  reasonWords,
  rosterMoves,
  rosterMovesFrom,
  type EligibilityStatus,
  type EntryEligibility,
  type Roster,
  type RosterEntry,
  type RosterMove,
} from "../../../roster-data";
import {
  editorActions,
  isFull,
  shortfallNote,
  takesEntries,
  useDoorRecheck,
  type RosterDoor,
} from "../../../roster-editor-data";
import { OverrideDialog, RosterHistoryDialog, RosterMoveDialog } from "./roster-dialogs";
import { AddPlayersDialog, EditEntryDialog, RemoveEntryDialog, SubmitRosterDialog } from "./roster-editor-dialogs";

const noteId = "roster-note";
const addNoteId = "roster-add-note";
const submitNoteId = "roster-submit-note";
const changeActions = [
  ...Object.values(rosterMoves).map((words) => words.action),
  ...Object.values(editorActions),
  "roster.eligibility.recheck",
  "roster.eligibility.override",
];

type Open =
  | { kind: "move"; move: RosterMove }
  | { kind: "override"; entry: RosterEntry }
  | { kind: "history" }
  | { kind: "add" }
  | { kind: "edit"; entry: RosterEntry }
  | { kind: "remove"; entry: RosterEntry }
  | { kind: "submit" };

export type RosterViewProps = Readonly<{
  door: RosterDoor;
  roster: Roster;
  /** The edition's status, as the door reads it: a cancelled edition's roster takes no change. */
  editionStatus: components["schemas"]["EditionStatus"];
  /** The competition's sport: positions in its definition's words, and the editor's choices. Unknown until read. */
  variant: string | undefined;
  /** Above the heading: the competition and the edition. */
  context: string;
  back: ReactNode;
  /** Why the roster takes no change (an archived competition, a cancelled edition, an entrant gone), or null. */
  closed: string | null;
  /** False until everything `closed` depends on is read: the changes wait for it. */
  loaded: boolean;
  /** The door's own refusals (a read that failed), under the header's buttons. */
  alerts?: ReactNode;
}>;

export function RosterView({ door, roster: data, editionStatus, variant, context, back, closed, loaded, alerts }: RosterViewProps) {
  const { can, unavailable } = useTenantWorkspace();
  const recheck = useDoorRecheck(door, data.id);
  // The competition's decisions (approve, return, lock, reopen, override) are taken on its door only: the team's door
  // builds and submits.
  const decides = door.kind === "competition";
  const labels = useSportLabels(variant ? [variant] : []);
  const timeZone = useTenantTimeZone();
  const [open, setOpen] = useState<Open | null>(null);
  const [announcement, setAnnouncement] = useState("");

  // A read-only tenant's or a missing entitlement's refusal, said once for whichever changes it disables.
  const refusal = changeActions.map((action) => (can(action) ? null : unavailable(action))).find((reason) => reason) ?? null;
  const note = refusal ?? closed;
  const held = (action: string) => can(action) && loaded && closed === null;
  const offered = (action: string) => can(action) || unavailable(action) !== null;
  const disabled = (action: string) =>
    held(action) ? {} : { disabled: true, ...(note ? { "aria-describedby": noteId } : {}) };
  const moves = decides
    ? rosterMovesFrom(data, { status: editionStatus }).filter((move) => offered(rosterMoves[move].action))
    : [];
  const position = (code: string | null) => (code === null ? "—" : variant ? labels.position(variant, code) : code);
  const canOverride = decides && held("roster.eligibility.override");

  const editing = takesEntries(data);
  const full = isFull(data);
  const shortfall = shortfallNote(data);
  const canEdit = editing && variant !== undefined && held(editorActions.update);
  const canRemove = editing && held(editorActions.remove);
  // The editor's buttons: disabled with the page's note, or with their own (a full roster, one too small to submit).
  // Adding reads the team's players first: it needs both actions.
  const canAdd = held(editorActions.add) && held(editorActions.candidates);
  const addState =
    canAdd && variant !== undefined
      ? full
        ? { disabled: true, "aria-describedby": addNoteId }
        : {}
      : disabled(held(editorActions.add) ? editorActions.candidates : editorActions.add);
  const submitState = held(editorActions.submit)
    ? shortfall
      ? { disabled: true, "aria-describedby": submitNoteId }
      : {}
    : disabled(editorActions.submit);
  const readOnlyNote =
    !editing && offered(editorActions.add)
      ? data.status === "SUBMITTED"
        ? "Submitted: entries change again if the competition returns the roster."
        : "Entries change only if the competition reopens the roster."
      : null;

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <p role="status" className="sr-only">
        {announcement}
      </p>
      <header className="grid gap-3">
        {back}
        <div className="grid min-w-0 gap-2">
          <p className="text-sm text-muted-foreground break-words">{context}</p>
          <h1 className="text-2xl font-semibold break-words">{data.team.name}: roster</h1>
          <div className="flex flex-wrap items-center gap-2">
            <StatusBadge status={data.status} />
            <span className="text-muted-foreground">
              {data.entries.length === 1 ? "1 entry" : `${data.entries.length} entries`}
            </span>
          </div>
        </div>
        {note ? (
          refusal ? (
            <UnavailableNote id={noteId} reason={refusal} />
          ) : (
            <p id={noteId} className="text-sm text-muted-foreground">
              {note}
            </p>
          )
        ) : null}
        <div className="flex flex-wrap gap-2">
          {editing && offered(editorActions.add) ? (
            <Button onClick={() => setOpen({ kind: "add" })} {...addState}>
              <Plus aria-hidden="true" />
              Add players
            </Button>
          ) : null}
          {editing && offered(editorActions.submit) ? (
            <Button variant="outline" onClick={() => setOpen({ kind: "submit" })} {...submitState}>
              <Send aria-hidden="true" />
              Submit roster
            </Button>
          ) : null}
          {moves.map((move) => (
            <Button
              key={move}
              variant={move === "approve" || move === "lock" ? "default" : "outline"}
              onClick={() => setOpen({ kind: "move", move })}
              {...disabled(rosterMoves[move].action)}
            >
              {rosterMoves[move].label}
            </Button>
          ))}
          {offered("roster.eligibility.recheck") ? (
            <Button
              variant="outline"
              onClick={() =>
                recheck.mutate(undefined, {
                  onSuccess: () => setAnnouncement(`${data.team.name}'s roster checked again.`),
                })
              }
              {...(recheck.isPending ? { disabled: true } : disabled("roster.eligibility.recheck"))}
            >
              <RefreshCw aria-hidden="true" />
              Check eligibility again
            </Button>
          ) : null}
          <Button variant="outline" onClick={() => setOpen({ kind: "history" })}>
            <History aria-hidden="true" />
            History
          </Button>
        </div>
        {editing && canAdd && full ? (
          <p id={addNoteId} className="text-sm text-muted-foreground">
            {`The roster is full: the rules allow at most ${data.limits.max} entries. Remove one to add another.`}
          </p>
        ) : null}
        {editing && held(editorActions.submit) && shortfall ? (
          <p id={submitNoteId} className="text-sm text-muted-foreground">
            {shortfall}
          </p>
        ) : null}
        {alerts}
        {recheck.isError ? <ProblemAlert error={recheck.error} /> : null}
      </header>

      <ViewerSection title="Roster rules" level={2}>
        <Facts
          items={[
            ["Size", `${data.limits.min} to ${data.limits.max} entries`],
            [
              "Approval",
              data.limits.requiresApproval
                ? "The competition approves the roster once it is submitted"
                : "Approved when it is submitted",
            ],
            [
              "Last checked against",
              data.checkedRulesVersion !== null
                ? `Rules version ${data.checkedRulesVersion}`
                : data.history.some((change) => change.toStatus === "SUBMITTED")
                  ? "Submitted before the edition's rules were frozen"
                  : "Not submitted yet",
            ],
          ]}
        />
      </ViewerSection>

      <ViewerSection title={`Entries (${data.entries.length})`} level={2} headingId="roster-entries">
        {readOnlyNote ? <p className="text-sm text-muted-foreground">{readOnlyNote}</p> : null}
        {data.entries.length === 0 ? (
          <p className="text-muted-foreground">
            {editing && canAdd
              ? "No entries yet: add the team's players."
              : "No entries yet: the team adds them from its current members."}
          </p>
        ) : (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead className="w-16">Number</TableHead>
                <TableHead>Name</TableHead>
                <TableHead className={wide}>Position</TableHead>
                <TableHead className={wide}>Eligibility</TableHead>
                <TableHead>
                  <span className="sr-only">Changes</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {data.entries.map((entry) => {
                const eligibility = <Eligibility eligibility={entry.eligibility} timeZone={timeZone} />;
                const overridable = canOverride && overrideRefusal(entry) === null;
                const hasMenu = canEdit || canRemove || overridable;
                return (
                  <TableRow key={entry.id}>
                    <TableCell className="align-top">{entry.shirtNumber ?? "—"}</TableCell>
                    <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                      <RowName
                        name={entry.person.displayName}
                        details={[
                          ["Position", position(entry.position)],
                          ["Eligibility", eligibility],
                        ]}
                      />
                    </TableHead>
                    <TableCell className={`${wide} align-top`}>{position(entry.position)}</TableCell>
                    <TableCell className={`${wide} max-w-96 align-top whitespace-normal`}>{eligibility}</TableCell>
                    <TableCell className="w-12 text-right align-top">
                      {hasMenu ? (
                        <DropdownMenu>
                          <DropdownMenuTrigger asChild>
                            <Button variant="ghost" size="icon" aria-label={`${entry.person.displayName}'s entry`}>
                              <MoreHorizontal aria-hidden="true" />
                            </Button>
                          </DropdownMenuTrigger>
                          <DropdownMenuContent align="end">
                            {canEdit ? (
                              <DropdownMenuItem onSelect={() => setOpen({ kind: "edit", entry })}>
                                Number and position
                              </DropdownMenuItem>
                            ) : null}
                            {canRemove ? (
                              <DropdownMenuItem onSelect={() => setOpen({ kind: "remove", entry })}>
                                Remove from the roster
                              </DropdownMenuItem>
                            ) : null}
                            {overridable ? (
                              <DropdownMenuItem onSelect={() => setOpen({ kind: "override", entry })}>
                                Override eligibility
                              </DropdownMenuItem>
                            ) : null}
                          </DropdownMenuContent>
                        </DropdownMenu>
                      ) : null}
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        )}
      </ViewerSection>

      {data.removedEntries.length > 0 ? (
        <ViewerSection title={`Removed entries (${data.removedEntries.length})`} level={2}>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Name</TableHead>
                <TableHead className={wide}>Removed on</TableHead>
                <TableHead className={wide}>Reason</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {data.removedEntries.map((entry) => {
                const on = entry.removedOn ? formatDay(entry.removedOn) : "—";
                const reason = entry.removalReason ?? "No reason given";
                return (
                  <TableRow key={entry.id}>
                    <TableHead scope="row" className="h-auto py-2 align-top whitespace-normal">
                      <RowName name={entry.person.displayName} details={[["Removed on", on], ["Reason", reason]]} />
                    </TableHead>
                    <TableCell className={wide}>{on}</TableCell>
                    <TableCell className={`${wide} max-w-96 break-words whitespace-normal`}>{reason}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        </ViewerSection>
      ) : null}

      {open ? (
        <RosterDialogs
          open={open}
          roster={data}
          door={door}
          variant={variant}
          onOpenChange={(value) => !value && setOpen(null)}
          onSaved={(message) => {
            setAnnouncement(message);
            setOpen(null);
          }}
          onAdded={setAnnouncement}
        />
      ) : null}
    </section>
  );
}

function RosterDialogs({
  open,
  roster,
  door,
  variant,
  onOpenChange,
  onSaved,
  onAdded,
}: Readonly<{
  open: Open;
  roster: Roster;
  door: RosterDoor;
  variant: string | undefined;
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string) => void;
  /** Adding keeps the dialog open: the page only announces it. */
  onAdded: (message: string) => void;
}>) {
  switch (open.kind) {
    case "history":
      return <RosterHistoryDialog roster={roster} onOpenChange={onOpenChange} />;
    case "move":
      return door.kind === "competition" ? (
        <RosterMoveDialog
          edition={door.edition}
          roster={roster}
          move={open.move}
          onOpenChange={onOpenChange}
          onSaved={onSaved}
        />
      ) : null;
    case "override":
      return door.kind === "competition" ? (
        <OverrideDialog
          edition={door.edition}
          roster={roster}
          entry={open.entry}
          onOpenChange={onOpenChange}
          onSaved={onSaved}
        />
      ) : null;
    case "add":
      return variant ? (
        <AddPlayersDialog door={door} roster={roster} variant={variant} onOpenChange={onOpenChange} onSaved={onAdded} />
      ) : null;
    case "edit":
      return variant ? (
        <EditEntryDialog
          door={door}
          roster={roster}
          entry={open.entry}
          variant={variant}
          onOpenChange={onOpenChange}
          onSaved={onSaved}
        />
      ) : null;
    case "remove":
      return <RemoveEntryDialog door={door} roster={roster} entry={open.entry} onOpenChange={onOpenChange} onSaved={onSaved} />;
    case "submit":
      return <SubmitRosterDialog door={door} roster={roster} onOpenChange={onOpenChange} onSaved={onSaved} />;
  }
}

const eligibilityIcons = {
  ELIGIBLE: { icon: CircleCheck, className: "text-success" },
  CONDITIONAL: { icon: TriangleAlert, className: "text-warning" },
  INELIGIBLE: { icon: CircleX, className: "text-danger" },
  OVERRIDDEN: { icon: ShieldCheck, className: "text-info" },
  NOT_EVALUATED: { icon: CircleDashed, className: "text-muted-foreground" },
} as const;

/** An entry's eligibility: an icon with its words (never colour alone), its reasons in words and any override. */
export function Eligibility({ eligibility, timeZone }: Readonly<{ eligibility: EntryEligibility | null; timeZone: string }>) {
  const status: EligibilityStatus | "NOT_EVALUATED" = eligibility?.result ?? "NOT_EVALUATED";
  const { icon: Icon, className } = eligibilityIcons[status];
  return (
    <div className="grid gap-1">
      <span className="inline-flex items-center gap-1 font-medium">
        <Icon aria-hidden="true" className={`size-4 shrink-0 ${className}`} />
        {eligibilityWords[status]}
      </span>
      {eligibility && eligibility.reasons.length > 0 ? (
        <ul className="list-disc ps-5 text-sm text-muted-foreground">
          {eligibility.reasons.map((reason) => (
            <li key={reason}>{reasonWords(reason, eligibility)}</li>
          ))}
        </ul>
      ) : null}
      {eligibility?.override ? (
        <p className="text-sm text-muted-foreground break-words">
          {`Overridden from ${eligibilityWords[eligibility.override.overriddenResult].toLowerCase()} on ${formatDateTime(eligibility.override.overriddenAt, timeZone)}: ${eligibility.override.reason}`}
          {eligibility.override.expiresOn ? ` Until ${formatDay(eligibility.override.expiresOn)}.` : ""}
        </p>
      ) : null}
      {eligibility ? (
        <p className="text-xs text-muted-foreground">Checked for {formatDay(eligibility.evaluatedOn)}</p>
      ) : null}
    </div>
  );
}
