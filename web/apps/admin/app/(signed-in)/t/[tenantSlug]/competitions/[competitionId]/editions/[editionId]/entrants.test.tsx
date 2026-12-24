// An edition's Entrants & registrations tab (S09 T6c2, D8, D21): the registrations in their sections; Enter a team (the
// search, a team that can't be chosen, a full edition); the decisions from the version their dialog opened on (reject
// and disqualify with a reason), a conflict offering Reload, the history; a read-only tenant and an archived
// competition disable the changes with the reason, a viewer reads, a competition manager decides at their competition;
// the checklist links to the tab.
import type { components } from "@msp/api-client";
import { QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import {
  comets,
  competitionAnswers,
  createdStatus,
  editionDetail,
  entrantCandidate,
  kestrels,
  moses,
  ravens,
  series,
  swifts,
} from "@/test/competitions";
import { ladder, showdown } from "@/test/formats";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import TenantWorkspaceLayout from "../../../../layout";
import CompetitionLayout from "../../layout";
import type { Edition } from "../edition-data";
import type { Registration } from "../registration-data";
import EditionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", editionId: "", tab: "entrants" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId, editionId: navigation.editionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}/editions/${navigation.editionId}`,
  useSearchParams: () => new URLSearchParams(navigation.tab ? { tab: navigation.tab } : {}),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const everyMember = [
  "tenant.capabilities.read",
  "tenant.settings.read",
  "sport.read",
  "tenant.sport.read",
  "format.read",
  "ruleset.read",
];
const viewer = [...everyMember, "competition.read", "edition.read", "registration.read"];
const decisions = [
  "registration.enter",
  "registration.candidates",
  "registration.approve",
  "registration.reject",
  "registration.waitlist",
  "registration.withdraw",
  "registration.disqualify",
];
const manager = [...viewer, ...decisions];

function capabilities(tenantWide: TenantCapabilities, atCompetition: string[]) {
  return (request: RecordedRequest): Answer => {
    const query = new URLSearchParams(request.search);
    if (query.get("scopeType") !== "COMPETITION" || query.get("scopeId") !== navigation.competitionId) {
      return { status: 200, body: tenantWide };
    }
    const scope = { type: "COMPETITION" as const, id: navigation.competitionId };
    return { status: 200, body: { ...tenantWide, actions: [...tenantWide.actions, ...atCompetition], scope } };
  };
}

const editionPath = `/api/admin/v1/competitions/${series.id}/editions/${editionDetail().id}`;
const registrationsPath = `${editionPath}/registrations`;

function open(
  {
    shown = editionDetail(),
    items = [swifts, kestrels, comets, ravens],
    tenantWide = tenantCapabilities([...manager, "team.read"]),
    atCompetition = [],
    me,
    answers = {},
  }: {
    shown?: Edition;
    items?: Registration[];
    tenantWide?: TenantCapabilities;
    atCompetition?: string[];
    me?: Answer;
    answers?: Answers;
  } = {},
) {
  navigation.competitionId = series.id;
  navigation.editionId = shown.id;
  const requests: RecordedRequest[] = fakeApi({
    ...competitionAnswers(tenantWide.actions),
    ...(me ? { "GET /api/account/v1/me": me } : {}),
    "GET /api/admin/v1/me/capabilities": capabilities(tenantWide, atCompetition),
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: series },
    [`GET /api/admin/v1/competitions/${series.id}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    [`GET ${editionPath}`]: { status: 200, body: shown },
    // The list as the server would read it again: each registration a change answered, as answered.
    [`GET ${registrationsPath}`]: () => {
      const list = [...items];
      for (const request of requests.filter((item) => item.method === "POST")) {
        const answer = answers[`POST ${request.path}`];
        const saved = (typeof answer === "function" ? undefined : answer)?.body as Registration | undefined;
        if (saved?.id === undefined || (answer as Answer).status >= 400) {
          continue;
        }
        const at = list.findIndex((item) => item.id === saved.id);
        if (at >= 0) {
          list[at] = saved;
        } else {
          list.push(saved);
        }
      }
      return { status: 200, body: { items: list } };
    },
    "GET /api/admin/v1/formats": { status: 200, body: { items: [ladder, showdown] } },
    "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague, quickBout] } },
    ...answers,
  });
  const page = () => (
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <EditionPage />
      </CompetitionLayout>
    </TenantWorkspaceLayout>
  );
  const { rerender, queryClient } = renderWithQuery(page());
  // A change of address (the mocked search params aren't reactive): render the page again as it now is.
  rendered.again = () => rerender(<QueryClientProvider client={queryClient}>{page()}</QueryClientProvider>);
  return requests;
}

const rendered: { again: () => void } = { again: () => undefined };
const panel = () => screen.getByRole("tabpanel");
const loaded = () => screen.findByRole("heading", { level: 3, name: /^Entrants \(/ });
const section = (title: string | RegExp) => within(panel()).getByRole("heading", { level: 3, name: title }).closest("section")!;
const rowNames = (title: string | RegExp) =>
  within(section(title))
    .queryAllByRole("rowheader")
    .map((cell) => within(cell).getAllByText(/./)[0]!.textContent);
const openMenu = (team: string) =>
  fireEvent.pointerDown(screen.getByRole("button", { name: `${team}'s registration` }), {
    button: 0,
    ctrlKey: false,
    pointerType: "mouse",
  });
const menuItems = async (team: string) => {
  openMenu(team);
  const items = (await screen.findAllByRole("menuitem")).map((item) => item.textContent);
  fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
  await waitFor(() => expect(screen.queryByRole("menu")).toBeNull());
  return items;
};
const choose = async (team: string, item: string) => {
  openMenu(team);
  fireEvent.click(await screen.findByRole("menuitem", { name: item }));
};
const dialog = () => screen.getByRole("dialog");
const press = (name: string) => fireEvent.click(within(dialog()).getByRole("button", { name }));
const sent = async (requests: RecordedRequest[], method: string, path: string) => {
  let found: RecordedRequest | undefined;
  await waitFor(() => {
    found = requests.find((request) => request.method === method && request.path === path);
    expect(found).toBeTruthy();
  });
  return found!;
};

afterEach(() => {
  navigation.competitionId = "";
  navigation.editionId = "";
  navigation.tab = "entrants";
  cleanup();
  vi.unstubAllGlobals();
});

describe("The Entrants & registrations tab", () => {
  it("lists what waits for a decision, the entrants and the others", async () => {
    open();
    await loaded();
    expect(rowNames("Waiting for a decision")).toEqual(["Ntinda Swifts FC", "Bukoto Comets FC"]);
    expect(rowNames("Entrants (1)")).toEqual(["Kisaasi Kestrels FC"]);
    expect(rowNames("Other registrations")).toEqual(["Kyebando Ravens FC"]);
    const others = section("Other registrations");
    expect(within(others).getAllByText(/Applied for the women's competition by mistake/).length).toBeGreaterThan(0);
    expect(within(section("Entrants (1)")).getAllByText("Entered by the competition").length).toBeGreaterThan(0);
    expect(within(section("Entrants (1)")).getByRole("link", { name: "Kisaasi Kestrels FC" }).getAttribute("href")).toBe(
      `/t/kmsa/teams/${kestrels.team.id}`,
    );
  });

  it("says when there is nothing yet", async () => {
    open({ items: [] });
    await loaded();
    expect(within(section("Waiting for a decision")).getByText("None waiting.")).toBeTruthy();
    expect(within(section("Entrants (0)")).getByText("No entrants yet.")).toBeTruthy();
  });

  it("offers each registration the decisions its status allows, and its history", async () => {
    open();
    await loaded();
    expect(await menuItems("Ntinda Swifts FC")).toEqual(["History", "Approve", "Waitlist", "Reject", "Withdraw"]);
    expect(await menuItems("Bukoto Comets FC")).toEqual(["History", "Approve", "Withdraw"]);
    expect(await menuItems("Kisaasi Kestrels FC")).toEqual(["History", "Withdraw", "Disqualify"]);
    expect(await menuItems("Kyebando Ravens FC")).toEqual(["History"]);
  });

  it("shows a registration's history, newest first", async () => {
    open();
    await loaded();
    await choose("Kyebando Ravens FC", "History");
    const rows = within(dialog()).getAllByRole("rowheader").map((cell) => within(cell).getAllByText(/./)[0]!.textContent);
    expect(rows).toEqual(["Submitted → Rejected", "Draft → Submitted", "Recorded as draft"]);
  });

  it("approves from the version the dialog opened on, then focuses the Entrants", async () => {
    const approved = { ...swifts, status: "APPROVED" as const, decidedAt: "2027-01-10T09:00:00Z", version: 3 };
    const requests = open({
      answers: { [`POST ${registrationsPath}/${swifts.id}/approve`]: { status: 200, body: approved } },
    });
    await loaded();
    await choose("Ntinda Swifts FC", "Approve");
    press("Approve");

    const approve = await sent(requests, "POST", `${registrationsPath}/${swifts.id}/approve`);
    expect(approve.headers.get("If-Match")).toBe('"2"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(rowNames(/^Entrants/)).toEqual(["Ntinda Swifts FC", "Kisaasi Kestrels FC"]));
    expect(screen.getAllByRole("status").map((item) => item.textContent)).toContain("Ntinda Swifts FC: approved.");
    await waitFor(() => expect(document.activeElement?.id).toBe("registrations-entrants"));
    // The edition is read again for its checklist counts.
    await waitFor(() => expect(requests.filter((request) => request.path === editionPath).length).toBeGreaterThan(1));
  });

  it("says why an approval is refused when the edition is full", async () => {
    open({
      answers: { [`POST ${registrationsPath}/${comets.id}/approve`]: { status: 409, body: problem("EDITION_ENTRANTS_FULL", 409) } },
    });
    await loaded();
    await choose("Bukoto Comets FC", "Approve");
    press("Approve");
    expect(await within(dialog()).findByText("Withdraw or disqualify an entrant first to make a place.")).toBeTruthy();
  });

  it("rejects and disqualifies with a reason", async () => {
    const rejected: Registration = { ...swifts, status: "REJECTED", decisionReason: "Squad list not received", version: 3 };
    const disqualified: Registration = {
      ...kestrels,
      status: "DISQUALIFIED",
      decisionReason: "Fielded a suspended player",
      version: 2,
    };
    const requests = open({
      answers: {
        [`POST ${registrationsPath}/${swifts.id}/reject`]: { status: 200, body: rejected },
        [`POST ${registrationsPath}/${kestrels.id}/disqualify`]: { status: 200, body: disqualified },
      },
    });
    await loaded();
    await choose("Ntinda Swifts FC", "Reject");
    press("Reject");
    expect(await within(dialog()).findByText("Give a reason: it is kept in the audit trail.")).toBeTruthy();
    fireEvent.change(within(dialog()).getByLabelText("Reason"), { target: { value: "Squad list not received" } });
    press("Reject");
    const reject = await sent(requests, "POST", `${registrationsPath}/${swifts.id}/reject`);
    expect(reject.body).toEqual({ reason: "Squad list not received" });
    expect(reject.headers.get("If-Match")).toBe('"2"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

    await choose("Kisaasi Kestrels FC", "Disqualify");
    fireEvent.change(within(dialog()).getByLabelText("Reason"), { target: { value: "Fielded a suspended player" } });
    press("Disqualify");
    const disqualify = await sent(requests, "POST", `${registrationsPath}/${kestrels.id}/disqualify`);
    expect(disqualify.body).toEqual({ reason: "Fielded a suspended player" });
    await waitFor(() =>
      expect(rowNames("Other registrations")).toEqual(["Ntinda Swifts FC", "Kisaasi Kestrels FC", "Kyebando Ravens FC"]),
    );
  });

  it("says a drawn structure needs a new draw when an entrant is withdrawn", async () => {
    open({ shown: editionDetail({ structure: { status: "DRAFT", stale: false } }) });
    await loaded();
    await choose("Kisaasi Kestrels FC", "Withdraw");
    expect(within(dialog()).getByText(/The draw will need to be run again\./)).toBeTruthy();
  });

  it("offers Reload when the registration changed since the dialog opened, and reads it again", async () => {
    const requests = open({
      answers: {
        [`POST ${registrationsPath}/${comets.id}/withdraw`]: { status: 409, body: problem("REGISTRATION_CONCURRENCY_CONFLICT", 409) },
      },
    });
    await loaded();
    await choose("Bukoto Comets FC", "Withdraw");
    press("Withdraw");
    expect(await within(dialog()).findByText("This record changed since you opened it")).toBeTruthy();
    const reads = (path: string) => requests.filter((request) => request.method === "GET" && request.path === path).length;
    const before = { registrations: reads(registrationsPath), edition: reads(editionPath) };
    press("Reload");
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(reads(registrationsPath)).toBeGreaterThan(before.registrations));
    await waitFor(() => expect(reads(editionPath)).toBeGreaterThan(before.edition));
  });

  it("shows a direct entry's note with its history", async () => {
    open({ items: [{ ...kestrels, note: "Late entry agreed at the clubs' meeting" }] });
    await loaded();
    await choose("Kisaasi Kestrels FC", "History");
    expect(within(dialog()).getByText("Late entry agreed at the clubs' meeting")).toBeTruthy();
  });
});

describe("Enter a team", () => {
  const candidatesPath = `${editionPath}/entrant-candidates`;
  const find = async (text: string) =>
    fireEvent.change(await within(dialog()).findByLabelText(/^Find (a|another) team$/), { target: { value: text } });

  it("finds a team, enters it with a note, then focuses the Entrants", async () => {
    const entered: Registration = {
      ...kestrels,
      id: "0199a3f0-0000-7000-8000-0000000009a5",
      team: { id: entrantCandidate().id, name: "Nakawa Nomads FC", shortName: null, code: null, status: "ACTIVE" },
      note: "Late entry agreed at the clubs' meeting",
    };
    const requests = open({
      answers: {
        [`GET ${candidatesPath}`]: {
          status: 200,
          body: {
            items: [
              entrantCandidate(),
              entrantCandidate({
                id: swifts.team.id,
                name: "Ntinda Swifts FC",
                registration: { id: swifts.id, status: "SUBMITTED" },
              }),
            ],
            hasMore: false,
          },
        },
        [`POST ${registrationsPath}`]: { status: 201, body: entered },
      },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Enter a team" }));
    press("Enter team");
    expect(await within(dialog()).findByText("Choose the team to enter.")).toBeTruthy();

    await find("Na");
    const taken = await within(dialog()).findByRole("button", { name: "Choose Ntinda Swifts FC" });
    expect(taken).toHaveProperty("disabled", true);
    expect(within(dialog()).getByText("Already registered: submitted.")).toBeTruthy();
    const search = await sent(requests, "GET", candidatesPath);
    expect(new URLSearchParams(search.search).get("q")).toBe("Na");
    fireEvent.click(within(dialog()).getByRole("button", { name: "Choose Nakawa Nomads FC" }));
    fireEvent.change(within(dialog()).getByLabelText("Note (optional)"), {
      target: { value: "Late entry agreed at the clubs' meeting" },
    });
    press("Enter team");

    const post = await sent(requests, "POST", registrationsPath);
    expect(post.body).toEqual({ teamId: entrantCandidate().id, note: "Late entry agreed at the clubs' meeting" });
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(rowNames(/^Entrants/)).toEqual(["Kisaasi Kestrels FC", "Nakawa Nomads FC"]));
    await waitFor(() => expect(document.activeElement?.id).toBe("registrations-entrants"));
  });

  it("says when the edition is full", async () => {
    open({
      answers: {
        [`GET ${candidatesPath}`]: { status: 200, body: { items: [entrantCandidate()], hasMore: false } },
        [`POST ${registrationsPath}`]: { status: 409, body: problem("EDITION_ENTRANTS_FULL", 409) },
      },
    });
    await loaded();
    fireEvent.click(screen.getByRole("button", { name: "Enter a team" }));
    await find("Nakawa");
    fireEvent.click(await within(dialog()).findByRole("button", { name: "Choose Nakawa Nomads FC" }));
    press("Enter team");
    expect(await within(dialog()).findByText("Withdraw or disqualify an entrant first to make a place.")).toBeTruthy();
  });

  it.each([
    ["in progress", "IN_PROGRESS"],
    ["cancelled", "CANCELLED"],
  ] as const)("isn't offered once the edition is %s", async (_, status) => {
    open({ shown: editionDetail({ status }) });
    await loaded();
    expect(screen.queryByRole("button", { name: "Enter a team" })).toBeNull();
  });
});

describe("Who gets the changes", () => {
  it("disables them with the reason on a read-only tenant", async () => {
    open({ tenantWide: readOnlyCapabilities(viewer, decisions) });
    await loaded();
    const enter = screen.getByRole("button", { name: "Enter a team" });
    expect(enter).toHaveProperty("disabled", true);
    expect(document.getElementById(enter.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
    expect(await menuItems("Ntinda Swifts FC")).toEqual(["History"]);
  });

  it("disables them with the reason for an archived competition's edition", async () => {
    open({ answers: { [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: { ...series, status: "ARCHIVED" } } } });
    await loaded();
    const enter = screen.getByRole("button", { name: "Enter a team" });
    await waitFor(() => expect(enter).toHaveProperty("disabled", true));
    expect(document.getElementById(enter.getAttribute("aria-describedby")!)?.textContent).toBe(
      "Metro Sevens Series is archived: unarchive it before changing its editions.",
    );
    expect(await menuItems("Ntinda Swifts FC")).toEqual(["History"]);
  });

  it("offers no change until the competition is read", async () => {
    open({ answers: { [`GET /api/admin/v1/competitions/${series.id}`]: { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) } } });
    await loaded();
    expect(screen.getByRole("button", { name: "Enter a team" })).toHaveProperty("disabled", true);
    expect(await menuItems("Ntinda Swifts FC")).toEqual(["History"]);
  });

  it("doesn't offer Enter a team without the team search", async () => {
    open({ tenantWide: tenantCapabilities(manager.filter((action) => action !== "registration.candidates")) });
    await loaded();
    expect(screen.queryByRole("button", { name: "Enter a team" })).toBeNull();
    expect(await menuItems("Ntinda Swifts FC")).toEqual(["History", "Approve", "Waitlist", "Reject", "Withdraw"]);
  });

  it("lets a viewer read, without team links they can't open", async () => {
    open({ tenantWide: tenantCapabilities(viewer) });
    await loaded();
    expect(screen.queryByRole("button", { name: "Enter a team" })).toBeNull();
    expect(within(section("Entrants (1)")).queryByRole("link")).toBeNull();
    expect(await menuItems("Ntinda Swifts FC")).toEqual(["History"]);
  });

  it("gives a competition manager this competition's decisions", async () => {
    open({ me: moses, tenantWide: tenantCapabilities(everyMember), atCompetition: manager });
    await loaded();
    expect(await screen.findByRole("button", { name: "Enter a team" })).toHaveProperty("disabled", false);
    expect(await menuItems("Ntinda Swifts FC")).toEqual(["History", "Approve", "Waitlist", "Reject", "Withdraw"]);
  });

  it("has no tab for someone who can't read registrations", async () => {
    navigation.tab = "";
    open({ tenantWide: tenantCapabilities([...everyMember, "competition.read", "edition.read"]) });
    await screen.findByRole("heading", { level: 1, name: "2027" });
    expect(screen.getAllByRole("tab").map((tab) => tab.textContent)).toEqual(["Overview", "Rules"]);
    expect(screen.queryByRole("link", { name: /Go to entrants/ })).toBeNull();
  });
});

describe("The checklist", () => {
  it("links approving entrants to the tab", async () => {
    navigation.tab = "";
    open();
    await screen.findByRole("heading", { level: 1, name: "2027" });
    const steps = within(screen.getByRole("list", { name: "Next actions" })).getAllByRole("listitem");
    expect(within(steps[1]!).getByRole("link", { name: "Go to entrants & registrations" }).getAttribute("href")).toBe(
      `/t/kmsa/competitions/${series.id}/editions/${editionDetail().id}?tab=entrants`,
    );
    expect(within(steps[0]!).queryByRole("link")).toBeNull();
    expect(screen.getAllByRole("tab").map((tab) => tab.textContent)).toEqual(["Overview", "Entrants & registrations", "Rules"]);
  });

  it("focuses the tab's heading once its link opens it", async () => {
    navigation.tab = "";
    open();
    await screen.findByRole("heading", { level: 1, name: "2027" });
    fireEvent.click(screen.getByRole("link", { name: "Go to entrants & registrations" }));
    navigation.tab = "entrants";
    rendered.again();
    await waitFor(() => expect(document.activeElement?.id).toBe("edition-tab-entrants"));
  });

  it("links entering teams to the tab for direct entry", async () => {
    navigation.tab = "";
    open({ shown: editionDetail({ status: "DRAFT", entryMode: "DIRECT" }) });
    await screen.findByRole("heading", { level: 1, name: "2027" });
    const steps = within(screen.getByRole("list", { name: "Next actions" })).getAllByRole("listitem");
    expect(within(steps[0]!).getByRole("link", { name: "Go to entrants & registrations" })).toBeTruthy();
  });
});
