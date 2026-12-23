"use client";

// An edition's **Entrants & registrations** tab (S09 D8, D21): the registrations in three sections (waiting for a
// decision, the entrants, the others), each with its team as named on the edition's start, status, how it began, when
// it was submitted and decided, and the decision's reason. A row's menu offers its history and the decisions its
// status and the edition's allow, for whoever holds them here; **Enter a team** while the edition takes direct
// entries. A read-only tenant, or an archived competition, disables the changes with the reason; a viewer reads.
import { Button } from "@msp/ui/components/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@msp/ui/components/dropdown-menu";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { MoreHorizontal, Plus } from "lucide-react";
import Link from "next/link";
import { useRef, useState } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { formatDateTime, useTenantTimeZone } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { editionsClosedNote, type Competition } from "../../../competitions-data";
import type { Edition } from "../edition-data";
import {
  groupRegistrations,
  registrationGroup,
  registrationMoves,
  registrationMovesFrom,
  takesDirectEntry,
  useRegistrations,
  type Registration,
  type RegistrationGroup,
  type RegistrationMove,
} from "../registration-data";
import { EnterTeamDialog, RegistrationHistoryDialog, RegistrationMoveDialog } from "./registration-dialogs";

const noteId = "entrants-note";

const sections: ReadonlyArray<{ group: RegistrationGroup; title: string; empty: string }> = [
  { group: "waiting", title: "Waiting for a decision", empty: "None waiting." },
  { group: "entrants", title: "Entrants", empty: "No entrants yet." },
  { group: "others", title: "Other registrations", empty: "None." },
];

/** A section's heading: where the focus goes when a registration moves into it. */
export const sectionHeadingId = (group: RegistrationGroup) => `registrations-${group}`;

const sourceWords: Readonly<Record<Registration["source"], string>> = {
  DIRECT: "Entered by the competition",
  APPLIED: "Applied by the team",
};

type Open =
  | { kind: "move"; move: RegistrationMove; registration: Registration }
  | { kind: "history"; registration: Registration }
  | { kind: "enter" };

export function EntrantsTab({
  edition,
  competition,
}: Readonly<{ edition: Edition; competition: Pick<Competition, "name" | "status"> | undefined }>) {
  const { tenant, can, canTenantWide, unavailable } = useTenantWorkspace();
  const timeZone = useTenantTimeZone();
  const registrations = useRegistrations(edition);
  const [open, setOpen] = useState<Open | null>(null);
  const [announcement, setAnnouncement] = useState("");
  // Where the focus goes once the dialog closes after a change: the section the registration is now in.
  const moved = useRef<RegistrationGroup | null>(null);

  const closed = competition ? editionsClosedNote(competition) : null;
  const actions = [...Object.values(registrationMoves).map((words) => words.action), "registration.enter"];
  // A read-only tenant's refusal, said once for the tab when it holds none of the changes.
  const refusal = actions.some((action) => can(action))
    ? null
    : (actions.map((action) => unavailable(action)).find((reason) => reason) ?? null);
  const note = refusal ?? closed;
  // Until the competition is read, whether it is archived isn't known: nothing is offered yet.
  const loaded = competition !== undefined;
  const held = (action: string) => can(action) && loaded && closed === null;
  const teamHref = (registration: Registration) =>
    canTenantWide("team.read") ? `${tenantPath(tenant.slug)}/teams/${registration.team.id}` : null;

  // Entering needs the team search too; a read-only tenant's refusal is said once above the tab.
  const entering =
    takesDirectEntry(edition) &&
    ((can("registration.enter") && can("registration.candidates")) || unavailable("registration.enter") !== null);
  const enterHeld = held("registration.enter") && can("registration.candidates");

  const when = (instant: string | null) => (instant ? formatDateTime(instant, timeZone) : "—");

  const menu = (registration: Registration) => {
    const moves = registrationMovesFrom(registration.status, edition.status).filter((move) =>
      held(registrationMoves[move].action),
    );
    return (
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button variant="ghost" size="icon" aria-label={`${registration.team.name}'s registration`}>
            <MoreHorizontal aria-hidden="true" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          <DropdownMenuItem onSelect={() => setOpen({ kind: "history", registration })}>History</DropdownMenuItem>
          {moves.length > 0 ? <DropdownMenuSeparator /> : null}
          {moves.map((move) => (
            <DropdownMenuItem
              key={move}
              variant={registrationMoves[move].destructive ? "destructive" : "default"}
              onSelect={() => setOpen({ kind: "move", move, registration })}
            >
              {registrationMoves[move].label}
            </DropdownMenuItem>
          ))}
        </DropdownMenuContent>
      </DropdownMenu>
    );
  };

  const name = (registration: Registration) => {
    const href = teamHref(registration);
    return href ? (
      <Link href={href} className="break-words text-primary underline-offset-4 hover:underline">
        {registration.team.name}
      </Link>
    ) : (
      registration.team.name
    );
  };

  const groups = groupRegistrations(registrations.data?.items ?? []);

  return (
    <>
      <p role="status" className="sr-only">
        {announcement}
      </p>
      {note ? (
        refusal ? (
          <UnavailableNote id={noteId} reason={refusal} />
        ) : (
          <p id={noteId} className="text-sm text-muted-foreground">
            {note}
          </p>
        )
      ) : null}
      {entering ? (
        <div>
          <Button
            onClick={() => setOpen({ kind: "enter" })}
            {...(enterHeld ? {} : { disabled: true, ...(note ? { "aria-describedby": noteId } : {}) })}
          >
            <Plus aria-hidden="true" />
            Enter a team
          </Button>
        </div>
      ) : null}

      {registrations.isPending ? <Loading /> : null}
      {registrations.isError ? <ProblemAlert error={registrations.error} /> : null}
      {registrations.isSuccess
        ? sections.map(({ group, title, empty }) => {
            const items = groups[group];
            const heading = group === "entrants" ? `${title} (${items.length})` : title;
            return (
              <ViewerSection key={group} title={heading} headingId={sectionHeadingId(group)}>
                {items.length === 0 ? <p className="text-muted-foreground">{empty}</p> : null}
                {items.length > 0 ? (
                  <Table>
                    <TableHeader>
                      <TableRow>
                        <TableHead>Team</TableHead>
                        <TableHead className={wide}>Status</TableHead>
                        <TableHead className={wide}>How it began</TableHead>
                        <TableHead className={wide}>Submitted</TableHead>
                        <TableHead className={wide}>Decided</TableHead>
                        <TableHead>
                          <span className="sr-only">Changes</span>
                        </TableHead>
                      </TableRow>
                    </TableHeader>
                    <TableBody>
                      {items.map((registration) => {
                        const status = <StatusBadge status={registration.status} />;
                        const decided = registration.decisionReason
                          ? `${when(registration.decidedAt)}: ${registration.decisionReason}`
                          : when(registration.decidedAt);
                        return (
                          <TableRow key={registration.id}>
                            <TableHead
                              scope="row"
                              className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80"
                            >
                              <RowName
                                name={name(registration)}
                                details={[
                                  ["Status", status],
                                  ["How it began", sourceWords[registration.source]],
                                  ["Submitted", when(registration.submittedAt)],
                                  ["Decided", decided],
                                ]}
                              />
                            </TableHead>
                            <TableCell className={wide}>{status}</TableCell>
                            <TableCell className={`${wide} whitespace-normal`}>{sourceWords[registration.source]}</TableCell>
                            <TableCell className={wide}>{when(registration.submittedAt)}</TableCell>
                            <TableCell className={`${wide} max-w-80 break-words whitespace-normal`}>{decided}</TableCell>
                            <TableCell className="w-12 text-right align-top">{menu(registration)}</TableCell>
                          </TableRow>
                        );
                      })}
                    </TableBody>
                  </Table>
                ) : null}
              </ViewerSection>
            );
          })
        : null}

      {open ? (
        <Dialogs
          open={open}
          edition={edition}
          onOpenChange={(value) => !value && setOpen(null)}
          onSaved={(message, group) => {
            moved.current = group;
            setAnnouncement(message);
            setOpen(null);
          }}
          onCloseAutoFocus={(event) => {
            const target = moved.current ? document.getElementById(sectionHeadingId(moved.current)) : null;
            moved.current = null;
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

/** The registration's section after a move: approve makes an entrant, waitlist waits, the rest end it. */
const groupAfter: Readonly<Record<RegistrationMove, RegistrationGroup>> = {
  approve: registrationGroup("APPROVED"),
  waitlist: registrationGroup("WAITLISTED"),
  reject: registrationGroup("REJECTED"),
  withdraw: registrationGroup("WITHDRAWN"),
  disqualify: registrationGroup("DISQUALIFIED"),
};

function Dialogs({
  open,
  edition,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: Readonly<{
  open: Open;
  edition: Edition;
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string, group: RegistrationGroup) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  switch (open.kind) {
    case "history":
      return <RegistrationHistoryDialog registration={open.registration} onOpenChange={onOpenChange} />;
    case "enter":
      return (
        <EnterTeamDialog
          edition={edition}
          onOpenChange={onOpenChange}
          onSaved={(message) => onSaved(message, "entrants")}
          onCloseAutoFocus={onCloseAutoFocus}
        />
      );
    case "move":
      return (
        <RegistrationMoveDialog
          edition={edition}
          registration={open.registration}
          move={open.move}
          onOpenChange={onOpenChange}
          onSaved={(message) => onSaved(message, groupAfter[open.move])}
          onCloseAutoFocus={onCloseAutoFocus}
        />
      );
  }
}
