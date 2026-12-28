// The published fixtures the site shows (S10 D21, D24), and the words for them.
import { isProblemDetails, type ApiClient, type components } from "@msp/api-client";
import { humanizeCode, slotWords } from "@msp/ui/lib/words";
import { publicRequest, readFailure } from "./api";
import { competitionHref } from "./competitions";
import { clockTime, dayAndTime, shortDay } from "./dates";

type Schemas = components["schemas"];
export type Fixture = Schemas["PublicFixtureResponse"];
export type Side = Schemas["PublicFixtureSideResponse"];
export type Sport = Schemas["PublicSportResponse"];
export type FixtureDay = { date: string; previousDate: string | null; nextDate: string | null; fixtures: Fixture[] };

/** A day's fixtures (the organisation's today without `date`) with the nearest days that have any. Throws when the read fails. */
export async function fetchFixtureDay(client: ApiClient, host: string, date: string | null): Promise<FixtureDay> {
  const { data, error, response } = await client.GET("/api/public/v1/fixtures", {
    ...publicRequest(host),
    params: { query: date === null ? {} : { date } },
  });
  if (!data?.day) {
    throw readFailure("fixtures", response, error);
  }

  return { ...data.day, fixtures: data.items };
}

/** Whose fixtures a page shows. */
export type FixtureOwner = { editionId: string } | { teamId: string };
export type Schedule = {
  fixtures: Fixture[];
  /** `UPCOMING`: from today; `ALL`: asked for; `NONE_UPCOMING`: all of them, as none is coming. */
  shows: "UPCOMING" | "ALL" | "NONE_UPCOMING";
  /** Leads to the fixtures after these, or null. */
  nextCursor: string | null;
};

/** The most the API gives at once: a season's league fits. */
const scheduleLimit = 100;

/** An edition's or a team's fixtures from today, or all of them when asked, or when none is coming. */
export async function fetchSchedule(
  client: ApiClient,
  host: string,
  owner: FixtureOwner,
  { today, all, cursor }: { today: string; all: boolean; cursor: string | null },
): Promise<Schedule> {
  const read = async (query: { from?: string; cursor?: string }) => {
    const { data, error, response } = await client.GET("/api/public/v1/fixtures", {
      ...publicRequest(host),
      params: { query: { ...owner, ...query, limit: scheduleLimit } },
    });
    if (data) return { fixtures: data.items, nextCursor: data.page.nextCursor };
    // A cursor from the address may be anything: one the API doesn't know starts from the first.
    if (response.status === 400 && query.cursor !== undefined) return null;
    throw readFailure("fixtures", response, error);
  };
  const page = async (query: { from?: string }) => {
    const rest = cursor === null ? null : await read({ ...query, cursor });
    // Nothing after the cursor any more (a fixture moved since) doesn't mean there are none.
    return rest && rest.fixtures.length > 0 ? rest : (await read(query))!;
  };

  if (!all) {
    const upcoming = await page({ from: today });
    if (upcoming.fixtures.length > 0) return { ...upcoming, shows: "UPCOMING" };
  }
  return { ...(await page({})), shows: all ? "ALL" : "NONE_UPCOMING" };
}

/** The published sports by name. Without them the page still stands: a sport is then called by its code. */
export async function fetchSports(client: ApiClient, host: string): Promise<Sport[]> {
  try {
    const { data, error, response } = await client.GET("/api/public/v1/sports", publicRequest(host));
    if (data) {
      return data.items;
    }
    console.error(readFailure("sports", response, isProblemDetails(error) ? error : undefined).message);
  } catch (error) {
    console.error(`The sports lookup failed (no API response: ${error instanceof Error ? error.message : "unknown"}).`);
  }
  return [];
}

/** A round of an edition's stage with its fixtures of the day. */
export type RoundGroup = { key: string; competition: string; href: string; edition: string; round: string; fixtures: Fixture[] };
export type SportGroup = { variant: string; name: string; rounds: RoundGroup[] };

function groupBy<T>(items: readonly T[], keyOf: (item: T) => string): Map<string, T[]> {
  const groups = new Map<string, T[]>();
  for (const item of items) {
    const key = keyOf(item);
    groups.set(key, [...(groups.get(key) ?? []), item]);
  }
  return groups;
}

/** Fixtures by sport (in the sports' order), then competition and round (each where its first fixture stands). */
export function groupFixtures(fixtures: readonly Fixture[], sports: readonly Sport[]): SportGroup[] {
  const place = (variant: string) => {
    const index = sports.findIndex((sport) => sport.variant === variant);
    return index < 0 ? sports.length : index;
  };
  return [...groupBy(fixtures, (fixture) => fixture.competition.variant)]
    .sort(([one], [other]) => place(one) - place(other))
    .map(([variant, ofSport]) => ({
      variant,
      name: sportName(variant, sports),
      rounds: [...groupBy(ofSport, (fixture) => fixture.edition.id).values()].flatMap((ofEdition) => {
        const severalStages = new Set(ofEdition.map((fixture) => fixture.stageCode)).size > 1;
        return [...groupBy(ofEdition, (fixture) => `${fixture.edition.id}/${fixture.stageCode}/${fixture.roundCode}`)].map(
          ([key, ofRound]) => {
            const { competition, edition, stageCode, roundCode } = ofRound[0]!;
            return {
              key,
              competition: competition.name,
              edition: edition.label,
              href: competitionHref(competition.slug, edition.slug),
              round: roundWords(stageCode, roundCode, severalStages),
              fixtures: ofRound,
            };
          },
        );
      }),
    }));
}

/** Fixtures of one day and round of an edition, under a heading. */
export type DayGroup = { key: string; day: string; competition: string; edition: string; round: string; fixtures: Fixture[] };

/** Fixtures in the API's order, by day, then by competition and round (each where its first fixture stands). */
export function groupByDay(fixtures: readonly Fixture[]): DayGroup[] {
  const stages = new Map<string, Set<string>>();
  for (const { edition, stageCode } of fixtures) {
    stages.set(edition.id, (stages.get(edition.id) ?? new Set()).add(stageCode));
  }
  return [...groupBy(fixtures, (f) => `${f.localDate}/${f.edition.id}/${f.stageCode}/${f.roundCode}`)].map(([key, ofRound]) => {
    const { competition, edition, stageCode, roundCode, localDate } = ofRound[0]!;
    return {
      key,
      day: shortDay(localDate),
      competition: competition.name,
      edition: edition.label,
      round: roundWords(stageCode, roundCode, stages.get(edition.id)!.size > 1),
      fixtures: ofRound,
    };
  });
}

/** A round by its name, with its stage's when several are shown. */
const roundWords = (stageCode: string, roundCode: string, severalStages: boolean) =>
  severalStages ? `${humanizeCode(stageCode)}: ${humanizeCode(roundCode)}` : humanizeCode(roundCode);

export const sportName = (variant: string, sports: readonly Sport[]) =>
  sports.find((sport) => sport.variant === variant)?.name ?? humanizeCode(variant);

export function sideName(side: Side): string {
  return side.team?.name ?? slotWords(side.kind, side.sourcePairingCode) ?? "To be decided";
}

/** When a fixture starts, or was to start once it is off; the zone is named when it isn't the organisation's. */
export function startWords(fixture: Fixture, siteTimeZone: string): string | null {
  const instant = fixture.startsAt ?? fixture.previousStartsAt;
  if (instant === null) return null;
  const time = clockTime(instant, fixture.timeZone);
  return fixture.timeZone === siteTimeZone ? time : `${time} (${fixture.timeZone})`;
}

/** Whether the fixture won't be played when it was planned. */
export const isOff = (fixture: Pick<Fixture, "status">) => fixture.status === "POSTPONED" || fixture.status === "CANCELLED";

/** How a fixture's status is coloured, always beside its words (design-system.md). */
export type Tone = "live" | "info" | "warning" | "danger" | "neutral";

export function statusTone({ status, startingSoon }: Pick<Fixture, "status" | "startingSoon">): Tone {
  switch (status) {
    case "NOT_STARTED":
      return startingSoon ? "info" : "warning";
    case "LIVE":
      return "live";
    case "DELAYED":
    case "INTERRUPTED":
    case "SUSPENDED":
      return "warning";
    case "POSTPONED":
    case "CANCELLED":
    case "ABANDONED":
      return "danger";
    case "ENDED":
    case "CLOSED":
      return "neutral";
  }
}

/** Where a fixture stands, or what changed since it was published, in words; null for one still to come as announced. */
export function statusWords(fixture: Fixture): string | null {
  const previous = fixture.previousStartsAt === null ? null : dayAndTime(fixture.previousStartsAt, fixture.timeZone);
  switch (fixture.status) {
    case "POSTPONED":
      return previous ? `Postponed, was ${previous}` : "Postponed";
    case "CANCELLED":
      return "Cancelled";
    case "NOT_STARTED":
    case "DELAYED":
      return [
        ...(fixture.status === "DELAYED" ? ["Delayed"] : fixture.startingSoon ? ["Starting soon"] : []),
        ...(fixture.rescheduled ? [previous ? `Moved from ${previous}` : "Rescheduled"] : []),
      ].join(" · ") || null;
    // Its result's approval is the organisation's step, not the public's.
    case "CLOSED":
      return "Ended";
    case "LIVE":
    case "INTERRUPTED":
    case "SUSPENDED":
    case "ABANDONED":
    case "ENDED":
      return humanizeCode(fixture.status);
  }
}
