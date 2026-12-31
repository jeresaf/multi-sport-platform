"use client";

import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { useEffect } from "react";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { ConflictAlert } from "@/components/conflict-alert";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { RuleChoices, type RuleChoice } from "@/components/rule-choices";
import { UnavailableNote } from "@/components/unavailable-note";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useHydrated } from "@/lib/hydrated";
import { useSettingsBasis } from "@/lib/settings-form";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useSaveFixturePolicy, type ConflictHandling, type FixturePolicy } from "./fixture-rules-data";

const teamChoices: ReadonlyArray<RuleChoice<ConflictHandling>> = [
  { value: "REFUSE", label: "Refuse", detail: "Fixtures of one team can't be published, or rescheduled, too close together." },
  {
    value: "WARN",
    label: "Warn, then allow",
    detail: "Whoever publishes or reschedules sees the fixtures that are too close, and can go on once they've reviewed them.",
  },
];

const venueChoices: ReadonlyArray<RuleChoice<ConflictHandling>> = [
  { value: "REFUSE", label: "Refuse", detail: "Fixtures at one venue can't be published, or rescheduled, too close together." },
  {
    value: "WARN",
    label: "Warn, then allow",
    detail: "For venues where more than one fixture can be played at once. Whoever publishes or reschedules reviews them and can go on.",
  },
];

/** The API's largest values: a week, and four hours. */
const entrantGapMax = 10_080;
const venueBufferMax = 240;

const minutes = (max: number) =>
  z
    .string()
    .trim()
    .refine((value) => /^\d{1,5}$/.test(value) && Number(value) <= max, `Give a whole number of minutes from 0 to ${max}.`);

const schema = z.object({
  entrantConflict: z.enum(["REFUSE", "WARN"]),
  entrantGapMinutes: minutes(entrantGapMax),
  venueConflict: z.enum(["REFUSE", "WARN"]),
  venueBufferMinutes: minutes(venueBufferMax),
});
type Values = z.infer<typeof schema>;
const fields = {
  entrantConflict: "entrantConflict",
  entrantGapMinutes: "entrantGapMinutes",
  venueConflict: "venueConflict",
  venueBufferMinutes: "venueBufferMinutes",
} as const;

const toValues = (policy: FixturePolicy): Values => ({
  entrantConflict: policy.entrantConflict,
  entrantGapMinutes: String(policy.entrantGapMinutes),
  venueConflict: policy.venueConflict,
  venueBufferMinutes: String(policy.venueBufferMinutes),
});

const noteId = "fixture-rules-read-only";

/**
 * Settings → Fixture rules (S10 D11): what happens when a team's fixtures, or a venue's, are too close together, and how close
 * that is. As Team rules: all sent together with the version read, a conflict offers to read them again, and who can't change
 * them is told why.
 */
export function FixtureRulesForm({
  policy,
  editable,
  unavailable,
  onReload,
}: Readonly<{ policy: FixturePolicy; editable: boolean; unavailable: string | null; onReload: () => void }>) {
  const hydrated = useHydrated();
  const { tenant } = useTenantWorkspace();
  const form = useForm<Values>({ resolver: zodResolver(schema), defaultValues: toValues(policy) });
  const { setError } = form;
  const { basis, start, giveUp } = useSettingsBasis(policy, form, toValues);
  const save = useSaveFixturePolicy(basis.version);
  useEffect(() => applyFieldErrors(save.error, fields, setError), [save.error, setError]);
  const { isDirty, errors } = form.formState;
  const refusal = editable ? null : unavailable;

  const submit = form.handleSubmit((values) =>
    save.mutate(
      {
        ...values,
        entrantGapMinutes: Number(values.entrantGapMinutes),
        venueBufferMinutes: Number(values.venueBufferMinutes),
      },
      { onSuccess: start },
    ),
  );

  return (
    <form className="grid gap-6" noValidate onSubmit={submit} aria-describedby={editable ? undefined : noteId}>
      {editable ? null : refusal ? (
        <UnavailableNote id={noteId} reason={refusal} />
      ) : (
        <p id={noteId} className="rounded-md border bg-muted p-3 text-sm">
          You can see these rules but not change them. An owner or administrator of {tenant.displayName} can.
        </p>
      )}
      {isConcurrencyConflict(save.error) ? (
        <ConflictAlert
          onReload={() => {
            save.reset();
            giveUp();
            onReload();
          }}
        />
      ) : save.isError && needsAlert(save.error, fields) ? (
        <ProblemAlert error={save.error} />
      ) : null}

      <fieldset disabled={!editable} className="grid gap-6">
        <legend className="sr-only">Fixture rules</legend>
        <RuleChoices
          name="entrantConflict"
          legend="Two fixtures of one team"
          choices={teamChoices}
          registration={form.register("entrantConflict")}
        />
        <FormField
          id="entrant-gap"
          label="Minutes a team needs between fixtures"
          inputMode="numeric"
          hint="From the planned end of one to the start of the next. 0 counts only fixtures that overlap; 1440 is a day."
          error={errors.entrantGapMinutes?.message}
          {...form.register("entrantGapMinutes")}
        />
        <RuleChoices
          name="venueConflict"
          legend="Two fixtures at one venue"
          choices={venueChoices}
          registration={form.register("venueConflict")}
        />
        <FormField
          id="venue-buffer"
          label="Minutes a venue needs between fixtures"
          inputMode="numeric"
          hint={`From the planned end of one to the start of the next, up to ${venueBufferMax}.`}
          error={errors.venueBufferMinutes?.message}
          {...form.register("venueBufferMinutes")}
        />
      </fieldset>

      <p className="text-sm text-muted-foreground">
        A change applies to fixtures published or rescheduled from then on. Fixtures already published stay as they are.
      </p>

      {editable || refusal ? (
        <div className="flex flex-wrap items-center gap-3">
          <Button
            type="submit"
            disabled={!editable || !hydrated || !isDirty || save.isPending}
            aria-describedby={refusal ? noteId : undefined}
          >
            {save.isPending ? "Saving…" : "Save changes"}
          </Button>
          <p role="status" className="text-sm text-muted-foreground">
            {save.isSuccess && !isDirty ? "Saved." : ""}
          </p>
        </div>
      ) : null}
    </form>
  );
}
