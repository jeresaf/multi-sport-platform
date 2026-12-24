"use client";

import { Button } from "@msp/ui/components/button";
import Link from "next/link";
import type { ReactNode } from "react";
import { Facts } from "@/components/viewer/facts";
import { formatDay } from "@/lib/entitlements";
import { numberRange, parameterValueLabel } from "@/lib/parameters";
import { rulesetUnsetLabel, rulesetValueLabel } from "@/lib/rulesets";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { takesAmendment } from "../[competitionId]/editions/rules-data";
import { entryModes } from "./entry-step";
import type { StepProps } from "./wizard";
import type { WizardStep } from "./wizard-form";

function Part({
  title,
  step,
  goTo,
  children,
}: Readonly<{ title: string; step: WizardStep | null; goTo: (step: WizardStep) => void; children: ReactNode }>) {
  return (
    <section className="grid gap-3 rounded-md border p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-lg font-semibold">{title}</h3>
        {step ? (
          <Button type="button" variant="outline" aria-label={`Change ${title.toLowerCase()}`} onClick={() => goTo(step)}>
            Change
          </Button>
        ) : null}
      </div>
      {children}
    </section>
  );
}

const orNone = (value: string) => value.trim() || "None";

/**
 * Review (S09 D21): everything the steps chose, each part with **Change** back to its step. The format's settings and
 * the rules are the preview's (the defaults filled in); only the rules changed from the template are listed. Editing an
 * edition, the sport isn't shown (it is the competition's), frozen rules are named with a link to the Rules tab, and a
 * draft's rules moving to a later template or format version say so.
 */
export function ReviewStep({ form, choices, format, template, preview, competition, created, edition, steps, goTo }: StepProps) {
  const { tenant } = useTenantWorkspace();
  const values = form.getValues();
  const has = (step: WizardStep) => steps.includes(step);
  const frozen = edition !== null && edition.rules.currentVersion !== null;
  const moves =
    edition && !frozen && preview.data
      ? ([
          ["Rules", template?.name ?? values.templateCode, edition.rules.template, preview.data.template],
          ["Format", format?.name ?? values.formatCode, edition.rules.format, preview.data.format],
        ] as const).filter(([, , was, is]) => was.code === is.code && was.version !== is.version)
      : [];
  const sport = choices.sports.find((item) => item.variant === values.variant)?.name ?? values.variant;
  const snapshot = preview.data;
  const formatValues = snapshot?.format.parameters ?? values.formatParameters;
  const changed = template ? Object.keys(values.overrides).filter((path) => template.parameters[path]) : [];
  const registration = values.entryMode === "REGISTRATION";
  const day = (value: string) => (value ? formatDay(value) : "Not set");

  return (
    <div className="grid gap-4">
      <Part title="Basics" step={has("basics") ? "basics" : null} goTo={goTo}>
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
      {has("sport") ? (
        <Part title="Sport" step="sport" goTo={goTo}>
          <p>{sport}</p>
        </Part>
      ) : null}
      {frozen && edition ? (
        <Part title="Rules" step={null} goTo={goTo}>
          <p>
            Version {edition.rules.currentVersion}, frozen: they change only by an amendment
            {takesAmendment(edition) ? "" : ", once the edition starts"}, on the{" "}
            <Link
              href={`${tenantPath(tenant.slug)}/competitions/${edition.competitionId}/editions/${edition.id}?tab=rules`}
              className="text-primary underline-offset-4 hover:underline"
            >
              {"edition's Rules tab"}
            </Link>
            .
          </p>
        </Part>
      ) : null}
      {has("format") ? (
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
      ) : null}
      {has("rules") ? (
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
          {moves.map(([part, name, was, is]) => (
            <p key={part} className="text-sm text-muted-foreground">
              {`${part}: saving moves the edition from ${name} version ${was.version} to version ${is.version}, the latest published.`}
            </p>
          ))}
        </Part>
      ) : null}
      <Part title="Entry" step={has("entry") ? "entry" : null} goTo={goTo}>
        <Facts
          items={[
            ["How teams enter", entryModes.find((mode) => mode.value === values.entryMode)?.label ?? values.entryMode],
            ...(registration
              ? ([
                  ["Registration opens", day(values.registrationOpensOn)],
                  ["Registration closes", day(values.registrationClosesOn)],
                ] as const)
              : []),
            ...(frozen
              ? []
              : ([
                  [
                    "Roster size",
                    snapshot
                      ? numberRange(snapshot.values.roster.min, snapshot.values.roster.max)
                      : "Shown once the rules are checked",
                  ],
                ] as const)),
          ]}
        />
      </Part>
      <p className="text-muted-foreground">
        {edition
          ? frozen
            ? "Save changes replaces the edition's details; its rules stay as frozen."
            : "Save changes replaces the edition's details and rules. Its rules can still change until it leaves draft."
          : `${competition ? "Create adds the edition to the competition." : "Create adds the competition, then its edition."} The edition starts as a draft: its rules can still change until registration opens.`}
      </p>
    </div>
  );
}
