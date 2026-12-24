"use client";

import Link from "next/link";
import type { ReactNode } from "react";
import { FormField } from "@/components/form-field";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { CompetitionFields } from "../competition-fields";
import type { StepProps } from "./wizard";
import { limits } from "../competition-form";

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
 * (its label and days). No logo here (D20): it is set on the competition's page. For a competition that already exists
 * — chosen (New edition), or made by Create when only its edition failed — the competition is shown, linked, and only
 * the edition's fields are asked.
 */
export function BasicsStep({ form, competition, created, edition }: StepProps) {
  const { tenant } = useTenantWorkspace();
  const errors = form.formState.errors;
  const { register } = form;

  return (
    <div className="grid gap-5">
      <Section title="The competition">
        {competition ? (
          <p>
            <Link
              href={`${tenantPath(tenant.slug)}/competitions/${competition.id}`}
              className="text-primary underline-offset-4 hover:underline"
            >
              {competition.name}
            </Link>{" "}
            {created ? "was created." : edition ? "holds this edition." : "gets the new edition."} Its details change on
            its page.
          </p>
        ) : (
          <CompetitionFields form={form} />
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
