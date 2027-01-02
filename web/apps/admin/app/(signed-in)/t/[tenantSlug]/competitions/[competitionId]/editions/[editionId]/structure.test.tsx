// The edition's Structure tab (S09 D13, D21, T6e3): the drawn structure with its draw and rounds, the earlier draws;
// Run the draw at random, in an order given with Move up and Move down, or as a bracket's lines with byes; Override with
// a reason; a stale draw that can't be published; Publish naming the draw read (a draft's rules freeze); Reopen with a
// reason; too few entrants; who reads it and who acts; the checklist's link.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import {
  competitionAnswers,
  createdStatus,
  draw,
  drawnStructure,
  editionDetail,
  herons,
  kestrels,
  moses,
  nomads,
  notDrawn,
  series,
  swifts,
} from "@/test/competitions";
import { circuit, gauntlet } from "@/test/formats";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import TenantWorkspaceLayout from "../../../../layout";
import CompetitionLayout from "../../layout";
import type { Edition } from "../edition-data";
import type { Registration } from "../registration-data";
import type { Structure } from "../structure-data";
import EditionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", editionId: "", tab: "structure" }));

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
const viewer = [...everyMember, "competition.read", "edition.read", "registration.read", "stage.read"];
const stageActions = ["stage.draw.run", "stage.draw.override", "stage.publish", "stage.reopen"];
const manager = [...viewer, ...stageActions];

/** The 2027 season with registration closed, on a format that draws at random. */
const closedSeason = (format = circuit, parameters: Record<string, string> = {}, overrides: Partial<Edition> = {}) =>
  editionDetail({
    status: "REGISTRATION_CLOSED",
    rules: { ...editionDetail().rules, format: { code: format.code, version: format.version, parameters } },
    structure: { status: "DRAFT", stale: false },
    ...overrides,
  });

const editionPath = `/api/admin/v1/competitions/${series.id}/editions/${editionDetail().id}`;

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

function open(
  {
    shown = closedSeason(),
    competition = series,
    structure = drawnStructure(),
    registrations = [kestrels, nomads, herons, swifts],
    format = circuit,
    tenantWide = tenantCapabilities(manager),
    atCompetition = [],
    me,
    answers = {},
  }: {
    shown?: Edition;
    competition?: typeof series;
    structure?: Structure;
    registrations?: Registration[];
    format?: typeof circuit;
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
    [`GET /api/admin/v1/competitions/${series.id}`]: { status: 200, body: competition },
    [`GET /api/admin/v1/competitions/${series.id}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    [`GET ${editionPath}`]: { status: 200, body: shown },
    [`GET ${editionPath}/structure`]: { status: 200, body: structure },
    [`GET ${editionPath}/draws`]: {
      status: 200,
      body: {
        items: structure.draw
          ? [structure.draw, draw({ id: "0199a3f0-0000-7000-8000-000000000d00", current: false, seed: "42", drawnAt: "2027-01-29T16:00:00Z" })]
          : [],
      },
    },
    [`GET ${editionPath}/registrations`]: { status: 200, body: { items: registrations } },
    [`GET /api/admin/v1/formats/${format.code}`]: { status: 200, body: format },
    "GET /api/admin/v1/formats": { status: 200, body: { items: [circuit, gauntlet] } },
    "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [] } },
    [`POST ${editionPath}/structure/draw`]: { status: 200, body: drawnStructure() },
    [`POST ${editionPath}/structure/draw/override`]: {
      status: 200,
      body: drawnStructure({ draw: draw({ kind: "OVERRIDE", seeding: "MANUAL", seed: "0", reason: "Board decision, 30 January" }) }),
    },
    [`POST ${editionPath}/structure/publish`]: { status: 200, body: drawnStructure({ status: "PUBLISHED" }) },
    [`POST ${editionPath}/structure/reopen`]: { status: 200, body: drawnStructure() },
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
/** Another approved entrant. */
const extra = (suffix: string, name: string): Registration => ({
  ...nomads,
  id: `0199a3f0-0000-7000-8000-0000000009${suffix}`,
  team: { ...nomads.team, id: `0199a3f0-0000-7000-8000-0000000000${suffix}`, name },
});
const dialog = () => within(screen.getByRole("dialog"));
const posts = (requests: RecordedRequest[], suffix: string) =>
  requests.filter((request) => request.method === "POST" && request.path === `${editionPath}/structure${suffix}`);
const lines = () =>
  within(dialog().getByRole("list", { name: /order/i }))
    .getAllByRole("listitem")
    .map((item) => item.textContent);

afterEach(() => {
  navigation.tab = "structure";
  cleanup();
  vi.unstubAllGlobals();
});

describe("The edition's Structure tab", () => {
  it("shows the draw, its rounds and pairings, and the earlier draws", async () => {
    open();
    expect(await screen.findByRole("heading", { name: "Drawn, not published" })).toBeTruthy();
    expect(panel().getAllByText("At random, with a seed that is kept")).toHaveLength(2);
    expect(panel().getByText("18446744073709551557")).toBeTruthy();
    expect(panel().getAllByText("Circuit table (version 2)")).toHaveLength(2);
    const rounds = within(panel().getByRole("list", { name: "Rounds of Table" })).getAllByRole("heading", { level: 4 });
    expect(rounds.map((round) => round.textContent)).toEqual(["Round 1", "Round 2", "Round 3"]);
    const first = panel().getByRole("list", { name: "Pairings of Round 1" });
    expect(within(first).getAllByRole("listitem").map((item) => item.textContent)).toEqual([
      "Kisaasi Kestrels FC v Nakawa Nomads FC",
      "Bweyogerere Herons FC: a bye",
    ]);
    const earlier = await panel().findByRole("list", { name: "Earlier draws" });
    expect(within(earlier).getByText("42")).toBeTruthy();
    expect(panel().getByRole("button", { name: "Run the draw again" })).toBeTruthy();
    expect(panel().getByRole("button", { name: "Override the draw" })).toBeTruthy();
    expect(panel().getByRole("button", { name: "Publish" })).toBeTruthy();
  });

  it("names an entrant removed after the draw", async () => {
    const withdrawn = { ...nomads, status: "WITHDRAWN" as const };
    const structure = drawnStructure({ status: "PUBLISHED" });
    structure.stages[0]!.rounds[0]!.pairings[0]!.away.entrant!.status = withdrawn.status;
    open({ structure, shown: closedSeason(circuit, {}, { structure: { status: "PUBLISHED", stale: false } }) });
    const first = await screen.findByRole("list", { name: "Pairings of Round 1" });
    expect(within(first).getAllByRole("listitem")[0]!.textContent).toBe("Kisaasi Kestrels FC v Nakawa Nomads FC (withdrawn)");
  });

  it("runs a draw at random, then focuses the structure and says so", async () => {
    const requests = open({ structure: notDrawn, shown: closedSeason(circuit, {}, { structure: { status: "NONE", stale: false } }) });
    expect(await screen.findByRole("heading", { name: "Not drawn" })).toBeTruthy();
    expect(panel().getByText(/takes the approved entrants at random, with a seed that is kept/)).toBeTruthy();
    expect(panel().queryByRole("button", { name: "Publish" })).toBeNull();
    fireEvent.click(panel().getByRole("button", { name: "Run the draw" }));
    expect(dialog().getByText(/drawn at random; the seed is kept/)).toBeTruthy();
    fireEvent.click(dialog().getByRole("button", { name: "Run the draw" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(posts(requests, "/draw")[0]!.body).toEqual({ order: null });
    expect(screen.getByText("The draw ran: its rounds are below.")).toBeTruthy();
    await screen.findByRole("heading", { name: "Drawn, not published" });
  });

  it("runs a manual draw in the order given with Move up and Move down", async () => {
    const requests = open({ shown: closedSeason(circuit, { seeding: "MANUAL" }) });
    fireEvent.click(await screen.findByRole("button", { name: "Run the draw again" }));
    expect(screen.queryByRole("button", { name: "Override the draw" })).toBeNull();
    expect(lines()).toEqual(["1.Kisaasi Kestrels FC", "2.Nakawa Nomads FC", "3.Bweyogerere Herons FC"]);
    expect(dialog().getByRole("button", { name: "Move Kisaasi Kestrels FC up" }).hasAttribute("disabled")).toBe(true);
    fireEvent.click(dialog().getByRole("button", { name: "Move Bweyogerere Herons FC up" }));
    expect(screen.getByText("Bweyogerere Herons FC moved to 2 of 3.")).toBeTruthy();
    fireEvent.click(dialog().getByRole("button", { name: "Move Bweyogerere Herons FC up" }));
    expect(lines()).toEqual(["1.Bweyogerere Herons FC", "2.Kisaasi Kestrels FC", "3.Nakawa Nomads FC"]);
    // At the top, its Move up is disabled: the focus goes to its Move down.
    await waitFor(() =>
      expect(document.activeElement).toBe(dialog().getByRole("button", { name: "Move Bweyogerere Herons FC down" })),
    );
    fireEvent.click(dialog().getByRole("button", { name: "Run the draw" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(posts(requests, "/draw")[0]!.body).toEqual({ order: [herons.id, kestrels.id, nomads.id] });
  });

  it("gives a bracket's manual order its byes beside the top seeds, and puts a refused order under it", async () => {
    const requests = open({
      format: gauntlet,
      shown: closedSeason(gauntlet, { seeding: "MANUAL" }),
      answers: {
        [`POST ${editionPath}/structure/draw`]: {
          status: 422,
          body: problem("FORMAT_ENTRANTS_INVALID", 422, {
            detail: "Kisaasi Kestrels FC can't take a bye in these lines.",
            errors: [{ field: "order", code: "FORMAT_ENTRANTS_INVALID" }],
          }),
        },
      },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Run the draw again" }));
    expect(dialog().getByText(/The bracket has 4 lines: 3 entrants and 1 bye\. Lines 1 and 2, 3 and 4/)).toBeTruthy();
    expect(lines()).toEqual(["1.Kisaasi Kestrels FC", "2.Bye", "3.Nakawa Nomads FC", "4.Bweyogerere Herons FC"]);
    fireEvent.click(dialog().getByRole("button", { name: "Move Bye down (line 2)" }));
    fireEvent.click(dialog().getByRole("button", { name: "Run the draw" }));
    await waitFor(() => expect(posts(requests, "/draw")).toHaveLength(1));
    expect(posts(requests, "/draw")[0]!.body).toEqual({ order: [kestrels.id, nomads.id, null, herons.id] });
    expect(await dialog().findByText("Kisaasi Kestrels FC can't take a bye in these lines.")).toBeTruthy();
    expect(dialog().getByRole("group", { name: "Order" }).getAttribute("aria-describedby")).toContain("draw-order-error");
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("refuses a bracket pair of two byes before sending", async () => {
    const requests = open({
      format: gauntlet,
      shown: closedSeason(gauntlet, { seeding: "MANUAL" }),
      registrations: [kestrels, nomads, herons, extra("a7", "Kawempe Kites FC"), extra("a8", "Ntinda Swifts FC")],
    });
    fireEvent.click(await screen.findByRole("button", { name: "Run the draw again" }));
    // Five entrants on eight lines: the byes face seeds 1, 2 and 3.
    expect(lines()).toEqual([
      "1.Kisaasi Kestrels FC",
      "2.Bye",
      "3.Kawempe Kites FC",
      "4.Ntinda Swifts FC",
      "5.Nakawa Nomads FC",
      "6.Bye",
      "7.Bweyogerere Herons FC",
      "8.Bye",
    ]);
    fireEvent.click(dialog().getByRole("button", { name: "Move Bye down (line 6)" }));
    fireEvent.click(dialog().getByRole("button", { name: "Run the draw" }));
    expect(await dialog().findByText("Lines 7 and 8 are both byes: move an entrant between them.")).toBeTruthy();
    expect(posts(requests, "/draw")).toHaveLength(0);
  });

  it("runs a seeded draw in seeding order", async () => {
    const requests = open({ format: gauntlet, shown: closedSeason(gauntlet) });
    fireEvent.click(await screen.findByRole("button", { name: "Run the draw again" }));
    expect(dialog().getByText(/^Put the entrants in seeding order, first seed first\./)).toBeTruthy();
    expect(dialog().getByRole("group", { name: "Seeding order" })).toBeTruthy();
    // Seeding takes no byes: the server places them.
    expect(lines()).toEqual(["1.Kisaasi Kestrels FC", "2.Nakawa Nomads FC", "3.Bweyogerere Herons FC"]);
    fireEvent.click(dialog().getByRole("button", { name: "Run the draw" }));
    await waitFor(() => expect(posts(requests, "/draw")).toHaveLength(1));
    expect(posts(requests, "/draw")[0]!.body).toEqual({ order: [kestrels.id, nomads.id, herons.id] });
  });

  it("overrides a bracket's seeding with its lines, byes included", async () => {
    open({ format: gauntlet, shown: closedSeason(gauntlet) });
    fireEvent.click(await screen.findByRole("button", { name: "Override the draw" }));
    expect(lines()).toEqual(["1.Kisaasi Kestrels FC", "2.Bye", "3.Nakawa Nomads FC", "4.Bweyogerere Herons FC"]);
  });

  it("runs a format without a draw setting in registration order", async () => {
    const plain = { ...circuit, code: "PLAIN_TABLE", parameters: {} };
    const requests = open({
      format: plain,
      structure: notDrawn,
      shown: closedSeason(plain, {}, { structure: { status: "NONE", stale: false } }),
    });
    expect(await screen.findByText(/takes the approved entrants in the order they were registered/)).toBeTruthy();
    expect(panel().queryByRole("button", { name: "Override the draw" })).toBeNull();
    fireEvent.click(panel().getByRole("button", { name: "Run the draw" }));
    expect(dialog().getByText(/drawn in the order they were registered/)).toBeTruthy();
    fireEvent.click(dialog().getByRole("button", { name: "Run the draw" }));
    await waitFor(() => expect(posts(requests, "/draw")).toHaveLength(1));
    expect(posts(requests, "/draw")[0]!.body).toEqual({ order: null });
  });

  it("names each draw's own format", async () => {
    open({
      shown: closedSeason(circuit, {}, { structure: { status: "DRAFT", stale: true } }),
      structure: drawnStructure({
        stale: true,
        staleReasons: ["RULES_CHANGED"],
        draw: draw({ formatCode: "GAUNTLET_BRACKET", formatVersion: 1 }),
      }),
    });
    expect(await screen.findByText("Gauntlet bracket (version 1)")).toBeTruthy();
    expect(panel().getByText("Circuit table (version 2)")).toBeTruthy();
  });

  it("overrides a random draw with a manual order and a reason", async () => {
    const requests = open();
    fireEvent.click(await screen.findByRole("button", { name: "Override the draw" }));
    expect(dialog().getByRole("heading", { name: "Override the draw: 2027" })).toBeTruthy();
    fireEvent.click(dialog().getByRole("button", { name: "Move Nakawa Nomads FC up" }));
    fireEvent.click(dialog().getByRole("button", { name: "Draw in this order" }));
    expect(await dialog().findByText("Give a reason: it is kept with the draw and in the audit trail.")).toBeTruthy();
    expect(posts(requests, "/draw/override")).toHaveLength(0);
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Board decision, 30 January" } });
    fireEvent.click(dialog().getByRole("button", { name: "Draw in this order" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(posts(requests, "/draw/override")[0]!.body).toEqual({
      order: [nomads.id, kestrels.id, herons.id],
      reason: "Board decision, 30 January",
    });
    expect(await screen.findByText("A manual order, overriding the format's draw")).toBeTruthy();
    expect(screen.getByText("Board decision, 30 January")).toBeTruthy();
  });

  it("says why a stale draw can't be published", async () => {
    open({
      shown: closedSeason(circuit, {}, { structure: { status: "DRAFT", stale: true } }),
      structure: drawnStructure({ stale: true, staleReasons: ["ENTRANTS_CHANGED", "RULES_CHANGED"] }),
    });
    expect(await screen.findByText("The draw no longer matches the edition")).toBeTruthy();
    expect(panel().getByText("The approved entrants changed since the draw.")).toBeTruthy();
    expect(panel().getByText("The rules' format or its settings changed since the draw.")).toBeTruthy();
    const publish = panel().getByRole("button", { name: "Publish" });
    expect(publish.hasAttribute("disabled")).toBe(true);
    const note = document.getElementById(publish.getAttribute("aria-describedby")!)!;
    expect(note.textContent).toContain("Run the draw again first");
    expect(panel().getByRole("button", { name: "Run the draw again" }).hasAttribute("disabled")).toBe(false);
  });

  it("publishes the draw read, saying a draft's rules freeze", async () => {
    const requests = open({
      shown: closedSeason(circuit, {}, {
        status: "DRAFT",
        entryMode: "DIRECT",
        rules: { ...closedSeason().rules, currentVersion: null },
      }),
    });
    fireEvent.click(await screen.findByRole("button", { name: "Publish" }));
    expect(dialog().getByText(/The draft's rules freeze as version 1/)).toBeTruthy();
    fireEvent.click(dialog().getByRole("button", { name: "Publish" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(posts(requests, "/publish")[0]!.body).toEqual({ drawId: draw().id });
    expect(await screen.findByRole("heading", { name: "Published" })).toBeTruthy();
    expect(panel().getByRole("button", { name: "Reopen" })).toBeTruthy();
  });

  it("publishes the draw it opened on, not one read behind it", async () => {
    let structure = drawnStructure();
    const requests = open({ answers: { [`GET ${editionPath}/structure`]: () => ({ status: 200, body: structure }) } });
    fireEvent.click(await screen.findByRole("button", { name: "Publish" }));
    structure = drawnStructure({ draw: draw({ id: "0199a3f0-0000-7000-8000-000000000d77", seed: "7" }) });
    await reconnect();
    fireEvent.click(dialog().getByRole("button", { name: "Publish" }));
    await waitFor(() => expect(posts(requests, "/publish")).toHaveLength(1));
    expect(posts(requests, "/publish")[0]!.body).toEqual({ drawId: draw().id });
  });

  it("reads the structure again when another draw replaced the one shown", async () => {
    let reads = 0;
    open({
      answers: {
        [`GET ${editionPath}/structure`]: () => {
          reads += 1;
          return { status: 200, body: drawnStructure() };
        },
        [`POST ${editionPath}/structure/publish`]: { status: 409, body: problem("STAGE_DRAW_NOT_CURRENT", 409) },
      },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Publish" }));
    fireEvent.click(dialog().getByRole("button", { name: "Publish" }));
    expect(await dialog().findByText("Close this and read the structure again.")).toBeTruthy();
    expect(dialog().getByRole("button", { name: "Publish" }).hasAttribute("disabled")).toBe(true);
    await waitFor(() => expect(reads).toBe(2));
  });

  it("reads the structure again when publish finds the draw stale", async () => {
    let reads = 0;
    open({
      answers: {
        [`GET ${editionPath}/structure`]: () => {
          reads += 1;
          return { status: 200, body: drawnStructure() };
        },
        [`POST ${editionPath}/structure/publish`]: {
          status: 409,
          body: problem("STAGE_DRAW_STALE", 409, { staleReasons: ["ENTRANTS_CHANGED"] }),
        },
      },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Publish" }));
    fireEvent.click(dialog().getByRole("button", { name: "Publish" }));
    expect(await dialog().findByText("Close this and read the structure again.")).toBeTruthy();
    await waitFor(() => expect(reads).toBe(2));
  });

  it("reopens a published structure with a reason", async () => {
    const requests = open({
      shown: closedSeason(circuit, {}, { structure: { status: "PUBLISHED", stale: false } }),
      structure: drawnStructure({ status: "PUBLISHED" }),
    });
    expect(await screen.findByRole("heading", { name: "Published" })).toBeTruthy();
    expect(panel().queryByRole("button", { name: /Run the draw/ })).toBeNull();
    fireEvent.click(panel().getByRole("button", { name: "Reopen" }));
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Nakawa Nomads FC withdrew before the start" } });
    fireEvent.click(dialog().getByRole("button", { name: "Reopen" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(posts(requests, "/reopen")[0]!.body).toEqual({ reason: "Nakawa Nomads FC withdrew before the start" });
    expect(await screen.findByRole("heading", { name: "Drawn, not published" })).toBeTruthy();
  });

  it.each([true, false])("says why it can't be reopened, linking to the fixtures for who reads them: %s", async (reads) => {
    open({
      shown: closedSeason(circuit, {}, { structure: { status: "PUBLISHED", stale: false } }),
      structure: drawnStructure({ status: "PUBLISHED" }),
      tenantWide: tenantCapabilities(reads ? [...manager, "fixture.read"] : manager),
      answers: { [`POST ${editionPath}/structure/reopen`]: { status: 409, body: problem("STAGE_STRUCTURE_IN_USE", 409) } },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Reopen" }));
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Nakawa Nomads FC withdrew before the start" } });
    fireEvent.click(dialog().getByRole("button", { name: "Reopen" }));
    expect((await dialog().findByRole("alert")).textContent).toContain("published fixtures: cancel them before reopening it");
    const link = dialog().queryByRole("link", { name: "Go to fixtures" });
    if (!reads) {
      expect(link).toBeNull();
      return;
    }
    expect(new URL(link!.getAttribute("href")!, "http://localhost").searchParams.get("tab")).toBe("fixtures");
    fireEvent.click(link!);
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("holds the draw while the edition has fewer entrants than the format takes", async () => {
    open({ structure: notDrawn, registrations: [kestrels, nomads, swifts] });
    const run = await screen.findByRole("button", { name: "Run the draw" });
    expect(run.hasAttribute("disabled")).toBe(true);
    expect(document.getElementById(run.getAttribute("aria-describedby")!)!.textContent).toContain(
      "The format takes 3 to 24 approved entrants; there are 2.",
    );
  });
});

describe("Who reads and changes the structure", () => {
  it("shows the structure without its buttons to a reader, and no tab without stage.read", async () => {
    open({ tenantWide: tenantCapabilities(viewer) });
    expect(await screen.findByRole("heading", { name: "Drawn, not published" })).toBeTruthy();
    expect(panel().queryByRole("button")).toBeNull();
    cleanup();

    navigation.tab = "";
    open({ tenantWide: tenantCapabilities(viewer.filter((action) => action !== "stage.read")) });
    await screen.findByRole("heading", { level: 1, name: "2027" });
    expect(screen.queryByRole("tab", { name: "Structure" })).toBeNull();
  });

  it("disables the buttons with the reason on a read-only tenant", async () => {
    open({ tenantWide: readOnlyCapabilities(viewer, stageActions) });
    const run = await screen.findByRole("button", { name: "Run the draw again" });
    expect(run.hasAttribute("disabled")).toBe(true);
    expect(panel().getByRole("button", { name: "Publish" }).hasAttribute("disabled")).toBe(true);
    expect(panel().getByText(/read-only/i)).toBeTruthy();
  });

  it("says a cancelled edition's structure stays as it is", async () => {
    open({ shown: closedSeason(circuit, {}, { status: "CANCELLED" }) });
    expect(await screen.findByText("The edition is cancelled: its structure stays as it is.")).toBeTruthy();
    expect(panel().getByRole("button", { name: "Publish" }).hasAttribute("disabled")).toBe(true);
  });

  it("says an archived competition's editions don't change", async () => {
    open({ competition: { ...series, status: "ARCHIVED" } });
    expect(await screen.findByText(/is archived: unarchive it before changing its editions/)).toBeTruthy();
    expect(panel().getByRole("button", { name: "Run the draw again" }).hasAttribute("disabled")).toBe(true);
  });

  it("points each disabled button to its own reasons", async () => {
    open({
      tenantWide: readOnlyCapabilities([...viewer, "stage.draw.run", "stage.draw.override"], ["stage.publish"]),
      shown: closedSeason(circuit, {}, { structure: { status: "DRAFT", stale: true } }),
      structure: drawnStructure({ stale: true, staleReasons: ["ENTRANTS_CHANGED"] }),
    });
    const publish = await screen.findByRole("button", { name: "Publish" });
    const reasons = publish
      .getAttribute("aria-describedby")!
      .split(" ")
      .map((id) => document.getElementById(id)!.textContent);
    expect(reasons.some((text) => /read-only/i.test(text ?? ""))).toBe(true);
    expect(reasons.some((text) => text?.includes("Run the draw again first"))).toBe(true);
    expect(panel().getByRole("button", { name: "Run the draw again" }).hasAttribute("disabled")).toBe(false);
  });

  it("gives a competition manager the buttons at their competition", async () => {
    open({ tenantWide: tenantCapabilities(everyMember), atCompetition: manager, me: moses });
    expect((await screen.findByRole("button", { name: "Publish" })).hasAttribute("disabled")).toBe(false);
  });

  it("links the checklist's draw step to the tab", async () => {
    navigation.tab = "";
    open();
    await screen.findByRole("heading", { level: 1, name: "2027" });
    const steps = within(screen.getByRole("list", { name: "Next actions" })).getAllByRole("listitem");
    expect(within(steps[3]!).getByRole("link", { name: "Go to structure" }).getAttribute("href")).toBe(
      `/t/kmsa/competitions/${series.id}/editions/${editionDetail().id}?tab=structure`,
    );
  });
});

describe("what is being typed, when the page is read again behind it", () => {
  it("keeps a typed override reason when a reconnect's structure read fails", async () => {
    let fail = false;
    open({
      answers: {
        [`GET ${editionPath}/structure`]: () =>
          fail ? { status: 503, body: problem("PLATFORM_UNAVAILABLE", 503) } : { status: 200, body: drawnStructure() },
      },
    });
    const button = await screen.findByRole("button", { name: "Override the draw" });
    await waitFor(() => expect(button.hasAttribute("disabled")).toBe(false));
    fireEvent.click(button);
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Board decision, 30 January" } });
    fail = true;
    await reconnect();
    fail = false;
    await reconnect();
    expect((screen.queryByLabelText("Reason") as HTMLTextAreaElement | null)?.value).toBe("Board decision, 30 January");
  });
});

describe("an order refused because the entrants changed", () => {
  it("reads the entrants again when a draw's order is refused", async () => {
    let registrations = [kestrels, nomads, herons];
    const requests = open({
      answers: {
        [`GET ${editionPath}/registrations`]: () => ({ status: 200, body: { items: registrations } }),
        [`POST ${editionPath}/structure/draw/override`]: {
          status: 400,
          body: problem("VALIDATION_FAILED", 400, {
            errors: [{ field: "order", code: "VALIDATION_INVALID", message: "Give each approved entrant once." }],
          }),
        },
      },
    });
    await screen.findByRole("heading", { name: "Drawn, not published" });
    const button = await screen.findByRole("button", { name: "Override the draw" });
    await waitFor(() => expect(button.hasAttribute("disabled")).toBe(false));
    fireEvent.click(button);
    fireEvent.change(dialog().getByLabelText("Reason"), { target: { value: "Board decision" } });
    registrations = [kestrels, nomads, herons, extra("d1", "Kyebando Ravens FC")];
    const before = requests.filter((request) => request.path === `${editionPath}/registrations`).length;
    fireEvent.click(dialog().getByRole("button", { name: "Draw in this order" }));
    await waitFor(() => expect(posts(requests, "/draw/override")).toHaveLength(1));
    expect(await dialog().findByText(/close this and open it again/)).toBeTruthy();
    // Close and open again: the order must now have the new entrant.
    fireEvent.click(dialog().getByRole("button", { name: "Cancel" }));
    await waitFor(() =>
      expect(requests.filter((request) => request.path === `${editionPath}/registrations`)).toHaveLength(before + 1),
    );
    await new Promise((resolve) => setTimeout(resolve, 0));
    fireEvent.click(await screen.findByRole("button", { name: "Override the draw" }));
    const after = requests.filter((request) => request.path === `${editionPath}/registrations`).length;
    expect({ newReads: after - before, lines: lines().length }).toEqual({ newReads: 1, lines: 4 });
  });
});
