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
import { linkFromEmail } from "./support/mailpit";
import { open } from "./support/pages";
import { changePerson, createPerson } from "./support/people";
import { registry } from "./support/registry";
import { addPlayer } from "./support/teamops";

// The S09 slice demo (docs/build/slices/S09-competitions-editions.md, "Demo") through the screens against the real API,
// on tenants of this run's own (KMSA's Metro Football League is seeded by competition.demo.competitions, D23):
// Oxpecker's owner creates the league in the wizard, changing two rules, and invites a competition manager; he opens
// registration (the rules freeze as version 1) and enters five teams; a team manager registers her team through its
// door, he approves it, she builds and submits her roster from the team's players with one number of her own, he
// approves it and the five others, closes registration, amends a rule (version 2, version 1 kept), runs the draw and
// publishes. Another competition's address isn't his; Waxbill's owner sees none of it. Age limits, the minors' consent
// rule, overrides, a withdrawn entrant and a membership ended after approval are shown by their tests. The sport is the
// first template's that offers a round robin and both rules are read by their labels from it, so no sport is named.

type Template = {
  code: string;
  formats: string[];
  sport: { variant: string };
  parameters: Record<string, { label: string; type: string; min: number | null; max: number | null; default: unknown }>;
};
type Member = { tenantId: string };

const teams = [
  "Ntinda Swifts FC",
  "Kisaasi Kestrels FC",
  "Bukoto Comets FC",
  "Kansanga Harriers FC",
  "Nakawa Nomads FC",
  "Kireka Kingfishers FC",
] as const;
const firstNames = ["Isaac", "Ronald", "Brian", "Henry", "Samuel", "Joseph", "Emmanuel", "Patrick", "Allan", "Derrick", "Julius"];
const lastNames = ["Okello", "Mugisha", "Kato", "Waiswa", "Ssali", "Opio", "Byaruhanga", "Tumusiime", "Ouma", "Lubega", "Mukiibi"];

/** Eleven adult players of the team, each with a number (1–9, 11, 12: 10 is Peter Ochieng's for the league) and the sport's first position; Kestrels' fourth is Peter Ochieng. */
async function squad(request: APIRequestContext, member: Member, variant: string, position: string | null, teamId: string, index: number) {
  const players: { id: string; name: string }[] = [];
  for (let i = 0; i < 11; i++) {
    const peter = index === 1 && i === 3;
    const firstName = peter ? "Peter" : firstNames[i]!;
    const lastName = peter ? "Ochieng" : lastNames[(i + index) % lastNames.length]!;
    const person = await createPerson(request, member, {
      firstName,
      lastName,
      gender: "MALE",
      nationality: "UG",
      dateOfBirth: `199${index}-0${(i % 9) + 1}-1${i % 9}`,
    });
    const athlete = await changePerson(request, member, person, "athlete-profiles", { variant, primaryPosition: position });
    await addPlayer(request, member, teamId, { personId: athlete.id, startDate: kampalaDate(-200), position, shirtNumber: String(i < 9 ? i + 1 : i + 2) });
    players.push({ id: athlete.id, name: `${firstName} ${lastName}` });
  }
  return players;
}

test("slice demo: a league set up end to end by its owner, a competition manager and a team manager; isolation", async ({
  page,
  browser,
  request,
}) => {
  // Two tenants, 66 players, three sessions and the screens' steps.
  test.setTimeout(300_000);
  const oxpecker = await ownTenant(request, "oxpecker-association", "Oxpecker Sports Association");
  const owner = { email: personEmail("grace.nakato", oxpecker.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, oxpecker.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const member = { tenantId: oxpecker.id };
  const headers = { "X-CSRF": "1", "X-Tenant-Id": oxpecker.id };
  const templates = await request.get("/api/admin/v1/ruleset-templates", { headers });
  expect(templates.status()).toBe(200);
  const template = ((await templates.json()) as { items: Template[] }).items.find(
    (item) => item.formats.includes("ROUND_ROBIN") && item.parameters["lineup.bench_max"] && item.parameters["roster.min"],
  )!;
  expect(template, "a template with a round robin, a bench size and a smallest squad").toBeDefined();
  const variant = template.sport.variant;
  const enabled = await request.post(`/api/admin/v1/tenant/sports/${variant}/enable`, { headers });
  expect(enabled.status(), "enable sport").toBeLessThan(300);
  const definition = await request.get(`/api/admin/v1/sports/${variant}`, { headers });
  const position = ((await definition.json()) as { positions: { code: string }[] }).positions[0]?.code ?? null;
  const bench = template.parameters["lineup.bench_max"]!;
  const smallest = template.parameters["roster.min"]!;
  const benchDefault = bench.default as number;

  // Already registered (as KMSA's are seeded): six senior men's teams of six clubs, eleven players each.
  // One request at a time: the other workers share the API and the app's proxy.
  const squads = new Map<string, { teamId: string; players: { id: string; name: string }[] }>();
  for (const [index, name] of teams.entries()) {
    const club = await registry(request, member, "organisations", { type: "CLUB", displayName: name.replace(/ FC$/, " SC"), city: "Kampala" });
    const team = await registry(request, member, "teams", { variant, name, organisationId: club.id, genderCategory: "MEN", ageGroup: "SENIOR" });
    squads.set(name, { teamId: team.id, players: await squad(request, member, variant, position, team.id, index) });
  }
  // Moses's other competition: one he holds no role at (the setup's, D23's Metro Women's League).
  const women = await request.post("/api/admin/v1/competitions", { headers, data: { variant, name: "Metro Women's League" } });
  expect(women.status(), `women's league: ${await women.text()}`).toBe(201);
  const womenId = ((await women.json()) as { id: string }).id;

  // Grace Nakato creates Metro Football League in the wizard: a league of two cycles, the bench and the smallest squad
  // changed, the preview read, a registration window.
  await signIn(page, owner.email, owner.password);
  await expect(page.getByRole("heading", { level: 1, name: oxpecker.name })).toBeVisible();
  await open(page, `/t/${oxpecker.slug}/competitions`);
  await page.getByRole("link", { name: "New competition" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Basics" })).toBeVisible();
  await page.getByLabel("Name", { exact: true }).fill("Metro Football League");
  await page.getByLabel("Label").fill("2027");
  await page.getByLabel("First day").fill("2027-02-06");
  await page.getByLabel("Last day").fill("2027-11-27");
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Sport" })).toBeVisible();
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Format" })).toBeVisible();
  await page.getByLabel("Format").selectOption("ROUND_ROBIN");
  await page.getByLabel("Cycles").fill("2");
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Rules" })).toBeVisible();
  await page.getByLabel(bench.label, { exact: true }).fill(String(benchDefault - 2));
  await page.getByLabel(smallest.label, { exact: true }).fill("11");
  await expect(page.getByRole("region", { name: "Preview" }).getByText("(changed)")).toHaveCount(2);
  await expect(page.getByText("Checking the rules…")).toHaveCount(0);
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Entry" })).toBeVisible();
  await page.getByLabel("Registration opens (optional)").fill("2027-01-04");
  await page.getByLabel("Registration closes (optional)").fill("2027-01-29");
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Review" })).toBeVisible();
  await page.getByRole("button", { name: "Create", exact: true }).click();
  await expect(page.getByRole("heading", { level: 1, name: "2027" })).toBeVisible();
  await expect(page.getByText("Draft", { exact: true }).first()).toBeVisible();
  await expect(page.getByRole("list", { name: "Next actions" })).toBeVisible();
  const [, , , , competitionId, , editionId] = new URL(page.url()).pathname.split("/");
  expect(competitionId && editionId).toBeTruthy();

  // She invites Moses Okello as Competition manager of Metro Football League.
  const moses = { email: personEmail("moses.okello", oxpecker.slug), password: newPassword() };
  await open(page, `/t/${oxpecker.slug}/settings/members`);
  await page.getByRole("button", { name: "Invite someone" }).click();
  const invite = page.getByRole("dialog");
  await invite.getByLabel("Email").fill(moses.email);
  await invite.getByLabel("Find a competition").fill("Metro Football");
  await invite.getByRole("button", { name: "Choose Metro Football League", exact: true }).click();
  await invite.getByRole("button", { name: "Add Competition manager — Metro Football League", exact: true }).click();
  await invite.getByRole("button", { name: "Send invitation" }).click();
  await expect(invite).toBeHidden();
  await expect(page.getByRole("row").filter({ hasText: moses.email })).toContainText("Pending");

  // Moses accepts in a session of his own and finds the league under My competitions.
  const mosesContext = await browser.newContext();
  const mosesPage = await mosesContext.newPage();
  await mosesPage.goto(await linkFromEmail(request, moses.email, "/accept-invitation"));
  await mosesPage.getByLabel("Choose a password").fill(moses.password);
  await mosesPage.getByLabel("Type it again").fill(moses.password);
  await mosesPage.getByRole("button", { name: "Create account and accept" }).click();
  await expect(mosesPage.getByRole("heading", { level: 1, name: `You've joined ${oxpecker.name}` })).toBeVisible();
  await signIn(mosesPage, moses.email, moses.password);
  const mine = mosesPage.getByRole("navigation", { name: "Workspace" }).getByRole("list", { name: "My competitions" });
  await mine.getByRole("link", { name: "Metro Football League" }).click();
  await expect(mosesPage.getByRole("heading", { level: 1, name: "Metro Football League" })).toBeVisible();
  await open(mosesPage, `/t/${oxpecker.slug}/competitions/${competitionId}/editions/${editionId}`);
  await expect(mosesPage.getByRole("heading", { level: 1, name: "2027" })).toBeVisible();

  // He opens registration: the Rules tab shows version 1, frozen, with its hash.
  await mosesPage.getByRole("button", { name: "Open registration" }).click();
  await mosesPage.getByRole("dialog").getByRole("button", { name: "Open registration" }).click();
  await expect(mosesPage.getByRole("dialog")).toHaveCount(0);
  await expect(mosesPage.getByRole("button", { name: "Close registration" })).toBeVisible();
  await mosesPage.getByRole("tab", { name: "Rules" }).click();
  await expect(mosesPage.getByRole("heading", { name: "Version 1 (current)" })).toBeVisible();
  await expect(mosesPage.getByText(/^Frozen: a change is an amendment/)).toBeVisible();
  await expect(mosesPage.getByText("Content hash")).toBeVisible();

  // He enters five teams directly.
  await mosesPage.getByRole("tab", { name: "Entrants & registrations" }).click();
  for (const [count, name] of teams.filter((team) => team !== "Kisaasi Kestrels FC").entries()) {
    await mosesPage.getByRole("button", { name: "Enter a team" }).click();
    const enter = mosesPage.getByRole("dialog");
    await enter.getByLabel("Find a team").fill(name.split(" ")[0]!);
    await enter.getByRole("button", { name: `Choose ${name}` }).click();
    await enter.getByRole("button", { name: "Enter team" }).click();
    await expect(enter).toHaveCount(0);
    await expect(mosesPage.getByRole("heading", { level: 3, name: `Entrants (${count + 1})` })).toBeVisible();
  }

  // Their teams build and submit their rosters (the setup's, through the API as the owner: eleven players each).
  const rostersPath = `/api/admin/v1/competitions/${competitionId}/editions/${editionId}/rosters`;
  await signInByApi(request, owner.email, owner.password);
  type RosterItem = { id: string; team: { id: string; name: string } };
  const listed = (await (await request.get(rostersPath, { headers })).json()) as { items: RosterItem[] };
  expect(listed.items).toHaveLength(5);
  for (const roster of listed.items) {
    for (const player of squads.get(roster.team.name)!.players) {
      const added = await request.post(`${rostersPath}/${roster.id}/entries`, { headers, data: { personId: player.id } });
      expect(added.status(), `entry: ${await added.text()}`).toBe(200);
    }
    const submitted = await request.post(`${rostersPath}/${roster.id}/submit`, { headers, data: {} });
    expect(submitted.status(), `submit: ${await submitted.text()}`).toBe(200);
  }

  // Joan Nansubuga, team manager of Kisaasi Kestrels FC Senior Men, registers her team through its door.
  const kestrels = squads.get("Kisaasi Kestrels FC")!;
  const joan = { email: personEmail("joan.nansubuga", oxpecker.slug), password: newPassword() };
  await acceptByApi(
    request,
    await inviteMember(request, { ...owner, tenantId: oxpecker.id }, joan.email, [
      { code: "TEAM_MANAGER", scopeType: "TEAM", scopeId: kestrels.teamId },
    ]),
    joan.password,
  );
  const joanContext = await browser.newContext();
  const joanPage = await joanContext.newPage();
  await signIn(joanPage, joan.email, joan.password);
  const myTeams = joanPage.getByRole("navigation", { name: "Workspace" }).getByRole("list", { name: "My teams" });
  await myTeams.getByRole("link", { name: "Kisaasi Kestrels FC Senior Men", exact: true }).click();
  await expect(joanPage.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC" })).toBeVisible();
  await joanPage.getByRole("tab", { name: "Competitions & Rosters" }).click();
  await expect(joanPage.getByRole("heading", { level: 3, name: "Open for registration (1)" })).toBeVisible();
  await joanPage.getByRole("button", { name: "Register for Metro Football League 2027" }).click();
  await joanPage.getByRole("dialog").getByRole("button", { name: "Register" }).click();
  await expect(joanPage.getByRole("dialog")).toHaveCount(0);
  await expect(joanPage.getByText("Registered: submitted")).toBeVisible();

  // Moses approves it: six entrants.
  await open(mosesPage, `/t/${oxpecker.slug}/competitions/${competitionId}/editions/${editionId}?tab=entrants`);
  await mosesPage.getByRole("button", { name: "Kisaasi Kestrels FC's registration" }).click();
  await mosesPage.getByRole("menuitem", { name: "Approve" }).click();
  await mosesPage.getByRole("dialog").getByRole("button", { name: "Approve" }).click();
  await expect(mosesPage.getByRole("heading", { level: 3, name: "Entrants (6)" })).toBeVisible();

  // Joan builds the roster from the team's players, their numbers from the memberships; Peter Ochieng wears 10 here.
  await open(joanPage, `/t/${oxpecker.slug}/teams/${kestrels.teamId}?tab=competitions`);
  await expect(joanPage.getByRole("heading", { level: 3, name: "Entries (1)" })).toBeVisible();
  await joanPage.getByRole("link", { name: "Draft, 0 entries: Metro Football League 2027 roster" }).click();
  await expect(joanPage.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC: roster" })).toBeVisible();
  await joanPage.getByRole("button", { name: "Add players" }).click();
  const add = joanPage.getByRole("dialog");
  for (const player of kestrels.players) {
    await add.getByLabel(new RegExp(`^${player.name}`)).check();
    if (player.name === "Peter Ochieng") await add.getByLabel("Shirt number (optional)").fill("10");
    await add.getByRole("button", { name: "Add to roster" }).click();
    await expect(add.getByRole("status")).toHaveText(`${player.name} added to Kisaasi Kestrels FC's roster.`);
  }
  await joanPage.keyboard.press("Escape");
  await expect(joanPage.getByRole("heading", { level: 2, name: "Entries (11)" })).toBeVisible();
  await expect(joanPage.getByRole("row").filter({ hasText: "Peter Ochieng" })).toContainText("10");
  await expect(joanPage.getByRole("row").filter({ hasText: kestrels.players[0]!.name })).toContainText("1");
  await joanPage.getByRole("button", { name: "Submit roster" }).click();
  await joanPage.getByRole("dialog").getByRole("button", { name: "Submit" }).click();
  await expect(joanPage.getByRole("dialog")).toHaveCount(0);
  await expect(joanPage.getByRole("button", { name: "Submit roster" })).toHaveCount(0);

  // Moses approves the six rosters.
  await mosesPage.getByRole("tab", { name: "Rosters" }).click();
  await expect(mosesPage.getByRole("heading", { level: 3, name: "Rosters (6)" })).toBeVisible();
  for (const name of teams) {
    await mosesPage.getByRole("tabpanel").getByRole("link", { name }).first().click();
    await expect(mosesPage.getByRole("heading", { level: 1, name: `${name}: roster` })).toBeVisible();
    await expect(mosesPage.getByRole("heading", { level: 2, name: "Entries (11)" })).toBeVisible();
    await mosesPage.getByRole("button", { name: "Approve", exact: true }).click();
    await mosesPage.getByRole("dialog").getByRole("button", { name: "Approve" }).click();
    await expect(mosesPage.getByRole("dialog")).toHaveCount(0);
    await expect(mosesPage.getByRole("button", { name: "Approve", exact: true })).toHaveCount(0);
    await mosesPage.getByRole("link", { name: "2027: rosters" }).click();
    await expect(mosesPage.getByRole("heading", { level: 3, name: "Rosters (6)" })).toBeVisible();
  }

  // He closes registration and amends the bench back with the board's reason: version 2, version 1 kept.
  await mosesPage.getByRole("button", { name: "Close registration" }).click();
  await mosesPage.getByRole("dialog").getByRole("button", { name: "Close registration" }).click();
  await expect(mosesPage.getByRole("dialog")).toHaveCount(0);
  await mosesPage.getByRole("tab", { name: "Rules" }).click();
  await mosesPage.getByRole("button", { name: "Amend rules" }).click();
  const amend = mosesPage.getByRole("dialog");
  await amend.getByLabel(bench.label, { exact: true }).fill(String(benchDefault));
  await expect(amend.getByRole("list", { name: "Changes in version 2" })).toContainText(bench.label);
  await amend.getByLabel("Reason").fill("Board decision, 12 January");
  await amend.getByRole("button", { name: "Save version 2" }).click();
  await expect(amend).toHaveCount(0);
  await expect(mosesPage.getByRole("heading", { name: "Version 2 (current)" })).toBeVisible();
  const earlier = mosesPage.getByRole("list", { name: "Earlier versions" });
  await expect(earlier).toContainText(bench.label);
  await expect(earlier.getByText(/^Version 1 · from /)).toBeVisible();
  await expect(earlier.getByText("The draft's rules, frozen as version 1")).toBeVisible();

  // Structure → Run the draw (at random; the seed is shown) → ten rounds of three pairings → Publish.
  await mosesPage.getByRole("tab", { name: "Structure" }).click();
  await expect(mosesPage.getByRole("heading", { name: "Not drawn" })).toBeVisible();
  await mosesPage.getByRole("tabpanel").getByRole("button", { name: "Run the draw" }).click();
  await mosesPage.getByRole("dialog").getByRole("button", { name: "Run the draw" }).click();
  await expect(mosesPage.getByRole("dialog")).toHaveCount(0);
  await expect(mosesPage.getByRole("heading", { name: "Drawn, not published" })).toBeVisible();
  await expect(mosesPage.getByText("At random, with a seed that is kept")).toBeVisible();
  await expect(mosesPage.getByText("Seed", { exact: true })).toBeVisible();
  const rounds = mosesPage.getByRole("list", { name: /^Rounds of / });
  await expect(rounds.locator(":scope > li")).toHaveCount(10);
  for (const round of await rounds.locator(":scope > li").all()) {
    await expect(round.getByRole("listitem")).toHaveCount(3);
  }
  await mosesPage.getByRole("tabpanel").getByRole("button", { name: "Publish" }).click();
  await mosesPage.getByRole("dialog").getByRole("button", { name: "Publish" }).click();
  await expect(mosesPage.getByRole("dialog")).toHaveCount(0);
  await expect(mosesPage.getByRole("heading", { name: "Published", exact: true })).toBeVisible();

  // Metro Women's League's address isn't his.
  await open(mosesPage, `/t/${oxpecker.slug}/competitions/${womenId}`);
  await expect(mosesPage.getByText("You can't open this page")).toBeVisible();
  await mosesContext.close();
  await joanContext.close();

  // Waxbill Schools' owner sees none of it: no competitions, and Oxpecker's league isn't found by ID.
  const waxbill = await ownTenant(request, "waxbill-schools", "Waxbill Schools Sports Circle");
  const agnes = { email: personEmail("agnes.namutebi", waxbill.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, waxbill.id, agnes.email), agnes.password);
  const waxbillContext = await browser.newContext();
  const waxbillPage = await waxbillContext.newPage();
  await signIn(waxbillPage, agnes.email, agnes.password);
  await expect(waxbillPage.getByRole("heading", { level: 1, name: waxbill.name })).toBeVisible();
  await open(waxbillPage, `/t/${waxbill.slug}/competitions`);
  await expect(waxbillPage.getByText("No competitions yet")).toBeVisible();
  await expect(waxbillPage.getByText("Metro Football League")).toHaveCount(0);
  for (const [path, code] of [
    [`competitions/${competitionId}`, "COMPETITION_NOT_FOUND"],
    [`competitions/${competitionId}/editions/${editionId}/structure`, "EDITION_NOT_FOUND"],
  ] as const) {
    const notFound = await waxbillContext.request.get(`/api/admin/v1/${path}`, { headers: { "X-Tenant-Id": waxbill.id } });
    expect(notFound.status(), path).toBe(404);
    expect(await notFound.json()).toMatchObject({ code });
  }
  await waxbillContext.close();

  // The audit trail, read as the platform administrator: the amendment's reason and the draw.
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  await auditEntries(request, { tenantId: oxpecker.id, action: "edition.rules.amend" }, [
    (entry) => entry.outcome === "SUCCESS" && entry.reason === "Board decision, 12 January",
  ]);
  await auditEntries(request, { tenantId: oxpecker.id, action: "stage.draw.run" }, [(entry) => entry.outcome === "SUCCESS"]);
});
