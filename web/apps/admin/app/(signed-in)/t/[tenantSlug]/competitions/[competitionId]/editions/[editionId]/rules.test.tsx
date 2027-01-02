// The edition's Rules tab (S09 T6e2, D6, D7, D21): the current version with the rules changed from the template
// marked, the earlier versions newest first with what the next one changed; a draft's rules as they resolve now;
// Amend rules prefilled with the current version's values, its changes listed as typed, a reason, `If-Match`, a
// refusal under its rule, a conflict's Reload; a reader reads; a read-only tenant's Amend is disabled with the reason;
// an edition that takes no amendment says why; a competition manager amends at their competition.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import {
  competitionAnswers,
  createdStatus,
  editionDetail,
  moses,
  rulesSnapshot,
  rulesVersion,
  rulesV1,
  rulesV2,
  series,
} from "@/test/competitions";
import { ladder, showdown } from "@/test/formats";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import { ringball } from "@/test/sport-definitions";
import TenantWorkspaceLayout from "../../../../layout";
import CompetitionLayout from "../../layout";
import type { Edition } from "../edition-data";
import type { EditionRules } from "../rules-data";
import EditionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", editionId: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId, editionId: navigation.editionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}/editions/${navigation.editionId}`,
  useSearchParams: () => new URLSearchParams({ tab: "rules" }),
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
const manager = [...viewer, "edition.rules.amend"];

/** The 2027 season with its rules at version 2 (edition version 5). */
const amended = editionDetail({
  rules: { ...editionDetail().rules, overrides: rulesV2.overrides, hash: rulesV2.hash, currentVersion: 2 },
  status: "REGISTRATION_CLOSED",
  version: 5,
});
const frozen: EditionRules = { frozen: true, currentVersion: 2, draft: null, versions: [rulesV2, rulesV1] };
const draftEdition = editionDetail({
  status: "DRAFT",
  rules: { ...editionDetail().rules, currentVersion: null },
});
const draft: EditionRules = {
  frozen: false,
  currentVersion: null,
  draft: rulesSnapshot({ "standings.points.win": 4 }, "sha256:d4af7"),
  versions: [],
};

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
    shown = amended,
    rules = frozen,
    tenantWide = tenantCapabilities(manager),
    atCompetition = [],
    me,
    answers = {},
  }: {
    shown?: Edition;
    rules?: EditionRules | (() => Answer);
    tenantWide?: TenantCapabilities;
    atCompetition?: string[];
    me?: Answer;
    answers?: Answers;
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
    [`GET ${editionPath}/rules`]: typeof rules === "function" ? rules : { status: 200, body: rules },
    "GET /api/admin/v1/formats": { status: 200, body: { items: [ladder, showdown] } },
    "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague, quickBout] } },
    "GET /api/admin/v1/ruleset-templates/RING_LEAGUE": { status: 200, body: ringLeague },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <EditionPage />
      </CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const panel = () => within(screen.getByRole("tabpanel"));
const current = () => screen.findByRole("heading", { name: "Version 2 (current)" });
const dialog = () => within(screen.getByRole("dialog"));
const amendButton = () => panel().getByRole("button", { name: "Amend rules" });

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("The edition's Rules tab", () => {
  it("shows the current version, what it changed from the template, and its rules with the pinned versions", async () => {
    const requests = open({ tenantWide: tenantCapabilities(viewer) });
    await current();
    expect(screen.getByRole("tab", { name: "Rules", selected: true })).toBeTruthy();
    expect(panel().getByText("Ring league (version 2)")).toBeTruthy();
    expect(panel().getByText("Ladder climb (version 3)")).toBeTruthy();
    expect(panel().getByText("Board decision, 12 January")).toBeTruthy();
    expect(panel().getByText(rulesV2.hash)).toBeTruthy();
    const changed = panel().getByRole("list", { name: "Rules changed from the template" });
    expect(within(changed).getAllByRole("listitem").map((item) => item.textContent)).toEqual([
      "First spell (seconds): 600 → 720",
    ]);
    // The rules read with the definition's labels, the changed one marked.
    expect(panel().getAllByText("(changed)").length).toBeGreaterThan(0);
    const template = requests.find((request) => request.path === "/api/admin/v1/ruleset-templates/RING_LEAGUE");
    expect(template?.search).toBe("?version=2");
    // A reader gets no Amend, and no note: the edition takes amendments, just not from them.
    expect(panel().queryByRole("button", { name: "Amend rules" })).toBeNull();
  });

  it("lists the earlier versions newest first with what the next version changed, their rules on demand", async () => {
    open({ tenantWide: tenantCapabilities(viewer) });
    await current();
    const earlier = panel().getByRole("list", { name: "Earlier versions" });
    const items = within(earlier).getAllByRole("listitem").filter((item) => item.parentElement === earlier);
    expect(items).toHaveLength(1);
    expect(items[0]!.textContent).toContain("Version 1 · from");
    expect(within(items[0]!).getByText("The draft's rules, frozen as version 1")).toBeTruthy();
    const changes = within(items[0]!).getByRole("list", { name: "Changed in version 2" });
    expect(within(changes).getAllByRole("listitem").map((item) => item.textContent)).toEqual([
      "Points for a bout won: 4 → 3",
      "First spell (seconds): 600 → 720",
    ]);
    expect(within(items[0]!).getByText("Rules of version 1")).toBeTruthy();
  });

  it("shows a draft's rules as they resolve now and says they change with Edit edition", async () => {
    open({ shown: draftEdition, rules: draft });
    expect(await screen.findByRole("heading", { name: "Draft rules" })).toBeTruthy();
    expect(panel().getByText("A draft: these are the rules as they resolve now.")).toBeTruthy();
    expect(panel().getByText(/the rules change with Edit edition until the edition leaves draft/)).toBeTruthy();
    expect(panel().getByText("Points for a bout won: 3 → 4")).toBeTruthy();
    expect(panel().getByText("sha256:d4af7")).toBeTruthy();
    expect(panel().queryByRole("button", { name: "Amend rules" })).toBeNull();
    expect(panel().queryByText("Earlier versions")).toBeNull();
  });

  it.each([
    ["cancelled", editionDetail({ status: "CANCELLED" }), "The edition is cancelled: its rules stay as they are."],
    [
      "frozen in draft by a published structure",
      editionDetail({ status: "DRAFT", entryMode: "DIRECT" }),
      "Frozen as version 1 when the structure was published: they can be amended once the edition starts.",
    ],
  ])("says why a %s edition takes no amendment", async (_, shown, note) => {
    open({ shown, rules: { frozen: true, currentVersion: 1, draft: null, versions: [rulesV1] } });
    expect(await screen.findByText(note)).toBeTruthy();
    expect(panel().queryByRole("button", { name: "Amend rules" })).toBeNull();
  });

  it("amends with the changes listed as typed and a reason, from the version shown, then reads the rules again", async () => {
    let reads = 0;
    const third = { ...frozen, currentVersion: 3, versions: [rulesV2, rulesV1] };
    const requests = open({
      rules: () => {
        reads += 1;
        return { status: 200, body: reads === 1 ? frozen : third };
      },
      answers: {
        [`POST ${editionPath}/rules/amendments`]: {
          status: 200,
          body: { ...amended, rules: { ...amended.rules, currentVersion: 3 }, version: 6 },
        },
      },
    });
    await current();
    fireEvent.click(amendButton());
    expect(dialog().getByRole("heading", { name: "Amend rules: 2027" })).toBeTruthy();
    // Prefilled with version 2's values: the template's points, its own first spell.
    expect((dialog().getByLabelText("Points for a bout won") as HTMLInputElement).value).toBe("3");
    expect((dialog().getByLabelText("First spell (seconds)") as HTMLInputElement).value).toBe("720");
    expect(dialog().getByText("Nothing changed yet: change at least one rule.")).toBeTruthy();
    expect(dialog().getByRole("button", { name: "Save version 3" }).hasAttribute("disabled")).toBe(true);

    fireEvent.change(dialog().getByLabelText("Points for a bout won"), { target: { value: "4" } });
    const changes = dialog().getByRole("list", { name: "Changes in version 3" });
    expect(within(changes).getAllByRole("listitem").map((item) => item.textContent)).toEqual([
      "Points for a bout won: 3 → 4",
    ]);
    fireEvent.click(dialog().getByRole("button", { name: "Save version 3" }));
    expect(await dialog().findByText("Give a reason: it is kept with the version and in the audit trail.")).toBeTruthy();
    expect(requests.some((request) => request.method === "POST")).toBe(false);

    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Board decision, 2 February" } });
    fireEvent.click(dialog().getByRole("button", { name: "Save version 3" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    const post = requests.find((request) => request.method === "POST")!;
    expect(post.path).toBe(`${editionPath}/rules/amendments`);
    expect(post.headers.get("If-Match")).toBe('"5"');
    // Every rule that differs from the template: version 2's first spell is kept.
    expect(post.body).toEqual({
      overrides: { "contest.period_seconds.FIRST_SPELL": 720, "standings.points.win": 4 },
      reason: "Board decision, 2 February",
    });
    expect(screen.getByText("Rules amended: version 3 is in effect.")).toBeTruthy();
    await waitFor(() => expect(reads).toBe(2));
  });

  it("waits to amend again until the rules read has the version the edition is at", async () => {
    let reads = 0;
    // Every rules read lags behind the edition: still version 2 after the amendment made version 3.
    const requests = open({
      rules: () => {
        reads += 1;
        return { status: 200, body: frozen };
      },
      answers: {
        [`POST ${editionPath}/rules/amendments`]: {
          status: 200,
          body: { ...amended, rules: { ...amended.rules, currentVersion: 3 }, version: 6 },
        },
      },
    });
    await current();
    fireEvent.click(amendButton());
    fireEvent.change(dialog().getByLabelText("Points for a bout won"), { target: { value: "4" } });
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Board decision, 2 February" } });
    fireEvent.click(dialog().getByRole("button", { name: "Save version 3" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

    // The edition is at version 3 but the rules read still shows version 2: Amend waits, saying why.
    expect(requests.filter((request) => request.method === "POST")).toHaveLength(1);
    await waitFor(() => expect(reads).toBe(2));
    await waitFor(() => expect(amendButton().hasAttribute("disabled")).toBe(true));
    expect(amendButton().getAttribute("aria-describedby")).toBeTruthy();
    expect(panel().getByText("Reading the rules…")).toBeTruthy();
  });

  it("prefills a second amendment with the version the first one made", async () => {
    let reads = 0;
    const v3 = rulesVersion(
      3,
      { "contest.period_seconds.FIRST_SPELL": 720, "standings.points.win": 4 },
      "Board decision, 2 February",
      "2027-02-02T08:00:00Z",
    );
    const requests = open({
      rules: () => {
        reads += 1;
        const after = { ...frozen, currentVersion: 3, versions: [v3, rulesV2, rulesV1] };
        return { status: 200, body: reads === 1 ? frozen : after };
      },
      answers: {
        [`POST ${editionPath}/rules/amendments`]: () => {
          const posts = requests.filter((item) => item.method === "POST").length;
          return {
            status: 200,
            body: { ...amended, rules: { ...amended.rules, currentVersion: 2 + posts }, version: 5 + posts },
          };
        },
      },
    });
    await current();
    fireEvent.click(amendButton());
    fireEvent.change(dialog().getByLabelText("Points for a bout won"), { target: { value: "4" } });
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Board decision, 2 February" } });
    fireEvent.click(dialog().getByRole("button", { name: "Save version 3" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());

    await screen.findByRole("heading", { name: "Version 3 (current)" });
    await waitFor(() => expect(amendButton().hasAttribute("disabled")).toBe(false));
    fireEvent.click(amendButton());
    // Version 3's 4 points are the starting point: the second amendment keeps them.
    expect((dialog().getByLabelText("Points for a bout won") as HTMLInputElement).value).toBe("4");
    fireEvent.change(dialog().getByLabelText("First spell (seconds)"), { target: { value: "660" } });
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Board decision, 9 February" } });
    fireEvent.click(dialog().getByRole("button", { name: "Save version 4" }));
    await waitFor(() => expect(requests.filter((request) => request.method === "POST")).toHaveLength(2));
    const second = requests.filter((request) => request.method === "POST")[1]!;
    expect(second.headers.get("If-Match")).toBe('"6"');
    expect(second.body).toEqual({
      overrides: { "contest.period_seconds.FIRST_SPELL": 660, "standings.points.win": 4 },
      reason: "Board decision, 9 February",
    });
  });

  it("puts a refused rule's reason under it, and offers Reload after a conflict", async () => {
    let refusal: Answer = {
      status: 400,
      body: problem("VALIDATION_INVALID_REQUEST", 400, {
        errors: [{ field: "overrides.contest.period_seconds.FIRST_SPELL", code: "RULESET_PARAMETER_OUT_OF_RANGE" }],
      }),
    };
    const requests = open({ answers: { [`POST ${editionPath}/rules/amendments`]: () => refusal } });
    await current();
    fireEvent.click(amendButton());
    fireEvent.change(dialog().getByLabelText("First spell (seconds)"), { target: { value: "900" } });
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Longer first spell" } });
    fireEvent.click(dialog().getByRole("button", { name: "Save version 3" }));

    const field = dialog().getByLabelText("First spell (seconds)");
    await waitFor(() => expect(field.getAttribute("aria-invalid")).toBe("true"));
    expect(dialog().queryByRole("alert")).toBeNull();

    refusal = { status: 409, body: problem("EDITION_CONCURRENCY_CONFLICT", 409) };
    fireEvent.click(dialog().getByRole("button", { name: "Save version 3" }));
    expect(await dialog().findByText("This record changed since you opened it")).toBeTruthy();
    fireEvent.click(dialog().getByRole("button", { name: "Reload" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(requests.filter((request) => request.method === "GET" && request.path === editionPath).length).toBeGreaterThan(1);
  });

  it("disables Amend with the reason on a read-only tenant", async () => {
    open({ tenantWide: readOnlyCapabilities(viewer, ["edition.rules.amend"]) });
    await current();
    expect(amendButton().hasAttribute("disabled")).toBe(true);
    const note = document.getElementById(amendButton().getAttribute("aria-describedby")!);
    expect(note?.textContent).toMatch(/read-only/i);
  });

  it("gives a competition manager Amend at their competition", async () => {
    open({ tenantWide: tenantCapabilities(everyMember), atCompetition: manager, me: moses });
    await current();
    expect(amendButton().hasAttribute("disabled")).toBe(false);
  });
});

describe("what is being typed, when the page is read again behind it", () => {
  it("keeps the typed reason when a reconnect's read of the rules fails", async () => {
    let fail = false;
    open({ rules: () => (fail ? { status: 503, body: problem("PLATFORM_UNAVAILABLE", 503) } : { status: 200, body: frozen }), tenantWide: tenantCapabilities(manager) });
    await current();
    await waitFor(() => expect(amendButton().hasAttribute("disabled")).toBe(false));
    fireEvent.click(amendButton());
    fireEvent.change(dialog().getByLabelText(/^Reason/), { target: { value: "Agreed at the council of 12 March" } });
    fail = true;
    await reconnect();
    fail = false;
    await reconnect();
    expect(screen.queryByRole("dialog") ? (dialog().getByLabelText(/^Reason/) as HTMLTextAreaElement).value : "(dialog gone)").toBe(
      "Agreed at the council of 12 March",
    );
  });
});

describe("the Rules tab after a move", () => {
  it("shows the frozen rules after Open registration, with the Rules tab open", async () => {
    let shown: Edition = draftEdition;
    let rules: EditionRules = draft;
    const requests = open({
      shown,
      rules: () => ({ status: 200, body: rules }),
      tenantWide: tenantCapabilities([...manager, "edition.registration.open"]),
      answers: {
        [`GET ${editionPath}`]: () => ({ status: 200, body: shown }),
        [`POST ${editionPath}/registration/open`]: () => {
          shown = { ...draftEdition, status: "REGISTRATION_OPEN", version: 5, rules: { ...draftEdition.rules, currentVersion: 1 } };
          rules = { frozen: true, currentVersion: 1, draft: null, versions: [rulesV1] };
          return { status: 200, body: shown };
        },
      },
    });
    await screen.findByRole("heading", { name: "Draft rules" });
    fireEvent.click(await screen.findByRole("button", { name: "Open registration" }));
    fireEvent.click(dialog().getByRole("button", { name: "Open registration" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await screen.findByRole("heading", { name: "Version 1 (current)" })).toBeTruthy();
    expect(requests.filter((request) => request.path === `${editionPath}/rules`)).toHaveLength(2);
    expect(panel().queryByText("Reading the rules…")).toBeNull();
  });
});
