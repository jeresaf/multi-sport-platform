// The words Add player and Edit put on a membership rule's refusal (S08 D6, D7): the membership in the way and the
// member wearing a number, named from the details the refusal carries. Every word is generic (AR-11).
import { isApiProblem } from "@/lib/api";
import { formatDay } from "@/lib/entitlements";
import { teamCategoryLabel } from "@/lib/team-category";
import { membershipRefusal, type CurrentMembership } from "../players-data";

export const conflictCode = "PLAYER_MEMBERSHIP_CONFLICT";
export const existsCode = "PLAYER_MEMBERSHIP_EXISTS";
export const numberTakenCode = "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN";
export const numberReviewCode = "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED";

/** The codes the forms answer in their own words, beside a field or as a choice: never repeated in the form's alert. */
export const answeredCodes: readonly string[] = [conflictCode, existsCode, numberTakenCode, numberReviewCode];

/** "Bukoto Comets FC Senior Men": the team's name and category, as two teams of one club are told apart. */
export function teamWithCategory(team: CurrentMembership["team"]): string {
  return `${team.name} ${teamCategoryLabel(team)}`;
}

/** "since 1 Mar 2025" or "from 1 Mar 2025 to 30 Jun 2026", and "on loan" when it is a loan. */
export function membershipSpan(membership: Pick<CurrentMembership, "startDate" | "endDate" | "isLoan">): string {
  const days = membership.endDate
    ? `from ${formatDay(membership.startDate)} to ${formatDay(membership.endDate)}`
    : `since ${formatDay(membership.startDate)}`;
  return membership.isLoan ? `${days}, on loan` : days;
}

/**
 * The shirt number field's message for a taken number (D7), or undefined for any other refusal: "John Ssekandi wears 9.
 * Choose another number." under `REFUSE`; under `WARN` the team rules allow it once the user says so.
 */
export function shirtNumberMessage(error: unknown, number: string): string | undefined {
  const { heldBy } = membershipRefusal(error);
  const holder = heldBy?.displayName ?? "Another member of the team";
  if (isApiProblem(error, numberTakenCode)) {
    return `${holder} wears ${number}. Choose another number, or none.`;
  }
  if (isApiProblem(error, numberReviewCode)) {
    return `${holder} wears ${number}. Your team rules allow two players to wear it: choose another number, or use it anyway.`;
  }
  return undefined;
}

/**
 * The membership in the way, in words (D6; Q66): in this team (`EXISTS`) or, unless the team rules allow several, in
 * another team of the sport with the same loan flag (`CONFLICT`). Undefined for any other refusal.
 */
export function clashMessage(error: unknown, person: string): string | undefined {
  const { current } = membershipRefusal(error);
  if (!current) {
    return undefined;
  }
  const team = teamWithCategory(current.team);
  const ended = current.endDate !== null;
  if (isApiProblem(error, existsCode)) {
    return `${person} ${ended ? "was" : "is already"} a member of ${team} on these days (${membershipSpan(current)}). Change the days, or end or correct that membership first.`;
  }
  if (isApiProblem(error, conflictCode)) {
    return `${person} ${ended ? "played" : "plays"} for ${team} on these days (${membershipSpan(current)}). Change the days, or end or correct that membership first.`;
  }
  return undefined;
}
