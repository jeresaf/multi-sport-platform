import { describe, expect, it } from "vitest";
import { teamCategoryLabel } from "./team-category";

describe("teamCategoryLabel", () => {
  it("reads the age group, the gender as said at that age, and the level unless it is the first team", () => {
    expect(teamCategoryLabel({ ageGroup: "SENIOR", genderCategory: "WOMEN", level: "FIRST" })).toBe("Senior Women");
    expect(teamCategoryLabel({ ageGroup: "U17", genderCategory: "MEN", level: "FIRST" })).toBe("Under-17 Boys");
    expect(teamCategoryLabel({ ageGroup: "U20", genderCategory: "MIXED", level: "RESERVE" })).toBe("Under-20 Mixed · Reserve");
  });
});
