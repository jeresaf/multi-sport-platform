"use client";

import { Tabs, TabsContent, TabsList, TabsTrigger } from "@msp/ui/components/tabs";
import { useParams, usePathname, useRouter, useSearchParams } from "next/navigation";
import type { ReactNode } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { RecordLogo } from "@/components/registry/record-logo";
import { StatusBadge } from "@/components/status-badge";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { BackLink } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useSportVariants } from "../../sports/sports-data";
import { useCompetition, type Competition } from "../competitions-data";
import { CompetitionActions, competitionStatusId } from "./competition-actions";
import { EditionsTab } from "./editions-tab";
import { HistoryTab } from "./history-tab";
import { CompetitionLogoControl } from "./logo-control";
import { OverviewTab } from "./overview-tab";

const competitionTabs = [
  { value: "overview", label: "Overview", content: OverviewTab },
  { value: "editions", label: "Editions", content: EditionsTab },
  { value: "history", label: "History", content: HistoryTab },
] as const satisfies ReadonlyArray<{
  value: string;
  label: string;
  content: (props: { competition: Competition }) => ReactNode;
}>;

type CompetitionTab = (typeof competitionTabs)[number]["value"];

/**
 * Competitions → a competition (S09 D21): the header (logo, name, status, sport and governing organisation), then the
 * tabs Overview, Editions and History, the tab in the address (`?tab=`). The back link to Competitions is for whoever
 * may open the directory (a competition manager reaches the page from My competitions, T6e). Under the header, the
 * status moves and the logo control (T6a2), for whoever holds their actions here; Edit details comes with T6b.
 */
export default function CompetitionPage() {
  const { competitionId } = useParams<{ competitionId: string }>();
  const searchParams = useSearchParams();
  const pathname = usePathname();
  const router = useRouter();
  const { tenant, can, canTenantWide } = useTenantWorkspace();
  const competition = useCompetition(competitionId);
  const sports = useSportVariants();

  if (!can("competition.read")) {
    return <ForbiddenView />;
  }
  if (isApiProblem(competition.error, "COMPETITION_NOT_FOUND")) {
    return <NotFoundView />;
  }

  const back = canTenantWide("competition.read") ? (
    <BackLink href={`${tenantPath(tenant.slug)}/competitions`}>Competitions</BackLink>
  ) : null;
  if (!competition.data) {
    return (
      <section className="grid gap-4">
        {back}
        {competition.isError ? <ProblemAlert error={competition.error} /> : <Loading />}
      </section>
    );
  }

  const data = competition.data;
  const sport =
    sports.data?.items.find((variant) => variant.variant === data.variant)?.name ?? humanizeCode(data.variant);
  const tab: CompetitionTab = competitionTabs.find((item) => item.value === searchParams.get("tab"))?.value ?? "overview";
  const changeTab = (value: string) => {
    const next = new URLSearchParams(searchParams.toString());
    next.set("tab", value);
    router.replace(`${pathname}?${next.toString()}`, { scroll: false });
  };

  return (
    // `minmax(0, 1fr)`: grid tracks would otherwise grow to the tab list's or a table's width and widen the page on a phone.
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <header className="grid gap-3">
        {back}
        <div className="flex min-w-0 items-center gap-4">
          <RecordLogo name={data.name} url={data.logo?.mediumUrl} />
          <div className="grid min-w-0 gap-2">
            <h1 className="text-2xl font-semibold break-words">{data.name}</h1>
            <div className="flex flex-wrap items-center gap-2">
              <span
                id={competitionStatusId}
                tabIndex={-1}
                className="rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring"
              >
                <StatusBadge status={data.status} />
              </span>
              <span className="text-muted-foreground">
                {[sport, data.governingOrganisation?.displayName].filter(Boolean).join(" · ")}
              </span>
            </div>
          </div>
        </div>
        <CompetitionActions competition={data} />
        <CompetitionLogoControl competition={data} />
      </header>

      <Tabs value={tab} onValueChange={changeTab} className="min-w-0">
        <TabsList aria-label="Competition">
          {competitionTabs.map(({ value, label }) => (
            <TabsTrigger key={value} value={value}>
              {label}
            </TabsTrigger>
          ))}
        </TabsList>
        {competitionTabs.map(({ value, label, content: Content }) => (
          <TabsContent key={value} value={value} className="grid grid-cols-[minmax(0,1fr)] gap-6">
            <h2 className="sr-only">{label}</h2>
            <Content competition={data} />
          </TabsContent>
        ))}
      </Tabs>
    </section>
  );
}
