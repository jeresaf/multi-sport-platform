"use client";

// Quick-create's second request (S08 D19): the athlete profile of the person just created, for the team's sport
// (`athlete_profile.create`). Only the primary position and the dominant side are asked (owner, plan Q2); other
// positions and the public name are changed on the person's page. A failure keeps the person and says what is left.
// A profile the server already holds (an answer lost on the way, or someone else added it) is found by reading the
// person again, and the step goes on to the membership.
import { Button } from "@msp/ui/components/button";
import { useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { ProblemAlert } from "@/components/problem-alert";
import { SelectField } from "@/components/select-field";
import { call, isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { personQueryKey, type Person } from "../../../../people/people-data";
import { dominantSides, isOpen, useSaveAthleteProfile, type DominantSide } from "../../../../people/[personId]/profile-data";
import type { SportLabels } from "../../../../people/[personId]/sport-labels";

type Values = { primaryPosition: string; dominantSide: string };

const fields = { primaryPosition: "primaryPosition", dominantSide: "dominantSide" } as const;

/** The refusals that may mean the profile was added after all: the person is read again to find out. */
const mayExist = (error: unknown) => isConcurrencyConflict(error) || isApiProblem(error, "PERSON_ATHLETE_PROFILE_EXISTS");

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
  const { tenant, client, can, canTenantWide } = useTenantWorkspace();
  const queryClient = useQueryClient();
  // The person as last read: a concurrency conflict reads them again, so "Try again" sends their current version.
  const [person, setPerson] = useState(created);
  const [rereading, setRereading] = useState(false);
  const [rereadFailed, setRereadFailed] = useState(false);
  const save = useSaveAthleteProfile(person, undefined);
  const form = useForm<Values>({ defaultValues: { primaryPosition: "", dominantSide: "" } });
  const heading = useRef<HTMLHeadingElement>(null);
  const definition = labels.definition(variant);
  const positions = definition?.positions ?? [];
  const sport = labels.variant(variant);
  const { errors } = form.formState;

  // The step replaced the duplicate check: a screen reader hears where it is.
  useEffect(() => heading.current?.focus(), []);

  const reread = async () => {
    setRereading(true);
    setRereadFailed(false);
    try {
      const fresh = await call(client.GET("/api/admin/v1/people/{personId}", { params: { path: { personId: person.id } } }));
      queryClient.setQueryData(personQueryKey(tenant.tenantId, fresh.id), fresh);
      if (fresh.athleteProfiles.some((profile) => profile.variant === variant && isOpen(profile))) {
        onSaved(fresh);
        return;
      }
      setPerson(fresh);
    } catch {
      setRereadFailed(true);
    } finally {
      setRereading(false);
    }
  };

  const submit = form.handleSubmit((values) => {
    // A new try answers for itself: an earlier re-read's failure no longer stands (review #158 R3).
    setRereadFailed(false);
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
          if (mayExist(error)) {
            void reread();
          }
        },
      },
    );
  });

  const busy = save.isPending || rereading;
  const kept = save.isError
    ? `${person.displayName} stays in the registry without an athlete profile. Try again, or add it on their page and then add them from the team's Players tab.`
    : "";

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
        {save.isError && needsAlert(save.error, fields) ? (
          <ProblemAlert error={save.error} title="The athlete profile wasn't added" />
        ) : null}
        {rereadFailed ? (
          <p role="alert" className="text-sm text-destructive">
            {`${person.displayName} couldn't be read again: open their page to see whether the profile was added.`}
          </p>
        ) : null}
        {/* Mounted from the start, so the change of its text is read out (pre-review 4). */}
        <p role="status" className="text-sm">
          {kept}{" "}
          {kept && canTenantWide("person.read") ? (
            <Link
              href={`${tenantPath(tenant.slug)}/people/${person.id}`}
              className="text-primary underline-offset-4 hover:underline"
            >
              {`Open ${person.displayName}'s page`}
            </Link>
          ) : null}
        </p>
        {labels.definitionFailed(variant) ? (
          <p role="alert" className="text-sm text-destructive">
            The sport&apos;s positions couldn&apos;t be read: add the profile without one, or choose it later on their page.
          </p>
        ) : positions.length === 0 ? (
          <p className="text-sm text-muted-foreground">
            {!can("sport.read")
              ? "The sport's positions aren't available to you: add the profile without one, or choose it later on their page."
              : definition
                ? "The sport names no positions to choose from."
                : "Reading the sport's positions…"}
          </p>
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
        <Button type="submit" className="justify-self-start" disabled={busy}>
          {busy ? "Adding…" : save.isError ? "Try again" : "Add profile and continue"}
        </Button>
      </form>
    </>
  );
}
