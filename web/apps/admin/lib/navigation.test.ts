import { describe, expect, it } from "vitest";
import { currentItem, navigationSections, platformNavigation, tenantNavigation, visibleNavigation } from "./navigation";

const labels = (items: { label: string }[]) => items.map((item) => item.label);

describe("tenant navigation", () => {
  const items = tenantNavigation("kmsa");

  it("shows an owner every entry", () => {
    const owner = [
      "tenant.settings.read",
      "tenant.settings.update",
      "membership.read",
      "membership.invite",
      "tenant.subscription.read",
      "sport.read",
      "format.read",
      "ruleset.read",
      "tenant.sport.read",
      "person.read",
      "team_policy.read",
      "fixture_policy.read",
      "competition.read",
    ];
    expect(labels(visibleNavigation(items, owner))).toEqual([
      "Overview",
      "Competitions",
      "People",
      "Sports",
      "Formats",
      "Rules templates",
      "Organisation",
      "Members & roles",
      "Enabled sports",
      "Team rules",
      "Fixture rules",
      "Subscription",
    ]);
  });

  it("shows a viewer only what their actions allow", () => {
    expect(labels(visibleNavigation(items, ["tenant.settings.read"]))).toEqual(["Overview", "Organisation"]);
    expect(labels(visibleNavigation(items, ["tenant.subscription.read"]))).toEqual(["Overview", "Subscription"]);
    expect(labels(visibleNavigation(items, ["sport.read", "tenant.settings.read"]))).toEqual(["Overview", "Sports", "Organisation"]);
    expect(labels(visibleNavigation(items, ["format.read"]))).toEqual(["Overview", "Formats"]);
    expect(labels(visibleNavigation(items, ["ruleset.read"]))).toEqual(["Overview", "Rules templates"]);
    expect(labels(visibleNavigation(items, ["tenant.sport.read"]))).toEqual(["Overview", "Enabled sports"]);
    expect(labels(visibleNavigation(items, ["person.read"]))).toEqual(["Overview", "People"]);
    expect(labels(visibleNavigation(items, ["team_policy.read"]))).toEqual(["Overview", "Team rules"]);
    expect(labels(visibleNavigation(items, ["fixture_policy.read"]))).toEqual(["Overview", "Fixture rules"]);
    expect(labels(visibleNavigation(items, ["competition.read"]))).toEqual(["Overview", "Competitions"]);
    expect(labels(visibleNavigation(items, []))).toEqual(["Overview"]);
  });

  it("groups the entries: Competitions, Registry, Sports configuration, Settings; a group with nothing visible isn't listed", () => {
    const groups = (actions: string[]) =>
      navigationSections(visibleNavigation(items, actions)).map(({ group, items: list }) => [group, labels(list)]);
    expect(
      groups(["competition.read", "person.read", "sport.read", "format.read", "tenant.settings.read", "membership.read"]),
    ).toEqual([
      [undefined, ["Overview"]],
      ["Competitions", ["Competitions"]],
      ["Registry", ["People"]],
      ["Sports configuration", ["Sports", "Formats"]],
      ["Settings", ["Organisation", "Members & roles"]],
    ]);
    expect(groups(["tenant.settings.read"])).toEqual([
      [undefined, ["Overview"]],
      ["Settings", ["Organisation"]],
    ]);
  });

  it("finds the entry a path belongs to; the overview only on its own path", () => {
    expect(currentItem(items, "/t/kmsa")?.label).toBe("Overview");
    expect(currentItem(items, "/t/kmsa/settings/members")?.label).toBe("Members & roles");
    expect(currentItem(items, "/t/kmsa/settings/members/0199a3f0")?.label).toBe("Members & roles");
    expect(currentItem(items, "/t/kmsa/sports/A_VARIANT")?.label).toBe("Sports");
    expect(currentItem(items, "/t/kmsa/people/0199a3f0")?.label).toBe("People");
    expect(currentItem(items, "/t/kmsa/settings/sports")?.label).toBe("Enabled sports");
    expect(currentItem(items, "/t/kmsa/formats/A_FORMAT")?.label).toBe("Formats");
    expect(currentItem(items, "/t/kmsa/rules-templates/A_TEMPLATE")?.label).toBe("Rules templates");
    expect(currentItem(items, "/t/kmsa/competitions/0199a3f0")?.label).toBe("Competitions");
    expect(currentItem(items, "/t/kmsa/settings/membership")).toBeUndefined();
    expect(currentItem(items, "/t/kmsa/elsewhere")).toBeUndefined();
  });

  describe("My teams (S08 D20)", () => {
    const kestrels = { id: "0199a3f0-0000-7000-8000-000000000701", name: "Kisaasi Kestrels FC Senior Men" };
    const withTeams = tenantNavigation("kmsa", [kestrels]);

    it("lists the teams the user holds a role at, after the overview, each opening its team page", () => {
      const groups = navigationSections(visibleNavigation(withTeams, ["sport.read", "tenant.settings.read"])).map(
        ({ group, items: list }) => [group, list.map((item) => [item.label, item.href])],
      );
      expect(groups).toEqual([
        [undefined, [["Overview", "/t/kmsa"]]],
        ["My teams", [[kestrels.name, `/t/kmsa/teams/${kestrels.id}`]]],
        ["Sports configuration", [["Sports", "/t/kmsa/sports"]]],
        ["Settings", [["Organisation", "/t/kmsa/settings/organisation"]]],
      ]);
    });

    it("marks the team's entry, not Teams, on its pages; Teams on the others", () => {
      expect(currentItem(withTeams, `/t/kmsa/teams/${kestrels.id}`)?.label).toBe(kestrels.name);
      expect(currentItem(withTeams, `/t/kmsa/teams/${kestrels.id}/players/new`)?.label).toBe(kestrels.name);
      expect(currentItem(withTeams, "/t/kmsa/teams/0199a3f0-0000-7000-8000-000000000702")?.label).toBe("Teams");
      expect(currentItem(withTeams, "/t/kmsa/teams")?.label).toBe("Teams");
    });

    it("has no group without teams", () => {
      expect(items.some((item) => item.group === "My teams")).toBe(false);
    });
  });
});

describe("platform navigation", () => {
  it("has no groups", () => {
    expect(navigationSections(platformNavigation()).map(({ group }) => group)).toEqual([undefined]);
  });

  it("shows support staff the read screens they hold", () => {
    const support = ["tenant.read", "plan.read", "platform.audit.read"];
    expect(labels(visibleNavigation(platformNavigation(), support))).toEqual(["Overview", "Tenants", "Plans", "Audit"]);
  });

  it("shows Sports, Formats and Rules templates with platform.sport.read, and finds their pages", () => {
    const items = platformNavigation();
    expect(labels(visibleNavigation(items, ["plan.read", "platform.sport.read"]))).toEqual([
      "Overview",
      "Plans",
      "Sports",
      "Formats",
      "Rules templates",
    ]);
    expect(currentItem(items, "/platform/sports/A_VARIANT")?.label).toBe("Sports");
    expect(currentItem(items, "/platform/formats/A_FORMAT")?.label).toBe("Formats");
    expect(currentItem(items, "/platform/rules-templates/A_TEMPLATE")?.label).toBe("Rules templates");
  });
});
