import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answer } from "@/test/render";
import { AcceptInvitation } from "./accept-invitation";

type InvitedRole = components["schemas"]["LookupInvitationRoleResponse"];

const registrar: InvitedRole = { code: "REGISTRAR", scopeType: "TENANT", scopeId: null, scopeName: null };

const invitation = (accountExists: boolean, roles: InvitedRole[] = [registrar]): Answer => ({
  status: 200,
  body: {
    tenantDisplayName: "Kampala Metro Sports Association",
    email: "brian.ssemakula@kmsa.example",
    roleCodes: [...new Set(roles.map((role) => role.code))],
    roles,
    expiresAt: "2026-10-27T09:00:00Z",
    accountExists,
  },
});

const signedOut: Answer = { status: 401, body: problem("AUTH_UNAUTHENTICATED", 401) };
const signedInAs = (email: string): Answer => ({
  status: 200,
  body: { id: "0199a3f0-0000-7000-8000-000000000001", email, platformRoles: [], tenants: [] },
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  window.history.replaceState(null, "", "/");
});

function openLink() {
  window.history.replaceState(null, "", "/accept-invitation?token=invite-secret");
  renderWithQuery(<AcceptInvitation />);
}

describe("AcceptInvitation", () => {
  it("creates the account with the chosen password when the email has none", async () => {
    const requests = fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(false),
      "GET /api/account/v1/me": signedOut,
      "POST /api/account/v1/invitations/accept": {
        status: 200,
        body: { tenantId: "0199a3f0-0000-7000-8000-00000000000a", membershipId: "0199a3f0-0000-7000-8000-00000000000b" },
      },
    });
    openLink();

    expect(await screen.findByRole("heading", { name: "Join Kampala Metro Sports Association" })).toBeTruthy();
    expect(
      screen.getByText(
        "You're invited as Registrar. The invitation is for brian.ssemakula@kmsa.example and works until 27 October 2026.",
      ),
    ).toBeTruthy();
    fireEvent.change(screen.getByLabelText("Choose a password"), { target: { value: "a long enough passphrase" } });
    fireEvent.change(screen.getByLabelText("Type it again"), { target: { value: "a long enough passphrase" } });
    fireEvent.click(screen.getByRole("button", { name: "Create account and accept" }));

    expect(await screen.findByRole("heading", { name: "You've joined Kampala Metro Sports Association" })).toBeTruthy();
    expect(requests.find((r) => r.path.endsWith("/lookup"))!.body).toEqual({ token: "invite-secret" });
    expect(requests.find((r) => r.path.endsWith("/accept"))!.body).toEqual({
      token: "invite-secret",
      password: "a long enough passphrase",
    });
    expect(window.location.search).toBe("");
  });

  it("asks an existing account to sign in on the page, then accepts as that user", async () => {
    let session: Answer = signedOut;
    const requests = fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(true),
      "GET /api/account/v1/me": () => session,
      "POST /api/account/v1/login": () => {
        session = signedInAs("brian.ssemakula@kmsa.example");
        return { status: 204 };
      },
      "POST /api/account/v1/invitations/accept": {
        status: 200,
        body: { tenantId: "0199a3f0-0000-7000-8000-00000000000a", membershipId: "0199a3f0-0000-7000-8000-00000000000b" },
      },
    });
    openLink();

    const email = (await screen.findByLabelText("Email")) as HTMLInputElement;
    expect(email.value).toBe("brian.ssemakula@kmsa.example");
    fireEvent.change(screen.getByLabelText("Password"), { target: { value: "his own passphrase" } });
    fireEvent.click(screen.getByRole("button", { name: "Sign in" }));
    fireEvent.click(await screen.findByRole("button", { name: "Accept invitation" }));

    expect(await screen.findByRole("link", { name: "Continue" })).toBeTruthy();
    expect(requests.find((r) => r.path.endsWith("/accept"))!.body).toEqual({ token: "invite-secret", password: null });
  });

  it("tells someone signed in as another user who the invitation is for (#50 N2)", async () => {
    fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(false),
      "GET /api/account/v1/me": signedInAs("grace.nakato@kmsa.example"),
    });
    openLink();

    expect(await screen.findByText("You're signed in as grace.nakato@kmsa.example")).toBeTruthy();
    expect(screen.getByText(/Accepting creates a new account for that address/)).toBeTruthy();
    expect(screen.getByRole("button", { name: "Sign out" })).toBeTruthy();
    expect(screen.getByLabelText("Choose a password")).toBeTruthy();
  });

  it("signing out of another account keeps the invitation open for a new account", async () => {
    let session: Answer = signedInAs("grace.nakato@kmsa.example");
    const requests = fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(false),
      "GET /api/account/v1/me": () => session,
      "POST /api/account/v1/logout": () => {
        session = signedOut;
        return { status: 204 };
      },
    });
    openLink();

    fireEvent.click(await screen.findByRole("button", { name: "Sign out" }));

    await waitFor(() => expect(screen.queryByText(/You're signed in as/)).toBeNull());
    expect(screen.getByLabelText("Choose a password")).toBeTruthy();
    const lookups = requests.filter((r) => r.path.endsWith("/lookup"));
    expect(lookups.length).toBeGreaterThan(1);
    expect(lookups.every((r) => (r.body as { token: string }).token === "invite-secret")).toBe(true);
  });

  it("shows the API's refusal of the chosen password under the field", async () => {
    fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(false),
      "GET /api/account/v1/me": signedOut,
      "POST /api/account/v1/invitations/accept": {
        status: 400,
        body: problem("AUTH_PASSWORD_REJECTED", 400, {
          detail: "Passwords must use at least 4 different characters.",
          errors: [{ field: "password", code: "AUTH_PASSWORD_REJECTED" }],
        }),
      },
    });
    openLink();

    fireEvent.change(await screen.findByLabelText("Choose a password"), { target: { value: "aaaaaaaaaaaaaaaa" } });
    fireEvent.change(screen.getByLabelText("Type it again"), { target: { value: "aaaaaaaaaaaaaaaa" } });
    fireEvent.click(screen.getByRole("button", { name: "Create account and accept" }));

    expect(await screen.findByText("Passwords must use at least 4 different characters.")).toBeTruthy();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("offers no accept button to the wrong user when the invited email has an account", async () => {
    fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(true),
      "GET /api/account/v1/me": signedInAs("grace.nakato@kmsa.example"),
    });
    openLink();

    expect(await screen.findByText(/Sign out, then sign in as that account/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Accept invitation" })).toBeNull();
  });

  it("explains an expired invitation", async () => {
    fakeApi({
      "POST /api/account/v1/invitations/lookup": { status: 410, body: problem("AUTH_INVITATION_EXPIRED", 410) },
      "GET /api/account/v1/me": signedOut,
    });
    openLink();

    expect(await screen.findByText("The invitation has expired. Ask for a new invitation.")).toBeTruthy();
    await waitFor(() => expect(screen.queryByRole("button", { name: /accept/i })).toBeNull());
  });

  // S08-T5d3: a team role reads with its team's name and category from the lookup; a name the lookup can't give is
  // said to be unavailable, never shown as an ID.
  it("names each team role with its team, and says when a team's name isn't available", async () => {
    fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(false, [
        registrar,
        {
          code: "TEAM_MANAGER",
          scopeType: "TEAM",
          scopeId: "0199a3f0-0000-7000-8000-0000000000c1",
          scopeName: "Kisaasi Kestrels FC Senior Men",
        },
        { code: "TEAM_MANAGER", scopeType: "TEAM", scopeId: "0199a3f0-0000-7000-8000-0000000000c2", scopeName: null },
      ]),
      "GET /api/account/v1/me": signedOut,
    });
    openLink();

    expect(
      await screen.findByText(
        "You're invited as Registrar, Team manager for Kisaasi Kestrels FC Senior Men, Team manager for a team whose " +
          "name isn't available. The invitation is for brian.ssemakula@kmsa.example and works until 27 October 2026.",
      ),
    ).toBeTruthy();
    expect(screen.queryByText(/0199a3f0/)).toBeNull();
  });

  it("names a competition role with its competition, and says when its name isn't available (S09-T6e1)", async () => {
    fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(false, [
        {
          code: "COMPETITION_MANAGER",
          scopeType: "COMPETITION",
          scopeId: "0199a3f0-0000-7000-8000-0000000009c1",
          scopeName: "Metro League",
        },
        { code: "SCORER", scopeType: "COMPETITION", scopeId: "0199a3f0-0000-7000-8000-0000000009c2", scopeName: null },
      ]),
      "GET /api/account/v1/me": signedOut,
    });
    openLink();

    expect(
      await screen.findByText(
        "You're invited as Competition manager for Metro League, Scorer for a competition whose name isn't available. " +
          "The invitation is for brian.ssemakula@kmsa.example and works until 27 October 2026.",
      ),
    ).toBeTruthy();
  });
});

describe("once the invitation is accepted", () => {
  it("still says You've joined after a reconnect", async () => {
    let accepted = false;
    fakeApi({
      "POST /api/account/v1/invitations/lookup": () =>
        accepted ? { status: 409, body: problem("AUTH_INVITATION_ALREADY_ACCEPTED", 409) } : invitation(true),
      "GET /api/account/v1/me": signedInAs("brian.ssemakula@kmsa.example"),
      "POST /api/account/v1/invitations/accept": () => {
        accepted = true;
        return { status: 200, body: { tenantId: "0199a3f0-0000-7000-8000-00000000000a", membershipId: "0199a3f0-0000-7000-8000-00000000000b" } };
      },
    });
    openLink();
    fireEvent.click(await screen.findByRole("button", { name: "Accept invitation" }));
    expect(await screen.findByRole("link", { name: "Continue" })).toBeTruthy();
    await reconnect();
    expect(screen.getByRole("heading").textContent).toBe("You've joined Kampala Metro Sports Association");
  });

  it("reads the user's organisations again once accepted, so Continue finds the new one", async () => {
    const requests = fakeApi({
      "POST /api/account/v1/invitations/lookup": invitation(true),
      "GET /api/account/v1/me": signedInAs("brian.ssemakula@kmsa.example"),
      "POST /api/account/v1/invitations/accept": {
        status: 200,
        body: { tenantId: "0199a3f0-0000-7000-8000-00000000000a", membershipId: "0199a3f0-0000-7000-8000-00000000000b" },
      },
    });
    openLink();
    fireEvent.click(await screen.findByRole("button", { name: "Accept invitation" }));
    await screen.findByRole("link", { name: "Continue" });
    await waitFor(() => expect(requests.filter((request) => request.path === "/api/account/v1/me")).toHaveLength(2));
  });
});
