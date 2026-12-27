"use client";

import { Button } from "@msp/ui/components/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@msp/ui/components/dialog";
import type { ReactNode } from "react";
import { ConflictAlert } from "@/components/conflict-alert";
import { ProblemAlert } from "@/components/problem-alert";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { useReturnFocus } from "./return-focus";

/**
 * A command's form in a dialog: title, what it does, its alert, its fields and its buttons. The refusal stays in the
 * dialog; with `onReload`, a concurrency conflict offers to read the record again instead of saving.
 */
export function CommandDialog({
  title,
  description,
  submitLabel,
  dismissLabel = "Cancel",
  pending,
  error,
  showAlert,
  confirmDisabled = false,
  confirmDescribedBy,
  onSubmit,
  onOpenChange,
  onReload,
  onCloseAutoFocus,
  errorDetail,
  children,
}: Readonly<{
  title: string;
  description: ReactNode;
  submitLabel: string;
  /** The button that closes without doing it, when "Cancel" could be read as the command itself. */
  dismissLabel?: string;
  pending: boolean;
  error: unknown;
  showAlert: boolean;
  /** The command no longer applies (the record was read again after a refusal): its refusal stays, sending doesn't. */
  confirmDisabled?: boolean;
  /** The id of what says why the command is disabled, for assistive tech. */
  confirmDescribedBy?: string;
  onSubmit: () => void;
  onOpenChange: (open: boolean) => void;
  /** After a concurrency conflict: read the record again and close the dialog. */
  onReload?: () => void;
  /** Where focus goes when the dialog closes (by default, back to what had it when the dialog opened). */
  onCloseAutoFocus?: (event: Event) => void;
  /** Under the refusal's message: what the refusal means here (a full edition, say). */
  errorDetail?: ReactNode;
  children: ReactNode;
}>) {
  const conflict = onReload !== undefined && isConcurrencyConflict(error);
  // Open while mounted.
  const closeAutoFocus = useReturnFocus(true, onCloseAutoFocus);
  return (
    <Dialog open onOpenChange={(open) => !pending && onOpenChange(open)}>
      <DialogContent className="max-h-[90dvh] overflow-y-auto" onCloseAutoFocus={closeAutoFocus}>
        <form
          className="grid gap-4"
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            onSubmit();
          }}
        >
          <DialogHeader>
            <DialogTitle>{title}</DialogTitle>
            <DialogDescription>{description}</DialogDescription>
          </DialogHeader>
          {conflict ? <ConflictAlert onReload={onReload} /> : showAlert ? <ProblemAlert error={error}>{errorDetail}</ProblemAlert> : null}
          {children}
          <DialogFooter>
            <Button variant="outline" disabled={pending} onClick={() => onOpenChange(false)}>
              {dismissLabel}
            </Button>
            <Button
              type="submit"
              disabled={pending || confirmDisabled || conflict}
              aria-describedby={confirmDisabled ? confirmDescribedBy : undefined}
            >
              {pending ? "Saving…" : submitLabel}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  );
}
