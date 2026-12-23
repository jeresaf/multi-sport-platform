"use client";

import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import Link from "next/link";
import type { ReactNode } from "react";
import { Controller } from "react-hook-form";
import { FormField } from "@/components/form-field";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { acceptsNewChildren } from "../../organisations/organisations-data";
import { useOrganisationChoices } from "../../teams/teams-data";
import type { StepProps } from "./wizard";
import { limits } from "./wizard-form";

export function Section({ title, children }: Readonly<{ title: string; children: ReactNode }>) {
  return (
    <fieldset className="grid gap-4 rounded-md border p-4">
      <legend className="px-1 font-semibold">{title}</legend>
      {children}
    </fieldset>
  );
}

/**
 * Basics (S09 D21): the competition (its name, short name, governing organisation and description) and the edition
 * (its label and days). No logo here (D20): it is set on the competition's page. Once Create has made the competition
 * and only its edition failed, the competition is shown as made and only the edition's fields change.
 */
export function BasicsStep({ form, created }: StepProps) {
  const { tenant, can } = useTenantWorkspace();
  const { register, control } = form;
  const errors = form.formState.errors;
  const descriptionError = errors.description?.message;

  return (
    <div className="grid gap-5">
      <Section title="The competition">
        {created ? (
          <p>
            <Link
              href={`${tenantPath(tenant.slug)}/competitions/${created.id}`}
              className="text-primary underline-offset-4 hover:underline"
            >
              {created.name}
            </Link>{" "}
            was created. Its details change on its page.
          </p>
        ) : (
          <>
            <FormField
              id="competition-name"
              label="Name"
              hint="The name it is known by, such as Metro Football League."
              autoComplete="off"
              maxLength={limits.name}
              error={errors.name?.message}
              {...register("name")}
            />
            <FormField
              id="competition-short-name"
              label="Short name (optional)"
              hint="For tables and small screens."
              autoComplete="off"
              maxLength={limits.shortName}
              error={errors.shortName?.message}
              {...register("shortName")}
            />
            <Controller
              control={control}
              name="governingOrganisationId"
              render={({ field, fieldState }) => (
                <RecordSearchField
                  id="competition-governing-organisation"
                  noun="organisation"
                  legend="Governing organisation (optional)"
                  hint="The body that sanctions it, if it isn't your organisation itself. Dissolved organisations can't be chosen."
                  value={field.value}
                  initialName={form.getValues("governingOrganisationName") || undefined}
                  onChange={(id, chosen) => {
                    field.onChange(id);
                    form.setValue("governingOrganisationName", chosen?.displayName ?? "");
                  }}
                  error={fieldState.error?.message}
                  canSearch={can("organisation.read")}
                  noAccess="Choosing an organisation needs access to the organisations."
                  useChoices={useOrganisationChoices}
                  nameOf={(item) => item.displayName}
                  describe={(item) => ({
                    facts: [humanizeCode(item.type), item.city].filter(Boolean).join(" · "),
                    unavailable: acceptsNewChildren(item.status) ? null : "Dissolved: it can't govern a competition.",
                  })}
                  clearLabel="No governing organisation"
                  chosenMessage={(name) => `${name} chosen as the governing organisation.`}
                />
              )}
            />
            <div className="grid gap-2">
              <Label htmlFor="competition-description">Description (optional)</Label>
              <Textarea
                id="competition-description"
                maxLength={limits.description}
                aria-invalid={descriptionError ? true : undefined}
                aria-describedby={descriptionError ? "competition-description-error" : undefined}
                {...register("description")}
              />
              {descriptionError ? (
                <p id="competition-description-error" className="text-sm text-destructive">
                  {descriptionError}
                </p>
              ) : null}
            </div>
          </>
        )}
      </Section>

      <Section title="The edition">
        <FormField
          id="edition-label"
          label="Label"
          hint="Which edition this is, such as 2027 or 2027 Season A."
          autoComplete="off"
          maxLength={limits.label}
          error={errors.label?.message}
          {...register("label")}
        />
        <div className="grid gap-4 tablet:grid-cols-2">
          <FormField
            id="edition-start"
            label="First day"
            type="date"
            error={errors.startDate?.message}
            {...register("startDate")}
          />
          <FormField
            id="edition-end"
            label="Last day"
            type="date"
            error={errors.endDate?.message}
            {...register("endDate")}
          />
        </div>
      </Section>
    </div>
  );
}
