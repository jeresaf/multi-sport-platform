"use client";

import { SelectField } from "@/components/select-field";
import { Section } from "./basics-step";
import type { StepProps } from "./wizard";

/**
 * Sport (S09 D21): one of the tenant's enabled sports, named from its definition (AR-29). A competition's sport never
 * changes (D2), so for a competition that exists (chosen, or made by Create) it is fixed. Another sport starts the
 * format and the rules again: they are the sport's.
 */
export function SportStep({ form, choices, competition, created, clearParameterErrors }: StepProps) {
  const errors = form.formState.errors;
  const variant = form.watch("variant");
  const name = (code: string) => choices.sports.find((sport) => sport.variant === code)?.name ?? code;

  return (
    <Section title="The sport">
      {competition ? (
        <p>
          {name(competition.variant)}: {competition.name} {created ? "was created for it" : "is for it"}, and a
          competition&apos;s sport doesn&apos;t change.
        </p>
      ) : (
        <SelectField
          id="competition-sport"
          label="Sport"
          hint="One of your organisation's enabled sports. It can't be changed later."
          error={errors.variant?.message}
          value={variant}
          onChange={(event) => {
            form.setValue("variant", event.target.value, { shouldValidate: form.formState.isSubmitted });
            form.setValue("formatCode", "");
            form.setValue("formatParameters", {});
            form.setValue("templateCode", "");
            form.setValue("overrides", {});
            clearParameterErrors();
          }}
        >
          {variant === "" ? <option value="">Choose…</option> : null}
          {choices.sports.map((sport) => (
            <option key={sport.variant} value={sport.variant}>
              {sport.name}
            </option>
          ))}
        </SelectField>
      )}
    </Section>
  );
}
