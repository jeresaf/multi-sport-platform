"use client";

// The edition header's status moves (S09 D4; state-machines.md, Edition, as built): only the moves the status and the
// entry mode allow, each from the version its dialog opened on. Leaving a draft says the rules freeze; cancelling asks
// for a reason; a start refused for what is missing (`EDITION_NOT_READY`) names it. A read-only tenant, or an archived
// competition (`COMPETITION_ARCHIVED`), disables them with the reason; a viewer gets none. Before them, Edit edition
// (T6e2) opens its own page in any status but cancelled.
import { Button } from "@msp/ui/components/button";
import { Pencil } from "lucide-react";
import Link from "next/link";
import { useRef, useState } from "react";
import { ActionDialog } from "@/components/action-dialog";
import { UnavailableNote } from "@/components/unavailable-note";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { editionsClosedNote, type Competition } from "../../../competitions-data";
import {
  editEditionAction,
  editionEditable,
  editionMoves,
  editionMovesFrom,
  moveDescription,
  notReadyDetail,
  useMoveEdition,
  useReloadEdition,
  type Edition,
  type EditionMove,
  type OpenedEdition,
} from "../edition-data";

const noteId = "edition-actions-note";
/** The header's status badge, focused after a move. */
export const editionStatusId = "edition-status";

export function EditionActions({
  edition,
  competition,
}: Readonly<{ edition: Edition; competition: Pick<Competition, "name" | "status"> | undefined }>) {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const [open, setOpen] = useState<EditionMove | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const moved = useRef(false);

  // A move is offered when held, or unavailable with a reason (a read-only tenant); a viewer gets neither.
  const offered = editionMovesFrom(edition).filter((move) => {
    const action = editionMoves[move].action;
    return can(action) || unavailable(action) !== null;
  });
  // The announcement stays rendered when the last move goes (a cancel), so it is still heard.
  const status = (
    <p role="status" className="sr-only">
      {announcement}
    </p>
  );
  const offersEdit = editionEditable(edition) && (can(editEditionAction) || unavailable(editEditionAction) !== null);
  if (offered.length === 0 && !offersEdit) {
    return status;
  }
  const actions = [...(offersEdit ? [editEditionAction] : []), ...offered.map((move) => editionMoves[move].action)];
  const refusal = actions.flatMap((action) => (can(action) ? [] : [unavailable(action)]))[0] ?? null;
  const closed = competition ? editionsClosedNote(competition) : null;

  return (
    <div className="grid gap-2">
      <div className="flex flex-wrap gap-2">
        {offersEdit ? (
          can(editEditionAction) && closed === null ? (
            <Button asChild variant="outline">
              <Link href={`${tenantPath(tenant.slug)}/competitions/${edition.competitionId}/editions/${edition.id}/edit`}>
                <Pencil aria-hidden="true" />
                Edit edition
              </Link>
            </Button>
          ) : (
            <Button variant="outline" disabled aria-describedby={noteId}>
              <Pencil aria-hidden="true" />
              Edit edition
            </Button>
          )
        ) : null}
        {offered.map((move) => {
          const held = can(editionMoves[move].action) && closed === null;
          return (
            <Button
              key={move}
              variant={editionMoves[move].destructive ? "outline" : "default"}
              onClick={() => setOpen(move)}
              {...(held ? {} : { disabled: true, "aria-describedby": noteId })}
            >
              {editionMoves[move].label}
            </Button>
          );
        })}
      </div>
      {refusal ? (
        <UnavailableNote id={noteId} reason={refusal} />
      ) : closed ? (
        <p id={noteId} className="text-sm text-muted-foreground">
          {closed}
        </p>
      ) : null}
      {status}
      {open ? (
        <MoveDialog
          edition={edition}
          move={open}
          onOpenChange={(value) => !value && setOpen(null)}
          onSaved={(message) => {
            moved.current = true;
            setAnnouncement(message);
            setOpen(null);
          }}
          onCloseAutoFocus={(event) => {
            const target = moved.current ? document.getElementById(editionStatusId) : null;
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
  edition,
  move,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: Readonly<{
  edition: Edition;
  move: EditionMove;
  onOpenChange: (open: boolean) => void;
  onSaved: (announcement: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  // The version the dialog opened on: a move is based on what the user saw.
  const [opened] = useState<OpenedEdition>(() => ({
    id: edition.id,
    competitionId: edition.competitionId,
    version: edition.version,
  }));
  const words = editionMoves[move];
  const change = useMoveEdition(opened);
  const reload = useReloadEdition(edition.competitionId, edition.id);
  const missing = notReadyDetail(change.error);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`${words.label}: ${edition.label}`}
      description={moveDescription(edition, move)}
      confirmLabel={words.label}
      destructive={words.destructive}
      withReason={words.reason ?? false}
      reasonHint="Kept in the edition's history and the audit trail with your name. Don't include personal details."
      pending={change.isPending}
      error={change.error}
      errorDetail={missing ? <p>{missing}</p> : null}
      onConfirm={(reason) =>
        change.mutate(
          { move, reason: reason ?? undefined },
          { onSuccess: () => onSaved(`${edition.label}: ${words.done}.`) },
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
