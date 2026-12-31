// Settings → Team rules (S08 D11): the defaults at version 0, both rules sent with If-Match, read-only without the
// update or on a read-only tenant, a concurrency conflict offers a reload, the page refused without the read.
import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answer } from "@/test/render";
import TenantWorkspaceLayout from "../../layout";
import TeamRulesPage from "./page";

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa" }),
  usePathname: () => "/t/kmsa/settings/team-rules",
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const tenantId = "0199a3f0-0000-7000-8000-00000000000a";
const me: Answer = {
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
        roles: ["TENANT_OWNER"],
        assignments: [{ roleCode: "TENANT_OWNER", scopeType: "TENANT", scopeId: null }],
      },
    ],
  },
};
const defaults = { membershipConcurrency: "ONE_PER_VARIANT", shirtNumberClash: "REFUSE", version: 0 } as const;
const both = ["team_policy.read", "team_policy.update"];

function open(actions: string[], answers: Record<string, Answer | (() => Answer)> = {}) {
  const requests = fakeApi({
    "GET /api/account/v1/me": me,
    "GET /api/admin/v1/me/capabilities": { status: 200, body: tenantCapabilities(actions) },
    "GET /api/admin/v1/team-policies": { status: 200, body: defaults },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <TeamRulesPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const checked = (name: string) => (screen.getByRole("radio", { name }) as HTMLInputElement).checked;

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  localStorage.clear();
});

describe("team rules", () => {
  it("shows the defaults to a reader without a way to change them", async () => {
    open(["team_policy.read"]);

    await screen.findByRole("radio", { name: "One team at a time in each sport" });
    expect(checked("One team at a time in each sport")).toBe(true);
    expect(checked("Refuse a number already worn")).toBe(true);
    expect(screen.getByText(/You can see these rules but not change them/)).toBeTruthy();
    expect(screen.getByRole("group", { name: "Team rules" }).hasAttribute("disabled")).toBe(true);
    expect(screen.queryByRole("button", { name: "Save changes" })).toBeNull();
  });

  it("explains each choice", async () => {
    open(both);

    const warn = await screen.findByRole("radio", { name: "Warn, then allow" });
    expect(warn.getAttribute("aria-describedby")).toBe("shirtNumberClash-WARN-detail");
    expect(document.getElementById("shirtNumberClash-WARN-detail")?.textContent).toMatch(/use it anyway/);
    expect(screen.getByText(/Memberships that a stricter rule wouldn.t allow stay as they are/)).toBeTruthy();
  });

  it("sends both rules with the version it read as If-Match, 0 for the defaults", async () => {
    const requests = open(both, {
      "PUT /api/admin/v1/team-policies": {
        status: 200,
        body: { membershipConcurrency: "ONE_PER_VARIANT", shirtNumberClash: "WARN", version: 1 },
      },
    });

    const save = await screen.findByRole("button", { name: "Save changes" });
    expect(save.hasAttribute("disabled")).toBe(true);
    fireEvent.click(screen.getByRole("radio", { name: "Warn, then allow" }));
    await waitFor(() => expect(save.hasAttribute("disabled")).toBe(false));
    fireEvent.click(save);

    expect(await screen.findByText("Saved.")).toBeTruthy();
    const put = requests.find((request) => request.method === "PUT")!;
    expect(put.path).toBe("/api/admin/v1/team-policies");
    expect(put.body).toEqual({ membershipConcurrency: "ONE_PER_VARIANT", shirtNumberClash: "WARN" });
    expect(put.headers.get("If-Match")).toBe('"0"');
    expect(put.headers.get("X-Tenant-Id")).toBe(tenantId);
    expect(checked("Warn, then allow")).toBe(true);
  });

  it("says the rules changed since they were opened, and reads them again", async () => {
    let reads = 0;
    open(both, {
      "GET /api/admin/v1/team-policies": () => ({
        status: 200,
        body: ++reads === 1 ? defaults : { membershipConcurrency: "ANY", shirtNumberClash: "REFUSE", version: 1 },
      }),
      "PUT /api/admin/v1/team-policies": { status: 409, body: problem("TEAM_POLICY_CONCURRENCY_CONFLICT", 409) },
    });

    fireEvent.click(await screen.findByRole("radio", { name: "Warn, then allow" }));
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    fireEvent.click(await screen.findByRole("button", { name: "Reload" }));

    await waitFor(() => expect(checked("Several teams at once")).toBe(true));
    expect(checked("Refuse a number already worn")).toBe(true);
    expect(screen.queryByText("This record changed since you opened it")).toBeNull();
  });

  it("disables the form for an administrator of a read-only tenant, saying why", async () => {
    open([], {
      "GET /api/admin/v1/me/capabilities": {
        status: 200,
        body: readOnlyCapabilities(["team_policy.read"], ["team_policy.update"]),
      },
    });

    await screen.findByRole("radio", { name: "Several teams at once" });
    expect(screen.getByText("Read-only: the subscription was cancelled")).toBeTruthy();
    expect(screen.getByRole("group", { name: "Team rules" }).hasAttribute("disabled")).toBe(true);
    const save = screen.getByRole("button", { name: "Save changes" });
    expect(save.hasAttribute("disabled")).toBe(true);
    expect(save.getAttribute("aria-describedby")).toBe("team-rules-read-only");
  });

  it("refuses the page to someone without team_policy.read", async () => {
    const requests = open(["team.read"]);

    expect(await screen.findByText("You can't open this page")).toBeTruthy();
    expect(requests.some((request) => request.path === "/api/admin/v1/team-policies")).toBe(false);
  });
});

describe("what is being typed, when the page is read again behind it", () => {
  it("keeps a choice made when a reconnect reads someone else's change", async () => {
    let shown: object = defaults;
    open(both, { "GET /api/admin/v1/team-policies": () => ({ status: 200, body: shown }) });
    fireEvent.click(await screen.findByRole("radio", { name: "Warn, then allow" }));
    shown = { membershipConcurrency: "ANY", shirtNumberClash: "REFUSE", version: 1 };
    await reconnect();
    expect(checked("Warn, then allow")).toBe(true);
  });
});
