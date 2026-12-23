// A competition manager whose only role is at one competition (S09 T6e1, D21, D24): the navigation lists it under My
// competitions (named by the competition's read) and offers no Competitions directory, which they can't open; the
// overview names the competition of their role; their
// competition's page has its controls (the header's Edit details and status moves, New edition); another competition's
// page is refused, and asks the capabilities at that competition.
import { cleanup, screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { tenantCapabilities } from "@/test/capabilities";
import { competitionAnswers, createdStatus, moses, series, underSeventeen } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answer, type RecordedRequest } from "@/test/render";
import TenantWorkspaceLayout from "../../layout";
import CompetitionLayout from "./layout";
import TenantOverviewPage from "../../page";
import CompetitionPage from "./page";

const navigation = vi.hoisted(() => ({ competitionId: "", search: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}`,
  useSearchParams: () => new URLSearchParams(navigation.search),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

/** What every member reads (S08-T3b): the settings, the sports' words, their capabilities. */
const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read"];
/** What `COMPETITION_MANAGER` grants at its competition (contracts/roles.json), without the reads every member has. */
const competitionManager = [
  "competition.read",
  "competition.update",
  "competition.status.change",
  "competition.logo.set",
  "competition.logo.remove",
  "edition.create",
  "edition.read",
  "edition.update",
  "registration.read",
  "roster.read",
  "stage.read",
];

/** The tenant-wide capabilities, and Moses's at the Metro Sevens Series when asked with its scope. */
function capabilities(request: RecordedRequest): Answer {
  const query = new URLSearchParams(request.search);
  const scopeId = query.get("scopeId");
  const scope = query.get("scopeType") === "COMPETITION" && scopeId ? { type: "COMPETITION" as const, id: scopeId } : null;
  const held = scopeId === series.id ? [...everyMember, ...competitionManager] : everyMember;
  return { status: 200, body: tenantCapabilities(held, { scope }) };
}

function open(shown = series) {
  navigation.competitionId = shown.id;
  const requests = fakeApi({
    ...competitionAnswers(everyMember),
    "GET /api/account/v1/me": moses,
    "GET /api/admin/v1/me/capabilities": capabilities,
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: series },
    [`GET /api/admin/v1/competitions/${series.id}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    [`GET /api/admin/v1/competitions/${underSeventeen.id}`]: { status: 200, body: underSeventeen },
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <CompetitionPage />
      </CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const workspaceNav = () => within(screen.getAllByRole("navigation", { name: "Workspace" })[0]!);

afterEach(() => {
  navigation.search = "";
  cleanup();
  vi.unstubAllGlobals();
});

describe("A competition manager", () => {
  it("finds their competition under My competitions, named by its read, and no Competitions directory", async () => {
    open();
    const mine = await screen.findAllByRole("list", { name: "My competitions" });
    const link = await within(mine[0]!).findByRole("link", { name: series.name });
    expect(link.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}`);
    expect(within(mine[0]!).getAllByRole("link")).toHaveLength(1);
    expect(workspaceNav().queryByRole("link", { name: "Competitions" })).toBeNull();
  });

  it("says when their competition's name can't be read, never showing its ID", async () => {
    navigation.competitionId = series.id;
    fakeApi({
      ...competitionAnswers(everyMember),
      "GET /api/account/v1/me": moses,
      "GET /api/admin/v1/me/capabilities": capabilities,
      [`GET /api/admin/v1/competitions/${series.id}`]: { status: 404, body: problem("COMPETITION_NOT_FOUND", 404) },
    });
    renderWithQuery(
      <TenantWorkspaceLayout>
        <TenantOverviewPage />
      </TenantWorkspaceLayout>,
    );
    const mine = await screen.findAllByRole("list", { name: "My competitions" });
    expect(await within(mine[0]!).findByRole("link", { name: "Competition (name not available)" })).toBeTruthy();
    expect(screen.queryByText(new RegExp(series.id))).toBeNull();
  });

  it("finds their role on the workspace's overview, naming the competition with a link to it", async () => {
    navigation.competitionId = series.id;
    fakeApi({
      ...competitionAnswers(everyMember),
      "GET /api/account/v1/me": moses,
      "GET /api/admin/v1/me/capabilities": capabilities,
      [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: series },
    });
    renderWithQuery(
      <TenantWorkspaceLayout>
        <TenantOverviewPage />
      </TenantWorkspaceLayout>,
    );
    const roles = within(await screen.findByRole("list", { name: "Your roles for part of the organisation" }));
    const link = await roles.findByRole("link", { name: series.name });
    expect(link.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}`);
    expect(roles.getByText("Competition manager —", { exact: false })).toBeTruthy();
  });

  it("has their competition's controls on its page", async () => {
    open();
    const header = (await screen.findByRole("heading", { level: 1, name: series.name })).closest("header")!;
    expect(await within(header).findByRole("link", { name: "Edit details" })).toBeTruthy();
    expect(within(header).getByRole("button", { name: "Make inactive" })).toBeTruthy();
    navigation.search = "tab=editions";
    cleanup();
    open();
    expect(await screen.findByRole("link", { name: "New edition" })).toBeTruthy();
  });

  it("is refused another competition's page, asking the capabilities at that competition", async () => {
    const requests = open(underSeventeen);
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
    expect(
      requests.some(
        (request) =>
          request.path === "/api/admin/v1/me/capabilities" && new URLSearchParams(request.search).get("scopeId") === underSeventeen.id,
      ),
    ).toBe(true);
    expect(screen.queryByRole("link", { name: "Edit details" })).toBeNull();
    // My competitions still lists only their own.
    const mine = await screen.findAllByRole("list", { name: "My competitions" });
    expect(within(mine[0]!).getAllByRole("link").map((link) => link.textContent)).toEqual([series.name]);
  });
});
