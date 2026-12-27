import type { Metadata } from "next";
import { headers } from "next/headers";
import { cache } from "react";
import { DayNav } from "@/components/day-nav";
import { FixtureList } from "@/components/fixture-list";
import { NoFixtures } from "@/components/no-fixtures";
import { apiClient, requestHost } from "@/lib/api";
import { getCurrentSite } from "@/lib/current-site";
import { dayIn, longDay, parseDay, relativeDay, shortDay } from "@/lib/dates";
import { fetchFixtureDay, fetchSports } from "@/lib/fixtures";
import { hostName } from "@/lib/site";

type Props = { searchParams: Promise<{ date?: string | string[] }> };

const siteHost = async () => hostName(requestHost(await headers())) ?? "";

/** One read for the page and its metadata. */
const getFixtureDay = cache(async (date: string | null) => fetchFixtureDay(apiClient(), await siteHost(), date));

export async function generateMetadata({ searchParams }: Props): Promise<Metadata> {
  const date = parseDay((await searchParams).date);
  const site = await getCurrentSite();
  if (date === null || site.kind !== "found") {
    return {};
  }

  const { fixtures } = await getFixtureDay(date);
  return {
    title: `Fixtures, ${shortDay(date)} · ${site.site.displayName}`,
    // There is a page for every day there is: search engines need only those with something on them.
    ...(fixtures.length === 0 ? { robots: { index: false } } : {}),
  };
}

/** The home page: one day's fixtures. A `date` that isn't a day shows today, as no date does. */
export default async function HomePage({ searchParams }: Props) {
  const date = parseDay((await searchParams).date);
  const site = await getCurrentSite();
  if (site.kind !== "found") {
    // The layout shows why there is no site.
    return null;
  }

  const { timeZone } = site.site;
  const [day, sports] = await Promise.all([getFixtureDay(date), siteHost().then((host) => fetchSports(apiClient(), host))]);
  const today = dayIn(timeZone, new Date());
  const relative = relativeDay(day.date, today);
  return (
    <main className="mx-auto flex w-full max-w-6xl flex-1 flex-col gap-6 px-4 py-6 desktop:px-6 desktop:py-8">
      <h1 className="text-2xl font-semibold tablet:text-3xl">
        {relative ? `${relative}, ` : ""}
        {longDay(day.date)}
      </h1>
      <DayNav day={day.date} today={today} />
      {day.fixtures.length === 0 ? (
        <NoFixtures day={day} today={today} />
      ) : (
        <FixtureList fixtures={day.fixtures} sports={sports} timeZone={timeZone} />
      )}
    </main>
  );
}
