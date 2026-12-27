import type { Metadata } from "next";
import Link from "next/link";
import { RecordImage } from "@/components/record-image";
import { apiClient } from "@/lib/api";
import { competitionHref, fetchCompetitions } from "@/lib/competitions";
import { getCurrentSite, getSiteHost } from "@/lib/current-site";
import { fetchSports, sportName } from "@/lib/fixtures";

type Props = { searchParams: Promise<{ cursor?: string | string[] }> };

export async function generateMetadata(): Promise<Metadata> {
  return (await getCurrentSite()).kind === "found" ? { title: "Competitions" } : {};
}

/** Every competition with a public edition, by name. */
export default async function CompetitionsPage({ searchParams }: Props) {
  const { cursor } = await searchParams;
  if ((await getCurrentSite()).kind !== "found") {
    // The layout shows why there is no site.
    return null;
  }

  const host = await getSiteHost();
  const [{ competitions, nextCursor }, sports] = await Promise.all([
    fetchCompetitions(apiClient(), host, typeof cursor === "string" && cursor !== "" ? cursor : null),
    fetchSports(apiClient(), host),
  ]);
  return (
    <main className="mx-auto flex w-full max-w-6xl flex-1 flex-col gap-6 px-4 py-6 desktop:px-6 desktop:py-8">
      <h1 className="text-2xl font-semibold tablet:text-3xl">Competitions</h1>
      {competitions.length === 0 ? <p>No competitions have been published yet.</p> : null}
      <ul className="grid gap-2 tablet:grid-cols-2 desktop:grid-cols-3">
        {competitions.map((competition) => (
          <li key={competition.id} className="flex">
            <Link
              href={competitionHref(competition.slug)}
              className="group flex w-full items-center gap-3 rounded-lg border border-border bg-surface p-4"
            >
              <RecordImage name={competition.name} url={competition.logo?.thumbnailUrl ?? null} size="small" />
              <span className="flex min-w-0 flex-col">
                <span className="font-medium wrap-anywhere underline-offset-4 group-hover:underline">{competition.name}</span>
                <span className="text-sm text-text-muted">{sportName(competition.variant, sports)}</span>
              </span>
            </Link>
          </li>
        ))}
      </ul>
      {nextCursor === null ? null : (
        <Link
          href={`/competitions?cursor=${encodeURIComponent(nextCursor)}`}
          className="inline-flex min-h-11 items-center font-medium text-primary underline underline-offset-4"
        >
          More competitions
        </Link>
      )}
    </main>
  );
}
