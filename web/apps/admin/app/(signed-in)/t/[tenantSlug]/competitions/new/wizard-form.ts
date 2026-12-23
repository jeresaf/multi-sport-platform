// The New competition wizard's answers (S09 D21): what each step asks, its checks before Next, the requests Create
// sends and where the API's refusals go. The answers live in the page (no draft is stored): a reload starts again.
import type { components } from "@msp/api-client";
import type { FieldPath } from "react-hook-form";
import { z } from "zod";
import { isApiProblem } from "@/lib/api";
import { failureMessage } from "@/lib/form-errors";
import { numberRange, type Parameter, type ParameterValue } from "@/lib/parameters";

type Schemas = components["schemas"];
export type CreateCompetitionRequest = Schemas["CreateCompetitionRequest"];
export type CreateEditionRequest = Schemas["CreateEditionRequest"];
export type PreviewRulesRequest = Schemas["PreviewRulesetRequest"];
export type RulesSnapshot = Schemas["RulesSnapshotResponse"];
export type EntryMode = CreateEditionRequest["entryMode"];

export const wizardSteps = [
  { key: "basics", label: "Basics" },
  { key: "sport", label: "Sport" },
  { key: "format", label: "Format" },
  { key: "rules", label: "Rules" },
  { key: "entry", label: "Entry" },
  { key: "review", label: "Review" },
] as const;

export type WizardStep = (typeof wizardSteps)[number]["key"];

/** The competition's and the edition's limits (S09 D2, D3), as the API checks them. */
export const limits = { name: 100, shortName: 30, description: 1000, label: 50 } as const;

export type WizardValues = {
  name: string;
  shortName: string;
  governingOrganisationId: string;
  /** The organisation chosen, named on Review (not sent). */
  governingOrganisationName: string;
  description: string;
  label: string;
  startDate: string;
  endDate: string;
  variant: string;
  formatCode: string;
  /** The format's parameters changed from their defaults, by code. */
  formatParameters: Record<string, ParameterValue>;
  templateCode: string;
  /** The template's parameters changed from their defaults, by path (`lineup.bench_max`). */
  overrides: Record<string, ParameterValue>;
  entryMode: EntryMode;
  registrationOpensOn: string;
  registrationClosesOn: string;
};

export const emptyWizard: WizardValues = {
  name: "",
  shortName: "",
  governingOrganisationId: "",
  governingOrganisationName: "",
  description: "",
  label: "",
  startDate: "",
  endDate: "",
  variant: "",
  formatCode: "",
  formatParameters: {},
  templateCode: "",
  overrides: {},
  entryMode: "REGISTRATION",
  registrationOpensOn: "",
  registrationClosesOn: "",
};

/**
 * The parameters' problems by field, in the API's names (`format.parameters.cycles`, `overrides.lineup.bench_max`).
 * Kept beside the form, not in it: a template's paths have dots, which react-hook-form would read as nested fields.
 */
export type ParameterErrors = Readonly<Record<string, string>>;

export const formatParameterField = (code: string) => `format.parameters.${code}`;
export const overrideField = (path: string) => `overrides.${path}`;

/** The form's fields each step checks before Next. */
export const stepFields: Readonly<Record<WizardStep, readonly FieldPath<WizardValues>[]>> = {
  basics: ["name", "shortName", "governingOrganisationId", "description", "label", "startDate", "endDate"],
  sport: ["variant"],
  format: ["formatCode"],
  rules: ["templateCode"],
  entry: ["entryMode", "registrationOpensOn", "registrationClosesOn"],
  review: [],
};

/**
 * The form's field for one the API names (`rules.` taken off the edition's, D5), or null for a parameter's (those go
 * to `ParameterErrors`) and for a field no step shows.
 */
export function formField(apiField: string): FieldPath<WizardValues> | null {
  const field = wizardField(apiField);
  if (field === "format" || field === "format.code" || field === "format.version") return "formatCode";
  if (field === "template" || field === "template.code" || field === "template.version") return "templateCode";
  const fields = Object.values(stepFields).flat();
  return fields.find((item) => item === field) ?? null;
}

/** The step that shows a field, in the API's names; null for one no step shows. */
export function stepOfField(apiField: string): WizardStep | null {
  const field = wizardField(apiField);
  if (field.startsWith("format.parameters.")) return "format";
  if (field.startsWith("overrides.")) return "rules";
  const known = formField(field);
  const step = known ? wizardSteps.find(({ key }) => stepFields[key].includes(known)) : undefined;
  return step?.key ?? null;
}

const isoDay = /^\d{4}-\d{2}-\d{2}$/;

const text = (max: number, label: string) =>
  z.string().refine((value) => value.trim().length <= max, `Keep ${label} to ${max} characters.`);

const required = (max: number, label: string, missing: string) =>
  text(max, label).refine((value) => value.trim().length > 0, missing);

const day = (missing: string) => z.string().refine((value) => isoDay.test(value), missing);

/**
 * The form's checks, step by step (`stepFields` says which a step's Next asks for); the API checks again on Create, and
 * the resolver checks the rules. Days are ISO text, which compares as days do.
 */
export const wizardSchema = z
  .object({
    name: required(limits.name, "the name", "Enter the competition's name."),
    shortName: text(limits.shortName, "the short name"),
    governingOrganisationId: z.string(),
    governingOrganisationName: z.string(),
    description: text(limits.description, "the description"),
    label: required(limits.label, "the label", "Enter the edition's label, such as 2027."),
    startDate: day("Enter the first day."),
    endDate: day("Enter the last day."),
    variant: z.string().refine((value) => value !== "", "Choose a sport."),
    formatCode: z.string().refine((value) => value !== "", "Choose a format."),
    formatParameters: z.record(z.string(), z.any()),
    templateCode: z.string().refine((value) => value !== "", "Choose the rules."),
    overrides: z.record(z.string(), z.any()),
    entryMode: z.enum(["REGISTRATION", "DIRECT"]),
    registrationOpensOn: z.string(),
    registrationClosesOn: z.string(),
  })
  .superRefine((values, context) => {
    const { startDate, endDate, registrationOpensOn: opens, registrationClosesOn: closes } = values;
    if (isoDay.test(startDate) && isoDay.test(endDate) && endDate < startDate) {
      context.addIssue({ code: "custom", path: ["endDate"], message: "The last day can't be before the first." });
    }
    if (values.entryMode !== "REGISTRATION") return;
    if (opens && endDate && opens > endDate) {
      context.addIssue({
        code: "custom",
        path: ["registrationOpensOn"],
        message: "Registration must open by the edition's last day.",
      });
    }
    if (closes && endDate && closes > endDate) {
      context.addIssue({
        code: "custom",
        path: ["registrationClosesOn"],
        message: "Registration must close by the edition's last day.",
      });
    } else if (opens && closes && closes < opens) {
      context.addIssue({
        code: "custom",
        path: ["registrationClosesOn"],
        message: "Registration can't close before it opens.",
      });
    }
  });

/**
 * The value a parameter has: the one chosen, else its default. A value equal to the default isn't kept (`withValue`),
 * so what is sent is only what the user changed.
 */
export function valueOf(parameter: Parameter, changed: Readonly<Record<string, ParameterValue>>, key: string) {
  return Object.hasOwn(changed, key) ? changed[key]! : parameter.default;
}

export function withValue(
  changed: Readonly<Record<string, ParameterValue>>,
  key: string,
  value: ParameterValue,
  parameter: Parameter,
): Record<string, ParameterValue> {
  const next = { ...changed };
  if (JSON.stringify(value) === JSON.stringify(parameter.default)) {
    delete next[key];
  } else {
    next[key] = value;
  }
  return next;
}

/**
 * The parameters' own check before Next: a value left empty is null, which only a nullable parameter takes ("No
 * limit"), and a whole number within its range. Rules between values are the resolver's to say, in the preview.
 */
export function checkParameters(
  parameters: Readonly<Record<string, Parameter>>,
  changed: Readonly<Record<string, ParameterValue>>,
  field: (key: string) => string,
): ParameterErrors {
  const errors: Record<string, string> = {};
  for (const [key, parameter] of Object.entries(parameters)) {
    const nullable = "nullable" in parameter && parameter.nullable;
    const value = valueOf(parameter, changed, key);
    if (value === null) {
      if (!nullable) errors[field(key)] = parameter.type === "DATE" ? "Enter a day." : "Enter a whole number.";
    } else if (typeof value === "number") {
      const { min, max } = parameter;
      if ((min !== null && value < min) || (max !== null && value > max)) {
        errors[field(key)] = `Choose a whole number: ${numberRange(min, max).toLowerCase()}.`;
      }
    }
  }
  return errors;
}

const optional = (value: string) => value.trim() || null;

export function toCreateCompetition(values: WizardValues): CreateCompetitionRequest {
  return {
    variant: values.variant,
    name: values.name.trim(),
    shortName: optional(values.shortName),
    governingOrganisationId: values.governingOrganisationId || null,
    description: optional(values.description),
  };
}

/** The preview's body: the format and its changed parameters, the changed rules. */
export function toPreview(values: WizardValues): PreviewRulesRequest {
  return {
    format: { code: values.formatCode, parameters: values.formatParameters },
    overrides: values.overrides,
  };
}

/**
 * The edition, its rules pinned to the versions the preview answered: what was previewed is what is stored (a later
 * version published in between changes nothing). Without a preview, the latest versions, as the API takes them.
 */
export function toCreateEdition(values: WizardValues, preview: RulesSnapshot | undefined): CreateEditionRequest {
  const registration = values.entryMode === "REGISTRATION";
  return {
    label: values.label.trim(),
    startDate: values.startDate,
    endDate: values.endDate,
    entryMode: values.entryMode,
    registrationOpensOn: registration ? values.registrationOpensOn || null : null,
    registrationClosesOn: registration ? values.registrationClosesOn || null : null,
    rules: {
      template: { code: values.templateCode, version: preview?.template.version ?? null },
      format: {
        code: values.formatCode,
        version: preview?.format.version ?? null,
        parameters: values.formatParameters,
      },
      overrides: values.overrides,
    },
  };
}

/** The API's field for one of the wizard's: the edition's rules come back under `rules.` (D5), the preview's without. */
export function wizardField(apiField: string): string {
  return apiField.startsWith("rules.") ? apiField.slice("rules.".length) : apiField;
}

/** A refusal's failures on parameters, by the wizard's field (the first said for each), with their message. */
export function parameterErrorsOf(error: unknown): ParameterErrors {
  if (!isApiProblem(error)) {
    return {};
  }
  const errors: Record<string, string> = {};
  for (const failure of error.problem.errors ?? []) {
    const field = wizardField(failure.field);
    if (field.startsWith("format.parameters.") || field.startsWith("overrides.")) {
      errors[field] ??= failureMessage(error.problem, failure.code);
    }
  }
  return errors;
}
