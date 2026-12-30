import Link from "next/link";
import type { ReactNode } from "react";
import { groupFixtures, isOff, sideName, startWords, statusTone, statusWords, type Fixture, type Side, type Sport, type Tone } from "@/lib/fixtures";
import { teamHref } from "@/lib/teams";

/** Fixtures under their sport, competition and round. */
export function FixtureList({ fixtures, sports, timeZone }: { fixtures: readonly Fixture[]; sports: readonly Sport[]; timeZone: string }) {
  return groupFixtures(fixtures, sports).map((sport) => (
    <section key={sport.variant} aria-labelledby={`sport-${sport.variant}`} className="flex flex-col gap-4">
      <h2 id={`sport-${sport.variant}`} className="text-xl font-semibold">
        {sport.name}
      </h2>
      {sport.rounds.map((round) => (
        <section key={round.key} aria-label={`${round.competition}, ${round.edition}, ${round.round}`} className="flex flex-col gap-2">
          <h3 className="font-medium wrap-anywhere">
            <Link href={round.href} className="inline-flex min-h-11 items-center underline-offset-4 hover:underline">
              {round.competition}
            </Link>{" "}
            <span className="font-normal text-text-muted">
              · {round.edition} · {round.round}
            </span>
          </h3>
          <FixtureCards fixtures={round.fixtures} timeZone={timeZone} />
        </section>
      ))}
    </section>
  ));
}

export function FixtureCards({ fixtures, timeZone }: { fixtures: readonly Fixture[]; timeZone: string }) {
  return (
    <ul className="grid gap-2 desktop:grid-cols-2">
      {fixtures.map((fixture) => (
        <li key={fixture.id} className="flex">
          <FixtureCard fixture={fixture} timeZone={timeZone} />
        </li>
      ))}
    </ul>
  );
}

/** One fixture: when, who, where, and in words what changed since it was announced. */
export function FixtureCard({ fixture, timeZone }: { fixture: Fixture; timeZone: string }) {
  const start = startWords(fixture, timeZone);
  const status = statusWords(fixture);
  const off = isOff(fixture);
  // Nothing will be confirmed for a cancelled one.
  const toCome = fixture.status !== "CANCELLED";
  return (
    <article className="flex w-full flex-col gap-3 rounded-lg border border-border bg-surface p-4">
      <div className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 text-sm">
        {start === null ? (
          toCome ? <span className="text-text-muted">Time to be confirmed</span> : null
        ) : off ? (
          // The status says so in words: a line through the time isn't read aloud.
          <s className="text-text-muted">{start}</s>
        ) : (
          <time dateTime={fixture.startsAt ?? undefined} className="text-base font-semibold">
            {start}
          </time>
        )}
        {status ? <Status tone={statusTone(fixture)}>{status}</Status> : null}
      </div>
      <p className="flex flex-col">
        <SideLine side={fixture.home} />
        <span className="sr-only"> v </span>
        <SideLine side={fixture.away} />
      </p>
      {fixture.venue || toCome ? (
        <p className="text-sm text-text-muted">
          {fixture.venue ? `${fixture.venue.name}, ${fixture.venue.city}` : "Venue to be confirmed"}
        </p>
      ) : null}
      {fixture.publicNote ? <p className="border-t border-border pt-3 text-sm wrap-anywhere">{fixture.publicNote}</p> : null}
    </article>
  );
}

const tones: Record<Tone, string> = {
  live: "text-live",
  info: "text-info",
  warning: "text-warning",
  danger: "text-danger",
  neutral: "text-text-muted",
};

function Status({ tone, children }: { tone: Tone; children: ReactNode }) {
  return <span className={`font-medium ${tones[tone]}`}>{children}</span>;
}

function SideLine({ side }: { side: Side }) {
  const name = sideName(side);
  return (
    <span className="flex min-h-11 items-center gap-3">
      {side.team?.badge ? (
        // The API's own small WebP on the site's address: next/image would only resize it again.
        // eslint-disable-next-line @next/next/no-img-element
        <img src={side.team.badge.thumbnailUrl} alt="" width={28} height={28} loading="lazy" className="size-7 shrink-0 object-contain" />
      ) : (
        <span aria-hidden="true" className="flex size-7 shrink-0 items-center justify-center rounded-full bg-surface-muted text-xs text-text-muted">
          {side.team ? name.charAt(0) : "?"}
        </span>
      )}
      {side.team?.slug ? (
        <Link
          href={teamHref(side.team.slug)}
          className="flex min-h-11 min-w-0 items-center font-medium wrap-anywhere underline-offset-4 hover:underline"
        >
          {name}
        </Link>
      ) : (
        <span className={`min-w-0 wrap-anywhere ${side.team ? "font-medium" : "text-text-muted"}`}>{name}</span>
      )}
    </span>
  );
}
