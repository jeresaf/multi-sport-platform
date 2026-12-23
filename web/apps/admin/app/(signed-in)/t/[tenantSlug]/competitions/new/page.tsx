"use client";

import Link from "next/link";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView } from "@/components/status-page";
import { UnavailableNote } from "@/components/unavailable-note";
import { BackLink } from "@/components/viewer/facts";
import { actionAccess } from "@/lib/action-access";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useFormats } from "../../formats/formats-data";
import { useRulesetTemplates } from "../../rules-templates/rules-templates-data";
import { useTenantSports } from "../../settings/sports/sports-settings-data";
import { useSportVariants } from "../../sports/sports-data";
import { newCompetitionActions } from "../competitions-data";
import { NewCompetitionWizard } from "./wizard";

/**
 * Competitions → New competition (S09 D21): the wizard, once the enabled sports, the formats and the ruleset
 * templates are read. With no sport enabled there is nothing to create yet.
 */
export default function NewCompetitionPage() {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const { allowed, reason } = actionAccess(newCompetitionActions, can, unavailable);
  const root = tenantPath(tenant.slug);
  const tenantSports = useTenantSports(allowed);
  const published = useSportVariants();
  const formats = useFormats();
  const templates = useRulesetTemplates();

  if (!allowed && !reason) {
    return <ForbiddenView />;
  }
  const sports = (tenantSports.data?.variants ?? [])
    .filter((variant) => variant.enabled)
    .map(({ variant, name }) => ({
      variant,
      name: published.data?.items.find((item) => item.variant === variant)?.name ?? name ?? humanizeCode(variant),
    }));
  const failed = [tenantSports, formats, templates].find((query) => query.isError);
  const waiting = tenantSports.isPending || formats.isPending || templates.isPending;

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <BackLink href={`${root}/competitions`}>Competitions</BackLink>
      <header className="grid gap-1">
        <h1 className="text-2xl font-semibold">New competition</h1>
        <p className="text-muted-foreground">
          A competition and its first edition: its sport, format and rules, and how teams enter. The logo is added on the
          competition&apos;s page; teams are entered on the edition&apos;s.
        </p>
      </header>
      {!allowed ? (
        <UnavailableNote id="new-competition-unavailable" reason={reason!} />
      ) : !can("tenant.sport.read") ? (
        <p className="text-muted-foreground">Creating a competition needs access to your enabled sports.</p>
      ) : failed ? (
        <ProblemAlert error={failed.error} />
      ) : waiting ? (
        <Loading />
      ) : sports.length === 0 ? (
        <p className="text-muted-foreground">
          No sport is enabled for your organisation yet. A competition is for a sport: enable one in{" "}
          <Link href={`${root}/settings/sports`} className="text-primary underline-offset-4 hover:underline">
            Settings → Enabled sports
          </Link>
          .
        </p>
      ) : (
        <NewCompetitionWizard
          choices={{ sports, formats: formats.data?.items ?? [], templates: templates.data?.items ?? [] }}
        />
      )}
    </section>
  );
}
