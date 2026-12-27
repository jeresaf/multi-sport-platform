import Link from "next/link";
import { dayHref } from "@/components/day-nav";
import { shortDay } from "@/lib/dates";
import type { FixtureDay } from "@/lib/fixtures";

/** A day without fixtures, with the nearest days that have some. */
export function NoFixtures({ day, today }: { day: Pick<FixtureDay, "previousDate" | "nextDate">; today: string }) {
  const nearest = [
    { words: "Next fixtures", date: day.nextDate },
    { words: "Last fixtures before", date: day.previousDate },
  ].filter((entry) => entry.date !== null);
  return (
    <div className="flex flex-col items-start gap-2 rounded-lg border border-border bg-surface p-6">
      <p className="font-medium">{nearest.length > 0 ? "No fixtures on this day." : "No fixtures have been published yet."}</p>
      {nearest.map(({ words, date }) => (
        <Link
          key={words}
          href={dayHref(date!, today)}
          className="inline-flex min-h-11 items-center font-medium text-primary underline underline-offset-4"
        >
          {words}: {shortDay(date!)}
        </Link>
      ))}
    </div>
  );
}
