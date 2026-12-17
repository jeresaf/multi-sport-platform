// A format's or a ruleset template's parameters as the screens show them (S05 D17): the type, the default and what a
// competition may choose, in words. Choice and list values are codes; the caller may label them (a template labels its
// tiebreakers from the catalogue), else they are written as words from the code. A template's day (type DATE) is an ISO
// date, and a nullable parameter (an age limit, S09 D12) may be null: "Not set", unless the caller says what null means.
import type { components } from "@msp/api-client";
import { formatDay } from "./entitlements";
import { codeLabel } from "./sport-definition";

type Schemas = components["schemas"];
export type ParameterValue = Schemas["ParameterValue"];
export type Parameter = Schemas["FormatParameterResponse"] | Schemas["RulesetParameterResponse"];
export type ParameterType = Parameter["type"];
type ValueLabel = (code: string) => string;

const typeLabels: Record<ParameterType, string> = {
  NUMBER: "Whole number",
  FLAG: "Yes or no",
  CHOICE: "One of a list",
  LIST: "Ordered list",
  DATE: "Day",
};

const isNullable = (parameter: Parameter) => "nullable" in parameter && parameter.nullable;

export const parameterTypeLabel = (type: ParameterType) => typeLabels[type] ?? codeLabel(type);

/**
 * A value in words: "3", "Yes", "Random", a day ("1 Jan 2027") when the parameter's type is DATE, or a list in its order
 * ("Points, then Wins"); "None" for an empty list, `unset` ("Not set") for null.
 */
export function parameterValueLabel(
  value: ParameterValue,
  type?: ParameterType,
  label: ValueLabel = codeLabel,
  unset = "Not set",
): string {
  if (value === null) return unset;
  if (typeof value === "boolean") return value ? "Yes" : "No";
  if (typeof value === "number") return String(value);
  if (typeof value === "string") return type === "DATE" ? formatDay(value) : label(value);
  return value.length > 0 ? value.map(label).join(", then ") : "None";
}

/**
 * What a competition may choose: a number's range, a choice's or a list's values, any day; "Either" for a flag (its type
 * says yes or no). A nullable parameter may also be left unset.
 */
export function parameterAllowed(parameter: Parameter, label: ValueLabel = codeLabel): string {
  const allowed = allowedValues(parameter, label);
  return isNullable(parameter) ? `${allowed}, or not set` : allowed;
}

function allowedValues(parameter: Parameter, label: ValueLabel): string {
  switch (parameter.type) {
    case "DATE":
      return "Any day";
    case "NUMBER":
      return numberRange(parameter.min, parameter.max);
    case "FLAG":
      return "Either";
    case "CHOICE":
      return `One of: ${parameter.values.map(label).join(", ")}`;
    case "LIST":
      return `Any of, each once, in the order chosen: ${parameter.values.map(label).join(", ")}`;
  }
}

/** "1 to 4", "At least 1", "At most 4", or "Any whole number". */
export function numberRange(min: number | null, max: number | null): string {
  if (min !== null && max !== null) return min === max ? `Only ${min}` : `${min} to ${max}`;
  if (min !== null) return `At least ${min}`;
  if (max !== null) return `At most ${max}`;
  return "Any whole number";
}
