import { expect, test, type APIRequestContext, type Page } from "@playwright/test";
import { acceptByApi, inviteOwnerOf, kampalaDate, newPassword, ownTenant, personEmail, signInByApi } from "./support/accounts";
import { enableFirstSport, placeholderPng } from "./support/people";
import { readTeam, registry } from "./support/registry";
import { phone, widths } from "./support/screenshots";

// The home page by day (S10-T7a2, D24) on a site of its own: an owner publishes fixtures through the admin API, then a fan
// reads them, without and with JavaScript.

/** The admin app, which passes the API's admin routes on: this project's own address is the public app's. */
const adminUrl = "http://localhost:3001";

/** Every fixture is on this day but the draft, two days later, and the one of the week after. */
const day = kampalaDate(30);
const draftDay = kampalaDate(32);
const laterDay = kampalaDate(37);
const emptyDay = kampalaDate(31);

const inWords = (date: string, options: Intl.DateTimeFormatOptions) =>
  new Intl.DateTimeFormat("en-GB", { ...options, timeZone: "UTC" }).format(new Date(`${date}T00:00:00Z`)).replaceAll(",", "");
const longDay = (date: string) => inWords(date, { dateStyle: "full" });
const shortDay = (date: string) => inWords(date, { weekday: "short", day: "numeric", month: "short", year: "numeric" });

type Scene = { url: string; name: string };
type Contest = { id: string; version: number };
type Plan = { competition: string; home: string; away: string; date: string; time: string; venueId?: string };

let scene: Scene;

async function setScene(request: APIRequestContext): Promise<Scene> {
  const tenant = await ownTenant(request, "drongo-association", "Drongo Sports Association", { publicEnabled: true });
  const owner = { email: personEmail("grace.nakato", tenant.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const member = { tenantId: tenant.id };
  const headers = { "X-CSRF": "1", "X-Tenant-Id": tenant.id };
  const { variant } = await enableFirstSport(request, member);

  const send = async <T>(path: string, data: unknown, version?: number, method: "post" | "put" = "post"): Promise<T> => {
    const sent = await request[method](`/api/admin/v1/${path}`, {
      data,
      headers: version === undefined ? headers : { ...headers, "If-Match": `"${version}"` },
    });
    expect(sent.ok(), `${path}: ${sent.status()} ${await sent.text()}`).toBe(true);
    return (await sent.json()) as T;
  };

  const templates = await request.get("/api/admin/v1/ruleset-templates", { headers });
  const template = ((await templates.json()) as { items: { code: string; formats: string[]; sport: { variant: string } }[] }).items.find(
    (item) => item.sport.variant === variant && item.formats.includes("SINGLE_CONTEST"),
  )!;
  expect(template, "a template that allows a single contest").toBeDefined();

  const field = await registry(request, member, "venues", {
    name: "Seeta Hill Sports Field",
    type: "SPORTS_GROUND",
    city: "Mukono",
    timeZone: "Africa/Kampala",
    supportedVariants: [variant],
    duplicatesReviewed: false,
  });
  const teams = new Map<string, string>();
  for (const name of [
    "Bukoto Comets FC",
    "Ntinda Swifts FC",
    "Kisaasi Kestrels FC",
    "Nakawa Nomads FC",
    "Kansanga Harriers FC",
    "Kireka Kingfishers FC",
    "Kyebando Ravens FC",
    "Bunga Breakers FC",
  ]) {
    const club = await registry(request, member, "organisations", { type: "CLUB", displayName: name.replace(/ FC$/, " SC"), city: "Kampala" });
    const team = await registry(request, member, "teams", { variant, name, organisationId: club.id, genderCategory: "MEN", ageGroup: "SENIOR" });
    teams.set(name, team.id);
  }
  const comets = await readTeam(request, member, teams.get("Bukoto Comets FC")!);
  const badge = await request.put(`/api/admin/v1/teams/${comets.id}/badge`, {
    multipart: { file: { name: "bukoto-comets.png", mimeType: "image/png", buffer: placeholderPng(256) } },
    headers: { ...headers, "If-Match": `"${comets.version}"` },
  });
  expect(badge.status(), `badge: ${await badge.text()}`).toBe(200);

  const league = await send<{ id: string }>("competitions", { variant, name: "Metro League" });
  const friendlies = await send<{ id: string }>("competitions", { variant, name: "Friendlies" });
  const competitions: Record<string, string> = { league: league.id, friendlies: friendlies.id };

  /** An edition of one contest with its fixture dated, and published unless it is to stay a draft. */
  const fixture = async ({ competition, home, away, date, time, venueId }: Plan, publish = true) => {
    const editions = `competitions/${competitions[competition]}/editions`;
    const edition = await send<{ id: string }>(`${editions}/single-contest`, {
      date,
      homeTeamId: teams.get(home),
      awayTeamId: teams.get(away),
      template: { code: template.code },
      label: null,
    });
    const path = `${editions}/${edition.id}/fixtures`;
    await send(`${path}/generate`, undefined);
    const read = async () => {
      const listed = await request.get(`/api/admin/v1/${path}`, { headers });
      expect(listed.status(), await listed.text()).toBe(200);
      return ((await listed.json()) as { items: Contest[] }).items[0]!;
    };
    const draft = await read();
    await send(`${path}/${draft.id}/schedule`, { date, time, venueId: venueId ?? null }, draft.version, "put");
    if (publish) {
      await send(`${path}/publish`, { conflictsReviewed: true });
    }
    const change = async (command: string, data: Record<string, unknown>) =>
      send(`${path}/${draft.id}/${command}`, data, (await read()).version);
    return { change };
  };

  await fixture({ competition: "league", home: "Bukoto Comets FC", away: "Ntinda Swifts FC", date: day, time: "15:00", venueId: field.id });
  const postponed = await fixture({ competition: "league", home: "Kisaasi Kestrels FC", away: "Nakawa Nomads FC", date: day, time: "17:00" });
  await postponed.change("postpone", { reason: "Heavy rain", publicNote: "Ground waterlogged. A new date follows." });
  const cancelled = await fixture({ competition: "friendlies", home: "Kansanga Harriers FC", away: "Kireka Kingfishers FC", date: day, time: "11:00" });
  await cancelled.change("cancel", { reason: "No officials free", publicNote: null });
  const moved = await fixture({ competition: "friendlies", home: "Kyebando Ravens FC", away: "Bunga Breakers FC", date: kampalaDate(29), time: "10:00" });
  await moved.change("reschedule", {
    date: day,
    time: "12:30",
    venueId: null,
    reason: "The visitors travel in the morning",
    publicNote: "Later, so that the visitors can travel.",
    conflictsReviewed: true,
  });
  await fixture({ competition: "friendlies", home: "Ntinda Swifts FC", away: "Kisaasi Kestrels FC", date: draftDay, time: "16:00" }, false);
  await fixture({ competition: "friendlies", home: "Nakawa Nomads FC", away: "Bukoto Comets FC", date: laterDay, time: "16:00" });

  return { url: `http://${tenant.slug}.localhost:3000/`, name: tenant.name };
}

test.describe.configure({ mode: "serial" });

test.beforeAll(async ({ playwright }) => {
  // A tenant, its teams, and six editions made step by step.
  test.setTimeout(180_000);
  const request = await playwright.request.newContext({ baseURL: adminUrl });
  scene = await setScene(request);
  await request.dispose();
});

const cardOf = (page: Page, team: string) => page.getByRole("article").filter({ hasText: team });

async function expectDay(page: Page) {
  await expect(page.getByRole("heading", { level: 1, name: longDay(day) })).toBeVisible();
  await expect(page.getByRole("article")).toHaveCount(4);

  await expect(page.getByRole("heading", { level: 3, name: /^Metro League/ })).toHaveCount(2);
  const comets = cardOf(page, "Bukoto Comets FC");
  await expect(comets).toContainText("15:00");
  await expect(comets).toContainText("Ntinda Swifts FC");
  await expect(comets).toContainText("Seeta Hill Sports Field, Mukono");

  const postponed = cardOf(page, "Kisaasi Kestrels FC");
  await expect(postponed).toContainText(`Postponed, was ${shortDay(day).replace(/ \d{4}$/, "")}, 17:00`);
  await expect(postponed).toContainText("Ground waterlogged. A new date follows.");
  await expect(postponed).toContainText("Venue to be confirmed");
  await expect(cardOf(page, "Kansanga Harriers FC")).toContainText("Cancelled");

  const moved = cardOf(page, "Kyebando Ravens FC");
  await expect(moved).toContainText("12:30");
  await expect(moved).toContainText(`Moved from ${shortDay(kampalaDate(29)).replace(/ \d{4}$/, "")}, 10:00`);

  // What the association keeps to itself.
  for (const reason of ["Heavy rain", "No officials free", "The visitors travel in the morning"]) {
    await expect(page.getByText(reason)).toHaveCount(0);
  }
}

test.describe("without JavaScript", () => {
  test.use({ javaScriptEnabled: false });

  test("a fan finds a day's fixtures from today's page, an empty day and the form", async ({ page }) => {
    await page.goto(scene.url);
    await expect(page).toHaveTitle(scene.name);
    await expect(page.getByRole("heading", { level: 1, name: /^Today, / })).toBeVisible();
    await expect(page.getByText("No fixtures on this day.")).toBeVisible();
    await page.getByRole("link", { name: `Next fixtures: ${shortDay(day)}` }).click();
    await expect(page).toHaveTitle(`Fixtures, ${shortDay(day)} · ${scene.name}`);
    await expectDay(page);
    await expect(page.locator('meta[name="robots"]')).toHaveCount(0);

    await page.getByRole("link", { name: `Next day, ${shortDay(emptyDay)}` }).click();
    await expect(page.getByRole("heading", { level: 1, name: longDay(emptyDay) })).toBeVisible();
    await expect(page.getByRole("article")).toHaveCount(0);
    await expect(page.locator('meta[name="robots"]')).toHaveAttribute("content", /noindex/);
    // Not the draft's day.
    await expect(page.getByRole("link", { name: `Next fixtures: ${shortDay(laterDay)}` })).toBeVisible();
    await expect(page.getByRole("link", { name: `Last fixtures before: ${shortDay(day)}` })).toBeVisible();

    await page.getByLabel("Another day").fill(draftDay);
    await page.getByRole("button", { name: "Show" }).click();
    await expect(page).toHaveURL(`${scene.url}?date=${draftDay}`);
    await expect(page.getByRole("heading", { level: 1, name: longDay(draftDay) })).toBeVisible();
    await expect(page.getByRole("article")).toHaveCount(0);

    await page.getByRole("link", { name: "Today", exact: true }).click();
    await expect(page).toHaveURL(scene.url);
  });

  test("an address with a day that doesn't exist shows today", async ({ page }) => {
    const response = await page.goto(`${scene.url}?date=2027-02-30`);
    expect(response?.status()).toBe(200);
    await expect(page.getByRole("heading", { level: 1, name: /^Today, / })).toBeVisible();
  });
});

test("with JavaScript the days, the form and the badges work too", async ({ page }) => {
  await page.goto(`${scene.url}?date=${emptyDay}`);
  await page.getByRole("link", { name: `Previous day, ${shortDay(day)}` }).click();
  await expectDay(page);
  await expect(page.getByLabel("Another day")).toHaveValue(day);
  await expect
    .poll(() => cardOf(page, "Bukoto Comets FC").locator("img").evaluate((image: HTMLImageElement) => image.naturalWidth))
    .toBeGreaterThan(0);
});

test("another organisation's site shows none of them", async ({ page }) => {
  await page.goto(`http://kmsa.localhost:3000/?date=${day}`);
  await expect(page.getByRole("heading", { level: 1, name: longDay(day) })).toBeVisible();
  await expect(cardOf(page, "Ground waterlogged. A new date follows.")).toHaveCount(0);
  await expect(page.getByText("Friendlies")).toHaveCount(0);
});

test("screenshots of a day with fixtures and of an empty one", async ({ page }) => {
  for (const [name, date] of [
    ["day", day],
    ["empty-day", emptyDay],
  ] as const) {
    await page.goto(`${scene.url}?date=${date}`);
    await expect(page.getByRole("heading", { level: 1, name: longDay(date) })).toBeVisible();
    await expect(page.getByRole("article")).toHaveCount(name === "day" ? 4 : 0);
    for (const size of [phone, ...widths]) {
      await page.setViewportSize({ width: size.width, height: size.height });
      for (const colorScheme of ["light", "dark"] as const) {
        await page.emulateMedia({ colorScheme });
        await page.screenshot({
          path: `screenshots/public-${name}-${size.name}-${colorScheme}.png`,
          fullPage: true,
          animations: "disabled",
        });
      }
    }
  }
});
