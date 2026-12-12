"use client";

import { Button } from "@msp/ui/components/button";
import { useEffect } from "react";
import { useForm, type UseFormRegisterReturn } from "react-hook-form";
import { ConflictAlert } from "@/components/conflict-alert";
import { ProblemAlert } from "@/components/problem-alert";
import { UnavailableNote } from "@/components/unavailable-note";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { useHydrated } from "@/lib/hydrated";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import {
  useSaveTeamPolicy,
  type MembershipConcurrency,
  type ShirtNumberClash,
  type TeamPolicy,
  type TeamRules,
} from "./team-rules-data";

type Choice<T extends string> = Readonly<{ value: T; label: string; detail: string }>;

const concurrencyChoices: ReadonlyArray<Choice<MembershipConcurrency>> = [
  {
    value: "ONE_PER_VARIANT",
    label: "One team at a time in each sport",
    detail:
      "A player belongs to one team in a sport at a time, and may also be on loan to one other. Adding them to another team asks to end their current membership.",
  },
  {
    value: "ANY",
    label: "Several teams at once",
    detail:
      "A player may belong to several teams in a sport at the same time, for example a school team and a club team. They still can't be added twice to the same team.",
  },
];

const shirtNumberChoices: ReadonlyArray<Choice<ShirtNumberClash>> = [
  {
    value: "REFUSE",
    label: "Refuse a number already worn",
    detail: "A shirt number another current player of the team wears can't be given.",
  },
  {
    value: "WARN",
    label: "Warn, then allow",
    detail: "The form says who wears the number, and the person adding the player can use it anyway.",
  },
];

const noteId = "team-rules-read-only";

function RuleChoices<T extends string>({
  name,
  legend,
  choices,
  registration,
}: Readonly<{ name: string; legend: string; choices: ReadonlyArray<Choice<T>>; registration: UseFormRegisterReturn }>) {
  return (
    <fieldset className="grid gap-3">
      <legend className="mb-1 font-semibold">{legend}</legend>
      {choices.map((choice) => {
        const id = `${name}-${choice.value}`;
        return (
          <div key={choice.value} className="flex min-h-11 items-start gap-3">
            <input
              id={id}
              type="radio"
              value={choice.value}
              aria-describedby={`${id}-detail`}
              className="mt-1 size-5 accent-primary"
              {...registration}
            />
            <span className="grid gap-0.5">
              <label htmlFor={id} className="font-medium">
                {choice.label}
              </label>
              <span id={`${id}-detail`} className="text-sm text-muted-foreground">
                {choice.detail}
              </span>
            </span>
          </div>
        );
      })}
    </fieldset>
  );
}

function toRules(policy: TeamPolicy): TeamRules {
  return { membershipConcurrency: policy.membershipConcurrency, shirtNumberClash: policy.shirtNumberClash };
}

/**
 * Settings → Team rules (S08 D11): the two rules as choices, each explained. `editable` when the user may change them
 * now; `unavailable` says why they can't when their roles allow it but the tenant can't (read-only). Both rules are sent
 * together with the version read; a conflict offers to read them again.
 */
export function TeamRulesForm({
  policy,
  editable,
  unavailable,
  onReload,
}: Readonly<{ policy: TeamPolicy; editable: boolean; unavailable: string | null; onReload: () => void }>) {
  const hydrated = useHydrated();
  const { tenant } = useTenantWorkspace();
  const form = useForm<TeamRules>({ defaultValues: toRules(policy) });
  const { reset } = form;
  useEffect(() => reset(toRules(policy)), [policy, reset]);
  const save = useSaveTeamPolicy(policy.version);
  const { isDirty } = form.formState;
  const refusal = editable ? null : unavailable;
  const reload = () => {
    save.reset();
    onReload();
  };

  return (
    <form
      className="grid gap-6"
      noValidate
      onSubmit={form.handleSubmit((rules) => save.mutate(rules))}
      aria-describedby={editable ? undefined : noteId}
    >
      {editable ? null : refusal ? (
        <UnavailableNote id={noteId} reason={refusal} />
      ) : (
        <p id={noteId} className="rounded-md border bg-muted p-3 text-sm">
          You can see these rules but not change them. An owner or administrator of {tenant.displayName} can.
        </p>
      )}
      {isConcurrencyConflict(save.error) ? (
        <ConflictAlert onReload={reload} />
      ) : save.isError ? (
        <ProblemAlert error={save.error} />
      ) : null}

      <fieldset disabled={!editable} className="grid gap-6">
        <legend className="sr-only">Team rules</legend>
        <RuleChoices
          name="membershipConcurrency"
          legend="Players in more than one team"
          choices={concurrencyChoices}
          registration={form.register("membershipConcurrency")}
        />
        <RuleChoices
          name="shirtNumberClash"
          legend="Shirt numbers"
          choices={shirtNumberChoices}
          registration={form.register("shirtNumberClash")}
        />
      </fieldset>

      <p className="text-sm text-muted-foreground">
        A change applies to players added or changed from then on. Memberships that a stricter rule wouldn&apos;t allow
        stay as they are.
      </p>

      {editable || refusal ? (
        <div className="flex flex-wrap items-center gap-3">
          <Button
            type="submit"
            disabled={!editable || !hydrated || !isDirty || save.isPending}
            aria-describedby={refusal ? noteId : undefined}
          >
            {save.isPending ? "Saving…" : "Save changes"}
          </Button>
          <p role="status" className="text-sm text-muted-foreground">
            {save.isSuccess && !isDirty ? "Saved." : ""}
          </p>
        </div>
      ) : null}
    </form>
  );
}
