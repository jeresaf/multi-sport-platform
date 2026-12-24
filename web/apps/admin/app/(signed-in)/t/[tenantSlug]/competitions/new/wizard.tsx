"use client";

import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { useForm, useWatch, type UseFormReturn } from "react-hook-form";
import { ConflictAlert } from "@/components/conflict-alert";
import { ProblemAlert } from "@/components/problem-alert";
import type { FormatDefinition } from "@/components/formats/format-view";
import { isApiProblem } from "@/lib/api";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { failureMessage } from "@/lib/form-errors";
import type { ParameterValue } from "@/lib/parameters";
import type { RulesetTemplate } from "@/lib/rulesets";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useCreateCompetition, useCreateEdition, useRulesPreview, type Competition } from "../competitions-data";
import { useUpdateEdition, type Edition } from "../[competitionId]/editions/edition-data";
import { BasicsStep } from "./basics-step";
import { EntryStep } from "./entry-step";
import { FormatStep } from "./format-step";
import { ReviewStep } from "./review-step";
import { RulesStep } from "./rules-step";
import { SportStep } from "./sport-step";
import {
  checkParameters,
  editionBasicsFields,
  editionSteps,
  editionValues,
  emptyWizard,
  formatParameterField,
  formField,
  overrideField,
  parameterErrorsOf,
  stepFields,
  stepOfField,
  toCreateCompetition,
  toCreateEdition,
  toPreview,
  toUpdateEdition,
  wizardSchema,
  wizardSteps,
  withValue,
  type ParameterErrors,
  type WizardStep,
  type WizardValues,
} from "./wizard-form";

/** How long the preview waits after the last change before it asks the resolver. */
export const previewDelay = 400;

/** A sport the tenant has enabled, named from its definition (AR-29). */
export type SportChoice = { variant: string; name: string };

/** What the steps choose from: the enabled sports, the formats and the ruleset templates (their latest versions). */
export type WizardChoices = {
  sports: readonly SportChoice[];
  formats: readonly FormatDefinition[];
  templates: readonly RulesetTemplate[];
};

/** The formats the templates for a sport list, in the templates' order, each once. */
export function formatsFor(choices: WizardChoices, variant: string): FormatDefinition[] {
  const codes = [
    ...new Set(choices.templates.filter((item) => item.sport.variant === variant).flatMap((item) => item.formats)),
  ];
  return codes.flatMap((code) => choices.formats.filter((format) => format.code === code));
}

/** The templates for a sport and one of their formats. */
export function templatesFor(choices: WizardChoices, variant: string, formatCode: string): RulesetTemplate[] {
  return choices.templates.filter((item) => item.sport.variant === variant && item.formats.includes(formatCode));
}

/** What every step gets: the form, the choices, the parameters' problems and their setters. */
export type StepProps = Readonly<{
  form: UseFormReturn<WizardValues>;
  choices: WizardChoices;
  /** The format chosen, and the template chosen, once each is. */
  format: FormatDefinition | undefined;
  template: RulesetTemplate | undefined;
  /** The parameters' problems: the preview's, then those Next or Create found. */
  parameterErrors: ParameterErrors;
  setFormatParameter: (code: string, value: ParameterValue) => void;
  setOverride: (path: string, value: ParameterValue) => void;
  preview: ReturnType<typeof useRulesPreview>;
  /** Whether the preview shown is the answer for the values as they are now (not while a change waits or is asked). */
  previewCurrent: boolean;
  /** A change waits for its pause or its answer: the rules are being checked. */
  checking: boolean;
  /** Forgets the parameters' problems: another sport, format or template has other parameters. */
  clearParameterErrors: () => void;
  /**
   * The competition the edition is for once it exists: the one chosen (New edition), or the one Create made when its
   * edition then failed. Basics and Sport show it as fixed, and Create adds only the edition.
   */
  competition: Competition | null;
  /** Whether Create made that competition here (rather than it being chosen). */
  created: boolean;
  /** The edition being edited (Edit edition), or null when one is being created. */
  edition: Edition | null;
  /** The steps this wizard has, in order: Review's parts offer Change only for these. */
  steps: readonly WizardStep[];
  goTo: (step: WizardStep) => void;
}>;

/**
 * New competition (S09 D21): six steps whose answers live in the page — Basics, Sport, Format, Rules (the template's
 * parameters with the resolver's preview on each change, its problems on their fields), Entry and Review — then
 * **Create**: the competition, then its edition, pinned to the versions the preview answered. Next checks the step's
 * own fields; a refusal on Create opens the first step with a field it names. A failure after the competition exists
 * says so and keeps it (as S08 D19): Create then adds only the edition. Created, it opens the edition's dashboard.
 * Given a competition (New edition on it), the wizard starts with it chosen: its sport is the only choice, and Create
 * adds only the edition. Given an edition too (Edit edition), it starts with the edition's answers, has no Sport step
 * (nor Format and Rules once the rules are frozen) and **Save changes** replaces the edition from the version the page
 * opened on.
 */
export function NewCompetitionWizard({
  choices,
  competition: chosen = null,
  edition = null,
  onReload,
}: Readonly<{
  choices: WizardChoices;
  competition?: Competition | null;
  edition?: Edition | null;
  /** Edit edition: after a concurrency conflict, read the edition again and start over from it. */
  onReload?: () => void;
}>) {
  const { tenant } = useTenantWorkspace();
  const router = useRouter();
  const form = useForm<WizardValues>({
    resolver: zodResolver(wizardSchema),
    defaultValues:
      edition && chosen
        ? editionValues(edition, chosen.variant)
        : {
            ...emptyWizard,
            variant: chosen ? chosen.variant : choices.sports.length === 1 ? choices.sports[0]!.variant : "",
          },
  });
  const frozen = edition !== null && edition.rules.currentVersion !== null;
  const steps: readonly WizardStep[] = edition ? editionSteps(frozen) : wizardSteps.map((item) => item.key);
  const values = useWatch({ control: form.control }) as WizardValues;
  const [step, setStep] = useState<WizardStep>("basics");
  const [checked, setChecked] = useState<ParameterErrors>({});
  const [created, setCreated] = useState<Competition | null>(null);
  const existing = chosen ?? created;
  const [refusal, setRefusal] = useState<unknown>(null);
  // Next pressed on Rules while the rules were being checked: it goes on once they have been, if without a problem.
  const [nextWhenChecked, setNextWhenChecked] = useState(false);
  const heading = useRef<HTMLHeadingElement>(null);
  const moved = useRef(false);
  const createCompetition = useCreateCompetition();
  const createEdition = useCreateEdition();
  // The edition as the page opened on it: the change's basis.
  const [opened] = useState(() => ({
    id: edition?.id ?? "",
    competitionId: edition?.competitionId ?? "",
    version: edition?.version ?? 0,
  }));
  const updateEdition = useUpdateEdition(opened);

  const format = choices.formats.find((item) => item.code === values.formatCode);
  const template = templatesFor(choices, values.variant, values.formatCode).find(
    (item) => item.code === values.templateCode,
  );

  // The preview asks once the changes pause, with the body as text so an equal body is the same question. Frozen rules
  // aren't asked about: they don't change here.
  const body = format && template && !frozen ? JSON.stringify(toPreview(values)) : null;
  const [asked, setAsked] = useState(body);
  useEffect(() => {
    const timer = setTimeout(() => setAsked(body), previewDelay);
    return () => clearTimeout(timer);
  }, [body]);
  const preview = useRulesPreview(
    template && asked !== null ? { code: template.code, version: template.version } : null,
    asked === null ? null : JSON.parse(asked),
  );
  const current = asked === body && !preview.isPlaceholderData;
  const checking = body !== null && (asked !== body || preview.isFetching);
  const previewErrors = current ? parameterErrorsOf(preview.error) : {};
  const parameterErrors = { ...previewErrors, ...checked };
  const rulesReady = current && !checking && preview.isSuccess;

  // Rendering decides, not an effect: Next's wait ends with the check (S09 D21: Next on Rules needs an answer).
  if (nextWhenChecked && !checking) {
    setNextWhenChecked(false);
    if (step === "rules" && rulesReady) setStep("entry");
  }

  // The step's heading takes the focus when the step changes (not on arrival), so a screen reader starts there.
  useEffect(() => {
    if (moved.current) heading.current?.focus();
    moved.current = true;
  }, [step]);

  const clearParameterErrors = () =>
    setChecked((errors) =>
      Object.fromEntries(
        Object.entries(errors).filter(([key]) => stepOfField(key) !== "format" && stepOfField(key) !== "rules"),
      ),
    );
  const unset = (field: string) =>
    setChecked((errors) => Object.fromEntries(Object.entries(errors).filter(([key]) => key !== field)));
  const setFormatParameter = (code: string, value: ParameterValue) => {
    const parameter = format?.parameters[code];
    if (!parameter) return;
    form.setValue("formatParameters", withValue(values.formatParameters, code, value, parameter));
    unset(formatParameterField(code));
  };
  const setOverride = (path: string, value: ParameterValue) => {
    const parameter = template?.parameters[path];
    if (!parameter) return;
    form.setValue("overrides", withValue(values.overrides, path, value, parameter));
    unset(overrideField(path));
  };

  const index = steps.indexOf(step);
  const labelOf = (key: WizardStep) => wizardSteps.find((item) => item.key === key)!.label;
  const goTo = (next: WizardStep) => setStep(next);

  const next = async () => {
    // For a competition that exists, Basics asks only for the edition: its own details aren't checked.
    const fields = existing && step === "basics" ? editionBasicsFields : stepFields[step];
    const valid = await form.trigger([...fields]);
    const own =
      step === "format" && format
        ? checkParameters(format.parameters, values.formatParameters, formatParameterField)
        : step === "rules" && template
          ? checkParameters(template.parameters, values.overrides, overrideField)
          : {};
    // This step's own problems replace those found before (the preview says the resolver's again).
    setChecked((errors) => ({
      ...Object.fromEntries(Object.entries(errors).filter(([key]) => stepOfField(key) !== step)),
      ...own,
    }));
    const problems = Object.keys({ ...own, ...(step === "format" || step === "rules" ? previewErrors : {}) }).filter(
      (field) => stepOfField(field) === step,
    );
    if (!valid || problems.length > 0) return;
    if (step === "rules") {
      // The rules go on once the resolver has answered for them without a problem; while it is asked, Next waits.
      if (rulesReady) setStep("entry");
      else if (checking) setNextWhenChecked(true);
      return;
    }
    setStep(steps[index + 1]!);
  };

  // A refusal's fields go under their fields; the first step that shows one opens. Problems on a later step are found
  // again there, by Next or by the server on the next Create: the alert above says the refusal meanwhile.
  const refused = (error: unknown) => {
    setRefusal(error);
    if (!isApiProblem(error)) return;
    const failures = error.problem.errors ?? [];
    for (const failure of failures) {
      const field = formField(failure.field);
      if (field) form.setError(field, { type: "server", message: failureMessage(error.problem, failure.code) });
    }
    setChecked((errors) => ({ ...errors, ...parameterErrorsOf(error) }));
    const refusedSteps = failures.map((failure) => stepOfField(failure.field)).filter((item) => item !== null);
    const first = steps.find((key) => refusedSteps.includes(key));
    if (first) setStep(first);
  };

  const save = async () => {
    setRefusal(null);
    if (edition) {
      try {
        const saved = await updateEdition.mutateAsync(toUpdateEdition(values, current ? preview.data : undefined, edition));
        router.push(`${tenantPath(tenant.slug)}/competitions/${saved.competitionId}/editions/${saved.id}`);
      } catch (error) {
        refused(error);
      }
      return;
    }
    let competition = existing;
    if (!competition) {
      try {
        competition = await createCompetition.mutateAsync(toCreateCompetition(values));
        setCreated(competition);
      } catch (error) {
        refused(error);
        return;
      }
    }
    try {
      const edition = await createEdition.mutateAsync({
        competitionId: competition.id,
        body: toCreateEdition(values, current ? preview.data : undefined),
      });
      router.push(`${tenantPath(tenant.slug)}/competitions/${competition.id}/editions/${edition.id}`);
    } catch (error) {
      refused(error);
    }
  };

  const props: StepProps = {
    form,
    choices,
    format,
    template,
    parameterErrors,
    setFormatParameter,
    setOverride,
    preview,
    previewCurrent: current,
    checking,
    clearParameterErrors,
    competition: existing,
    created: created !== null,
    edition,
    steps,
    goTo,
  };
  const pending = createCompetition.isPending || createEdition.isPending || updateEdition.isPending;

  return (
    <div className="grid gap-6">
      <nav aria-label="Steps">
        <ol className="flex flex-wrap gap-2">
          {steps.map((key, position) => (
            <li key={key}>
              {position < index ? (
                <Button type="button" variant="ghost" onClick={() => goTo(key)}>
                  {position + 1}. {labelOf(key)}
                </Button>
              ) : (
                <span
                  aria-current={position === index ? "step" : undefined}
                  className={
                    position === index
                      ? "inline-flex min-h-11 items-center rounded-md bg-muted px-4 font-semibold"
                      : "inline-flex min-h-11 items-center px-4 text-muted-foreground"
                  }
                >
                  {position + 1}. {labelOf(key)}
                </span>
              )}
            </li>
          ))}
        </ol>
      </nav>

      {refusal && onReload && isConcurrencyConflict(refusal) ? (
        <ConflictAlert onReload={onReload} />
      ) : refusal ? (
        <div className="grid gap-2" role="alert">
          {created ? (
            <p className="font-medium">
              {created.name} was created; its edition wasn&apos;t. Create adds only the edition now.
            </p>
          ) : null}
          <ProblemAlert error={refusal} />
        </div>
      ) : null}

      <form
        noValidate
        className="grid gap-6"
        onSubmit={(event) => {
          event.preventDefault();
          if (step === "review") void save();
          else void next();
        }}
      >
        <h2
          ref={heading}
          tabIndex={-1}
          className="text-xl font-semibold outline-none focus-visible:ring-2 focus-visible:ring-ring"
        >
          {labelOf(step)}
        </h2>
        {step === "basics" ? <BasicsStep {...props} /> : null}
        {step === "sport" ? <SportStep {...props} /> : null}
        {step === "format" ? <FormatStep {...props} /> : null}
        {step === "rules" ? <RulesStep {...props} /> : null}
        {step === "entry" ? <EntryStep {...props} /> : null}
        {step === "review" ? <ReviewStep {...props} /> : null}

        <div className="flex flex-wrap gap-3">
          {index > 0 ? (
            <Button type="button" variant="outline" onClick={() => goTo(steps[index - 1]!)}>
              Back
            </Button>
          ) : null}
          {step === "review" ? (
            <Button type="submit" disabled={pending}>
              {edition
                ? pending
                  ? "Saving…"
                  : "Save changes"
                : pending
                  ? "Creating…"
                  : existing
                    ? "Create the edition"
                    : "Create"}
            </Button>
          ) : (
            <Button type="submit">Next</Button>
          )}
        </div>
      </form>
    </div>
  );
}
