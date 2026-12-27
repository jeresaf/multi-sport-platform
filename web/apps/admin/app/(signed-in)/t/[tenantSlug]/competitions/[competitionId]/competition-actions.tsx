"use client";

// The competition header's status moves (S09 D2, D21; state-machines.md, Competition, as built). Every move needs a
// reason (audit `REQUIRED_WITH_REASON`, owner, S09-T1a plan). Only the moves the machine allows from the competition's
// status are offered; unarchiving always goes back to inactive and checks the name again, so a refusal names the
// competition that holds it. Beside them, Edit details (T6b2) opens its own page in any status but archived, and
// Quick match (S10 D20) adds an edition of one contest to an active one.
import { Button } from "@msp/ui/components/button";
import { Pencil } from "lucide-react";
import Link from "next/link";
import { useRef, useState } from "react";
import { ActionDialog } from "@/components/action-dialog";
import { UnavailableNote } from "@/components/unavailable-note";
import { actionAccess } from "@/lib/action-access";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import {
  competitionMovesFrom,
  editClosedNote,
  editCompetitionAction,
  nameHolder,
  newEditionClosedNote,
  useChangeCompetitionStatus,
  useReloadCompetition,
  type Competition,
  type CompetitionStatus,
  type OpenedCompetition,
} from "../competitions-data";
import { quickMatchActions } from "../quick-match-data";
import { QuickMatchButton } from "../quick-match-dialog";

export const statusAction = "competition.status.change";

export type CompetitionMove = "activate" | "deactivate" | "archive" | "unarchive";

type MoveWords = { label: string; description: string; done: string; target: CompetitionStatus };

export const competitionMoves: Readonly<Record<CompetitionMove, MoveWords>> = {
  activate: {
    label: "Reactivate",
    description: "It is active again.",
    done: "reactivated",
    target: "ACTIVE",
  },
  deactivate: {
    label: "Make inactive",
    description:
      "It isn't running for now (between editions, say) and takes no new edition until it is reactivated. Its editions stay as they are.",
    done: "made inactive",
    target: "INACTIVE",
  },
  archive: {
    label: "Archive",
    description:
      "It leaves the directory and takes no new edition, change to its details or new logo. Its editions and history stay. It can be unarchived.",
    done: "archived",
    target: "ARCHIVED",
  },
  unarchive: {
    label: "Unarchive",
    description:
      "It comes back as inactive. Its name must still differ from the other competitions of its sport that aren't archived.",
    done: "unarchived",
    target: "INACTIVE",
  },
};

/** The moves offered from a status, as the dialog names them. */
export function competitionMovesOffered(status: CompetitionStatus): CompetitionMove[] {
  if (status === "ARCHIVED") {
    return ["unarchive"];
  }
  return competitionMovesFrom(status).map((target): CompetitionMove =>
    target === "ACTIVE" ? "activate" : target === "INACTIVE" ? "deactivate" : "archive",
  );
}

const noteId = "competition-actions-note";
const editNoteId = "competition-edit-note";
const quickNoteId = "competition-quick-match-note";
/** The header's status badge, focused after a move. */
export const competitionStatusId = "competition-status";

export function CompetitionActions({ competition }: Readonly<{ competition: Competition }>) {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const [open, setOpen] = useState<CompetitionMove | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const moved = useRef(false);

  // A viewer holds neither action nor a reason one is unavailable: no control at all.
  const refusal = can(statusAction) ? null : unavailable(statusAction);
  const editRefusal = can(editCompetitionAction) ? null : unavailable(editCompetitionAction);
  const offersMoves = can(statusAction) || refusal !== null;
  const offersEdit = can(editCompetitionAction) || editRefusal !== null;
  const quick = actionAccess(quickMatchActions, can, unavailable);
  const offersQuick = quick.allowed || quick.reason !== null;
  if (!offersMoves && !offersEdit && !offersQuick) {
    return null;
  }
  // A read-only tenant's reason is the same for all: said once.
  const note = refusal ?? editRefusal ?? quick.reason;
  const disabled = refusal === null ? {} : { disabled: true, "aria-describedby": noteId };
  const editClosed = editRefusal === null ? editClosedNote(competition) : null;
  const quickClosed = quick.allowed ? newEditionClosedNote(competition) : null;
  const editHref = `${tenantPath(tenant.slug)}/competitions/${competition.id}/edit`;

  return (
    <div className="grid gap-2">
      <div className="flex flex-wrap gap-2">
        {offersQuick ? (
          <QuickMatchButton competition={competition} disabledBy={!quick.allowed ? noteId : quickClosed ? quickNoteId : null} />
        ) : null}
        {offersEdit ? (
          editRefusal === null && editClosed === null ? (
            <Button asChild variant="outline">
              <Link href={editHref}>
                <Pencil aria-hidden="true" />
                Edit details
              </Link>
            </Button>
          ) : (
            <Button variant="outline" disabled aria-describedby={editClosed ? editNoteId : noteId}>
              <Pencil aria-hidden="true" />
              Edit details
            </Button>
          )
        ) : null}
        {offersMoves
          ? competitionMovesOffered(competition.status).map((move) => (
              <Button key={move} variant="outline" onClick={() => setOpen(move)} {...disabled}>
                {competitionMoves[move].label}
              </Button>
            ))
          : null}
      </div>
      {note ? <UnavailableNote id={noteId} reason={note} /> : null}
      {quickClosed ? (
        <p id={quickNoteId} className="text-sm text-muted-foreground">
          {quickClosed}
        </p>
      ) : null}
      {editClosed ? (
        <p id={editNoteId} className="text-sm text-muted-foreground">
          {editClosed}
        </p>
      ) : null}
      <p role="status" className="sr-only">
        {announcement}
      </p>
      {open ? (
        <MoveDialog
          competition={competition}
          move={open}
          onOpenChange={(value) => !value && setOpen(null)}
          onSaved={(message) => {
            moved.current = true;
            setAnnouncement(message);
            setOpen(null);
          }}
          onCloseAutoFocus={(event) => {
            const target = moved.current ? document.getElementById(competitionStatusId) : null;
            moved.current = false;
            if (target) {
              event.preventDefault();
              target.focus();
            }
          }}
        />
      ) : null}
    </div>
  );
}

function MoveDialog({
  competition,
  move,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: Readonly<{
  competition: Competition;
  move: CompetitionMove;
  onOpenChange: (open: boolean) => void;
  onSaved: (announcement: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  const { tenant, canTenantWide } = useTenantWorkspace();
  // The version the dialog opened on: a change is based on what the user saw.
  const [opened] = useState<OpenedCompetition>(() => ({ id: competition.id, version: competition.version }));
  const words = competitionMoves[move];
  const change = useChangeCompetitionStatus(opened);
  const reload = useReloadCompetition(competition.id);
  const holder = nameHolder(change.error);
  // The holder's page is linked for whoever may open any competition; a competition manager reads its name.
  const holderName =
    holder && canTenantWide("competition.read") ? (
      <Link className="underline" href={`${tenantPath(tenant.slug)}/competitions/${holder.id}`}>
        {holder.name}
      </Link>
    ) : (
      holder?.name
    );
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`${words.label}: ${competition.name}`}
      description={words.description}
      confirmLabel={words.label}
      withReason
      reasonHint="Kept in the status history and the audit trail with your name. Don't include personal details."
      pending={change.isPending}
      error={change.error}
      errorDetail={
        holder ? (
          <p>
            Held by {holderName}. Rename or archive {holder.name} first, then unarchive this one.
          </p>
        ) : null
      }
      onConfirm={(reason) =>
        change.mutate(
          { status: words.target, reason: reason ?? "" },
          { onSuccess: () => onSaved(`${competition.name}: ${words.done}.`) },
        )
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}
