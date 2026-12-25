// The signed-in shell: the guard, the tenant workspace's navigation from the capabilities, blocked and unknown
// tenants, the switcher and the user menu.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fullAccess, tenantCapabilities } from "@/test/capabilities";
import { fakeApi, problem, renderWithQuery, type Answer } from "@/test/render";
import { team } from "@/test/teams";
import SignedInLayout from "./layout";
import PlatformLayout from "./platform/layout";
import TenantWorkspaceLayout from "./t/[tenantSlug]/layout";
import TenantOverviewPage from "./t/[tenantSlug]/page";

const navigation = vi.hoisted(() => ({ params: {} as Record<string, string>, pathname: "/", replace: vi.fn() }));
const leaveTo = vi.hoisted(() => vi.fn());
vi.mock("@/lib/leave", () => ({ leaveTo }));
vi.mock("next/navigation", () => ({
  useParams: () => navigation.params,
  usePathname: () => navigation.pathname,
  useRouter: () => ({ replace: navigation.replace, push: vi.fn() }),
}));

const kmsa = {
  tenantId: "0199a3f0-0000-7000-8000-00000000000a",
  slug: "kmsa",
  displayName: "Kampala Metro Sports Association",
  status: "ACTIVE",
  roles: ["TENANT_OWNER"],
  assignments: [{ roleCode: "TENANT_OWNER", scopeType: "TENANT", scopeId: null }],
};
const elssc = {
  tenantId: "0199a3f0-0000-7000-8000-00000000000b",
  slug: "elssc",
  displayName: "Entebbe Lakeside Schools Sports Council",
  status: "SUSPENDED",
  roles: ["TENANT_OWNER"],
  assignments: [{ roleCode: "TENANT_OWNER", scopeType: "TENANT", scopeId: null }],
};
const me = (platformRoles: string[] = []): Answer => ({
  status: 200,
  body: { id: "0199a3f0-0000-7000-8000-000000000001", email: "grace.nakato@kmsa.example", platformRoles, tenants: [elssc, kmsa] },
});
const capabilities = (actions: string[]): Answer => ({ status: 200, body: tenantCapabilities(actions) });

function openTenant(slug: string, pathname = `/t/${slug}`) {
  navigation.params = { tenantSlug: slug };
  navigation.pathname = pathname;
  renderWithQuery(
    <TenantWorkspaceLayout>
      <p>Workspace page</p>
    </TenantWorkspaceLayout>,
  );
}

const workspaceNav = () => screen.getAllByRole("navigation", { name: "Workspace" })[0]!;

beforeEach(() => {
  navigation.replace.mockReset();
  leaveTo.mockReset();
});
afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  localStorage.clear();
  window.history.replaceState(null, "", "/");
});

describe("signed-in guard", () => {
  it("sends someone without a session to sign in, coming back to the page they asked for", async () => {
    fakeApi({ "GET /api/account/v1/me": { status: 401, body: problem("AUTH_UNAUTHENTICATED", 401) } });
    window.history.replaceState(null, "", "/t/kmsa/settings/members?tab=invitations");

    renderWithQuery(
      <SignedInLayout>
        <p>Workspace page</p>
      </SignedInLayout>,
    );

    await waitFor(() =>
      expect(navigation.replace).toHaveBeenCalledWith(
        "/sign-in?returnTo=%2Ft%2Fkmsa%2Fsettings%2Fmembers%3Ftab%3Dinvitations",
      ),
    );
    expect(screen.queryByText("Workspace page")).toBeNull();
  });
});

describe("tenant workspace", () => {
  it("sends someone whose session ended to sign in when any call answers 401, not only `me`", async () => {
    let meAnswers = 0;
    fakeApi({
      "GET /api/account/v1/me": () =>
        ++meAnswers === 1 ? me() : { status: 401, body: problem("AUTH_UNAUTHENTICATED", 401) },
      "GET /api/admin/v1/me/capabilities": { status: 401, body: problem("AUTH_UNAUTHENTICATED", 401) },
    });
    window.history.replaceState(null, "", "/t/kmsa");
    navigation.params = { tenantSlug: "kmsa" };

    renderWithQuery(
      <SignedInLayout>
        <TenantWorkspaceLayout>
          <p>Workspace page</p>
        </TenantWorkspaceLayout>
      </SignedInLayout>,
    );

    await waitFor(() => expect(navigation.replace).toHaveBeenCalledWith("/sign-in?returnTo=%2Ft%2Fkmsa"));
  });

  it("shows an owner every entry, asking for the capabilities in that tenant", async () => {
    const requests = fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/me/capabilities": capabilities(["tenant.settings.read", "membership.read"]),
    });

    openTenant("kmsa");

    await screen.findByText("Workspace page");
    const nav = within(workspaceNav());
    expect(nav.getByRole("link", { name: "Overview" }).getAttribute("aria-current")).toBe("page");
    expect(nav.getByRole("link", { name: "Organisation" }).getAttribute("href")).toBe("/t/kmsa/settings/organisation");
    expect(nav.getByRole("link", { name: "Members & roles" })).toBeTruthy();
    const capabilitiesRequest = requests.find((request) => request.path === "/api/admin/v1/me/capabilities");
    expect(capabilitiesRequest?.headers.get("X-Tenant-Id")).toBe(kmsa.tenantId);
    expect(localStorage.getItem("msp.admin.lastWorkspace")).toBe("/t/kmsa");
  });

  it("hides the entries a viewer's capabilities don't allow", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/me/capabilities": capabilities(["tenant.settings.read"]),
    });

    openTenant("kmsa");

    await screen.findByText("Workspace page");
    expect(within(workspaceNav()).queryByRole("link", { name: "Members & roles" })).toBeNull();
  });

  describe("a member whose only role is at a team (S08 D20)", () => {
    // Two teams of one club: the same name, told apart by their category (as `teamWithCategory`).
    const kestrelsMen = team({ id: "0199a3f0-0000-7000-8000-000000000701", name: "Kisaasi Kestrels FC", slug: "kisaasi-kestrels-fc" });
    const kestrelsWomen = team({
      id: "0199a3f0-0000-7000-8000-000000000702",
      name: "Kisaasi Kestrels FC",
      slug: "kisaasi-kestrels-fc-women",
      genderCategory: "WOMEN",
    });
    const kestrels = { id: kestrelsMen.id, name: "Kisaasi Kestrels FC Senior Men" };
    const teamRead = (shown: typeof kestrelsMen): Answer => ({ status: 200, body: shown });
    const joan = (teamIds: string[], tenantWide: string[] = []): Answer => ({
      status: 200,
      body: {
        id: "0199a3f0-0000-7000-8000-000000000007",
        email: "joan.nansubuga@kmsa.example",
        platformRoles: [],
        tenants: [
          {
            ...kmsa,
            roles: [...tenantWide, "TEAM_MANAGER"],
            assignments: [
              ...tenantWide.map((roleCode) => ({ roleCode, scopeType: "TENANT", scopeId: null })),
              ...teamIds.map((scopeId) => ({ roleCode: "TEAM_MANAGER", scopeType: "TEAM", scopeId })),
            ],
          },
        ],
      },
    });
    const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read"];

    it("shows My teams, named by the team's read, and what every member may open; nothing else", async () => {
      fakeApi({
        "GET /api/account/v1/me": joan([kestrels.id]),
        "GET /api/admin/v1/me/capabilities": capabilities(everyMember),
        [`GET /api/admin/v1/teams/${kestrels.id}`]: teamRead(kestrelsMen),
      });

      openTenant("kmsa", `/t/kmsa/teams/${kestrels.id}`);

      await screen.findByText("Workspace page");
      const nav = within(workspaceNav());
      const team = await nav.findByRole("link", { name: kestrels.name });
      expect(team.getAttribute("href")).toBe(`/t/kmsa/teams/${kestrels.id}`);
      expect(team.getAttribute("aria-current")).toBe("page");
      expect(within(nav.getByRole("list", { name: "My teams" })).getAllByRole("link")).toHaveLength(1);
      expect(nav.getAllByRole("link").map((link) => link.textContent)).toEqual([
        "Overview",
        kestrels.name,
        "Sports",
        "Organisation",
        "Enabled sports",
      ]);
    });

    it("says so when a team's name can't be read, still linking to it", async () => {
      fakeApi({
        "GET /api/account/v1/me": joan([kestrels.id]),
        "GET /api/admin/v1/me/capabilities": capabilities(everyMember),
        [`GET /api/admin/v1/teams/${kestrels.id}`]: { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) },
      });

      openTenant("kmsa");

      await screen.findByText("Workspace page");
      const link = await within(workspaceNav()).findByRole("link", { name: "Team (name not available)" });
      expect(link.getAttribute("href")).toBe(`/t/kmsa/teams/${kestrels.id}`);
    });

    it("lists the team roles on the overview, each linking to its team", async () => {
      fakeApi({
        "GET /api/account/v1/me": joan([kestrels.id]),
        "GET /api/admin/v1/me/capabilities": capabilities(everyMember),
        [`GET /api/admin/v1/teams/${kestrels.id}`]: teamRead(kestrelsMen),
      });
      navigation.params = { tenantSlug: "kmsa" };
      navigation.pathname = "/t/kmsa";
      renderWithQuery(
        <TenantWorkspaceLayout>
          <TenantOverviewPage />
        </TenantWorkspaceLayout>,
      );

      const roles = within(await screen.findByRole("list", { name: "Your roles for part of the organisation" }));
      const link = await roles.findByRole("link", { name: kestrels.name });
      expect(link.getAttribute("href")).toBe(`/t/kmsa/teams/${kestrels.id}`);
      expect(roles.getByRole("listitem").textContent).toBe(`Team manager — ${kestrels.name}`);
      expect(screen.getByText("Your roles:")).toBeTruthy();
    });

    it("tells two teams of one club apart by their category, in My teams and on the overview", async () => {
      fakeApi({
        "GET /api/account/v1/me": joan([kestrelsMen.id, kestrelsWomen.id]),
        "GET /api/admin/v1/me/capabilities": capabilities(everyMember),
        [`GET /api/admin/v1/teams/${kestrelsMen.id}`]: teamRead(kestrelsMen),
        [`GET /api/admin/v1/teams/${kestrelsWomen.id}`]: teamRead(kestrelsWomen),
      });
      navigation.params = { tenantSlug: "kmsa" };
      navigation.pathname = "/t/kmsa";
      renderWithQuery(
        <TenantWorkspaceLayout>
          <TenantOverviewPage />
        </TenantWorkspaceLayout>,
      );

      await screen.findByRole("heading", { level: 1, name: kmsa.displayName });
      const myTeams = within(within(workspaceNav()).getByRole("list", { name: "My teams" }));
      await myTeams.findByRole("link", { name: "Kisaasi Kestrels FC Senior Women" });
      expect(myTeams.getAllByRole("link").map((link) => link.textContent)).toEqual([
        "Kisaasi Kestrels FC Senior Men",
        "Kisaasi Kestrels FC Senior Women",
      ]);
      const roles = within(screen.getByRole("list", { name: "Your roles for part of the organisation" }));
      await roles.findByRole("link", { name: "Kisaasi Kestrels FC Senior Women" });
      expect(roles.getAllByRole("listitem").map((item) => item.textContent)).toEqual([
        "Team manager — Kisaasi Kestrels FC Senior Men",
        "Team manager — Kisaasi Kestrels FC Senior Women",
      ]);
    });

    it("lists a tenant-wide role first, then the team roles, and names a role at another kind of scope", async () => {
      const me = joan([kestrelsMen.id], ["REGISTRAR"]);
      const body = me.body as { tenants: Array<{ assignments: unknown[] }> };
      body.tenants[0]!.assignments.push({
        roleCode: "SCORER",
        scopeType: "CONTEST",
        scopeId: "0199a3f0-0000-7000-8000-000000000901",
      });
      fakeApi({
        "GET /api/account/v1/me": me,
        "GET /api/admin/v1/me/capabilities": capabilities([...everyMember, "team.read", "person.read"]),
        [`GET /api/admin/v1/teams/${kestrelsMen.id}`]: teamRead(kestrelsMen),
      });
      navigation.params = { tenantSlug: "kmsa" };
      navigation.pathname = "/t/kmsa";
      renderWithQuery(
        <TenantWorkspaceLayout>
          <TenantOverviewPage />
        </TenantWorkspaceLayout>,
      );

      expect(await screen.findByText("Your roles: Registrar across the organisation, and:")).toBeTruthy();
      const roles = within(screen.getByRole("list", { name: "Your roles for part of the organisation" }));
      await roles.findByRole("link", { name: kestrels.name });
      expect(roles.getAllByRole("listitem").map((item) => item.textContent)).toEqual([
        `Team manager — ${kestrels.name}`,
        "Scorer — one contest",
      ]);
      // A registrar who manages a team sees both Teams and My teams.
      const nav = within(workspaceNav());
      expect(nav.getByRole("link", { name: "Teams" })).toBeTruthy();
      expect(nav.getByRole("link", { name: kestrels.name })).toBeTruthy();
    });
  });

  it("shows no subscription banner while access is full", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/me/capabilities": capabilities(["tenant.settings.read"]),
    });

    openTenant("kmsa");

    await screen.findByText("Workspace page");
    expect(screen.queryByRole("region", { name: "Subscription" })).toBeNull();
  });

  it("shows every member the banner of a read-only workspace, with why and since when", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(),
      // A viewer's reads stay available; the banner needs no other action.
      "GET /api/admin/v1/me/capabilities": {
        status: 200,
        body: tenantCapabilities([], {
          access: { ...fullAccess, mode: "READ_ONLY", subscriptionStatus: "CANCELLED", cancelledOn: "2026-10-20" },
        }),
      },
    });

    openTenant("kmsa");

    await screen.findByText("Workspace page");
    const banner = screen.getByRole("region", { name: "Subscription" });
    expect(within(banner).getByText("This workspace is read-only")).toBeTruthy();
    expect(within(banner).getByText(/^Since 20 Oct 2026: the subscription was cancelled\./)).toBeTruthy();
  });

  it("warns while the subscription is in grace, until when full access lasts", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/me/capabilities": {
        status: 200,
        body: tenantCapabilities([], { access: { ...fullAccess, subscriptionStatus: "GRACE" } }),
      },
    });

    openTenant("kmsa");

    const banner = await screen.findByRole("region", { name: "Subscription" });
    expect(within(banner).getByText("The subscription has ended")).toBeTruthy();
    expect(within(banner).getByText(/Full access continues until 14 Apr 2027/)).toBeTruthy();
  });

  it("answers an unknown tenant with a 404", async () => {
    fakeApi({ "GET /api/account/v1/me": me() });

    openTenant("nowhere");

    expect(await screen.findByRole("heading", { name: "Page not found" })).toBeTruthy();
    expect(screen.queryByText("Workspace page")).toBeNull();
  });

  it("says why a suspended tenant is closed, without asking for its capabilities", async () => {
    const requests = fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/tenant/access": {
        status: 200,
        body: {
          status: "SUSPENDED",
          accessMode: "BLOCKED",
          reason: "Subscription unpaid",
          since: "2026-10-12T08:00:00Z",
          timeZone: "Africa/Kampala",
          subscription: { status: "ACTIVE", startsOn: "2026-04-23", endsOn: "2027-04-22", graceEndsOn: "2027-05-06" },
        },
      },
    });

    openTenant("elssc");

    expect(await screen.findByRole("heading", { name: `${elssc.displayName} is suspended` })).toBeTruthy();
    expect(await screen.findByText("Subscription unpaid")).toBeTruthy();
    expect(screen.getByText("12 October 2026")).toBeTruthy();
    expect(screen.queryByText("Workspace page")).toBeNull();
    expect(requests.some((request) => request.path === "/api/admin/v1/me/capabilities")).toBe(false);
  });

  it("says since when a tenant is suspended in the tenant's time zone, not UTC", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/tenant/access": {
        status: 200,
        body: {
          status: "SUSPENDED",
          accessMode: "BLOCKED",
          reason: "Subscription unpaid",
          // 11 October in UTC, already 12 October in Kampala (UTC+3).
          since: "2026-10-11T22:00:00Z",
          timeZone: "Africa/Kampala",
          subscription: null,
        },
      },
    });

    openTenant("elssc");

    expect(await screen.findByText("12 October 2026")).toBeTruthy();
  });

  it("shows a failure to load why a tenant is suspended, with its reference", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/tenant/access": { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) },
    });

    openTenant("elssc");

    expect(await screen.findByText("Reference: kmsa-admin.test")).toBeTruthy();
  });

  it("tells a member who may not read why a tenant is suspended whom to ask", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/tenant/access": { status: 403, body: problem("AUTH_FORBIDDEN", 403) },
    });

    openTenant("elssc");

    expect(await screen.findByText(/Ask the organisation's owner why/)).toBeTruthy();
  });

  it("shows the server's reason when it refuses the workspace (a tenant still being set up)", async () => {
    localStorage.setItem("msp.admin.lastWorkspace", "/t/kmsa");
    fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/me/capabilities": { status: 403, body: problem("TENANT_PROVISIONING", 403) },
    });

    openTenant("kmsa");

    expect(await screen.findByRole("heading", { name: "You can't open this page" })).toBeTruthy();
    expect(screen.getByText(/still being set up/)).toBeTruthy();
    // `/` must not lead back here; the menu, not a link home, leads elsewhere.
    await waitFor(() => expect(localStorage.getItem("msp.admin.lastWorkspace")).toBeNull());
    expect(screen.getByText(/workspace menu at the top/)).toBeTruthy();
  });

  it("asks `me` again when a tenant was blocked since it was read, and says why it's closed", async () => {
    let meAnswers = 0;
    fakeApi({
      "GET /api/account/v1/me": () =>
        ++meAnswers === 1
          ? me()
          : { status: 200, body: { ...(me().body as object), tenants: [elssc, { ...kmsa, status: "SUSPENDED" }] } },
      "GET /api/admin/v1/me/capabilities": { status: 403, body: problem("TENANT_BLOCKED", 403) },
      "GET /api/admin/v1/tenant/access": {
        status: 200,
        body: {
          status: "SUSPENDED",
          accessMode: "BLOCKED",
          reason: "Subscription unpaid",
          since: "2026-10-20T08:00:00Z",
          timeZone: "Africa/Kampala",
          subscription: { status: "ACTIVE", startsOn: "2026-04-23", endsOn: "2027-04-22", graceEndsOn: "2027-05-06" },
        },
      },
    });

    openTenant("kmsa");

    expect(await screen.findByRole("heading", { name: `${kmsa.displayName} is suspended` })).toBeTruthy();
    expect(screen.queryByRole("heading", { name: "You can't open this page" })).toBeNull();
  });

  it("waits for the guard on a 401 instead of showing it", async () => {
    const requests = fakeApi({
      "GET /api/account/v1/me": me(),
      "GET /api/admin/v1/me/capabilities": { status: 401, body: problem("AUTH_UNAUTHENTICATED", 401) },
    });

    openTenant("kmsa");

    await waitFor(() => expect(requests.some((request) => request.path === "/api/admin/v1/me/capabilities")).toBe(true));
    await waitFor(() => expect(requests.filter((request) => request.path === "/api/account/v1/me")).toHaveLength(2));
    expect(screen.getByRole("status").textContent).toBe("Loading…");
    expect(screen.queryByText("That didn't work")).toBeNull();
  });
});

describe("platform console", () => {
  it("refuses someone without a platform role, without asking the API", async () => {
    const requests = fakeApi({ "GET /api/account/v1/me": me() });
    navigation.pathname = "/platform";

    renderWithQuery(
      <PlatformLayout>
        <p>Console page</p>
      </PlatformLayout>,
    );

    expect(await screen.findByRole("heading", { name: "You can't open this page" })).toBeTruthy();
    expect(screen.queryByText("Console page")).toBeNull();
    expect(requests.some((request) => request.path.startsWith("/api/platform"))).toBe(false);
  });

  it("shows platform staff the entries their platform capabilities allow", async () => {
    fakeApi({
      "GET /api/account/v1/me": me(["PLATFORM_SUPPORT"]),
      "GET /api/platform/v1/me/capabilities": capabilities(["tenant.read"]),
    });
    navigation.pathname = "/platform";

    renderWithQuery(
      <PlatformLayout>
        <p>Console page</p>
      </PlatformLayout>,
    );

    await screen.findByText("Console page");
    expect(localStorage.getItem("msp.admin.lastWorkspace")).toBe("/platform");
    const nav = within(workspaceNav());
    expect(nav.getByRole("link", { name: "Tenants" })).toBeTruthy();
    expect(nav.queryByRole("link", { name: "Diagnostics" })).toBeNull();
  });
});

describe("switcher and user menu", () => {
  const openMenu = (name: string | RegExp) =>
    fireEvent.pointerDown(screen.getByRole("button", { name }), { button: 0, ctrlKey: false, pointerType: "mouse" });

  async function openOwnerWorkspace(platformRoles: string[] = []) {
    fakeApi({
      "GET /api/account/v1/me": me(platformRoles),
      "GET /api/admin/v1/me/capabilities": capabilities([]),
      "POST /api/account/v1/logout": { status: 204 },
    });
    openTenant("kmsa");
    await screen.findByText("Workspace page");
  }

  it("lists the user's tenants, marking blocked ones, and the console for platform staff", async () => {
    await openOwnerWorkspace(["PLATFORM_ADMIN"]);

    openMenu(`Workspace: ${kmsa.displayName}`);

    const menu = within(await screen.findByRole("menu"));
    const current = menu.getByRole("menuitem", { name: kmsa.displayName });
    expect(current.getAttribute("href")).toBe("/t/kmsa");
    expect(current.getAttribute("aria-current")).toBe("page");
    expect(menu.getByRole("menuitem", { name: new RegExp(`^${elssc.displayName}\\s*Suspended$`) })).toBeTruthy();
    expect(menu.getByRole("menuitem", { name: "Platform console" }).getAttribute("href")).toBe("/platform");
  });

  it("offers no console to someone without a platform role", async () => {
    await openOwnerWorkspace();

    openMenu(`Workspace: ${kmsa.displayName}`);

    const menu = within(await screen.findByRole("menu"));
    expect(menu.queryByRole("menuitem", { name: "Platform console" })).toBeNull();
  });

  // The shell stays when the capabilities arrive: rebuilt, it would close a menu opened while they load.
  it.each([
    ["a tenant's workspace", kmsa.displayName, () => openTenant("kmsa"), "Workspace page"],
    [
      "the console",
      "Platform console",
      () => {
        navigation.pathname = "/platform";
        renderWithQuery(
          <PlatformLayout>
            <p>Console page</p>
          </PlatformLayout>,
        );
      },
      "Console page",
    ],
  ])("keeps the switcher open when %s finishes loading", async (_, workspace, open, page) => {
    fakeApi({
      "GET /api/account/v1/me": me(["PLATFORM_ADMIN"]),
      "GET /api/admin/v1/me/capabilities": capabilities([]),
      "GET /api/platform/v1/me/capabilities": capabilities([]),
    });
    const answer = globalThis.fetch;
    let arrive = () => {};
    const arrived = new Promise<void>((resolve) => (arrive = resolve));
    vi.stubGlobal("fetch", async (request: Request) => {
      if (request.url.endsWith("/me/capabilities")) {
        await arrived;
      }
      return answer(request);
    });
    open();
    await screen.findByRole("button", { name: `Workspace: ${workspace}` });
    openMenu(`Workspace: ${workspace}`);
    const menu = await screen.findByRole("menu");
    expect(screen.queryByText(page)).toBeNull();

    arrive();

    await screen.findByText(page);
    expect(screen.getByRole("menu")).toBe(menu);
  });

  it("signs out from the user menu with a fresh load of the sign-in page (no return path)", async () => {
    await openOwnerWorkspace();

    openMenu(/^Account menu: /);
    fireEvent.click(await screen.findByRole("menuitem", { name: "Sign out" }));

    await waitFor(() => expect(leaveTo).toHaveBeenCalledWith("/sign-in"));
    expect(navigation.replace).not.toHaveBeenCalled();
    expect(localStorage.getItem("msp.admin.lastWorkspace")).toBeNull();
  });
});
