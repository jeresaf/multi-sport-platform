import { teamCategoryLabel } from "@msp/ui/lib/team-category";
import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { cache } from "react";
import { FixtureSchedule, scheduleParams } from "@/components/fixture-schedule";
import { TeamHeader } from "@/components/team-header";
import { apiClient } from "@/lib/api";
import { getCurrentSite, getSiteHost } from "@/lib/current-site";
import { dayIn } from "@/lib/dates";
import { fetchSchedule, fetchSports, sportName } from "@/lib/fixtures";
import { fetchTeam, teamHref } from "@/lib/teams";

type Search = { show?: string | string[]; cursor?: string | string[] };
type Props = { params: Promise<{ slug: string }>; searchParams: Promise<Search> };

/** One read for the page and its metadata. */
const getTeam = cache(async (slug: string) => fetchTeam(apiClient(), await getSiteHost(), slug));

export async function generateMetadata({ params }: Props): Promise<Metadata> {
  if ((await getCurrentSite()).kind !== "found") {
    return {};
  }

  const team = await getTeam((await params).slug);
  // With its category: a club's teams can share a name.
  return team ? { title: `${team.name}, ${teamCategoryLabel(team)}` } : { title: "Page not found", robots: { index: false } };
}

/** A team with its fixtures in every competition; its squad and results come once they exist (AR-30). */
export default async function TeamPage({ params, searchParams }: Props) {
  const site = await getCurrentSite();
  if (site.kind !== "found") {
    // The layout shows why there is no site.
    return null;
  }

  const team = await getTeam((await params).slug);
  if (!team) {
    notFound();
  }

  const { timeZone } = site.site;
  const host = await getSiteHost();
  const [sports, schedule] = await Promise.all([
    fetchSports(apiClient(), host),
    fetchSchedule(
      apiClient(),
      host,
      { teamId: team.id },
      { today: dayIn(timeZone, new Date()), ...scheduleParams(await searchParams) },
    ),
  ]);
  return (
    <main className="mx-auto flex w-full max-w-6xl flex-1 flex-col gap-6 px-4 py-6 desktop:px-6 desktop:py-8">
      <TeamHeader team={team} sport={sportName(team.variant, sports)} />
      <FixtureSchedule schedule={schedule} timeZone={timeZone} path={teamHref(team.slug)} nameCompetition />
    </main>
  );
}
