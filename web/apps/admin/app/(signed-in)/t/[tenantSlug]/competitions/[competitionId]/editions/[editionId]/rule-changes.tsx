"use client";

// What changed between two sets of an edition's rules, named from the template (S09 D7, AR-29): "Bench: 9 → 7".
import { parameterValueLabel, type ParameterValue } from "@/lib/parameters";
import { rulesetUnsetLabel, rulesetValueLabel, type RulesetTemplate } from "@/lib/rulesets";
import type { RuleChange } from "../rules-data";

/** A rule's value in words: the version's, else the template's own. */
export function ruleValue(template: RulesetTemplate, path: string, value: ParameterValue | undefined): string {
  const parameter = template.parameters[path];
  if (!parameter) return value === undefined ? "" : String(value);
  return parameterValueLabel(
    value === undefined ? parameter.default : value,
    parameter.type,
    (code) => rulesetValueLabel(template, code, path),
    rulesetUnsetLabel(path),
  );
}

/** "Bench: 9 → 7", one line per rule changed. */
export function RuleChanges({
  template,
  changes,
  label,
}: Readonly<{ template: RulesetTemplate; changes: readonly RuleChange[]; label: string }>) {
  return (
    <ul aria-label={label} className="grid gap-1">
      {changes.map((change) => (
        <li key={change.path}>
          {template.parameters[change.path]?.label ?? change.path}: {ruleValue(template, change.path, change.before)} →{" "}
          {ruleValue(template, change.path, change.after)}
        </li>
      ))}
    </ul>
  );
}

