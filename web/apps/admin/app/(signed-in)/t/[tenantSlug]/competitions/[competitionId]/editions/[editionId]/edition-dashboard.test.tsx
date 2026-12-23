// An edition's dashboard (S09 T6c1, D4, D21): the header with the moves its status and entry mode allow, each from the
// version its dialog opened on (cancel with a reason), a start refused for what is missing, a conflict offering Reload;
// the next-actions checklist and the overview; a read-only tenant disables the moves with the reason, a viewer gets
// none, a competition manager at their competition gets them; the Editions tab links each edition here.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import {
  competitionAnswers,
  createdStatus,
  editionDetail,
  moses,
  series,
} from "@/test/competitions";
import { ladder, showdown } from "@/test/formats";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import TenantWorkspaceLayout from "../../../../layout";
import CompetitionLayout from "../../layout";
import CompetitionPage from "../../page";
import type { Edition } from "../edition-data";
import EditionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", editionId: "", tab: "" }));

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
const viewer = [...everyMember, "competition.read", "edition.read"];
const moves = ["edition.registration.open", "edition.registration.close", "edition.start", "edition.cancel"];
const manager = [...viewer, ...moves];

/** The tenant-wide capabilities, and the competition's (with `atCompetition` added) when asked with its scope. */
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

function open(
  {
    shown = editionDetail(),
    tenantWide = tenantCapabilities(manager),
    atCompetition = [],
    me,
    answers = {},
    page = <EditionPage />,
  }: {
    shown?: Edition;
    tenantWide?: TenantCapabilities;
    atCompetition?: string[];
    me?: Answer;
    answers?: Answers;
    page?: React.ReactNode;
  } = {},
) {
  navigation.competitionId = series.id;
  navigation.editionId = shown.id;
  const requests = fakeApi({
    ...competitionAnswers(tenantWide.actions),
    ...(me ? { "GET /api/account/v1/me": me } : {}),
    "GET /api/admin/v1/me/capabilities": capabilities(tenantWide, atCompetition),
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: series },
    [`GET /api/admin/v1/competitions/${series.id}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    [`GET ${editionPath}`]: { status: 200, body: shown },
    "GET /api/admin/v1/formats": { status: 200, body: { items: [ladder, showdown] } },
    "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague, quickBout] } },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>{page}</CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const loaded = (label = "2027") => screen.findByRole("heading", { level: 1, name: label });
const header = () => screen.getByRole("heading", { level: 1 }).closest("header")!;
const headerButtons = () =>
  within(header())
    .queryAllByRole("button")
    .map((button) => button.textContent);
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
  navigation.tab = "";
  cleanup();
  vi.unstubAllGlobals();
});

describe("An edition's dashboard", () => {
  it("shows the edition, the next actions and the rules it uses", async () => {
    open();
    await loaded();
    expect(within(header()).getByRole("link", { name: "Metro Sevens Series" }).getAttribute("href")).toBe(
      `/t/kmsa/competitions/${series.id}?tab=editions`,
    );
    expect(within(header()).getByText("Metro Sevens Series", { selector: "p" })).toBeTruthy();
    expect(within(header()).getByText("6 Feb 2027 to 27 Nov 2027 · Registration")).toBeTruthy();
    const steps = within(screen.getByRole("list", { name: "Next actions" })).getAllByRole("listitem");
    expect(steps.map((item) => item.textContent)).toEqual([
      "1. Open registration: doneOpen: close it before starting",
      "2. Approve entrants: to do6 approved, 2 waiting",
      "3. Rosters approved: to do0 of 6 approved",
      "4. Run the draw and publish: to doNot drawn",
      "5. Start: to doNot started: close registration first",
    ]);
    expect(await screen.findByText("Ring league (version 2)")).toBeTruthy();
    expect(screen.getByText("Ladder climb (version 3)")).toBeTruthy();
    expect(screen.getByText("1 rule")).toBeTruthy();
    expect(screen.getByText("Version 1 (frozen)")).toBeTruthy();
    expect(screen.getByText("4 Jan 2027")).toBeTruthy();
  });

  it.each([
    ["a draft taking registrations", editionDetail({ status: "DRAFT" }), ["Open registration", "Cancel edition"]],
    [
      "a direct-entry draft",
      editionDetail({ status: "DRAFT", entryMode: "DIRECT" }),
      ["Start", "Cancel edition"],
    ],
    ["an edition open for registration", editionDetail(), ["Close registration", "Cancel edition"]],
    ["an edition closed for registration", editionDetail({ status: "REGISTRATION_CLOSED" }), ["Start", "Cancel edition"]],
    ["an edition in progress", editionDetail({ status: "IN_PROGRESS" }), ["Cancel edition"]],
    ["a cancelled edition", editionDetail({ status: "CANCELLED" }), []],
  ] as const)("offers %s the moves its status allows", async (_, shown, expected) => {
    open({ shown });
    await loaded();
    await waitFor(() => expect(headerButtons()).toEqual(expected));
  });

  it("opens registration from the version the dialog opened on, saying the rules freeze, then focuses the status", async () => {
    const draft = editionDetail({ status: "DRAFT", rules: { ...editionDetail().rules, currentVersion: null } });
    const requests = open({
      shown: draft,
      answers: {
        [`POST ${editionPath}/registration/open`]: {
          status: 200,
          body: { ...draft, status: "REGISTRATION_OPEN", rules: editionDetail().rules, version: 5 },
        },
      },
    });
    await loaded();
    fireEvent.click(await within(header()).findByRole("button", { name: "Open registration" }));
    expect(within(dialog()).getByText(/Its rules are frozen as version 1/)).toBeTruthy();
    press("Open registration");

    const move = await sent(requests, "POST", `${editionPath}/registration/open`);
    expect(move.headers.get("If-Match")).toBe('"4"');
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await within(header()).findByText("Registration open")).toBeTruthy();
    await waitFor(() => expect(document.activeElement?.id).toBe("edition-status"));
    expect(await screen.findByText("Version 1 (frozen)")).toBeTruthy();
  });

  it("cancels with a reason", async () => {
    const requests = open({
      answers: {
        [`POST ${editionPath}/cancel`]: { status: 200, body: editionDetail({ status: "CANCELLED", version: 5 }) },
      },
    });
    await loaded();
    fireEvent.click(await within(header()).findByRole("button", { name: "Cancel edition" }));
    press("Cancel edition");
    expect(await within(dialog()).findByText("Give a reason: it is kept in the audit trail.")).toBeTruthy();
    fireEvent.change(within(dialog()).getByLabelText("Reason"), { target: { value: "Not enough clubs this year" } });
    press("Cancel edition");

    const cancel = await sent(requests, "POST", `${editionPath}/cancel`);
    expect(cancel.body).toEqual({ reason: "Not enough clubs this year" });
    expect(cancel.headers.get("If-Match")).toBe('"4"');
    await waitFor(() => expect(screen.queryByRole("list", { name: "Next actions" })).toBeNull());
    // No move is left, but the change is still announced and the status takes the focus.
    await waitFor(() =>
      expect(screen.getAllByRole("status").map((item) => item.textContent)).toContain("2027: cancelled."),
    );
    await waitFor(() => expect(document.activeElement?.id).toBe("edition-status"));
    expect(headerButtons()).toEqual([]);
  });

  it("names what a start still needs when it is refused", async () => {
    open({
      shown: editionDetail({ status: "REGISTRATION_CLOSED" }),
      answers: {
        [`POST ${editionPath}/start`]: {
          status: 422,
          body: problem("EDITION_NOT_READY", 422, { missing: ["ENTRANTS", "STRUCTURE"] }),
        },
      },
    });
    await loaded();
    fireEvent.click(await within(header()).findByRole("button", { name: "Start" }));
    press("Start");
    expect(
      await within(dialog()).findByText("It still needs at least two approved entrants and a published structure."),
    ).toBeTruthy();
  });

  it("offers Reload when the edition changed since the dialog opened", async () => {
    open({
      answers: { [`POST ${editionPath}/registration/close`]: { status: 409, body: problem("EDITION_CONCURRENCY_CONFLICT", 409) } },
    });
    await loaded();
    fireEvent.click(await within(header()).findByRole("button", { name: "Close registration" }));
    press("Close registration");
    expect(await within(dialog()).findByText("This record changed since you opened it")).toBeTruthy();
    expect(within(dialog()).getByRole("button", { name: "Reload" })).toBeTruthy();
  });

  it("is 'Page not found' for an edition of another competition", async () => {
    open({ answers: { [`GET ${editionPath}`]: { status: 404, body: problem("EDITION_NOT_FOUND", 404) } } });
    expect(await screen.findByText("Page not found")).toBeTruthy();
  });
});

describe("Who gets the moves", () => {
  it.each([
    ["open for registration", editionDetail(), ["Close registration", "Cancel edition"]],
    ["a draft", editionDetail({ status: "DRAFT" }), ["Open registration", "Cancel edition"]],
  ] as const)("disables them with the reason on a read-only tenant: %s", async (_, shown, names) => {
    open({ shown, tenantWide: readOnlyCapabilities(viewer, moves) });
    await loaded();
    for (const name of names) {
      const button = await within(header()).findByRole("button", { name });
      expect(button).toHaveProperty("disabled", true);
      expect(document.getElementById(button.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
    }
  });

  it("disables them with the reason for an archived competition's edition", async () => {
    open({ answers: { [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: { ...series, status: "ARCHIVED" } } } });
    await loaded();
    for (const name of ["Close registration", "Cancel edition"]) {
      const button = await within(header()).findByRole("button", { name });
      await waitFor(() => expect(button).toHaveProperty("disabled", true));
      expect(document.getElementById(button.getAttribute("aria-describedby")!)?.textContent).toBe(
        "Metro Sevens Series is archived: unarchive it before changing its editions.",
      );
    }
  });

  it("gives a viewer none, and a competition manager this competition's", async () => {
    open({ tenantWide: tenantCapabilities(viewer) });
    await loaded();
    expect(screen.getByRole("list", { name: "Next actions" })).toBeTruthy();
    expect(headerButtons()).toEqual([]);
    cleanup();

    open({ me: moses, tenantWide: tenantCapabilities(everyMember), atCompetition: manager });
    await loaded();
    await waitFor(() => expect(headerButtons()).toEqual(["Close registration", "Cancel edition"]));
  });

  it("isn't for someone who can't read editions", async () => {
    open({ tenantWide: tenantCapabilities(everyMember) });
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
  });
});

describe("The competition's Editions tab", () => {
  it("links each edition to its dashboard", async () => {
    navigation.tab = "editions";
    open({ page: <CompetitionPage /> });
    await screen.findByRole("heading", { level: 1, name: "Metro Sevens Series" });
    const link = within(screen.getByRole("tabpanel")).getAllByRole("link", { name: "2027" })[0]!;
    expect(link.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}/editions/${editionDetail().id}`);
  });
});
