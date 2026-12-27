import Link from "next/link";
import { FixtureCards } from "@/components/fixture-list";
import { groupByDay, type Schedule } from "@/lib/fixtures";

const linkClass = "inline-flex min-h-11 items-center font-medium text-primary underline underline-offset-4";

/** What an address of a schedule asks for: everything, and from where on. */
export function scheduleParams({ show, cursor }: { show?: string | string[]; cursor?: string | string[] }) {
  return { all: show === "all", cursor: typeof cursor === "string" && cursor !== "" ? cursor : null };
}

/**
 * An edition's or a team's fixtures by day: from today with a link to all, or all of them. `path` is the page's address,
 * `query` what it keeps (the edition chosen).
 */
export function FixtureSchedule({
  schedule: { fixtures, shows, nextCursor },
  timeZone,
  path,
  query = {},
  nameCompetition = false,
}: {
  schedule: Schedule;
  timeZone: string;
  path: string;
  query?: Record<string, string>;
  /** On a team's page, where fixtures are of several competitions. */
  nameCompetition?: boolean;
}) {
  const href = (more: Record<string, string>) => {
    const search = new URLSearchParams({ ...query, ...more }).toString();
    return search === "" ? path : `${path}?${search}`;
  };
  return (
    <section aria-labelledby="fixtures" className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-x-6">
        <h2 id="fixtures" className="text-xl font-semibold">
          {shows === "ALL" ? "All fixtures" : "Fixtures"}
        </h2>
        {shows === "UPCOMING" ? (
          <Link href={href({ show: "all" })} className={linkClass}>
            All fixtures
          </Link>
        ) : shows === "ALL" ? (
          <Link href={href({})} className={linkClass}>
            Fixtures from today
          </Link>
        ) : null}
      </div>
      {fixtures.length === 0 ? (
        <p>No fixtures have been published yet.</p>
      ) : shows === "NONE_UPCOMING" ? (
        <p className="text-text-muted">No fixtures are coming up. These are the earlier ones.</p>
      ) : null}
      {groupByDay(fixtures).map((group) => (
        <section
          key={group.key}
          aria-label={[group.day, ...(nameCompetition ? [group.competition, group.edition] : []), group.round].join(", ")}
          className="flex flex-col gap-2"
        >
          <h3 className="font-medium wrap-anywhere">
            {group.day}{" "}
            <span className="font-normal text-text-muted">
              {nameCompetition ? `· ${group.competition} · ${group.edition} ` : ""}· {group.round}
            </span>
          </h3>
          <FixtureCards fixtures={group.fixtures} timeZone={timeZone} />
        </section>
      ))}
      {nextCursor === null ? null : (
        <Link href={href({ ...(shows === "UPCOMING" ? {} : { show: "all" }), cursor: nextCursor })} className={linkClass}>
          Later fixtures
        </Link>
      )}
    </section>
  );
}
