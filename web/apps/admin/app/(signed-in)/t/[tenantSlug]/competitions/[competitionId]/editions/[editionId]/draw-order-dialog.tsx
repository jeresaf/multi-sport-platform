"use client";

// Run the draw in an order given by hand (a seeded or manual format), or override the format's draw with a manual order
// and a reason (S09 D13). The order starts as the entrants registered (a bracket's on its seed lines, the byes beside the
// top seeds); Move up and Move down change it. A bracket pair of two byes is refused before sending, as the server would. The API's refusals: a wrong order under the order, anything else (too few entrants, say) above.
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useState } from "react";
import { reasonMaxLength } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { fieldError } from "@/lib/form-errors";
import type { Edition } from "../edition-data";
import { byePair, useOverrideDraw, useReloadStructure, useRunDraw, type OrderLine } from "../structure-data";
import { DrawOrderField } from "./draw-order-field";

const reasonHintId = "draw-reason-hint";
const reasonErrorId = "draw-reason-error";

export function DrawOrderDialog({
  edition,
  mode,
  start,
  seeded,
  replaces,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: Readonly<{
  edition: Edition;
  /** `run`: the format's own draw, in this order; `override`: a manual order instead of the format's draw. */
  mode: "run" | "override";
  start: readonly OrderLine[];
  /** The order is the seeding (first seed first), not the lines as they are. */
  seeded: boolean;
  /** An unpublished draw exists, which this one replaces. */
  replaces: boolean;
  onOpenChange: (open: boolean) => void;
  onSaved: (announcement: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  const run = useRunDraw(edition);
  const override = useOverrideDraw(edition);
  const command = mode === "run" ? run : override;
  const reload = useReloadStructure(edition);
  // The entrants may have changed since the page read them: opened again, the dialog starts from those there are now.
  const onError = (error: unknown) => {
    if (fieldError(error, "order") !== undefined) void reload();
  };
  const [order, setOrder] = useState<OrderLine[]>(() => [...start]);
  const [reason, setReason] = useState("");
  const [reasonError, setReasonError] = useState<string | undefined>();
  const [orderChecked, setOrderChecked] = useState<string | undefined>();
  const orderRefusal = fieldError(command.error, "order");
  const orderError = orderChecked ?? orderRefusal;
  const reasonRefusal = fieldError(command.error, "reason");
  const byes = order.filter((line) => line.registrationId === null).length;

  const submit = () => {
    const twoByes = byes > 0 ? byePair(order) : null;
    if (twoByes !== null) {
      setOrderChecked(`Lines ${twoByes} and ${twoByes + 1} are both byes: move an entrant between them.`);
      return;
    }
    if (mode === "run") {
      run.mutate(order, { onSuccess: () => onSaved("The draw ran: its rounds are below."), onError });
      return;
    }
    const trimmed = reason.trim();
    if (trimmed === "") {
      setReasonError("Give a reason: it is kept with the draw and in the audit trail.");
      return;
    }
    override.mutate(
      { order, reason: trimmed },
      { onSuccess: () => onSaved("The draw ran in your order: its rounds are below."), onError },
    );
  };

  return (
    <CommandDialog
      title={mode === "run" ? `Run the draw: ${edition.label}` : `Override the draw: ${edition.label}`}
      description={
        <>
          {mode === "run"
            ? seeded
              ? "Put the entrants in seeding order, first seed first."
              : "Put the lines in the order the format uses them."
            : "The format's own draw is set aside: the lines are used in the order you give, and the reason is kept with the draw."}
          {replaces ? " This replaces the draw that isn't published; every draw is kept in the history." : ""}
        </>
      }
      submitLabel={mode === "run" ? "Run the draw" : "Draw in this order"}
      pending={command.isPending}
      error={command.error}
      showAlert={command.error !== null && orderRefusal === undefined && reasonRefusal === undefined}
      onSubmit={submit}
      onOpenChange={onOpenChange}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <DrawOrderField
        id="draw-order"
        legend={seeded && mode === "run" ? "Seeding order" : "Order"}
        hint={
          byes > 0
            ? `The bracket has ${order.length} lines: ${order.length - byes} entrants and ${byes === 1 ? "1 bye" : `${byes} byes`}. Lines 1 and 2, 3 and 4, and so on meet in the first round; a pair can't be two byes.`
            : "They start in the order they were registered."
        }
        order={order}
        onChange={(next) => {
          setOrder(next);
          setOrderChecked(undefined);
        }}
        error={orderError}
      />
      {orderRefusal ? (
        <p className="text-sm text-muted-foreground">
          If the entrants changed meanwhile, close this and open it again to start from those there are now.
        </p>
      ) : null}
      {mode === "override" ? (
        <div className="grid gap-2">
          <Label htmlFor="draw-reason">Reason</Label>
          <Textarea
            id="draw-reason"
            maxLength={reasonMaxLength}
            value={reason}
            onChange={(event) => {
              setReason(event.target.value);
              setReasonError(undefined);
            }}
            aria-invalid={reasonError || reasonRefusal ? true : undefined}
            aria-describedby={reasonError || reasonRefusal ? reasonErrorId : reasonHintId}
          />
          {reasonError || reasonRefusal ? (
            <p id={reasonErrorId} className="text-sm text-destructive">
              {reasonError ?? reasonRefusal}
            </p>
          ) : (
            <p id={reasonHintId} className="text-sm text-muted-foreground">
              {"Kept with the draw and in the audit trail with your name. Don't include personal details."}
            </p>
          )}
        </div>
      ) : null}
    </CommandDialog>
  );
}
