// Accounts for the admin tests. The platform administrator is this run's (playwright.config.ts, start-api.sh); every
// other person is invited by it with a run-unique address, so a run never depends on another run's data.
import { expect, type APIRequestContext, type Page } from "@playwright/test";
import { linkFromEmail } from "./mailpit";
import { open } from "./pages";

export const platformAdmin = {
  email: process.env.MSP_E2E_ADMIN_EMAIL!,
  password: process.env.MSP_E2E_ADMIN_PASSWORD!,
};

const run = process.env.MSP_E2E_RUN!;

/** A run-unique address for a fictional person (pilot-customer.md), e.g. `grace.nakato.3fa1c2d4.kmsa@msp-e2e.example`. */
export function personEmail(name: string, tenantSlug: string): string {
  return `${name}.${run}.${tenantSlug}@msp-e2e.example`;
}

/** Every state-changing call through the admin app's rewrite carries X-CSRF (S03 D7). */
const csrf = { "X-CSRF": "1" };

export async function signInByApi(request: APIRequestContext, email: string, password: string) {
  const response = await request.post("/api/account/v1/login", { data: { email, password }, headers: csrf });
  expect(response.status(), "sign-in").toBe(204);
}

/** The ID of the active tenant with `slug`, read by the platform administrator. */
export async function tenantId(request: APIRequestContext, slug: string): Promise<string> {
  const tenants = await request.get("/api/platform/v1/tenants", { params: { status: "ACTIVE", limit: 100 } });
  expect(tenants.status()).toBe(200);
  const { items } = (await tenants.json()) as { items: { id: string; slug: string }[] };
  const tenant = items.find((item) => item.slug === slug);
  expect(tenant, `tenant ${slug}`).toBeDefined();
  return tenant!.id;
}

/** The platform administrator invites `email` as the owner of a tenant the test created; returns the accept link. */
export async function inviteOwnerOf(request: APIRequestContext, id: string, email: string): Promise<string> {
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  const invited = await request.post(`/api/platform/v1/tenants/${id}/owner-invitations`, {
    data: { email },
    headers: csrf,
  });
  expect(invited.status(), "owner invitation").toBe(201);

  return linkFromEmail(request, email, "/accept-invitation");
}

/** The platform administrator creates and activates a tenant of this run's own (fictional, pilot-customer.md style). */
/** `publicEnabled` turns the tenant's public site on (off by default, as the API's create). */
export async function createTenant(
  request: APIRequestContext,
  slug: string,
  displayName: string,
  { publicEnabled = false }: { publicEnabled?: boolean } = {},
): Promise<string> {
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  const created = await request.post("/api/platform/v1/tenants", {
    data: {
      slug,
      legalName: displayName,
      displayName,
      countryCode: "UG",
      timeZone: "Africa/Kampala",
      defaultLocale: "en-UG",
      currencyCode: "UGX",
      publicEnabled,
    },
    headers: csrf,
  });
  expect(created.status(), "create tenant").toBe(201);
  const { id } = (await created.json()) as { id: string };
  const activated = await request.post(`/api/platform/v1/tenants/${id}/activate`, { headers: csrf });
  expect(activated.status(), "activate tenant").toBe(200);
  await assignSubscription(request, id);
  return id;
}

export type OwnTenant = { id: string; slug: string; name: string };

/**
 * A tenant of this run's own, created and activated as `createTenant` does: a test-only name (pilot-customer.md, "Other
 * tenants") made run-unique. Specs that add members use one rather than KMSA or ELSSC, which stay the manual demo and
 * would otherwise pass STANDARD's staff limit on a reused database (S06-T7a).
 */
export async function ownTenant(
  request: APIRequestContext,
  slug: string,
  name: string,
  options: { publicEnabled?: boolean } = {},
): Promise<OwnTenant> {
  const tenant = { slug: `${slug}-${run}`, name: `${name} ${run}` };
  return { ...tenant, id: await createTenant(request, tenant.slug, tenant.name, options) };
}

/** A date in Kampala `days` from today, as the API's dates (`2026-10-23`): subscription days are the tenant's (S04 D3). */
export function kampalaDate(days: number): string {
  const today = new Intl.DateTimeFormat("en-CA", { timeZone: "Africa/Kampala" }).format(new Date());
  const date = new Date(`${today}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

/**
 * Gives a tenant a STANDARD period from yesterday to 179 days ahead (yesterday, so it has started even if Kampala's date
 * turns between this runner and the API, #66 R7), as the signed-in platform administrator of `request`, so an
 * activated tenant has full access instead of being read-only (S04 D9, D18). Specs about the subscription use the
 * console's Subscription panel instead (admin-demo, admin-platform).
 */
export async function assignSubscription(request: APIRequestContext, id: string) {
  const assigned = await request.post(`/api/platform/v1/tenants/${id}/subscription/periods`, {
    data: { planCode: "STANDARD", kind: "PAID", startsOn: kampalaDate(-1), endsOn: kampalaDate(179) },
    headers: csrf,
  });
  expect(assigned.status(), "assign subscription").toBe(201);
}

export async function suspendTenant(request: APIRequestContext, id: string, reason: string) {
  await signInByApi(request, platformAdmin.email, platformAdmin.password);
  const suspended = await request.post(`/api/platform/v1/tenants/${id}/suspend`, {
    data: { reason },
    headers: csrf,
  });
  expect(suspended.status(), "suspend tenant").toBe(200);
}

/** A role an invitation grants at a team (S08 D14): `TEAM_MANAGER` and the team's ID. */
/** A role held at one team or one competition (S08 D14, S09 D24). */
export type ScopedRole = { code: string; scopeType: "TEAM" | "COMPETITION"; scopeId: string };

/**
 * A member who can invite (signed in as `inviter`) invites `email` with tenant-wide role codes, or with roles at a team
 * or a competition;
 * returns the email's accept link.
 */
export async function inviteMember(
  request: APIRequestContext,
  inviter: { email: string; password: string; tenantId: string },
  email: string,
  roles: string[] | ScopedRole[],
): Promise<string> {
  await signInByApi(request, inviter.email, inviter.password);
  const invited = await request.post("/api/admin/v1/invitations", {
    data: roles.every((role) => typeof role === "string") ? { email, roleCodes: roles } : { email, roles },
    headers: { ...csrf, "X-Tenant-Id": inviter.tenantId },
  });
  expect(invited.status(), "member invitation").toBe(201);

  return linkFromEmail(request, email, "/accept-invitation");
}

/** Accepts an invitation for a new account through the API, so a test can start from a member who can sign in. */
export async function acceptByApi(request: APIRequestContext, link: string, password: string) {
  const token = new URL(link).searchParams.get("token");
  const accepted = await request.post("/api/account/v1/invitations/accept", { data: { token, password }, headers: csrf });
  expect(accepted.status(), `accept: ${await accepted.text()}`).toBe(200);
}

export async function signIn(page: Page, email: string, password: string) {
  await open(page, "/sign-in");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
}

export const newPassword = () => `e2e ${run} ${Math.random().toString(36).slice(2)} passphrase`;
