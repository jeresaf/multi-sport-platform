// Days as the API writes them (`2027-02-06`) and instants, in words. Always with a time zone: never the server's own.

const locale = "en-GB";

/** en-GB puts a comma after the weekday in some ICU versions and not in others. */
const withoutCommas = (text: string) => text.replaceAll(",", "");

/** The day an address asks for (`?date=`), or null when it isn't a day. */
export function parseDay(value: unknown): string | null {
  if (typeof value !== "string" || !/^[12]\d{3}-\d{2}-\d{2}$/.test(value)) return null;
  const date = new Date(`${value}T00:00:00Z`);
  // JavaScript reads 30 February as 2 March.
  return !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === value ? value : null;
}

export function addDays(day: string, days: number): string {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

/** The day it is in a time zone. */
export function dayIn(timeZone: string, now: Date): string {
  // en-CA writes dates as YYYY-MM-DD.
  return new Intl.DateTimeFormat("en-CA", { year: "numeric", month: "2-digit", day: "2-digit", timeZone }).format(now);
}

/** "Saturday 6 February 2027". */
export function longDay(day: string): string {
  return withoutCommas(new Intl.DateTimeFormat(locale, { dateStyle: "full", timeZone: "UTC" }).format(new Date(`${day}T00:00:00Z`)));
}

/** "Sat 6 Feb 2027". */
export function shortDay(day: string): string {
  return withoutCommas(
    new Intl.DateTimeFormat(locale, { weekday: "short", day: "numeric", month: "short", year: "numeric", timeZone: "UTC" }).format(
      new Date(`${day}T00:00:00Z`),
    ),
  );
}

/** "Today", "Tomorrow" or "Yesterday", else null. */
export function relativeDay(day: string, today: string): string | null {
  if (day === today) return "Today";
  if (day === addDays(today, 1)) return "Tomorrow";
  return day === addDays(today, -1) ? "Yesterday" : null;
}

/** An instant by the clocks of a time zone: "15:00". */
export function clockTime(instant: string, timeZone: string): string {
  return new Intl.DateTimeFormat(locale, { hour: "2-digit", minute: "2-digit", hourCycle: "h23", timeZone }).format(new Date(instant));
}

/** An instant as a day and time in a time zone: "Sat 6 Feb, 15:00". */
export function dayAndTime(instant: string, timeZone: string): string {
  const day = new Intl.DateTimeFormat(locale, { weekday: "short", day: "numeric", month: "short", timeZone }).format(new Date(instant));
  return `${withoutCommas(day)}, ${clockTime(instant, timeZone)}`;
}
