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
import { teamCategoryLabel } from "@msp/ui/lib/team-category";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { fixtureReadAction } from "../../competitions/[competitionId]/editions/fixture-data";
import { useSportVariants } from "../../sports/sports-data";
import { playerMembershipActions } from "../players-data";
import { staffAssignmentActions } from "../staff-data";
import { useTeam, type Team } from "../teams-data";
import { CompetitionsTab } from "./competitions-tab";
import { FixturesTab } from "./fixtures-tab";
import { HistoryTab } from "./history-tab";
import { TeamImageControls } from "./image-controls";
import { NamesTab } from "./names-tab";
import { OverviewTab } from "./overview-tab";
import { PlayersTab } from "./players-tab";
import { StaffTab } from "./staff-tab";
import { TeamActions, teamStatusId } from "./team-actions";

// A tab with an action is shown to its holders.
const teamTabs = [
  { value: "overview", label: "Overview", content: OverviewTab },
  { value: "players", label: "Players", content: PlayersTab, action: playerMembershipActions.read },
  { value: "staff", label: "Staff", content: StaffTab, action: staffAssignmentActions.read },
  { value: "competitions", label: "Competitions & Rosters", content: CompetitionsTab, action: "registration.read" },
  { value: "fixtures", label: "Fixtures", content: FixturesTab, action: fixtureReadAction },
  { value: "history", label: "History", content: HistoryTab },
  { value: "names", label: "Names & IDs", content: NamesTab },
] as const satisfies ReadonlyArray<{
  value: string;
  label: string;
  content: (props: { team: Team }) => ReactNode;
  action?: string;
}>;

type TeamTab = (typeof teamTabs)[number]["value"];

/**
 * Registry → Teams → a team (S07 D23): the header (logo or initials, name, status, category and sport, the status
 * moves, the logo and badge controls), then the tabs Overview (category, organisation, home venue, colours, code,
 * motto, the badge), Players (S08 D20: current and past players), Staff (current and past staff), Competitions &
 * Rosters (S09 D21: open editions with Register, the team's registrations with their rosters), Fixtures (S10 D23: its published ones), History (status
 * and former names) and Names & IDs (aliases, external identifiers). The tab is in the address (`?tab=`); a tab the
 * user can't read isn't shown. The capabilities are the team's (its layout's), so a team manager sees what their role
 * there allows (S08 D20).
 */
export default function TeamPage() {
  const { teamId } = useParams<{ teamId: string }>();
  const searchParams = useSearchParams();
  const pathname = usePathname();
  const router = useRouter();
  const { tenant, can, canTenantWide } = useTenantWorkspace();
  const team = useTeam(teamId);
  const sports = useSportVariants();

  if (!can("team.read")) {
    return <ForbiddenView />;
  }
  if (isApiProblem(team.error, "TEAM_NOT_FOUND")) {
    return <NotFoundView />;
  }

  // A team manager opens their team from My teams: the directory isn't theirs to open.
  const back = canTenantWide("team.read") ? (
    <BackLink href={`${tenantPath(tenant.slug)}/teams`}>Teams</BackLink>
  ) : null;
  if (!team.data) {
    return (
      <section className="grid gap-4">
        {back}
        {team.isError ? <ProblemAlert error={team.error} /> : <Loading />}
      </section>
    );
  }

  const data = team.data;
  const sport = sports.data?.items.find((item) => item.variant === data.variant)?.name ?? humanizeCode(data.variant);
  const tabs = teamTabs.filter((item) => !("action" in item) || can(item.action));
  const tab: TeamTab = tabs.find((item) => item.value === searchParams.get("tab"))?.value ?? "overview";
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
                id={teamStatusId}
                tabIndex={-1}
                className="rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring"
              >
                <StatusBadge status={data.status} />
              </span>
              <span className="text-muted-foreground">{`${teamCategoryLabel(data)} · ${sport}`}</span>
            </div>
          </div>
        </div>
        <TeamActions team={data} />
        <TeamImageControls team={data} />
      </header>

      <Tabs value={tab} onValueChange={changeTab} className="min-w-0">
        <TabsList aria-label="Team">
          {tabs.map(({ value, label }) => (
            <TabsTrigger key={value} value={value}>
              {label}
            </TabsTrigger>
          ))}
        </TabsList>
        {tabs.map(({ value, label, content: Content }) => (
          <TabsContent key={value} value={value} className="grid grid-cols-[minmax(0,1fr)] gap-6">
            <h2 className="sr-only">{label}</h2>
            <Content team={data} />
          </TabsContent>
        ))}
      </Tabs>
    </section>
  );
}
