"use client";

import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { Controller, type UseFormReturn } from "react-hook-form";
import { FormField } from "@/components/form-field";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { acceptsNewChildren } from "../organisations/organisations-data";
import { useOrganisationChoices } from "../teams/teams-data";
import { limits, type CompetitionDetails } from "./competition-form";

/**
 * A competition's details (S09 D2), New competition's Basics and Edit details: its name, short name, governing
 * organisation (found by a search; a dissolved one can't be chosen, but one already chosen stays until changed) and
 * description. Any form whose values include the details can show them.
 */
export function CompetitionFields<T extends CompetitionDetails>({ form: typed }: Readonly<{ form: UseFormReturn<T> }>) {
  // The fields are the details', which every such form has: read it as a form of the details only.
  const form = typed as unknown as UseFormReturn<CompetitionDetails>;
  const { can } = useTenantWorkspace();
  const { register, control } = form;
  const errors = form.formState.errors;
  const descriptionError = errors.description?.message;

  return (
    <>
      <FormField
        id="competition-name"
        label="Name"
        hint="The name it is known by, such as Metro League."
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
  );
}
