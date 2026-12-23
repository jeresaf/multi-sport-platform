"use client";

import { ParameterInput } from "@/components/rulesets/parameter-input";
import { SelectField } from "@/components/select-field";
import { numberRange } from "@/lib/parameters";
import { Section } from "./basics-step";
import { formatsFor, templatesFor, type StepProps } from "./wizard";
import { formatParameterField, valueOf } from "./wizard-form";

/**
 * Format (S09 D21): the formats the templates for the sport list (latest versions), named from their definitions, then
 * the chosen one's parameters with their own help. Another format keeps the rules chosen only if they are for it too.
 */
export function FormatStep({ form, choices, format, parameterErrors, setFormatParameter, clearParameterErrors }: StepProps) {
  const errors = form.formState.errors;
  const [variant, formatCode, templateCode] = form.watch(["variant", "formatCode", "templateCode"]);
  const offered = formatsFor(choices, variant);

  return (
    <div className="grid gap-5">
      <Section title="The format">
        {offered.length === 0 ? (
          <p className="text-muted-foreground">No rules are published for this sport yet, so no format can be chosen.</p>
        ) : (
          <SelectField
            id="edition-format"
            label="Format"
            hint={format?.description ?? "How the entrants meet."}
            error={errors.formatCode?.message}
            value={formatCode}
            onChange={(event) => {
              const code = event.target.value;
              form.setValue("formatCode", code, { shouldValidate: form.formState.isSubmitted });
              form.setValue("formatParameters", {});
              clearParameterErrors();
              if (!templatesFor(choices, variant, code).some((item) => item.code === templateCode)) {
                form.setValue("templateCode", "");
                form.setValue("overrides", {});
              }
            }}
          >
            {formatCode === "" ? <option value="">Choose…</option> : null}
            {offered.map((item) => (
              <option key={item.code} value={item.code}>
                {item.name}
              </option>
            ))}
          </SelectField>
        )}
        {format ? (
          <p className="text-sm text-muted-foreground">
            Entrants: {numberRange(format.participants.min, format.participants.max).toLowerCase()}.
          </p>
        ) : null}
      </Section>

      {format && Object.keys(format.parameters).length > 0 ? (
        <Section title={`${format.name}: its settings`}>
          {Object.entries(format.parameters).map(([code, parameter]) => (
            <ParameterInput
              key={code}
              id={`format-parameter-${code}`}
              parameter={parameter}
              value={valueOf(parameter, form.getValues("formatParameters"), code)}
              onChange={(value) => setFormatParameter(code, value)}
              error={parameterErrors[formatParameterField(code)]}
            />
          ))}
        </Section>
      ) : null}
    </div>
  );
}
