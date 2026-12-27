import Link from "next/link";
import { buttonVariants } from "@msp/ui/components/button";
import { addDays, shortDay } from "@/lib/dates";

/** The address of a day on the home page: today's is the home page itself. */
export const dayHref = (day: string, today: string) => (day === today ? "/" : `/?date=${day}`);

/**
 * The day before and after, today, and any day by a plain form, so it all works without JavaScript. Crawlers are asked not
 * to follow the days one by one: they never end.
 */
export function DayNav({ day, today }: { day: string; today: string }) {
  const link = buttonVariants({ variant: "outline", className: "border-border" });
  return (
    <nav aria-label="Choose a day" className="flex flex-col gap-3 tablet:flex-row tablet:items-end tablet:justify-between">
      <div className="flex flex-wrap gap-2">
        <Link href={dayHref(addDays(day, -1), today)} rel="nofollow" className={link}>
          <span aria-hidden="true">←</span>
          <span className="sr-only">Previous day, </span>
          {shortDay(addDays(day, -1))}
        </Link>
        <Link href={dayHref(addDays(day, 1), today)} rel="nofollow" className={link}>
          <span className="sr-only">Next day, </span>
          {shortDay(addDays(day, 1))}
          <span aria-hidden="true">→</span>
        </Link>
        {day === today ? null : (
          <Link href="/" className={link}>
            Today
          </Link>
        )}
      </div>
      <form action="/" className="flex items-end gap-2">
        <label className="flex flex-col gap-1 text-sm font-medium">
          Another day
          {/* Keyed: the browser keeps what was typed when only the default changes. */}
          <input
            key={day}
            type="date"
            name="date"
            defaultValue={day}
            required
            className="h-11 rounded-md border border-border bg-surface px-3 text-base font-normal focus-visible:outline-2 focus-visible:outline-focus"
          />
        </label>
        <button className={link}>Show</button>
      </form>
    </nav>
  );
}
