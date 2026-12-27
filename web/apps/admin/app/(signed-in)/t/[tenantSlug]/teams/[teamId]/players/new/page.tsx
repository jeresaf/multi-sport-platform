"use client";

import { useParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { BackLink } from "@/components/viewer/facts";
import { actionAccess } from "@/lib/action-access";
import { isApiProblem } from "@/lib/api";
import { teamCategoryLabel } from "@msp/ui/lib/team-category";
import { todayIn, useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { AddPersonFlow, splitName } from "../../../../people/new/add-person-flow";
import type { Person } from "../../../../people/people-data";
import { useSportLabels } from "../../../../people/[personId]/sport-labels";
import { addPlayerActions, type PlayerChoice } from "../../../players-data";
import { choiceOf, quickCreateActions } from "./quick-create";
import { useTeam } from "../../../teams-data";
import { AddPlayerForm } from "./add-player-form";
import { NewAthleteProfile } from "./new-athlete-profile";

/**
 * Where Add player is: finding the person (or, chosen, adding them), or quick-create's person and athlete profile
 * (D19). The stages are kept in the page (owner, plan Q3): a reload starts over at the search, which then finds the
 * person created.
 */
type Stage =
  | { kind: "find"; search?: string }
  | { kind: "person"; name: { firstName: string; lastName: string }; search: string }
  | { kind: "profile"; person: Person }
  | { kind: "membership"; choice: PlayerChoice };

/**
 * Registry → Teams → a team → Players → **Add player** (S08 D3, D4, D6–D8, D19, D20): the person found by name, the
 * first day, position, shirt number and loan, or a past membership ("They no longer play here"). The rules' refusals
 * come back as choices: end the membership in the way and add here, another number, or "Use it anyway" when the team
 * rules allow a shared number. Someone not in the registry is quick-created (D19): Add person's steps with the name
 * typed, their athlete profile for the team's sport, then the membership; three requests, and a failure after the
 * person exists keeps them. Saved, it returns to the team's Players tab.
 */
export default function AddPlayerPage() {
  const { teamId } = useParams<{ teamId: string }>();
  const { tenant, can, unavailable } = useTenantWorkspace();
  const team = useTeam(teamId);
  const zone = useTenantTimeZoneOnceRead();
  const labels = useSportLabels(team.data ? [team.data.variant] : []);
  const { allowed, reason } = actionAccess(addPlayerActions, can, unavailable);
  const [stage, setStage] = useState<Stage>({ kind: "find" });
  // The person the form has chosen, as it last said.
  const [chosenId, setChosenId] = useState<string | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  const teamHref = `${tenantPath(tenant.slug)}/teams/${teamId}`;
  const playersHref = `${teamHref}?tab=players`;

  // Back from quick-create, the page's heading takes the focus: the view it was on is gone.
  const stageKind = stage.kind;
  const returned = useRef(false);
  useEffect(() => {
    if (stageKind !== "find" && stageKind !== "membership") {
      returned.current = true;
    } else if (returned.current) {
      heading.current?.focus();
    }
  }, [stageKind]);

  if (!allowed && !reason) {
    return <ForbiddenView />;
  }
  if (isApiProblem(team.error, "TEAM_NOT_FOUND")) {
    return <NotFoundView />;
  }

  const data = team.data;
  const ready = allowed && data && !zone.isLoading;
  // Quick-create (D19): not for the team manager, who can't create people (Q65), nor for a past membership (plan Q1).
  const canQuickCreate = quickCreateActions.every((action) => can(action));
  const flowTitle = data ? `Add player to ${data.name} · New person` : "Add player · New person";

  if (ready && stage.kind === "person") {
    return (
      <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
        <BackLink href={playersHref}>{`${data.name}: players`}</BackLink>
        <AddPersonFlow
          title={flowTitle}
          stepCount={5}
          initialName={stage.name}
          focusOnOpen
          onCreated={(person) => setStage({ kind: "profile", person })}
          onCancel={{ label: "Back to the search", action: () => setStage({ kind: "find", search: stage.search }) }}
        />
      </section>
    );
  }
  if (ready && stage.kind === "profile") {
    return (
      <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
        <BackLink href={playersHref}>{`${data.name}: players`}</BackLink>
        <NewAthleteProfile
          person={stage.person}
          variant={data.variant}
          labels={labels}
          step={`${flowTitle} · Step 4 of 5`}
          onSaved={(person) => {
            setChosenId(person.id);
            setStage({ kind: "membership", choice: choiceOf(person, data.variant) });
          }}
        />
      </section>
    );
  }

  // The person quick-created, while they are still the one chosen: another choice drops the page's words about them
  // (review #158 R1).
  const added = stage.kind === "membership" && chosenId === stage.choice.id ? stage.choice : null;
  const initialChoice = stage.kind === "membership" ? stage.choice : null;
  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <BackLink href={playersHref}>{data ? `${data.name}: players` : "Players"}</BackLink>
      <header className="grid gap-1">
        {added ? <p className="text-sm text-muted-foreground">{`${flowTitle} · Step 5 of 5`}</p> : null}
        <h1 ref={heading} tabIndex={-1} className="text-2xl font-semibold outline-none">
          Add player
        </h1>
        <p className="text-muted-foreground">
          {added
            ? `${added.person.displayName} is in the registry with an athlete profile. Finish adding them to the team: if you leave now, find them by name next time.`
            : `${data ? `To ${data.name} (${teamCategoryLabel(data)}). ` : ""}Find the person by name: the birth year and current team tell two people of one name apart. To play, they need an athlete profile for the team's sport.`}
        </p>
      </header>
      {reason ? <UnavailableNote id="add-player-unavailable" reason={reason} /> : null}
      {team.isError ? <ProblemAlert error={team.error} /> : null}
      {ready ? (
        <AddPlayerForm
          key={initialChoice?.id ?? "find"}
          team={data}
          today={todayIn(zone.timeZone)}
          playersHref={playersHref}
          initialChoice={initialChoice}
          initialSearch={stage.kind === "find" ? stage.search : undefined}
          onAddNew={canQuickCreate ? (text) => setStage({ kind: "person", name: splitName(text), search: text }) : undefined}
          onChosenChange={(chosen) => setChosenId(chosen?.id ?? null)}
        />
      ) : null}
      {allowed && !team.isError && (!data || zone.isLoading) ? <Loading /> : null}
    </section>
  );
}
