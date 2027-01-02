"use client";

import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Plus } from "lucide-react";
import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { useFieldArray, useForm, useWatch } from "react-hook-form";
import { EmptyState } from "@/components/empty-state";
import { FormField } from "@/components/form-field";
import { Loading } from "@/components/loading";
import { AgeBadge } from "@/components/people/person-badges";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { call, isApiProblem } from "@/lib/api";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useCountries } from "@/lib/reference-data";
import { todayIn, useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useSportLabels } from "../[personId]/sport-labels";
import {
  nameMatchLimit,
  personQueryKey,
  useNameMatches,
  type CheckDuplicatesResponse,
  type Person,
} from "../people-data";
import { checkedSave, type Attempt, type Review } from "../checked-save";
import { DetailFields, NameFields } from "./biodata-fields";
import { DuplicateReview } from "./duplicate-review";
import {
  apiFields,
  defaultValues,
  displayNameOf,
  emptyIdentifier,
  limits,
  nameFields,
  personSchema,
  toCheckRequest,
  toCreateRequest,
  type Values,
} from "./person-form";

type Step = "name" | "details" | "review";

const steps: Readonly<Record<Step, { number: number; title: string }>> = {
  name: { number: 1, title: "Who are you adding?" },
  details: { number: 2, title: "Their details" },
  review: { number: 3, title: "Check for duplicates" },
};

/** How long the name search waits after the last key, as the directory's search does. */
const searchDelay = 300;

const dateFormat = new Intl.DateTimeFormat("en-GB", { dateStyle: "long", timeZone: "UTC" });

/**
 * "Shamim Nankya" → first name "Shamim", last name "Nankya": a name typed in a search, as Add person's name fields. The
 * last word is the last name, the rest the first name (one word is a first name); the registrar corrects either.
 */
export function splitName(text: string): { firstName: string; lastName: string } {
  const words = text.trim().split(/\s+/).filter(Boolean);
  if (words.length < 2) {
    return { firstName: words[0] ?? "", lastName: "" };
  }
  return { firstName: words.slice(0, -1).join(" "), lastName: words.at(-1)! };
}

/**
 * Add person's steps (S06 D5, D6; admin-app.md): search-first. The name first, with the people it already finds; then
 * the details; then the duplicate check, and its review when it finds anyone. A check that went stale or expired before
 * the save runs again once, by itself. Used by Registry → People → Add person and by Add player's quick-create (S08
 * D19), which opens it with the name typed in its search. The caller checks `person.create`.
 */
export function AddPersonFlow({
  title,
  stepCount = 3,
  initialName,
  focusOnOpen = false,
  onCreated,
  onCancel,
}: Readonly<{
  /** What the steps are part of ("Add person"), said above each step's heading. */
  title: string;
  /** How many steps the whole task has (quick-create adds the athlete profile and the membership after these). */
  stepCount?: number;
  /** The name to start from (quick-create's search text). */
  initialName?: { firstName: string; lastName: string };
  /** Whether the first step's heading takes the focus when the flow opens (it replaced another view). */
  focusOnOpen?: boolean;
  /** The person created (the people directory is already marked stale and the person kept). */
  onCreated: (person: Person) => void;
  /** A way back from the first step, with its words (Add player's search). */
  onCancel?: { label: string; action: () => void };
}>) {
  const { tenant, client, can } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const countries = useCountries();
  const [step, setStep] = useState<Step>("name");
  const [review, setReview] = useState<Review<Values> | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  const firstRender = useRef(!focusOnOpen);

  // An identifier starts no later than the tenant's today (Q46); until its time zone is read, there is no cap.
  const zone = useTenantTimeZoneOnceRead();
  const today = zone.isLoading ? "" : todayIn(zone.timeZone);
  const form = useForm<Values>({
    resolver: zodResolver(personSchema(today)),
    defaultValues: { ...defaultValues, ...initialName },
    mode: "onTouched",
  });
  const identifierRows = useFieldArray({ control: form.control, name: "externalIdentifiers" });
  const [firstName, lastName, displayName] = useWatch({
    control: form.control,
    name: ["firstName", "lastName", "displayName"],
  });

  // The name search follows the typing once it pauses.
  const typed = `${firstName.trim()} ${lastName.trim()}`.trim();
  const [search, setSearch] = useState("");
  useEffect(() => {
    const timer = setTimeout(() => setSearch(typed), searchDelay);
    return () => clearTimeout(timer);
  }, [typed]);
  const matches = useNameMatches(step === "name" ? search : "");

  const labels = useSportLabels(review?.candidates.flatMap((candidate) => candidate.athleteVariants) ?? []);

  // Each step starts at its heading, so a screen reader hears where it is.
  useEffect(() => {
    if (firstRender.current) {
      firstRender.current = false;
      return;
    }
    heading.current?.focus();
  }, [step]);

  const check = (values: Values): Promise<CheckDuplicatesResponse> =>
    call(client.POST("/api/admin/v1/people/duplicate-check", { body: toCheckRequest(values) }));
  const create = (values: Values, checkToken: string | null, reason: string | null): Promise<Person> =>
    call(client.POST("/api/admin/v1/people", { body: toCreateRequest(values, checkToken, reason) }));

  const save = useMutation({
    mutationFn: (attempt: Attempt<Values>) => checkedSave(attempt, { check, save: create }),
    onSuccess: (outcome) => {
      if (outcome.kind === "review") {
        setReview(outcome.review);
        setStep("review");
        return;
      }
      const { person } = outcome;
      queryClient.setQueryData(personQueryKey(tenant.tenantId, person.id), person);
      void queryClient.invalidateQueries({ queryKey: ["people", tenant.tenantId] });
      onCreated(person);
    },
    onError: (error) => {
      applyFieldErrors(error, apiFields, form.setError);
      // A refused field is shown on its step; a taken identifier is changed on the details.
      const fields = isApiProblem(error) ? (error.problem.errors ?? []).map((failure) => failure.field) : [];
      if (fields.some((field) => (nameFields as readonly string[]).includes(field))) {
        setStep("name");
      } else if (
        fields.some((field) => Object.hasOwn(apiFields, field)) ||
        isApiProblem(error, "PERSON_EXTERNAL_ID_EXISTS")
      ) {
        setStep("details");
      }
    },
  });

  const personHref = (id: string) => `${tenantPath(tenant.slug)}/people/${id}`;
  const { errors } = form.formState;
  const name = displayNameOf({ firstName, lastName, displayName });
  const countryName = (code: string) =>
    code ? (countries.data?.items.find((country) => country.code === code)?.name ?? code) : "Not recorded";
  const matchItems = matches.data?.items ?? [];

  const goToDetails = async () => {
    if (await form.trigger([...nameFields])) {
      save.reset();
      setStep("details");
    }
  };
  const submitDetails = form.handleSubmit((values) => {
    // Empty identifier rows are dropped first: the API names a refused identifier by its index among those sent.
    const empty = values.externalIdentifiers.flatMap((row, index) =>
      row.authority.trim() || row.value.trim() || row.validFrom ? [] : [index],
    );
    if (empty.length > 0) {
      identifierRows.remove(empty);
    }
    const externalIdentifiers = values.externalIdentifiers.filter((_, index) => !empty.includes(index));
    save.mutate({ values: { ...values, externalIdentifiers }, reviewed: null, reason: null });
  });

  return (
    <>
      <header className="grid gap-1">
        <p className="text-sm text-muted-foreground">
          {title} · Step {steps[step].number} of {stepCount}
        </p>
        <h1 ref={heading} tabIndex={-1} className="text-2xl font-semibold outline-none">
          {steps[step].title}
        </h1>
      </header>

      {save.isError && needsAlert(save.error, apiFields) ? <ProblemAlert error={save.error} /> : null}

      {step === "name" ? (
        <form
          className="grid gap-5"
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            void goToDetails();
          }}
        >
          <p className="text-muted-foreground">
            Start with their name: if they are already registered, open their record instead of adding them again.
          </p>
          <NameFields form={form} />

          {can("person.read") ? (
            <section className="grid gap-3" aria-labelledby="matches-heading">
              <h2 id="matches-heading" className="text-lg font-semibold">
                Already registered
              </h2>
              <p className="sr-only" aria-live="polite">
                {search.length < 2 || matches.isPending || matches.isError
                  ? ""
                  : matches.data.page.hasMore
                    ? `More than ${nameMatchLimit} people already registered with a similar name: type more of the name to narrow them down`
                    : matchItems.length === 1
                      ? "1 person already registered with a similar name"
                      : `${matchItems.length} people already registered with a similar name`}
              </p>
              {search.length < 2 ? (
                <p className="text-sm text-muted-foreground">People with a similar name show here as you type.</p>
              ) : matches.isPending ? (
                <Loading />
              ) : matches.isError ? (
                <ProblemAlert error={matches.error} title="The search didn't work" />
              ) : matchItems.length === 0 ? (
                <EmptyState title="No one with this name yet">Continue to add them.</EmptyState>
              ) : (
                <>
                  <ul className="grid gap-2">
                    {matchItems.map((person) => (
                      <li key={person.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-md border p-3">
                        <Link
                          href={personHref(person.id)}
                          className="flex min-h-11 items-center break-words text-primary underline-offset-4 hover:underline"
                        >
                          {person.displayName}
                        </Link>
                        <span className="text-sm text-muted-foreground">Born {person.birthYear ?? "not recorded"}</span>
                        <span className="text-sm text-muted-foreground">{countryName(person.nationality ?? "")}</span>
                        <AgeBadge ageStatus={person.ageStatus} />
                        <StatusBadge status={person.status} />
                      </li>
                    ))}
                  </ul>
                  {matches.data?.page.hasMore ? (
                    <p className="text-sm text-muted-foreground">
                      The first {nameMatchLimit} are shown: type more of the name to narrow them down.
                    </p>
                  ) : null}
                </>
              )}
            </section>
          ) : null}

          <div className="flex flex-wrap gap-3">
            <Button type="submit">Continue</Button>
            {onCancel ? (
              <Button type="button" variant="outline" onClick={onCancel.action}>
                {onCancel.label}
              </Button>
            ) : null}
          </div>
        </form>
      ) : null}

      {step === "details" ? (
        <form className="grid gap-5" noValidate onSubmit={submitDetails}>
          <p className="text-muted-foreground">
            Only first and last name are needed: add what you know. {name} is checked against everyone registered
            before being added.
          </p>
          {countries.isError ? (
            <ProblemAlert error={countries.error} title="The list of countries didn't load" />
          ) : null}
          <DetailFields
            form={form}
            countries={countries.data?.items ?? []}
            displayNameHint={`How they are named on screens and team sheets. Without one: ${typed}.`}
          />

          <fieldset className="grid gap-3">
            <legend className="text-lg font-semibold">External identifiers</legend>
            <p className="text-sm text-muted-foreground">
              Numbers a federation, a school or your organisation gave them, such as KMSA_REG_NO. National ID and
              passport numbers aren&apos;t recorded.
            </p>
            {identifierRows.fields.map((row, index) => (
              <div
                key={row.id}
                className="grid gap-3 rounded-md border p-3 tablet:grid-cols-[1fr_1fr_1fr_auto] tablet:items-end"
              >
                <FormField
                  id={`identifier-${index}-authority`}
                  label="Issued by (code)"
                  autoCapitalize="characters"
                  autoComplete="off"
                  error={errors.externalIdentifiers?.[index]?.authority?.message}
                  {...form.register(`externalIdentifiers.${index}.authority`)}
                />
                <FormField
                  id={`identifier-${index}-value`}
                  label="Identifier"
                  autoComplete="off"
                  error={errors.externalIdentifiers?.[index]?.value?.message}
                  {...form.register(`externalIdentifiers.${index}.value`)}
                />
                <FormField
                  id={`identifier-${index}-validFrom`}
                  label="Valid from (optional)"
                  type="date"
                  max={today || undefined}
                  disabled={zone.isLoading}
                  error={errors.externalIdentifiers?.[index]?.validFrom?.message}
                  {...form.register(`externalIdentifiers.${index}.validFrom`)}
                />
                <Button type="button" variant="outline" onClick={() => identifierRows.remove(index)}>
                  Remove
                </Button>
              </div>
            ))}
            {identifierRows.fields.length < limits.identifiers ? (
              <Button
                type="button"
                variant="outline"
                className="justify-self-start"
                onClick={() => identifierRows.append({ ...emptyIdentifier })}
              >
                <Plus aria-hidden="true" />
                Add an identifier
              </Button>
            ) : null}
          </fieldset>

          <div className="flex flex-wrap gap-3">
            <Button type="submit" disabled={save.isPending}>
              {save.isPending ? "Checking…" : "Check and add"}
            </Button>
            {/* Not while the save runs: going on from there again would add the person twice. */}
            <Button type="button" variant="outline" disabled={save.isPending} onClick={() => setStep("name")}>
              Back
            </Button>
          </div>
        </form>
      ) : null}

      {step === "review" && review ? (
        <DuplicateReview
          newPerson={{
            displayName: displayNameOf(review.values),
            born: review.values.dateOfBirth
              ? dateFormat.format(new Date(`${review.values.dateOfBirth}T00:00:00Z`))
              : "Not recorded",
            nationality: countryName(review.values.nationality),
          }}
          candidates={review.candidates}
          notice={review.notice}
          personHref={personHref}
          variantLabel={labels.variant}
          busy={save.isPending}
          canOpen={can("person.read")}
          onProceed={(reason) => save.mutate({ values: review.values, reviewed: review, reason })}
          onChangeDetails={() => {
            save.reset();
            setStep("details");
          }}
        />
      ) : null}
    </>
  );
}
