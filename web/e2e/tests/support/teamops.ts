// Player memberships and staff assignments made through the admin API (S08), for specs that set a scene before the
// screens.
import { expect, type APIRequestContext } from "@playwright/test";

type Member = { tenantId: string };
type Created = { id: string; version: number };

async function post(request: APIRequestContext, member: Member, path: string, data: Record<string, unknown>) {
  const sent = await request.post(`/api/admin/v1/${path}`, {
    data,
    headers: { "X-CSRF": "1", "X-Tenant-Id": member.tenantId },
  });
  expect(sent.status(), `${path}: ${await sent.text()}`).toBe(201);
  return (await sent.json()) as Created;
}

/** Adds a player to a team as the signed-in member of `request` (`CreatePlayerMembershipRequest`). */
export function addPlayer(
  request: APIRequestContext,
  member: Member,
  teamId: string,
  data: { personId: string; startDate?: string; position?: string | null; shirtNumber?: string },
) {
  return post(request, member, `teams/${teamId}/player-memberships`, data);
}

/** Adds a person to a team's staff in a role as the signed-in member of `request` (`CreateStaffAssignmentRequest`). */
export function addStaff(
  request: APIRequestContext,
  member: Member,
  teamId: string,
  data: { personId: string; role: string; startDate?: string },
) {
  return post(request, member, `teams/${teamId}/staff-assignments`, data);
}
