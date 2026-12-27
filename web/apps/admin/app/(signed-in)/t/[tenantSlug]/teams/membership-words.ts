// Words for a team and the days of a membership or assignment, shared by the team's pages, the person's Teams &
// history, Add player and Add staff, My teams and Members & roles (#161 R1). Every word is generic (AR-11).
import { formatDay } from "@/lib/entitlements";
import { teamCategoryLabel, type AgeGroup, type GenderCategory, type TeamLevel } from "@msp/ui/lib/team-category";

/** "Bukoto Comets FC Senior Men": the team's name and category, as two teams of one club are told apart. */
export function teamWithCategory(
  team: Readonly<{ name: string; genderCategory: GenderCategory; ageGroup: AgeGroup; level: TeamLevel }>,
): string {
  return `${team.name} ${teamCategoryLabel(team)}`;
}

/** "since 1 Mar 2025" or "from 1 Mar 2025 to 30 Jun 2026", and "on loan" when it is a loan. */
export function membershipSpan(
  membership: Readonly<{ startDate: string; endDate?: string | null; isLoan: boolean }>,
): string {
  const days = membership.endDate
    ? `from ${formatDay(membership.startDate)} to ${formatDay(membership.endDate)}`
    : `since ${formatDay(membership.startDate)}`;
  return membership.isLoan ? `${days}, on loan` : days;
}

/** "1 Mar 2025 to 30 Jun 2026", or "Since 1 Mar 2025" for an open membership or assignment. */
export function recordDays(record: Readonly<{ startDate: string; endDate?: string | null }>): string {
  return record.endDate
    ? `${formatDay(record.startDate)} to ${formatDay(record.endDate)}`
    : `Since ${formatDay(record.startDate)}`;
}
