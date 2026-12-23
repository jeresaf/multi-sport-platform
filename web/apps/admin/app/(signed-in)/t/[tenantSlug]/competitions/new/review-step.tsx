"use client";

import { Button } from "@msp/ui/components/button";
import type { ReactNode } from "react";
import { Facts } from "@/components/viewer/facts";
import { formatDay } from "@/lib/entitlements";
import { numberRange, parameterValueLabel } from "@/lib/parameters";
import { rulesetUnsetLabel, rulesetValueLabel } from "@/lib/rulesets";
import { entryModes } from "./entry-step";
import type { StepProps } from "./wizard";
import type { WizardStep } from "./wizard-form";

function Part({
  title,
  step,
  goTo,
  children,
}: Readonly<{ title: string; step: WizardStep; goTo: (step: WizardStep) => void; children: ReactNode }>) {
  return (
    <section className="grid gap-3 rounded-md border p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-lg font-semibold">{title}</h3>
        <Button type="button" variant="outline" aria-label={`Change ${title.toLowerCase()}`} onClick={() => goTo(step)}>
          Change
        </Button>
      </div>
      {children}
    </section>
  );
}

const orNone = (value: string) => value.trim() || "None";

/**
 * Review (S09 D21): everything the steps chose, each part with **Change** back to its step. The format's settings and
 * the rules are the preview's (the defaults filled in); only the rules changed from the template are listed.
 */
export function ReviewStep({ form, choices, format, template, preview, competition, created, goTo }: StepProps) {
  const values = form.getValues();
  const sport = choices.sports.find((item) => item.variant === values.variant)?.name ?? values.variant;
  const snapshot = preview.data;
  const formatValues = snapshot?.format.parameters ?? values.formatParameters;
  const changed = template ? Object.keys(values.overrides).filter((path) => template.parameters[path]) : [];
  const registration = values.entryMode === "REGISTRATION";
  const day = (value: string) => (value ? formatDay(value) : "Not set");

  return (
    <div className="grid gap-4">
      <Part title="Basics" step="basics" goTo={goTo}>
        <Facts
          items={[
            ["Competition", competition ? `${competition.name}${created ? " (created)" : ""}` : values.name],
            ...(competition
              ? []
              : ([
                  ["Short name", orNone(values.shortName)],
                  ["Governing organisation", orNone(values.governingOrganisationName)],
                  ["Description", <span key="description" className="whitespace-pre-line">{orNone(values.description)}</span>],
                ] as const)),
            ["Edition", values.label],
            ["Days", `${day(values.startDate)} to ${day(values.endDate)}`],
          ]}
        />
      </Part>
      <Part title="Sport" step="sport" goTo={goTo}>
        <p>{sport}</p>
      </Part>
      <Part title="Format" step="format" goTo={goTo}>
        <Facts
          items={[
            ["Format", format ? `${format.name} (version ${snapshot?.format.version ?? format.version})` : values.formatCode],
            ...Object.entries(format?.parameters ?? {}).map(
              ([code, parameter]) =>
                [
                  parameter.label,
                  parameterValueLabel(Object.hasOwn(formatValues, code) ? formatValues[code]! : parameter.default, parameter.type),
                ] as const,
            ),
          ]}
        />
      </Part>
      <Part title="Rules" step="rules" goTo={goTo}>
        <Facts
          items={[
            [
              "Rules",
              template ? `${template.name} (version ${snapshot?.template.version ?? template.version})` : values.templateCode,
            ],
            [
              "Changed",
              template && changed.length > 0 ? (
                <ul key="changed" aria-label="Rules changed" className="grid gap-1">
                  {changed.map((path) => {
                    const parameter = template.parameters[path]!;
                    return (
                      <li key={path}>
                        {parameter.label}:{" "}
                        {parameterValueLabel(
                          values.overrides[path]!,
                          parameter.type,
                          (code) => rulesetValueLabel(template, code, path),
                          rulesetUnsetLabel(path),
                        )}
                      </li>
                    );
                  })}
                </ul>
              ) : (
                "Nothing: the template's rules as they are"
              ),
            ],
          ]}
        />
      </Part>
      <Part title="Entry" step="entry" goTo={goTo}>
        <Facts
          items={[
            ["How teams enter", entryModes.find((mode) => mode.value === values.entryMode)?.label ?? values.entryMode],
            ...(registration
              ? ([
                  ["Registration opens", day(values.registrationOpensOn)],
                  ["Registration closes", day(values.registrationClosesOn)],
                ] as const)
              : []),
            [
              "Roster size",
              snapshot ? numberRange(snapshot.values.roster.min, snapshot.values.roster.max) : "Shown once the rules are checked",
            ],
          ]}
        />
      </Part>
      <p className="text-muted-foreground">
        {competition ? "Create adds the edition to the competition." : "Create adds the competition, then its edition."}{" "}
        The edition starts as a draft: its rules can still change until registration opens.
      </p>
    </div>
  );
}
