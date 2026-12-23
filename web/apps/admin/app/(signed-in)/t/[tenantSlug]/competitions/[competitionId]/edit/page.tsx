"use client";

import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { useForm } from "react-hook-form";
import { ConflictAlert } from "@/components/conflict-alert";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { Facts, BackLink } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { isConcurrencyConflict } from "@/lib/concurrency";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useSportVariants } from "../../../sports/sports-data";
import { CompetitionFields } from "../../competition-fields";
import {
  competitionDetailFields,
  competitionDetailsSchema,
  fromCompetition,
  toUpdateCompetition,
  type CompetitionDetails,
} from "../../competition-form";
import {
  competitionQueryKey,
  editClosedNote,
  editCompetitionAction,
  nameHolder,
  useCompetition,
  useUpdateCompetition,
  type Competition,
} from "../../competitions-data";

/**
 * Competitions → a competition → Edit details (S09 D2, D21): its name, short name, governing organisation and
 * description, the fields of New competition's Basics, in any status but archived (`COMPETITION_ARCHIVED`: unarchive
 * first). The sport and the slug are shown, not edited: neither changes. The `PUT` replaces the details from the
 * version the page opened on (`If-Match`); a name another competition of the sport has is refused, naming it. Under the
 * competition's layout, so a competition manager has it.
 */
export default function EditCompetitionPage() {
  const { competitionId } = useParams<{ competitionId: string }>();
  const { tenant, can, unavailable } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const competition = useCompetition(competitionId, true);
  // The form starts once the competition has been read since the page opened (a cached one may be older than its
  // version) and never resets what is being typed; only Reload starts it over (as the team's Edit details).
  const [started, setStarted] = useState(false);
  const [reloading, setReloading] = useState(false);
  if (!started && !reloading && competition.isFetchedAfterMount && competition.isSuccess && !competition.isFetching) {
    setStarted(true);
  }
  const reload = async () => {
    setStarted(false);
    setReloading(true);
    try {
      await queryClient.refetchQueries({ queryKey: competitionQueryKey(tenant.tenantId, competitionId) });
    } finally {
      setReloading(false);
    }
  };

  if (!can("competition.read")) {
    return <ForbiddenView />;
  }
  if (isApiProblem(competition.error, "COMPETITION_NOT_FOUND")) {
    return <NotFoundView />;
  }
  const competitionHref = `${tenantPath(tenant.slug)}/competitions/${competitionId}`;
  const back = <BackLink href={competitionHref}>{competition.data?.name ?? "Back"}</BackLink>;
  const refusal = can(editCompetitionAction) ? null : unavailable(editCompetitionAction);
  if (!can(editCompetitionAction) && refusal === null) {
    return <ForbiddenView />;
  }
  if (!started || !competition.data) {
    const error = reloading ? null : competition.error;
    return (
      <section className="grid gap-4">
        {back}
        {error ? <ProblemAlert error={error} /> : <Loading />}
      </section>
    );
  }
  const data = competition.data;
  const closed = refusal === null ? editClosedNote(data) : null;
  if (refusal !== null || closed !== null) {
    return (
      <section className="grid gap-4">
        {back}
        <h1 className="text-2xl font-semibold">Edit details</h1>
        {refusal !== null ? (
          <UnavailableNote id="edit-competition-unavailable" reason={refusal} />
        ) : (
          <p className="text-muted-foreground">{closed}</p>
        )}
      </section>
    );
  }
  return <EditDetails competition={data} competitionHref={competitionHref} onReload={() => void reload()} />;
}

function EditDetails({
  competition,
  competitionHref,
  onReload,
}: Readonly<{ competition: Competition; competitionHref: string; onReload: () => void }>) {
  const { tenant, canTenantWide } = useTenantWorkspace();
  const router = useRouter();
  const sports = useSportVariants();
  // The competition as the page opened on it: the change's basis.
  const [opened] = useState(() => ({ id: competition.id, version: competition.version }));
  const save = useUpdateCompetition(opened);
  const form = useForm<CompetitionDetails>({
    resolver: zodResolver(competitionDetailsSchema),
    defaultValues: fromCompetition(competition),
    mode: "onTouched",
  });
  const sport =
    sports.data?.items.find((item) => item.variant === competition.variant)?.name ?? humanizeCode(competition.variant);
  const holder = nameHolder(save.error);

  const submit = form.handleSubmit((values) =>
    save.mutate(toUpdateCompetition(values), {
      onSuccess: () => router.push(competitionHref),
      onError: (error) => applyFieldErrors(error, competitionDetailFields, form.setError),
    }),
  );

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <BackLink href={competitionHref}>{competition.name}</BackLink>
      <header className="grid gap-1">
        <p className="text-sm text-muted-foreground break-words">{competition.name}</p>
        <h1 className="text-2xl font-semibold">Edit details</h1>
        <p className="text-muted-foreground">
          The status, the logo and the editions are changed on the competition&apos;s page.
        </p>
      </header>
      <form className="grid gap-5" noValidate onSubmit={(event) => void submit(event)}>
        {isConcurrencyConflict(save.error) ? (
          <ConflictAlert onReload={onReload} />
        ) : holder ? (
          <div className="grid gap-2">
            <ProblemAlert error={save.error} />
            <p>
              Held by{" "}
              {canTenantWide("competition.read") ? (
                <Link className="underline" href={`${tenantPath(tenant.slug)}/competitions/${holder.id}`}>
                  {holder.name}
                </Link>
              ) : (
                holder.name
              )}
              . Choose another name, or rename or archive {holder.name} first.
            </p>
          </div>
        ) : save.isError && needsAlert(save.error, competitionDetailFields) ? (
          <ProblemAlert error={save.error} />
        ) : null}
        <Facts
          items={[
            ["Sport", sport],
            ["Slug", competition.slug],
          ]}
        />
        <p className="text-sm text-muted-foreground">Neither the sport nor the slug changes.</p>
        <CompetitionFields form={form} />
        <div className="flex flex-wrap gap-3">
          <Button type="submit" disabled={save.isPending}>
            {save.isPending ? "Saving…" : "Save"}
          </Button>
          <Button asChild variant="outline">
            <Link href={competitionHref}>Cancel</Link>
          </Button>
        </div>
      </form>
    </section>
  );
}
