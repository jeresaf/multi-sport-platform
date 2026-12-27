// A team's published fixtures (S10 D19, D23), the team's door: in every competition, by day, as its team manager reads them.
import type { components } from "@msp/api-client";
import { useInfiniteQuery } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { formatDateTime } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { startTime } from "../../competitions/[competitionId]/editions/fixture-data";

export type TeamFixture = components["schemas"]["TeamFixtureResponse"];

/** The team's fixtures from a day on, or all of them. */
export function useTeamFixtures(teamId: string, from: string | null, enabled: boolean) {
  const { tenant, client } = useTenantWorkspace();
  return useInfiniteQuery({
    queryKey: ["team-fixtures", tenant.tenantId, teamId, from],
    queryFn: ({ pageParam }) =>
      call(
        client.GET("/api/admin/v1/teams/{teamId}/fixtures", {
          params: { path: { teamId }, query: { from: from ?? undefined, cursor: pageParam ?? undefined } },
        }),
      ),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => (last.page.hasMore ? last.page.nextCursor : undefined),
    enabled,
  });
}

/** When it starts and should be over, by its own clocks: "15:00 to about 16:55", its zone named when it isn't the organisation's. */
export function plannedTime({ schedule }: Pick<TeamFixture, "schedule">, tenantTimeZone: string): string {
  if (!schedule) return "No date";
  const end = new Intl.DateTimeFormat("en-GB", { timeStyle: "short", timeZone: schedule.timeZone }).format(
    new Date(schedule.plannedEndAt),
  );
  return `${startTime(schedule, tenantTimeZone)} to about ${end}`;
}

/** What changed since it was published: "Was to start on 6 Feb 2027, 15:00.", "Moved from …". Null when nothing did. */
export function changeWords(
  { schedule, rescheduled, previousStartsAt, timeZone }: Pick<TeamFixture, "schedule" | "rescheduled" | "previousStartsAt" | "timeZone">,
  tenantTimeZone: string,
): string | null {
  const zone = timeZone === tenantTimeZone ? "" : ` (${timeZone})`;
  const previous = previousStartsAt ? `${formatDateTime(previousStartsAt, timeZone)}${zone}` : null;
  if (!schedule) return previous && `Was to start on ${previous}.`;
  if (!rescheduled) return null;
  return previous ? `Moved from ${previous}.` : "Rescheduled.";
}
