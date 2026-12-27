import { expect, test, type APIRequestContext } from "@playwright/test";
import { auditEntries } from "./support/audit";
import {
  acceptByApi,
  inviteMember,
  inviteOwnerOf,
  kampalaDate,
  newPassword,
  ownTenant,
  personEmail,
  platformAdmin,
  signIn,
  signInByApi,
} from "./support/accounts";
import { open } from "./support/pages";
import { enableFirstSport, placeholderPng } from "./support/people";
import { readTeam, registry, teamsUsed } from "./support/registry";

// The S07 slice demo (docs/build/slices/S07-organisations-teams-venues.md, "Demo") through the screens against the real
// API, on tenants of this run's own (KMSA and ELSSC stay the manual demo, seeded by registry.demo.*): Shoebill's
// registrar sees a club's teams in the sport (the multi-sport rule is shown by its tests), adds a venue, is warned that
// a new team looks like one already there and opens it instead, renames a team from 1 January (the old name stays with
// its dates), adds its badge and home venue, finds only the enabled sport offered, reads the team publicly, and
// disbands an under-17 team with a reason, which frees a place under the plan's team limit. Sunbird's owner sees none
// of it. The audit trail keeps the reasons. The sport is the first enabled one, so the test names no sport.

/** The fields of the public team read (`PublicTeamResponse`): nothing else may appear (ADR-0015). */
const publicTeamFields = [
  "ageGroup",
  "badge",
  "code",
  "formerNames",
  "foundedYear",
  "genderCategory",
  "homeVenue",
  "id",
  "level",
  "logo",
  "motto",
  "name",
  "nameSince",
  "organisation",
  "primaryColour",
  "secondaryColour",
  "shortName",
  "slug",
  "status",
  "tertiaryColour",
  "variant",
];

/** The public read of a team on the tenant's site: in Development the `tenant` query names the site (S02 D6). */
async function publicTeam(request: APIRequestContext, tenantSlug: string, idOrSlug: string) {
  const read = await request.get(`/api/public/v1/teams/${idOrSlug}`, { params: { tenant: tenantSlug } });
  expect(read.status(), `public read: ${await read.text()}`).toBe(200);
  return (await read.json()) as Record<string, unknown>;
}

test("slice demo: a club's teams, a venue, a team's warning, a rename, a badge, public read, disband, isolation", async ({
  page,
  browser,
  request,
}) => {
  // Two tenants, seven teams, the screens' steps and the audit trail's polls.
  test.slow();
  // Its public site is on, so the public read answers for it.
  const shoebill = await ownTenant(request, "shoebill-association", "Shoebill Sports Association", { publicEnabled: true });
  const owner = { email: personEmail("grace.nakato", shoebill.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, shoebill.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const member = { tenantId: shoebill.id };
  const sport = await enableFirstSport(request, member);
  const thisYear = Number(kampalaDate(0).slice(0, 4));

  // Already registered (as registry.demo.* seeds KMSA): Ntinda Swifts SC, a multi-sport club, with three teams in the
  // sport; Kisaasi Kestrels SC with Kisaasi Kestrels FC; Bunga Breakers FC, so named since 2020; Seeta Sparrows FC with
  // a senior and an under-17 team.
  const team = (name: string, organisationId: string, genderCategory: string, ageGroup: string, extra = {}) =>
    registry(request, member, "teams", { variant: sport.variant, name, organisationId, genderCategory, ageGroup, ...extra });
  const ntinda = await registry(request, member, "organisations", { type: "CLUB", displayName: "Ntinda Swifts SC", city: "Kampala" });
  await team("Ntinda Swifts FC", ntinda.id, "MEN", "SENIOR");
  await team("Ntinda Swifts FC", ntinda.id, "WOMEN", "SENIOR");
  await team("Ntinda Swifts FC", ntinda.id, "MEN", "U17");
  const kisaasi = await registry(request, member, "organisations", { type: "CLUB", displayName: "Kisaasi Kestrels SC", city: "Kampala" });
  const kestrels = await team("Kisaasi Kestrels FC", kisaasi.id, "MEN", "SENIOR");
  const bungaClub = await registry(request, member, "organisations", { type: "CLUB", displayName: "Bunga Breakers FC", city: "Kampala" });
  const bunga = await team("Bunga Breakers FC", bungaClub.id, "MEN", "SENIOR", { nameSince: "2020-01-01" });
  const seeta = await registry(request, member, "organisations", { type: "CLUB", displayName: "Seeta Sparrows FC", city: "Mukono" });
  await team("Seeta Sparrows FC", seeta.id, "MEN", "SENIOR");
  const sparrowsU17 = await team("Seeta Sparrows FC", seeta.id, "MEN", "U17");

  const registrar = { email: personEmail("brian.ssemakula", shoebill.slug), password: newPassword() };
  await acceptByApi(
    request,
    await inviteMember(request, { ...owner, tenantId: shoebill.id }, registrar.email, ["REGISTRAR"]),
    registrar.password,
  );
  await signIn(page, registrar.email, registrar.password);
  await expect(page.getByRole("heading", { level: 1, name: shoebill.name })).toBeVisible();
  const workspace = page.getByRole("navigation", { name: "Workspace" });

  // Organisations → Ntinda Swifts SC → Teams: its Senior Men, Senior Women and Under-17 teams.
  await workspace.getByRole("link", { name: "Organisations" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Organisations" })).toBeVisible();
  await page.getByRole("link", { name: "Ntinda Swifts SC" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Ntinda Swifts SC" })).toBeVisible();
  await page.getByRole("tab", { name: "Teams" }).click();
  const clubTeams = page.getByRole("tabpanel");
  await expect(clubTeams.getByRole("link", { name: "Ntinda Swifts FC" })).toHaveCount(3);
  for (const category of ["Senior Men", "Senior Women", "Under-17 Boys"]) {
    await expect(clubTeams.getByRole("cell", { name: category, exact: true })).toBeVisible();
  }

  // Venues → Add venue: Kiwatule Meadow Ground, natural grass, 1,200 seats, Africa/Kampala, for the sport.
  await workspace.getByRole("link", { name: "Venues" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Venues" })).toBeVisible();
  await page.getByRole("link", { name: "Add venue" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Add venue" })).toBeVisible();
  await expect(page.locator("html[data-hydrated]")).toBeAttached();
  await page.getByLabel("Name", { exact: true }).fill("Kiwatule Meadow Ground");
  await page.getByLabel("Type").selectOption({ label: "Sports ground" });
  await page.getByLabel("Capacity (optional)").fill("1200");
  await page.getByLabel("City or town").fill("Kampala");
  await page.getByLabel("Time zone").selectOption("Africa/Kampala");
  await page.getByRole("checkbox", { name: "Natural grass" }).check();
  // The sport's label is its definition's: the test knows its code only.
  await page.locator(`#venue-sports-${sport.variant}`).check();
  await page.getByRole("button", { name: "Add venue" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Kiwatule Meadow Ground" })).toBeVisible();
  const venueId = /\/venues\/([0-9a-f-]{36})/.exec(page.url())![1]!;

  // Add team "Kisaasi Kestrel FC", Senior Men, for Kisaasi Kestrels SC: the form offers only the enabled sport and warns
  // that Kisaasi Kestrels FC looks like the same team; he opens it instead.
  await workspace.getByRole("link", { name: "Teams" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Teams" })).toBeVisible();
  await page.getByRole("link", { name: "Add team" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Add team" })).toBeVisible();
  await expect(page.locator("html[data-hydrated]")).toBeAttached();
  const sportPicker = page.getByLabel("Sport", { exact: true });
  await expect(sportPicker.locator("option")).toHaveCount(1);
  await expect(sportPicker).toHaveValue(sport.variant);
  await page.getByLabel("Name", { exact: true }).fill("Kisaasi Kestrel FC");
  await page.getByLabel("Age group").selectOption({ label: "Senior" });
  await page.getByLabel("Gender").selectOption("MEN");
  await page.getByLabel("Find an organisation").fill("Kisaasi");
  await page.getByRole("button", { name: "Choose Kisaasi Kestrels SC" }).click();
  const warning = page.getByRole("region", { name: "Is this a team you already have?" });
  await expect(warning.getByText("Likely the same").or(warning.getByText("Possibly the same"))).toBeVisible();
  await expect(warning).toContainText("Senior Men");
  await warning.getByRole("link", { name: "Open Kisaasi Kestrels FC" }).click();
  await expect(page).toHaveURL(new RegExp(`/teams/${kestrels.id}`));
  await expect(page.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC" })).toBeVisible();

  // Bunga Breakers FC renamed "Bunga Lakeside FC" from 1 January: the old name stays a former name with its dates.
  await open(page, `/t/${shoebill.slug}/teams/${bunga.id}`);
  await expect(page.getByRole("heading", { level: 1, name: "Bunga Breakers FC" })).toBeVisible();
  await page.getByRole("link", { name: "Rename" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Rename" })).toBeVisible();
  await expect(page.locator("html[data-hydrated]")).toBeAttached();
  await page.getByLabel("New name", { exact: true }).fill("Bunga Lakeside FC");
  await page.getByLabel("New name from").fill(`${thisYear}-01-01`);
  await page.getByRole("button", { name: "Rename" }).click();
  await expect(page).toHaveURL(/\?tab=history/);
  await expect(page.getByRole("heading", { level: 1, name: "Bunga Lakeside FC" })).toBeVisible();
  const formerName = page.getByRole("row").filter({ has: page.getByRole("rowheader", { name: "Bunga Breakers FC" }) });
  await expect(formerName.getByRole("cell", { name: `1 Jan 2020 to 31 Dec ${thisYear - 1}` })).toBeVisible();

  // Its badge, then its home venue.
  await page.getByRole("group", { name: "Badge" }).getByRole("button", { name: "Add badge" }).click();
  const badge = page.getByRole("dialog");
  await badge.getByLabel("Badge").setInputFiles({ name: "bunga-lakeside.png", mimeType: "image/png", buffer: placeholderPng(256) });
  await badge.getByRole("button", { name: "Add badge" }).click();
  await expect(badge).toBeHidden();
  await expect(page.getByRole("group", { name: "Badge" }).getByRole("button", { name: "Change badge" })).toBeVisible();
  await page.getByRole("link", { name: "Edit details" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Edit details" })).toBeVisible();
  await expect(page.locator("html[data-hydrated]")).toBeAttached();
  await page.getByLabel("Find a venue").fill("Kiwatule");
  await page.getByRole("button", { name: "Choose Kiwatule Meadow Ground" }).click();
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Bunga Lakeside FC" })).toBeVisible();
  await expect(page.getByRole("tabpanel").getByRole("link", { name: "Kiwatule Meadow Ground" })).toBeVisible();

  // The public team read: the new name, the badge and the home venue, and none of the internal fields.
  await signInByApi(request, owner.email, owner.password);
  const { slug } = await readTeam(request, member, bunga.id);
  const shown = await publicTeam(request, shoebill.slug, slug);
  expect(Object.keys(shown).sort()).toEqual(publicTeamFields);
  expect(shown).toMatchObject({
    id: bunga.id,
    name: "Bunga Lakeside FC",
    homeVenue: { id: venueId, name: "Kiwatule Meadow Ground" },
    formerNames: [expect.objectContaining({ name: "Bunga Breakers FC", validFrom: "2020-01-01" })],
  });
  const badgePath = (shown.badge as { mediumUrl: string }).mediumUrl;
  expect(badgePath).toContain("/api/public/v1/assets/");
  const image = await request.get(badgePath, { params: { tenant: shoebill.slug } });
  expect(image.status()).toBe(200);
  expect(image.headers()["content-type"]).toBe("image/webp");
  // The same path on the tenant's own site, as its pages link it.
  const onSite = await page.goto(`http://${shoebill.slug}.localhost:3000${badgePath}`);
  expect(onSite?.status()).toBe(200);
  expect(onSite?.headers()["content-type"]).toBe("image/webp");

  // Seeta Sparrows FC's Under-17 team disbanded with a reason: listed under "Disbanded", one place freed.
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  expect(await teamsUsed(request, shoebill.id)).toBe(7);
  await open(page, `/t/${shoebill.slug}/teams/${sparrowsU17.id}`);
  await expect(page.getByRole("heading", { level: 1, name: "Seeta Sparrows FC" })).toBeVisible();
  await page.getByRole("button", { name: "Disband" }).click();
  const disband = page.getByRole("dialog");
  await disband.getByLabel("Reason").fill("Not enough players registered this season");
  await disband.getByRole("button", { name: "Disband" }).click();
  await expect(disband).toBeHidden();
  await expect(page.getByRole("button", { name: "Reform" })).toBeVisible();
  await expect.poll(() => teamsUsed(request, shoebill.id)).toBe(6);
  await workspace.getByRole("link", { name: "Teams" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Teams" })).toBeVisible();
  await page.getByLabel("Status").selectOption({ label: "Disbanded" });
  await expect(page).toHaveURL(/status=DISBANDED/);
  await expect(page.getByRole("link", { name: "Bunga Lakeside FC" })).toHaveCount(0);
  const disbanded = page.getByRole("row").filter({ has: page.getByRole("link", { name: "Seeta Sparrows FC", exact: true }) });
  await expect(disbanded).toHaveCount(1);
  await expect(disbanded).toContainText("Under-17 Boys");

  // Sunbird Schools' owner sees none of Shoebill's organisations, teams or venues: not listed, not found by search,
  // not found by ID.
  const sunbird = await ownTenant(request, "sunbird-schools", "Sunbird Schools Sports Circle");
  const sunbirdOwner = { email: personEmail("agnes.namutebi", sunbird.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, sunbird.id, sunbirdOwner.email), sunbirdOwner.password);
  const sunbirdContext = await browser.newContext();
  const sunbirdPage = await sunbirdContext.newPage();
  await signIn(sunbirdPage, sunbirdOwner.email, sunbirdOwner.password);
  await expect(sunbirdPage.getByRole("heading", { level: 1, name: sunbird.name })).toBeVisible();
  for (const [path, empty] of [
    ["organisations", "No organisations yet"],
    ["teams", "No teams yet"],
    ["venues", "No venues yet"],
    ["teams?q=Bunga", "No team matches"],
    ["venues?q=Kiwatule", "No venue matches"],
  ]) {
    await open(sunbirdPage, `/t/${sunbird.slug}/${path}`);
    await expect(sunbirdPage.getByText(empty!, { exact: true })).toBeVisible();
  }
  for (const [path, code] of [
    [`teams/${bunga.id}`, "TEAM_NOT_FOUND"],
    [`venues/${venueId}`, "VENUE_NOT_FOUND"],
    [`organisations/${ntinda.id}`, "ORGANISATION_NOT_FOUND"],
  ]) {
    const notFound = await sunbirdContext.request.get(`/api/admin/v1/${path}`, { headers: { "X-Tenant-Id": sunbird.id } });
    expect(notFound.status(), path).toBe(404);
    expect(await notFound.json()).toMatchObject({ code });
  }
  await sunbirdContext.close();
  await signInByApi(request, platformAdmin.email, platformAdmin.password);

  // The audit trail, read as the platform administrator: the venue, the rename, the badge and the disband's reason.
  await auditEntries(request, { tenantId: shoebill.id, action: "venue.create" }, [
    (entry) => entry.entityId === venueId && entry.outcome === "SUCCESS",
  ]);
  await auditEntries(request, { tenantId: shoebill.id, action: "team.rename" }, [
    (entry) => entry.entityId === bunga.id && entry.outcome === "SUCCESS",
  ]);
  await auditEntries(request, { tenantId: shoebill.id, action: "team.badge.set" }, [
    (entry) => entry.entityId === bunga.id && entry.outcome === "SUCCESS",
  ]);
  await auditEntries(request, { tenantId: shoebill.id, action: "team.status.change" }, [
    (entry) => entry.entityId === sparrowsU17.id && entry.reason === "Not enough players registered this season",
  ]);
});
