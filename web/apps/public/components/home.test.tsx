import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { fixture, team } from "@/lib/fixtures.samples";
import { DayNav } from "./day-nav";
import { FixtureCard } from "./fixture-list";
import { NoFixtures } from "./no-fixtures";

const card = (change = {}) => renderToStaticMarkup(<FixtureCard fixture={fixture(change)} timeZone="Africa/Kampala" />);
const textOf = (html: string) => html.replace(/<[^>]+>/g, " ").replace(/\s+/g, " ").trim();
const linksOf = (html: string) => [...html.matchAll(/href="([^"]+)"/g)].map((match) => match[1]);

describe("FixtureCard", () => {
  it("shows when, who and where", () => {
    const html = card();
    expect(textOf(html)).toBe("15:00 Bukoto Comets FC v N Ntinda Swifts FC Seeta Hill Sports Field, Mukono");
    expect(html).toContain('<time dateTime="2027-02-06T12:00:00Z"');
    expect(html).toContain('src="/api/public/v1/assets/b1/thumbnail" alt=""');
  });

  it("links each team that has a page", () => {
    expect(linksOf(card({ home: team("Bukoto Comets FC"), away: { ...team("Ntinda Swifts FC"), team: { ...team("Ntinda Swifts FC").team!, slug: null } } }))).toEqual([
      "/teams/a-team",
    ]);
  });

  it("strikes the time of a postponed or cancelled one, and says why in words", () => {
    const postponed = card({
      status: "POSTPONED",
      startsAt: null,
      previousStartsAt: "2027-02-06T12:00:00Z",
      publicNote: "Ground waterlogged.",
    });
    expect(postponed).toMatch(/<s [^>]*>15:00<\/s>/);
    expect(textOf(postponed)).toContain("Postponed, was Sat 6 Feb, 15:00");
    expect(textOf(postponed)).toContain("Ground waterlogged.");
    expect(card({ status: "CANCELLED" })).toMatch(/<s [^>]*>15:00<\/s>/);
  });

  it("keeps the time of a moved one", () => {
    const moved = card({ rescheduled: true, previousStartsAt: "2027-02-05T12:00:00Z" });
    expect(moved).not.toContain("<s ");
    expect(textOf(moved)).toContain("15:00 Moved from Fri 5 Feb, 15:00");
  });

  it("keeps the time of one that has started, even abandoned, and says so in words", () => {
    for (const [status, words] of [["LIVE", "Live"], ["ABANDONED", "Abandoned"], ["CLOSED", "Ended"]]) {
      const html = card({ status });
      expect(html).not.toContain("<s ");
      expect(textOf(html)).toContain(`15:00 ${words} Bukoto`);
    }
  });

  it("says what isn't known yet", () => {
    const html = card({ venue: null, startsAt: null, away: { ...team(""), kind: "WINNER_OF", team: null, sourcePairingCode: "SEMI_FINALS_1" } });
    expect(textOf(html)).toContain("Time to be confirmed");
    expect(textOf(html)).toContain("Winner of Semi finals, pairing 1");
    expect(textOf(html)).toContain("Venue to be confirmed");
  });
});

describe("DayNav", () => {
  it("leads to the days around this one and to any day with a plain form; today is the home page itself", () => {
    const html = renderToStaticMarkup(<DayNav day="2027-02-07" today="2027-02-06" />);
    expect(linksOf(html)).toEqual(["/", "/?date=2027-02-08", "/"]);
    expect(html).toMatch(/<form [^>]*action="\/".*<input type="date"[^>]*name="date" value="2027-02-07".*<button [^>]*>Show/);
    expect(textOf(renderToStaticMarkup(<DayNav day="2027-02-06" today="2027-02-06" />))).not.toContain("Today");
  });
});

describe("NoFixtures", () => {
  it("points to the nearest days with fixtures, or says there are none at all", () => {
    const html = renderToStaticMarkup(<NoFixtures day={{ previousDate: "2027-01-30", nextDate: "2027-02-13" }} today="2027-02-06" />);
    expect(linksOf(html)).toEqual(["/?date=2027-02-13", "/?date=2027-01-30"]);
    expect(textOf(html)).toBe("No fixtures on this day. Next fixtures: Sat 13 Feb 2027 Last fixtures before: Sat 30 Jan 2027");
    expect(textOf(renderToStaticMarkup(<NoFixtures day={{ previousDate: null, nextDate: null }} today="2027-02-06" />))).toBe(
      "No fixtures have been published yet.",
    );
  });
});
