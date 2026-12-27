import { describe, expect, it } from "vitest";
import { addDays, clockTime, dayAndTime, dayIn, longDay, parseDay, relativeDay, shortDay } from "./dates";

describe("dates", () => {
  it("takes a day of the calendar from an address, and nothing else", () => {
    expect(parseDay("2027-02-06")).toBe("2027-02-06");
    expect(parseDay("2028-02-29")).toBe("2028-02-29");
    for (const value of [undefined, "", "2027-02-29", "2027-13-01", "2027-2-6", "06/02/2027", "0001-01-01", "2027-02-06T10:00", ["2027-02-06"]]) {
      expect(parseDay(value)).toBeNull();
    }
  });

  it("counts days over the end of a month and a year", () => {
    expect(addDays("2027-02-28", 1)).toBe("2027-03-01");
    expect(addDays("2027-01-01", -1)).toBe("2026-12-31");
  });

  it("knows which day it is where the organisation is, not where the server is", () => {
    const lateEvening = new Date("2027-02-05T21:30:00Z");
    expect(dayIn("Africa/Kampala", lateEvening)).toBe("2027-02-06");
    expect(dayIn("UTC", lateEvening)).toBe("2027-02-05");
  });

  it("writes days and times in words", () => {
    expect(longDay("2027-02-06")).toBe("Saturday 6 February 2027");
    expect(shortDay("2027-02-06")).toBe("Sat 6 Feb 2027");
    expect(clockTime("2027-02-06T12:00:00Z", "Africa/Kampala")).toBe("15:00");
    expect(clockTime("2027-02-06T21:05:00Z", "Africa/Kampala")).toBe("00:05");
    expect(dayAndTime("2027-02-06T21:05:00Z", "Africa/Kampala")).toBe("Sun 7 Feb, 00:05");
  });

  it("names the days around today", () => {
    const names = ["2027-02-05", "2027-02-06", "2027-02-07", "2027-02-08"].map((day) => relativeDay(day, "2027-02-06"));
    expect(names).toEqual(["Yesterday", "Today", "Tomorrow", null]);
  });
});
