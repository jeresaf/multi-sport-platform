// Organisations, teams and venues made through the admin API (S07), for specs that set a scene before the screens.
import { expect, type APIRequestContext } from "@playwright/test";

type Member = { tenantId: string };
type Created = { id: string; version: number; slug: string };

/**
 * Sends a Registry command as the signed-in member of `request`: `version` becomes `If-Match`, `status` is the
 * answer the scene expects (201 for a create, 200 for a change).
 */
export async function registry(
  request: APIRequestContext,
  member: Member,
  path: string,
  data: Record<string, unknown>,
  { status = 201, version }: { status?: number; version?: number } = {},
): Promise<Created> {
  const headers: Record<string, string> = { "X-CSRF": "1", "X-Tenant-Id": member.tenantId };
  if (version !== undefined) headers["If-Match"] = `"${version}"`;
  const sent = await request.post(`/api/admin/v1/${path}`, { data, headers });
  expect(sent.status(), `${path}: ${await sent.text()}`).toBe(status);
  return (await sent.json()) as Created;
}

/** The admin read of a team (its slug and version), as the signed-in member of `request`. */
export async function readTeam(request: APIRequestContext, member: Member, id: string) {
  const read = await request.get(`/api/admin/v1/teams/${id}`, { headers: { "X-Tenant-Id": member.tenantId } });
  expect(read.status(), `team read: ${await read.text()}`).toBe(200);
  return (await read.json()) as Created & { name: string };
}

/** The tenant's `MAX_TEAMS` usage, read as the platform administrator signed in on `request`. */
export async function teamsUsed(request: APIRequestContext, tenantId: string): Promise<number | null> {
  const read = await request.get(`/api/platform/v1/tenants/${tenantId}/subscription`);
  expect(read.status(), `subscription: ${await read.text()}`).toBe(200);
  const { usage } = (await read.json()) as { usage: { code: string; used: number | null }[] };
  return usage.find((quota) => quota.code === "MAX_TEAMS")?.used ?? null;
}
