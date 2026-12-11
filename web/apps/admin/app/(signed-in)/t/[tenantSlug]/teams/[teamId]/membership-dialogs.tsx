"use client";

// A player membership's status changes (S08 D5; state-machines.md, Team Operations): suspend (`ACTIVE → SUSPENDED`,
// reason required: `REQUIRED_WITH_REASON`), reinstate (`SUSPENDED → ACTIVE`, reason optional), end (`ACTIVE |
// SUSPENDED → ENDED`: the end reason, the last day as a member, a note, needed with "Other") and, for a past
// membership recorded by mistake, "Added in error" (Q70: it keeps its last day). Each sends the version its dialog
// opened on; a conflict offers to read the list again. The refusal stays in the dialog.
import { zodResolver } from "@hookform/resolvers/zod";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { ActionDialog } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { FormField } from "@/components/form-field";
import { SelectField } from "@/components/select-field";
import { formatDay } from "@/lib/entitlements";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import {
  endNoteMaxLength,
  endReasonLabels,
  endReasons,
  useChangeMembershipStatus,
  useReloadTeamPlayers,
  type MembershipEndReason,
  type PlayerMembership,
} from "../players-data";

export type MembershipDialogKind = "suspend" | "reinstate" | "end" | "void";

type DialogProps = Readonly<{
  teamId: string;
  membership: PlayerMembership;
  /** The tenant's today (`YYYY-MM-DD`): the latest last day. */
  today: string;
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>;

const keptHint = "Kept in the membership's history and the audit trail with your name. Don't include personal details.";

export function MembershipDialog({ kind, ...props }: DialogProps & { kind: MembershipDialogKind }) {
  switch (kind) {
    case "suspend":
      return <SuspendDialog {...props} />;
    case "reinstate":
      return <ReinstateDialog {...props} />;
    case "end":
      return <EndDialog {...props} />;
    case "void":
      return <VoidDialog {...props} />;
  }
}

function SuspendDialog({ teamId, membership, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const change = useChangeMembershipStatus(teamId, membership);
  const reload = useReloadTeamPlayers(teamId);
  const name = membership.person.displayName;
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Suspend: ${name}`}
      description="They stay a member of the team: the membership keeps its days, its shirt number and its place in the membership rules. It can be reinstated."
      confirmLabel="Suspend"
      destructive
      withReason
      reasonHint={keptHint}
      pending={change.isPending}
      error={change.error}
      onConfirm={(reason) =>
        change.mutate({ kind: "suspend", reason: reason ?? "" }, { onSuccess: () => onSaved(`${name}: suspended.`) })
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

function ReinstateDialog({ teamId, membership, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const change = useChangeMembershipStatus(teamId, membership);
  const reload = useReloadTeamPlayers(teamId);
  const name = membership.person.displayName;
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Reinstate: ${name}`}
      description="The membership is active again."
      confirmLabel="Reinstate"
      withReason="optional"
      reasonHint={keptHint}
      pending={change.isPending}
      error={change.error}
      onConfirm={(reason) =>
        change.mutate({ kind: "reinstate", reason }, { onSuccess: () => onSaved(`${name}: reinstated.`) })
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

function VoidDialog({ teamId, membership, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const change = useChangeMembershipStatus(teamId, membership);
  const reload = useReloadTeamPlayers(teamId);
  const name = membership.person.displayName;
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Added in error: ${name}`}
      description={`This past membership (${membershipDays(membership)}) was recorded by mistake. It stays in the history but counts in no membership rule and makes no one a member. This can't be undone.`}
      confirmLabel="Mark as added in error"
      destructive
      withReason="optional"
      reasonHint={`A note replaces the membership's note. ${keptHint}`}
      pending={change.isPending}
      error={change.error}
      onConfirm={(note) =>
        change.mutate(
          { kind: "end", endReason: "ADDED_IN_ERROR", note },
          { onSuccess: () => onSaved(`${name}: marked as added in error.`) },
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

/** "1 Mar 2025 to 30 Jun 2026", or "Since 1 Mar 2025" for an open membership. */
export function membershipDays(membership: Pick<PlayerMembership, "startDate" | "endDate">): string {
  return membership.endDate
    ? `${formatDay(membership.startDate)} to ${formatDay(membership.endDate)}`
    : `Since ${formatDay(membership.startDate)}`;
}

/** The reasons offered for ending this membership: "Loan returned" only ends a loan. */
export function endReasonsFor(membership: Pick<PlayerMembership, "isLoan">): MembershipEndReason[] {
  return endReasons.filter((reason) => reason !== "LOAN_RETURNED" || membership.isLoan);
}

type EndValues = { endReason: string; endDate: string; note: string };
const endFields = { endReason: "endReason", endDate: "endDate", note: "note" } as const;

function endSchema(startDate: string, today: string) {
  return z
    .object({ endReason: z.string(), endDate: z.string(), note: z.string() })
    .superRefine((values, context) => {
      if (!values.endReason) {
        context.addIssue({ code: "custom", path: ["endReason"], message: "Choose why the membership ends." });
      }
      const note = values.note.trim();
      if (values.endReason === "OTHER" && !note) {
        context.addIssue({ code: "custom", path: ["note"], message: "Say why: \"Other\" needs a note." });
      }
      if (note.length > endNoteMaxLength) {
        context.addIssue({ code: "custom", path: ["note"], message: `Keep the note under ${endNoteMaxLength} characters.` });
      }
      // A membership added in error is void whatever its last day: the form doesn't ask for one.
      if (values.endReason === "ADDED_IN_ERROR") {
        return;
      }
      if (!values.endDate) {
        context.addIssue({ code: "custom", path: ["endDate"], message: "Give their last day as a member." });
      } else if (values.endDate < startDate) {
        context.addIssue({
          code: "custom",
          path: ["endDate"],
          message: `The last day can't be before the membership started (${formatDay(startDate)}).`,
        });
      } else if (values.endDate > today) {
        context.addIssue({ code: "custom", path: ["endDate"], message: "The last day can't be after today." });
      }
    });
}

function EndDialog({ teamId, membership, today, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const change = useChangeMembershipStatus(teamId, membership);
  const reload = useReloadTeamPlayers(teamId);
  const name = membership.person.displayName;
  const form = useForm<EndValues>({
    resolver: zodResolver(endSchema(membership.startDate, today)),
    defaultValues: { endReason: "", endDate: today, note: "" },
  });
  const endReason = useWatch({ control: form.control, name: "endReason" });
  const voids = endReason === "ADDED_IN_ERROR";
  const { errors } = form.formState;
  const noteError = errors.note?.message;

  const submit = form.handleSubmit((values) => {
    const reason = values.endReason as MembershipEndReason;
    const note = values.note.trim() || undefined;
    change.mutate(
      { kind: "end", endReason: reason, endDate: reason === "ADDED_IN_ERROR" ? undefined : values.endDate, note },
      {
        onSuccess: () =>
          onSaved(reason === "ADDED_IN_ERROR" ? `${name}: marked as added in error.` : `${name}: membership ended.`),
        onError: (error) => applyFieldErrors(error, endFields, form.setError),
      },
    );
  });

  return (
    <CommandDialog
      title={`End membership: ${name}`}
      description={`${membershipDays(membership)}. They move to the team's past players; the membership and its history are kept.`}
      submitLabel="End membership"
      pending={change.isPending}
      error={change.error}
      showAlert={change.error !== null && needsAlert(change.error, endFields)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <SelectField id="end-reason" label="Why it ends" error={errors.endReason?.message} {...form.register("endReason")}>
        <option value="">Choose a reason</option>
        {endReasonsFor(membership).map((reason) => (
          <option key={reason} value={reason}>
            {endReasonLabels[reason]}
          </option>
        ))}
      </SelectField>
      {voids ? (
        <p className="text-sm text-muted-foreground">
          The membership was recorded by mistake: it stays in the history but counts in no membership rule and makes no
          one a member, on any day.
        </p>
      ) : (
        <FormField
          id="end-date"
          label="Last day as a member"
          type="date"
          min={membership.startDate}
          max={today}
          hint={`From ${formatDay(membership.startDate)} to today.`}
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
            {keptHint}
          </p>
        )}
      </div>
    </CommandDialog>
  );
}
