import { expect, test, type Page } from "@playwright/test";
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
import { registry } from "./support/registry";

// The S10 slice demo (docs/build/slices/S10-fixtures-schedule.md, "Demo") through the screens against the real API, on
// tenants of this run's own: Cisticola's competition manager generates the league's 30 fixtures from its published draw,
// dates them, moves one of the two in conflict to another ground, publishes round 1, then the rest, reschedules a round 2
// fixture and postpones another. A team manager reads her team's fixtures; a fan reads the public site between the steps,
// and Tinkerbird's site shows none of it. The scene (teams, grounds, the league drawn, its edition started) is set through
// the API. Policies, a knockout's slots, a removed entrant and a cancelled edition are shown by their tests.

/** The draw's order, which decides who meets whom in each round. */
const teams = [
  { name: "Ntinda Swifts FC", ground: "Bukoto Community Stadium" },
  { name: "Kisaasi Kestrels FC", ground: "Kisaasi Recreation Ground" },
  { name: "Bukoto Comets FC", ground: "Bukoto Community Stadium" },
  { name: "Kansanga Harriers FC", ground: "Kisaasi Recreation Ground" },
  { name: "Nakawa Nomads FC", ground: "Seeta Hill Sports Field" },
  { name: "Kireka Kingfishers FC", ground: "Kisaasi Recreation Ground" },
] as const;
const grounds = { "Bukoto Community Stadium": "Kampala", "Kisaasi Recreation Ground": "Kampala", "Seeta Hill Sports Field": "Mukono" };

/** The first Saturday at least two weeks from today: the public pages start from today. */
const firstDay = [14, 15, 16, 17, 18, 19, 20]
  .map((days) => ({ days, date: kampalaDate(days) }))
  .find(({ date }) => new Date(`${date}T00:00:00Z`).getUTCDay() === 6)!;
const round1 = firstDay.date;
const round2 = kampalaDate(firstDay.days + 7);
const round2Sunday = kampalaDate(firstDay.days + 8);

/** "Sat 6 Feb 2027", with or without the comma some browsers put after the weekday. */
const words = (date: string) =>
  new Intl.DateTimeFormat("en-GB", { weekday: "short", day: "numeric", month: "short", year: "numeric", timeZone: "UTC" })
    .format(new Date(`${date}T00:00:00Z`))
    .replace(/^(\w+),? /, "$1,? ");
const longDay = (date: string) =>
  new Intl.DateTimeFormat("en-GB", { dateStyle: "full", timeZone: "UTC" }).format(new Date(`${date}T00:00:00Z`)).replaceAll(",", "");

test("slice demo: a league's fixtures from its draw to the public site; isolation", async ({ page, browser, request }) => {
  // Two tenants, four sessions and the screens' steps.
  test.setTimeout(240_000);
  const cisticola = await ownTenant(request, "cisticola-association", "Cisticola Sports Association", { publicEnabled: true });
  const tinkerbird = await ownTenant(request, "tinkerbird-schools", "Tinkerbird Schools Sports Circle", { publicEnabled: true });
  const owner = { email: personEmail("grace.nakato", cisticola.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, cisticola.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const member = { tenantId: cisticola.id };
  const headers = { "X-CSRF": "1", "X-Tenant-Id": cisticola.id };
  const send = async <T>(path: string, data: unknown = {}): Promise<T> => {
    const sent = await request.post(`/api/admin/v1/${path}`, { data, headers });
    expect(sent.ok(), `${path}: ${sent.status()} ${await sent.text()}`).toBe(true);
    return (await sent.json()) as T;
  };

  // The league as S09 leaves it: six teams entered, seeded in the order above, the draw published, the edition started.
  // The sport is the first template's with a round robin, so none is named.
  const templates = await request.get("/api/admin/v1/ruleset-templates", { headers });
  expect(templates.status()).toBe(200);
  const template = ((await templates.json()) as { items: { code: string; formats: string[]; sport: { variant: string } }[] }).items.find(
    (item) => item.formats.includes("ROUND_ROBIN"),
  )!;
  expect(template, "a template with a round robin").toBeDefined();
  const variant = template.sport.variant;
  const enabled = await request.post(`/api/admin/v1/tenant/sports/${variant}/enable`, { headers });
  expect(enabled.status(), "enable sport").toBeLessThan(300);
  const venueIds = new Map<string, string>();
  for (const [name, city] of Object.entries(grounds)) {
    const venue = await registry(request, member, "venues", {
      name,
      type: "SPORTS_GROUND",
      city,
      timeZone: "Africa/Kampala",
      supportedVariants: [variant],
      duplicatesReviewed: false,
    });
    venueIds.set(name, venue.id);
  }
  const league = await send<{ id: string }>("competitions", { variant, name: "Metro Football League" });
  const label = round1.slice(0, 4);
  const edition = await send<{ id: string }>(`competitions/${league.id}/editions`, {
    label,
    startDate: round1,
    endDate: kampalaDate(firstDay.days + 90),
    entryMode: "DIRECT",
    rules: {
      template: { code: template.code },
      format: { code: "ROUND_ROBIN", parameters: { cycles: 2, seeding: "SEEDED" } },
      overrides: {},
    },
  });
  const editionPath = `competitions/${league.id}/editions/${edition.id}`;
  const teamIds = new Map<string, string>();
  const order: string[] = [];
  for (const { name, ground } of teams) {
    const club = await registry(request, member, "organisations", { type: "CLUB", displayName: name.replace(/ FC$/, " SC"), city: "Kampala" });
    const team = await registry(request, member, "teams", {
      variant,
      name,
      organisationId: club.id,
      homeVenueId: venueIds.get(ground),
      genderCategory: "MEN",
      ageGroup: "SENIOR",
    });
    teamIds.set(name, team.id);
    order.push((await send<{ id: string }>(`${editionPath}/registrations`, { teamId: team.id })).id);
  }
  await send(`${editionPath}/structure/draw`, { order });
  await send(`${editionPath}/structure/publish`);
  await send(`${editionPath}/start`);

  const invite = async (name: string, role: { code: string; scopeType: "TEAM" | "COMPETITION"; scopeId: string }) => {
    const person = { email: personEmail(name, cisticola.slug), password: newPassword() };
    await acceptByApi(request, await inviteMember(request, { ...owner, tenantId: cisticola.id }, person.email, [role]), person.password);
    return person;
  };
  const moses = await invite("moses.okello", { code: "COMPETITION_MANAGER", scopeType: "COMPETITION", scopeId: league.id });
  const joan = await invite("joan.nansubuga", { code: "TEAM_MANAGER", scopeType: "TEAM", scopeId: teamIds.get("Kisaasi Kestrels FC")! });

  // Moses Okello, competition manager of Metro Football League, generates the fixtures: ten rounds of three drafts.
  await signIn(page, moses.email, moses.password);
  const myCompetitions = page.getByRole("navigation", { name: "Workspace" }).getByRole("list", { name: "My competitions" });
  await expect(myCompetitions.getByRole("link", { name: "Metro Football League" })).toBeVisible();
  await open(page, `/t/${cisticola.slug}/${editionPath}?tab=fixtures`);
  const dialog = page.getByRole("dialog");
  const said = page.getByRole("tabpanel").getByRole("status").first();
  await page.getByRole("button", { name: "Generate fixtures" }).click();
  await dialog.getByRole("button", { name: "Generate fixtures" }).click();
  await expect(said).toHaveText("Made 30 draft fixtures.");
  const rounds = page.getByRole("list", { name: "Rounds", exact: true });
  await expect(rounds.getByRole("listitem")).toHaveCount(10);
  await expect(rounds.getByRole("listitem").filter({ hasText: "3 drafts, 3 without a date" })).toHaveCount(10);

  // He dates them, a round every Saturday from the edition's first day, each at the home team's ground.
  await page.getByRole("button", { name: "Set dates and venues" }).click();
  await expect(dialog.getByLabel("First round's day")).toHaveValue(round1);
  await expect(dialog.getByLabel("Days between rounds")).toHaveValue("7");
  await dialog.getByLabel("Start times").fill("14:00, 16:30");
  await dialog.getByRole("button", { name: "Set dates and venues" }).click();
  await expect(said).toHaveText("Set the date of 30 drafts.");

  // One conflict: three teams of round 1 are at home on one ground, which has two start times.
  await page.getByRole("button", { name: "Only fixtures with conflicts (2)" }).click();
  const kestrels = "Kisaasi Kestrels FC v Nakawa Nomads FC";
  const harriers = "Kansanga Harriers FC v Bukoto Comets FC";
  await expect(page.getByRole("list", { name: `Conflicts of ${kestrels}` })).toContainText(`The venue has another fixture too close to it: ${harriers}`);
  await expect(page.getByRole("list", { name: `Conflicts of ${harriers}` })).toContainText(`The venue has another fixture too close to it: ${kestrels}`);
  await expect(page.getByRole("list", { name: /^Conflicts of / })).toHaveCount(2);

  // He moves one of the two to another ground.
  await page.getByRole("button", { name: `Set date and venue: ${harriers}` }).click();
  await dialog.getByLabel("Find another venue").fill("Seeta");
  await dialog.getByRole("button", { name: "Choose Seeta Hill Sports Field" }).click();
  await dialog.getByRole("button", { name: "Save" }).click();
  await expect(said).toHaveText(new RegExp(`^${harriers}: ${words(round1)}, 16:30, at Seeta Hill Sports Field\\.$`));
  await expect(page.getByText("No draft has a conflict.")).toBeVisible();

  // He publishes round 1.
  const publish = async (what: string, done: string) => {
    await page.getByRole("button", { name: "Publish fixtures" }).click();
    await dialog.getByLabel("What to publish").selectOption({ label: what });
    await dialog.getByRole("button", { name: "Publish fixtures" }).click();
    await expect(said).toHaveText(done);
  };
  await publish("Round 1", "Published 3 fixtures.");
  await expect(rounds.getByRole("listitem").filter({ hasText: "3 published" })).toHaveCount(1);

  // A fan finds round 1 on the association's site, with its times and grounds, and none of the drafts.
  const fanContext = await browser.newContext();
  const fan = await fanContext.newPage();
  const site = `http://${cisticola.slug}.localhost:3000/`;
  const card = (of: Page, team: string) => of.getByRole("article").filter({ hasText: team });
  await fan.goto(`${site}?date=${round1}`);
  await expect(fan.getByRole("heading", { level: 1, name: longDay(round1) })).toBeVisible();
  await expect(fan.getByRole("article")).toHaveCount(3);
  for (const [home, away, time, ground] of [
    ["Kireka Kingfishers FC", "Ntinda Swifts FC", "14:00", "Kisaasi Recreation Ground, Kampala"],
    ["Kisaasi Kestrels FC", "Nakawa Nomads FC", "16:30", "Kisaasi Recreation Ground, Kampala"],
    ["Kansanga Harriers FC", "Bukoto Comets FC", "16:30", "Seeta Hill Sports Field, Mukono"],
  ] as const) {
    await expect(card(fan, home)).toContainText(away);
    await expect(card(fan, home)).toContainText(time);
    await expect(card(fan, home)).toContainText(ground);
  }
  await fan.goto(`${site}?date=${round2}`);
  await expect(fan.getByRole("heading", { level: 1, name: longDay(round2) })).toBeVisible();
  await expect(fan.getByRole("article")).toHaveCount(0);
  await fan.goto(`${site}competitions/metro-football-league?show=all`);
  await expect(fan.getByRole("heading", { level: 2, name: "All fixtures" })).toBeVisible();
  await expect(fan.getByRole("article")).toHaveCount(3);
  await fan.goto(`${site}teams/kisaasi-kestrels-fc-senior-men?show=all`);
  await expect(fan.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC" })).toBeVisible();
  await expect(fan.getByRole("article")).toHaveCount(1);

  // Moses publishes the rest, then reschedules a round 2 fixture to the Sunday: version 1 stays in its history.
  await publish("Every draft", "Published 27 fixtures.");
  await expect(rounds.getByRole("listitem").filter({ hasText: "3 published" })).toHaveCount(10);
  await rounds.getByRole("button", { name: /^Round 2 / }).click();
  const comets = "Bukoto Comets FC v Ntinda Swifts FC";
  await page.getByRole("button", { name: `Reschedule: ${comets}` }).click();
  await dialog.getByLabel("Date", { exact: true }).fill(round2Sunday);
  await dialog.getByLabel("Reason").fill("Ground waterlogged");
  await dialog.getByLabel("Public note (optional)").fill("Moved to Sunday: the ground is too wet to play on.");
  await dialog.getByRole("button", { name: "Reschedule" }).click();
  await expect(said).toHaveText(new RegExp(`^Rescheduled ${comets}: ${words(round2Sunday)}, 14:00, at Bukoto Community Stadium\\.$`));
  await page.getByRole("button", { name: `History: ${comets}` }).click();
  const history = dialog.getByRole("list", { name: "History" }).getByRole("listitem");
  await expect(history).toHaveCount(2);
  await expect(history.nth(0)).toContainText(new RegExp(`Rescheduled to ${words(round2Sunday)}, 14:00.*Reason: Ground waterlogged`));
  await expect(history.nth(1)).toContainText(new RegExp(`Published for ${words(round2)}, 14:00`));
  await dialog.getByRole("button", { name: "Close" }).first().click();
  await expect(dialog).toHaveCount(0);

  // He postpones another.
  const nomads = "Nakawa Nomads FC v Kansanga Harriers FC";
  await page.getByRole("button", { name: `Postpone: ${nomads}` }).click();
  await dialog.getByLabel("Reason").fill("Ground booked for a community event");
  await dialog.getByLabel("Public note (optional)").fill("A new date will follow.");
  await dialog.getByRole("button", { name: "Postpone" }).click();
  await expect(said).toHaveText(`Postponed ${nomads}.`);
  await expect(rounds.getByRole("button", { name: /^Round 2 / })).toContainText("2 published, 1 postponed");

  // Joan Nansubuga, team manager of Kisaasi Kestrels FC Senior Men, sees her team's ten fixtures.
  const joanContext = await browser.newContext();
  const joanPage = await joanContext.newPage();
  await signIn(joanPage, joan.email, joan.password);
  const myTeams = joanPage.getByRole("navigation", { name: "Workspace" }).getByRole("list", { name: "My teams" });
  await myTeams.getByRole("link", { name: "Kisaasi Kestrels FC Senior Men", exact: true }).click();
  await joanPage.getByRole("tab", { name: "Fixtures" }).click();
  const hers = joanPage.getByRole("tabpanel").getByRole("listitem");
  await expect(hers).toHaveCount(10);
  await expect(hers.first()).toContainText(kestrels);
  await expect(hers.first()).toContainText("Kisaasi Recreation Ground, Kampala");
  await expect(hers.first()).toContainText(`Metro Football League ${label} · Round 1`);
  await joanContext.close();

  // The fan sees the fixture on its new day, marked as moved, and the other postponed; not the reasons.
  await fan.goto(`${site}?date=${round2Sunday}`);
  await expect(fan.getByRole("article")).toHaveCount(1);
  const moved = card(fan, "Bukoto Comets FC");
  await expect(moved).toContainText("14:00");
  await expect(moved).toContainText(new RegExp(`Moved from ${words(round2).replace(/ \d{4}$/, "")}, 14:00`));
  await expect(moved).toContainText("Moved to Sunday: the ground is too wet to play on.");
  await expect(fan.getByText("Ground waterlogged")).toHaveCount(0);
  await fan.goto(`${site}?date=${round2}`);
  await expect(fan.getByRole("article")).toHaveCount(2);
  const postponed = card(fan, "Nakawa Nomads FC");
  await expect(postponed).toContainText(new RegExp(`Postponed, was ${words(round2).replace(/ \d{4}$/, "")}, 14:00`));
  await expect(postponed).toContainText("A new date will follow.");
  await expect(fan.getByText("Ground booked for a community event")).toHaveCount(0);

  // The league's page has all 30, the moved one among them.
  await fan.goto(`${site}competitions/metro-football-league?show=all`);
  await expect(fan.getByRole("article")).toHaveCount(30);
  await expect(card(fan, "Bukoto Comets FC").filter({ hasText: "Moved from" })).toContainText("Ntinda Swifts FC");

  // Tinkerbird Schools' site shows none of it.
  const other = `http://${tinkerbird.slug}.localhost:3000/`;
  await fan.goto(`${other}?date=${round1}`);
  await expect(fan.getByRole("heading", { level: 1, name: longDay(round1) })).toBeVisible();
  await expect(fan.getByRole("article")).toHaveCount(0);
  await fan.goto(`${other}competitions`);
  await expect(fan.getByText("No competitions have been published yet.")).toBeVisible();
  for (const path of ["competitions/metro-football-league", "teams/kisaasi-kestrels-fc-senior-men"]) {
    expect((await fan.goto(`${other}${path}`))?.status(), path).toBe(404);
  }
  await fanContext.close();

  // The audit trail, read as the platform administrator: both changes with their reasons.
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  for (const [action, reason] of [
    ["fixture.reschedule", "Ground waterlogged"],
    ["contest.postpone", "Ground booked for a community event"],
  ] as const) {
    await auditEntries(request, { tenantId: cisticola.id, action }, [(entry) => entry.outcome === "SUCCESS" && entry.reason === reason]);
  }
});
