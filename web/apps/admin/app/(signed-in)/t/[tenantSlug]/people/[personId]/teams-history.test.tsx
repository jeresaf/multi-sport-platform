// Registry → People → a person → Teams & history (S08 D17, D20, T5c): the person's player memberships and staff
// assignments, each newest first, the team as named on the first day (a link with `team.read`), positions and roles in
// the test definition's words, why a record ended, a void record marked; each section with its own read and its own
// answer; the tab hidden without either read.
import { cleanup, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { john } from "@/test/people";
import { personPageAnswers } from "@/test/person-page";
import { fakeApi, problem, renderWithQuery, type Answers } from "@/test/render";
import TenantWorkspaceLayout from "../../layout";
import type { PersonPlayerMembership, PersonStaffAssignment } from "./person-memberships-data";
import PersonPage from "./page";

const navigation = vi.hoisted(() => ({ tab: "teams" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", personId: john.id }),
  usePathname: () => `/t/kmsa/people/${john.id}`,
  useSearchParams: () => new URLSearchParams(`tab=${navigation.tab}`),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const reads = ["person.read", "sport.read", "team.read", "player_membership.read", "staff_assignment.read"];

const kestrels = {
  id: "0199a3f0-0000-7000-8000-000000000b01",
  name: "Kisaasi Kestrels FC",
  slug: "kisaasi-kestrels-fc-senior-men",
  genderCategory: "MEN",
  ageGroup: "SENIOR",
  level: "FIRST",
} as const;
const comets = { ...kestrels, id: "0199a3f0-0000-7000-8000-000000000b02", name: "Bukoto Comets FC", slug: "bukoto-comets-fc-senior-men" };

function membership(overrides: Partial<PersonPlayerMembership> = {}): PersonPlayerMembership {
  return {
    id: "0199a3f0-0000-7000-8000-000000000a11",
    team: kestrels,
    variant: "RINGBALL_SEVENS",
    startDate: "2026-11-20",
    endDate: null,
    status: "ACTIVE",
    endReason: null,
    position: "WING_RINGER",
    shirtNumber: "15",
    isLoan: false,
    version: 1,
    ...overrides,
  };
}

/** Moved from Bukoto Comets on 20 Nov 2026 (the slice demo); earlier, a loan recorded at Kisaasi by mistake. */
const memberships = [
  membership(),
  membership({
    id: "0199a3f0-0000-7000-8000-000000000a12",
    team: comets,
    startDate: "2025-02-01",
    endDate: "2026-11-19",
    status: "ENDED",
    endReason: "TRANSFERRED_OUT",
    position: "HOOP_GUARD",
    shirtNumber: "9",
  }),
  membership({
    id: "0199a3f0-0000-7000-8000-000000000a13",
    startDate: "2024-06-01",
    endDate: "2024-06-30",
    status: "ENDED",
    endReason: "ADDED_IN_ERROR",
    position: null,
    shirtNumber: null,
    isLoan: true,
  }),
];

const assignment: PersonStaffAssignment = {
  id: "0199a3f0-0000-7000-8000-000000000a21",
  team: comets,
  variant: "RINGBALL_SEVENS",
  role: "KIT_KEEPER",
  startDate: "2023-01-10",
  endDate: null,
  status: "SUSPENDED",
  endReason: null,
  version: 2,
};

function open(actions = reads, answers: Answers = {}) {
  const requests = fakeApi({
    ...personPageAnswers(john, actions),
    [`GET /api/admin/v1/people/${john.id}/player-memberships`]: { status: 200, body: { items: memberships } },
    [`GET /api/admin/v1/people/${john.id}/staff-assignments`]: { status: 200, body: { items: [assignment] } },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <PersonPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const section = (title: string) => screen.getByRole("heading", { name: title }).closest("section")!;
const rows = (title: string) => within(section(title)).getAllByRole("row").slice(1);

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  navigation.tab = "teams";
});

describe("teams and history", () => {
  it("lists the player memberships newest first, in the definition's words, with why each ended", async () => {
    open();

    expect(await screen.findByRole("tab", { name: "Teams & history", selected: true })).toBeTruthy();
    await screen.findAllByText("Wing ringer, No. 15");
    const [current, moved] = rows("As a player");

    const team = within(current!).getByRole("link", { name: "Kisaasi Kestrels FC Senior Men" });
    expect(team.getAttribute("href")).toBe(`/t/kmsa/teams/${kestrels.id}`);
    expect(within(current!).getAllByText("Ringball sevens").length).toBeGreaterThan(0);
    expect(within(current!).getAllByText("Since 20 Nov 2026").length).toBeGreaterThan(0);
    expect(within(current!).getAllByText("Active").length).toBeGreaterThan(0);

    expect(within(moved!).getByRole("link", { name: "Bukoto Comets FC Senior Men" })).toBeTruthy();
    expect(within(moved!).getAllByText("1 Feb 2025 to 19 Nov 2026").length).toBeGreaterThan(0);
    expect(within(moved!).getAllByText("Hoop guard, No. 9").length).toBeGreaterThan(0);
    expect(within(moved!).getAllByText("Ended").length).toBeGreaterThan(0);
    expect(within(moved!).getAllByText("Transferred out").length).toBeGreaterThan(0);
  });

  it("marks a membership added in error and strikes its days through", async () => {
    open();

    await screen.findAllByText("Wing ringer, No. 15");
    const voided = rows("As a player")[2]!;
    expect(within(voided).getAllByText("Added in error").length).toBeGreaterThan(0);
    expect(within(voided).queryByText("Ended")).toBeNull();
    expect(within(voided).queryByText("On loan")).toBeNull();
    expect(within(voided).getAllByText("1 Jun 2024 to 30 Jun 2024")[0]!.tagName).toBe("S");
    expect(within(voided).getAllByText("None").length).toBeGreaterThan(0);
  });

  it("lists the staff assignments with their role named from the definition", async () => {
    open();

    await screen.findAllByText("Kit keeper");
    const [kit] = rows("As staff");
    expect(within(kit!).getByRole("link", { name: "Bukoto Comets FC Senior Men" })).toBeTruthy();
    expect(within(kit!).getAllByText("Since 10 Jan 2023").length).toBeGreaterThan(0);
    expect(within(kit!).getAllByText("Suspended").length).toBeGreaterThan(0);
  });

  it("names the team without a link for someone who can't read teams", async () => {
    open(reads.filter((action) => action !== "team.read"));

    await screen.findAllByText("Wing ringer, No. 15");
    expect(within(section("As a player")).getAllByText("Kisaasi Kestrels FC Senior Men").length).toBeGreaterThan(0);
    expect(within(section("As a player")).queryByRole("link")).toBeNull();
  });

  it("shows each section with its own read, and says when a list is empty", async () => {
    const requests = open(reads.filter((action) => action !== "staff_assignment.read"), {
      [`GET /api/admin/v1/people/${john.id}/player-memberships`]: { status: 200, body: { items: [] } },
    });

    expect(await screen.findByText("John Ssekandi hasn't played for a team.")).toBeTruthy();
    expect(screen.queryByRole("heading", { name: "As staff" })).toBeNull();
    expect(requests.some((request) => request.path.endsWith("/staff-assignments"))).toBe(false);
  });

  it("shows the staff section alone with its own read, and says when it is empty", async () => {
    const requests = open(reads.filter((action) => action !== "player_membership.read"), {
      [`GET /api/admin/v1/people/${john.id}/staff-assignments`]: { status: 200, body: { items: [] } },
    });

    expect(await screen.findByText("John Ssekandi hasn't been on a team's staff.")).toBeTruthy();
    expect(screen.queryByRole("heading", { name: "As a player" })).toBeNull();
    expect(requests.some((request) => request.path.endsWith("/player-memberships"))).toBe(false);
  });

  it("shows one list when the other can't be read", async () => {
    open(reads, {
      [`GET /api/admin/v1/people/${john.id}/player-memberships`]: {
        status: 500,
        body: problem("PLATFORM_UNEXPECTED_ERROR", 500),
      },
    });

    await screen.findAllByText("Kit keeper");
    expect(within(section("As a player")).getByRole("alert")).toBeTruthy();
  });

  it("doesn't offer the tab without a membership or assignment read", async () => {
    navigation.tab = "overview";
    const requests = open(["person.read", "sport.read", "team.read"]);

    expect(await screen.findByRole("tab", { name: "Overview", selected: true })).toBeTruthy();
    expect(screen.queryByRole("tab", { name: "Teams & history" })).toBeNull();
    expect(requests.some((request) => request.path.includes("/player-memberships"))).toBe(false);
  });

  it("opens Overview with the private details when the tab is asked for but not offered", async () => {
    const requests = open(["person.read", "person.read_private", "sport.read", "team.read"]);

    expect(await screen.findByRole("tab", { name: "Overview", selected: true })).toBeTruthy();
    await waitFor(() =>
      expect(requests.some((request) => request.path === `/api/admin/v1/people/${john.id}/private`)).toBe(true),
    );
  });
});
