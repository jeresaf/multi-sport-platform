"use client";

// The changes to a published fixture (S10 D7, D13, D14, D23; T6b2): Reschedule, Postpone, Cancel and Add a replacement, and its
// history. Each change takes a reason, kept inside the organisation, and may give a note for the public. Refusals stay in the
// dialog; a fixture is changed from the version it opened on.
import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@msp/ui/components/dialog";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useEffect, useState, type ComponentProps } from "react";
import { Controller, useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { ActionDialog, reasonMaxLength } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { FormField } from "@/components/form-field";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { useReturnFocus } from "@/components/return-focus";
import { humanizeCode } from "@/lib/codes";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { formatDateTime } from "@/lib/tenant-settings";
import {
  fixtureHistory,
  publicNoteMaxLength,
  useFixture,
  useMoveFixture,
  useReplaceFixture,
  useRescheduleFixture,
} from "../fixture-changes";
import { publishConflicts, scheduledWords } from "../fixture-commands";
import { fixtureName, useReloadFixtures, type Fixture } from "../fixture-data";
import { ConflictList } from "./fixture-conflicts";
import { VenueField, type DialogHandlers } from "./fixture-dialogs";

type FixtureDialogProps = DialogHandlers & Readonly<{ fixture: Fixture; onSaved: (words: string) => void }>;

const whySchema = {
  reason: z
    .string()
    .trim()
    .min(1, "Give a reason: it is kept in the fixture's history.")
    .max(reasonMaxLength, `Keep the reason under ${reasonMaxLength} characters.`),
  publicNote: z.string().trim().max(publicNoteMaxLength, `Keep the public note under ${publicNoteMaxLength} characters.`),
};
const whyFields = { reason: "reason", publicNote: "publicNote" } as const;

function NoteField({
  id,
  label,
  hint,
  error,
  ...input
}: Readonly<ComponentProps<typeof Textarea> & { id: string; label: string; hint: string; error?: string }>) {
  return (
    <div className="grid gap-2">
      <Label htmlFor={id}>{label}</Label>
      <Textarea
        id={id}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? `${id}-hint ${id}-error` : `${id}-hint`}
        {...input}
      />
      <p id={`${id}-hint`} className="text-sm text-muted-foreground">
        {hint}
      </p>
      {error ? (
        <p id={`${id}-error`} className="text-sm text-destructive">
          {error}
        </p>
      ) : null}
    </div>
  );
}

const reasonField = {
  id: "change-reason",
  label: "Reason",
  hint: "Kept in the fixture's history, for your organisation only. Don't include personal details.",
  maxLength: reasonMaxLength,
};
const noteField = {
  id: "change-note",
  label: "Public note (optional)",
  hint: "Anyone can read it with the fixture. Don't include personal details.",
  maxLength: publicNoteMaxLength,
};

const rescheduleSchema = z.object({
  date: z.string().min(1, "Give the day."),
  time: z.string().min(1, "Give the start time."),
  venueId: z.string(),
  ...whySchema,
});
type RescheduleValues = z.infer<typeof rescheduleSchema>;
const rescheduleFields = { date: "date", time: "time", venueId: "venueId", ...whyFields } as const;

/** Moves a published fixture, or puts a postponed one back on (D13); conflicts that only warn take a tick, as in Publish. */
export function RescheduleFixtureDialog({
  edition,
  fixture,
  timeZone,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: FixtureDialogProps & Readonly<{ timeZone: string }>) {
  const [opened] = useState(fixture);
  const postponed = opened.status === "POSTPONED";
  const save = useRescheduleFixture(edition, opened);
  const reload = useReloadFixtures(edition);
  const [reviewed, setReviewed] = useState(false);
  const form = useForm<RescheduleValues>({
    resolver: zodResolver(rescheduleSchema),
    defaultValues: {
      date: opened.schedule?.localDate ?? "",
      time: opened.schedule?.localTime ?? "",
      venueId: opened.venue?.id ?? "",
      reason: "",
      publicNote: "",
    },
  });
  const { setError, register, control } = form;
  useEffect(() => {
    applyFieldErrors(save.error, rescheduleFields, setError);
  }, [save.error, setError]);
  const errors = form.formState.errors;
  // Whose clocks the time is by: the venue's, whose zone a fixture gives only with its date.
  const [zone, setZone] = useState<string | null>(opened.venue ? (opened.schedule?.timeZone ?? null) : timeZone);

  // The conflicts are those of the schedule that was sent: another one is checked anew.
  const [date, time, venueId] = useWatch({ control, name: ["date", "time", "venueId"] });
  const refused = publishConflicts(save.error);
  const sent = save.variables;
  const same = sent?.date === date && sent.time === time && sent.venueId === (venueId || null);
  const conflicts = same ? (refused?.items.find((item) => item.id === opened.id)?.conflicts ?? []) : [];
  const confirmable = same && refused?.confirmable === true && conflicts.length > 0;
  const waitsForTick = confirmable && !reviewed;

  const submit = form.handleSubmit((values) =>
    save.mutate(
      {
        ...values,
        venueId: values.venueId || null,
        publicNote: values.publicNote || null,
        conflictsReviewed: confirmable && reviewed,
      },
      {
        onSuccess: (saved) => onSaved(`Rescheduled ${scheduledWords(saved, timeZone)}`),
        onError: () => setReviewed(false),
      },
    ),
  );

  return (
    <CommandDialog
      title={`Reschedule: ${fixtureName(opened)}`}
      description={
        postponed
          ? "The fixture is postponed: a day and time put it back on. The public sees the change."
          : "The fixture is published: the public sees its new time or venue, and that it was rescheduled."
      }
      submitLabel="Reschedule"
      pending={save.isPending}
      error={save.error}
      showAlert={save.error !== null && needsAlert(save.error, rescheduleFields) && (refused === null || same)}
      confirmDisabled={waitsForTick}
      confirmDescribedBy="reschedule-reviewed-label"
      onSubmit={() => {
        if (!waitsForTick) void submit();
      }}
      onOpenChange={onOpenChange}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <div className="grid items-start gap-4 tablet:grid-cols-2">
        <FormField id="reschedule-date" type="date" label="Date" error={errors.date?.message} {...register("date")} />
        <FormField
          id="reschedule-time"
          type="time"
          label="Start time"
          hint={zone === null ? "By the venue's clocks." : `By the clocks of ${zone}.`}
          error={errors.time?.message}
          {...register("time")}
        />
      </div>
      <Controller
        control={control}
        name="venueId"
        render={({ field }) => (
          <VenueField
            id="reschedule-venue"
            edition={edition}
            legend="Venue"
            value={field.value}
            onChange={(id, venue) => {
              field.onChange(id);
              setZone(venue?.timeZone ?? timeZone);
            }}
            saved={opened.venue}
            error={errors.venueId?.message}
            clearLabel="To be confirmed"
          />
        )}
      />
      <NoteField {...reasonField} error={errors.reason?.message} {...register("reason")} />
      <NoteField {...noteField} error={errors.publicNote?.message} {...register("publicNote")} />
      {conflicts.length > 0 ? (
        <ConflictList fixture={opened} conflicts={conflicts} editionId={edition.id} timeZone={timeZone} stops="Fix before rescheduling" />
      ) : null}
      {confirmable ? (
        <div className="flex min-h-11 items-center gap-3">
          <Checkbox id="reschedule-reviewed" checked={reviewed} onCheckedChange={(checked) => setReviewed(checked === true)} />
          <Label id="reschedule-reviewed-label" htmlFor="reschedule-reviewed" className="font-normal">
            I&apos;ve reviewed these conflicts: reschedule anyway
          </Label>
        </div>
      ) : null}
    </CommandDialog>
  );
}

const moveSchema = z.object(whySchema);
const moves = {
  postpone: {
    title: "Postpone",
    description: "The fixture stays public as postponed, without a date, until it is rescheduled.",
    submitLabel: "Postpone",
    done: "Postponed",
  },
  cancel: {
    title: "Cancel fixture",
    description: "The fixture stays public as cancelled. It can't be put back on, but a fixture of the draw can be replaced.",
    submitLabel: "Cancel fixture",
    done: "Cancelled",
  },
} as const;

/** Postpones or cancels a published fixture (D14), with a reason and a note for the public. */
export function MoveFixtureDialog({
  edition,
  fixture,
  move,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: FixtureDialogProps & Readonly<{ move: "postpone" | "cancel" }>) {
  const [opened] = useState(fixture);
  const save = useMoveFixture(edition, opened, move);
  const reload = useReloadFixtures(edition);
  const form = useForm<z.infer<typeof moveSchema>>({
    resolver: zodResolver(moveSchema),
    defaultValues: { reason: "", publicNote: "" },
  });
  const { setError } = form;
  useEffect(() => {
    applyFieldErrors(save.error, whyFields, setError);
  }, [save.error, setError]);
  const errors = form.formState.errors;
  const words = moves[move];

  const submit = form.handleSubmit(({ reason, publicNote }) =>
    save.mutate({ reason, publicNote: publicNote || null }, { onSuccess: () => onSaved(`${words.done} ${fixtureName(opened)}.`) }),
  );

  return (
    <CommandDialog
      title={`${words.title}: ${fixtureName(opened)}`}
      description={words.description}
      submitLabel={words.submitLabel}
      dismissLabel="Close"
      pending={save.isPending}
      error={save.error}
      showAlert={save.error !== null && needsAlert(save.error, whyFields)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <NoteField {...reasonField} error={errors.reason?.message} {...form.register("reason")} />
      <NoteField {...noteField} error={errors.publicNote?.message} {...form.register("publicNote")} />
    </CommandDialog>
  );
}

/** Adds a draft in place of a cancelled fixture, with its sides and its place in the round (D7). */
export function ReplaceFixtureDialog({
  edition,
  fixture,
  pairingId,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: FixtureDialogProps & Readonly<{ pairingId: string }>) {
  const replace = useReplaceFixture(edition);
  const reload = useReloadFixtures(edition);
  const name = fixtureName(fixture);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Add a replacement: ${name}`}
      description="A new draft between the same sides, in the same round, without a date. The cancelled fixture stays as it is."
      confirmLabel="Add replacement"
      pending={replace.isPending}
      error={replace.error}
      onConfirm={() =>
        replace.mutate(pairingId, {
          onSuccess: (added) => onSaved(`Added a replacement for ${name} to ${humanizeCode(added.round.code)}, as a draft without a date.`),
        })
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

/** When a published fixture was published, moved, postponed or cancelled, and why. */
export function FixtureHistoryDialog({
  edition,
  fixture,
  timeZone,
  onOpenChange,
}: Pick<FixtureDialogProps, "edition" | "fixture" | "onOpenChange"> & Readonly<{ timeZone: string }>) {
  const detail = useFixture(edition, fixture.id);
  const closeAutoFocus = useReturnFocus(true);
  return (
    <Dialog open onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90dvh] overflow-y-auto" onCloseAutoFocus={closeAutoFocus}>
        <DialogHeader>
          <DialogTitle>{`History: ${fixtureName(fixture)}`}</DialogTitle>
          <DialogDescription>Newest first. The reasons are for your organisation only.</DialogDescription>
        </DialogHeader>
        {detail.isError ? (
          <ProblemAlert error={detail.error} />
        ) : detail.data && !detail.isFetching ? (
          <ol aria-label="History" className="grid gap-3">
            {fixtureHistory(detail.data, timeZone).map((entry) => (
              <li key={entry.key} className="grid min-w-0 gap-0.5 rounded-md border p-3 text-sm">
                <p className="break-words font-medium">{entry.what}</p>
                <p className="text-muted-foreground">{formatDateTime(entry.occurredAt, timeZone)}</p>
                {entry.reason ? <p className="break-words">Reason: {entry.reason}</p> : null}
                {entry.publicNote ? <p className="break-words">Public note: {entry.publicNote}</p> : null}
              </li>
            ))}
          </ol>
        ) : (
          <Loading />
        )}
        <DialogFooter>
          <Button variant="outline" onClick={() => onOpenChange(false)}>
            Close
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
