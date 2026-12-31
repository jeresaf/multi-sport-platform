// Edit edition (S09 T6e2, D5, D6, D21): the wizard with the edition's answers. A draft changes everything (no Sport
// step), its rules pinned to the versions previewed, a later template version said on Review; frozen rules leave Basics,
// Entry (how teams enter fixed) and Review, the rules sent as the edition has them and named with a link to the Rules
// tab; Save changes from the version opened on (`If-Match`); a refusal under its field; a conflict reads the edition
// again; a cancelled edition, a read-only tenant and a viewer; the header's Edit edition.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { competitionAnswers, createdStatus, editionDetail, moses, series } from "@/test/competitions";
import { ladder, showdown } from "@/test/formats";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import { ringball } from "@/test/sport-definitions";
import TenantWorkspaceLayout from "../../../../../layout";
import CompetitionLayout from "../../../layout";
import type { Edition } from "../../edition-data";
import EditionPage from "../page";
import EditEditionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", editionId: "", push: vi.fn() }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId, editionId: navigation.editionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}/editions/${navigation.editionId}/edit`,
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: navigation.push }),
}));

const everyMember = [
  "tenant.capabilities.read",
  "tenant.settings.read",
  "sport.read",
  "tenant.sport.read",
  "format.read",
  "ruleset.read",
];
const viewer = [...everyMember, "competition.read", "edition.read", "organisation.read"];
const manager = [...viewer, "edition.update"];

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

/** The resolver's answer at the latest versions: the template's values, the format with its defaults and the changes. */
function snapshot(request: RecordedRequest): Answer {
  const body = request.body as { format: { parameters: Record<string, unknown> } };
  return {
    status: 200,
    body: {
      sport: { variant: "RINGBALL_SEVENS", version: 2, hash: "sha256:5e5e" },
      format: {
        code: "LADDER_CLIMB",
        version: 3,
        parameters: { challenges: 2, open_ladder: false, starting_order: "BY_ENTRY_TIME", ...body.format.parameters },
      },
      template: { code: "RING_LEAGUE", version: 2 },
      values: ringLeague.values,
      hash: "sha256:9a8b7c6d5e4f30211f2e3d4c5b6a79881f2e3d4c5b6a79881f2e3d4c5b6a7988",
    },
  };
}

/** The 2027 season as a draft: its rules not frozen yet, registration days set. */
const draft = editionDetail({ status: "DRAFT", rules: { ...editionDetail().rules, currentVersion: null } });
/** The 2027 season with registration open: rules frozen as version 1. */
const open2027 = editionDetail();
const editionPath = `/api/admin/v1/competitions/${series.id}/editions/${draft.id}`;

function open(
  {
    shown = draft,
    tenantWide = tenantCapabilities(manager),
    atCompetition = [],
    me,
    answers = {},
    page = <EditEditionPage />,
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
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    "POST /api/admin/v1/ruleset-templates/RING_LEAGUE/preview": snapshot,
    [`PUT ${editionPath}`]: (request: RecordedRequest) => ({
      status: 200,
      body: { ...shown, ...(request.body as object), rules: shown.rules, version: shown.version + 1 },
    }),
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>{page}</CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
const next = () => fireEvent.click(screen.getByRole("button", { name: "Next" }));
const stepHeading = (name: string) => screen.findByRole("heading", { level: 2, name });
const steps = () =>
  within(screen.getByRole("navigation", { name: "Steps" }))
    .getAllByRole("listitem")
    .map((item) => item.textContent);
const put = (requests: RecordedRequest[]) => requests.find((request) => request.method === "PUT");

beforeEach(() => navigation.push.mockReset());

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("Edit edition of a draft", () => {
  it("starts with the edition's answers and offers every step but Sport", async () => {
    open();
    expect(await screen.findByRole("heading", { level: 1, name: "Edit edition" })).toBeTruthy();
    await stepHeading("Basics");
    expect(steps()).toEqual(["1. Basics", "2. Format", "3. Rules", "4. Entry", "5. Review"]);
    expect(screen.getByText(/holds this edition/)).toBeTruthy();
    expect((screen.getByLabelText("Label") as HTMLInputElement).value).toBe("2027");
    expect((screen.getByLabelText("First day") as HTMLInputElement).value).toBe("2027-02-06");
    expect((screen.getByLabelText("Last day") as HTMLInputElement).value).toBe("2027-11-27");
  });

  it("saves everything, the rules pinned to the versions previewed, from the version opened on", async () => {
    const requests = open();
    await stepHeading("Basics");
    type("Label", "2027 Season A");
    next();
    await stepHeading("Format");
    expect((screen.getByLabelText("Format") as HTMLSelectElement).value).toBe("LADDER_CLIMB");
    next();
    await stepHeading("Rules");
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");
    // The edition's change is kept: 4 points for a win.
    expect((screen.getByLabelText("Points for a bout won") as HTMLInputElement).value).toBe("4");
    next();
    await stepHeading("Entry");
    // A draft whose rules aren't frozen can still change how teams enter.
    expect(screen.getByLabelText("Direct entry").hasAttribute("disabled")).toBe(false);
    fireEvent.click(screen.getByLabelText("Direct entry"));
    next();
    await stepHeading("Review");
    expect(screen.queryByRole("heading", { name: "Sport" })).toBeNull();
    expect(screen.queryByText(/saving moves the edition/)).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));

    await waitFor(() => expect(navigation.push).toHaveBeenCalled());
    const sent = put(requests)!;
    expect(sent.headers.get("If-Match")).toBe('"4"');
    expect(sent.body).toEqual({
      label: "2027 Season A",
      startDate: "2027-02-06",
      endDate: "2027-11-27",
      entryMode: "DIRECT",
      registrationOpensOn: null,
      registrationClosesOn: null,
      rules: {
        template: { code: "RING_LEAGUE", version: 2 },
        format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3 } },
        overrides: { "standings.points.win": 4 },
      },
    });
    expect(navigation.push).toHaveBeenCalledWith(`/t/kmsa/competitions/${series.id}/editions/${draft.id}`);
  });

  it("says on Review when saving moves the draft to a later template version", async () => {
    open({ shown: { ...draft, rules: { ...draft.rules, template: { code: "RING_LEAGUE", version: 1 } } } });
    await stepHeading("Basics");
    next();
    await stepHeading("Format");
    next();
    await stepHeading("Rules");
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");
    next();
    await stepHeading("Entry");
    next();
    await stepHeading("Review");
    expect(
      screen.getByText("Rules: saving moves the edition from Ring league version 1 to version 2, the latest published."),
    ).toBeTruthy();
  });

  it("puts a refusal under its field on the step that shows it", async () => {
    open({
      answers: {
        [`PUT ${editionPath}`]: {
          status: 409,
          body: problem("EDITION_LABEL_TAKEN", 409, { errors: [{ field: "label", code: "EDITION_LABEL_TAKEN" }] }),
        },
      },
    });
    await stepHeading("Basics");
    for (const step of ["Format", "Rules", "Entry", "Review"]) {
      if (step === "Entry") await screen.findByText("The rules this edition will start with: Ring league, version 2.");
      next();
      await stepHeading(step);
    }
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await stepHeading("Basics");
    const label = screen.getByLabelText("Label");
    await waitFor(() => expect(label.getAttribute("aria-invalid")).toBe("true"));
    expect(navigation.push).not.toHaveBeenCalled();
  });
});

describe("Edit edition with frozen rules", () => {
  it("offers Basics, Entry and Review, fixes how teams enter and sends the rules as frozen, without a preview", async () => {
    const requests = open({ shown: open2027 });
    await stepHeading("Basics");
    expect(screen.getByText(/The rules are frozen as version 1: amend them on the Rules tab/)).toBeTruthy();
    expect(steps()).toEqual(["1. Basics", "2. Entry", "3. Review"]);
    type("Last day", "2027-12-04");
    next();
    await stepHeading("Entry");
    const registration = screen.getByLabelText("Registration");
    expect(registration.hasAttribute("disabled")).toBe(true);
    expect(registration.getAttribute("aria-describedby")).toContain("entry-mode-fixed");
    expect(screen.getByText(/Fixed: how teams enter changes only while the edition is a draft/)).toBeTruthy();
    type("Registration closes (optional)", "2027-02-01");
    next();
    await stepHeading("Review");
    const rules = screen.getByRole("heading", { name: "Rules" }).closest("section")!;
    expect(within(rules).getByRole("link", { name: "edition's Rules tab" }).getAttribute("href")).toBe(
      `/t/kmsa/competitions/${series.id}/editions/${open2027.id}?tab=rules`,
    );
    expect(within(rules).queryByRole("button", { name: /Change/ })).toBeNull();
    expect(screen.getByText("Save changes replaces the edition's details; its rules stay as frozen.")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));

    await waitFor(() => expect(navigation.push).toHaveBeenCalled());
    expect(put(requests)!.body).toEqual({
      label: "2027",
      startDate: "2027-02-06",
      endDate: "2027-12-04",
      entryMode: "REGISTRATION",
      registrationOpensOn: "2027-01-04",
      registrationClosesOn: "2027-02-01",
      rules: {
        template: { code: "RING_LEAGUE", version: 2 },
        format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3 } },
        overrides: { "standings.points.win": 4 },
      },
    });
    expect(requests.some((request) => request.path.endsWith("/preview"))).toBe(false);
  });

  it("treats a direct-entry draft frozen by its published structure as frozen: no Format or Rules, mode fixed", async () => {
    const frozenDraft = editionDetail({
      status: "DRAFT",
      entryMode: "DIRECT",
      registrationOpensOn: null,
      registrationClosesOn: null,
    });
    const requests = open({ shown: frozenDraft });
    await stepHeading("Basics");
    expect(screen.getByText(/they can be amended once the edition starts/)).toBeTruthy();
    expect(screen.getByText(/^Its label, and days\./)).toBeTruthy();
    expect(steps()).toEqual(["1. Basics", "2. Entry", "3. Review"]);
    next();
    await stepHeading("Entry");
    expect(screen.getByLabelText("Registration").hasAttribute("disabled")).toBe(true);
    next();
    await stepHeading("Review");
    expect(screen.getByText(/they change only by an amendment, once the edition starts/)).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(navigation.push).toHaveBeenCalled());
    expect(put(requests)!.body).toMatchObject({
      entryMode: "DIRECT",
      registrationOpensOn: null,
      registrationClosesOn: null,
      rules: {
        template: { code: "RING_LEAGUE", version: 2 },
        format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3 } },
        overrides: { "standings.points.win": 4 },
      },
    });
  });

  it("sends the current version's rules after an amendment, not version 1's", async () => {
    const amended = editionDetail({
      rules: {
        ...open2027.rules,
        currentVersion: 2,
        overrides: { "contest.period_seconds.FIRST_SPELL": 720 },
      },
    });
    const requests = open({ shown: amended });
    await stepHeading("Basics");
    next();
    await stepHeading("Entry");
    next();
    await stepHeading("Review");
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(navigation.push).toHaveBeenCalled());
    expect((put(requests)!.body as { rules: unknown }).rules).toEqual({
      template: { code: "RING_LEAGUE", version: 2 },
      format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3 } },
      overrides: { "contest.period_seconds.FIRST_SPELL": 720 },
    });
  });

  it("reads the edition again after a conflict and starts over from it", async () => {
    let reads = 0;
    const requests = open({
      shown: open2027,
      answers: {
        [`GET ${editionPath}`]: () => {
          reads += 1;
          return { status: 200, body: reads === 1 ? open2027 : { ...open2027, label: "2027 Season", version: 5 } };
        },
        [`PUT ${editionPath}`]: { status: 409, body: problem("EDITION_CONCURRENCY_CONFLICT", 409) },
      },
    });
    await stepHeading("Basics");
    next();
    await stepHeading("Entry");
    next();
    await stepHeading("Review");
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("This record changed since you opened it")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Reload" }));

    await stepHeading("Basics");
    await waitFor(() => expect((screen.getByLabelText("Label") as HTMLInputElement).value).toBe("2027 Season"));
    next();
    await stepHeading("Entry");
    next();
    await stepHeading("Review");
    fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(requests.filter((request) => request.method === "PUT")).toHaveLength(2));
    expect(requests.filter((request) => request.method === "PUT")[1]!.headers.get("If-Match")).toBe('"5"');
  });
});

describe("Who edits an edition", () => {
  it("says a cancelled edition doesn't change", async () => {
    open({ shown: editionDetail({ status: "CANCELLED" }) });
    expect(await screen.findByText("A cancelled edition doesn't change.")).toBeTruthy();
    expect(screen.queryByRole("navigation", { name: "Steps" })).toBeNull();
  });

  it("says why on a read-only tenant, and refuses a viewer", async () => {
    open({ tenantWide: readOnlyCapabilities(viewer, ["edition.update"]) });
    expect(await screen.findByText(/read-only/i)).toBeTruthy();
    expect(screen.queryByRole("navigation", { name: "Steps" })).toBeNull();
    cleanup();

    open({ tenantWide: tenantCapabilities(viewer) });
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
  });

  it("is offered from the header for edition.update, at a competition manager's competition too, never for a cancelled one", async () => {
    open({ page: <EditionPage /> });
    const link = await screen.findByRole("link", { name: "Edit edition" });
    expect(link.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}/editions/${draft.id}/edit`);
    cleanup();

    open({ page: <EditionPage />, tenantWide: tenantCapabilities(everyMember), atCompetition: manager, me: moses });
    expect(await screen.findByRole("link", { name: "Edit edition" })).toBeTruthy();
    cleanup();

    open({ page: <EditionPage />, tenantWide: tenantCapabilities(viewer) });
    await screen.findByRole("heading", { level: 1, name: "2027" });
    expect(screen.queryByRole("link", { name: "Edit edition" })).toBeNull();
    cleanup();

    open({ page: <EditionPage />, shown: editionDetail({ status: "CANCELLED" }) });
    await screen.findByRole("heading", { level: 1, name: "2027" });
    expect(screen.queryByRole("link", { name: "Edit edition" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Edit edition" })).toBeNull();
  });
});

describe("what is being typed, when the page is read again behind it", () => {
  it("keeps what was typed when a reconnect reads a newer version", async () => {
    let shown: Edition = draft;
    open({ answers: { [`GET ${editionPath}`]: () => ({ status: 200, body: shown }) } });
    await stepHeading("Basics");
    type("Label", "2027 Season A");
    shown = { ...draft, version: draft.version + 1 };
    await reconnect();
    expect((screen.getByLabelText("Label") as HTMLInputElement).value).toBe("2027 Season A");
  });

  it("keeps what was typed when a reconnect's read fails", async () => {
    let fail = false;
    open({
      answers: {
        [`GET ${editionPath}`]: () => (fail ? { status: 503, body: problem("PLATFORM_UNAVAILABLE", 503) } : { status: 200, body: draft }),
      },
    });
    await stepHeading("Basics");
    type("Label", "2027 Season A");
    fail = true;
    await reconnect();
    fail = false;
    await reconnect();
    expect((screen.getByLabelText("Label") as HTMLInputElement).value).toBe("2027 Season A");
  });
});
