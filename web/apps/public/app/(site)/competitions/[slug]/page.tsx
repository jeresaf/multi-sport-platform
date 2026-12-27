import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { cache } from "react";
import { EditionSwitcher } from "@/components/edition-switcher";
import { FixtureSchedule, scheduleParams } from "@/components/fixture-schedule";
import { RecordImage } from "@/components/record-image";
import { apiClient } from "@/lib/api";
import { competitionHref, fetchCompetition, openingEdition, type Edition } from "@/lib/competitions";
import { getCurrentSite, getSiteHost } from "@/lib/current-site";
import { dayIn, shortDay } from "@/lib/dates";
import { fetchSchedule, fetchSports, sportName } from "@/lib/fixtures";

type Search = { edition?: string | string[]; show?: string | string[]; cursor?: string | string[] };
type Props = { params: Promise<{ slug: string }>; searchParams: Promise<Search> };

/** One read for the page and its metadata. */
const getCompetition = cache(async (slug: string) => fetchCompetition(apiClient(), await getSiteHost(), slug));

const daysOf = ({ startDate, endDate }: Edition) =>
  startDate === endDate ? shortDay(startDate) : `${shortDay(startDate)} to ${shortDay(endDate)}`;

export async function generateMetadata({ params, searchParams }: Props): Promise<Metadata> {
  if ((await getCurrentSite()).kind !== "found") {
    return {};
  }

  const competition = await getCompetition((await params).slug);
  const { edition: asked } = await searchParams;
  const edition = competition?.editions.find((one) => one.slug === asked);
  if (!competition || (asked !== undefined && !edition)) {
    return { title: "Page not found", robots: { index: false } };
  }
  return { title: edition ? `${competition.name} ${edition.label}` : competition.name };
}

/** A competition's edition with its fixtures; results, table and teams come once they exist (AR-30). */
export default async function CompetitionPage({ params, searchParams }: Props) {
  const site = await getCurrentSite();
  if (site.kind !== "found") {
    // The layout shows why there is no site.
    return null;
  }

  const search = await searchParams;
  const competition = await getCompetition((await params).slug);
  const asked = competition?.editions.find((edition) => edition.slug === search.edition);
  if (!competition || (search.edition !== undefined && !asked)) {
    notFound();
  }

  const { timeZone } = site.site;
  const today = dayIn(timeZone, new Date());
  const edition = asked ?? openingEdition(competition.editions, today);
  const host = await getSiteHost();
  const [sports, schedule] = await Promise.all([
    fetchSports(apiClient(), host),
    edition ? fetchSchedule(apiClient(), host, { editionId: edition.id }, { today, ...scheduleParams(search) }) : null,
  ]);
  const path = competitionHref(competition.slug);
  return (
    <main className="mx-auto flex w-full max-w-6xl flex-1 flex-col gap-6 px-4 py-6 desktop:px-6 desktop:py-8">
      <div className="flex items-center gap-4">
        <RecordImage name={competition.name} url={competition.logo?.mediumUrl ?? null} size="large" />
        <div className="flex min-w-0 flex-col gap-1">
          <h1 className="text-2xl font-semibold wrap-anywhere tablet:text-3xl">{competition.name}</h1>
          <p className="text-text-muted">{sportName(competition.variant, sports)}</p>
        </div>
      </div>
      <div className="flex flex-col gap-3 tablet:flex-row tablet:items-end tablet:justify-between">
        {edition ? (
          <p className="wrap-anywhere">
            <span className="font-medium">{edition.label}</span>{" "}
            <span className="text-text-muted">· {daysOf(edition)}</span>
            {edition.status === "CANCELLED" ? <span className="font-medium text-danger"> · Cancelled</span> : null}
          </p>
        ) : (
          <p>Every edition was cancelled. Choose one to see its fixtures.</p>
        )}
        {competition.editions.length > 1 || !edition ? (
          <EditionSwitcher path={path} editions={competition.editions} chosen={edition} />
        ) : null}
      </div>
      {edition && schedule ? (
        <FixtureSchedule schedule={schedule} timeZone={timeZone} path={path} query={asked ? { edition: asked.slug } : {}} />
      ) : null}
    </main>
  );
}
