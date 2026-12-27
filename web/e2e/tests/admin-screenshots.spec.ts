import { expect, test, type Page } from "@playwright/test";
import {
  acceptByApi,
  createTenant,
  inviteMember,
  inviteOwnerOf,
  newPassword,
  ownTenant,
  personEmail,
  platformAdmin,
  signIn,
  signInByApi,
  suspendTenant,
  tenantId,
} from "./support/accounts";
import { changePerson, createPerson, enableFirstSport, placeholderPng, setPhoto } from "./support/people";
import { open } from "./support/pages";
import { phone, shoot, widths } from "./support/screenshots";

// A screen still reading its data (`Loading`, a polite status).
const loading = (page: Page) => page.getByRole("status").filter({ hasText: "Loading" });

test("screenshots of the signed-out pages", async ({ page, request }) => {
  await open(page, "/sign-in");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page.getByText("Enter your email address.")).toBeVisible();
  await shoot(page, "sign-in-errors", [phone, ...widths]);

  await open(page, "/forgot-password");
  await expect(page.getByRole("heading", { level: 1, name: "Forgot your password?" })).toBeVisible();
  await shoot(page, "forgot-password", [phone, ...widths]);

  // A tenant of this run's own (S06-T7a): a pending invitation takes a staff seat.
  const tenant = await ownTenant(request, "musizi-athletics", "Musizi Athletics Club");
  await page.goto(await inviteOwnerOf(request, tenant.id, personEmail("daniel.kato", tenant.slug)));
  await expect(page.getByLabel("Choose a password")).toBeVisible();
  await shoot(page, "accept-invitation", [phone, ...widths]);
});

test("screenshots of the platform console", async ({ page }) => {
  await signIn(page, platformAdmin.email, platformAdmin.password);
  await expect(page.getByRole("heading", { level: 1, name: "Platform console" })).toBeVisible();
  await shoot(page, "platform-console", [phone, ...widths]);

  await page.getByRole("button", { name: /^Account menu: / }).click();
  await expect(page.getByRole("menuitem", { name: "Sign out" })).toBeVisible();
  await shoot(page, "user-menu", widths);
  await page.keyboard.press("Escape");

  await page.goto("/platform/plans");
  await expect(page.getByRole("columnheader", { name: "Pro" })).toBeVisible();
  await shoot(page, "plans", [phone, ...widths]);

  // Screens that come later answer "not available yet".
  await page.goto("/platform/diagnostics");
  await expect(page.getByText("This screen isn't available yet.")).toBeVisible();
  await shoot(page, "not-available", widths);
});

test("screenshots of the platform console's sport configuration", async ({ page }) => {
  await signIn(page, platformAdmin.email, platformAdmin.password);
  await expect(page.getByRole("heading", { level: 1, name: "Platform console" })).toBeVisible();
  // The console's own entries (S05 D17), below Plans; the pages link within the console.
  await page.getByRole("link", { name: "Sports" }).first().click();
  await expect(page).toHaveURL(/\/platform\/sports$/);
  await expect(page.getByRole("heading", { level: 1, name: "Sports" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "platform-sports", [phone, ...widths]);

  await page.getByRole("table").getByRole("link").first().click();
  await expect(page).toHaveURL(/\/platform\/sports\/[^/]+$/);
  await expect(page.getByRole("tab", { name: "Overview", selected: true })).toBeVisible();
  // The console has no time zone: its dates are in UTC and say so.
  await expect(page.getByText(/published .* \(UTC\)/)).toBeVisible();
  await shoot(page, "platform-sport-overview", [phone, ...widths]);
  await page.getByRole("tab", { name: "Scorer pad" }).click();
  await expect(page.getByRole("tab", { name: "Scorer pad", selected: true })).toBeVisible();
  await shoot(page, "platform-sport-scorer-pad", [phone, ...widths]);

  await page.getByRole("link", { name: "Formats" }).first().click();
  await expect(page.getByRole("heading", { level: 1, name: "Formats" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "platform-formats", [phone, ...widths]);

  await page.getByRole("table").getByRole("link", { name: "League (round robin)" }).click();
  await expect(page).toHaveURL(/\/platform\/formats\/[^/]+$/);
  await expect(page.getByRole("heading", { level: 2, name: "Parameters" })).toBeVisible();
  await shoot(page, "platform-format", [phone, ...widths]);

  await page.getByRole("link", { name: "Rules templates" }).first().click();
  await expect(page.getByRole("heading", { level: 1, name: "Rules templates" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "platform-rules-templates", [phone, ...widths]);

  await page.getByRole("table").getByRole("link").first().click();
  await expect(page).toHaveURL(/\/platform\/rules-templates\/[^/]+$/);
  await expect(page.getByRole("heading", { level: 2, name: "Tiebreakers" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "platform-rules-template", [phone, ...widths]);
});

test("screenshots of the platform console's tenants", async ({ page, request }) => {
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  const kmsa = await tenantId(request, "kmsa");
  await signIn(page, platformAdmin.email, platformAdmin.password);
  await expect(page.getByRole("heading", { level: 1, name: "Platform console" })).toBeVisible();

  await page.goto("/platform/tenants");
  await expect(page.getByRole("heading", { level: 1, name: "Tenants" })).toBeVisible();
  await expect(page.getByRole("row").nth(1)).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "tenants", [phone, ...widths]);

  await page.getByRole("button", { name: "New tenant" }).click();
  const create = page.getByRole("dialog");
  await expect(create.getByRole("option", { name: "Uganda", exact: true })).toBeAttached();
  await create.getByRole("button", { name: "Create tenant" }).click();
  await expect(create.getByText("Choose a country.")).toBeVisible();
  await shoot(page, "tenant-create", [phone, ...widths]);
  await page.keyboard.press("Escape");

  await page.goto(`/platform/tenants/${kmsa}`);
  await expect(page.getByRole("heading", { level: 1, name: "Kampala Metro Sports Association" })).toBeVisible();
  await expect(page.getByText("Uganda")).toBeVisible();
  // With its Subscription panel (S04-T4a): the demo period on STANDARD.
  await expect(page.getByRole("heading", { name: "Current period" })).toBeVisible();
  await shoot(page, "tenant-detail", [phone, ...widths]);

  // The dialogs only: the demo tenant stays active for the other tests.
  await page.getByRole("button", { name: "Suspend" }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "tenant-reason-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");

  await page.getByRole("button", { name: "Invite an owner" }).click();
  await expect(page.getByRole("dialog").getByLabel("Email")).toBeVisible();
  await shoot(page, "owner-invite-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");

  await page.getByRole("button", { name: "Assign a period" }).click();
  await expect(page.getByRole("dialog").getByLabel("Last day")).toBeVisible();
  await shoot(page, "subscription-assign-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");

  await page.getByRole("button", { name: "Set an override" }).click();
  await page.getByRole("dialog").getByLabel("Entitlement").selectOption("MAX_STAFF_USERS");
  await expect(page.getByRole("dialog").getByLabel("Limit (users)")).toBeVisible();
  await shoot(page, "subscription-override-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
});

test("screenshots of a tenant workspace", async ({ page, request }) => {
  // About 40 screenshots take 22 s alone (of the 30 s default), over it beside another worker: slow, as its siblings.
  test.slow();
  // A tenant of this run's own (S06-T7a), so the owner added doesn't count against KMSA's staff limit.
  const tenant = await ownTenant(request, "cassia-games", "Cassia Community Games");
  const email = personEmail("grace.nakato", tenant.slug);
  const password = newPassword();
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, email), password);
  await signIn(page, email, password);
  await expect(page.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  await shoot(page, "tenant-workspace", [phone, ...widths]);

  await page.getByRole("button", { name: `Workspace: ${tenant.name}` }).click();
  await expect(page.getByRole("menu")).toBeVisible();
  await shoot(page, "workspace-switcher", widths);
  await page.keyboard.press("Escape");

  await page.setViewportSize(phone);
  await page.getByRole("button", { name: "Open navigation" }).click();
  await expect(page.getByRole("dialog")).toBeVisible();
  await shoot(page, "navigation-sheet", [phone]);
  await page.keyboard.press("Escape");

  await page.goto(`/t/${tenant.slug}/settings/organisation`);
  await expect(page.getByRole("heading", { level: 1, name: "Organisation" })).toBeVisible();
  await expect(page.getByLabel("Time zone")).toHaveValue("Africa/Kampala");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "organisation", [phone, ...widths]);

  await page.goto(`/t/${tenant.slug}/settings/members`);
  await expect(page.getByRole("heading", { level: 1, name: "Members & roles" })).toBeVisible();
  await expect(page.getByRole("row").filter({ hasText: email })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "members", [phone, ...widths]);

  // Settings → Team rules (S08-T5c, D11): the owner sees the defaults and may change them.
  await page.goto(`/t/${tenant.slug}/settings/team-rules`);
  await expect(page.getByRole("heading", { level: 1, name: "Team rules" })).toBeVisible();
  await expect(page.getByRole("radio", { name: "One team at a time in each sport" })).toBeChecked();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-rules", [phone, ...widths]);

  // Settings → Fixture rules (S10-T6c1, D11): the defaults.
  await page.goto(`/t/${tenant.slug}/settings/fixture-rules`);
  await expect(page.getByLabel("Minutes a venue needs between fixtures")).toHaveValue("15");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "fixture-rules", [phone, ...widths]);

  await page.goto(`/t/${tenant.slug}/sports`);
  await expect(page.getByRole("heading", { level: 1, name: "Sports" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "sports", [phone, ...widths]);

  await page.getByRole("table").getByRole("link").first().click();
  await expect(page.getByRole("tab", { name: "Overview", selected: true })).toBeVisible();
  await shoot(page, "sport-overview", [phone, ...widths]);
  for (const [tab, name] of [
    ["Periods", "sport-periods"],
    ["Events", "sport-events"],
    ["Positions & roles", "sport-positions"],
    ["Statistics", "sport-statistics"],
    ["Scorer pad", "sport-scorer-pad"],
  ] as const) {
    await page.getByRole("tab", { name: tab }).click();
    await expect(page.getByRole("tab", { name: tab, selected: true })).toBeVisible();
    await shoot(page, name, [phone, ...widths]);
  }

  await page.goto(`/t/${tenant.slug}/formats`);
  await expect(page.getByRole("heading", { level: 1, name: "Formats" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "formats", [phone, ...widths]);

  await page.getByRole("table").getByRole("link", { name: "League (round robin)" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Parameters" })).toBeVisible();
  await shoot(page, "format", [phone, ...widths]);

  await page.goto(`/t/${tenant.slug}/rules-templates`);
  await expect(page.getByRole("heading", { level: 1, name: "Rules templates" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "rules-templates", [phone, ...widths]);

  await page.getByRole("table").getByRole("link").first().click();
  await expect(page.getByRole("heading", { level: 2, name: "Tiebreakers" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "rules-template", [phone, ...widths]);

  await page.goto("/platform");
  await expect(page.getByRole("heading", { level: 1, name: "You can't open this page" })).toBeVisible();
  await shoot(page, "forbidden", [phone, ...widths]);

  await page.goto("/t/no-such-tenant");
  await expect(page.getByRole("heading", { level: 1, name: "Page not found" })).toBeVisible();
  await shoot(page, "not-found", [phone, ...widths]);
});

test("screenshots of a suspended tenant", async ({ page, request }) => {
  const run = process.env.MSP_E2E_RUN!;
  const slug = `acacia-schools-${run}`;
  const id = await createTenant(request, slug, `Acacia Schools Netball Circle ${run}`);
  const email = personEmail("harriet.akello", slug);
  const password = newPassword();
  await acceptByApi(request, await inviteOwnerOf(request, id, email), password);
  await suspendTenant(request, id, "Subscription unpaid since September");

  await signIn(page, email, password);
  await expect(page.getByText("Subscription unpaid since September")).toBeVisible();
  await shoot(page, "tenant-suspended", [phone, ...widths]);
});

test("screenshots of the people screens", async ({ page, request }) => {
  // Four people made through the API on a tenant of this run's own (the demo data is T7d's): one with a photo and
  // all three profiles, a minor with her mother's consent, four name parts without a date of birth or a photo, and
  // an adult with nothing more.
  test.slow();
  const tenant = await ownTenant(request, "bee-eater-sports", "Bee-eater Sports Club");
  const owner = { email: personEmail("brian.ssemakula", tenant.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const member = { tenantId: tenant.id };
  const sport = await enableFirstSport(request, member);

  let denis = await createPerson(request, member, {
    firstName: "Denis",
    lastName: "Opoka",
    gender: "MALE",
    dateOfBirth: "1991-05-02",
    nationality: "UG",
  });
  denis = await changePerson(request, member, denis, "athlete-profiles", {
    variant: sport.variant,
    primaryPosition: sport.positions[0] ?? null,
    otherPositions: sport.positions.slice(1, 2),
    dominantSide: "RIGHT",
  });
  denis = await changePerson(request, member, denis, "staff-profiles", {
    capabilities: [{ variant: sport.variant, role: sport.staffRole, qualification: "Level 1 coaching certificate" }],
  });
  denis = await changePerson(request, member, denis, "official-profiles", {
    capabilities: [
      { variant: sport.variant, role: sport.officialRole, grade: "Class 2", licenceNumber: "BSC-R-0193", licenceValidUntil: "2027-06-30" },
    ],
  });
  denis = await changePerson(request, member, denis, "external-identifiers", {
    authority: "BEE_EATER_REGISTRATION",
    value: `KM-${process.env.MSP_E2E_RUN}-0147`,
    validFrom: "2026-01-15",
  });
  denis = await changePerson(request, member, denis, "aliases", { name: "Opoka Denis Okumu", kind: "FORMER_NAME" });
  await setPhoto(request, member, denis);

  const brenda = await createPerson(request, member, {
    firstName: "Brenda",
    lastName: "Akello",
    gender: "FEMALE",
    dateOfBirth: "2011-03-14",
    nationality: "UG",
  });
  await changePerson(request, member, brenda, "consents", {
    guardianName: "Grace Akello",
    relationship: "MOTHER",
    contact: "+256 772 000 147",
    scopes: ["DATA_PROCESSING", "PUBLIC_PROFILE", "PHOTO"],
    givenOn: "2026-11-02",
  });
  const nakato = await createPerson(request, member, {
    firstName: "Nakato",
    middleName: "Irene",
    otherNames: "Nalubega",
    lastName: "Namaganda",
    displayName: "Nakato Irene Nalubega Namaganda",
    gender: "FEMALE",
  });
  const john = await createPerson(request, member, { firstName: "John", lastName: "Ssekandi", gender: "MALE", dateOfBirth: "1998-08-21" });

  await signIn(page, owner.email, owner.password);
  await expect(page.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  await page.getByRole("navigation", { name: "Workspace" }).getByRole("link", { name: "People" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "People" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Nakato Irene Nalubega Namaganda" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "people", [phone, ...widths]);

  await page.getByLabel("Search").fill("Akello");
  await expect(page).toHaveURL(/\?q=Akello$/);
  await expect(page.getByRole("link", { name: "John Ssekandi" })).toHaveCount(0);
  await shoot(page, "people-search", [phone]);

  await page.getByRole("link", { name: "Brenda Akello" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Brenda Akello" })).toBeVisible();
  // The owner holds person.read_private: the date of birth, not the year.
  await expect(page.getByText("14 Mar 2011")).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "person-minor", [phone, ...widths]);
  await page.getByRole("tab", { name: "Consent" }).click();
  await expect(page.getByText("Grace Akello")).toBeVisible();
  await shoot(page, "person-consent", [phone, ...widths]);

  await page.goto(`/t/${tenant.slug}/people/${denis.id}`);
  await expect(page.getByRole("img", { name: "Photo of Denis Opoka" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "person", [phone, ...widths]);
  await page.getByRole("tab", { name: "Roles" }).click();
  await expect(page.getByRole("heading", { level: 4, name: "Staff profile" })).toBeVisible();
  await shoot(page, "person-roles", [phone, ...widths]);
  await page.getByRole("tab", { name: "External IDs & aliases" }).click();
  await expect(page.getByText("Opoka Denis Okumu").first()).toBeVisible();
  await shoot(page, "person-identifiers", [phone, ...widths]);

  await page.goto(`/t/${tenant.slug}/people/${nakato.id}?tab=roles`);
  await expect(page.getByText("No roles yet")).toBeVisible();
  await expect(page.getByRole("img", { name: "No photo of Nakato Irene Nalubega Namaganda" })).toBeVisible();
  await shoot(page, "person-no-roles", [phone, ...widths]);

  // Add person (T7b): the name with the person it finds, the details, and the review with Denis as a candidate.
  await page.goto(`/t/${tenant.slug}/people/new`);
  await page.getByLabel("First name").fill("Denis");
  await page.getByLabel("Last name").fill("Opoka");
  await expect(page.getByRole("link", { name: "Denis Opoka" })).toBeVisible();
  await shoot(page, "add-person-name", [phone, ...widths]);
  await page.getByRole("button", { name: "Continue" }).click();
  await page.getByLabel("Date of birth (optional)").fill("1991-05-02");
  await page.getByRole("button", { name: "Add an identifier" }).click();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "add-person-details", [phone, ...widths]);
  await page.getByRole("button", { name: "Remove" }).click();
  await page.getByRole("button", { name: "Check and add" }).click();
  await expect(page.getByRole("list", { name: "People who may match" }).getByText("Same date of birth")).toBeVisible();
  await expect(page.getByText("No sport recorded")).toHaveCount(0);
  await shoot(page, "add-person-review", [phone, ...widths]);

  // Roles (T7c-1a): adding an athlete and an official profile, changing a staff profile, and a status move's reason.
  await page.goto(`/t/${tenant.slug}/people/${nakato.id}?tab=roles`);
  await page.getByRole("button", { name: "Add athlete profile" }).click();
  await expect(page.getByRole("dialog").getByRole("checkbox").first()).toBeVisible();
  await shoot(page, "athlete-profile-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await page.getByRole("button", { name: "Add official profile" }).click();
  await expect(page.getByRole("dialog").getByLabel("Licence valid until (optional)")).toBeVisible();
  await shoot(page, "official-profile-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await page.goto(`/t/${tenant.slug}/people/${denis.id}?tab=roles`);
  await page.getByRole("button", { name: "Edit: Staff profile" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Add another role" }).click();
  await shoot(page, "staff-profile-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await page.getByRole("button", { name: /^Retire: .* athlete profile$/ }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "profile-status-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();

  // Consent (T7c-1b): recording a guardian's consent (Nakato's age is unknown), withdrawing part of Brenda's.
  await page.goto(`/t/${tenant.slug}/people/${nakato.id}?tab=consent`);
  await page.getByRole("button", { name: "Record consent" }).click();
  await expect(page.getByRole("dialog").getByText(/Placeholder wording/)).toBeVisible();
  await shoot(page, "consent-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await page.goto(`/t/${tenant.slug}/people/${brenda.id}?tab=consent`);
  await page.getByRole("button", { name: /^Withdraw: / }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "withdraw-consent-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();

  // Photo, identifiers and aliases (T7c-2a): adding a photo for the long name without one (its preview shown), adding
  // an identifier and an alias to Denis.
  await page.goto(`/t/${tenant.slug}/people/${nakato.id}`);
  await page.getByRole("button", { name: "Add photo" }).click();
  await page
    .getByRole("dialog")
    .getByLabel("Photo")
    .setInputFiles({ name: "nakato.png", mimeType: "image/png", buffer: placeholderPng(320) });
  await expect(page.getByRole("dialog").getByRole("img", { name: "The chosen photo" })).toBeVisible();
  await shoot(page, "photo-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await page.goto(`/t/${tenant.slug}/people/${denis.id}?tab=identifiers`);
  await page.getByRole("button", { name: "Add identifier" }).click();
  await expect(page.getByRole("dialog").getByLabel("Valid from (optional)")).toBeEnabled();
  await shoot(page, "identifier-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await page.getByRole("button", { name: "Add alias" }).click();
  await expect(page.getByRole("dialog").getByLabel("Kind")).toBeVisible();
  await shoot(page, "alias-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();

  // Edit details and the status moves (T7c-2b): the long name's form, a change that the check finds Denis for, and
  // the archive dialog's reason.
  await page.goto(`/t/${tenant.slug}/people/${nakato.id}/edit`);
  await expect(page.getByLabel("Other names (optional)")).toHaveValue("Nalubega");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edit-person", [phone, ...widths]);
  await page.goto(`/t/${tenant.slug}/people/${john.id}/edit`);
  await page.getByLabel("First name").fill("Denis");
  await page.getByLabel("Last name").fill("Opoka");
  await page.getByLabel("Date of birth (optional)").fill("1991-05-02");
  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.getByRole("list", { name: "People who may match" }).getByText("Same date of birth")).toBeVisible();
  await shoot(page, "edit-person-review", [phone, ...widths]);
  await page.goto(`/t/${tenant.slug}/people/${nakato.id}`);
  await page.getByRole("button", { name: "Archive", exact: true }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "person-status-dialog", [phone, ...widths]);
});

test("screenshots of the venue screens", async ({ page, request }) => {
  // Two venues and a home team made through the API on a tenant of this run's own (the demo data is S07-T7's): a
  // stadium with coordinates and the tenant's first sport, a ground with only what is required.
  test.slow();
  const tenant = await ownTenant(request, "hoopoe-sports", "Hoopoe Sports Club");
  const owner = { email: personEmail("brian.ssemakula", tenant.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const headers = { "X-CSRF": "1", "X-Tenant-Id": tenant.id };
  const sport = await enableFirstSport(request, { tenantId: tenant.id });
  const post = async (path: string, data: Record<string, unknown>) => {
    const created = await request.post(path, { data, headers });
    expect(created.status(), `${path}: ${await created.text()}`).toBe(201);
    return (await created.json()) as { id: string };
  };
  const stadium = await post("/api/admin/v1/venues", {
    name: "Bukoto Community Stadium",
    shortName: "Bukoto Stadium",
    type: "STADIUM",
    addressLine: "Plot 12, Bukoto Street",
    city: "Kampala",
    region: "Central",
    latitude: 0.3476,
    longitude: 32.5925,
    timeZone: "Africa/Kampala",
    capacity: 3000,
    surfaces: ["NATURAL_GRASS"],
    supportedVariants: [sport.variant],
  });
  await post("/api/admin/v1/venues", { name: "Kisaasi Recreation Ground", type: "SPORTS_GROUND", city: "Kampala", timeZone: "Africa/Kampala" });
  for (const [path, data] of [
    [`/api/admin/v1/venues/${stadium.id}/aliases`, { name: "Bukoto Grounds", kind: "FORMER_NAME" }],
    [`/api/admin/v1/venues/${stadium.id}/external-identifiers`, { authority: "METRO_COUNCIL_NO", value: "MC-0042" }],
  ] as const) {
    const added = await request.post(path, { data, headers });
    expect(added.status(), `${path}: ${await added.text()}`).toBe(200);
  }
  await post("/api/admin/v1/teams", {
    variant: sport.variant,
    name: "Bukoto Comets FC",
    genderCategory: "WOMEN",
    ageGroup: "U17",
    homeVenueId: stadium.id,
  });

  await signIn(page, owner.email, owner.password);
  await expect(page.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  await page.getByRole("navigation", { name: "Workspace" }).getByRole("link", { name: "Venues" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Venues" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Kisaasi Recreation Ground" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "venues", [phone, ...widths]);

  await page.getByRole("link", { name: "Bukoto Community Stadium" }).click();
  await expect(page.getByRole("link", { name: /Open in a map/ })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "venue-overview", [phone, ...widths]);
  await page.getByRole("tab", { name: "Teams" }).click();
  await expect(page.getByText("Bukoto Comets FC")).toBeVisible();
  await shoot(page, "venue-teams", [phone, ...widths]);
  await page.getByRole("tab", { name: "History" }).click();
  await expect(page.getByText("Recorded as active")).toBeVisible();
  await shoot(page, "venue-history", [phone, ...widths]);
  await page.getByRole("button", { name: "Close venue" }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "venue-status-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);

  await page.getByRole("tab", { name: "Names & IDs" }).click();
  await expect(page.getByText("MC-0042").first()).toBeVisible();
  await shoot(page, "venue-names", [phone, ...widths]);
  await page.getByRole("button", { name: "Add identifier" }).click();
  await expect(page.getByRole("dialog").getByLabel("Issued by (code)")).toBeVisible();
  await shoot(page, "venue-identifier-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");

  await page.getByRole("link", { name: "Edit details" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Edit details" })).toBeVisible();
  await expect(page.getByLabel("Web address")).toHaveValue("bukoto-community-stadium");
  await shoot(page, "venue-edit", [phone, ...widths]);

  // Add venue with a name the tenant already has: the live warning lists it.
  await page.goto(`/t/${tenant.slug}/venues/new`);
  await page.getByLabel("Name", { exact: true }).fill("Kisaasi Recreation Ground");
  await page.getByLabel("City or town").fill("Kampala");
  const warning = page.getByRole("region", { name: "Is this a venue you already have?" });
  await expect(warning.getByRole("link", { name: "Open Kisaasi Recreation Ground" })).toBeVisible();
  await warning.scrollIntoViewIfNeeded();
  await shoot(page, "add-venue-duplicates", [phone, ...widths]);
});

test("screenshots of the organisation screens", async ({ page, request }) => {
  // Three organisations, a team and a parent link made through the API on a tenant of this run's own (the demo data is
  // S07-T7's): a club with every field, the academy under it and a school with only what is required.
  test.slow();
  const tenant = await ownTenant(request, "firefinch-sports", "Firefinch Sports Club");
  const owner = { email: personEmail("brian.ssemakula", tenant.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const headers = { "X-CSRF": "1", "X-Tenant-Id": tenant.id };
  const sport = await enableFirstSport(request, { tenantId: tenant.id });
  const post = async (path: string, data: Record<string, unknown>, status = 201) => {
    const created = await request.post(path, { data, headers });
    expect(created.status(), `${path}: ${await created.text()}`).toBe(status);
    return (await created.json()) as { id: string; version: number };
  };
  const club = await post("/api/admin/v1/organisations", {
    type: "CLUB",
    displayName: "Ntinda Swifts SC",
    legalName: "Ntinda Swifts Sports Club Limited",
    shortName: "Ntinda Swifts",
    city: "Kampala",
    foundedYear: 1998,
    website: "https://ntinda-swifts.example",
    email: "secretary@ntinda-swifts.example",
    description: "A multi-sport community club in Ntinda.",
  });
  const academy = await post("/api/admin/v1/organisations", { type: "ACADEMY", displayName: "Ntinda Swifts Academy", city: "Kampala" });
  await post("/api/admin/v1/organisations", { type: "SCHOOL", displayName: "Kisaasi Kestrels College" });
  const linked = await request.post(`/api/admin/v1/organisations/${academy.id}/parent`, {
    data: { parentId: club.id, reason: "The academy trains the club's juniors." },
    headers: { ...headers, "If-Match": `"${academy.version}"` },
  });
  expect(linked.status(), await linked.text()).toBe(200);
  for (const [genderCategory, ageGroup] of [["MEN", "SENIOR"], ["WOMEN", "SENIOR"], ["MIXED", "U17"]] as const) {
    await post("/api/admin/v1/teams", { variant: sport.variant, name: "Ntinda Swifts FC", organisationId: club.id, genderCategory, ageGroup });
  }

  await signIn(page, owner.email, owner.password);
  await expect(page.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  await page.getByRole("navigation", { name: "Workspace" }).getByRole("link", { name: "Organisations" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Organisations" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Kisaasi Kestrels College" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "organisations", [phone, ...widths]);

  await page.getByRole("link", { name: "Ntinda Swifts SC" }).click();
  await expect(page.getByRole("list", { name: "Organisations under Ntinda Swifts SC" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "organisation-overview", [phone, ...widths]);
  await page.getByRole("tab", { name: "Teams" }).click();
  await expect(page.getByRole("cell", { name: "Senior Women" })).toBeVisible();
  await shoot(page, "organisation-teams", [phone, ...widths]);
  await page.getByRole("button", { name: "Suspend" }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "organisation-status-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);

  await page.getByRole("tab", { name: "Overview" }).click();
  await page.getByRole("link", { name: "Ntinda Swifts Academy" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Ntinda Swifts Academy" })).toBeVisible();
  await page.getByRole("tab", { name: "History" }).click();
  await expect(page.getByRole("cell", { name: "The academy trains the club's juniors." })).toBeVisible();
  await expect(page.getByText("Recorded as active")).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "organisation-history", [phone, ...widths]);
  await page.getByRole("tab", { name: "Overview" }).click();
  await page.getByRole("button", { name: "Change parent" }).click();
  await page.getByRole("dialog").getByLabel("Find the parent").fill("Kisaasi");
  await expect(page.getByRole("dialog").getByLabel("Kisaasi Kestrels College")).toBeVisible();
  await shoot(page, "organisation-parent-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);

  // Edit details of the club (S07-T6b-2a), then its primary venue found by a search: a long name wraps on a phone.
  await post("/api/admin/v1/venues", {
    name: "Ntinda Community Sports Ground and Recreation Centre",
    type: "SPORTS_GROUND",
    city: "Kampala",
    timeZone: "Africa/Kampala",
  });
  await page.goto(`/t/${tenant.slug}/organisations/${club.id}`);
  await page.getByRole("link", { name: "Edit details" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Edit details" })).toBeVisible();
  await expect(page.getByLabel("Web address")).toHaveValue("ntinda-swifts-sc");
  await shoot(page, "organisation-edit", [phone, ...widths]);
  await page.getByLabel("Find a venue").fill("Ntinda Community");
  const choose = page.getByRole("button", { name: "Choose Ntinda Community Sports Ground and Recreation Centre" });
  await expect(choose).toBeVisible();
  await choose.scrollIntoViewIfNeeded();
  await shoot(page, "organisation-primary-venue", [phone, ...widths]);

  // The logo and Names & IDs (S07-T6b-2b): the logo dialog with its preview, the header with the saved logo, and the
  // club's former name and registration number (added through the API).
  await page.goto(`/t/${tenant.slug}/organisations/${club.id}`);
  await page.getByRole("button", { name: "Add logo" }).click();
  await page
    .getByRole("dialog")
    .getByLabel("Logo")
    .setInputFiles({ name: "ntinda-swifts.png", mimeType: "image/png", buffer: placeholderPng(320) });
  await expect(page.getByRole("dialog").getByRole("img", { name: "The chosen logo" })).toBeVisible();
  await shoot(page, "organisation-logo-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Add logo" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByRole("img", { name: "Logo of Ntinda Swifts SC" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Change logo" })).toBeVisible();
  const current = (await (await request.get(`/api/admin/v1/organisations/${club.id}`, { headers })).json()) as {
    version: number;
  };
  const aliased = await request.post(`/api/admin/v1/organisations/${club.id}/aliases`, {
    data: { name: "Ntinda Swallows SC", kind: "FORMER_NAME" },
    headers: { ...headers, "If-Match": `"${current.version}"` },
  });
  expect(aliased.status(), await aliased.text()).toBe(200);
  const identified = await request.post(`/api/admin/v1/organisations/${club.id}/external-identifiers`, {
    data: { authority: "KMSA_CLUB_NO", value: "C-0117", validFrom: "2021-02-01" },
    headers: { ...headers, "If-Match": `"${((await aliased.json()) as { version: number }).version}"` },
  });
  expect(identified.status(), await identified.text()).toBe(200);
  await page.goto(`/t/${tenant.slug}/organisations/${club.id}?tab=names`);
  await expect(page.getByText("C-0117").first()).toBeVisible();
  await expect(page.getByRole("img", { name: "Logo of Ntinda Swifts SC" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "organisation-names", [phone, ...widths]);

  // Add organisation with a name the tenant already has: the live warning lists it.
  await page.goto(`/t/${tenant.slug}/organisations/new`);
  await page.getByLabel("Name", { exact: true }).fill("Ntinda Swifts SC");
  await page.getByLabel("Type").selectOption("CLUB");
  await page.getByLabel("City or town (optional)").fill("Kampala");
  const warning = page.getByRole("region", { name: "Is this an organisation you already have?" });
  await expect(warning.getByRole("link", { name: "Open Ntinda Swifts SC" })).toBeVisible();
  await warning.scrollIntoViewIfNeeded();
  await shoot(page, "add-organisation-duplicates", [phone, ...widths]);
});

test("screenshots of the team screens", async ({ browser, page, request }) => {
  // A club (pilot-customer.md: its first team has its name), its ground and three teams made through the API on a tenant of this run's own (the demo data is S07-T7's):
  // a renamed team with every field and a status change, a youth team with only what is required, a disbanded reserve
  // side of another club and an independent team.
  test.slow();
  const tenant = await ownTenant(request, "mousebird-sports", "Mousebird Sports Club");
  const owner = { email: personEmail("brian.ssemakula", tenant.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const headers = { "X-CSRF": "1", "X-Tenant-Id": tenant.id };
  const sport = await enableFirstSport(request, { tenantId: tenant.id });
  const send = async (path: string, data: Record<string, unknown>, status: number, version?: number) => {
    const sent = await request.post(path, {
      data,
      headers: version === undefined ? headers : { ...headers, "If-Match": `"${version}"` },
    });
    expect(sent.status(), `${path}: ${await sent.text()}`).toBe(status);
    return (await sent.json()) as { id: string; version: number };
  };
  const club = await send("/api/admin/v1/organisations", { type: "CLUB", displayName: "Mutundwe Meteors FC", city: "Kampala" }, 201);
  const ground = await send("/api/admin/v1/venues", { name: "Seeta Hill Sports Field", type: "SPORTS_GROUND", city: "Mukono", timeZone: "Africa/Kampala" }, 201);
  const weavers = await send(
    "/api/admin/v1/teams",
    {
      variant: sport.variant,
      name: "Mutundwe Weavers FC",
      shortName: "Weavers",
      code: "MWV",
      genderCategory: "MEN",
      ageGroup: "SENIOR",
      organisationId: club.id,
      homeVenueId: ground.id,
      motto: "Higher together",
      // The team's own colours: data the API stores, not design tokens.
      // eslint-disable-next-line no-restricted-syntax
      primaryColour: "#1A3D7C",
      // eslint-disable-next-line no-restricted-syntax
      secondaryColour: "#F2C230",
      foundedYear: 2018,
      nameSince: "2018-01-01",
    },
    201,
  );
  const renamed = await send(
    `/api/admin/v1/teams/${weavers.id}/rename`,
    { name: "Mutundwe Meteors FC", shortName: "Meteors", code: "MUT", effectiveOn: "2026-01-01" },
    200,
    weavers.version,
  );
  await send(`/api/admin/v1/teams/${weavers.id}/status`, { status: "SUSPENDED", reason: "Registration fees unpaid." }, 200, renamed.version);
  await send(
    "/api/admin/v1/teams",
    { variant: sport.variant, name: "Mutundwe Meteors FC Under-17", genderCategory: "MEN", ageGroup: "U17", organisationId: club.id },
    201,
  );
  const kireka = await send("/api/admin/v1/organisations", { type: "CLUB", displayName: "Kireka Kingfishers FC", city: "Kampala" }, 201);
  const reserves = await send(
    "/api/admin/v1/teams",
    {
      variant: sport.variant,
      name: "Kireka Kingfishers FC Reserves",
      genderCategory: "MEN",
      ageGroup: "SENIOR",
      level: "RESERVE",
      organisationId: kireka.id,
    },
    201,
  );
  // An independent team: a test case, not a club's side (D22).
  await send(
    "/api/admin/v1/teams",
    { variant: sport.variant, name: "Nsambya Nightingales", genderCategory: "MIXED", ageGroup: "VETERANS" },
    201,
  );
  await send(`/api/admin/v1/teams/${reserves.id}/status`, { status: "DISBANDED", reason: "Folded into the first team." }, 200, reserves.version);

  await signIn(page, owner.email, owner.password);
  await expect(page.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  await page.getByRole("navigation", { name: "Workspace" }).getByRole("link", { name: "Teams" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Teams" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Kireka Kingfishers FC Reserves" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "teams", [phone, ...widths]);

  // The first link of the name is the team's; the club, with the same name, is linked in its row too.
  await page.getByRole("link", { name: "Mutundwe Meteors FC", exact: true }).first().click();
  await expect(page.getByRole("heading", { level: 1, name: "Mutundwe Meteors FC" })).toBeVisible();
  await expect(page.getByText("Higher together")).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-overview", [phone, ...widths]);
  await page.getByRole("tab", { name: "History" }).click();
  await expect(page.getByRole("cell", { name: "Registration fees unpaid." })).toBeVisible();
  await expect(page.getByRole("cell", { name: "1 Jan 2018 to 31 Dec 2025" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-history", [phone, ...widths]);
  await page.getByRole("button", { name: "Disband" }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "team-status-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);

  // From the club's Teams tab to a team's page.
  await page.goto(`/t/${tenant.slug}/organisations/${club.id}?tab=teams`);
  await page.getByRole("link", { name: "Mutundwe Meteors FC Under-17" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Mutundwe Meteors FC Under-17" })).toBeVisible();
  await expect(page.getByText("Under-17 Boys", { exact: false }).first()).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-youth", [phone, ...widths]);

  // Edit details and Rename of the suspended first team (S07-T6c-2a): the sport and name shown, not edited; the new
  // name from a day, its short name and code prefilled.
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}`);
  await page.getByRole("link", { name: "Edit details" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Edit details" })).toBeVisible();
  await expect(page.getByLabel("Web address")).not.toHaveValue("");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-edit", [phone, ...widths]);
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}`);
  await page.getByRole("link", { name: "Rename" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Rename" })).toBeVisible();
  await expect(page.getByLabel("Short name (optional)")).toHaveValue("Meteors");
  // The live check answers before the shot (no team matches: no panel), so every run shows the same page.
  const checked = page.waitForResponse((response) => response.url().includes("/api/admin/v1/teams/duplicate-check"));
  await page.getByLabel("New name", { exact: true }).fill("Mutundwe Mighty Meteors FC");
  await checked;
  await expect(page.getByRole("region", { name: "Is this a team you already have?" })).toHaveCount(0);
  await shoot(page, "team-rename", [phone, ...widths]);

  // The logo, the badge and Names & IDs (S07-T6c-2b): the badge dialog with its preview, the header and Overview with
  // the saved logo and badge, and a nickname and a registration number (added through the API).
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}`);
  for (const image of ["logo", "badge"] as const) {
    await page.getByRole("button", { name: `Add ${image}` }).click();
    await page
      .getByRole("dialog")
      .getByLabel(image === "logo" ? "Logo" : "Badge")
      .setInputFiles({ name: `mutundwe-meteors-${image}.png`, mimeType: "image/png", buffer: placeholderPng(320) });
    await expect(page.getByRole("dialog").getByRole("img", { name: `The chosen ${image}` })).toBeVisible();
    if (image === "badge") {
      await shoot(page, "team-badge-dialog", [phone, ...widths]);
    }
    await page.getByRole("dialog").getByRole("button", { name: `Add ${image}` }).click();
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await expect(page.getByRole("button", { name: `Change ${image}` })).toBeVisible();
  }
  await expect(page.getByRole("img", { name: "Logo of Mutundwe Meteors FC" })).toBeVisible();
  await expect(page.getByRole("img", { name: "Badge of Mutundwe Meteors FC" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-images", [phone, ...widths]);
  const imaged = (await (await request.get(`/api/admin/v1/teams/${weavers.id}`, { headers })).json()) as { version: number };
  const nicknamed = await send(`/api/admin/v1/teams/${weavers.id}/aliases`, { name: "The Meteors", kind: "NICKNAME" }, 200, imaged.version);
  await send(
    `/api/admin/v1/teams/${weavers.id}/external-identifiers`,
    { authority: "KMSA_TEAM_NO", value: "T-0231", validFrom: "2024-02-01" },
    200,
    nicknamed.version,
  );
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}?tab=names`);
  await expect(page.getByText("T-0231").first()).toBeVisible();
  await expect(page.getByText("The Meteors").first()).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-names", [phone, ...widths]);

  // Players (S08-T5a1): three current players (a number and position, a suspended loan, a minor without either) and
  // a past one, added through the API; then the End membership dialog.
  const member = { tenantId: tenant.id };
  const athlete = async (person: Parameters<typeof createPerson>[2]) => {
    const created = await createPerson(request, member, person);
    return changePerson(request, member, created, "athlete-profiles", {
      variant: sport.variant,
      primaryPosition: sport.positions[0] ?? null,
    });
  };
  const players = `/api/admin/v1/teams/${weavers.id}/player-memberships`;
  const john = await athlete({ firstName: "John", lastName: "Ssekandi", gender: "MALE", dateOfBirth: "1999-05-14" });
  await send(players, { personId: john.id, startDate: "2026-03-01", position: sport.positions[0] ?? null, shirtNumber: "9" }, 201);
  const peter = await athlete({ firstName: "Peter", lastName: "Ochieng", gender: "MALE", dateOfBirth: "2001-08-02" });
  const loan = await send(players, { personId: peter.id, startDate: "2026-07-15", shirtNumber: "15", isLoan: true }, 201);
  await send(`${players}/${loan.id}/suspend`, { reason: "Registration fee unpaid" }, 200, loan.version);
  const brenda = await athlete({ firstName: "Brenda", lastName: "Akello", gender: "FEMALE", dateOfBirth: "2011-04-12" });
  await send(players, { personId: brenda.id }, 201);
  const okot = await athlete({
    firstName: "Peter",
    middleName: "Ochieng",
    lastName: "Okot",
    displayName: "Peter Ochieng Okot",
    gender: "MALE",
    dateOfBirth: "2000-11-23",
  });
  await send(
    players,
    { personId: okot.id, startDate: "2025-02-01", endDate: "2026-06-30", endReason: "RELEASED", shirtNumber: "4" },
    201,
  );
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}?tab=players`);
  await expect(page.getByRole("link", { name: "Brenda Akello" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Peter Ochieng Okot" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-players", [phone, ...widths]);
  await page.getByRole("button", { name: "Change John Ssekandi's membership" }).click();
  await page.getByRole("menuitem", { name: "End membership" }).click();
  await page.getByRole("dialog").getByLabel("Why it ends").selectOption("TRANSFERRED_OUT");
  await expect(page.getByRole("dialog").getByLabel("Last day as a member")).toBeVisible();
  await shoot(page, "team-end-membership-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  // The focus goes back to the row's menu (S08-T5a1, the carried-over focus fix).
  await expect(page.getByRole("button", { name: "Change John Ssekandi's membership" })).toBeFocused();

  // Add player (S08-T5a2): Peter Ochieng Okot, a past player here, now plays for another team; adding him again shows
  // that membership as a choice, and End it and add here moves him.
  const comets = await send(
    "/api/admin/v1/teams",
    { variant: sport.variant, name: "Bukoto Comets FC", genderCategory: "MEN", ageGroup: "SENIOR" },
    201,
  );
  await send(`/api/admin/v1/teams/${comets.id}/player-memberships`, { personId: okot.id, startDate: "2026-07-01" }, 201);
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}?tab=players`);
  await page.getByRole("link", { name: "Add player" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Add player" })).toBeVisible();
  await page.getByLabel("Find a person").fill("Okot");
  await page.getByRole("button", { name: "Choose Peter Ochieng Okot" }).click();
  await expect(page.getByText("Plays for Bukoto Comets FC Senior Men since 1 Jul 2026.")).toBeVisible();
  await page.getByLabel("Shirt number (optional)").fill("11");
  await page.getByRole("button", { name: "Add player" }).click();
  const move = page.getByRole("region", { name: "Peter Ochieng Okot plays for Bukoto Comets FC Senior Men" });
  await expect(move).toBeVisible();
  await move.getByLabel("Why that membership ends").selectOption("TRANSFERRED_OUT");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "add-player-conflict", [phone, ...widths]);
  await move.getByRole("button", { name: "End it and add here" }).click();
  // He is a current player with number 11 (review #157 R6: his past row also names him, so the row is found by the
  // number only the current list shows), and his membership of Bukoto Comets FC ended the day before.
  await page.waitForURL(/tab=players/);
  await expect(page.getByRole("row").filter({ hasText: "Peter Ochieng Okot" }).filter({ hasText: /^11/ })).toBeVisible();
  const history = (await (
    await request.get(`/api/admin/v1/people/${okot.id}/player-memberships`, { headers })
  ).json()) as { items: Array<{ team: { id: string }; endDate: string | null; endReason: string | null }> };
  const atComets = history.items.find((item) => item.team.id === comets.id);
  expect(atComets?.endReason).toBe("TRANSFERRED_OUT");
  expect(atComets?.endDate).not.toBeNull();
  expect(history.items.some((item) => item.team.id === weavers.id && item.endDate === null)).toBe(true);

  // Edit (D9): a number another member wears is said on the field.
  await page.getByRole("button", { name: "Change John Ssekandi's membership" }).click();
  await page.getByRole("menuitem", { name: "Edit" }).click();
  await page.getByRole("dialog").getByLabel("Shirt number (optional)").fill("11");
  await page.getByRole("dialog").getByRole("button", { name: "Save changes" }).click();
  await expect(page.getByRole("dialog").getByText("Peter Ochieng Okot wears 11. Choose another number, or none.")).toBeVisible();
  await shoot(page, "team-edit-membership-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);

  // Quick-create (S08-T5a3, D19): someone not in the registry is added from the search, with their athlete profile.
  await page.getByRole("link", { name: "Add player" }).click();
  await page.getByLabel("Find a person").fill("Hassan Wasswa");
  await page.getByRole("button", { name: "Add “Hassan Wasswa” as a new person" }).click();
  await expect(page.getByRole("heading", { name: "Who are you adding?" })).toBeVisible();
  await expect(page.getByLabel("Last name")).toHaveValue("Wasswa");
  await page.getByRole("button", { name: "Continue" }).click();
  await page.getByRole("button", { name: "Check and add" }).click();
  await expect(page.getByRole("heading", { name: "Their athlete profile" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "add-player-quick-create-profile", [phone, ...widths]);
  await page.getByRole("button", { name: "Add profile and continue" }).click();
  await expect(page.getByText(/Hassan Wasswa is in the registry with an athlete profile/)).toBeVisible();
  await page.getByRole("button", { name: "Add player" }).click();
  await page.waitForURL(/tab=players/);
  await expect(page.getByRole("row").filter({ hasText: "Hassan Wasswa" })).toBeVisible();

  // Staff (S08-T5b1): a current head coach and a past one, added through the API; then the End assignment dialog.
  const staffer = async (person: Parameters<typeof createPerson>[2]) =>
    changePerson(request, member, await createPerson(request, member, person), "staff-profiles", {
      capabilities: [{ variant: sport.variant, role: sport.staffRole }],
    });
  const staff = `/api/admin/v1/teams/${weavers.id}/staff-assignments`;
  const charles = await staffer({ firstName: "Charles", lastName: "Mwesigwa", gender: "MALE", dateOfBirth: "1978-03-09" });
  await send(staff, { personId: charles.id, role: sport.staffRole, startDate: "2026-01-15" }, 201);
  const florence = await staffer({ firstName: "Florence", lastName: "Akurut", gender: "FEMALE", dateOfBirth: "1985-10-21" });
  await send(
    staff,
    { personId: florence.id, role: sport.staffRole, startDate: "2025-01-10", endDate: "2025-12-31", endReason: "CONTRACT_EXPIRED" },
    201,
  );
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}?tab=staff`);
  await expect(page.getByRole("link", { name: "Florence Akurut" })).toBeVisible();
  // The row's menu is there (its name gives the role; the Vitest tests show it comes from the definition, AR-29).
  const coachMenu = page.getByRole("button", { name: `Change Charles Mwesigwa's assignment as ${sport.labels.staffRole}` });
  await expect(coachMenu).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-staff", [phone, ...widths]);
  await coachMenu.click();
  await page.getByRole("menuitem", { name: "End assignment" }).click();
  await page.getByRole("dialog").getByLabel("Why it ends").selectOption("CONTRACT_EXPIRED");
  await expect(page.getByRole("dialog").getByLabel("Last day on the staff")).toBeVisible();
  await shoot(page, "team-end-assignment-dialog", [phone, ...widths]);
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(coachMenu).toBeFocused();

  // Add staff (S08-T5b2): the role first; Charles found by the widened search for another role of the sport, refused
  // for the capability, given it with Add capability, then added again.
  const definition = (await (await request.get(`/api/admin/v1/sports/${sport.variant}`, { headers })).json()) as {
    staffRoles: Array<{ code: string; label: string }>;
  };
  const otherRole = definition.staffRoles[1]!;
  await page.getByRole("link", { name: "Add staff" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Add staff" })).toBeVisible();
  await page.getByLabel("Role", { exact: true }).selectOption(otherRole.code);
  await page.getByLabel("Include people with another staff role in this sport").check();
  await page.getByLabel("Find a person").fill("Charles Mwesigwa");
  await expect(page.getByRole("button", { name: "Choose Charles Mwesigwa" })).toBeVisible();
  await shoot(page, "add-staff", [phone, ...widths]);
  await page.getByRole("button", { name: "Choose Charles Mwesigwa" }).click();
  await page.getByRole("button", { name: "Add staff" }).click();
  await expect(page.getByRole("button", { name: "Add capability" })).toBeVisible();
  await shoot(page, "add-staff-capability-required", [phone, ...widths]);
  await page.getByRole("button", { name: "Add capability" }).click();
  await expect(page.getByRole("dialog").getByText(`Adds ${otherRole.label}`)).toBeVisible();
  await shoot(page, "add-staff-capability-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Save profile" }).click();
  await page.waitForURL(/tab=staff/);
  await expect(
    page.getByRole("button", { name: `Change Charles Mwesigwa's assignment as ${otherRole.label}` }),
  ).toBeVisible();

  // Teams & history (S08-T5c, D20): Peter Ochieng Okot's memberships, newest first, his move from Bukoto Comets FC.
  await page.goto(`/t/${tenant.slug}/people/${okot.id}?tab=teams`);
  // The heading's own section: the page's outer section holds both lists.
  const asPlayer = page.getByRole("heading", { name: "As a player", exact: true }).locator("xpath=ancestor::section[1]");
  await expect(asPlayer.getByRole("row").filter({ hasText: "Bukoto Comets FC Senior Men" })).toContainText("Transferred out");
  // Newest first (review #161 R3): the row under the header is his only open membership, the one the move added today.
  await expect(asPlayer.getByRole("row").nth(1)).toContainText("Since");
  await expect(asPlayer.getByRole("row").nth(1)).not.toContainText("Bukoto Comets FC");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "person-teams-history", [phone, ...widths]);

  // Add team from the club's Teams tab, the club chosen; the club's first team's name is warned of.
  await page.goto(`/t/${tenant.slug}/organisations/${club.id}?tab=teams`);
  await page.getByRole("link", { name: "Add team" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Add team" })).toBeVisible();
  await page.getByLabel("Name", { exact: true }).fill("Mutundwe Meteors FC");
  await page.getByLabel("Age group").selectOption("SENIOR");
  await page.getByLabel("Gender").selectOption("MEN");
  const warning = page.getByRole("region", { name: "Is this a team you already have?" });
  await expect(warning.getByRole("link", { name: "Open Mutundwe Meteors FC" })).toBeVisible();
  await warning.scrollIntoViewIfNeeded();
  await shoot(page, "add-team-duplicates", [phone, ...widths]);

  // A team manager (S08-T5d1, D20): Joan Nansubuga, invited as Team manager of Mutundwe Meteors FC only, sees My teams
  // and her team's page with what her role there allows; the Teams directory isn't hers.
  const joan = { email: personEmail("joan.nansubuga", tenant.slug), password: newPassword() };
  const joanLink = await inviteMember(request, { ...owner, tenantId: tenant.id }, joan.email, [
    { code: "TEAM_MANAGER", scopeType: "TEAM", scopeId: weavers.id },
  ]);
  // The accept page names her team with its category, read by the anonymous lookup (S08-T5d3); signed out, in a
  // context of its own, as she opens the email.
  const invitee = await browser.newContext();
  const inviteePage = await invitee.newPage();
  await inviteePage.goto(joanLink);
  await expect(
    inviteePage.getByText(`You're invited as Team manager for Mutundwe Meteors FC Senior Men. The invitation is for ${joan.email}`),
  ).toBeVisible();
  await expect(inviteePage.getByLabel("Choose a password")).toBeVisible();
  await shoot(inviteePage, "accept-invitation-team-role", [phone, ...widths]);
  await invitee.close();
  await acceptByApi(request, joanLink, joan.password);

  // Members & roles (S08-T5d2): Joan's team role is named with its team and category, read from the API; the owner
  // gives her Team manager of the club's Under-17 team as well, through Change roles.
  const seniorMen = "Mutundwe Meteors FC Senior Men";
  const under17 = /^Mutundwe Meteors FC Under-17 /;
  await page.goto(`/t/${tenant.slug}/settings/members`);
  const joanRow = page.getByRole("row").filter({ hasText: joan.email });
  await expect(joanRow.getByRole("link", { name: seniorMen, exact: true })).toHaveAttribute(
    "href",
    `/t/${tenant.slug}/teams/${weavers.id}`,
  );
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "members-team-roles", [phone, ...widths]);
  await page.getByRole("button", { name: `Change ${joan.email}` }).click();
  await page.getByRole("menuitem", { name: "Change roles" }).click();
  const rolesDialog = page.getByRole("dialog");
  await expect(rolesDialog.getByText(`Team manager — ${seniorMen}`, { exact: true })).toBeVisible();
  await rolesDialog.getByLabel("Find a team").fill("Under-17");
  await rolesDialog.getByRole("button", { name: /^Choose Mutundwe Meteors FC Under-17 / }).click();
  await rolesDialog.getByRole("button", { name: /^Add Team manager — Mutundwe Meteors FC Under-17 / }).click();
  await expect(rolesDialog.getByLabel("Find a team")).toBeFocused();
  await shoot(page, "roles-dialog-team-role", [phone, ...widths]);
  await rolesDialog.getByRole("button", { name: "Save roles" }).click();
  await expect(rolesDialog).toBeHidden();
  await expect(joanRow.getByRole("link", { name: seniorMen, exact: true })).toBeVisible();
  await expect(joanRow.getByRole("link", { name: under17 })).toBeVisible();
  // Inviting with a team role: the dialog only, closed unsent (the plan's staff seats are the invitation flow's own test).
  await page.getByRole("button", { name: "Invite someone" }).click();
  const inviteDialog = page.getByRole("dialog");
  await inviteDialog.getByLabel("Email").fill(personEmail("ivan.mugisha", tenant.slug));
  await inviteDialog.getByLabel("Find a team").fill("Meteors");
  await inviteDialog.getByRole("button", { name: `Choose ${seniorMen}`, exact: true }).click();
  await inviteDialog.getByRole("button", { name: `Add Team manager — ${seniorMen}`, exact: true }).click();
  await shoot(page, "invite-dialog-team-role", [phone, ...widths]);
  await inviteDialog.getByRole("button", { name: "Cancel" }).click();
  await expect(inviteDialog).toBeHidden();

  await page.context().clearCookies();
  await signIn(page, joan.email, joan.password);
  // Named in full: two teams of one club are told apart by their category (review #162 N1).
  const myTeams = page.getByRole("navigation", { name: "Workspace" }).getByRole("list", { name: "My teams" });
  await expect(myTeams.getByRole("link", { name: seniorMen, exact: true })).toBeVisible();
  await expect(myTeams.getByRole("link", { name: under17 })).toBeVisible();
  const yourRoles = page.getByRole("list", { name: "Your roles for part of the organisation" });
  await expect(yourRoles.getByRole("link", { name: seniorMen, exact: true })).toBeVisible();
  await expect(yourRoles.getByRole("listitem")).toHaveCount(2);
  await shoot(page, "team-manager-overview", [phone, ...widths]);
  await page.goto(`/t/${tenant.slug}/teams/${weavers.id}?tab=players`);
  await expect(page.getByRole("link", { name: "Add player" })).toBeVisible();
  await expect(page.getByText("Rename", { exact: true })).toHaveCount(0);
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-manager-players", [phone, ...widths]);
  await page.goto(`/t/${tenant.slug}/teams`);
  await expect(page.getByText("You can't open this page")).toBeVisible();
});

test("screenshots of the competition screens", async ({ page, request }) => {
  // Three competitions made through the API on a tenant of this run's own (the demo data is S09-T7's): a league with a
  // draft edition and a cancelled one, a cup with an edition taking registrations, made inactive with a reason, and a
  // league with no edition yet. The sport is the first template's that offers a round robin, so no sport is named here.
  test.slow();
  const tenant = await ownTenant(request, "sandgrouse-sports", "Sandgrouse Sports Association");
  const owner = { email: personEmail("grace.nakato", tenant.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const headers = { "X-CSRF": "1", "X-Tenant-Id": tenant.id };
  const templates = await request.get("/api/admin/v1/ruleset-templates", { headers });
  expect(templates.status()).toBe(200);
  type Template = { code: string; formats: string[]; sport: { variant: string } };
  const template = ((await templates.json()) as { items: Template[] }).items.find((item) =>
    item.formats.includes("ROUND_ROBIN"),
  )!;
  const enabled = await request.post(`/api/admin/v1/tenant/sports/${template.sport.variant}/enable`, { headers });
  expect(enabled.status(), "enable sport").toBeLessThan(300);
  const send = async (path: string, data: Record<string, unknown>, status: number, version?: number) => {
    const sent = await request.post(path, {
      data,
      headers: version === undefined ? headers : { ...headers, "If-Match": `"${version}"` },
    });
    expect(sent.status(), `${path}: ${await sent.text()}`).toBe(status);
    return (await sent.json()) as { id: string; version: number };
  };
  const rules = { template: { code: template.code }, format: { code: "ROUND_ROBIN", parameters: { cycles: 2 } } };
  const competition = (name: string, extra: Record<string, unknown> = {}) =>
    send("/api/admin/v1/competitions", { variant: template.sport.variant, name, ...extra }, 201);
  const edition = (competitionId: string, data: Record<string, unknown>) =>
    send(`/api/admin/v1/competitions/${competitionId}/editions`, { entryMode: "DIRECT", rules, ...data }, 201);

  const league = await competition("Metro Football League", {
    shortName: "Metro League",
    description: "Senior men's league of the Kampala Metro clubs.\nSaturdays, February to November.",
  });
  const lastSeason = await edition(league.id, { label: "2026", startDate: "2026-02-07", endDate: "2026-11-28" });
  await send(
    `/api/admin/v1/competitions/${league.id}/editions/${lastSeason.id}/cancel`,
    { reason: "Season moved to 2027." },
    200,
    lastSeason.version,
  );
  await edition(league.id, { label: "2027", startDate: "2027-02-06", endDate: "2027-11-27" });
  const cup = await competition("Metro Under-17 Cup");
  const cupEdition = await edition(cup.id, {
    label: "2027",
    startDate: "2027-03-06",
    endDate: "2027-07-31",
    entryMode: "REGISTRATION",
    registrationOpensOn: "2027-01-04",
    registrationClosesOn: "2027-02-26",
  });
  await send(`/api/admin/v1/competitions/${cup.id}/editions/${cupEdition.id}/registration/open`, {}, 200, cupEdition.version);
  await send(`/api/admin/v1/competitions/${cup.id}/status`, { status: "INACTIVE", reason: "Paused while the age rules are reviewed." }, 200, cup.version);
  await competition("Metro Women's League");

  await signIn(page, owner.email, owner.password);
  await expect(page.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  await page.getByRole("navigation", { name: "Workspace" }).getByRole("link", { name: "Competitions" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Competitions" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Metro Women's League" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "competitions", [phone, ...widths]);

  await page.getByRole("link", { name: "Metro Football League" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Metro Football League" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  // The header carries the owner's status moves and logo control (T6a2).
  await expect(page.getByRole("button", { name: "Add logo" })).toBeVisible();
  await shoot(page, "competition-overview", [phone, ...widths]);
  // The dialog only: the league stays active for the shots after it.
  await page.getByRole("button", { name: "Archive", exact: true }).click();
  await expect(page.getByRole("dialog").getByLabel("Reason")).toBeVisible();
  await shoot(page, "competition-archive-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page.getByRole("tab", { name: "Editions" }).click();
  await expect(page.getByRole("tabpanel").getByRole("cell", { name: "Direct entry" }).first()).toBeVisible();
  await shoot(page, "competition-editions", [phone, ...widths]);

  await page.goto(`/t/${tenant.slug}/competitions/${cup.id}?tab=history`);
  await expect(page.getByRole("tabpanel").getByRole("cell", { name: "Paused while the age rules are reviewed." })).toBeVisible();
  await shoot(page, "competition-history", [phone, ...widths]);
});

test("screenshots of the New competition wizard", async ({ browser, page, request }) => {
  // The S09 demo's wizard on a tenant of this run's own: a league of two cycles, its smallest squad changed, the rules
  // previewed, then created. The sport is the first template's that offers a round robin, and the changed rule is read
  // by its label from that template, so no sport is named here.
  test.slow();
  const tenant = await ownTenant(request, "hornbill-sports", "Hornbill Sports Association");
  const owner = { email: personEmail("grace.nakato", tenant.slug), password: newPassword() };
  await acceptByApi(request, await inviteOwnerOf(request, tenant.id, owner.email), owner.password);
  await signInByApi(request, owner.email, owner.password);
  const headers = { "X-CSRF": "1", "X-Tenant-Id": tenant.id };
  const templates = await request.get("/api/admin/v1/ruleset-templates", { headers });
  expect(templates.status()).toBe(200);
  type Template = {
    formats: string[];
    sport: { variant: string };
    parameters: Record<string, { label: string; type: string; min: number | null; max: number | null; default: unknown }>;
  };
  const template = ((await templates.json()) as { items: Template[] }).items.find((item) =>
    item.formats.includes("ROUND_ROBIN"),
  )!;
  const enabled = await request.post(`/api/admin/v1/tenant/sports/${template.sport.variant}/enable`, { headers });
  expect(enabled.status(), "enable sport").toBeLessThan(300);

  await signIn(page, owner.email, owner.password);
  // Signed in before leaving the page: a navigation would cancel the sign-in request still in flight.
  await expect(page.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  await page.goto(`/t/${tenant.slug}/competitions`);
  await page.getByRole("link", { name: "New competition" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Basics" })).toBeVisible();
  await page.getByLabel("Name", { exact: true }).fill("Metro League");
  await page.getByLabel("Label").fill("2027");
  await page.getByLabel("First day").fill("2027-02-06");
  await page.getByLabel("Last day").fill("2027-11-27");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "competition-wizard-basics", [phone, ...widths]);
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Sport" })).toBeVisible();
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Format" })).toBeVisible();
  await page.getByLabel("Format").selectOption("ROUND_ROBIN");
  await page.getByLabel("Cycles").fill("2");
  await page.getByRole("button", { name: "Next" }).click();

  await expect(page.getByRole("heading", { level: 2, name: "Rules" })).toBeVisible();
  await page.getByLabel(template.parameters["roster.min"]!.label).fill("11");
  await expect(page.getByRole("region", { name: "Preview" }).getByText("(changed)")).toBeVisible();
  await expect(page.getByText("Checking the rules…")).toHaveCount(0);
  await shoot(page, "competition-wizard-rules", [phone, ...widths]);
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Entry" })).toBeVisible();
  await page.getByLabel("Registration opens (optional)").fill("2027-01-04");
  await page.getByLabel("Registration closes (optional)").fill("2027-01-29");
  await page.getByRole("button", { name: "Next" }).click();

  await expect(page.getByRole("heading", { level: 2, name: "Review" })).toBeVisible();
  await shoot(page, "competition-wizard-review", [phone, ...widths]);
  await page.getByRole("button", { name: "Create", exact: true }).click();

  // T6c1: Create opens the new edition's dashboard: a draft, its checklist starting with opening registration.
  await expect(page.getByRole("heading", { level: 1, name: "2027" })).toBeVisible();
  await expect(page.getByRole("list", { name: "Next actions" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-dashboard", [phone, ...widths]);
  await page.getByRole("button", { name: "Open registration" }).click();
  await shoot(page, "edition-open-registration-dialog", [phone]);
  await page.getByRole("dialog").getByRole("button", { name: "Open registration" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Close registration" })).toBeVisible();

  // T6e2: registration is open, so the rules are frozen as version 1. Edit edition leaves Basics, Entry (how teams
  // enter fixed) and Review; the closing day moves a day.
  await page.getByRole("link", { name: "Edit edition" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Edit edition" })).toBeVisible();
  await expect(page.getByRole("heading", { level: 2, name: "Basics" })).toBeVisible();
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Entry" })).toBeVisible();
  await expect(page.getByLabel("Direct entry")).toBeDisabled();
  await page.getByLabel("Registration closes (optional)").fill("2027-01-30");
  await shoot(page, "edition-edit-entry", [phone, ...widths]);
  await page.getByRole("button", { name: "Next" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Review" })).toBeVisible();
  await page.getByRole("button", { name: "Save changes" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "2027" })).toBeVisible();

  // Amend rules: a number the template lets a competition change, other than the roster's smallest size (the rosters
  // below stay under it), moved by one within its range, with the reason; the Rules tab then reads version 2.
  const [, amendedRule] = Object.entries(template.parameters).find(
    ([path, parameter]) => parameter.type === "NUMBER" && path !== "roster.min" && parameter.min !== parameter.max,
  )!;
  const amendedTo = (amendedRule.default as number) + (amendedRule.max === amendedRule.default ? -1 : 1);
  await page.getByRole("tab", { name: "Rules" }).click();
  await expect(page.getByRole("heading", { name: "Version 1 (current)" })).toBeVisible();
  await page.getByRole("button", { name: "Amend rules" }).click();
  const amend = page.getByRole("dialog");
  await amend.getByLabel(amendedRule.label, { exact: true }).fill(String(amendedTo));
  await expect(amend.getByRole("list", { name: "Changes in version 2" })).toContainText(amendedRule.label);
  await amend.getByLabel("Reason").fill("Board decision, 12 January");
  await shoot(page, "edition-amend-rules-dialog", [phone, ...widths]);
  await amend.getByRole("button", { name: "Save version 2" }).click();
  await expect(amend).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Version 2 (current)" })).toBeVisible();
  await expect(page.getByRole("list", { name: "Earlier versions" })).toContainText(amendedRule.label);
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-rules", [phone, ...widths]);

  // T6c2: three clubs apply and submit; Kisaasi Kestrels FC is approved on the tab and Nakawa Nomads FC entered directly.
  const editionId = new URL(page.url()).pathname.split("/").pop()!;
  const competitionId = new URL(page.url()).pathname.split("/")[4]!;
  const send = async (path: string, body: unknown, status: number) => {
    const sent = await request.post(path, { headers, data: body });
    expect(sent.status(), `${path}: ${await sent.text()}`).toBe(status);
    return (await sent.json()) as { id: string };
  };
  const newTeam = (name: string) =>
    send("/api/admin/v1/teams", { variant: template.sport.variant, name, genderCategory: "MEN", ageGroup: "SENIOR" }, 201);
  for (const name of ["Ntinda Swifts FC", "Kisaasi Kestrels FC", "Bukoto Comets FC"]) {
    const team = await newTeam(name);
    const applied = await send(`/api/admin/v1/teams/${team.id}/registrations`, { editionId }, 201);
    await send(`/api/admin/v1/teams/${team.id}/registrations/${applied.id}/submit`, null, 200);
  }
  await newTeam("Nakawa Nomads FC");
  await page.getByRole("tab", { name: "Entrants & registrations" }).click();
  await expect(page.getByRole("heading", { level: 3, name: "Entrants (0)" })).toBeVisible();
  await page.getByRole("button", { name: "Kisaasi Kestrels FC's registration" }).click();
  await page.getByRole("menuitem", { name: "Approve" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Approve" }).click();
  await expect(page.getByRole("heading", { level: 3, name: "Entrants (1)" })).toBeVisible();
  await page.getByRole("button", { name: "Enter a team" }).click();
  await page.getByRole("dialog").getByLabel("Find a team").fill("Nakawa");
  await page.getByRole("dialog").getByRole("button", { name: "Choose Nakawa Nomads FC" }).click();
  await page.getByRole("dialog").getByLabel("Note (optional)").fill("Late entry agreed at the clubs' meeting.");
  await shoot(page, "edition-enter-team-dialog", [phone]);
  await page.getByRole("dialog").getByRole("button", { name: "Enter team" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByRole("heading", { level: 3, name: "Entrants (2)" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-entrants", [phone, ...widths]);

  // T6d1: three of Kisaasi Kestrels FC's players (a number and position, a suspended member, a minor without either)
  // added to its roster through the API; the Rosters tab, the roster's page and an override.
  const member = { tenantId: tenant.id };
  const definition = await request.get(`/api/admin/v1/sports/${template.sport.variant}`, { headers });
  const position = ((await definition.json()) as { positions: { code: string }[] }).positions[0]?.code ?? null;
  const rosters = `/api/admin/v1/competitions/${competitionId}/editions/${editionId}/rosters`;
  const kestrelsRoster = (
    (await (await request.get(rosters, { headers })).json()) as { items: { id: string; team: { id: string; name: string } }[] }
  ).items.find((item) => item.team.name === "Kisaasi Kestrels FC")!;
  const squad = `/api/admin/v1/teams/${kestrelsRoster.team.id}/player-memberships`;
  const addPlayer = async (person: Parameters<typeof createPerson>[2], membership: Record<string, unknown>) => {
    const created = await createPerson(request, member, person);
    const athlete = await changePerson(request, member, created, "athlete-profiles", {
      variant: template.sport.variant,
      primaryPosition: position,
    });
    const joined = await send(squad, { personId: athlete.id, startDate: "2026-03-01", ...membership }, 201);
    await send(`${rosters}/${kestrelsRoster.id}/entries`, { personId: athlete.id }, 200);
    return joined as { id: string; version: number };
  };
  await addPlayer({ firstName: "John", lastName: "Ssekandi", gender: "MALE", dateOfBirth: "1999-05-14" }, { position, shirtNumber: "9" });
  const peter = await addPlayer(
    { firstName: "Peter", lastName: "Ochieng", gender: "MALE", dateOfBirth: "2001-08-02" },
    { shirtNumber: "15" },
  );
  const suspended = await request.post(`${squad}/${peter.id}/suspend`, {
    headers: { ...headers, "If-Match": `"${peter.version}"` },
    data: { reason: "Registration fee unpaid" },
  });
  expect(suspended.status(), `suspend: ${await suspended.text()}`).toBe(200);
  await addPlayer({ firstName: "Brenda", lastName: "Akello", gender: "FEMALE", dateOfBirth: "2011-04-12" }, {});
  await send(`${rosters}/${kestrelsRoster.id}/eligibility/recheck`, null, 200);

  await page.getByRole("tab", { name: "Rosters" }).click();
  await expect(page.getByRole("heading", { level: 3, name: "Rosters (2)" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-rosters", [phone, ...widths]);
  await page.getByRole("tabpanel").getByRole("link", { name: "Kisaasi Kestrels FC" }).first().click();
  await expect(page.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC: roster" })).toBeVisible();
  await expect(page.getByRole("heading", { level: 2, name: "Entries (3)" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "roster-page", [phone, ...widths]);
  await page.getByRole("button", { name: "Peter Ochieng's entry" }).click();
  await page.getByRole("menuitem", { name: "Override eligibility" }).click();
  await page.getByRole("dialog").getByLabel("Reason").fill("Fee paid at the league office; the club's record follows.");
  await shoot(page, "roster-override-dialog", [phone]);
  await page.getByRole("dialog").getByRole("button", { name: "Override" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);

  // T6d2a: the editor on the competition's side. Ivan Mukasa joins the squad (not the roster); Add players offers him
  // with his number, and he is added. Submit waits for the rules' minimum of 11 (the wizard's change above).
  const ivan = await createPerson(request, member, { firstName: "Ivan", lastName: "Mukasa", gender: "MALE", dateOfBirth: "2000-11-23" });
  const ivanAthlete = await changePerson(request, member, ivan, "athlete-profiles", {
    variant: template.sport.variant,
    primaryPosition: position,
  });
  await send(squad, { personId: ivanAthlete.id, startDate: "2026-03-01", position, shirtNumber: "21" }, 201);
  await expect(page.getByText("Add 8 more entries to submit: the rules ask for at least 11.")).toBeVisible();
  await page.getByRole("button", { name: "Add players" }).click();
  await page.getByRole("dialog").getByLabel(/Ivan Mukasa/).check();
  await expect(page.getByRole("dialog").getByLabel("Shirt number (optional)")).toHaveValue("21");
  await shoot(page, "roster-add-players-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Add to roster" }).click();
  // The dialog stays open for the next player; the page behind it is hidden from the accessibility tree until it closes.
  await expect(page.getByRole("dialog").getByRole("status")).toHaveText("Ivan Mukasa added to Kisaasi Kestrels FC's roster.");
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByRole("heading", { level: 2, name: "Entries (4)" })).toBeVisible();
  await page.getByRole("link", { name: "2027: rosters" }).click();
  await expect(page.getByRole("heading", { level: 3, name: "Rosters (2)" })).toBeVisible();

  // T6d2b: the team's door. Kyebando Ravens FC registers from its Competitions & Rosters tab (a draft, then submitted);
  // Kestrels' tab shows its entry with the roster, whose page on the team's side has the editor without the decisions.
  const ravens = await newTeam("Kyebando Ravens FC");
  await page.goto(`/t/${tenant.slug}/teams/${ravens.id}?tab=competitions`);
  await page.getByRole("button", { name: "Register for Metro League 2027" }).click();
  await page.getByRole("dialog").getByLabel("Note (optional)").fill("Our first season in the senior league.");
  await shoot(page, "team-register-dialog", [phone]);
  await page.getByRole("dialog").getByRole("button", { name: "Register" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByText("Registered: submitted")).toBeVisible();

  await page.goto(`/t/${tenant.slug}/teams/${kestrelsRoster.team.id}?tab=competitions`);
  await expect(page.getByRole("heading", { level: 3, name: "Entries (1)" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-competitions", [phone, ...widths]);
  await page.getByRole("link", { name: "Draft, 4 entries: Metro League 2027 roster" }).first().click();
  await expect(page.getByRole("heading", { level: 1, name: "Kisaasi Kestrels FC: roster" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Kisaasi Kestrels FC: competitions" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Add players" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-roster", [phone, ...widths]);
  await page.goto(`/t/${tenant.slug}/competitions/${competitionId}/editions/${editionId}?tab=rosters`);
  await expect(page.getByRole("heading", { level: 3, name: "Rosters (2)" })).toBeVisible();

  // T6e3: the Structure tab. The format draws at random: the draw runs over the two entrants with its seed shown; an
  // override puts Nakawa Nomads FC first with a reason (Move up); then the structure is published.
  await page.getByRole("tab", { name: "Structure" }).click();
  await expect(page.getByRole("heading", { name: "Not drawn" })).toBeVisible();
  await page.getByRole("tabpanel").getByRole("button", { name: "Run the draw" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Run the draw" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Drawn, not published" })).toBeVisible();
  await expect(page.getByText("At random, with a seed that is kept")).toBeVisible();
  await page.getByRole("tabpanel").getByRole("button", { name: "Override the draw" }).click();
  const override = page.getByRole("dialog");
  await override.getByRole("button", { name: "Move Nakawa Nomads FC up" }).click();
  await override.getByLabel("Reason").fill("Board decision, 30 January");
  await shoot(page, "edition-draw-override-dialog", [phone, ...widths]);
  await override.getByRole("button", { name: "Draw in this order" }).click();
  await expect(override).toHaveCount(0);
  await expect(page.getByText("A manual order, overriding the format's draw")).toBeVisible();
  await expect(page.getByRole("list", { name: "Earlier draws" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-structure", [phone, ...widths]);
  await page.getByRole("tabpanel").getByRole("button", { name: "Publish" }).click();
  await page.getByRole("dialog").getByRole("button", { name: "Publish" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Published", exact: true })).toBeVisible();
  await expect(page.getByRole("tabpanel").getByRole("button", { name: "Reopen" })).toBeVisible();

  // S10-T6a1: the Fixtures tab. Generate makes a draft in each of the two rounds; the bulk plan
  // dates them (T6a2), then the API puts them an hour apart, so each conflicts with the other: one team can't play both.
  await page.getByRole("tab", { name: "Fixtures" }).click();
  await expect(page.getByRole("heading", { level: 3, name: "Rounds" })).toBeVisible();
  await page.getByRole("tabpanel").getByRole("button", { name: "Generate fixtures" }).click();
  await expect(page.getByRole("dialog").getByRole("button", { name: "Generate fixtures" })).toBeEnabled();
  await shoot(page, "edition-generate-fixtures-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Generate fixtures" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByText("Made 2 draft fixtures.")).toBeVisible();

  // T6a2: the bulk plan dates both drafts; then each dialog of a draft.
  await page.getByRole("button", { name: "Set dates and venues" }).click();
  await page.getByRole("dialog").getByLabel("Start times").fill("14:00, 16:00");
  await shoot(page, "edition-set-dates-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Set dates and venues" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByText(/^Set the date of 2 drafts\./)).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-fixtures-dated", [phone, ...widths]);
  await page.getByRole("button", { name: /^Set date and venue: / }).first().click();
  await expect(page.getByRole("dialog").getByLabel("Start time")).toHaveValue("14:00");
  await shoot(page, "edition-schedule-fixture-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();
  await page.getByRole("button", { name: "Add a fixture" }).click();
  await expect(page.getByRole("dialog").getByLabel("Home")).toBeVisible();
  await shoot(page, "edition-add-fixture-dialog", [phone, ...widths]);
  await page.getByRole("dialog").getByRole("button", { name: "Cancel" }).click();

  // Both on one afternoon, by the API, for the conflicts.
  const fixturesPath = `/api/admin/v1/competitions/${competitionId}/editions/${editionId}/fixtures`;
  const drafts = (await (await request.get(fixturesPath, { headers })).json()) as { items: { id: string; version: number }[] };
  expect(drafts.items).toHaveLength(2);
  for (const [index, draft] of drafts.items.entries()) {
    const dated = await request.put(`${fixturesPath}/${draft.id}/schedule`, {
      headers: { ...headers, "If-Match": `"${draft.version}"` },
      data: { date: "2027-02-06", time: `${14 + index}:00`, venueId: null },
    });
    expect(dated.status(), await dated.text()).toBe(200);
    draft.version = ((await dated.json()) as { version: number }).version;
  }
  await page.reload();
  await expect(page.getByRole("list", { name: "Sat, 6 Feb 2027" })).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-fixtures", [phone, ...widths]);
  await page.getByRole("button", { name: "Only fixtures with conflicts (2)" }).click();
  await expect(page.getByText(/^Fix before publishing: One of its teams plays another fixture too close to it/)).toHaveCount(2);
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-fixtures-conflicts", [phone, ...widths]);

  // T6b1: publishing is refused while a team plays twice; the second fixture moved outside the edition's dates only warns, so
  // the tick publishes both. Then the structure can't be reopened.
  const publish = page.getByRole("dialog");
  await page.getByRole("button", { name: "Publish fixtures" }).click();
  await expect(publish.getByText(/^Publishes 2 fixtures\./)).toBeVisible();
  await publish.getByRole("button", { name: "Publish fixtures" }).click();
  await expect(publish.getByText(/^Fix before publishing: One of its teams/)).toHaveCount(2);
  await expect(publish.getByRole("checkbox")).toHaveCount(0);
  await shoot(page, "edition-publish-refused-dialog", [phone, ...widths]);
  await publish.getByRole("button", { name: "Cancel" }).click();
  const second = drafts.items[1]!;
  const moved = await request.put(`${fixturesPath}/${second.id}/schedule`, {
    headers: { ...headers, "If-Match": `"${second.version}"` },
    data: { date: "2028-02-05", time: "14:00", venueId: null },
  });
  expect(moved.status(), await moved.text()).toBe(200);
  await page.getByRole("button", { name: "Publish fixtures" }).click();
  await publish.getByRole("button", { name: "Publish fixtures" }).click();
  await expect(publish.getByText("Check: Its day is outside the edition's dates.")).toBeVisible();
  await expect(publish.getByRole("button", { name: "Publish fixtures" })).toBeDisabled();
  await publish.getByRole("checkbox", { name: /^I've reviewed these conflicts/ }).check();
  await shoot(page, "edition-publish-review-dialog", [phone, ...widths]);
  await publish.getByRole("button", { name: "Publish fixtures" }).click();
  await expect(publish).toHaveCount(0);
  await expect(page.getByText("Published 2 fixtures.")).toBeVisible();
  await page.getByRole("tab", { name: "Structure" }).click();
  await page.getByRole("tabpanel").getByRole("button", { name: "Reopen" }).click();
  await publish.getByLabel("Reason").fill("Board decision, 3 February");
  await publish.getByRole("button", { name: "Reopen" }).click();
  await expect(publish.getByRole("link", { name: "Go to fixtures" })).toBeVisible();
  await shoot(page, "edition-reopen-refused-dialog", [phone, ...widths]);
  await publish.getByRole("link", { name: "Go to fixtures" }).click();
  await expect(publish).toHaveCount(0);
  await expect(page.getByRole("heading", { level: 3, name: "Rounds" })).toBeVisible();

  // T6b2: round 1's published fixture is rescheduled, postponed and cancelled, then replaced; its history tells it all.
  const change = page.getByRole("dialog");
  await page.getByRole("button", { name: /^Reschedule: / }).click();
  await change.getByLabel("Start time").fill("15:30");
  await change.getByLabel("Reason").fill("The visitors arrive later");
  await change.getByLabel("Public note (optional)").fill("Starts later than announced.");
  await shoot(page, "edition-reschedule-dialog", [phone, ...widths]);
  await change.getByRole("button", { name: "Reschedule" }).click();
  await expect(change).toHaveCount(0);
  await expect(page.getByText(/^Rescheduled .*15:30/)).toBeVisible();
  await page.getByRole("button", { name: /^Postpone: / }).click();
  await change.getByLabel("Reason").fill("Waterlogged pitch");
  await shoot(page, "edition-postpone-dialog", [phone, ...widths]);
  await change.getByRole("button", { name: "Postpone" }).click();
  await expect(change).toHaveCount(0);
  await expect(page.getByText(/^Postponed .*\.$/)).toBeVisible();
  await page.getByRole("button", { name: /^Cancel fixture: / }).click();
  await change.getByLabel("Reason").fill("No free day before the season ends");
  await change.getByLabel("Public note (optional)").fill("No free day was left.");
  await change.getByRole("button", { name: "Cancel fixture" }).click();
  await expect(change).toHaveCount(0);
  await page.getByRole("button", { name: /^Add a replacement: / }).click();
  await change.getByRole("button", { name: "Add replacement" }).click();
  await expect(change).toHaveCount(0);
  await expect(page.getByText(/^Added a replacement for /)).toBeVisible();
  await expect(page.getByRole("button", { name: /^Add a replacement: / })).toHaveCount(0);
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "edition-fixtures-changed", [phone, ...widths]);
  await page.getByRole("button", { name: /^History: / }).click();
  await expect(change.getByRole("list", { name: "History" }).getByRole("listitem")).toHaveCount(4);
  await shoot(page, "edition-fixture-history-dialog", [phone, ...widths]);
  await change.getByRole("button", { name: "Close" }).first().click();

  // T6c1: the team's own page tells the same: the cancelled fixture with its public words, never its replacement, a draft.
  await page.goto(`/t/${tenant.slug}/teams/${kestrelsRoster.team.id}?tab=fixtures`);
  // All of them: which ones are still to come depends on the day this runs.
  await page.getByRole("button", { name: "All fixtures" }).click();
  await expect(page.getByRole("heading", { level: 3, name: "All fixtures" })).toBeVisible();
  await expect(page.getByRole("tabpanel").getByRole("listitem")).toHaveCount(2);
  await expect(page.getByRole("tabpanel").getByText("Cancelled", { exact: true })).toBeVisible();
  await expect(page.getByText("Public note: No free day was left.")).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "team-fixtures", [phone, ...widths]);

  // S10-T6c2: a quick match in a new competition, on a day without other fixtures, ends on its own Fixtures tab, published.
  await page.goto(`/t/${tenant.slug}/competitions`);
  await page.getByRole("button", { name: "Quick match" }).click();
  const quick = page.getByRole("dialog");
  await quick.getByLabel("A new one").check();
  await quick.getByLabel("Sport", { exact: true }).selectOption(template.sport.variant);
  await quick.getByLabel("Name", { exact: true }).fill("Friendlies");
  await shoot(page, "quick-match-competition-dialog", [phone, ...widths]);
  await quick.getByRole("button", { name: "Create and continue" }).click();
  await expect(quick.getByText("Friendlies was created. Now its first contest.")).toBeVisible();
  await quick.getByLabel("Rules", { exact: true }).selectOption({ index: 1 });
  for (const [side, club] of [
    ["Home team", "Bukoto Comets FC"],
    ["Away team", "Ntinda Swifts FC"],
  ] as const) {
    const field = quick.getByRole("group", { name: side });
    await field.getByLabel("Find a team").fill(club);
    await field.getByRole("button", { name: `Choose ${club}` }).click();
  }
  await quick.getByLabel("Date", { exact: true }).fill("2027-03-17");
  await quick.getByLabel("Start time", { exact: true }).fill("16:30");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "quick-match-dialog", [phone, ...widths]);
  await quick.getByRole("button", { name: "Create and publish" }).click();
  await expect(quick).toHaveCount(0);
  await expect(page).toHaveURL(/\?tab=fixtures$/);
  await expect(page.getByRole("list", { name: "Rounds" }).getByRole("button")).toContainText("1 published");

  // T6e1: Moses Okello, invited as Competition manager of Metro League only. Members & roles names his role with the
  // competition; signed in, he finds it under My competitions and opens its page, without the Competitions directory.
  const moses = { email: personEmail("moses.okello", tenant.slug), password: newPassword() };
  await acceptByApi(
    request,
    await inviteMember(request, { ...owner, tenantId: tenant.id }, moses.email, [
      { code: "COMPETITION_MANAGER", scopeType: "COMPETITION", scopeId: competitionId },
    ]),
    moses.password,
  );
  await signInByApi(request, owner.email, owner.password);
  await page.goto(`/t/${tenant.slug}/settings/members`);
  const mosesRow = page.getByRole("row").filter({ hasText: moses.email });
  await expect(mosesRow.getByRole("link", { name: "Metro League", exact: true })).toHaveAttribute(
    "href",
    `/t/${tenant.slug}/competitions/${competitionId}`,
  );
  await page.getByRole("button", { name: `Change ${moses.email}` }).click();
  await page.getByRole("menuitem", { name: "Change roles" }).click();
  const mosesRole = page.getByRole("dialog").getByText("Competition manager — Metro League", { exact: true });
  await expect(mosesRole).toBeVisible();
  await expect(loading(page)).toHaveCount(0);
  await page.getByRole("dialog").getByRole("group", { name: "Roles for one competition" }).scrollIntoViewIfNeeded();
  await shoot(page, "roles-dialog-competition-role", [phone, ...widths]);
  await page.keyboard.press("Escape");
  const mosesContext = await browser.newContext();
  const mosesPage = await mosesContext.newPage();
  await signIn(mosesPage, moses.email, moses.password);
  await expect(mosesPage.getByRole("heading", { level: 1, name: tenant.name })).toBeVisible();
  const mine = mosesPage.getByRole("navigation", { name: "Workspace" }).getByRole("list", { name: "My competitions" });
  await expect(mine.getByRole("link", { name: "Metro League" })).toBeVisible();
  await expect(mosesPage.getByRole("navigation", { name: "Workspace" }).getByRole("link", { name: "Competitions" })).toHaveCount(0);
  await expect(mosesPage.getByRole("link", { name: "Metro League" }).last()).toBeVisible();
  await shoot(mosesPage, "competition-manager-overview", widths);
  await mine.getByRole("link", { name: "Metro League" }).click();
  await expect(mosesPage.getByRole("heading", { level: 1, name: "Metro League" })).toBeVisible();
  await expect(mosesPage.getByRole("link", { name: "Edit details" })).toBeVisible();
  await mosesContext.close();

  await page.goto(`/t/${tenant.slug}/competitions/${competitionId}?tab=editions`);
  await expect(page.getByRole("heading", { level: 1, name: "Metro League" })).toBeVisible();
  await expect(page.getByRole("tabpanel").getByRole("link", { name: "2027" }).first()).toBeVisible();

  // T6b2: the competition's Edit details, then New edition from its Editions tab (the wizard with it chosen).
  await page.getByRole("link", { name: "Edit details" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Edit details" })).toBeVisible();
  await page.getByLabel("Short name (optional)").fill("Metro");
  await page.getByLabel("Description (optional)").fill("The association's league for its senior clubs, Saturdays from February.");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "competition-edit-details", [phone, ...widths]);
  await page.getByRole("button", { name: "Save" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Metro League" })).toBeVisible();

  await page.getByRole("tab", { name: "Editions" }).click();
  await page.getByRole("tabpanel").getByRole("link", { name: "New edition" }).click();
  await expect(page.getByRole("heading", { level: 2, name: "Basics" })).toBeVisible();
  await page.getByLabel("Label").fill("2028");
  await page.getByLabel("First day").fill("2028-02-05");
  await page.getByLabel("Last day").fill("2028-11-25");
  await expect(loading(page)).toHaveCount(0);
  await shoot(page, "competition-new-edition-basics", [phone, ...widths]);
});
