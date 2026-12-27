import { describe, expect, it } from "vitest";
import { humanizeCode, pairingWords, slotWords } from "./words";

describe("words", () => {
  it("reads a code, and a pairing by its round and place", () => {
    expect(humanizeCode("SEMI_FINALS")).toBe("Semi finals");
    expect(pairingWords("ROUND_3_2")).toBe("Round 3, pairing 2");
    expect(pairingWords("FINAL")).toBe("Final");
  });

  it("names who takes a side that isn't decided yet, and nothing for a known one", () => {
    expect(slotWords("WINNER_OF", "SEMI_FINALS_1")).toBe("Winner of Semi finals, pairing 1");
    expect(slotWords("LOSER_OF", "SEMI_FINALS_2")).toBe("Loser of Semi finals, pairing 2");
    expect(slotWords("ENTRANT", null)).toBeNull();
    expect(slotWords("WINNER_OF", null)).toBeNull();
  });
});
