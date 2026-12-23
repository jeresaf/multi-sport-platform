"use client";

// A competition → an edition → a roster (S09 D9, D11, D21), the competition's side: the entrant's team, the roster's
// status with the decisions it allows (approve, return, lock, reopen), the limits from the edition's rules, and its
// active entries by number with their position in the sport definition's words and their eligibility: the result, its
// reasons in words and an override with its reason and last day. **Check again** evaluates every active entry; an
// entry's **Override** takes a reason. Removed entries are listed with their day and reason; the history is a dialog.
// A read-only tenant, an archived competition, a cancelled edition or an entrant no longer entered disables the changes
// with the reason; a viewer reads. The team's side of the roster (the editor, submit) comes with T6d2.
import { Button } from "@msp/ui/components/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@msp/ui/components/dropdown-menu";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { CircleCheck, CircleDashed, CircleX, History, MoreHorizontal, RefreshCw, ShieldCheck, TriangleAlert } from "lucide-react";
import { useParams } from "next/navigation";
import { useState } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { BackLink, Facts, RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { formatDay } from "@/lib/entitlements";
import { formatDateTime, useTenantTimeZone } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useSportLabels } from "../../../../../../people/[personId]/sport-labels";
import { editionsClosedNote, useCompetition } from "../../../../../competitions-data";
import { useEdition } from "../../../edition-data";
import {
  eligibilityWords,
  overrideRefusal,
  reasonWords,
  rosterClosedNote,
  rosterMoves,
  rosterMovesFrom,
  useRecheckRoster,
  useRoster,
  type EligibilityStatus,
  type EntryEligibility,
  type Roster,
  type RosterEntry,
  type RosterMove,
} from "../../../roster-data";
import { OverrideDialog, RosterHistoryDialog, RosterMoveDialog } from "./roster-dialogs";

const noteId = "roster-note";
const changeActions = [...Object.values(rosterMoves).map((words) => words.action), "roster.eligibility.recheck", "roster.eligibility.override"];

type Open = { kind: "move"; move: RosterMove } | { kind: "override"; entry: RosterEntry } | { kind: "history" };

export default function RosterPage() {
  const { competitionId, editionId, rosterId } = useParams<{
    competitionId: string;
    editionId: string;
    rosterId: string;
  }>();
  const { tenant, can, unavailable } = useTenantWorkspace();
  const competition = useCompetition(competitionId);
  const edition = useEdition(competitionId, editionId);
  const ref = { id: editionId, competitionId };
  const roster = useRoster(ref, rosterId);
  const recheck = useRecheckRoster(ref, rosterId);
  const labels = useSportLabels(competition.data ? [competition.data.variant] : []);
  const timeZone = useTenantTimeZone();
  const [open, setOpen] = useState<Open | null>(null);
  const [announcement, setAnnouncement] = useState("");

  if (!can("roster.read")) {
    return <ForbiddenView />;
  }
  if (
    isApiProblem(roster.error, "ROSTER_NOT_FOUND") ||
    isApiProblem(edition.error, "EDITION_NOT_FOUND") ||
    isApiProblem(competition.error, "COMPETITION_NOT_FOUND")
  ) {
    return <NotFoundView />;
  }
  const back = (
    <BackLink href={`${tenantPath(tenant.slug)}/competitions/${competitionId}/editions/${editionId}?tab=rosters`}>
      {edition.data ? `${edition.data.label}: rosters` : "Back"}
    </BackLink>
  );
  if (!roster.data || !edition.data) {
    const error = roster.error ?? edition.error;
    return (
      <section className="grid gap-4">
        {back}
        {error ? <ProblemAlert error={error} /> : <Loading />}
      </section>
    );
  }
  const data = roster.data;
  const editionData = edition.data;

  const closed =
    (competition.data ? editionsClosedNote(competition.data) : null) ?? rosterClosedNote(data, editionData);
  // A read-only tenant's or a missing entitlement's refusal, said once for whichever changes it disables.
  const refusal = changeActions.map((action) => (can(action) ? null : unavailable(action))).find((reason) => reason) ?? null;
  const note = refusal ?? closed;
  const loaded = competition.data !== undefined;
  const held = (action: string) => can(action) && loaded && closed === null;
  const offered = (action: string) => can(action) || unavailable(action) !== null;
  const disabled = (action: string) =>
    held(action) ? {} : { disabled: true, ...(note ? { "aria-describedby": noteId } : {}) };
  const moves = rosterMovesFrom(data, editionData).filter((move) => offered(rosterMoves[move].action));
  const position = (code: string | null) =>
    code === null ? "—" : competition.data ? labels.position(competition.data.variant, code) : code;
  const canOverride = held("roster.eligibility.override");

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <p role="status" className="sr-only">
        {announcement}
      </p>
      <header className="grid gap-3">
        {back}
        <div className="grid min-w-0 gap-2">
          <p className="text-sm text-muted-foreground break-words">
            {competition.data ? `${competition.data.name} · ` : ""}
            {editionData.label}
          </p>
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
        {competition.isError ? <ProblemAlert error={competition.error} /> : null}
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
        {data.entries.length === 0 ? (
          <p className="text-muted-foreground">No entries yet: the team adds them from its current members.</p>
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
                const refused = overrideRefusal(entry);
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
                      {canOverride && refused === null ? (
                        <DropdownMenu>
                          <DropdownMenuTrigger asChild>
                            <Button variant="ghost" size="icon" aria-label={`${entry.person.displayName}'s entry`}>
                              <MoreHorizontal aria-hidden="true" />
                            </Button>
                          </DropdownMenuTrigger>
                          <DropdownMenuContent align="end">
                            <DropdownMenuItem onSelect={() => setOpen({ kind: "override", entry })}>
                              Override eligibility
                            </DropdownMenuItem>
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
          edition={ref}
          onOpenChange={(value) => !value && setOpen(null)}
          onSaved={(message) => {
            setAnnouncement(message);
            setOpen(null);
          }}
        />
      ) : null}
    </section>
  );
}

function RosterDialogs({
  open,
  roster,
  edition,
  onOpenChange,
  onSaved,
}: Readonly<{
  open: Open;
  roster: Roster;
  edition: { id: string; competitionId: string };
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string) => void;
}>) {
  switch (open.kind) {
    case "history":
      return <RosterHistoryDialog roster={roster} onOpenChange={onOpenChange} />;
    case "move":
      return (
        <RosterMoveDialog edition={edition} roster={roster} move={open.move} onOpenChange={onOpenChange} onSaved={onSaved} />
      );
    case "override":
      return (
        <OverrideDialog edition={edition} roster={roster} entry={open.entry} onOpenChange={onOpenChange} onSaved={onSaved} />
      );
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
