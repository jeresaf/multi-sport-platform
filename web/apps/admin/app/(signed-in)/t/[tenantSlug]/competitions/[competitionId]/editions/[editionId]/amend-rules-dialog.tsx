"use client";

// Amend rules (S09 D7): the rules the template lets a competition change, as the current version has them, and the
// reason; saving stores the next version from the version the dialog opened on (`If-Match`), the current one kept. An
// amendment replaces the current version's changes whole, so what is sent is every rule that differs from the template.
// What will change is listed as it is typed; nothing changed can't be sent. The API's refusals go under their rules.
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { useState } from "react";
import { reasonMaxLength } from "@/components/action-dialog";
import { CommandDialog } from "@/components/command-dialog";
import { ParameterInput } from "@/components/rulesets/parameter-input";
import { isApiProblem } from "@/lib/api";
import { failureMessage } from "@/lib/form-errors";
import type { ParameterValue } from "@/lib/parameters";
import { rulesetUnsetLabel, rulesetValueLabel, type RulesetTemplate } from "@/lib/rulesets";
import { checkParameters, valueOf, withValue } from "../../../new/wizard-form";
import { useReloadEdition, type Edition, type OpenedEdition } from "../edition-data";
import { rulesChanged, useAmendRules, type Overrides, type RulesVersion } from "../rules-data";
import { RuleChanges } from "./rule-changes";

const overrideField = (path: string) => `overrides.${path}`;
const reasonHintId = "amend-reason-hint";
const reasonErrorId = "amend-reason-error";
const unchangedId = "amend-unchanged";

const without = (found: Record<string, string>, field: string) =>
  Object.fromEntries(Object.entries(found).filter(([key]) => key !== field));

/** A refusal's failures by field (`overrides.lineup.bench_max`, `reason`), with their messages. */
function failuresOf(error: unknown): Record<string, string> {
  if (!isApiProblem(error)) return {};
  const found: Record<string, string> = {};
  for (const failure of error.problem.errors ?? []) {
    found[failure.field] ??= failureMessage(error.problem, failure.code);
  }
  return found;
}

export function AmendRulesDialog({
  edition,
  template,
  current,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: Readonly<{
  edition: Edition;
  template: RulesetTemplate;
  current: RulesVersion;
  onOpenChange: (open: boolean) => void;
  onSaved: (announcement: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  const [opened] = useState<OpenedEdition>(() => ({
    id: edition.id,
    competitionId: edition.competitionId,
    version: edition.version,
  }));
  const amend = useAmendRules(opened);
  const reload = useReloadEdition(edition.competitionId, edition.id);
  // Only the template's parameters are kept: a path it no longer lists can't be shown or changed.
  const [overrides, setOverrides] = useState<Overrides>(() =>
    Object.fromEntries(Object.entries(current.overrides).filter(([path]) => template.parameters[path])),
  );
  const [reason, setReason] = useState("");
  const [checked, setChecked] = useState<Record<string, string>>({});
  const refused = failuresOf(amend.error);
  const errors = { ...refused, ...checked };
  const changes = rulesChanged(template, current.overrides, overrides);
  const next = current.version + 1;

  const setValue = (path: string, value: ParameterValue) => {
    const parameter = template.parameters[path];
    if (!parameter) return;
    setOverrides((values) => withValue(values, path, value, parameter));
    setChecked((found) => without(found, overrideField(path)));
  };

  const submit = () => {
    const own: Record<string, string> = { ...checkParameters(template.parameters, overrides, overrideField) };
    const trimmed = reason.trim();
    if (trimmed === "") own.reason = "Give a reason: it is kept with the version and in the audit trail.";
    setChecked(own);
    if (Object.keys(own).length > 0 || changes.length === 0) return;
    amend.mutate(
      { overrides, reason: trimmed },
      { onSuccess: () => onSaved(`Rules amended: version ${next} is in effect.`) },
    );
  };

  // A refusal that names no field shown here (or none at all) is said above the fields.
  const shown = new Set([...Object.keys(template.parameters).map(overrideField), "reason"]);
  const showAlert = amend.error !== null && (Object.keys(refused).length === 0 || Object.keys(refused).some((field) => !shown.has(field)));

  return (
    <CommandDialog
      title={`Amend rules: ${edition.label}`}
      description={`Version ${next} takes effect when you save; version ${current.version} is kept. Change the rules, then say why.`}
      submitLabel={`Save version ${next}`}
      pending={amend.isPending}
      error={amend.error}
      showAlert={showAlert}
      confirmDisabled={changes.length === 0}
      confirmDescribedBy={unchangedId}
      onSubmit={submit}
      onOpenChange={onOpenChange}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <fieldset className="grid gap-4">
        <legend className="mb-2 font-medium">What this competition may change</legend>
        {Object.entries(template.parameters).map(([path, parameter]) => (
          <ParameterInput
            key={path}
            id={`amend-${path.replaceAll(".", "-")}`}
            parameter={parameter}
            value={valueOf(parameter, overrides, path)}
            onChange={(value) => setValue(path, value)}
            error={errors[overrideField(path)]}
            valueLabel={(code) => rulesetValueLabel(template, code, path)}
            unsetLabel={rulesetUnsetLabel(path)}
          />
        ))}
      </fieldset>
      <div aria-live="polite" className="grid gap-1 text-sm">
        {changes.length > 0 ? (
          <>
            <p className="font-medium">{`Version ${next} changes:`}</p>
            <RuleChanges template={template} changes={changes} label={`Changes in version ${next}`} />
          </>
        ) : (
          <p id={unchangedId} className="text-muted-foreground">
            Nothing changed yet: change at least one rule.
          </p>
        )}
      </div>
      <div className="grid gap-2">
        <Label htmlFor="amend-reason">Reason</Label>
        <Textarea
          id="amend-reason"
          maxLength={reasonMaxLength}
          value={reason}
          onChange={(event) => {
            setReason(event.target.value);
            setChecked((found) => without(found, "reason"));
          }}
          aria-invalid={errors.reason ? true : undefined}
          aria-describedby={errors.reason ? reasonErrorId : reasonHintId}
        />
        {errors.reason ? (
          <p id={reasonErrorId} className="text-sm text-destructive">
            {errors.reason}
          </p>
        ) : (
          <p id={reasonHintId} className="text-sm text-muted-foreground">
            {"Kept with the version, shown to everyone who reads the rules, and in the audit trail with your name. Don't include personal details."}
          </p>
        )}
      </div>
    </CommandDialog>
  );
}
