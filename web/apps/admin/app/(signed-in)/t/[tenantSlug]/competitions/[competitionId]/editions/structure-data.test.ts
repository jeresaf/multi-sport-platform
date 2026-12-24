// The structure's helpers (S09 D13): how a format draws (its `seeding`, the rules' value over the default), what the
// draw needs (an order, a bracket's byes), and moving a line of an order.
import { describe, expect, it } from "vitest";
import { editionDetail } from "@/test/competitions";
import { circuit, gauntlet, ladder } from "@/test/formats";
import {
  bracketSize,
  byesFor,
  drawOverridable,
  drawTakesOrder,
  moveLine,
  seedingOf,
  startingOrder,
} from "./structure-data";

const withParameters = (parameters: Record<string, string>) =>
  editionDetail({ rules: { ...editionDetail().rules, format: { code: "CIRCUIT_TABLE", version: 2, parameters } } });

describe("seedingOf", () => {
  it("takes the rules' value, else the format's default", () => {
    expect(seedingOf(withParameters({}), circuit)).toBe("RANDOM");
    expect(seedingOf(withParameters({ seeding: "MANUAL" }), circuit)).toBe("MANUAL");
    expect(seedingOf(withParameters({}), gauntlet)).toBe("SEEDED");
  });

  it("is null for a format without a draw parameter", () => {
    expect(seedingOf(withParameters({ seeding: "MANUAL" }), ladder)).toBeNull();
  });
});

describe("what a draw needs", () => {
  it.each([
    ["SEEDED", true, true],
    ["MANUAL", true, false],
    ["RANDOM", false, true],
    [null, false, false],
  ] as const)("%s: an order %s, an override %s", (seeding, order, override) => {
    expect(drawTakesOrder(seeding)).toBe(order);
    expect(drawOverridable(seeding)).toBe(override);
  });

  it.each([
    [2, 2],
    [3, 4],
    [5, 8],
    [8, 8],
    [9, 16],
  ])("a bracket of %i entrants has %i lines", (entrants, size) => {
    expect(bracketSize(entrants)).toBe(size);
  });

  it("gives byes only to a bracket's manual order", () => {
    expect(byesFor(gauntlet, 5, true)).toBe(3);
    expect(byesFor(gauntlet, 5, false)).toBe(0);
    expect(byesFor(gauntlet, 4, true)).toBe(0);
    expect(byesFor(circuit, 5, true)).toBe(0);
  });

  it("starts from the entrants as registered, then the byes", () => {
    expect(startingOrder([{ id: "a", name: "Kisaasi Kestrels FC" }, { id: "b", name: "Nakawa Nomads FC" }], 2)).toEqual([
      { key: "a", registrationId: "a", name: "Kisaasi Kestrels FC" },
      { key: "b", registrationId: "b", name: "Nakawa Nomads FC" },
      { key: "bye-1", registrationId: null, name: "Bye" },
      { key: "bye-2", registrationId: null, name: "Bye" },
    ]);
  });
});

describe("moveLine", () => {
  it("swaps a line with its neighbour", () => {
    expect(moveLine(["a", "b", "c"], 1, -1)).toEqual(["b", "a", "c"]);
    expect(moveLine(["a", "b", "c"], 1, 1)).toEqual(["a", "c", "b"]);
  });

  it("leaves the order as it is at an end", () => {
    expect(moveLine(["a", "b", "c"], 0, -1)).toEqual(["a", "b", "c"]);
    expect(moveLine(["a", "b", "c"], 2, 1)).toEqual(["a", "b", "c"]);
  });
});
