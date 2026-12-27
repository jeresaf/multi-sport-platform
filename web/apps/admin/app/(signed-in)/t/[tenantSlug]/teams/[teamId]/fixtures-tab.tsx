"use client";

import { Button } from "@msp/ui/components/button";
import { useState } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { ViewerSection } from "@/components/viewer/facts";
import { humanizeCode } from "@/lib/codes";
import { todayIn, useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { fixtureName, formatWeekday, groupBy } from "../../competitions/[competitionId]/editions/fixture-data";
import type { Team } from "../teams-data";
import { changeWords, plannedTime, useTeamFixtures, type TeamFixture } from "./team-fixtures-data";

/**
 * Fixtures (S10 D23): the team's published fixtures in every competition, by day, from today on or all of them. Nothing is
 * changed here: that is the edition's Fixtures tab.
 */
export function FixturesTab({ team }: Readonly<{ team: Team }>) {
  const { timeZone, isLoading } = useTenantTimeZoneOnceRead();
  const [all, setAll] = useState(false);
  const fixtures = useTeamFixtures(team.id, all ? null : todayIn(timeZone), !isLoading);
  const items = fixtures.data?.pages.flatMap((page) => page.items) ?? [];

  return (
    <ViewerSection title={all ? "All fixtures" : "Fixtures from today"}>
      <Button variant="outline" className="w-fit" aria-pressed={all} onClick={() => setAll(!all)}>
        All fixtures
      </Button>
      {fixtures.isError ? <ProblemAlert error={fixtures.error} /> : null}
      {fixtures.isPending ? <Loading /> : null}
      {fixtures.data && items.length === 0 ? (
        <p className="text-muted-foreground">
          {all ? "The team has no published fixture yet." : "The team has no published fixture from today on."}
        </p>
      ) : null}
      {groupBy(items, (item) => item.localDate).map((day) => (
        <section key={day.key} className="grid gap-2">
          <h4 className="font-semibold">{formatWeekday(day.key)}</h4>
          <ul className="grid gap-2">
            {day.items.map((fixture) => (
              <TeamFixtureItem key={fixture.id} fixture={fixture} timeZone={timeZone} />
            ))}
          </ul>
        </section>
      ))}
      {fixtures.hasNextPage ? (
        <Button
          variant="outline"
          className="w-fit"
          disabled={fixtures.isFetchingNextPage}
          onClick={() => void fixtures.fetchNextPage()}
        >
          {fixtures.isFetchingNextPage ? "Loading…" : "Show more"}
        </Button>
      ) : null}
    </ViewerSection>
  );
}

function TeamFixtureItem({ fixture, timeZone }: Readonly<{ fixture: TeamFixture; timeZone: string }>) {
  const { competition, edition, venue, publicNote } = fixture;
  // No venue will be confirmed for a cancelled one.
  const place = venue ? `${venue.name}, ${venue.city}` : fixture.status === "CANCELLED" ? null : "Venue to be confirmed";
  const changed = changeWords(fixture, timeZone);
  return (
    <li className="grid min-w-0 gap-1 rounded-md border p-3">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <p className="min-w-0 break-words font-medium">{fixtureName(fixture)}</p>
        {fixture.status === "NOT_STARTED" ? null : <StatusBadge status={fixture.status} />}
      </div>
      <p className="break-words text-sm text-muted-foreground">
        {[plannedTime(fixture, timeZone), place].filter(Boolean).join(" · ")}
      </p>
      <p className="break-words text-sm text-muted-foreground">
        {`${competition.name} ${edition.label} · ${humanizeCode(fixture.roundCode)}`}
      </p>
      {changed ? <p className="text-sm">{changed}</p> : null}
      {publicNote ? <p className="break-words text-sm">Public note: {publicNote}</p> : null}
    </li>
  );
}
