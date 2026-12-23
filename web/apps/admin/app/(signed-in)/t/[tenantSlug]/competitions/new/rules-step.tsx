"use client";

import { useEffect } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ParameterInput } from "@/components/rulesets/parameter-input";
import { RulesetRules } from "@/components/rulesets/ruleset-template-view";
import { SelectField } from "@/components/select-field";
import { isApiProblem } from "@/lib/api";
import { rulesetUnsetLabel, rulesetValueLabel } from "@/lib/rulesets";
import { useSportDefinition } from "../../sports/sports-data";
import { Section } from "./basics-step";
import { templatesFor, type StepProps } from "./wizard";
import { overrideField, valueOf } from "./wizard-form";

/**
 * Rules (S09 D21, D5): the template for the sport and format (chosen at once when there is one), its parameters with
 * the template's labels and help, and the preview: what the resolver answers for the template, the format and what was
 * changed, asked again a moment after each change. Its problems go under their fields here (a format setting's on the
 * Format step, and listed here); the rules a competition changed are marked in the preview.
 */
export function RulesStep({
  form,
  choices,
  format,
  template,
  parameterErrors,
  setOverride,
  preview,
  previewCurrent,
  checking,
  clearParameterErrors,
}: StepProps) {
  const errors = form.formState.errors;
  const [variant, formatCode, templateCode, overrides] = form.watch([
    "variant",
    "formatCode",
    "templateCode",
    "overrides",
  ]);
  const offered = templatesFor(choices, variant, formatCode);
  const definition = useSportDefinition(template?.sport.variant ?? "", template?.sport.version, template !== undefined);
  const only = offered.length === 1 ? offered[0]!.code : null;

  useEffect(() => {
    if (only && templateCode === "") form.setValue("templateCode", only);
  }, [only, templateCode, form]);

  const formatProblems = Object.entries(parameterErrors).filter(([field]) => field.startsWith("format.parameters."));
  // A refusal that names no parameter (a template withdrawn since, a server error) is said as it is.
  const otherProblem =
    preview.isError && !(isApiProblem(preview.error) && (preview.error.problem.errors ?? []).length > 0);

  return (
    <div className="grid gap-5">
      <Section title="The rules">
        {offered.length === 0 ? (
          <p className="text-muted-foreground">No rules are published for this sport and format.</p>
        ) : (
          <SelectField
            id="edition-template"
            label="Rules"
            hint={template?.description ?? "The rules the edition starts from."}
            error={errors.templateCode?.message}
            value={templateCode}
            onChange={(event) => {
              form.setValue("templateCode", event.target.value, { shouldValidate: form.formState.isSubmitted });
              form.setValue("overrides", {});
              clearParameterErrors();
            }}
          >
            {templateCode === "" ? <option value="">Choose…</option> : null}
            {offered.map((item) => (
              <option key={item.code} value={item.code}>
                {item.name} (version {item.version})
              </option>
            ))}
          </SelectField>
        )}
      </Section>

      {template && Object.keys(template.parameters).length > 0 ? (
        <Section title="What this competition may change">
          {Object.entries(template.parameters).map(([path, parameter]) => (
            <ParameterInput
              key={path}
              id={`rules-parameter-${path.replaceAll(".", "-")}`}
              parameter={parameter}
              value={valueOf(parameter, overrides, path)}
              onChange={(value) => setOverride(path, value)}
              error={parameterErrors[overrideField(path)]}
              valueLabel={(code) => rulesetValueLabel(template, code, path)}
              unsetLabel={rulesetUnsetLabel(path)}
            />
          ))}
        </Section>
      ) : null}

      {template ? (
        <section aria-labelledby="rules-preview" className="grid gap-4">
          <h3 id="rules-preview" className="text-lg font-semibold">
            Preview
          </h3>
          <p aria-live="polite" className="text-sm text-muted-foreground">
            {checking
              ? "Checking the rules…"
              : preview.isError
                ? "The rules can't be checked as they are: see the problems marked."
                : preview.data
                  ? `The rules this edition will start with: ${template.name}, version ${preview.data.template.version}.`
                  : null}
          </p>
          {formatProblems.length > 0 ? (
            <div role="alert" className="grid gap-1 text-sm text-destructive">
              <p>The format&apos;s settings need a change (Format step):</p>
              <ul className="list-disc ps-5">
                {formatProblems.map(([field, message]) => {
                  const code = field.slice("format.parameters.".length);
                  return (
                    <li key={field}>
                      {format?.parameters[code]?.label ?? code}: {message}
                    </li>
                  );
                })}
              </ul>
            </div>
          ) : null}
          {otherProblem ? <ProblemAlert error={preview.error} /> : null}
          {preview.data ? (
            // An earlier answer stays shown, dimmed and unmarked, while the change is checked: only an answer for the
            // values as they are marks what was changed.
            <div aria-busy={!previewCurrent} className={previewCurrent ? "grid gap-6" : "grid gap-6 opacity-60"}>
              <RulesetRules
                template={template}
                values={preview.data.values}
                definition={definition.data}
                note={(paths) =>
                  previewCurrent && paths.some((path) => Object.hasOwn(overrides, path)) ? "changed" : null
                }
              />
            </div>
          ) : preview.isPending && preview.fetchStatus !== "idle" ? (
            <Loading />
          ) : null}
        </section>
      ) : null}
    </div>
  );
}
