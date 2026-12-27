"use client";

// The Fixtures tab's changes to drafts (S10 D7, D8, D23; T6a2): dates and venues for many rounds, one draft's, an extra
// fixture, and deleting one added by hand. Refusals stay in the dialog; a draft is changed from the version it opened on.
import { zodResolver } from "@hookform/resolvers/zod";
import { Checkbox } from "@msp/ui/components/checkbox";
import { Label } from "@msp/ui/components/label";
import { createContext, useContext, useEffect, useState } from "react";
import { Controller, useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { ActionDialog } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { FormField } from "@/components/form-field";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { SelectField } from "@/components/select-field";
import { humanizeCode } from "@/lib/codes";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import type { Edition } from "../edition-data";
import {
  firstToDate,
  maxIntervalDays,
  maxKickOffs,
  parseKickOffs,
  plannedWords,
  planWords,
  scheduledWords,
  useAddFixture,
  useDiscardFixture,
  useScheduleFixture,
  useScheduleRounds,
  useVenueCandidates,
  venueLimit,
  type PlanResult,
  type VenueCandidate,
} from "../fixture-commands";
import { fixtureName, groupBy, roundName, useReloadFixtures, type Fixture, type FixtureRound } from "../fixture-data";
import { useRegistrations, type EditionRef } from "../registration-data";

export type DialogHandlers = Readonly<{
  edition: Edition;
  onOpenChange: (open: boolean) => void;
  onCloseAutoFocus: (event: Event) => void;
}>;

// The venue search reads its edition from here: RecordSearchField calls `useChoices(q)` with the text only.
const VenueSearch = createContext<EditionRef>({ id: "", competitionId: "" });

function useVenueChoices(q: string) {
  return useVenueCandidates(useContext(VenueSearch), q);
}

/** A venue found by name, among those the edition's fixtures can have. */
export function VenueField({
  id,
  edition,
  legend,
  value,
  onChange,
  saved,
  error,
  clearLabel,
}: Readonly<{
  id: string;
  edition: EditionRef;
  legend: string;
  value: string;
  onChange: (id: string, venue: VenueCandidate | null) => void;
  saved?: { id: string; name: string } | null;
  error?: string;
  clearLabel: string;
}>) {
  const { can } = useTenantWorkspace();
  return (
    <VenueSearch.Provider value={edition}>
      <RecordSearchField<VenueCandidate>
        id={id}
        noun="venue"
        legend={legend}
        hint={`At most ${venueLimit} are listed: type more of the name to find others.`}
        value={value}
        onChange={onChange}
        saved={saved}
        error={error}
        canSearch={can("fixture.venue_candidates")}
        noAccess="You can't search the venues."
        useChoices={useVenueChoices}
        nameOf={(venue) => venue.name}
        describe={(venue) => ({
          facts: venue.listsVariant ? venue.city : `${venue.city} · doesn't list the edition's sport variant`,
          unavailable: null,
        })}
        clearLabel={clearLabel}
        chosenMessage={(name) => `${name} chosen.`}
      />
    </VenueSearch.Provider>
  );
}

const planSchema = z
  .object({
    stageId: z.string(),
    fromRound: z.string(),
    toRound: z.string(),
    firstDate: z.string().min(1, "Give the first round's day."),
    intervalDays: z.string().refine((days) => /^\d+$/.test(days.trim()) && Number(days) >= 1 && Number(days) <= maxIntervalDays, {
      message: `Give a whole number of days from 1 to ${maxIntervalDays}.`,
    }),
    kickOffs: z.string().refine((text) => parseKickOffs(text) !== null, {
      message: `Give 1 to ${maxKickOffs} different times, earliest first: 09:00, 11:30.`,
    }),
    venue: z.enum(["HOME", "KEEP", "VENUE"]),
    venueId: z.string(),
    overwrite: z.boolean(),
  })
  .superRefine((plan, context) => {
    if (Number(plan.toRound) < Number(plan.fromRound)) {
      context.addIssue({ code: "custom", path: ["toRound"], message: "Choose a round that isn't before the first one." });
    }
    if (plan.venue === "VENUE" && plan.venueId === "") {
      context.addIssue({ code: "custom", path: ["venueId"], message: "Choose the venue." });
    }
  });
type PlanValues = z.infer<typeof planSchema>;
const planFields = {
  fromRound: "fromRound",
  toRound: "toRound",
  firstDate: "firstDate",
  intervalDays: "intervalDays",
  kickOffs: "kickOffs",
  venue: "venue",
  venueId: "venueId",
} as const;

/** Set dates and venues (D8): the published draw's rounds of one stage, a number of days apart. */
export function ScheduleRoundsDialog({
  edition,
  rounds: shownRounds,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: DialogHandlers &
  Readonly<{
    /** The published draw's rounds, in playing order. */
    rounds: readonly FixtureRound[];
    onSaved: (words: string, result: PlanResult) => void;
  }>) {
  const plan = useScheduleRounds(edition);
  // The rounds the dialog opened on: a refusal reads them again, and a reopened draw then leaves none.
  const [rounds] = useState(shownRounds);
  const stages = groupBy(rounds, (round) => round.stage.id);
  const start = firstToDate(rounds)!;
  /** The edition's first day is the first round's; a later round's day isn't guessed. */
  const dayOf = (round: FixtureRound | undefined) => (round === rounds[0] ? edition.startDate : "");
  const startingIn = (stageRounds: readonly FixtureRound[]) => {
    const first = firstToDate(stageRounds)!;
    return {
      stageId: first.stage.id,
      fromRound: String(first.round.number),
      toRound: String(stageRounds.at(-1)!.round.number),
      firstDate: dayOf(first),
    };
  };
  const form = useForm<PlanValues>({
    resolver: zodResolver(planSchema),
    defaultValues: {
      ...startingIn(rounds.filter((round) => round.stage.id === start.stage.id)),
      intervalDays: "7",
      kickOffs: "",
      venue: "HOME",
      venueId: "",
      overwrite: false,
    },
  });
  const { setError, setValue, register } = form;
  useEffect(() => {
    applyFieldErrors(plan.error, planFields, setError);
  }, [plan.error, setError]);
  const { errors, dirtyFields } = form.formState;
  const values = useWatch({ control: form.control }) as PlanValues;
  const stageRounds = rounds.filter((round) => round.stage.id === values.stageId);
  const words = planWords(
    {
      fromRound: Number(values.fromRound),
      toRound: Number(values.toRound),
      firstDate: values.firstDate,
      intervalDays: Number(values.intervalDays),
    },
    edition,
  );
  const options = stageRounds.map((round) => (
    <option key={round.round.id} value={round.round.number}>
      {humanizeCode(round.round.code)}
    </option>
  ));

  const submit = form.handleSubmit((sent) =>
    plan.mutate(
      {
        stageId: sent.stageId,
        fromRound: Number(sent.fromRound),
        toRound: Number(sent.toRound),
        firstDate: sent.firstDate,
        intervalDays: Number(sent.intervalDays),
        kickOffs: parseKickOffs(sent.kickOffs)!,
        venue: sent.venue,
        venueId: sent.venue === "VENUE" ? sent.venueId : null,
        overwrite: sent.overwrite,
      },
      { onSuccess: (result) => onSaved(plannedWords(result), result) },
    ),
  );

  return (
    <CommandDialog
      title={`Set dates and venues: ${edition.label}`}
      description="Dates the drafts of the rounds you choose, one round after the other. Published fixtures don't change."
      submitLabel="Set dates and venues"
      pending={plan.isPending}
      error={plan.error}
      showAlert={plan.error !== null && needsAlert(plan.error, planFields)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      {stages.length > 1 ? (
        <SelectField
          id="plan-stage"
          label="Stage"
          {...register("stageId", {
            onChange: (event: { target: { value: string } }) => {
              const next = startingIn(rounds.filter((round) => round.stage.id === event.target.value));
              setValue("fromRound", next.fromRound);
              setValue("toRound", next.toRound);
              setValue("firstDate", next.firstDate);
            },
          })}
        >
          {stages.map(({ key, items }) => (
            <option key={key} value={key}>
              {humanizeCode(items[0]!.stage.code)}
            </option>
          ))}
        </SelectField>
      ) : null}
      <div className="grid items-start gap-4 tablet:grid-cols-2">
        {/* Keyed by the stage: another stage's rounds are other options, and the select then takes the form's value again. */}
        <SelectField
          key={`from-${values.stageId}`}
          id="plan-from"
          label="From"
          error={errors.fromRound?.message}
          {...register("fromRound", {
            onChange: (event: { target: { value: string } }) => {
              if (!dirtyFields.firstDate) {
                setValue("firstDate", dayOf(stageRounds.find((round) => String(round.round.number) === event.target.value)));
              }
            },
          })}
        >
          {options}
        </SelectField>
        <SelectField key={`to-${values.stageId}`} id="plan-to" label="To" error={errors.toRound?.message} {...register("toRound")}>
          {options}
        </SelectField>
        <FormField id="plan-first" type="date" label="First round's day" error={errors.firstDate?.message} {...register("firstDate")} />
        <FormField
          id="plan-interval"
          type="number"
          inputMode="numeric"
          min={1}
          max={maxIntervalDays}
          label="Days between rounds"
          error={errors.intervalDays?.message}
          {...register("intervalDays")}
        />
      </div>
      {words ? <p className="text-sm">{words}</p> : null}
      <FormField
        id="plan-kick-offs"
        label="Start times"
        placeholder="09:00, 11:30"
        autoComplete="off"
        hint="By each venue's clocks, earliest first, separated by commas. Fixtures of a round at the same venue take them in turn; past the last one they share it, which shows as a conflict."
        error={errors.kickOffs?.message}
        {...register("kickOffs")}
      />
      <SelectField id="plan-venue" label="Venue" error={errors.venue?.message} {...register("venue")}>
        <option value="HOME">The home team&apos;s own venue</option>
        <option value="KEEP">Keep the venue each fixture has</option>
        <option value="VENUE">One venue for all</option>
      </SelectField>
      {values.venue === "VENUE" ? (
        <Controller
          control={form.control}
          name="venueId"
          render={({ field }) => (
            <VenueField
              id="plan-one-venue"
              edition={edition}
              legend="The venue for all"
              value={field.value}
              onChange={field.onChange}
              error={errors.venueId?.message}
              clearLabel="No venue"
            />
          )}
        />
      ) : null}
      <Controller
        control={form.control}
        name="overwrite"
        render={({ field }) => (
          <div className="flex min-h-11 items-center gap-3">
            <Checkbox id="plan-overwrite" checked={field.value} onCheckedChange={(checked) => field.onChange(checked === true)} />
            <Label htmlFor="plan-overwrite" className="font-normal">
              Also change drafts that already have a date
            </Label>
          </div>
        )}
      />
    </CommandDialog>
  );
}

const scheduleSchema = z
  .object({ date: z.string(), time: z.string(), venueId: z.string() })
  .superRefine(({ date, time }, context) => {
    if (date === "" && time !== "") context.addIssue({ code: "custom", path: ["date"], message: "Give the day too." });
    if (date !== "" && time === "") context.addIssue({ code: "custom", path: ["time"], message: "Give the time too." });
  });
type ScheduleValues = z.infer<typeof scheduleSchema>;
const scheduleFields = { date: "date", time: "time", venueId: "venueId" } as const;

/** One draft's date, time and venue (D8): what is left empty is cleared. */
export function ScheduleFixtureDialog({
  edition,
  fixture,
  timeZone,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: DialogHandlers & Readonly<{ fixture: Fixture; timeZone: string; onSaved: (words: string) => void }>) {
  // The version the dialog opened on: the list behind it can be read again meanwhile.
  const [opened] = useState(fixture);
  const save = useScheduleFixture(edition, opened);
  const reload = useReloadFixtures(edition);
  const form = useForm<ScheduleValues>({
    resolver: zodResolver(scheduleSchema),
    defaultValues: {
      date: opened.schedule?.localDate ?? "",
      time: opened.schedule?.localTime ?? "",
      venueId: opened.venue?.id ?? "",
    },
  });
  const { setError } = form;
  useEffect(() => {
    applyFieldErrors(save.error, scheduleFields, setError);
  }, [save.error, setError]);
  const errors = form.formState.errors;
  // Whose clocks the time is by: the venue's, whose zone a draft gives only with its date.
  const [zone, setZone] = useState<string | null>(opened.venue ? (opened.schedule?.timeZone ?? null) : timeZone);

  const submit = form.handleSubmit(({ date, time, venueId }) =>
    save.mutate(
      { date: date || null, time: time || null, venueId: venueId || null },
      { onSuccess: (saved) => onSaved(scheduledWords(saved, timeZone)) },
    ),
  );

  return (
    <CommandDialog
      title={`Set date and venue: ${fixtureName(opened)}`}
      description="The fixture stays a draft. Leave a box empty to decide it later."
      submitLabel="Save"
      pending={save.isPending}
      error={save.error}
      showAlert={save.error !== null && needsAlert(save.error, scheduleFields)}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <div className="grid items-start gap-4 tablet:grid-cols-2">
        <FormField id="fixture-date" type="date" label="Date" error={errors.date?.message} {...form.register("date")} />
        <FormField
          id="fixture-time"
          type="time"
          label="Start time"
          hint={zone === null ? "By the venue's clocks." : `By the clocks of ${zone}.`}
          error={errors.time?.message}
          {...form.register("time")}
        />
      </div>
      <Controller
        control={form.control}
        name="venueId"
        render={({ field }) => (
          <VenueField
            id="fixture-venue"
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
    </CommandDialog>
  );
}

const addSchema = z
  .object({
    roundId: z.string().min(1, "Choose the round."),
    homeRegistrationId: z.string().min(1, "Choose the home side."),
    awayRegistrationId: z.string().min(1, "Choose the away side."),
  })
  .refine((values) => values.homeRegistrationId === "" || values.homeRegistrationId !== values.awayRegistrationId, {
    path: ["awayRegistrationId"],
    message: "Choose another entrant than the home side.",
  });
type AddValues = z.infer<typeof addSchema>;
const addFields = {
  roundId: "roundId",
  homeRegistrationId: "homeRegistrationId",
  awayRegistrationId: "awayRegistrationId",
} as const;

/** Add a fixture (D7): an extra one between two entrants, in a league round. */
export function AddFixtureDialog({
  edition,
  rounds: shownRounds,
  startRoundId,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: DialogHandlers &
  Readonly<{
    /** The published draw's league rounds. */
    rounds: readonly FixtureRound[];
    /** The round shown behind the dialog. */
    startRoundId: string | undefined;
    onSaved: (words: string, roundId: string) => void;
  }>) {
  const add = useAddFixture(edition);
  const [rounds] = useState(shownRounds);
  const registrations = useRegistrations(edition);
  const form = useForm<AddValues>({
    resolver: zodResolver(addSchema),
    defaultValues: {
      roundId: rounds.some((round) => round.round.id === startRoundId) ? startRoundId : "",
      homeRegistrationId: "",
      awayRegistrationId: "",
    },
  });
  const { setError, register } = form;
  useEffect(() => {
    applyFieldErrors(add.error, addFields, setError);
  }, [add.error, setError]);
  const errors = form.formState.errors;
  const severalStages = new Set(rounds.map((round) => round.stage.id)).size > 1;
  const entrants = (registrations.data?.items ?? [])
    .filter((item) => item.status === "APPROVED")
    .sort((a, b) => a.team.name.localeCompare(b.team.name, "en"));
  const options = [
    <option key="" value="">
      Choose…
    </option>,
    ...entrants.map((entrant) => (
      <option key={entrant.id} value={entrant.id}>
        {entrant.team.name}
      </option>
    )),
  ];

  const submit = form.handleSubmit((values) =>
    add.mutate(values, {
      onSuccess: (added) =>
        onSaved(`Added ${fixtureName(added)} to ${humanizeCode(added.round.code)}, as a draft without a date.`, added.round.id),
    }),
  );

  return (
    <CommandDialog
      title={`Add a fixture: ${edition.label}`}
      description="An extra fixture that the draw doesn't have. It counts in the table like any other."
      submitLabel="Add fixture"
      pending={add.isPending}
      error={add.error}
      showAlert={add.error !== null && needsAlert(add.error, addFields)}
      confirmDisabled={!registrations.data}
      onSubmit={() => void submit()}
      onOpenChange={onOpenChange}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      {registrations.isError ? <ProblemAlert error={registrations.error} /> : null}
      <SelectField id="add-round" label="Round" error={errors.roundId?.message} {...register("roundId")}>
        <option value="">Choose…</option>
        {rounds.map((round) => (
          <option key={round.round.id} value={round.round.id}>
            {roundName(round, severalStages)}
          </option>
        ))}
      </SelectField>
      {registrations.data ? (
        <>
          <SelectField id="add-home" label="Home" error={errors.homeRegistrationId?.message} {...register("homeRegistrationId")}>
            {options}
          </SelectField>
          <SelectField id="add-away" label="Away" error={errors.awayRegistrationId?.message} {...register("awayRegistrationId")}>
            {options}
          </SelectField>
        </>
      ) : registrations.isError ? null : (
        <Loading />
      )}
    </CommandDialog>
  );
}

/** Delete a draft that was added by hand; a generated one would only come back. */
export function DiscardFixtureDialog({
  edition,
  fixture,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: DialogHandlers & Readonly<{ fixture: Fixture; onSaved: (words: string) => void }>) {
  const [opened] = useState(fixture);
  const discard = useDiscardFixture(edition, opened);
  const reload = useReloadFixtures(edition);
  const name = fixtureName(opened);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Delete fixture: ${name}`}
      description="The draft was added by hand and was never public. It is deleted for good."
      confirmLabel="Delete fixture"
      destructive
      pending={discard.isPending}
      error={discard.error}
      onConfirm={() => discard.mutate(undefined, { onSuccess: () => onSaved(`Deleted ${name}.`) })}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}
