"use client";

// Ending a player membership or a staff assignment (S08 D5, D10): the end reason, the last day (from the first day to
// the tenant's today) and a note, needed with "Other". "Added in error" voids the record whatever its days (Q68): the
// form then asks for no last day and the dialog names what it does. The refusal stays in the dialog; a concurrency
// conflict offers to read the list again. Players and staff differ only in their words and the reasons they offer.
import { zodResolver } from "@hookform/resolvers/zod";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { CommandDialog } from "@/components/command-dialog";
import { FormField } from "@/components/form-field";
import { SelectField } from "@/components/select-field";
import { formatDay } from "@/lib/entitlements";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { endNoteMaxLength, endReasonLabels, type MembershipEndReason } from "../players-data";

/** "1 Mar 2025 to 30 Jun 2026", or "Since 1 Mar 2025" for an open membership or assignment. */
export function recordDays(record: Readonly<{ startDate: string; endDate?: string | null }>): string {
  return record.endDate
    ? `${formatDay(record.startDate)} to ${formatDay(record.endDate)}`
    : `Since ${formatDay(record.startDate)}`;
}

/** What the dialog calls the record and its people. */
export type EndWords = Readonly<{
  /** "membership" or "assignment". */
  noun: string;
  /** After "Last day": "as a member", "on the staff". */
  lastDay: string;
  /** Where an ended one goes, a sentence's start: "They move to the team's past players". */
  moves: string;
  /** What a void record no longer does, after "it stays in the history but". */
  voidEffect: string;
}>;

/** The history and audit hint shared by every reason and note on memberships and assignments. */
export function keptHint(noun: string): string {
  return `Kept in the ${noun}'s history and the audit trail with your name. Don't include personal details.`;
}

export type EndChange = { endReason: MembershipEndReason; endDate?: string; note?: string };

type EndValues = { endReason: string; endDate: string; note: string };
const endFields = { endReason: "endReason", endDate: "endDate", note: "note" } as const;

function endSchema(words: EndWords, startDate: string, today: string) {
  return z
    .object({ endReason: z.string(), endDate: z.string(), note: z.string() })
    .superRefine((values, context) => {
      if (!values.endReason) {
        context.addIssue({ code: "custom", path: ["endReason"], message: `Choose why the ${words.noun} ends.` });
      }
      const note = values.note.trim();
      if (values.endReason === "OTHER" && !note) {
        context.addIssue({ code: "custom", path: ["note"], message: "Say why: \"Other\" needs a note." });
      }
      if (note.length > endNoteMaxLength) {
        context.addIssue({ code: "custom", path: ["note"], message: `Keep the note under ${endNoteMaxLength} characters.` });
      }
      // A record added in error is void whatever its last day: the form doesn't ask for one.
      if (values.endReason === "ADDED_IN_ERROR") {
        return;
      }
      if (!values.endDate) {
        context.addIssue({ code: "custom", path: ["endDate"], message: `Give their last day ${words.lastDay}.` });
      } else if (values.endDate < startDate) {
        context.addIssue({
          code: "custom",
          path: ["endDate"],
          message: `The last day can't be before the ${words.noun} started (${formatDay(startDate)}).`,
        });
      } else if (values.endDate > today) {
        context.addIssue({ code: "custom", path: ["endDate"], message: "The last day can't be after today." });
      }
    });
}

type EndDialogProps = Readonly<{
  words: EndWords;
  /** The person's display name. */
  name: string;
  record: Readonly<{ startDate: string; endDate?: string | null }>;
  /** The tenant's today (`YYYY-MM-DD`): the latest last day and the default. */
  today: string;
  /** The reasons offered, in order. */
  reasons: readonly MembershipEndReason[];
  pending: boolean;
  error: unknown;
  onEnd: (change: EndChange, handlers: { onSuccess: () => void; onError: (error: unknown) => void }) => void;
  onSaved: (message: string) => void;
  onOpenChange: (open: boolean) => void;
  onReload: () => void;
  onCloseAutoFocus: (event: Event) => void;
}>;

export function EndDialog({
  words,
  name,
  record,
  today,
  reasons,
  pending,
  error,
  onEnd,
  onSaved,
  onOpenChange,
  onReload,
  onCloseAutoFocus,
}: EndDialogProps) {
  const form = useForm<EndValues>({
    resolver: zodResolver(endSchema(words, record.startDate, today)),
    defaultValues: { endReason: "", endDate: today, note: "" },
  });
  const endReason = useWatch({ control: form.control, name: "endReason" });
  const voids = endReason === "ADDED_IN_ERROR";
  const { errors } = form.formState;
  const noteError = errors.note?.message;
  const ended = `End ${words.noun}`;

  const submit = form.handleSubmit((values) => {
    const reason = values.endReason as MembershipEndReason;
    const note = values.note.trim() || undefined;
    onEnd(
      { endReason: reason, endDate: reason === "ADDED_IN_ERROR" ? undefined : values.endDate, note },
      {
        onSuccess: () =>
          onSaved(reason === "ADDED_IN_ERROR" ? `${name}: marked as added in error.` : `${name}: ${words.noun} ended.`),
        onError: (refusal) => applyFieldErrors(refusal, endFields, form.setError),
      },
    );
  });

  return (
    <CommandDialog
      // Choosing "Added in error" voids the record: the dialog says so (review #156 R3).
      title={voids ? `Added in error: ${name}` : `${ended}: ${name}`}
      description={`${recordDays(record)}. ${words.moves}; the ${words.noun} and its history are kept.`}
      submitLabel={voids ? "Mark as added in error" : ended}
      pending={pending}
      error={error}
      showAlert={error !== null && needsAlert(error, endFields)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onReload={onReload}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <SelectField id="end-reason" label="Why it ends" error={errors.endReason?.message} {...form.register("endReason")}>
        <option value="">Choose a reason</option>
        {reasons.map((reason) => (
          <option key={reason} value={reason}>
            {endReasonLabels[reason]}
          </option>
        ))}
      </SelectField>
      {voids ? (
        <p className="text-sm text-muted-foreground">
          {`The ${words.noun} was recorded by mistake: it stays in the history but ${words.voidEffect}.`}
        </p>
      ) : (
        <FormField
          id="end-date"
          label={`Last day ${words.lastDay}`}
          type="date"
          min={record.startDate}
          max={today}
          hint={`From ${formatDay(record.startDate)} to today.`}
          error={errors.endDate?.message}
          {...form.register("endDate")}
        />
      )}
      <div className="grid gap-2">
        <Label htmlFor="end-note">{endReason === "OTHER" ? "Note" : "Note (optional)"}</Label>
        <Textarea
          id="end-note"
          maxLength={endNoteMaxLength}
          aria-invalid={noteError ? true : undefined}
          aria-describedby={noteError ? "end-note-error" : "end-note-hint"}
          {...form.register("note")}
        />
        {noteError ? (
          <p id="end-note-error" className="text-sm text-destructive">
            {noteError}
          </p>
        ) : (
          <p id="end-note-hint" className="text-sm text-muted-foreground">
            {keptHint(words.noun)}
          </p>
        )}
      </div>
    </CommandDialog>
  );
}
