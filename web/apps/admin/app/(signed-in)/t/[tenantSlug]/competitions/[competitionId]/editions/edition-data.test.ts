// The edition's status moves and next-actions checklist (S09 D4, D21): the moves each status and entry mode allow, and
// each checklist step's state and facts from the edition's counts.
import { describe, expect, it } from "vitest";
import { editionDetail } from "@/test/competitions";
import { editionChecklist, editionMovesFrom, moveDescription, type ChecklistStep } from "./edition-data";

const step = (steps: ChecklistStep[], key: ChecklistStep["key"]) => steps.find((item) => item.key === key);

describe("edition moves", () => {
  it.each([
    ["DRAFT", "REGISTRATION", ["open", "cancel"]],
    ["DRAFT", "DIRECT", ["start", "cancel"]],
    ["REGISTRATION_OPEN", "REGISTRATION", ["close", "cancel"]],
    ["REGISTRATION_CLOSED", "REGISTRATION", ["start", "cancel"]],
    ["IN_PROGRESS", "DIRECT", ["cancel"]],
    ["CANCELLED", "REGISTRATION", []],
  ] as const)("from %s with %s entry: %j", (status, entryMode, expected) => {
    expect(editionMovesFrom({ status, entryMode })).toEqual(expected);
  });
});

describe("move words", () => {
  const draftRules = { ...editionDetail().rules, currentVersion: null };
  it.each([
    ["open", "REGISTRATION"],
    ["start", "DIRECT"],
  ] as const)("say a draft's rules freeze on %s only while they aren't frozen yet", (move, entryMode) => {
    const draft = editionDetail({ status: "DRAFT", entryMode, rules: draftRules });
    expect(moveDescription(draft, move)).toMatch(/Its rules are frozen as version 1/);
    // Publishing the structure froze them already (D6): nothing is said about them.
    const frozen = editionDetail({ status: "DRAFT", entryMode, rules: { ...draftRules, currentVersion: 2 } });
    expect(moveDescription(frozen, move)).not.toMatch(/rules/);
  });

  it("say nothing of the rules once the edition left its draft", () => {
    expect(moveDescription(editionDetail({ status: "REGISTRATION_CLOSED" }), "start")).not.toMatch(/rules/);
    expect(moveDescription(editionDetail({ status: "DRAFT", rules: draftRules }), "cancel")).toMatch(
      /Its rules are frozen as they are/,
    );
  });
});

describe("edition checklist", () => {
  it("lists the steps S09 builds, in order, for an edition taking registrations", () => {
    const steps = editionChecklist(editionDetail());
    expect(steps.map((item) => [item.label, item.done, item.facts])).toEqual([
      ["Open registration", true, "Open: close it before starting"],
      ["Approve entrants", false, "6 approved, 2 waiting"],
      ["Rosters approved", false, "0 of 6 approved"],
      ["Run the draw and publish", false, "Not drawn"],
      ["Start", false, "Not started: close registration first"],
    ]);
  });

  it("starts a direct-entry edition with entering teams, done at two", () => {
    const none = editionDetail({
      entryMode: "DIRECT",
      status: "DRAFT",
      registrations: { approved: 1, submitted: 0, waitlisted: 0 },
    });
    expect(step(editionChecklist(none), "entry")).toEqual({
      key: "entry",
      label: "Enter teams",
      done: false,
      facts: "1 team entered",
    });
    const two = { ...none, registrations: { approved: 2, submitted: 0, waitlisted: 0 } };
    expect(step(editionChecklist(two), "entry")?.done).toBe(true);
    expect(step(editionChecklist(two), "approve")?.done).toBe(true);
    expect(step(editionChecklist(two), "registration")).toBeUndefined();
  });

  it("says a draft hasn't opened registration yet", () => {
    const draft = editionDetail({ status: "DRAFT" });
    expect(step(editionChecklist(draft), "registration")).toMatchObject({ done: false, facts: "Not open yet" });
  });

  it("counts the rosters approved or locked against those still to approve", () => {
    const edition = editionDetail({ rosters: { draft: 1, submitted: 1, approved: 2, locked: 1, reopened: 1 } });
    expect(step(editionChecklist(edition), "rosters")).toMatchObject({ done: false, facts: "3 of 6 approved" });
    const all = editionDetail({ rosters: { draft: 0, submitted: 0, approved: 4, locked: 2, reopened: 0 } });
    expect(step(editionChecklist(all), "rosters")).toMatchObject({ done: true, facts: "6 of 6 approved" });
    const none = editionDetail({ registrations: { approved: 0, submitted: 0, waitlisted: 0 }, rosters: { draft: 0, submitted: 0, approved: 0, locked: 0, reopened: 0 } });
    expect(step(editionChecklist(none), "rosters")).toMatchObject({ done: false, facts: "No rosters yet" });
  });

  it.each([
    [{ status: "NONE", stale: false }, false, "Not drawn"],
    [{ status: "DRAFT", stale: false }, false, "Drawn, not published"],
    [{ status: "DRAFT", stale: true }, false, "Drawn, but it no longer matches the edition: run it again"],
    [{ status: "PUBLISHED", stale: false }, true, "Published"],
  ] as const)("says where the structure is: %j", (structure, done, facts) => {
    expect(step(editionChecklist(editionDetail({ structure })), "structure")).toMatchObject({ done, facts });
  });

  it("marks an edition in progress as started, and has none for a cancelled one", () => {
    expect(step(editionChecklist(editionDetail({ status: "IN_PROGRESS" })), "start")).toMatchObject({
      done: true,
      facts: "In progress",
    });
    expect(editionChecklist(editionDetail({ status: "CANCELLED" }))).toEqual([]);
  });
});
