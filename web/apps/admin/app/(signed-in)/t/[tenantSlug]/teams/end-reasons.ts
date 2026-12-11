// Why a player membership or a staff assignment ends (S08 D5, D10, Q68): one list for both, as the API's
// `MembershipEndReason`. Staff leave out "Loan returned" (`staffEndReasons`); a past record and a move leave out
// "Added in error" (`closingReasons`).
import type { components } from "@msp/api-client";

export type MembershipEndReason = NonNullable<components["schemas"]["MembershipEndReason"]>;

/** The end reasons in the order the End membership form offers them (D5, Q68). */
export const endReasons: readonly MembershipEndReason[] = [
  "RELEASED",
  "TRANSFERRED_OUT",
  "CONTRACT_EXPIRED",
  "RETIRED",
  "LOAN_RETURNED",
  "OTHER",
  "ADDED_IN_ERROR",
];

export const endReasonLabels: Readonly<Record<MembershipEndReason, string>> = {
  RELEASED: "Released",
  TRANSFERRED_OUT: "Transferred out",
  CONTRACT_EXPIRED: "Contract expired",
  RETIRED: "Retired",
  LOAN_RETURNED: "Loan returned",
  OTHER: "Other",
  ADDED_IN_ERROR: "Added in error",
};

/** The reasons a move or a past membership may give (a past membership and `endCurrent` can't be "added in error", Q68). */
export const closingReasons: readonly MembershipEndReason[] = endReasons.filter((reason) => reason !== "ADDED_IN_ERROR");

/** The end note's limit (the API's `EndNoteMaxLength`). */
export const endNoteMaxLength = 500;
