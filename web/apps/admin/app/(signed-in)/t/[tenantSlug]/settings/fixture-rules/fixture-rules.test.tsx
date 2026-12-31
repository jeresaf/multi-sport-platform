// Settings → Fixture rules (S10 D11, D23, T6c1): the defaults at version 0, every rule sent with If-Match, minutes checked before
// they're sent, read-only without the update or on a read-only tenant, a conflict offers a reload.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answer } from "@/test/render";
import TenantWorkspaceLayout from "../../layout";
import FixtureRulesPage from "./page";

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa" }),
  usePathname: () => "/t/kmsa/settings/fixture-rules",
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
const defaults = { entrantConflict: "REFUSE", entrantGapMinutes: 0, venueConflict: "WARN", venueBufferMinutes: 15, version: 0 } as const;
const both = ["fixture_policy.read", "fixture_policy.update"];
const path = "/api/admin/v1/fixture-policies";

function open(actions: string[], answers: Record<string, Answer | (() => Answer)> = {}) {
  const requests = fakeApi({
    "GET /api/account/v1/me": me,
    "GET /api/admin/v1/me/capabilities": { status: 200, body: tenantCapabilities(actions) },
    [`GET ${path}`]: { status: 200, body: defaults },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <FixtureRulesPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const choice = (group: string, name: string) =>
  within(screen.getByRole("group", { name: group })).getByRole("radio", { name }) as HTMLInputElement;
const field = (label: string) => screen.getByLabelText(label) as HTMLInputElement;
const teamGap = "Minutes a team needs between fixtures";
const venueGap = "Minutes a venue needs between fixtures";
const save = () => screen.getByRole("button", { name: "Save changes" });

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  localStorage.clear();
});

describe("fixture rules", () => {
  it("shows the defaults to a reader without a way to change them", async () => {
    open(["fixture_policy.read"]);
    await screen.findByLabelText(teamGap);
    expect(choice("Two fixtures of one team", "Refuse").checked).toBe(true);
    expect(choice("Two fixtures at one venue", "Warn, then allow").checked).toBe(true);
    expect([field(teamGap).value, field(venueGap).value]).toEqual(["0", "15"]);
    expect(screen.getByText(/You can see these rules but not change them/)).toBeTruthy();
    expect(screen.getByRole("group", { name: "Fixture rules" })).toHaveProperty("disabled", true);
    expect(screen.queryByRole("button", { name: "Save changes" })).toBeNull();
  });

  it("sends every rule from the version it read, minutes as numbers", async () => {
    const saved = { ...defaults, entrantConflict: "WARN", entrantGapMinutes: 2880, version: 1 };
    const requests = open(both, { [`PUT ${path}`]: { status: 200, body: saved } });
    await screen.findByLabelText(teamGap);
    expect(save()).toHaveProperty("disabled", true);
    fireEvent.click(choice("Two fixtures of one team", "Warn, then allow"));
    fireEvent.change(field(teamGap), { target: { value: " 2880 " } });
    fireEvent.click(save());

    expect(await screen.findByText("Saved.")).toBeTruthy();
    const put = requests.find((request) => request.method === "PUT")!;
    expect(put.body).toEqual({ entrantConflict: "WARN", entrantGapMinutes: 2880, venueConflict: "WARN", venueBufferMinutes: 15 });
    expect(put.headers.get("If-Match")).toBe('"0"');
    expect(field(teamGap).value).toBe("2880");
  });

  it.each([
    [teamGap, "10081", "Give a whole number of minutes from 0 to 10080."],
    [venueGap, "1.5", "Give a whole number of minutes from 0 to 240."],
    [venueGap, "", "Give a whole number of minutes from 0 to 240."],
  ])("refuses %s of %j before sending it", async (label, value, message) => {
    const requests = open(both);
    fireEvent.change(await screen.findByLabelText(label), { target: { value } });
    fireEvent.click(save());
    expect(await screen.findByText(message)).toBeTruthy();
    expect(field(label).getAttribute("aria-invalid")).toBe("true");
    expect(requests.some((request) => request.method === "PUT")).toBe(false);
  });

  it("says the rules changed since they were opened, and reads them again", async () => {
    let reads = 0;
    open(both, {
      [`GET ${path}`]: () => ({ status: 200, body: ++reads === 1 ? defaults : { ...defaults, venueBufferMinutes: 30, version: 1 } }),
      [`PUT ${path}`]: { status: 409, body: problem("FIXTURE_POLICY_CONCURRENCY_CONFLICT", 409) },
    });
    fireEvent.change(await screen.findByLabelText(venueGap), { target: { value: "20" } });
    fireEvent.click(save());
    fireEvent.click(await screen.findByRole("button", { name: "Reload" }));
    await waitFor(() => expect(field(venueGap).value).toBe("30"));
    expect(screen.queryByText("This record changed since you opened it")).toBeNull();
  });

  it("disables the form on a read-only tenant, saying why", async () => {
    open([], {
      "GET /api/admin/v1/me/capabilities": {
        status: 200,
        body: readOnlyCapabilities(["fixture_policy.read"], ["fixture_policy.update"]),
      },
    });
    await screen.findByLabelText(teamGap);
    expect(screen.getByText("Read-only: the subscription was cancelled")).toBeTruthy();
    expect(save()).toHaveProperty("disabled", true);
    expect(save().getAttribute("aria-describedby")).toBe("fixture-rules-read-only");
  });

  it("refuses the page to someone without fixture_policy.read", async () => {
    const requests = open(["team.read"]);
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
    expect(requests.some((request) => request.path === path)).toBe(false);
  });
});

describe("what is being typed, when the page is read again behind it", () => {
  it("keeps typed minutes when a reconnect reads someone else's change", async () => {
    let shown: object = defaults;
    open(both, { [`GET ${path}`]: () => ({ status: 200, body: shown }) });
    await screen.findByLabelText(teamGap);
    fireEvent.change(field(teamGap), { target: { value: "2880" } });
    shown = { ...defaults, venueBufferMinutes: 30, version: 1 };
    await reconnect();
    expect(field(teamGap).value).toBe("2880");
  });
});
