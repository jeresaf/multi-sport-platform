import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import type { Schedule } from "@/lib/fixtures";
import { fixture } from "@/lib/fixtures.samples";
import type { Team } from "@/lib/teams";
import { EditionSwitcher } from "./edition-switcher";
import { FixtureSchedule, scheduleParams } from "./fixture-schedule";
import { TeamHeader } from "./team-header";

const textOf = (html: string) => html.replace(/<[^>]+>/g, " ").replace(/\s+/g, " ").trim();
const linkTo = (html: string, words: string) =>
  [...html.matchAll(/<a [^>]*href="([^"]+)"[^>]*>([^<]*)<\/a>/g)].find((match) => match[2] === words)?.[1]?.replaceAll("&amp;", "&");

describe("FixtureSchedule", () => {
  const render = (schedule: Partial<Schedule>, nameCompetition = false) =>
    renderToStaticMarkup(
      <FixtureSchedule
        schedule={{ fixtures: [fixture()], shows: "UPCOMING", nextCursor: null, ...schedule }}
        timeZone="Africa/Kampala"
        path="/competitions/metro-league"
        query={{ edition: "2027" }}
        nameCompetition={nameCompetition}
      />,
    );

  it("leads from the coming fixtures to all and back, keeping the edition", () => {
    expect(linkTo(render({}), "All fixtures")).toBe("/competitions/metro-league?edition=2027&show=all");
    const all = render({ shows: "ALL", nextCursor: "c2" });
    expect(linkTo(all, "Fixtures from today")).toBe("/competitions/metro-league?edition=2027");
    expect(linkTo(all, "Later fixtures")).toBe("/competitions/metro-league?edition=2027&show=all&cursor=c2");
    expect(linkTo(render({ nextCursor: "c2" }), "Later fixtures")).toBe("/competitions/metro-league?edition=2027&cursor=c2");
  });

  it("says when none is coming, and when there are none", () => {
    expect(textOf(render({ shows: "NONE_UPCOMING" }))).toContain("No fixtures are coming up. These are the earlier ones.");
    expect(textOf(render({ shows: "NONE_UPCOMING", fixtures: [] }))).toBe("Fixtures No fixtures have been published yet.");
  });

  it("names the competition on a team's page only", () => {
    expect(textOf(render({}))).toContain("Sat 6 Feb 2027 · Round 2 15:00");
    expect(textOf(render({}, true))).toContain("Sat 6 Feb 2027 · Metro League · 2027 · Round 2 15:00");
  });

  it("reads what an address asks for", () => {
    expect(scheduleParams({ show: "all", cursor: "c2" })).toEqual({ all: true, cursor: "c2" });
    expect(scheduleParams({ show: ["all"], cursor: "" })).toEqual({ all: false, cursor: null });
  });
});

describe("EditionSwitcher", () => {
  it("is a plain form that says which editions were cancelled", () => {
    const [y2028, y2027] = (["2028", "2027"] as const).map((label) => ({
      id: label,
      label,
      slug: label,
      startDate: `${label}-02-01`,
      endDate: `${label}-11-30`,
      status: label === "2028" ? ("CANCELLED" as const) : ("IN_PROGRESS" as const),
    }));
    const html = renderToStaticMarkup(<EditionSwitcher path="/competitions/metro-league" editions={[y2028!, y2027!]} chosen={y2027!} />);
    expect(html).toMatch(/<form [^>]*action="\/competitions\/metro-league"/);
    expect(html).toContain('<option value="2028">2028 (cancelled)</option><option value="2027" selected="">2027</option>');
  });
});

describe("TeamHeader", () => {
  const team: Team = {
    id: "t1",
    variant: "FOOTBALL_11",
    genderCategory: "WOMEN",
    ageGroup: "SENIOR",
    level: "FIRST",
    name: "Bukoto Comets FC",
    shortName: "Comets",
    nameSince: "2020-01-01",
    slug: "bukoto-comets-fc",
    code: null,
    motto: null,
    primaryColour: null,
    secondaryColour: null,
    tertiaryColour: null,
    foundedYear: null,
    organisation: { id: "o1", displayName: "Bukoto Comets SC", slug: "bukoto-comets-sc" },
    homeVenue: { id: "v1", name: "Seeta Hill Sports Field", slug: "seeta-hill-sports-field" },
    status: "ACTIVE",
    logo: null,
    badge: null,
    formerNames: [{ id: "n1", name: "Bukoto United FC", shortName: null, code: null, validFrom: "2015-01-01", validTo: "2019-12-31" }],
  };

  it("says who the team is, and leaves out what isn't known", () => {
    expect(textOf(renderToStaticMarkup(<TeamHeader team={team} sport="Football" />))).toBe(
      "B Bukoto Comets FC Senior Women · Football Organisation Bukoto Comets SC Home venue Seeta Hill Sports Field Short name Comets Formerly Bukoto United FC",
    );
    const bare = { ...team, organisation: null, homeVenue: null, shortName: null, formerNames: [], status: "DISBANDED" as const };
    expect(textOf(renderToStaticMarkup(<TeamHeader team={bare} sport="Football" />))).toBe(
      "B Bukoto Comets FC Senior Women · Football Disbanded",
    );
  });
});
