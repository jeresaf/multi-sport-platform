"use client";

// A draw's order given by hand (S09 D13, T6e3 plan): the entrants (and a bracket's byes) in a numbered list, each with
// Move up and Move down. Keyboard and screen-reader first: the buttons name the line, the focus stays on the line
// moved (on its other button at an end), and each move is announced with the line's new place.
import { Button } from "@msp/ui/components/button";
import { ArrowDown, ArrowUp } from "lucide-react";
import { useRef, useState } from "react";
import { moveLine, type OrderLine } from "../structure-data";

export function DrawOrderField({
  id,
  legend,
  hint,
  order,
  onChange,
  error,
}: Readonly<{
  id: string;
  legend: string;
  hint: string;
  order: readonly OrderLine[];
  onChange: (order: OrderLine[]) => void;
  error?: string;
}>) {
  const [announcement, setAnnouncement] = useState("");
  const list = useRef<HTMLOListElement>(null);
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;

  const move = (from: number, step: -1 | 1) => {
    const next = moveLine(order, from, step);
    const line = order[from]!;
    const place = from + step;
    onChange(next);
    setAnnouncement(`${line.name} moved to ${place + 1} of ${order.length}.`);
    // Keep the focus on the line moved: the button pressed, or the other one once the line reaches an end.
    requestAnimationFrame(() => {
      const atEnd = place === 0 || place === order.length - 1;
      const wanted = step === -1 ? (atEnd ? "down" : "up") : atEnd ? "up" : "down";
      list.current?.querySelector<HTMLButtonElement>(`[data-line="${line.key}"][data-move="${wanted}"]`)?.focus();
    });
  };

  return (
    <fieldset className="grid gap-2" aria-describedby={error ? `${hintId} ${errorId}` : hintId}>
      <legend className="font-medium">{legend}</legend>
      <p id={hintId} className="text-sm text-muted-foreground">
        {hint}
      </p>
      <ol ref={list} aria-label={legend} className="grid gap-2">
        {order.map((line, index) => (
          <li key={line.key} className="flex min-w-0 items-center gap-2 rounded-md border p-2">
            <span className="w-8 shrink-0 text-right tabular-nums text-muted-foreground">{index + 1}.</span>
            <span className={`min-w-0 flex-1 break-words ${line.registrationId ? "" : "text-muted-foreground"}`}>
              {line.name}
            </span>
            <Button
              type="button"
              variant="outline"
              size="icon"
              data-line={line.key}
              data-move="up"
              aria-label={`Move ${line.name} up${line.registrationId ? "" : ` (line ${index + 1})`}`}
              disabled={index === 0}
              onClick={() => move(index, -1)}
            >
              <ArrowUp aria-hidden="true" />
            </Button>
            <Button
              type="button"
              variant="outline"
              size="icon"
              data-line={line.key}
              data-move="down"
              aria-label={`Move ${line.name} down${line.registrationId ? "" : ` (line ${index + 1})`}`}
              disabled={index === order.length - 1}
              onClick={() => move(index, 1)}
            >
              <ArrowDown aria-hidden="true" />
            </Button>
          </li>
        ))}
      </ol>
      {error ? (
        <p id={errorId} className="text-sm text-destructive">
          {error}
        </p>
      ) : null}
      <p role="status" className="sr-only">
        {announcement}
      </p>
    </fieldset>
  );
}
