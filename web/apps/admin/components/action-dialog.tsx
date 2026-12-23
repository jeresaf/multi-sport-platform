"use client";

import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@msp/ui/components/dialog";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useEffect, type ReactNode } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { ConflictAlert } from "@/components/conflict-alert";
import { ProblemAlert } from "@/components/problem-alert";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useReturnFocus } from "./return-focus";

export const reasonMaxLength = 500;

const reasonSchema = z.object({
  reason: z
    .string()
    .trim()
    .min(1, "Give a reason: it is kept in the audit trail.")
    .max(reasonMaxLength, `Keep the reason under ${reasonMaxLength} characters.`),
});
const optionalReasonSchema = z.object({
  reason: z.string().trim().max(reasonMaxLength, `Keep the reason under ${reasonMaxLength} characters.`),
});
const noReasonSchema = z.object({ reason: z.string() });
type ReasonValues = { reason: string };
const fields = { reason: "reason" } as const;

type ActionDialogProps = {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description: ReactNode;
  confirmLabel: string;
  /** A change that takes something away (suspend, remove, revoke) is shown in the danger colour. */
  destructive?: boolean;
  /**
   * The action is audited with a reason (`REQUIRED_WITH_REASON`): the dialog asks for one (admin-app.md). "optional":
   * the dialog offers the box, and an empty one sends no reason.
   */
  withReason?: boolean | "optional";
  pending: boolean;
  error: unknown;
  onConfirm: (reason: string | undefined) => void;
  /** After a concurrency conflict: read the record again and close the dialog. */
  onReload: () => void;
  /** The reason box's label, when what it holds isn't called a reason (a note, say); "(optional)" is added as needed. */
  reasonLabel?: string;
  /** Under the reason: who keeps and sees it. Every reason is permanent, so it always says not to include personal data. */
  reasonHint?: string;
  /** The change no longer applies (the record was read again after a refusal): its refusal stays, confirming doesn't. */
  confirmDisabled?: boolean;
  /** Where focus goes when the dialog closes (by default, back to what had it when the dialog opened). */
  onCloseAutoFocus?: (event: Event) => void;
  /** Under the refusal's message: what the refusal names (the record holding a name, say). */
  errorDetail?: ReactNode;
};

/** Confirms a change, asking for its reason when the action needs one; the API's refusal stays in the dialog. */
export function ActionDialog({
  open,
  onOpenChange,
  title,
  description,
  confirmLabel,
  destructive = false,
  withReason = false,
  pending,
  error,
  onConfirm,
  onReload,
  onCloseAutoFocus,
  errorDetail,
  confirmDisabled = false,
  reasonLabel = "Reason",
  reasonHint = "Kept in the audit trail with your name. Don't include personal details.",
}: Readonly<ActionDialogProps>) {
  const form = useForm<ReasonValues>({
    resolver: zodResolver(
      withReason === "optional" ? optionalReasonSchema : withReason ? reasonSchema : noReasonSchema,
    ),
    defaultValues: { reason: "" },
  });
  const { reset, setError } = form;

  useEffect(() => {
    if (open) {
      reset({ reason: "" });
    }
  }, [open, reset]);
  useEffect(() => {
    applyFieldErrors(error, fields, setError);
  }, [error, setError]);

  const closeAutoFocus = useReturnFocus(open, onCloseAutoFocus);

  const reasonError = form.formState.errors.reason?.message;
  const conflict = isConcurrencyConflict(error);

  return (
    <Dialog open={open} onOpenChange={(next) => !pending && onOpenChange(next)}>
      <DialogContent onCloseAutoFocus={closeAutoFocus}>
        <form
          className="grid gap-4"
          noValidate
          onSubmit={form.handleSubmit(({ reason }) => onConfirm(withReason ? reason.trim() || undefined : undefined))}
        >
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
            <DialogDescription>{description}</DialogDescription>
          </DialogHeader>
          {conflict ? (
            <ConflictAlert onReload={onReload} />
          ) : error && needsAlert(error, fields) ? (
            <ProblemAlert error={error}>{errorDetail}</ProblemAlert>
          ) : null}
          {withReason ? (
            <div className="grid gap-2">
              <Label htmlFor="action-reason">{withReason === "optional" ? `${reasonLabel} (optional)` : reasonLabel}</Label>
              <Textarea
                id="action-reason"
                maxLength={reasonMaxLength}
                aria-invalid={reasonError ? true : undefined}
                aria-describedby={reasonError ? "action-reason-error" : "action-reason-hint"}
                {...form.register("reason")}
              />
              {reasonError ? (
                <p id="action-reason-error" className="text-sm text-destructive">
                  {reasonError}
                </p>
              ) : (
                <p id="action-reason-hint" className="text-sm text-muted-foreground">
                  {reasonHint}
                </p>
              )}
            </div>
          ) : null}
          <DialogFooter>
            <Button variant="outline" disabled={pending} onClick={() => onOpenChange(false)}>
              Cancel
            </Button>
            <Button type="submit" variant={destructive ? "destructive" : "default"} disabled={pending || conflict || confirmDisabled}>
              {pending ? "Saving…" : confirmLabel}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
