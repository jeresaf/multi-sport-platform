import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it } from "vitest";
import { fixture } from "@/lib/fixtures.samples";
import { FixtureCard } from "./fixture-list";

describe("a cancelled fixture on its card", () => {
  it("doesn't promise a venue for a cancelled fixture", () => {
    const html = renderToStaticMarkup(<FixtureCard fixture={fixture({ status: "CANCELLED", venue: null })} timeZone="Africa/Kampala" />);
    expect(html).not.toContain("Venue to be confirmed");
  });
  it("doesn't promise a time for a cancelled fixture", () => {
    const html = renderToStaticMarkup(<FixtureCard fixture={fixture({ status: "CANCELLED", startsAt: null })} timeZone="Africa/Kampala" />);
    expect(html).not.toContain("Time to be confirmed");
  });
});
