// Tenant settings → Members & roles: controls follow the capabilities and the membership state machine, reasons
// are asked for, role changes are chained with If-Match, owner-only choices are offered to owners only.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { errorMessage } from "@msp/api-client/errors";
import { rolesAssignableAt } from "@msp/api-client/roles";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { humanizeCode } from "@/lib/codes";
import { fakeApi, problem, renderWithQuery, type Answer } from "@/test/render";
import { competition, listItem as competitionListItem, series, underSeventeen } from "@/test/competitions";
import { kingfishers, listItem, meteors, sparrows } from "@/test/teams";
import TenantWorkspaceLayout from "../../layout";
import MembersPage from "./page";
import { teamWithCategory } from "../../teams/membership-words";
import { roleChanges } from "./roles-dialog";

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa" }),
  usePathname: () => "/t/kmsa/settings/members",
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const tenantId = "0199a3f0-0000-7000-8000-00000000000a";
const me = (roles: string[]): Answer => ({
  status: 200,
  body: {
    id: "0199a3f0-0000-7000-8000-000000000001",
    email: "grace.nakato@kmsa.example",
    platformRoles: [],
    tenants: [
      {
        tenantId,
        slug: "kmsa",
        displayName: "Kampala Metro Sports Association",
        status: "ACTIVE",
        roles,
        assignments: roles.map((roleCode) => ({ roleCode, scopeType: "TENANT", scopeId: null })),
      },
    ],
  },
});
const role = (roleCode: string, n: number) => ({
  assignmentId: `0199a3f0-0000-7000-8000-0000000002${n}0`,
  roleCode,
  scopeType: "TENANT",
  scopeId: null,
  grantedAt: "2026-10-18T09:00:00Z",
});
/** Team manager of one team (S08 D14). */
const teamRole = (teamId: string, n: number) => ({ ...role("TEAM_MANAGER", n), scopeType: "TEAM", scopeId: teamId });
const brian = {
  membershipId: "0199a3f0-0000-7000-8000-000000000101",
  userId: "0199a3f0-0000-7000-8000-000000000011",
  email: "brian.ssemakula@kmsa.example",
  status: "ACTIVE",
  joinedAt: "2026-10-18T09:00:00Z",
  invitedBy: null,
  statusReason: null,
  statusChangedAt: null,
  roles: [role("REGISTRAR", 1)],
  version: 5,
};
const members = (items: unknown[]): Answer => ({ status: 200, body: { items, page: { nextCursor: null, hasMore: false } } });
const ownerInvitation = {
  invitationId: "0199a3f0-0000-7000-8000-000000000301",
  email: "moses.okello@kmsa.example",
  roleCodes: ["TENANT_OWNER"],
  roles: [{ code: "TENANT_OWNER", scopeType: "TENANT", scopeId: null }],
  status: "PENDING",
  invitedBy: "0199a3f0-0000-7000-8000-000000000001",
  invitedAt: "2026-10-19T09:00:00Z",
  expiresAt: "2026-10-26T09:00:00Z",
  emailSentAt: "2026-10-19T09:00:05Z",
  revokedAt: null,
  version: 1,
};
const viewerInvitation = {
  ...ownerInvitation,
  invitationId: "0199a3f0-0000-7000-8000-000000000302",
  email: "esther.nabirye@kmsa.example",
  roleCodes: ["VIEWER"],
  roles: [{ code: "VIEWER", scopeType: "TENANT", scopeId: null }],
};

const ownerActions = [
  "membership.read",
  "membership.invite",
  "membership.suspend",
  "membership.restore",
  "membership.remove",
  "role.assign",
  "role.revoke",
  "invitation.revoke",
];

function open(roles: string[], actions: string[], answers: Record<string, Answer | (() => Answer)> = {}) {
  const requests = fakeApi({
    "GET /api/account/v1/me": me(roles),
    "GET /api/admin/v1/me/capabilities": { status: 200, body: tenantCapabilities(actions) },
    "GET /api/admin/v1/members": members([brian]),
    "GET /api/admin/v1/invitations": members([ownerInvitation, viewerInvitation]),
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <MembersPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const openMenu = (name: string) =>
  fireEvent.pointerDown(screen.getByRole("button", { name }), { button: 0, ctrlKey: false, pointerType: "mouse" });

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  localStorage.clear();
});

describe("members & roles", () => {
  it("shows a viewer the members and invitations with nothing to change", async () => {
    open(["VIEWER"], ["membership.read"]);

    expect(await screen.findByText(brian.email)).toBeTruthy();
    expect(screen.getAllByText("Registrar").length).toBeGreaterThan(0);
    expect(await screen.findByText(viewerInvitation.email)).toBeTruthy();
    expect(screen.queryByRole("button", { name: `Change ${brian.email}` })).toBeNull();
    expect(screen.queryByRole("button", { name: "Invite someone" })).toBeNull();
    expect(screen.queryByRole("button", { name: /^Revoke the invitation/ })).toBeNull();
  });

  it("asks for a reason before suspending, then sends it with the member's version", async () => {
    const requests = open(["TENANT_OWNER"], ownerActions, {
      "POST /api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101/suspend": {
        status: 200,
        body: { ...brian, status: "SUSPENDED", version: 6 },
      },
    });

    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    expect(screen.queryByRole("menuitem", { name: "Restore" })).toBeNull();
    fireEvent.click(await screen.findByRole("menuitem", { name: "Suspend" }));

    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    expect(await dialog.findByText(/Give a reason/)).toBeTruthy();
    expect(requests.some((request) => request.path.endsWith("/suspend"))).toBe(false);

    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "  Left the association  " } });
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const suspend = requests.find((request) => request.path.endsWith("/suspend"))!;
    expect(suspend.body).toEqual({ reason: "Left the association" });
    expect(suspend.headers.get("If-Match")).toBe('"5"');
    expect(suspend.headers.get("X-Tenant-Id")).toBe(tenantId);
    // The member left the list with their menu button: focus goes to the section's heading.
    await waitFor(() => expect(document.activeElement?.id).toBe("members-heading"));
  });

  it("keeps the last-owner refusal in the dialog", async () => {
    open(["TENANT_OWNER"], ownerActions, {
      "POST /api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101/remove": {
        status: 409,
        body: problem("AUTH_LAST_OWNER", 409),
      },
    });

    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Remove" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "Duplicate account" } });
    fireEvent.click(dialog.getByRole("button", { name: "Remove" }));

    expect(await dialog.findByText(errorMessage("AUTH_LAST_OWNER")!)).toBeTruthy();
    expect(screen.getByRole("dialog")).toBeTruthy();
  });

  it("offers a suspended member restore, not suspend", async () => {
    open(["TENANT_OWNER"], ownerActions, {
      "GET /api/admin/v1/members": members([{ ...brian, status: "SUSPENDED", statusReason: "Unpaid fees" }]),
    });

    expect((await screen.findAllByText("Unpaid fees")).length).toBeGreaterThan(0);
    openMenu(`Change ${brian.email}`);
    expect(await screen.findByRole("menuitem", { name: "Restore" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Suspend" })).toBeNull();
  });

  it("grants and takes away roles one request at a time, each with the version the last one returned", async () => {
    const requests = open(["TENANT_OWNER"], ownerActions, {
      "POST /api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101/roles": {
        status: 201,
        body: { ...brian, roles: [role("REGISTRAR", 1), role("VIEWER", 2)], version: 6 },
      },
      [`POST /api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101/roles/${role("REGISTRAR", 1).assignmentId}/revoke`]:
        { status: 200, body: { ...brian, roles: [role("VIEWER", 2)], version: 7 } },
    });

    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Change roles" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.click(dialog.getByRole("checkbox", { name: "Viewer" }));
    fireEvent.click(dialog.getByRole("checkbox", { name: "Registrar" }));
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const changes = requests.filter((request) => request.method === "POST");
    expect(changes.map((request) => request.headers.get("If-Match"))).toEqual(['"5"', '"6"']);
    expect(changes[0]!.body).toEqual({ roleCode: "VIEWER" });
    expect(changes[1]!.path.endsWith("/revoke")).toBe(true);
  });

  it("says which roles were already saved when a later one is refused", async () => {
    open(["TENANT_OWNER"], ownerActions, {
      "POST /api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101/roles": {
        status: 201,
        body: { ...brian, roles: [role("REGISTRAR", 1), role("VIEWER", 2)], version: 6 },
      },
      [`POST /api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101/roles/${role("REGISTRAR", 1).assignmentId}/revoke`]:
        { status: 409, body: problem("AUTH_CONCURRENCY_CONFLICT", 409) },
    });

    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Change roles" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.click(dialog.getByRole("checkbox", { name: "Viewer" }));
    fireEvent.click(dialog.getByRole("checkbox", { name: "Registrar" }));
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    expect(await dialog.findByText("This record changed since you opened it")).toBeTruthy();
    expect(dialog.getByText("Already saved: Viewer granted.")).toBeTruthy();
  });

  it("doesn't offer an administrator the changes only an owner can make", async () => {
    const owner = {
      ...brian,
      membershipId: "0199a3f0-0000-7000-8000-000000000102",
      email: "daniel.kato@kmsa.example",
      roles: [role("TENANT_OWNER", 4)],
    };
    open(["TENANT_ADMIN"], ownerActions, { "GET /api/admin/v1/members": members([brian, owner]) });

    // An owner's membership: roles can still be looked at and changed (bar the owner role), nothing else.
    await screen.findByText(owner.email);
    openMenu(`Change ${owner.email}`);
    expect(await screen.findByRole("menuitem", { name: "Change roles" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Suspend" })).toBeNull();
    expect(screen.queryByRole("menuitem", { name: "Remove" })).toBeNull();
    fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("menu")).toBeNull());

    await screen.findByText(ownerInvitation.email);
    expect(screen.queryByRole("button", { name: `Revoke the invitation to ${ownerInvitation.email}` })).toBeNull();
    expect(screen.getByRole("button", { name: `Revoke the invitation to ${viewerInvitation.email}` })).toBeTruthy();

    openMenu(`Change ${brian.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Change roles" }));
    const roles = within(await screen.findByRole("dialog"));
    expect(roles.getByRole("checkbox", { name: "Tenant owner" }).hasAttribute("disabled")).toBe(true);
    fireEvent.click(roles.getByRole("button", { name: "Cancel" }));

    fireEvent.click(screen.getByRole("button", { name: "Invite someone" }));
    const invite = within(await screen.findByRole("dialog"));
    expect(invite.queryByRole("checkbox", { name: "Tenant owner" })).toBeNull();
  });

  it("invites with the chosen roles, and puts 'already a member' under the email", async () => {
    const requests = open(["TENANT_OWNER"], ownerActions, {
      "POST /api/admin/v1/invitations": { status: 409, body: problem("AUTH_ALREADY_MEMBER", 409) },
    });

    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Email"), { target: { value: brian.email } });
    fireEvent.click(dialog.getByRole("checkbox", { name: "Viewer" }));
    fireEvent.click(dialog.getByRole("button", { name: "Send invitation" }));

    await waitFor(() => expect(dialog.getByLabelText("Email").getAttribute("aria-invalid")).toBe("true"));
    expect(requests.find((request) => request.method === "POST")!.body).toEqual({
      email: brian.email,
      roles: [{ code: "VIEWER", scopeType: "TENANT" }],
    });
    expect(dialog.queryByText("That didn't work")).toBeNull();
  });
});

/** `GET /api/admin/v1/tenant/subscription` with only the staff users' usage (S04 D15). */
const staffUsage = (used: number, limit: number): Answer => ({
  status: 200,
  body: {
    today: "2026-10-30",
    timeZone: "Africa/Kampala",
    current: null,
    next: null,
    entitlements: [],
    usage: [{ code: "MAX_STAFF_USERS", measured: true, used, limit, warning: used >= limit * 0.8 }],
  },
});

describe("members & roles: what the tenant can't do now (S04 D19)", () => {
  it("shows an owner of a read-only tenant every change disabled, with why", async () => {
    open(["TENANT_OWNER"], [], {
      "GET /api/admin/v1/me/capabilities": {
        status: 200,
        body: readOnlyCapabilities(
          ["membership.read", "tenant.subscription.read"],
          ownerActions.filter((action) => action !== "membership.read"),
        ),
      },
      "GET /api/admin/v1/tenant/subscription": staffUsage(2, 100),
    });

    await screen.findByText(brian.email);
    await screen.findByText(viewerInvitation.email);
    for (const id of ["members-unavailable", "invitations-unavailable"]) {
      expect(document.getElementById(id)?.textContent).toBe("Read-only: the subscription was cancelled");
    }
    const change = screen.getByRole("button", { name: `Change ${brian.email}` });
    expect(change.hasAttribute("disabled")).toBe(true);
    expect(change.getAttribute("aria-describedby")).toBe("members-unavailable");
    const invite = screen.getByRole("button", { name: "Invite someone" });
    expect(invite.hasAttribute("disabled")).toBe(true);
    expect(invite.getAttribute("aria-describedby")).toBe("invitations-unavailable");
    const revokes = screen.getAllByRole("button", { name: /^Revoke the invitation/ });
    expect(revokes).toHaveLength(2);
    expect(revokes.every((button) => button.hasAttribute("disabled"))).toBe(true);
    // Nothing on the page can change anything (the shell's menus are outside it).
    const enabled = within(screen.getByRole("main"))
      .getAllByRole("button")
      .filter((button) => !button.hasAttribute("disabled"));
    expect(enabled.map((button) => button.getAttribute("aria-label") ?? button.textContent)).toEqual([]);
  });

  it("keeps the changes hidden from a viewer of a read-only tenant: their roles don't allow them", async () => {
    const requests = open(["VIEWER"], [], {
      "GET /api/admin/v1/me/capabilities": {
        status: 200,
        body: readOnlyCapabilities(["membership.read", "tenant.subscription.read"], []),
      },
      "GET /api/admin/v1/tenant/subscription": staffUsage(2, 100),
    });

    await screen.findByText(brian.email);
    await screen.findByText(viewerInvitation.email);
    // Someone who can't invite doesn't pay for the usage count (#73 R3).
    expect(requests.some((request) => request.path === "/api/admin/v1/tenant/subscription")).toBe(false);
    expect(screen.queryByRole("button", { name: `Change ${brian.email}` })).toBeNull();
    expect(screen.queryByRole("button", { name: "Invite someone" })).toBeNull();
    expect(document.getElementById("members-unavailable")).toBeNull();
  });

  it("disables inviting once every staff seat is taken, saying what the plan allows", async () => {
    open(["TENANT_OWNER"], [...ownerActions, "tenant.subscription.read"], {
      "GET /api/admin/v1/tenant/subscription": staffUsage(5, 5),
    });

    const invite = await screen.findByRole("button", { name: "Invite someone" });
    await waitFor(() => expect(invite.hasAttribute("disabled")).toBe(true));
    expect(document.getElementById("invitations-unavailable")?.textContent).toBe("Your plan allows 5 staff users.");
    // Revoking frees a seat: it stays enabled.
    expect(
      screen.getAllByRole("button", { name: /^Revoke the invitation/ }).every((button) => !button.hasAttribute("disabled")),
    ).toBe(true);
  });

  it("shows the staff users in the invite dialog, and reads them again when the quota refuses", async () => {
    let used = 4;
    const requests = open(["TENANT_OWNER"], [...ownerActions, "tenant.subscription.read"], {
      "GET /api/admin/v1/tenant/subscription": () => staffUsage(used, 5),
      "POST /api/admin/v1/invitations": () => {
        used = 5;
        return { status: 403, body: problem("ENTITLEMENT_QUOTA_EXCEEDED", 403, { detail: "Your plan allows 5 staff users." }) };
      },
    });

    const invite = await screen.findByRole("button", { name: "Invite someone" });
    await waitFor(() => expect(requests.some((request) => request.path === "/api/admin/v1/tenant/subscription")).toBe(true));
    fireEvent.click(invite);
    const dialog = within(await screen.findByRole("dialog"));
    expect(await dialog.findByText(/4 of 5 staff users/)).toBeTruthy();
    expect(dialog.getByText("Near the limit")).toBeTruthy();

    fireEvent.change(dialog.getByLabelText("Email"), { target: { value: "moses.okello@kmsa.example" } });
    fireEvent.click(dialog.getByLabelText("Viewer"));
    fireEvent.click(dialog.getByRole("button", { name: "Send invitation" }));

    expect(await dialog.findByText(/Your plan allows 5 staff users/)).toBeTruthy();
    // Behind the dialog, so hidden from the accessibility tree while it is open.
    await waitFor(() =>
      expect(screen.getByRole("button", { name: "Invite someone", hidden: true }).hasAttribute("disabled")).toBe(true),
    );
  });
});

describe("members & roles: refusals and the owner's own rules", () => {
  const suspendPath = "POST /api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101/suspend";

  async function suspendBrian() {
    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Suspend" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "Season break" } });
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));
    return dialog;
  }

  it("says the member changed since the list was read, and Reload reads it again", async () => {
    const requests = open(["TENANT_OWNER"], ownerActions, {
      [suspendPath]: { status: 409, body: problem("AUTH_CONCURRENCY_CONFLICT", 409) },
    });

    const dialog = await suspendBrian();
    fireEvent.click(await dialog.findByRole("button", { name: "Reload" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() =>
      expect(requests.filter((request) => request.path === "/api/admin/v1/members").length).toBe(2),
    );
  });

  it("reads the list again when the member's status changed meanwhile", async () => {
    const requests = open(["TENANT_OWNER"], ownerActions, {
      [suspendPath]: { status: 409, body: problem("AUTH_MEMBERSHIP_TRANSITION_INVALID", 409) },
    });

    const dialog = await suspendBrian();

    expect(await dialog.findByText(errorMessage("AUTH_MEMBERSHIP_TRANSITION_INVALID")!)).toBeTruthy();
    await waitFor(() =>
      expect(requests.filter((request) => request.path === "/api/admin/v1/members").length).toBe(2),
    );
  });

  it("offers an owner every change on another owner, the owner role included", async () => {
    const owner = { ...brian, roles: [role("TENANT_OWNER", 4)] };
    open(["TENANT_OWNER"], ownerActions, { "GET /api/admin/v1/members": members([owner]) });

    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    expect(await screen.findByRole("menuitem", { name: "Suspend" })).toBeTruthy();
    expect(screen.getByRole("menuitem", { name: "Remove" })).toBeTruthy();
    fireEvent.click(screen.getByRole("menuitem", { name: "Change roles" }));
    const roles = within(await screen.findByRole("dialog"));
    expect(roles.getByRole("checkbox", { name: "Tenant owner" }).hasAttribute("disabled")).toBe(false);
  });

  it("marks the user's own row and says so before they change their own access", async () => {
    const self = { ...brian, userId: "0199a3f0-0000-7000-8000-000000000001", email: "grace.nakato@kmsa.example" };
    open(["TENANT_OWNER"], ownerActions, { "GET /api/admin/v1/members": members([self]) });

    const row = (await screen.findByText("You")).closest("tr")!;
    expect(within(row).getByText(self.email)).toBeTruthy();
    openMenu(`Change ${self.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Remove" }));
    expect(within(await screen.findByRole("dialog")).getByText("This is you:")).toBeTruthy();
    fireEvent.click(within(screen.getByRole("dialog")).getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

    openMenu(`Change ${self.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Change roles" }));
    expect(within(await screen.findByRole("dialog")).getByText("These are your own roles:")).toBeTruthy();
  });

  it("says the workspace is gone once the user has suspended themselves (#58 re-review Q1)", async () => {
    const self = {
      ...brian,
      userId: "0199a3f0-0000-7000-8000-000000000001",
      email: "grace.nakato@kmsa.example",
      roles: [role("TENANT_ADMIN", 5)],
    };
    let suspended = false;
    const gone: Answer = { status: 403, body: problem("AUTH_TENANT_FORBIDDEN", 403) };
    open(["TENANT_ADMIN"], ownerActions, {
      // `me` lists active memberships only: after the change the tenant is no longer the user's.
      "GET /api/account/v1/me": () => {
        const answer = me(["TENANT_ADMIN"]);
        return suspended ? { ...answer, body: { ...(answer.body as object), tenants: [] } } : answer;
      },
      "GET /api/admin/v1/me/capabilities": () =>
        suspended ? gone : { status: 200, body: tenantCapabilities(ownerActions) },
      "GET /api/admin/v1/members": () => (suspended ? gone : members([self])),
      "GET /api/admin/v1/invitations": () => (suspended ? gone : members([])),
      [`POST /api/admin/v1/members/${self.membershipId}/suspend`]: () => {
        suspended = true;
        return { status: 200, body: { ...self, status: "SUSPENDED", version: 6 } };
      },
    });

    await screen.findByRole("button", { name: `Change ${self.email}` });
    openMenu(`Change ${self.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Suspend" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Reason"), { target: { value: "Stepping down" } });
    fireEvent.click(dialog.getByRole("button", { name: "Suspend" }));

    expect(await screen.findByRole("heading", { level: 1, name: "Page not found" })).toBeTruthy();
    expect(screen.queryByRole("heading", { name: "Members" })).toBeNull();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("says when an invitation's email hasn't gone out yet, and that it never will once it isn't pending", async () => {
    const revoked = { ...ownerInvitation, status: "REVOKED", emailSentAt: null, revokedAt: "2026-10-19T09:00:01Z" };
    open(["TENANT_OWNER"], ownerActions, {
      "GET /api/admin/v1/invitations": members([{ ...viewerInvitation, emailSentAt: null }, revoked]),
    });

    expect((await screen.findAllByText("Not sent yet")).length).toBe(1);
    expect(within(screen.getByText(revoked.email).closest("tr")!).getByText("Not sent")).toBeTruthy();
  });

  it("lists expired invitations on their own, with when they expired", async () => {
    const expired = { ...viewerInvitation, status: "EXPIRED", expiresAt: "2026-10-12T09:00:00Z" };
    const requests = open(["TENANT_OWNER"], ownerActions, { "GET /api/admin/v1/invitations": members([expired]) });

    fireEvent.change(await screen.findByLabelText("Invitations to show"), { target: { value: "EXPIRED" } });

    await waitFor(() =>
      expect(requests.some((r) => r.path === "/api/admin/v1/invitations" && r.search === "?status=EXPIRED")).toBe(true),
    );
    const row = (await screen.findByText(expired.email)).closest("tr")!;
    expect(within(row).getByText(/^Expired /)).toBeTruthy();
    expect(within(row).queryByText("—")).toBeNull();
  });
});

describe("revoking an invitation", () => {
  it("sends no If-Match: sending the email changes the version the list read", async () => {
    const requests = open(["TENANT_OWNER"], ownerActions, {
      [`POST /api/admin/v1/invitations/${viewerInvitation.invitationId}/revoke`]: {
        status: 200,
        body: { ...viewerInvitation, status: "REVOKED", version: 3 },
      },
    });

    fireEvent.click(await screen.findByRole("button", { name: `Revoke the invitation to ${viewerInvitation.email}` }));
    fireEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Revoke" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const revoke = requests.find((request) => request.path.endsWith("/revoke"))!;
    expect(revoke.headers.get("If-Match")).toBeNull();
    expect(revoke.headers.get("X-CSRF")).toBe("1");
  });
});

describe("roleChanges", () => {
  it("grants the new roles and takes away only tenant-wide ones no longer chosen, the others left as they are", () => {
    const member = {
      ...brian,
      roles: [role("REGISTRAR", 1), { ...role("SCORER", 3), scopeType: "COMPETITION", scopeId: "x" }],
    } as Parameters<typeof roleChanges>[0];

    expect(roleChanges(member, new Set(["VIEWER"]))).toEqual({
      assign: [{ roleCode: "VIEWER", scope: null, label: "Viewer" }],
      revoke: [{ roleCode: "REGISTRAR", assignmentId: role("REGISTRAR", 1).assignmentId, label: "Registrar" }],
    });
  });

  it("grants a team role not held and takes away one no longer chosen, leaving the others", () => {
    const member = {
      ...brian,
      roles: [role("REGISTRAR", 1), teamRole(meteors.id, 6), teamRole(kingfishers.id, 7)],
    } as Parameters<typeof roleChanges>[0];
    const chosen = [
      { roleCode: "TEAM_MANAGER", scopeType: "TEAM" as const, scopeId: meteors.id, name: "Mutundwe Meteors FC Senior Men" },
      { roleCode: "TEAM_MANAGER", scopeType: "TEAM" as const, scopeId: sparrows.id, name: "Seeta Sparrows FC Under-17" },
    ];

    expect(roleChanges(member, new Set(["REGISTRAR"]), chosen, () => "Kireka Kingfishers FC Senior Men")).toEqual({
      assign: [
        {
          roleCode: "TEAM_MANAGER",
          scope: { type: "TEAM", id: sparrows.id },
          label: "Team manager — Seeta Sparrows FC Under-17",
        },
      ],
      revoke: [
        {
          roleCode: "TEAM_MANAGER",
          assignmentId: teamRole(kingfishers.id, 7).assignmentId,
          label: "Team manager — Kireka Kingfishers FC Senior Men",
        },
      ],
    });
  });

  it("tells a competition role from a team role held at the same ID, and grants one at a competition", () => {
    const shared = "0199a3f0-0000-7000-8000-0000000009c1";
    const member = {
      ...brian,
      roles: [teamRole(shared, 6), { ...role("COMPETITION_MANAGER", 8), scopeType: "COMPETITION", scopeId: shared }],
    } as Parameters<typeof roleChanges>[0];
    const chosen = [
      { roleCode: "TEAM_MANAGER", scopeType: "TEAM" as const, scopeId: shared, name: "Mutundwe Meteors FC Senior Men" },
      { roleCode: "COMPETITION_MANAGER", scopeType: "COMPETITION" as const, scopeId: "c2", name: "Metro Under-17 Cup" },
    ];

    expect(roleChanges(member, new Set(), chosen, () => "Metro Sevens Series")).toEqual({
      assign: [
        {
          roleCode: "COMPETITION_MANAGER",
          scope: { type: "COMPETITION", id: "c2" },
          label: "Competition manager — Metro Under-17 Cup",
        },
      ],
      revoke: [
        {
          roleCode: "COMPETITION_MANAGER",
          assignmentId: role("COMPETITION_MANAGER", 8).assignmentId,
          label: "Competition manager — Metro Sevens Series",
        },
      ],
    });
  });
});

describe("members & roles: team roles (S08 D20)", () => {
  const meteorsName = "Mutundwe Meteors FC Senior Men";
  const memberPath = "/api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101";
  const withTeamRead = [...ownerActions, "team.read"];
  const teamReads = {
    [`GET /api/admin/v1/teams/${meteors.id}`]: { status: 200, body: meteors },
    [`GET /api/admin/v1/teams/${sparrows.id}`]: { status: 200, body: sparrows },
  };
  const search = (items: unknown[]): Answer => ({ status: 200, body: { items, page: { nextCursor: null, hasMore: false } } });

  const openRoles = async () => {
    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Change roles" }));
    return within(await screen.findByRole("dialog"));
  };
  const addTeam = async (dialog: ReturnType<typeof within>, typed: string, name: string) => {
    fireEvent.change(dialog.getByLabelText("Find a team"), { target: { value: typed } });
    fireEvent.click(await dialog.findByRole("button", { name: `Choose ${name}` }));
    fireEvent.click(dialog.getByRole("button", { name: `Add Team manager — ${name}` }));
  };

  it("names each team role with its team and category, with a link to the team", async () => {
    const manager = { ...brian, roles: [role("REGISTRAR", 1), teamRole(meteors.id, 6)] };
    const invited = {
      ...viewerInvitation,
      roleCodes: ["TEAM_MANAGER"],
      roles: [{ code: "TEAM_MANAGER", scopeType: "TEAM", scopeId: sparrows.id }],
    };
    open(["TENANT_OWNER"], withTeamRead, {
      ...teamReads,
      "GET /api/admin/v1/members": members([manager]),
      "GET /api/admin/v1/invitations": members([invited]),
    });

    const links = await screen.findAllByRole("link", { name: meteorsName });
    expect(links[0]!.getAttribute("href")).toBe(`/t/kmsa/teams/${meteors.id}`);
    expect(screen.getAllByText("Team manager —", { exact: false }).length).toBeGreaterThan(0);
    expect((await screen.findAllByRole("link", { name: teamWithCategory(sparrows) })).length).toBeGreaterThan(0);
  });

  it("gives a member Team manager for the team chosen, with the team as the scope", async () => {
    const requests = open(["TENANT_OWNER"], withTeamRead, {
      ...teamReads,
      "GET /api/admin/v1/teams": search([listItem(meteors)]),
      [`POST ${memberPath}/roles`]: { status: 201, body: { ...brian, roles: [role("REGISTRAR", 1), teamRole(meteors.id, 6)], version: 6 } },
    });

    const dialog = await openRoles();
    await addTeam(dialog, "Meteors", meteorsName);
    expect(dialog.getByText(`Team manager — ${meteorsName}`)).toBeTruthy();
    // The Add button is gone with the choice: the focus goes back to the search, and the addition is announced.
    await waitFor(() => expect(document.activeElement).toBe(dialog.getByLabelText("Find a team")));
    expect(dialog.getByText(`Team manager — ${meteorsName} added.`)).toBeTruthy();
    // A team already chosen for the role is found again but can't be chosen twice.
    fireEvent.change(dialog.getByLabelText("Find a team"), { target: { value: "Meteors" } });
    expect((await dialog.findByRole("button", { name: `Choose ${meteorsName}` })).hasAttribute("disabled")).toBe(true);
    expect(dialog.getByText("Already chosen as Team manager.")).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const post = requests.find((request) => request.method === "POST")!;
    expect(post.headers.get("If-Match")).toBe('"5"');
    expect(post.body).toEqual({ roleCode: "TEAM_MANAGER", scopeType: "TEAM", scopeId: meteors.id });
  });

  it("takes a team role away with its assignment", async () => {
    const manager = { ...brian, roles: [role("REGISTRAR", 1), teamRole(meteors.id, 6)] };
    const revoke = `POST ${memberPath}/roles/${teamRole(meteors.id, 6).assignmentId}/revoke`;
    const requests = open(["TENANT_OWNER"], withTeamRead, {
      ...teamReads,
      "GET /api/admin/v1/members": members([manager]),
      [revoke]: { status: 200, body: { ...brian, version: 6 } },
    });

    const dialog = await openRoles();
    fireEvent.click(await dialog.findByRole("button", { name: `Remove Team manager — ${meteorsName}` }));
    expect(dialog.getByText("No team roles.")).toBeTruthy();
    // The Remove button is gone with its role: the focus goes to the list it left, now empty.
    await waitFor(() => expect(document.activeElement?.textContent).toBe("No team roles."));
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(requests.filter((request) => request.method === "POST").map((request) => request.path)).toEqual([
      revoke.replace("POST ", ""),
    ]);
  });

  it("says in the dialog when the server can't find the team (archived or gone meanwhile)", async () => {
    open(["TENANT_OWNER"], withTeamRead, {
      ...teamReads,
      "GET /api/admin/v1/teams": search([listItem(meteors)]),
      [`POST ${memberPath}/roles`]: { status: 422, body: problem("AUTH_SCOPE_NOT_FOUND", 422) },
    });

    const dialog = await openRoles();
    fireEvent.change(dialog.getByLabelText("Find a team"), { target: { value: "Meteors" } });
    fireEvent.click(await dialog.findByRole("button", { name: `Choose ${meteorsName}` }));
    fireEvent.click(dialog.getByRole("button", { name: `Add Team manager — ${meteorsName}` }));
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    expect(await dialog.findByText(errorMessage("AUTH_SCOPE_NOT_FOUND")!)).toBeTruthy();
  });

  it("says choosing a team needs the teams when the user can't read them", async () => {
    open(["TENANT_OWNER"], ownerActions);

    const dialog = await openRoles();
    expect(dialog.getByText("Choosing a team needs access to the teams.")).toBeTruthy();
    expect(dialog.queryByLabelText("Find a team")).toBeNull();
  });

  it("invites with a team role alone, and puts the server's refusal of that team under it", async () => {
    const requests = open(["TENANT_OWNER"], withTeamRead, {
      ...teamReads,
      "GET /api/admin/v1/teams": search([listItem(meteors)]),
      "POST /api/admin/v1/invitations": {
        status: 422,
        body: problem("AUTH_SCOPE_NOT_FOUND", 422, {
          errors: [{ field: "roles[0].scopeId", code: "AUTH_SCOPE_NOT_FOUND" }],
        }),
      },
    });

    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Email"), { target: { value: "ivan.mugisha@kmsa.example" } });
    fireEvent.click(dialog.getByRole("button", { name: "Send invitation" }));
    expect(await dialog.findByText("Choose at least one role.")).toBeTruthy();

    await addTeam(dialog, "Meteors", meteorsName);
    fireEvent.click(dialog.getByRole("button", { name: "Send invitation" }));

    expect(await dialog.findByRole("alert")).toBeTruthy();
    expect(dialog.getByRole("alert").textContent).toBe(errorMessage("AUTH_SCOPE_NOT_FOUND"));
    expect(requests.find((request) => request.method === "POST")!.body).toEqual({
      email: "ivan.mugisha@kmsa.example",
      roles: [{ code: "TEAM_MANAGER", scopeType: "TEAM", scopeId: meteors.id }],
    });
    expect(dialog.queryByText("That didn't work")).toBeNull();
  });

  it("chains a team grant and a team removal in one save, each with the version the last one returned", async () => {
    const manager = { ...brian, roles: [role("REGISTRAR", 1), teamRole(meteors.id, 6)] };
    const revoke = `POST ${memberPath}/roles/${teamRole(meteors.id, 6).assignmentId}/revoke`;
    const requests = open(["TENANT_OWNER"], withTeamRead, {
      ...teamReads,
      "GET /api/admin/v1/members": members([manager]),
      "GET /api/admin/v1/teams": search([listItem(sparrows)]),
      [`POST ${memberPath}/roles`]: { status: 201, body: { ...manager, version: 6 } },
      [revoke]: { status: 409, body: problem("AUTH_CONCURRENCY_CONFLICT", 409) },
    });

    const dialog = await openRoles();
    await addTeam(dialog, "Sparrows", teamWithCategory(sparrows));
    fireEvent.click(await dialog.findByRole("button", { name: `Remove Team manager — ${meteorsName}` }));
    // The next role takes the focus.
    await waitFor(() =>
      expect(document.activeElement).toBe(
        dialog.getByRole("button", { name: `Remove Team manager — ${teamWithCategory(sparrows)}` }),
      ),
    );
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    expect(
      await dialog.findByText(`Already saved: Team manager — ${teamWithCategory(sparrows)} granted.`),
    ).toBeTruthy();
    const changes = requests.filter((request) => request.method === "POST");
    expect(changes.map((request) => request.headers.get("If-Match"))).toEqual(['"5"', '"6"']);
    expect(changes[0]!.body).toEqual({ roleCode: "TEAM_MANAGER", scopeType: "TEAM", scopeId: sparrows.id });
    expect(changes[1]!.path).toBe(revoke.replace("POST ", ""));
  });

  it("reads no team without the teams' read, and says the names aren't available", async () => {
    const manager = { ...brian, roles: [teamRole(meteors.id, 6)] };
    const requests = open(["TENANT_OWNER"], ownerActions, { ...teamReads, "GET /api/admin/v1/members": members([manager]) });

    expect((await screen.findAllByText("Team (name not available)")).length).toBeGreaterThan(0);
    expect(screen.queryByRole("link", { name: meteorsName })).toBeNull();
    expect(requests.some((request) => request.path.startsWith("/api/admin/v1/teams"))).toBe(false);
  });

  it("puts each refused role where it is shown: a tenant-wide one under those roles, a team one under its team", async () => {
    open(["TENANT_OWNER"], withTeamRead, {
      ...teamReads,
      "GET /api/admin/v1/teams": search([listItem(meteors)]),
      "POST /api/admin/v1/invitations": {
        status: 400,
        body: problem("AUTH_ROLE_NOT_ASSIGNABLE", 400, {
          errors: [
            { field: "roles[0].code", code: "AUTH_ROLE_NOT_ASSIGNABLE" },
            { field: "roles[1].scopeId", code: "AUTH_SCOPE_NOT_FOUND" },
          ],
        }),
      },
    });

    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Email"), { target: { value: "ivan.mugisha@kmsa.example" } });
    fireEvent.click(dialog.getByRole("checkbox", { name: "Viewer" }));
    await addTeam(dialog, "Meteors", meteorsName);
    fireEvent.click(dialog.getByRole("button", { name: "Send invitation" }));

    expect(await dialog.findByText(errorMessage("AUTH_ROLE_NOT_ASSIGNABLE")!)).toBeTruthy();
    const teamError = dialog.getByText(errorMessage("AUTH_SCOPE_NOT_FOUND")!);
    expect(dialog.getByRole("button", { name: `Remove Team manager — ${meteorsName}` }).getAttribute("aria-describedby")).toBe(
      teamError.id,
    );
    expect(dialog.queryByText("That didn't work")).toBeNull();
  });

  it("says every distinct refusal of the organisation-wide roles under them, not only the first", async () => {
    open(["TENANT_OWNER"], withTeamRead, {
      "POST /api/admin/v1/invitations": {
        status: 400,
        body: problem("AUTH_ROLE_NOT_ASSIGNABLE", 400, {
          errors: [
            { field: "roles[0].code", code: "AUTH_ROLE_NOT_ASSIGNABLE" },
            { field: "roles[1].code", code: "AUTH_OWNER_REQUIRED" },
          ],
        }),
      },
    });

    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Email"), { target: { value: "ivan.mugisha@kmsa.example" } });
    fireEvent.click(dialog.getByRole("checkbox", { name: "Registrar" }));
    fireEvent.click(dialog.getByRole("checkbox", { name: "Viewer" }));
    fireEvent.click(dialog.getByRole("button", { name: "Send invitation" }));

    const said = await dialog.findByText(errorMessage("AUTH_ROLE_NOT_ASSIGNABLE")!, { exact: false });
    expect(said.textContent).toContain(errorMessage("AUTH_OWNER_REQUIRED"));
    expect(dialog.queryByText("That didn't work")).toBeNull();
  });
});

describe("members & roles: competition roles (S09 D24)", () => {
  const memberPath = "/api/admin/v1/members/0199a3f0-0000-7000-8000-000000000101";
  const withCompetitionRead = [...ownerActions, "competition.read"];
  const competitionRole = (competitionId: string, n: number) => ({
    ...role("COMPETITION_MANAGER", n),
    scopeType: "COMPETITION",
    scopeId: competitionId,
  });
  const competitionReads = {
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: series },
    [`GET /api/admin/v1/competitions/${underSeventeen.id}`]: { status: 200, body: underSeventeen },
  };
  const search = (items: unknown[]): Answer => ({ status: 200, body: { items, page: { nextCursor: null, hasMore: false } } });

  const openRoles = async () => {
    await screen.findByText(brian.email);
    openMenu(`Change ${brian.email}`);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Change roles" }));
    return within(await screen.findByRole("dialog"));
  };

  it("names each competition role with its competition, with a link to it", async () => {
    const manager = { ...brian, roles: [competitionRole(series.id, 8)] };
    const invited = {
      ...viewerInvitation,
      roleCodes: ["COMPETITION_MANAGER"],
      roles: [{ code: "COMPETITION_MANAGER", scopeType: "COMPETITION", scopeId: underSeventeen.id }],
    };
    open(["TENANT_OWNER"], withCompetitionRead, {
      ...competitionReads,
      "GET /api/admin/v1/members": members([manager]),
      "GET /api/admin/v1/invitations": members([invited]),
    });

    const links = await screen.findAllByRole("link", { name: series.name });
    expect(links[0]!.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}`);
    expect(screen.getAllByText("Competition manager —", { exact: false }).length).toBeGreaterThan(0);
    expect((await screen.findAllByRole("link", { name: underSeventeen.name })).length).toBeGreaterThan(0);
  });

  it("gives a member Competition manager for the competition chosen, and keeps an archived one out", async () => {
    const archived = competition({ id: "0199a3f0-0000-7000-8000-0000000009c9", name: "Metro Night League", status: "ARCHIVED" });
    const requests = open(["TENANT_OWNER"], withCompetitionRead, {
      ...competitionReads,
      "GET /api/admin/v1/competitions": search([competitionListItem(series), competitionListItem(archived)]),
      [`POST ${memberPath}/roles`]: { status: 201, body: { ...brian, version: 6 } },
    });

    const dialog = await openRoles();
    const competitions = within(dialog.getByRole("group", { name: "Roles for one competition" }));
    expect(competitions.getByText("No competition roles.")).toBeTruthy();
    fireEvent.change(competitions.getByLabelText("Find a competition"), { target: { value: "Metro" } });
    expect((await competitions.findByRole("button", { name: "Choose Metro Night League" })).hasAttribute("disabled")).toBe(true);
    expect(competitions.getByText("Archived: unarchive it to give a role there.")).toBeTruthy();
    fireEvent.click(competitions.getByRole("button", { name: `Choose ${series.name}` }));
    fireEvent.click(competitions.getByRole("button", { name: `Add Competition manager — ${series.name}` }));
    expect(competitions.getByText(`Competition manager — ${series.name}`)).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const post = requests.find((request) => request.method === "POST")!;
    expect(post.body).toEqual({ roleCode: "COMPETITION_MANAGER", scopeType: "COMPETITION", scopeId: series.id });
  });

  it("offers each role assignable at a competition, describing the one chosen, and grants it", async () => {
    const requests = open(["TENANT_OWNER"], withCompetitionRead, {
      ...competitionReads,
      "GET /api/admin/v1/competitions": search([competitionListItem(series)]),
      [`POST ${memberPath}/roles`]: { status: 201, body: { ...brian, version: 6 } },
    });

    const dialog = await openRoles();
    const competitions = within(dialog.getByRole("group", { name: "Roles for one competition" }));
    const roleSelect = competitions.getByLabelText("Role") as HTMLSelectElement;
    expect([...roleSelect.options].map((option) => option.textContent)).toEqual(
      rolesAssignableAt("COMPETITION").map((role) => humanizeCode(role.code)),
    );
    fireEvent.change(roleSelect, { target: { value: "SCORER" } });
    const scorer = rolesAssignableAt("COMPETITION").find((role) => role.code === "SCORER")!;
    expect(document.getElementById(roleSelect.getAttribute("aria-describedby")!)?.textContent).toBe(scorer.description);
    fireEvent.change(competitions.getByLabelText("Find a competition"), { target: { value: "Sevens" } });
    fireEvent.click(await competitions.findByRole("button", { name: `Choose ${series.name}` }));
    fireEvent.click(competitions.getByRole("button", { name: `Add Scorer — ${series.name}` }));
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(requests.find((request) => request.method === "POST")!.body).toEqual({
      roleCode: "SCORER",
      scopeType: "COMPETITION",
      scopeId: series.id,
    });
  });

  it("reads no competition without the competitions' read, and says the names aren't available", async () => {
    const manager = { ...brian, roles: [competitionRole(series.id, 8)] };
    const requests = open(["TENANT_OWNER"], ownerActions, {
      ...competitionReads,
      "GET /api/admin/v1/members": members([manager]),
    });

    expect((await screen.findAllByText("Competition (name not available)")).length).toBeGreaterThan(0);
    expect(screen.queryByRole("link", { name: series.name })).toBeNull();
    expect(requests.some((request) => request.path.startsWith("/api/admin/v1/competitions"))).toBe(false);
  });

  it("takes a competition role away with its assignment, leaving the team roles", async () => {
    const manager = { ...brian, roles: [competitionRole(series.id, 8), teamRole(meteors.id, 6)] };
    const revoke = `POST ${memberPath}/roles/${competitionRole(series.id, 8).assignmentId}/revoke`;
    const requests = open(["TENANT_OWNER"], [...withCompetitionRead, "team.read"], {
      ...competitionReads,
      [`GET /api/admin/v1/teams/${meteors.id}`]: { status: 200, body: meteors },
      "GET /api/admin/v1/members": members([manager]),
      [revoke]: { status: 200, body: { ...brian, version: 6 } },
    });

    const dialog = await openRoles();
    fireEvent.click(await dialog.findByRole("button", { name: `Remove Competition manager — ${series.name}` }));
    expect(dialog.getByText("No competition roles.")).toBeTruthy();
    expect(dialog.getByText(`Team manager — ${teamWithCategory(meteors)}`)).toBeTruthy();
    fireEvent.click(dialog.getByRole("button", { name: "Save roles" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(requests.filter((request) => request.method === "POST").map((request) => request.path)).toEqual([
      revoke.replace("POST ", ""),
    ]);
  });

  it("invites with a competition role alone, and puts its refusal under it", async () => {
    const requests = open(["TENANT_OWNER"], withCompetitionRead, {
      "GET /api/admin/v1/competitions": search([competitionListItem(series)]),
      "POST /api/admin/v1/invitations": {
        status: 422,
        body: problem("AUTH_SCOPE_NOT_FOUND", 422, { errors: [{ field: "roles[0].scopeId", code: "AUTH_SCOPE_NOT_FOUND" }] }),
      },
    });

    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const dialog = within(await screen.findByRole("dialog"));
    fireEvent.change(dialog.getByLabelText("Email"), { target: { value: "moses.okello@kmsa.example" } });
    fireEvent.change(dialog.getByLabelText("Find a competition"), { target: { value: "Sevens" } });
    fireEvent.click(await dialog.findByRole("button", { name: `Choose ${series.name}` }));
    fireEvent.click(dialog.getByRole("button", { name: `Add Competition manager — ${series.name}` }));
    fireEvent.click(dialog.getByRole("button", { name: "Send invitation" }));

    expect((await dialog.findByRole("alert")).textContent).toBe(errorMessage("AUTH_SCOPE_NOT_FOUND"));
    expect(requests.find((request) => request.method === "POST")!.body).toEqual({
      email: "moses.okello@kmsa.example",
      roles: [{ code: "COMPETITION_MANAGER", scopeType: "COMPETITION", scopeId: series.id }],
    });
  });
});

describe("choosing a competition for a role", () => {
  const reads = [...ownerActions, "competition.read", "team.read"];
  const found = (hasMore = false): Record<string, Answer> => ({
    "GET /api/admin/v1/competitions": {
      status: 200,
      body: { items: [competitionListItem(series)], page: { nextCursor: hasMore ? "next" : null, hasMore } },
    },
  });

  it("doesn't add a role twice after switching the role to one held at the competition chosen", async () => {
    open(["TENANT_OWNER"], reads, found());
    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const dialog = within(await screen.findByRole("dialog"));
    const field = within(dialog.getByRole("group", { name: "Roles for one competition" }));
    const choose = async () => {
      fireEvent.change(field.getByLabelText("Find a competition"), { target: { value: "Sevens" } });
      fireEvent.click(await field.findByRole("button", { name: `Choose ${series.name}` }));
    };
    await choose();
    fireEvent.click(field.getByRole("button", { name: `Add Competition manager — ${series.name}` }));
    fireEvent.change(field.getByLabelText("Role"), { target: { value: "SCORER" } });
    await choose();
    fireEvent.change(field.getByLabelText("Role"), { target: { value: "COMPETITION_MANAGER" } });
    expect(field.getByText("Already chosen as Competition manager.")).toBeTruthy();
    const again = field.getByRole("button", { name: `Add Competition manager — ${series.name}` });
    expect(again).toHaveProperty("disabled", true);
    fireEvent.click(again);
    expect(within(field.getByRole("list", { name: "Competition roles chosen" })).getAllByRole("listitem")).toHaveLength(1);
  });

  it("says a competition already chosen is chosen, not that none was found", async () => {
    open(["TENANT_OWNER"], reads, found());
    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const dialog = within(await screen.findByRole("dialog"));
    const field = within(dialog.getByRole("group", { name: "Roles for one competition" }));
    fireEvent.change(field.getByLabelText("Find a competition"), { target: { value: "Sevens" } });
    fireEvent.click(await field.findByRole("button", { name: `Choose ${series.name}` }));
    fireEvent.change(field.getByLabelText("Find another competition"), { target: { value: "Sevens" } });
    expect((await field.findAllByText(`${series.name} is already chosen. Nothing else was found.`)).length).toBeGreaterThan(0);
    expect(field.queryByText("No competition found for “Sevens”.")).toBeNull();
  });

  it("says when a search found more than it lists", async () => {
    open(["TENANT_OWNER"], reads, found(true));
    fireEvent.click(await screen.findByRole("button", { name: "Invite someone" }));
    const field = within(within(await screen.findByRole("dialog")).getByRole("group", { name: "Roles for one competition" }));
    fireEvent.change(field.getByLabelText("Find a competition"), { target: { value: "Metro" } });
    await field.findByRole("button", { name: `Choose ${series.name}` });
    const words = "Only the first 1 are listed: type more of the name to find others.";
    expect(field.getAllByText(words).map((item) => item.getAttribute("role"))).toEqual(["status", null]);
  });
});
