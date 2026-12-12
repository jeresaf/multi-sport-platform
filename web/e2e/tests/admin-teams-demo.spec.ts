import { expect, test } from "@playwright/test";
import { auditEntries, myUserId } from "./support/audit";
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
import { changePerson, createPerson, enableFirstSport, type NewPerson } from "./support/people";
import { registry } from "./support/registry";
import { addPlayer, addStaff } from "./support/teamops";

// The S08 slice demo (docs/build/slices/S08-team-operations.md, "Demo") through the screens against the real API, on
// tenants of this run's own (KMSA and ELSSC stay the manual demo, seeded by teamops.demo.memberships): Mannikin's
// registrar opens a team's staff and players, adds a player who plays elsewhere (the move ends that membership; the
// number another player wears is refused, as built the conflict comes first), and quick-creates a twin past the
// duplicate review; the owner invites a team manager, who sees only her team, adds a physiotherapist, suspends a
// player and can't open another team. Whydah's owner sees none of it. The audit trail keeps the reasons. The
// concurrency policy, loans, the shirt-number warning mode and a team manager's denials are shown by their tests. The
// sport is the first enabled one, so the test names no sport.

test("slice demo: staff and players, a move, a twin, a team manager on her own team, isolation", async ({
  page,
  browser,
  request,
}) => {
  // Two tenants, a team manager's own session, the screens' steps and the audit trail's polls.
  test.slow();
  const mannikin = await ownTenant(request, "mannikin-association", "Mannikin Sports Association");
  const owner = { email: personEmail("grace.nakato", mannikin.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, mannikin.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const member = { tenantId: mannikin.id };
  const sport = await enableFirstSport(request, member);
  expect(sport.labels.position, "the first enabled sport has a position").toBeTruthy();
  const position = sport.positions[0]!;
  const definitionRead = await request.get(`/api/admin/v1/sports/${sport.variant}`, { headers: { "X-Tenant-Id": mannikin.id } });
  expect(definitionRead.status()).toBe(200);
  const definition = (await definitionRead.json()) as { staffRoles: Array<{ code: string; label: string }> };
  // Charles's role is the definition's first, Florence's another (a physiotherapist in the manual demo).
  const headCoach = definition.staffRoles[0]!;
  const physio = definition.staffRoles.at(-1)!;
  expect(physio.code).not.toBe(headCoach.code);

  // Already registered (as registry.demo.* and teamops.demo.memberships seed KMSA): four teams of three clubs; John
  // Ssekandi wearing 9 for Ntinda Swifts, coached by Charles Mwesigwa; Peter Ochieng at Kisaasi Kestrels; Peter Ochieng
  // Okot, born the same day, at Bukoto Comets; Mariam Nankya; Florence Akurut, with no team.
  const team = async (club: string, name: string, genderCategory: string) => {
    const organisation = await registry(request, member, "organisations", { type: "CLUB", displayName: club, city: "Kampala" });
    return registry(request, member, "teams", {
      variant: sport.variant,
      name,
      organisationId: organisation.id,
      genderCategory,
      ageGroup: "SENIOR",
    });
  };
  const ntinda = await team("Ntinda Swifts SC", "Ntinda Swifts FC", "MEN");
  const kisaasiClub = await registry(request, member, "organisations", { type: "CLUB", displayName: "Kisaasi Kestrels SC", city: "Kampala" });
  const kestrels = await registry(request, member, "teams", {
    variant: sport.variant,
    name: "Kisaasi Kestrels FC",
    organisationId: kisaasiClub.id,
    genderCategory: "MEN",
    ageGroup: "SENIOR",
  });
  const kestrelsWomen = await registry(request, member, "teams", {
    variant: sport.variant,
    name: "Kisaasi Kestrels FC",
    organisationId: kisaasiClub.id,
    genderCategory: "WOMEN",
    ageGroup: "SENIOR",
  });
  const comets = await team("Bukoto Comets SC", "Bukoto Comets FC", "MEN");

  const athlete = async (person: NewPerson) =>
    changePerson(request, member, await createPerson(request, member, { nationality: "UG", ...person }), "athlete-profiles", {
      variant: sport.variant,
      primaryPosition: position,
    });
  const staffer = async (person: NewPerson, role: string) =>
    changePerson(request, member, await createPerson(request, member, { nationality: "UG", ...person }), "staff-profiles", {
      capabilities: [{ variant: sport.variant, role }],
    });
  const since = kampalaDate(-120);
  const john = await athlete({ firstName: "John", lastName: "Ssekandi", gender: "MALE", dateOfBirth: "1998-08-21" });
  await addPlayer(request, member, ntinda.id, { personId: john.id, startDate: since, position, shirtNumber: "9" });
  const peter = await athlete({ firstName: "Peter", lastName: "Ochieng", gender: "MALE", dateOfBirth: "2000-11-23" });
  await addPlayer(request, member, kestrels.id, { personId: peter.id, startDate: since });
  const okot = await athlete({
    firstName: "Peter",
    middleName: "Ochieng",
    lastName: "Okot",
    displayName: "Peter Ochieng Okot",
    gender: "MALE",
    dateOfBirth: "2000-11-23",
  });
  await addPlayer(request, member, comets.id, { personId: okot.id, startDate: since });
  await athlete({ firstName: "Mariam", lastName: "Nankya", gender: "FEMALE", dateOfBirth: "2003-07-19" });
  const charles = await staffer({ firstName: "Charles", lastName: "Mwesigwa", gender: "MALE", dateOfBirth: "1978-03-09" }, headCoach.code);
  await addStaff(request, member, ntinda.id, { personId: charles.id, role: headCoach.code, startDate: since });
  await staffer({ firstName: "Florence", lastName: "Akurut", gender: "FEMALE", dateOfBirth: "1985-10-21" }, physio.code);

  const registrar = { email: personEmail("brian.ssemakula", mannikin.slug), password: newPassword() };
  await acceptByApi(
    request,
    await inviteMember(request, { ...owner, tenantId: mannikin.id }, registrar.email, ["REGISTRAR"]),
    registrar.password,
  );
  await signIn(page, registrar.email, registrar.password);
  await expect(page.getByRole("heading", { level: 1, name: mannikin.name })).toBeVisible();
  const workspace = page.getByRole("navigation", { name: "Workspace" });

  // Teams → Ntinda Swifts FC Senior Men → Staff: Charles Mwesigwa is head coach.
  await workspace.getByRole("link", { name: "Teams" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Teams" })).toBeVisible();
  await page.getByRole("link", { name: "Ntinda Swifts FC" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Ntinda Swifts FC" })).toBeVisible();
  await page.getByRole("tab", { name: "Staff" }).click();
  await expect(page.getByRole("button", { name: `Change Charles Mwesigwa's assignment as ${headCoach.label}` })).toBeVisible();

  // Players: John Ssekandi wears 9, with his position named from the definition.
  await page.getByRole("tab", { name: "Players" }).click();
  const johnRow = page.getByRole("row").filter({ has: page.getByRole("link", { name: "John Ssekandi" }) });
  await expect(johnRow).toHaveText(/^9/);
  await expect(johnRow).toContainText(sport.labels.position!);

  // Add player: "Peter Ochieng" finds both Peters, each with a birth year and current team.
  await page.getByRole("link", { name: "Add player" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Add player" })).toBeVisible();
  await expect(page.locator("html[data-hydrated]")).toBeAttached();
  await page.getByLabel("Find a person").fill("Peter Ochieng");
  await expect(page.getByRole("button", { name: "Choose Peter Ochieng", exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Choose Peter Ochieng Okot" })).toBeVisible();
  await expect(page.getByText(/^Born 2000 · Kisaasi Kestrels FC Senior Men since /)).toBeVisible();
  await expect(page.getByText(/^Born 2000 · Bukoto Comets FC Senior Men since /)).toBeVisible();

  // He picks Peter Ochieng Okot and 9. As built the membership in the way comes first: he ends it ("Transferred
  // out"), then the number is refused (John wears 9) and he picks 15; the move he chose is kept.
  await page.getByRole("button", { name: "Choose Peter Ochieng Okot" }).click();
  await page.getByLabel("Shirt number (optional)").fill("9");
  await page.getByRole("button", { name: "Add player" }).click();
  const move = page.getByRole("region", { name: "Peter Ochieng Okot plays for Bukoto Comets FC Senior Men" });
  await expect(move).toBeVisible();
  await move.getByLabel("Why that membership ends").selectOption("TRANSFERRED_OUT");
  await move.getByRole("button", { name: "End it and add here" }).click();
  await expect(page.getByText("John Ssekandi wears 9. Choose another number, or none.")).toBeVisible();
  await page.getByLabel("Shirt number (optional)").fill("15");
  await page.getByRole("button", { name: "Add player" }).click();
  await page.waitForURL(/tab=players/);
  await expect(page.getByRole("row").filter({ hasText: "Peter Ochieng Okot" }).filter({ hasText: /^15/ })).toBeVisible();

  // Bukoto Comets' Players tab lists him under Past players, transferred out; his Teams & history shows both teams.
  await open(page, `/t/${mannikin.slug}/teams/${comets.id}?tab=players`);
  const past = page.getByRole("heading", { name: "Past players" }).locator("xpath=ancestor::section[1]");
  await expect(past.getByRole("row").filter({ hasText: "Peter Ochieng Okot" })).toContainText("Transferred out");
  await open(page, `/t/${mannikin.slug}/people/${okot.id}?tab=teams`);
  const asPlayer = page.getByRole("heading", { name: "As a player", exact: true }).locator("xpath=ancestor::section[1]");
  await expect(asPlayer.getByRole("row").filter({ hasText: "Bukoto Comets FC Senior Men" })).toContainText("Transferred out");
  await expect(asPlayer.getByRole("row").filter({ hasText: "Ntinda Swifts FC Senior Men" })).toBeVisible();

  // Kisaasi Kestrels FC Women → Add player: Shamim Nankya, quick-created; the review shows her twin Mariam as possibly
  // the same person; he continues with a reason and adds her athlete profile, and she joins.
  await open(page, `/t/${mannikin.slug}/teams/${kestrelsWomen.id}/players/new`);
  await expect(page.getByRole("heading", { level: 1, name: "Add player" })).toBeVisible();
  await expect(page.locator("html[data-hydrated]")).toBeAttached();
  await page.getByLabel("Find a person").fill("Shamim Nankya");
  await page.getByRole("button", { name: "Add “Shamim Nankya” as a new person" }).click();
  await expect(page.getByRole("heading", { name: "Who are you adding?" })).toBeVisible();
  await page.getByRole("button", { name: "Continue" }).click();
  await expect(page.getByRole("heading", { name: "Their details" })).toBeVisible();
  await page.getByLabel("Gender").selectOption("FEMALE");
  await page.getByLabel("Date of birth (optional)").fill("2003-07-19");
  await page.getByLabel("Nationality", { exact: true }).selectOption("UG");
  await page.getByRole("button", { name: "Check and add" }).click();
  const candidates = page.getByRole("list", { name: "People who may match" });
  await expect(candidates.getByText("Possibly the same person")).toBeVisible();
  await expect(candidates.getByRole("link", { name: "Open Mariam Nankya" })).toBeVisible();
  await page.getByLabel("Why is Shamim Nankya a different person?").fill("Twin sister, different first name");
  await page.getByRole("button", { name: "Add as a new person" }).click();
  await expect(page.getByRole("heading", { name: "Their athlete profile" })).toBeVisible();
  await page.getByRole("button", { name: "Add profile and continue" }).click();
  await expect(page.getByText(/Shamim Nankya is in the registry with an athlete profile/)).toBeVisible();
  await page.getByRole("button", { name: "Add player" }).click();
  await page.waitForURL(/tab=players/);
  await expect(page.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Shamim Nankya" })).toBeVisible();

  // Grace Nakato, the owner, invites Joan Nansubuga as Team manager of Kisaasi Kestrels FC Senior Men.
  const seniorMen = "Kisaasi Kestrels FC Senior Men";
  const joan = { email: personEmail("joan.nansubuga", mannikin.slug), password: newPassword() };
  await page.context().clearCookies();
  await signIn(page, owner.email, owner.password);
  await expect(page.getByRole("heading", { level: 1, name: mannikin.name })).toBeVisible();
  await open(page, `/t/${mannikin.slug}/settings/members`);
  await page.getByRole("button", { name: "Invite someone" }).click();
  const invite = page.getByRole("dialog");
  await invite.getByLabel("Email").fill(joan.email);
  await invite.getByLabel("Find a team").fill("Kestrels");
  await invite.getByRole("button", { name: `Choose ${seniorMen}`, exact: true }).click();
  await invite.getByRole("button", { name: `Add Team manager — ${seniorMen}`, exact: true }).click();
  await invite.getByRole("button", { name: "Send invitation" }).click();
  await expect(invite).toBeHidden();
  const joanRow = page.getByRole("row").filter({ hasText: joan.email });
  await expect(joanRow).toContainText("Pending");

  // Joan accepts by the emailed link, in a session of her own, and signs in: she sees only My teams with her team.
  const joanContext = await browser.newContext();
  const joanPage = await joanContext.newPage();
  await joanPage.goto(await linkFromEmail(request, joan.email, "/accept-invitation"));
  await expect(joanPage.getByText(`You're invited as Team manager for ${seniorMen}.`, { exact: false })).toBeVisible();
  await joanPage.getByLabel("Choose a password").fill(joan.password);
  await joanPage.getByLabel("Type it again").fill(joan.password);
  await joanPage.getByRole("button", { name: "Create account and accept" }).click();
  await expect(joanPage.getByRole("heading", { level: 1, name: `You've joined ${mannikin.name}` })).toBeVisible();
  await signIn(joanPage, joan.email, joan.password);
  const joanWorkspace = joanPage.getByRole("navigation", { name: "Workspace" });
  const myTeams = joanWorkspace.getByRole("list", { name: "My teams" });
  await expect(myTeams.getByRole("link")).toHaveCount(1);
  await expect(myTeams.getByRole("link", { name: seniorMen, exact: true })).toBeVisible();
  const joanId = await myUserId(joanContext.request);
  await expect(joanWorkspace.getByRole("link", { name: "Teams", exact: true })).toHaveCount(0);

  // She adds Florence Akurut to her team's staff as physiotherapist.
  await myTeams.getByRole("link", { name: seniorMen, exact: true }).click();
  await expect(joanPage.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC" })).toBeVisible();
  await joanPage.getByRole("tab", { name: "Staff" }).click();
  await joanPage.getByRole("link", { name: "Add staff" }).click();
  await expect(joanPage.getByRole("heading", { level: 1, name: "Add staff" })).toBeVisible();
  await expect(joanPage.locator("html[data-hydrated]")).toBeAttached();
  await joanPage.getByLabel("Role", { exact: true }).selectOption(physio.code);
  await joanPage.getByLabel("Find a person").fill("Florence Akurut");
  await joanPage.getByRole("button", { name: "Choose Florence Akurut" }).click();
  await joanPage.getByRole("button", { name: "Add staff" }).click();
  await joanPage.waitForURL(/tab=staff/);
  await expect(joanPage.getByRole("button", { name: `Change Florence Akurut's assignment as ${physio.label}` })).toBeVisible();

  // She suspends Peter Ochieng's membership: registration fee unpaid.
  await joanPage.getByRole("tab", { name: "Players" }).click();
  await joanPage.getByRole("button", { name: "Change Peter Ochieng's membership" }).click();
  await joanPage.getByRole("menuitem", { name: "Suspend" }).click();
  const suspend = joanPage.getByRole("dialog");
  await suspend.getByLabel("Reason").fill("Registration fee unpaid");
  await suspend.getByRole("button", { name: "Suspend" }).click();
  await expect(suspend).toBeHidden();
  // His name is plain text to her: a team manager doesn't read people (`person.read`, Q65).
  await expect(
    joanPage.getByRole("row").filter({ has: joanPage.getByRole("rowheader", { name: "Peter Ochieng", exact: true }) }),
  ).toContainText("Suspended");

  // Ntinda Swifts FC Senior Men's address isn't hers.
  await open(joanPage, `/t/${mannikin.slug}/teams/${ntinda.id}`);
  await expect(joanPage.getByText("You can't open this page")).toBeVisible();
  await joanContext.close();

  // Whydah Schools' owner sees none of it: no teams, and Mannikin's team, players and staff are not found by ID.
  const whydah = await ownTenant(request, "whydah-schools", "Whydah Schools Sports Circle");
  const whydahOwner = { email: personEmail("agnes.namutebi", whydah.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, whydah.id, whydahOwner.email), whydahOwner.password);
  const whydahContext = await browser.newContext();
  const whydahPage = await whydahContext.newPage();
  await signIn(whydahPage, whydahOwner.email, whydahOwner.password);
  await expect(whydahPage.getByRole("heading", { level: 1, name: whydah.name })).toBeVisible();
  await open(whydahPage, `/t/${whydah.slug}/teams`);
  await expect(whydahPage.getByText("No teams yet", { exact: true })).toBeVisible();
  for (const [path, code] of [
    [`teams/${kestrels.id}`, "TEAM_NOT_FOUND"],
    [`teams/${kestrels.id}/player-memberships`, "PLAYER_MEMBERSHIP_TEAM_NOT_FOUND"],
    [`teams/${kestrels.id}/staff-assignments`, "STAFF_ASSIGNMENT_TEAM_NOT_FOUND"],
  ]) {
    const notFound = await whydahContext.request.get(`/api/admin/v1/${path}`, { headers: { "X-Tenant-Id": whydah.id } });
    expect(notFound.status(), path).toBe(404);
    expect(await notFound.json()).toMatchObject({ code });
  }
  await whydahContext.close();

  // The move as the API reads it: the membership of Bukoto Comets ended "Transferred out", one of Ntinda Swifts open.
  await signInByApi(request, owner.email, owner.password);
  const history = await request.get(`/api/admin/v1/people/${okot.id}/player-memberships`, {
    headers: { "X-Tenant-Id": mannikin.id },
  });
  expect(history.status()).toBe(200);
  type Membership = { id: string; team: { id: string }; endDate: string | null; endReason: string | null };
  const { items } = (await history.json()) as { items: Membership[] };
  // It ended the day before the move: the new membership starts on the tenant's today.
  expect(items.find((item) => item.team.id === comets.id)).toMatchObject({
    endReason: "TRANSFERRED_OUT",
    endDate: kampalaDate(-1),
  });
  const moved = items.find((item) => item.team.id === ntinda.id && item.endDate === null)!;
  expect(moved).toBeDefined();

  // The audit trail, read as the platform administrator: the move, Joan's staff add, the duplicate decision's reason
  // and the suspension's reason.
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  await auditEntries(request, { tenantId: mannikin.id, action: "player_membership.create" }, [
    (entry) => entry.entityId === moved.id && entry.outcome === "SUCCESS",
  ]);
  await auditEntries(request, { tenantId: mannikin.id, action: "staff_assignment.create" }, [
    (entry) => entry.outcome === "SUCCESS" && entry.actorId === joanId,
  ]);
  await auditEntries(request, { tenantId: mannikin.id, action: "person.create" }, [
    (entry) => entry.outcome === "SUCCESS" && entry.reason === "Twin sister, different first name",
  ]);
  await auditEntries(request, { tenantId: mannikin.id, action: "player_membership.suspend" }, [
    (entry) => entry.outcome === "SUCCESS" && entry.reason === "Registration fee unpaid",
  ]);
});
