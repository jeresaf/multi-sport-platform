// A published fixture's history in words, and which cancelled fixtures take a replacement (S10 D7, D13, D14, T6b2).
import { describe, expect, it } from "vitest";
import { fixture, schedule } from "@/test/fixtures";
import { fixtureHistory, moveWords, replaceable, type FixtureDetail } from "./fixture-changes";

const at = (day: string) => `2027-02-${day}T09:00:00Z`;
const by = { actorKind: "USER" as const, actorId: "0199a3f0-0000-7000-8000-000000000001" };
const detail: FixtureDetail = {
  ...fixture({ publication: "PUBLISHED", status: "CANCELLED", schedule: null }),
  scheduleVersions: [
    { ...by, version: 2, schedule: schedule("2027-02-20", "16:00", "Africa/Kigali"), venue: null, reason: "The pitch dried", publicNote: "New day", occurredAt: at("09") },
    { ...by, version: 1, schedule: schedule("2027-02-06", "15:00"), venue: fixture().venue, reason: null, publicNote: null, occurredAt: at("01") },
  ],
  statusChanges: [
    { ...by, from: "NOT_STARTED", to: "CANCELLED", reason: "The visitors withdrew", publicNote: null, occurredAt: at("15") },
    { ...by, from: "POSTPONED", to: "NOT_STARTED", reason: "The pitch dried", publicNote: "New day", occurredAt: at("09") },
    { ...by, from: "NOT_STARTED", to: "POSTPONED", reason: "Waterlogged pitch", publicNote: null, occurredAt: at("05") },
  ],
};

it("tells a fixture's history newest first, a postponed one's return once", () => {
  expect(fixtureHistory(detail, "Africa/Kampala").map(({ what, reason, publicNote }) => [what, reason, publicNote])).toEqual([
    ["Cancelled", "The visitors withdrew", null],
    ["Rescheduled to Sat, 20 Feb 2027, 16:00 (Africa/Kigali), venue to be confirmed", "The pitch dried", "New day"],
    ["Postponed", "Waterlogged pitch", null],
    ["Published for Sat, 6 Feb 2027, 15:00, at Bukoto Community Stadium", null, null],
  ]);
});

it("tells of a start, which has no reason", () => {
  const started = { ...by, from: "NOT_STARTED" as const, to: "LIVE" as const, reason: null, publicNote: null, occurredAt: at("20") };
  const [entry] = fixtureHistory({ ...detail, statusChanges: [started] }, "Africa/Kampala");
  expect([entry?.what, entry?.reason]).toEqual(["Started", null]);
});

it.each([
  ["NOT_STARTED", "DELAYED", "Delayed"],
  ["DELAYED", "LIVE", "Started"],
  ["LIVE", "INTERRUPTED", "Interrupted"],
  ["INTERRUPTED", "SUSPENDED", "Suspended"],
  ["SUSPENDED", "LIVE", "Resumed"],
  ["INTERRUPTED", "LIVE", "Resumed"],
  ["LIVE", "ABANDONED", "Abandoned"],
  ["LIVE", "ENDED", "Ended"],
  ["ENDED", "LIVE", "Reopened"],
  ["ENDED", "CLOSED", "Closed"],
  ["CLOSED", "ENDED", "Result reopened"],
] as const)("says what %s to %s was", (from, to, words) => expect(moveWords(from, to)).toBe(words));

describe("replaceable", () => {
  const cancelled = fixture({ publication: "PUBLISHED", status: "CANCELLED" });
  const second = { ...cancelled, id: "0199a3f0-0000-7000-8000-000000000c41" };

  it.each([
    ["the last of a pairing's cancelled fixtures", [cancelled, second], [second.id]],
    ["none while its replacement is a draft", [cancelled, fixture({ id: second.id })], []],
    ["none of an extra fixture", [{ ...cancelled, pairingId: null }], []],
    ["none of an earlier draw", [{ ...cancelled, structureChanged: true }], []],
  ])("takes %s", (_, round, ids) => expect([...replaceable(round)]).toEqual(ids));
});
