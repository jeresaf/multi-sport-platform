// A ruleset template's codes as the screens show them (S05 D17). The template pins a sport definition version, whose
// period, position and official codes it uses: their labels come from that definition when it could be read, else the
// codes are written as words. Tiebreakers are labelled from the catalogue entries the template carries; the closed
// vocabularies (tie resolutions, coverage, readiness checks, lock policy) are words from the code.
import type { components } from "@msp/api-client";
import { numberRange } from "./parameters";
import { codeLabel, type SportDefinition } from "./sport-definition";

export type RulesetTemplate = components["schemas"]["RulesetTemplateResponse"];

/** A period's label ("First half"), or its code as words. */
export function periodLabel(definition: SportDefinition | undefined, code: string): string {
  return definition?.periods.find((period) => period.code === code)?.label ?? codeLabel(code);
}

/**
 * A lineup position rule's subject: a position's label ("Goalkeeper"), or a group of positions ("Any of: Wing ringer,
 * Centre ringer"); the code as words when the definition can't say which.
 */
export function positionLabel(definition: SportDefinition | undefined, code: string): string {
  const position = definition?.positions.find((item) => item.code === code);
  if (position) return position.label;
  const group = definition?.positions.filter((item) => item.group === code) ?? [];
  return group.length > 0 ? `Any of: ${group.map((item) => item.label).join(", ")}` : codeLabel(code);
}

/** An official role's label ("Referee"), or its code as words. */
export function officialLabel(definition: SportDefinition | undefined, code: string): string {
  return definition?.officialRoles.find((role) => role.code === code)?.label ?? codeLabel(code);
}

/**
 * A code of the template's choices or lists: a tiebreaker's catalogue label, the consent rule's words for the
 * minors' consent parameter, else the code as words.
 */
export function rulesetValueLabel(template: RulesetTemplate, code: string, parameter?: string): string {
  const consent = parameter === minorConsentParameter ? minorConsentLabels[code] : undefined;
  return consent ?? template.tiebreakers.find((tiebreaker) => tiebreaker.code === code)?.label ?? codeLabel(code);
}

/** What a template parameter left unset means (S09 D11): no age limit, or ages worked out on the edition's first day. */
export function rulesetUnsetLabel(parameter: string): string | undefined {
  return unsetLabels[parameter];
}

const minorConsentParameter = "eligibility.minor_consent_required";

const unsetLabels: Readonly<Record<string, string>> = {
  "eligibility.min_age": "No limit",
  "eligibility.max_age": "No limit",
  "eligibility.age_reference_date": "The edition's first day",
};

/**
 * The minors' consent rules (S09 D12) in words. The stricter of the edition's rule and the organisation's setting
 * applies (ADR-0015): an edition can't loosen it.
 */
export const minorConsentLabels: Readonly<Record<string, string>> = {
  TENANT_DEFAULT: "As the organisation's settings say",
  REQUIRED: "Required",
  RECOMMENDED: "Recommended, or required if the organisation's settings say so",
  OFF: "Nothing beyond the organisation's settings",
};

/** Age bounds in words: "No limit", "16 to 19", "At least 16", "At most 19". */
export function ageLabel(min: number | null, max: number | null): string {
  return min === null && max === null ? "No limit" : numberRange(min, max);
}

/** Names by code from a list read (formats, sport variants), for labelling codes; empty while it isn't read. */
export function namesByCode<T>(items: readonly T[] | undefined, code: (item: T) => string, name: (item: T) => string) {
  return Object.fromEntries((items ?? []).map((item) => [code(item), name(item)])) as Record<string, string>;
}
