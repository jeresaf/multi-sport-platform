"use client";

// The roster editor's dialogs (S09 D9, D10, D21): add the team's players one at a time with a number and a position
// (the membership's as defaults), change an entry's number and position, remove an entry with a reason, and submit the
// roster from the version the page showed. Refusals that belong to a field are said there, naming who wears a number
// or which team holds a player; a refused submit lists the players who aren't eligible, with their reasons in words.
import { zodResolver } from "@hookform/resolvers/zod";
import { useEffect, useState } from "react";
import { useForm, useWatch, type UseFormSetError } from "react-hook-form";
import { z } from "zod";
import { ActionDialog } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { FormField } from "@/components/form-field";
import { SelectField } from "@/components/select-field";
import { isApiProblem } from "@/lib/api";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { todayIn, useTenantTimeZone } from "@/lib/tenant-settings";
import { useSportLabels } from "../../../../../../people/[personId]/sport-labels";
import { shirtNumberPattern } from "../../../../../../teams/players-data";
import type { Roster, RosterEntry } from "../../../roster-data";
import {
  answeredEntryCodes,
  ineligibleListed,
  isFull,
  personRefusal,
  shirtNumberRefusal,
  submitDescription,
  useAddRosterEntry,
  useReloadEditorRoster,
  useRemoveRosterEntry,
  useRosterCandidates,
  useSubmitRoster,
  useUpdateRosterEntry,
  type RosterCandidate,
  type RosterDoor,
} from "../../../roster-editor-data";

type DialogHandlers = Readonly<{
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string) => void;
}>;

const entryFields = { shirtNumber: "shirtNumber", position: "position" } as const;
const numberSchema = z
  .string()
  .refine((value) => value.trim() === "" || shirtNumberPattern.test(value.trim()), "One to three digits, such as 9 or 00.");

/** Puts a refusal of an entry's number or position under its field: who wears the number sent, or an unknown position. */
function applyEntryRefusal(
  error: unknown,
  sentNumber: string,
  form: "add" | "edit",
  setError: UseFormSetError<{ shirtNumber: string; position: string }>,
): void {
  applyFieldErrors(error, entryFields, setError);
  const number = shirtNumberRefusal(error, sentNumber, form);
  if (number) {
    setError("shirtNumber", { type: "server", message: number });
  }
  if (isApiProblem(error, "ROSTER_POSITION_UNKNOWN")) {
    setError("position", { type: "server", message: "Choose one of the sport's positions, or none." });
  }
}

/** A form's error alert: only for what isn't said beside a field. */
function showsAlert(error: unknown): boolean {
  if (error === null) {
    return false;
  }
  if (isApiProblem(error) && answeredEntryCodes.includes(error.problem.code)) {
    return false;
  }
  return needsAlert(error, entryFields);
}

/** The position choices: the sport's positions in its definition's words, or none until they are read. */
function PositionField({
  id,
  variant,
  error,
  emptyLabel = "None",
  ...select
}: Readonly<{ id: string; variant: string; error?: string; emptyLabel?: string } & React.ComponentProps<"select">>) {
  const labels = useSportLabels([variant]);
  const positions = labels.definition(variant)?.positions ?? [];
  const hint = labels.definitionFailed(variant) ? "The sport's positions couldn't be read: leave it empty for now." : undefined;
  return (
    <SelectField id={id} label="Position (optional)" error={error} hint={hint} {...select}>
      <option value="">{emptyLabel}</option>
      {positions.map((item) => (
        <option key={item.code} value={item.code}>
          {item.label}
        </option>
      ))}
    </SelectField>
  );
}

const addSchema = z.object({
  personId: z.string().min(1, "Choose a player."),
  shirtNumber: numberSchema,
  position: z.string(),
});
type AddValues = z.infer<typeof addSchema>;

/**
 * Adds the team's players on the roster's day (D10), one at a time: each with the membership's number and position,
 * which can be changed for this roster. The dialog stays open after each add so the next player can follow.
 */
export function AddPlayersDialog({
  door,
  roster,
  variant,
  onOpenChange,
  onSaved,
}: DialogHandlers & Readonly<{ door: RosterDoor; roster: Roster; variant: string }>) {
  const candidates = useRosterCandidates(door, roster.id, true);
  const add = useAddRosterEntry(door, roster.id);
  const labels = useSportLabels([variant]);
  const [added, setAdded] = useState("");
  // The number sent: a refusal names it, whatever the field holds since.
  const [sentNumber, setSentNumber] = useState("");
  const form = useForm<AddValues>({
    resolver: zodResolver(addSchema),
    defaultValues: { personId: "", shirtNumber: "", position: "" },
  });
  const { setError, setValue, reset, clearErrors } = form;
  const personId = useWatch({ control: form.control, name: "personId" });
  const items = candidates.data?.items ?? [];
  const chosen = items.find((item) => item.person.id === personId);
  const chosenName = chosen?.person.displayName ?? "The player";

  useEffect(() => {
    applyEntryRefusal(add.error, sentNumber, "add", setError);
  }, [add.error, sentNumber, setError]);

  const choose = (candidate: RosterCandidate) => {
    setValue("personId", candidate.person.id, { shouldValidate: true });
    setValue("shirtNumber", candidate.shirtNumber ?? "");
    setValue("position", candidate.position ?? "");
    clearErrors(["shirtNumber", "position"]);
    add.reset();
  };

  const submit = form.handleSubmit((values) => {
    const candidate = items.find((item) => item.person.id === values.personId);
    if (!candidate) {
      return;
    }
    const number = values.shirtNumber.trim();
    setSentNumber(number || (candidate.shirtNumber ?? ""));
    // Only what differs from the membership is sent; the API takes the membership's for the rest (D10).
    add.mutate(
      {
        personId: values.personId,
        shirtNumber: number === (candidate.shirtNumber ?? "") ? null : number || null,
        position: values.position === (candidate.position ?? "") ? null : values.position || null,
      },
      {
        onSuccess: (saved) => {
          const message = `${candidate.person.displayName} added to ${saved.team.name}'s roster.`;
          setAdded(message);
          onSaved(message);
          reset({ personId: "", shirtNumber: "", position: "" });
        },
      },
    );
  });

  const errors = form.formState.errors;
  const full = isFull(roster);
  const personError = errors.personId?.message ?? personRefusal(add.error, chosenName);
  const open = items.filter((item) => item.entryId === null);
  const position = (code: string | null) => (code === null ? null : labels.position(variant, code));

  return (
    <CommandDialog
      title={`Add players: ${roster.team.name}'s roster`}
      description={`The team's players on the roster's day, with their usual number and position. ${roster.entries.length} of at most ${roster.limits.max} entries.`}
      submitLabel="Add to roster"
      pending={add.isPending}
      error={add.error}
      showAlert={showsAlert(add.error)}
      confirmDisabled={full || open.length === 0}
      errorDetail={
        isApiProblem(add.error, "ROSTER_FULL") ? `The rules allow at most ${roster.limits.max} entries: remove one first.` : undefined
      }
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
    >
      <p role="status" className="sr-only">
        {added}
      </p>
      {full ? (
        <p className="text-sm text-muted-foreground">{`The roster is full: the rules allow at most ${roster.limits.max} entries.`}</p>
      ) : null}
      <fieldset
        className="grid gap-2"
        aria-describedby={personError ? "add-player-person-error" : undefined}
      >
        <legend className="mb-2 text-sm font-medium">Player</legend>
        {candidates.isPending ? <p className="text-sm text-muted-foreground">Loading the team&apos;s players…</p> : null}
        {candidates.isError ? (
          <p className="text-sm text-destructive">{"The team's players couldn't be read. Close the dialog and try again."}</p>
        ) : null}
        {candidates.isSuccess && items.length === 0 ? (
          <p className="text-sm text-muted-foreground">{"The team has no players on the roster's day: add them on the team's Players tab."}</p>
        ) : null}
        {candidates.isSuccess && items.length > 0 && open.length === 0 ? (
          <p className="text-sm text-muted-foreground">{"Every player of the team is on the roster."}</p>
        ) : null}
        <ul className="grid max-h-72 gap-1 overflow-y-auto">
          {items.map((item) => {
            const id = `add-player-${item.person.id}`;
            const onRoster = item.entryId !== null;
            const details = [
              item.shirtNumber ? `Number ${item.shirtNumber}` : null,
              position(item.position),
              item.isLoan ? "On loan" : null,
              onRoster ? "On the roster" : null,
            ].filter(Boolean);
            return (
              <li key={item.person.id}>
                <label
                  htmlFor={id}
                  className="flex min-h-11 cursor-pointer items-center gap-3 rounded-md px-2 py-1 hover:bg-muted has-[:disabled]:cursor-not-allowed has-[:disabled]:opacity-60"
                >
                  <input
                    id={id}
                    type="radio"
                    name="add-player-person"
                    className="size-4 accent-primary"
                    value={item.person.id}
                    checked={personId === item.person.id}
                    disabled={onRoster || full}
                    onChange={() => choose(item)}
                  />
                  <span className="grid min-w-0">
                    <span className="font-medium break-words">{item.person.displayName}</span>
                    {details.length > 0 ? (
                      <span className="text-sm text-muted-foreground">{details.join(" · ")}</span>
                    ) : null}
                  </span>
                </label>
              </li>
            );
          })}
        </ul>
        {personError ? (
          <p id="add-player-person-error" className="text-sm text-destructive">
            {personError}
          </p>
        ) : null}
      </fieldset>
      <FormField
        id="add-player-number"
        label="Shirt number (optional)"
        inputMode="numeric"
        autoComplete="off"
        maxLength={3}
        hint={
          chosen?.shirtNumber
            ? `The membership's number is ${chosen.shirtNumber}: an empty field keeps it. This roster's may differ.`
            : "One to three digits. 0 and 00 are different numbers."
        }
        error={errors.shirtNumber?.message}
        {...form.register("shirtNumber")}
      />
      <PositionField
        id="add-player-position"
        variant={variant}
        error={errors.position?.message}
        emptyLabel={chosen?.position ? `The membership's: ${labels.position(variant, chosen.position)}` : "None"}
        {...form.register("position")}
      />
    </CommandDialog>
  );
}

const editSchema = z.object({ shirtNumber: numberSchema, position: z.string() });
type EditValues = z.infer<typeof editSchema>;

/** Changes an active entry's number and position for this roster (an empty field clears it). */
export function EditEntryDialog({
  door,
  roster,
  entry,
  variant,
  onOpenChange,
  onSaved,
}: DialogHandlers & Readonly<{ door: RosterDoor; roster: Roster; entry: RosterEntry; variant: string }>) {
  const update = useUpdateRosterEntry(door, roster.id, entry.id);
  const form = useForm<EditValues>({
    resolver: zodResolver(editSchema),
    defaultValues: { shirtNumber: entry.shirtNumber ?? "", position: entry.position ?? "" },
  });
  const { setError } = form;
  const [sentNumber, setSentNumber] = useState("");
  useEffect(() => {
    applyEntryRefusal(update.error, sentNumber, "edit", setError);
  }, [update.error, sentNumber, setError]);
  const errors = form.formState.errors;
  const name = entry.person.displayName;

  const submit = form.handleSubmit((values) => {
    setSentNumber(values.shirtNumber.trim());
    update.mutate(
      { shirtNumber: values.shirtNumber.trim() || null, position: values.position || null },
      { onSuccess: () => onSaved(`${name}'s entry saved.`) },
    );
  });

  return (
    <CommandDialog
      title={`Number and position: ${name}`}
      description={`For ${roster.team.name}'s roster in this edition only: the membership in the team keeps its own.`}
      submitLabel="Save"
      pending={update.isPending}
      error={update.error}
      showAlert={showsAlert(update.error)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
    >
      <FormField
        id="edit-entry-number"
        label="Shirt number (optional)"
        inputMode="numeric"
        autoComplete="off"
        maxLength={3}
        hint="One to three digits. 0 and 00 are different numbers."
        error={errors.shirtNumber?.message}
        {...form.register("shirtNumber")}
      />
      <PositionField id="edit-entry-position" variant={variant} error={errors.position?.message} {...form.register("position")} />
    </CommandDialog>
  );
}

/** Removes an active entry with a reason (D9): it stays among the removed entries; adding the player again is a new entry. */
export function RemoveEntryDialog({
  door,
  roster,
  entry,
  onOpenChange,
  onSaved,
}: DialogHandlers & Readonly<{ door: RosterDoor; roster: Roster; entry: RosterEntry }>) {
  const remove = useRemoveRosterEntry(door, roster.id, entry.id);
  const reload = useReloadEditorRoster(door, roster.id);
  const name = entry.person.displayName;
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Remove from the roster: ${name}`}
      description={`${name} is listed with ${roster.team.name}'s removed entries, with today's date and your reason. Adding them again makes a new entry.`}
      confirmLabel="Remove"
      destructive
      withReason
      reasonHint="Kept with the entry and in the audit trail with your name. Don't include personal details."
      pending={remove.isPending}
      error={remove.error}
      onConfirm={(reason) =>
        remove.mutate(reason ?? "", { onSuccess: () => onSaved(`${name} removed from ${roster.team.name}'s roster.`) })
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
    />
  );
}

/**
 * Submits the roster from the version the page showed (`If-Match`). Every entry is checked again first; a roster with
 * players who aren't eligible is refused, and the dialog lists them with their reasons.
 */
export function SubmitRosterDialog({
  door,
  roster,
  onOpenChange,
  onSaved,
}: DialogHandlers & Readonly<{ door: RosterDoor; roster: Roster }>) {
  const [opened] = useState(() => ({ id: roster.id, version: roster.version }));
  const submit = useSubmitRoster(door, opened);
  const reload = useReloadEditorRoster(door, roster.id);
  const today = todayIn(useTenantTimeZone());
  const listed = ineligibleListed(submit.error, roster, today);
  const team = roster.team.name;
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Submit: ${team}'s roster`}
      description={submitDescription(roster)}
      confirmLabel="Submit"
      pending={submit.isPending}
      error={submit.error}
      confirmDisabled={listed.length > 0}
      errorDetail={
        listed.length > 0 ? (
          <div className="grid gap-2">
            <p>Remove these players, or ask the competition to override their eligibility, then submit again:</p>
            <ul className="grid gap-1">
              {listed.map((item) => (
                <li key={item.entryId}>
                  <span className="font-medium">{item.name}</span>
                  <ul className="list-disc ps-5">
                    {item.reasons.map((reason) => (
                      <li key={reason}>{reason}</li>
                    ))}
                  </ul>
                </li>
              ))}
            </ul>
          </div>
        ) : isApiProblem(submit.error, "ROSTER_TOO_SMALL") ? (
          `The rules ask for at least ${roster.limits.min} entries.`
        ) : isApiProblem(submit.error, "ROSTER_TOO_LARGE") ? (
          `The rules take at most ${roster.limits.max} entries: remove some, then submit again.`
        ) : undefined
      }
      onConfirm={() =>
        submit.mutate(undefined, {
          onSuccess: (saved) =>
            onSaved(saved.status === "APPROVED" ? `${team}'s roster submitted and approved.` : `${team}'s roster submitted.`),
        })
      }
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
    />
  );
}
