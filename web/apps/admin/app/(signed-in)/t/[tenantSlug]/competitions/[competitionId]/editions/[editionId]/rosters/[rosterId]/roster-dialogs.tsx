"use client";

// A roster page's dialogs (S09 D9, D11, D21): a decision (approve, lock; return with notes, reopen with a reason) from
// the version its dialog opened on; an override of an entry's eligibility with a reason and an optional last day; the
// roster's status history.
import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@msp/ui/components/dialog";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useEffect, useState } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { ActionDialog, reasonMaxLength } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { FormField } from "@/components/form-field";
import { StatusHistory } from "@/components/registry/status-history";
import { useReturnFocus } from "@/components/return-focus";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { todayIn, useTenantTimeZone } from "@/lib/tenant-settings";
import type { EditionRef } from "../../../registration-data";
import {
  eligibilityWords,
  judgedResult,
  reasonWords,
  rosterMoves,
  useMoveRoster,
  useOverrideEligibility,
  useReloadRoster,
  type OpenedRoster,
  type Roster,
  type RosterEntry,
  type RosterMove,
} from "../../../roster-data";

type DialogHandlers = Readonly<{
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string) => void;
}>;

export function RosterMoveDialog({
  edition,
  roster,
  move,
  onOpenChange,
  onSaved,
}: DialogHandlers & Readonly<{ edition: EditionRef; roster: Roster; move: RosterMove }>) {
  // The version the dialog opened on: a decision is based on what the user saw.
  const [opened] = useState<OpenedRoster>(() => ({ id: roster.id, version: roster.version }));
  const words = rosterMoves[move];
  const change = useMoveRoster(edition, opened);
  const reload = useReloadRoster(edition, roster.id);
  const team = roster.team.name;
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`${words.label}: ${team}'s roster`}
      description={words.description}
      confirmLabel={words.label}
      destructive={words.destructive}
      withReason={words.reason !== undefined}
      reasonLabel={words.reason?.label}
      reasonHint={words.reason?.hint}
      pending={change.isPending}
      error={change.error}
      onConfirm={(reason) =>
        change.mutate(
          { move, reason: reason ?? undefined },
          { onSuccess: () => onSaved(`${team}'s roster: ${words.done}.`) },
        )
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
    />
  );
}

const overrideFields = { reason: "reason", expiresOn: "expiresOn" } as const;

function overrideSchema(today: string) {
  return z.object({
    reason: z
      .string()
      .trim()
      .min(1, "Give a reason: it is kept in the audit trail.")
      .max(reasonMaxLength, `Keep the reason under ${reasonMaxLength} characters.`),
    expiresOn: z
      .string()
      .refine((value) => value === "" || value >= today, "Choose today or a later day, or leave it empty."),
  });
}
type OverrideValues = z.infer<ReturnType<typeof overrideSchema>>;

/**
 * Overrides an entry's eligibility (D11): the entry counts as eligible until its last day, if one is given, or until a
 * later check gives another result or other reasons. A new override replaces the entry's current one.
 */
export function OverrideDialog({
  edition,
  roster,
  entry,
  onOpenChange,
  onSaved,
}: DialogHandlers & Readonly<{ edition: EditionRef; roster: Roster; entry: RosterEntry }>) {
  const timeZone = useTenantTimeZone();
  const today = todayIn(timeZone);
  const override = useOverrideEligibility(edition, roster.id, entry.id);
  const form = useForm<OverrideValues>({
    resolver: zodResolver(overrideSchema(today)),
    defaultValues: { reason: "", expiresOn: "" },
  });
  const { setError } = form;
  useEffect(() => {
    applyFieldErrors(override.error, overrideFields, setError);
  }, [override.error, setError]);
  const errors = form.formState.errors;
  const eligibility = entry.eligibility;
  const name = entry.person.displayName;

  const submit = form.handleSubmit(({ reason, expiresOn }) =>
    override.mutate(
      { reason: reason.trim(), expiresOn: expiresOn === "" ? null : expiresOn },
      { onSuccess: () => onSaved(`${name}: eligibility overridden.`) },
    ),
  );

  return (
    <CommandDialog
      title={`Override eligibility: ${name}`}
      description={
        <>
          {eligibility ? (
            <>
              {`${eligibilityWords[judgedResult(eligibility)]} on ${roster.team.name}'s roster:`}
              <ul className="mt-1 list-disc ps-5">
                {eligibility.reasons.map((reason) => (
                  <li key={reason}>{reasonWords(reason, eligibility)}</li>
                ))}
              </ul>
            </>
          ) : null}
          <span className="mt-2 block">
            The entry then counts as eligible until its last day, or until a later check finds something else.
            {eligibility?.override ? " This replaces the current override." : ""}
          </span>
        </>
      }
      submitLabel="Override"
      pending={override.isPending}
      error={override.error}
      showAlert={override.error !== null && needsAlert(override.error, overrideFields)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
    >
      <div className="grid gap-2">
        <Label htmlFor="override-reason">Reason</Label>
        <Textarea
          id="override-reason"
          maxLength={reasonMaxLength}
          aria-invalid={errors.reason ? true : undefined}
          aria-describedby={errors.reason ? "override-reason-error" : "override-reason-hint"}
          {...form.register("reason")}
        />
        {errors.reason ? (
          <p id="override-reason-error" className="text-sm text-destructive">
            {errors.reason.message}
          </p>
        ) : (
          <p id="override-reason-hint" className="text-sm text-muted-foreground">
            {"Kept with the entry and in the audit trail with your name. Don't include personal details."}
          </p>
        )}
      </div>
      <FormField
        id="override-last-day"
        label="Last day (optional)"
        type="date"
        min={today}
        hint="The organisation's date, included. Leave it empty to keep the override until a later check finds something else."
        error={errors.expiresOn?.message}
        {...form.register("expiresOn")}
      />
    </CommandDialog>
  );
}

/** A roster's status changes, newest first, with their times and the notes or reasons given. */
export function RosterHistoryDialog({
  roster,
  onOpenChange,
}: Readonly<{ roster: Roster; onOpenChange: (open: boolean) => void }>) {
  const closeAutoFocus = useReturnFocus(true);
  // The history comes oldest first; a change has no ID of its own, so its place in the history names it.
  const items = roster.history.map((change, position) => ({ ...change, id: `${roster.id}-${position}` })).reverse();
  return (
    <Dialog open onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90dvh] overflow-y-auto" onCloseAutoFocus={closeAutoFocus}>
        <DialogHeader>
          <DialogTitle>History: {roster.team.name}&apos;s roster</DialogTitle>
          <DialogDescription>{"Every change to the roster's status, newest first."}</DialogDescription>
        </DialogHeader>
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
