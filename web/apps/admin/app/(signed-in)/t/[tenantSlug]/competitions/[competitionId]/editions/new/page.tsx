"use client";

import { useParams } from "next/navigation";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { RefreshAlert, unread } from "@/components/refresh-alert";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { BackLink } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useFormats } from "../../../../formats/formats-data";
import { useRulesetTemplates } from "../../../../rules-templates/rules-templates-data";
import { useSportVariants } from "../../../../sports/sports-data";
import { newEditionAction, newEditionClosedNote, useCompetition } from "../../../competitions-data";
import { NewCompetitionWizard } from "../../../new/wizard";

/**
 * A competition → New edition (S09 D21): the New competition wizard at Basics with this competition chosen, so only the
 * edition is asked and its sport is fixed; Create adds the edition and opens its dashboard. Under the
 * competition's layout, so a competition manager, who holds `edition.create` at this competition, has it. Only an
 * active competition takes a new edition.
 */
export default function NewEditionPage() {
  const { competitionId } = useParams<{ competitionId: string }>();
  const { tenant, can, unavailable } = useTenantWorkspace();
  // Read again on arrival: a competition no longer active closes the wizard when the read answers (a cached one shows it
  // meanwhile); Create is refused with COMPETITION_UNAVAILABLE in any case.
  const competition = useCompetition(competitionId, true);
  const sports = useSportVariants();
  const formats = useFormats();
  const templates = useRulesetTemplates();

  if (!can("competition.read")) {
    return <ForbiddenView />;
  }
  if (isApiProblem(competition.error, "COMPETITION_NOT_FOUND")) {
    return <NotFoundView />;
  }
  const refusal = can(newEditionAction) ? null : unavailable(newEditionAction);
  if (!can(newEditionAction) && refusal === null) {
    return <ForbiddenView />;
  }

  const competitionHref = `${tenantPath(tenant.slug)}/competitions/${competitionId}`;
  const data = competition.data;
  const closed = data && refusal === null ? newEditionClosedNote(data) : null;
  const reads = [competition, formats, templates];
  const failed = unread(reads);
  const waiting = competition.isPending || formats.isPending || templates.isPending;
  const sport = data
    ? {
        variant: data.variant,
        name: sports.data?.items.find((item) => item.variant === data.variant)?.name ?? humanizeCode(data.variant),
      }
    : null;

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <BackLink href={`${competitionHref}?tab=editions`}>{data?.name ?? "Back"}</BackLink>
      <header className="grid gap-1">
        {data ? <p className="text-sm text-muted-foreground break-words">{data.name}</p> : null}
        <h1 className="text-2xl font-semibold">New edition</h1>
        <p className="text-muted-foreground">
          An edition of the competition: its days, format and rules, and how teams enter. Teams are entered on the
          edition&apos;s page.
        </p>
      </header>
      <RefreshAlert reads={reads} />
      {refusal !== null ? (
        <UnavailableNote id="new-edition-unavailable" reason={refusal} />
      ) : failed ? (
        <ProblemAlert error={failed.error} />
      ) : waiting || !data || !sport ? (
        <Loading />
      ) : closed ? (
        <p className="text-muted-foreground">{closed}</p>
      ) : (
        <NewCompetitionWizard
          competition={data}
          choices={{ sports: [sport], formats: formats.data?.items ?? [], templates: templates.data?.items ?? [] }}
        />
      )}
    </section>
  );
}
