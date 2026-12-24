// A team's Competitions & Rosters (S09 T6d2b, D7, D21), the team's door: the editions open for registration with
// Register where the team has none (a draft, then submitted; a refused submit keeps the draft), the team's entries with
// their status, the decision's reason and the roster linking to the team's roster page; Submit and Withdraw from the
// version shown (a conflict reloads); a team that can't register; a read-only tenant; a team manager whose role is at
// another team doesn't see the tab.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { kestrels } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { competitionEntry, kestrelsEntry, openEditions, rejectedEntry, underSeventeenEdition } from "@/test/rosters";
import { ringball } from "@/test/sport-definitions";
import { created, team, teamAnswers } from "@/test/teams";
import TenantWorkspaceLayout from "../../layout";
import TeamLayout from "./layout";
import TeamPage from "./page";

const navigation = vi.hoisted(() => ({ teamId: "", search: "tab=competitions" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: navigation.teamId }),
  usePathname: () => `/t/kmsa/teams/${navigation.teamId}`,
  useSearchParams: () => new URLSearchParams(navigation.search),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const kestrelsTeam = team({ id: kestrels.team.id, name: kestrels.team.name });
const teamPath = `/api/admin/v1/teams/${kestrelsTeam.id}`;

const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read", "team.read"];
/** What `TEAM_MANAGER` grants for registrations at its team (D21). */
const registrar = ["registration.read", "registration.create", "registration.submit", "registration.withdraw"];

type Options = { atTeam?: string[]; readOnly?: boolean; shown?: typeof kestrelsTeam; answers?: Answers };

function render(options: Options = {}) {
  const shown = options.shown ?? kestrelsTeam;
  const atTeam = options.atTeam ?? registrar;
  navigation.teamId = shown.id;
  const capabilities = (request: RecordedRequest): Answer => {
    const query = new URLSearchParams(request.search);
    const scoped = query.get("scopeType") === "TEAM" && query.get("scopeId") === shown.id;
    const scope = scoped ? { type: "TEAM" as const, id: shown.id } : null;
    const actions = scoped ? [...everyMember, ...atTeam] : everyMember;
    return {
      status: 200,
      body: options.readOnly
        ? {
            ...readOnlyCapabilities(
              actions.filter((action) => action.endsWith(".read")),
              scoped ? atTeam.filter((action) => !action.endsWith(".read")) : [],
            ),
            scope,
          }
        : tenantCapabilities(actions, { scope }),
    };
  };
  const requests = fakeApi({
    ...teamAnswers(everyMember),
    "GET /api/admin/v1/me/capabilities": capabilities,
    [`GET ${teamPath}`]: { status: 200, body: shown },
    [`GET ${teamPath}/status-changes`]: { status: 200, body: { items: [created] } },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    [`GET ${teamPath}/open-editions`]: { status: 200, body: { items: openEditions } },
    [`GET ${teamPath}/competition-entries`]: { status: 200, body: { items: [kestrelsEntry, rejectedEntry] } },
    ...options.answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <TeamLayout>
        <TeamPage />
      </TeamLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const section = (name: RegExp) => screen.getByRole("heading", { level: 3, name }).closest("section")!;
const dialog = () => screen.getByRole("dialog");
const described = (element: HTMLElement) =>
  document.getElementById(element.getAttribute("aria-describedby") ?? "")?.textContent ?? null;
const sent = async (requests: RecordedRequest[], method: string, path: string) => {
  let found: RecordedRequest | undefined;
  await waitFor(() => {
    found = requests.find((request) => request.method === method && request.path === path);
    expect(found).toBeTruthy();
  });
  return found!;
};

afterEach(() => {
  navigation.search = "tab=competitions";
  cleanup();
  vi.unstubAllGlobals();
});

describe("a team's Competitions & Rosters", () => {
  it("lists the open editions and the team's entries, with the roster linking to the team's roster page", async () => {
    render();
    expect(await screen.findByRole("tab", { name: "Competitions & Rosters", selected: true })).toBeTruthy();
    await screen.findByRole("heading", { level: 3, name: "Open for registration (2)" });
    const open = section(/Open for registration/);
    expect(within(open).getByText("Registered: approved")).toBeTruthy();
    expect(within(open).getByRole("button", { name: "Register for Metro Under-17 Cup 2027" }).hasAttribute("disabled")).toBe(false);

    await screen.findByRole("heading", { level: 3, name: "Entries (2)" });
    const entries = section(/Entries/);
    const link = within(entries).getAllByRole("link", { name: "Draft, 2 entries: Metro Sevens Series 2027 roster" })[0]!;
    expect(link.getAttribute("href")).toBe(`/t/kmsa/teams/${kestrelsTeam.id}/rosters/${kestrelsEntry.roster!.id}`);
    expect(within(entries).getByText("The squad's players are over the age limit.")).toBeTruthy();
    expect(within(entries).getAllByText("After approval").length).toBeGreaterThan(0);
  });

  it("registers: a draft, then submitted from its version, with the note", async () => {
    const draft = { id: "0199a3f0-0000-7000-8000-0000000009b1", version: 1, status: "DRAFT" };
    const requests = render({
      answers: {
        [`POST ${teamPath}/registrations`]: { status: 201, body: draft },
        [`POST ${teamPath}/registrations/${draft.id}/submit`]: { status: 200, body: { ...draft, status: "SUBMITTED", version: 2 } },
      },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Register for Metro Under-17 Cup 2027" }));
    fireEvent.change(within(dialog()).getByLabelText("Note (optional)"), { target: { value: "  Our first season.  " } });
    fireEvent.click(within(dialog()).getByRole("button", { name: "Register" }));

    const create = await sent(requests, "POST", `${teamPath}/registrations`);
    expect(create.body).toEqual({ editionId: underSeventeenEdition.id, note: "Our first season." });
    const submit = await sent(requests, "POST", `${teamPath}/registrations/${draft.id}/submit`);
    expect(submit.headers.get("if-match")).toBe('"1"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(
      screen.getByText(`${kestrelsTeam.name} registered for Metro Under-17 Cup 2027: waiting for the competition's decision.`),
    ).toBeTruthy();
  });

  it("keeps the draft when its submit is refused, says so, and offers Submit on its row", async () => {
    const draft = { id: "0199a3f0-0000-7000-8000-0000000009b1", version: 1, status: "DRAFT" };
    const draftEntry = competitionEntry({ id: draft.id, status: "DRAFT", roster: null, edition: underSeventeenEdition });
    let created = false;
    render({
      answers: {
        [`GET ${teamPath}/competition-entries`]: () => ({
          status: 200,
          body: { items: created ? [draftEntry, kestrelsEntry] : [kestrelsEntry] },
        }),
        [`POST ${teamPath}/registrations`]: () => {
          created = true;
          return { status: 201, body: draft };
        },
        [`POST ${teamPath}/registrations/${draft.id}/submit`]: {
          status: 409,
          body: problem("EDITION_REGISTRATION_CLOSED", 409),
        },
      },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Register for Metro Under-17 Cup 2027" }));
    fireEvent.click(within(dialog()).getByRole("button", { name: "Register" }));
    expect(
      await within(dialog()).findByText("The registration is saved as a draft: submit it from Entries while registration is open."),
    ).toBeTruthy();
    expect(within(dialog()).getByRole("button", { name: "Register" }).hasAttribute("disabled")).toBe(true);
    fireEvent.keyDown(dialog(), { key: "Escape" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    fireEvent.pointerDown(await screen.findByRole("button", { name: "Metro Under-17 Cup 2027 registration" }));
    expect(await screen.findByRole("menuitem", { name: "Submit" })).toBeTruthy();
  });

  it("submits a draft and withdraws an entrant from the version shown, with a confirm step", async () => {
    const draftEntry = competitionEntry({
      id: "0199a3f0-0000-7000-8000-0000000009b2",
      status: "DRAFT",
      version: 1,
      roster: null,
      edition: underSeventeenEdition,
    });
    const requests = render({
      answers: {
        [`GET ${teamPath}/competition-entries`]: { status: 200, body: { items: [draftEntry, kestrelsEntry] } },
        [`POST ${teamPath}/registrations/${draftEntry.id}/submit`]: { status: 200, body: {} },
        [`POST ${teamPath}/registrations/${kestrelsEntry.id}/withdraw`]: { status: 200, body: {} },
      },
    });
    fireEvent.pointerDown(await screen.findByRole("button", { name: "Metro Under-17 Cup 2027 registration" }));
    fireEvent.click(await screen.findByRole("menuitem", { name: "Submit" }));
    fireEvent.click(within(dialog()).getByRole("button", { name: "Submit" }));
    expect((await sent(requests, "POST", `${teamPath}/registrations/${draftEntry.id}/submit`)).headers.get("if-match")).toBe('"1"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

    fireEvent.pointerDown(screen.getByRole("button", { name: "Metro Sevens Series 2027 registration" }));
    expect(await screen.findAllByRole("menuitem")).toHaveLength(1);
    fireEvent.click(screen.getByRole("menuitem", { name: "Withdraw" }));
    expect(within(dialog()).getByText(/leaves the edition as an entrant: its roster stays as it is/)).toBeTruthy();
    fireEvent.click(within(dialog()).getByRole("button", { name: "Withdraw" }));
    expect((await sent(requests, "POST", `${teamPath}/registrations/${kestrelsEntry.id}/withdraw`)).headers.get("if-match")).toBe(
      '"1"',
    );
  });

  it("offers Reload when the registration changed since it was shown", async () => {
    const requests = render({
      answers: {
        [`POST ${teamPath}/registrations/${kestrelsEntry.id}/withdraw`]: {
          status: 409,
          body: problem("REGISTRATION_CONCURRENCY_CONFLICT", 409),
        },
      },
    });
    fireEvent.pointerDown(await screen.findByRole("button", { name: "Metro Sevens Series 2027 registration" }));
    fireEvent.click(await screen.findByRole("menuitem", { name: "Withdraw" }));
    fireEvent.click(within(dialog()).getByRole("button", { name: "Withdraw" }));
    fireEvent.click(await within(dialog()).findByRole("button", { name: "Reload" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() =>
      expect(requests.filter((request) => request.path === `${teamPath}/competition-entries`).length).toBeGreaterThan(1),
    );
  });

  it("offers a disbanded team neither Register nor Submit, says why, and still offers Withdraw", async () => {
    const draftEntry = competitionEntry({ id: "0199a3f0-0000-7000-8000-0000000009b2", status: "DRAFT", roster: null, edition: underSeventeenEdition });
    render({
      shown: team({ ...kestrelsTeam, status: "DISBANDED" }),
      answers: { [`GET ${teamPath}/competition-entries`]: { status: 200, body: { items: [draftEntry] } } },
    });
    const button = await screen.findByRole("button", { name: "Register for Metro Under-17 Cup 2027" });
    expect(button.hasAttribute("disabled")).toBe(true);
    expect(described(button)).toBe("Only an active or inactive team can register.");
    fireEvent.pointerDown(await screen.findByRole("button", { name: "Metro Under-17 Cup 2027 registration" }));
    expect(await screen.findByRole("menuitem", { name: "Withdraw" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Submit" })).toBeNull();
    expect(screen.getByText("Only an active or inactive team can register. A draft is submitted once the team is.")).toBeTruthy();
  });

  it("disables the changes on a read-only tenant, with the reason", async () => {
    render({ readOnly: true });
    const button = await screen.findByRole("button", { name: "Register for Metro Under-17 Cup 2027" });
    expect(button.hasAttribute("disabled")).toBe(true);
    expect(described(button)).toMatch(/read-only/i);
    const menu = await screen.findByRole("button", { name: "Metro Sevens Series 2027 registration" });
    expect(menu.hasAttribute("disabled")).toBe(true);
    expect(described(menu)).toMatch(/read-only/i);
  });

  it("is read-only for a holder of registration.read alone, and hidden without it", async () => {
    render({ atTeam: ["registration.read"] });
    await screen.findByRole("heading", { level: 3, name: "Entries (2)" });
    expect(screen.queryByRole("button", { name: /^Register for/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /registration$/ })).toBeNull();
    cleanup();

    navigation.search = "";
    render({ atTeam: [] });
    await screen.findByRole("heading", { level: 1, name: kestrelsTeam.name });
    expect(screen.queryByRole("tab", { name: "Competitions & Rosters" })).toBeNull();
  });
});
