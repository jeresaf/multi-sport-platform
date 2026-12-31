"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useParams } from "next/navigation";
import { useState } from "react";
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
import { useFormats } from "../../../../../formats/formats-data";
import { useRulesetTemplates } from "../../../../../rules-templates/rules-templates-data";
import { useSportVariants } from "../../../../../sports/sports-data";
import { editionsClosedNote, useCompetition } from "../../../../competitions-data";
import { NewCompetitionWizard } from "../../../../new/wizard";
import { editEditionAction, editionEditable, editionQueryKey, useEdition, type Edition } from "../../edition-data";
import { takesAmendment } from "../../rules-data";

/**
 * A competition → an edition → Edit edition (S09 D5, D6, D21): the New competition wizard with the edition's answers.
 * While its rules are a draft, everything changes (Basics, Format, Rules, Entry); once frozen, only its label, days and
 * registration days (an amendment, on the Rules tab, changes the rules), and how teams enter is fixed. **Save changes**
 * replaces the edition from the version the page opened on (`If-Match`); a conflict reads it again and starts over. Any
 * status but cancelled, on a competition that isn't archived. Under the competition's layout, so a competition manager
 * has it.
 */
export default function EditEditionPage() {
  const { competitionId, editionId } = useParams<{ competitionId: string; editionId: string }>();
  const { tenant, can, unavailable } = useTenantWorkspace();
  const queryClient = useQueryClient();
  const competition = useCompetition(competitionId, true);
  const edition = useEdition(competitionId, editionId);
  const sports = useSportVariants();
  const formats = useFormats();
  const templates = useRulesetTemplates();
  // The wizard starts once the edition has been read since the page opened (a cached one may be older than its
  // version) and never resets what is being typed; only Reload, after a conflict, starts it over.
  const [opened, setOpened] = useState<Edition | null>(null);
  const [reloading, setReloading] = useState(false);
  const [round, setRound] = useState(0);
  if (!opened && !reloading && edition.isFetchedAfterMount && edition.isSuccess && !edition.isFetching) {
    setOpened(edition.data);
  }
  const reload = async () => {
    setOpened(null);
    setReloading(true);
    try {
      await queryClient.refetchQueries({ queryKey: editionQueryKey(tenant.tenantId, competitionId, editionId), exact: true });
    } finally {
      setReloading(false);
      setRound((value) => value + 1);
    }
  };

  if (!can("edition.read")) {
    return <ForbiddenView />;
  }
  if (isApiProblem(edition.error, "EDITION_NOT_FOUND") || isApiProblem(competition.error, "COMPETITION_NOT_FOUND")) {
    return <NotFoundView />;
  }
  const refusal = can(editEditionAction) ? null : unavailable(editEditionAction);
  if (!can(editEditionAction) && refusal === null) {
    return <ForbiddenView />;
  }

  const editionHref = `${tenantPath(tenant.slug)}/competitions/${competitionId}/editions/${editionId}`;
  const back = <BackLink href={editionHref}>{edition.data?.label ?? "Back"}</BackLink>;
  const reads = [edition, competition, formats, templates];
  const failed = reloading ? null : unread(reads);
  // Once started, the edition as the page opened on it: one read since is another version, which the save reports.
  const data = opened ?? edition.data;
  const owner = competition.data;
  const closed =
    data && owner && refusal === null
      ? editionEditable(data)
        ? editionsClosedNote(owner)
        : "A cancelled edition doesn't change."
      : null;
  const sport = owner
    ? {
        variant: owner.variant,
        name: sports.data?.items.find((item) => item.variant === owner.variant)?.name ?? humanizeCode(owner.variant),
      }
    : null;

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      {back}
      <header className="grid gap-1">
        {owner ? <p className="text-sm text-muted-foreground break-words">{owner.name}</p> : null}
        <h1 className="text-2xl font-semibold">Edit edition</h1>
        <p className="text-muted-foreground">
          {data && data.rules.currentVersion !== null
            ? `Its label, ${data.entryMode === "REGISTRATION" ? "days and registration days" : "and days"}. The rules are frozen as version ${data.rules.currentVersion}: ${takesAmendment(data) ? "amend them on the Rules tab" : "they can be amended once the edition starts"}.`
            : "Its days, format and rules, and how teams enter: everything can change while the edition is a draft."}
        </p>
      </header>
      <RefreshAlert reads={reloading ? [] : reads} />
      {refusal !== null ? (
        <UnavailableNote id="edit-edition-unavailable" reason={refusal} />
      ) : failed ? (
        <ProblemAlert error={failed.error} />
      ) : !opened || !data || !owner || !sport || formats.isPending || templates.isPending ? (
        <Loading />
      ) : closed ? (
        <p className="text-muted-foreground">{closed}</p>
      ) : (
        <NewCompetitionWizard
          key={round}
          competition={owner}
          edition={data}
          choices={{ sports: [sport], formats: formats.data?.items ?? [], templates: templates.data?.items ?? [] }}
          onReload={() => void reload()}
        />
      )}
    </section>
  );
}
