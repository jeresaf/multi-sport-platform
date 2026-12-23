"use client";

import { FormField } from "@/components/form-field";
import { Facts } from "@/components/viewer/facts";
import { numberRange } from "@/lib/parameters";
import { Section } from "./basics-step";
import type { StepProps } from "./wizard";
import type { EntryMode } from "./wizard-form";

export const entryModes: ReadonlyArray<{ value: EntryMode; label: string; description: string }> = [
  {
    value: "REGISTRATION",
    label: "Registration",
    description: "Teams apply while registration is open, and you approve them.",
  },
  {
    value: "DIRECT",
    label: "Direct entry",
    description: "You enter the teams yourself; no team applies.",
  },
];

/**
 * Entry (S09 D3, D21): registration, with its opening and closing days (optional and informative: nothing opens or
 * closes by itself, Q75), or direct entry; then the roster rules from the preview, read-only here (Rules changes them).
 */
export function EntryStep({ form, preview }: StepProps) {
  const { register } = form;
  const errors = form.formState.errors;
  const entryMode = form.watch("entryMode");
  const roster = preview.data?.values.roster;

  return (
    <div className="grid gap-5">
      <fieldset className="grid gap-3 rounded-md border p-4">
        <legend className="px-1 font-semibold">How teams enter</legend>
        {entryModes.map((mode) => {
          const id = `entry-mode-${mode.value}`;
          return (
            <div key={mode.value} className="flex min-h-11 items-start gap-3">
              <input
                id={id}
                type="radio"
                value={mode.value}
                aria-describedby={`${id}-detail`}
                className="mt-1 size-5 accent-primary"
                {...register("entryMode")}
              />
              <span className="grid gap-0.5">
                <label htmlFor={id} className="font-medium">
                  {mode.label}
                </label>
                <span id={`${id}-detail`} className="text-sm text-muted-foreground">
                  {mode.description}
                </span>
              </span>
            </div>
          );
        })}
        {entryMode === "REGISTRATION" ? (
          <div className="grid gap-4 tablet:grid-cols-2">
            <FormField
              id="registration-opens"
              label="Registration opens (optional)"
              type="date"
              hint="Shown to teams; you open registration yourself."
              error={errors.registrationOpensOn?.message}
              {...register("registrationOpensOn")}
            />
            <FormField
              id="registration-closes"
              label="Registration closes (optional)"
              type="date"
              hint="Shown to teams; you close registration yourself."
              error={errors.registrationClosesOn?.message}
              {...register("registrationClosesOn")}
            />
          </div>
        ) : null}
      </fieldset>

      <Section title="Rosters">
        {roster ? (
          <>
            <Facts
              items={[
                ["Roster size", numberRange(roster.min, roster.max)],
                ["Rosters need approval", roster.requiresApproval ? "Yes" : "No"],
              ]}
            />
            <p className="text-sm text-muted-foreground">From the rules: change them on the Rules step.</p>
          </>
        ) : (
          <p className="text-muted-foreground">Shown once the rules have been checked.</p>
        )}
      </Section>
    </div>
  );
}
