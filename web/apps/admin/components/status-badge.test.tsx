import type { components } from "@msp/api-client";
import { render, screen } from "@testing-library/react";
import { expect, it } from "vitest";
import { StatusBadge } from "./status-badge";

// A new status fails the type check until it has its words here (S11 D23).
const fixtureStatuses: Record<components["schemas"]["ContestStatus"], string> = {
  NOT_STARTED: "Not started",
  DELAYED: "Delayed",
  POSTPONED: "Postponed",
  CANCELLED: "Cancelled",
  LIVE: "Live",
  INTERRUPTED: "Interrupted",
  SUSPENDED: "Suspended",
  ABANDONED: "Abandoned",
  ENDED: "Ended",
  CLOSED: "Closed",
};

it.each(Object.entries(fixtureStatuses))("shows a fixture that is %s in words beside an icon", (status, words) => {
  const { container } = render(<StatusBadge status={status} />);
  screen.getByText(words);
  const icon = container.querySelector("svg[aria-hidden='true']");
  expect(icon).not.toBeNull();
  // The fallback icon means nobody chose one. A fixture not started shows its publication instead.
  if (status !== "NOT_STARTED") expect(icon?.classList.contains("lucide-circle-dashed")).toBe(false);
});
