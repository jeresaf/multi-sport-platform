"use client";

// The Entrants & registrations tab's dialogs (S09 D8, D21): a decision on a registration (approve, waitlist, reject and
// disqualify with a reason, withdraw), each from the version its dialog opened on; a registration's status history;
// and Enter a team, a direct entry found by the team search, with an optional internal note. Refusals stay in the
// dialog with what they mean here (a full edition, a team that holds a place already).
import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@msp/ui/components/dialog";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { createContext, useContext, useEffect, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { z } from "zod";
import { ActionDialog } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { StatusHistory } from "@/components/registry/status-history";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { useReturnFocus } from "@/components/return-focus";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { teamCategoryLabel } from "@msp/ui/lib/team-category";
import type { Edition } from "../edition-data";
import {
  candidateLimit,
  candidateRefusal,
  moveDescription,
  refusalDetail,
  registrationMoves,
  useEnterTeam,
  useEntrantCandidates,
  useMoveRegistration,
  useReloadRegistrations,
  type EditionRef,
  type EntrantCandidate,
  type OpenedRegistration,
  type Registration,
  type RegistrationMove,
} from "../registration-data";

const keptHint = "Kept in the registration's history and the audit trail with your name. Don't include personal details.";

type DialogHandlers = Readonly<{
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>;

export function RegistrationMoveDialog({
  edition,
  registration,
  move,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: DialogHandlers & Readonly<{ edition: Edition; registration: Registration; move: RegistrationMove }>) {
  // The version the dialog opened on: a decision is based on what the user saw.
  const [opened] = useState<OpenedRegistration>(() => ({ id: registration.id, version: registration.version }));
  const words = registrationMoves[move];
  const change = useMoveRegistration(edition, opened);
  const reload = useReloadRegistrations(edition);
  const detail = refusalDetail(change.error);
  const team = registration.team.name;
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`${words.label}: ${team}`}
      description={moveDescription(registration, move, edition)}
      confirmLabel={words.label}
      destructive={words.destructive}
      withReason={words.reason ?? false}
      reasonHint={keptHint}
      pending={change.isPending}
      error={change.error}
      errorDetail={detail ? <p>{detail}</p> : null}
      onConfirm={(reason) =>
        change.mutate({ move, reason: reason ?? undefined }, { onSuccess: () => onSaved(`${team}: ${words.done}.`) })
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

/** A registration's status changes, newest first, with their times and reasons. */
export function RegistrationHistoryDialog({
  registration,
  onOpenChange,
}: Readonly<{ registration: Registration; onOpenChange: (open: boolean) => void }>) {
  const closeAutoFocus = useReturnFocus(true);
  // The history comes oldest first; a change has no ID of its own, so its place in the history names it.
  const items = registration.history
    .map((change, position) => ({ ...change, id: `${registration.id}-${position}` }))
    .reverse();
  return (
    <Dialog open onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90dvh] overflow-y-auto" onCloseAutoFocus={closeAutoFocus}>
        <DialogHeader>
          <DialogTitle>History: {registration.team.name}</DialogTitle>
          <DialogDescription>{"Every change to the registration's status, newest first."}</DialogDescription>
        </DialogHeader>
        {registration.note ? (
          <p className="text-sm break-words">
            <span className="font-medium">Note: </span>
            {registration.note}
          </p>
        ) : null}
        <StatusHistory history={{ isPending: false, isError: false, isSuccess: true, error: null, data: { items } }} />
        <DialogFooter>
          <Button variant="outline" onClick={() => onOpenChange(false)}>
            Close
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

export const noteMaxLength = 500;

const enterSchema = z.object({
  teamId: z.string().min(1, "Choose the team to enter."),
  note: z.string().trim().max(noteMaxLength, `Keep the note under ${noteMaxLength} characters.`),
});
type EnterValues = z.infer<typeof enterSchema>;
const enterFields = { teamId: "teamId", note: "note" } as const;

// The team search reads its edition from here: RecordSearchField calls `useChoices(q)` with the text only.
const CandidateSearch = createContext<EditionRef>({ id: "", competitionId: "" });

function useCandidateChoices(q: string) {
  return useEntrantCandidates(useContext(CandidateSearch), q);
}

/** Enter a team (D8): approved at once, as an entrant, with an optional internal note. */
export function EnterTeamDialog({
  edition,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: DialogHandlers & Readonly<{ edition: Edition }>) {
  const enter = useEnterTeam(edition);
  const form = useForm<EnterValues>({ resolver: zodResolver(enterSchema), defaultValues: { teamId: "", note: "" } });
  const { setError } = form;
  const [chosen, setChosen] = useState<string | null>(null);
  useEffect(() => {
    applyFieldErrors(enter.error, enterFields, setError);
  }, [enter.error, setError]);
  const errors = form.formState.errors;
  const detail = refusalDetail(enter.error);
  const noteError = errors.note?.message;

  const submit = form.handleSubmit(({ teamId, note }) =>
    enter.mutate(
      { teamId, note: note.trim() || null },
      { onSuccess: (saved) => onSaved(`${saved.team.name}: entered.`) },
    ),
  );

  return (
    <CommandDialog
      title={`Enter a team: ${edition.label}`}
      description="The team is entered directly and approved at once, as an entrant. It gets a roster to fill."
      submitLabel="Enter team"
      pending={enter.isPending}
      error={enter.error}
      showAlert={enter.error !== null && needsAlert(enter.error, enterFields)}
      errorDetail={detail ? <p>{detail}</p> : null}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <CandidateSearch.Provider value={edition}>
        <Controller
          control={form.control}
          name="teamId"
          render={({ field }) => (
            <RecordSearchField<EntrantCandidate>
              id="enter-team"
              noun="team"
              legend="Team"
              hint={`Teams of the competition's sport. At most ${candidateLimit} are listed: type more of the name to find others.`}
              value={field.value}
              onChange={(id, candidate) => {
                field.onChange(id);
                setChosen(candidate?.name ?? null);
              }}
              error={errors.teamId?.message}
              canSearch
              noAccess=""
              useChoices={useCandidateChoices}
              nameOf={(candidate) => candidate.name}
              describe={(candidate) => ({ facts: teamCategoryLabel(candidate), unavailable: candidateRefusal(candidate) })}
              clearLabel="No team"
              chosenMessage={(name) => `${name} chosen.`}
            />
          )}
        />
      </CandidateSearch.Provider>
      <div className="grid gap-2">
        <Label htmlFor="enter-team-note">Note (optional)</Label>
        <Textarea
          id="enter-team-note"
          maxLength={noteMaxLength}
          aria-invalid={noteError ? true : undefined}
          aria-describedby={noteError ? "enter-team-note-error" : "enter-team-note-hint"}
          {...form.register("note")}
        />
        {noteError ? (
          <p id="enter-team-note-error" className="text-sm text-destructive">
            {noteError}
          </p>
        ) : (
          <p id="enter-team-note-hint" className="text-sm text-muted-foreground">
            {`${chosen ? `Kept with ${chosen}'s registration` : "Kept with the registration"} for the competition's staff only. Don't include personal details.`}
          </p>
        )}
      </div>
    </CommandDialog>
  );
}
