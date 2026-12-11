"use client";

// A player membership's status changes (S08 D5; state-machines.md, Team Operations): suspend (`ACTIVE → SUSPENDED`,
// reason required: `REQUIRED_WITH_REASON`), reinstate (`SUSPENDED → ACTIVE`, reason optional), end (`ACTIVE |
// SUSPENDED → ENDED`: the end reason, the last day as a member, a note, needed with "Other") and, for a past
// membership recorded by mistake, "Added in error" (Q70: it keeps its last day). Each sends the version its dialog
// opened on; a conflict offers to read the list again. The refusal stays in the dialog. Edit (D9) replaces an open
// membership's first day, position and shirt number: a number another member wears is said on the field (and "Use it
// anyway" when the team rules warn), a first day that clashes with another membership is said on the day.
import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { ActionDialog } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { FormField } from "@/components/form-field";
import { SelectField } from "@/components/select-field";
import { formatDay } from "@/lib/entitlements";
import { useState } from "react";
import { isApiProblem } from "@/lib/api";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useSportLabels } from "../../people/[personId]/sport-labels";
import {
  endNoteMaxLength,
  endReasonLabels,
  endReasons,
  shirtNumberPattern,
  useChangeMembershipStatus,
  useReloadTeamPlayers,
  useUpdateMembership,
  type MembershipEndReason,
  type PlayerMembership,
} from "../players-data";
import { answeredCodes, clashMessage, numberReviewCode, shirtNumberMessage } from "./membership-refusals";

export type MembershipDialogKind = "edit" | "suspend" | "reinstate" | "end" | "void";

type DialogProps = Readonly<{
  teamId: string;
  /** The team's sport variant: its definition names the positions (AR-29). */
  variant: string;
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
    case "edit":
      return <EditDialog {...props} />;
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
      reasonLabel="Note"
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
      // Choosing "Added in error" voids the membership: the dialog says so (review #156 R3).
      title={voids ? `Added in error: ${name}` : `End membership: ${name}`}
      description={`${membershipDays(membership)}. They move to the team's past players; the membership and its history are kept.`}
      submitLabel={voids ? "Mark as added in error" : "End membership"}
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
        {endReasons.map((reason) => (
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

type EditValues = { startDate: string; position: string; shirtNumber: string };
const editFields = { startDate: "startDate", position: "position", shirtNumber: "shirtNumber" } as const;

function editSchema(today: string) {
  return z
    .object({ startDate: z.string(), position: z.string(), shirtNumber: z.string() })
    .superRefine((values, context) => {
      if (!values.startDate) {
        context.addIssue({ code: "custom", path: ["startDate"], message: "Give their first day as a member." });
      } else if (values.startDate > today) {
        context.addIssue({ code: "custom", path: ["startDate"], message: "The first day can't be after today." });
      }
      const number = values.shirtNumber.trim();
      if (number && !shirtNumberPattern.test(number)) {
        context.addIssue({ code: "custom", path: ["shirtNumber"], message: "One to three digits, such as 9 or 00." });
      }
    });
}

function EditDialog({ teamId, variant, membership, today, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const update = useUpdateMembership(teamId, membership);
  const reload = useReloadTeamPlayers(teamId);
  const labels = useSportLabels([variant]);
  const positions = labels.definition(variant)?.positions ?? [];
  const name = membership.person.displayName;
  const form = useForm<EditValues>({
    resolver: zodResolver(editSchema(today)),
    defaultValues: {
      startDate: membership.startDate,
      position: membership.position ?? "",
      shirtNumber: membership.shirtNumber ?? "",
    },
  });
  const shirtNumber = useWatch({ control: form.control, name: "shirtNumber" });
  const [reviewedNumber, setReviewedNumber] = useState<string | null>(null);
  const { errors } = form.formState;
  // A position the definition no longer has stays a choice until it is changed.
  const kept =
    membership.position && !positions.some((item) => item.code === membership.position)
      ? [{ code: membership.position, label: labels.position(variant, membership.position) }]
      : [];

  const send = (values: EditValues, reviewed = false) => {
    const number = values.shirtNumber.trim();
    update.mutate(
      {
        startDate: values.startDate,
        position: values.position || null,
        shirtNumber: number || null,
        shirtNumberReviewed: number !== "" && (reviewed || reviewedNumber === number),
      },
      {
        onSuccess: () => onSaved(`${name}: membership changed.`),
        onError: (error) => {
          const numberMessage = shirtNumberMessage(error, number);
          const clash = clashMessage(error, name);
          if (numberMessage) {
            form.setError(
              "shirtNumber",
              { type: isApiProblem(error, numberReviewCode) ? "review" : "server", message: numberMessage },
              { shouldFocus: true },
            );
          } else if (clash) {
            // An update can't end another membership (D9): the first day is changed, or that membership first.
            form.setError("startDate", { type: "server", message: clash }, { shouldFocus: true });
          } else {
            applyFieldErrors(error, editFields, form.setError);
          }
        },
      },
    );
  };
  const submit = form.handleSubmit((values) => send(values));
  const answered = isApiProblem(update.error) && answeredCodes.includes(update.error.problem.code);

  return (
    <CommandDialog
      title={`Edit membership: ${name}`}
      description={`${membershipDays(membership)}. Corrects the first day, the position and the shirt number; the loan flag doesn't change (end the membership and add another).`}
      submitLabel="Save changes"
      pending={update.isPending}
      error={update.error}
      showAlert={update.error !== null && !answered && needsAlert(update.error, editFields)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <FormField
        id="edit-membership-start"
        label="First day"
        type="date"
        max={today}
        error={errors.startDate?.message}
        {...form.register("startDate")}
      />
      <SelectField
        id="edit-membership-position"
        label="Position (optional)"
        hint={labels.definitionFailed(variant) ? "The sport's positions can't be read now." : undefined}
        error={errors.position?.message}
        {...form.register("position")}
      >
        <option value="">None</option>
        {[...kept, ...positions].map((item) => (
          <option key={item.code} value={item.code}>
            {item.label}
          </option>
        ))}
      </SelectField>
      <FormField
        id="edit-membership-number"
        label="Shirt number (optional)"
        inputMode="numeric"
        autoComplete="off"
        maxLength={3}
        hint="One to three digits. 0 and 00 are different numbers."
        error={errors.shirtNumber?.message}
        {...form.register("shirtNumber", { onChange: () => setReviewedNumber(null) })}
      />
      {errors.shirtNumber?.type === "review" ? (
        <div>
          <Button
            type="button"
            variant="outline"
            disabled={update.isPending}
            onClick={() => {
              setReviewedNumber(shirtNumber.trim());
              void form.handleSubmit((values) => send(values, true))();
            }}
          >
            {`Use ${shirtNumber.trim()} anyway`}
          </Button>
        </div>
      ) : null}
    </CommandDialog>
  );
}
