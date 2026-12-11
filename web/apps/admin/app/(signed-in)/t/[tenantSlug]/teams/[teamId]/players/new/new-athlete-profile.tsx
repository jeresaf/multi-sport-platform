"use client";

// Quick-create's second request (S08 D19): the athlete profile of the person just created, for the team's sport
// (`athlete_profile.create`). Only the primary position and the dominant side are asked (owner, plan Q2); other
// positions and the public name are changed on the person's page. A failure keeps the person and says what is left.
import { Button } from "@msp/ui/components/button";
import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { ProblemAlert } from "@/components/problem-alert";
import { SelectField } from "@/components/select-field";
import { call } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import type { Person } from "../../../../people/people-data";
import { dominantSides, useSaveAthleteProfile, type DominantSide } from "../../../../people/[personId]/profile-data";
import type { SportLabels } from "../../../../people/[personId]/sport-labels";

type Values = { primaryPosition: string; dominantSide: string };

const fields = { primaryPosition: "primaryPosition", dominantSide: "dominantSide" } as const;

export function NewAthleteProfile({
  person: created,
  variant,
  labels,
  step,
  onSaved,
}: Readonly<{
  person: Person;
  /** The team's variant: the profile's sport, not asked. */
  variant: string;
  labels: SportLabels;
  /** "Add player · New person · Step 4 of 5", said above the heading. */
  step: string;
  onSaved: (person: Person) => void;
}>) {
  const { tenant, client, can } = useTenantWorkspace();
  // The person as last read: a concurrency conflict reads them again, so "Try again" sends their current version.
  const [person, setPerson] = useState(created);
  const save = useSaveAthleteProfile(person, undefined);
  const form = useForm<Values>({ defaultValues: { primaryPosition: "", dominantSide: "" } });
  const heading = useRef<HTMLHeadingElement>(null);
  const positions = labels.definition(variant)?.positions ?? [];
  const sport = labels.variant(variant);
  const { errors } = form.formState;

  // The step replaced the duplicate check: a screen reader hears where it is.
  useEffect(() => heading.current?.focus(), []);

  const submit = form.handleSubmit((values) =>
    save.mutate(
      {
        variant,
        details: {
          primaryPosition: values.primaryPosition || null,
          otherPositions: [],
          dominantSide: (values.dominantSide || null) as DominantSide | null,
          publicName: null,
        },
      },
      {
        onSuccess: onSaved,
        onError: (error) => {
          applyFieldErrors(error, fields, form.setError);
          if (isConcurrencyConflict(error)) {
            void call(client.GET("/api/admin/v1/people/{personId}", { params: { path: { personId: person.id } } })).then(
              setPerson,
              () => undefined,
            );
          }
        },
      },
    ),
  );

  return (
    <>
      <header className="grid gap-1">
        <p className="text-sm text-muted-foreground">{step}</p>
        <h1 ref={heading} tabIndex={-1} className="text-2xl font-semibold outline-none">
          Their athlete profile
        </h1>
      </header>
      <form className="grid max-w-2xl gap-5" noValidate onSubmit={(event) => void submit(event)}>
        <p className="text-muted-foreground">
          {`${person.displayName} is now in the registry. To play, they need an athlete profile for ${sport}; then you add them to the team.`}
        </p>
        {save.isError ? (
          <div className="grid gap-2">
            {needsAlert(save.error, fields) ? (
              <ProblemAlert error={save.error} title="The athlete profile wasn't added" />
            ) : null}
            <p className="text-sm" role="status">
              {`${person.displayName} stays in the registry without one. Try again, or add it on their page and then add them from the team's Players tab.`}{" "}
              {can("person.read") ? (
                <Link
                  href={`${tenantPath(tenant.slug)}/people/${person.id}`}
                  className="text-primary underline-offset-4 hover:underline"
                >
                  {`Open ${person.displayName}'s page`}
                </Link>
              ) : null}
            </p>
          </div>
        ) : null}
        <SelectField
          id="quick-create-primary-position"
          label="Primary position (optional)"
          hint="The membership's position starts from it."
          error={errors.primaryPosition?.message}
          {...form.register("primaryPosition")}
        >
          <option value="">None</option>
          {positions.map((position) => (
            <option key={position.code} value={position.code}>
              {position.label}
            </option>
          ))}
        </SelectField>
        <SelectField
          id="quick-create-dominant-side"
          label="Dominant side (optional)"
          error={errors.dominantSide?.message}
          {...form.register("dominantSide")}
        >
          <option value="">Not recorded</option>
          {dominantSides.map((side) => (
            <option key={side} value={side}>
              {humanizeCode(side)}
            </option>
          ))}
        </SelectField>
        <Button type="submit" className="justify-self-start" disabled={save.isPending}>
          {save.isPending ? "Adding…" : save.isError ? "Try again" : "Add profile and continue"}
        </Button>
      </form>
    </>
  );
}
