// New edition on a competition (S09 T6b2, D21): the wizard at Basics with the competition chosen, its sport fixed, and
// Create adding only the edition, pinned to the versions previewed; a refusal of the edition goes under its field; only
// an active competition takes one; a competition manager, whose roles are at this competition only, has it; a viewer
// doesn't; it is offered from the Editions tab.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { tenantCapabilities, readOnlyCapabilities } from "@/test/capabilities";
import {
  competition,
  competitionAnswers,
  createdStatus,
  editionDetail,
  moses,
  series,
  underSeventeen,
} from "@/test/competitions";
import { ladder, showdown } from "@/test/formats";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import { ringball } from "@/test/sport-definitions";
import TenantWorkspaceLayout from "../../../../layout";
import type { Competition } from "../../../competitions-data";
import CompetitionLayout from "../../layout";
import CompetitionPage from "../../page";
import NewEditionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", push: vi.fn(), tab: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}/editions/new`,
  useSearchParams: () => new URLSearchParams(navigation.tab ? { tab: navigation.tab } : {}),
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
const viewer = [...everyMember, "competition.read", "organisation.read"];
const manager = [...viewer, "edition.create"];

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

/** The resolver's answer: the template's values, the format with its defaults and the changes sent. */
function snapshot(request: RecordedRequest): Answer {
  const body = request.body as { format: { parameters: Record<string, unknown> } };
  return {
    status: 200,
    body: {
      sport: { variant: "RINGBALL_SEVENS", version: 2 },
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

const created = editionDetail({ id: "0199a3f0-0000-7000-8000-0000000009eb", label: "2028", status: "DRAFT" });

const editionsPath = (shown: Competition) => `/api/admin/v1/competitions/${shown.id}/editions`;

function open(
  {
    shown = series,
    tenantWide = tenantCapabilities(manager),
    atCompetition = [],
    me,
    answers = {},
    page = <NewEditionPage />,
  }: {
    shown?: Competition;
    tenantWide?: TenantCapabilities;
    atCompetition?: string[];
    me?: Answer;
    answers?: Answers;
    page?: React.ReactNode;
  } = {},
) {
  navigation.competitionId = shown.id;
  const requests = fakeApi({
    ...competitionAnswers(tenantWide.actions),
    ...(me ? { "GET /api/account/v1/me": me } : {}),
    "GET /api/admin/v1/me/capabilities": capabilities(tenantWide, atCompetition),
    [`GET /api/admin/v1/competitions/${shown.id}`]: { status: 200, body: shown },
    [`GET /api/admin/v1/competitions/${shown.id}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    "GET /api/admin/v1/formats": { status: 200, body: { items: [ladder, showdown] } },
    "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague, quickBout] } },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    "POST /api/admin/v1/ruleset-templates/RING_LEAGUE/preview": snapshot,
    [`POST ${editionsPath(shown)}`]: { status: 201, body: created },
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
const posts = (requests: RecordedRequest[], path: string) =>
  requests.filter((request) => request.method === "POST" && request.path === path);

/** Basics (the edition only), Sport (fixed), Format (the ladder), Rules (once previewed), Entry (direct), Review. */
async function toReview(label = "2028") {
  await stepHeading("Basics");
  type("Label", label);
  type("First day", "2028-02-05");
  type("Last day", "2028-11-25");
  next();
  await stepHeading("Sport");
  next();
  await stepHeading("Format");
  type("Format", "LADDER_CLIMB");
  next();
  await stepHeading("Rules");
  await screen.findByText("The rules this edition will start with: Ring league, version 2.");
  next();
  await stepHeading("Entry");
  fireEvent.click(screen.getByLabelText("Direct entry"));
  next();
  await stepHeading("Review");
}

beforeEach(() => navigation.push.mockReset());

afterEach(() => {
  navigation.competitionId = "";
  navigation.tab = "";
  cleanup();
  vi.unstubAllGlobals();
});

describe("New edition on a competition", () => {
  it("starts at Basics with the competition chosen and asks only for the edition", async () => {
    open();
    expect(await screen.findByRole("heading", { level: 1, name: "New edition" })).toBeTruthy();
    await stepHeading("Basics");
    const chosen = screen.getByRole("group", { name: "The competition" });
    expect(within(chosen).getByRole("link", { name: "Metro Sevens Series" }).getAttribute("href")).toBe(
      `/t/kmsa/competitions/${series.id}`,
    );
    expect(screen.getByText(/gets the new edition/)).toBeTruthy();
    expect(screen.queryByLabelText("Name")).toBeNull();
    expect(screen.queryByLabelText("Description (optional)")).toBeNull();

    next();
    expect(await screen.findByText("Enter the edition's label, such as 2027.")).toBeTruthy();
    type("Label", "2028");
    type("First day", "2028-02-05");
    type("Last day", "2028-11-25");
    next();

    // The competition's sport, fixed: no choice.
    await stepHeading("Sport");
    expect(screen.getByText(/Metro Sevens Series is for it, and a competition's sport doesn't change/)).toBeTruthy();
    expect(screen.queryByLabelText("Sport")).toBeNull();
    next();
    await stepHeading("Format");
    // The formats the competition's sport's templates list.
    const format = screen.getByLabelText("Format") as HTMLSelectElement;
    expect([...format.options].map((option) => option.text)).toEqual(["Choose…", "Ladder climb", "Showdown"]);
  });

  it("creates only the edition, pinned to the versions previewed, and opens it", async () => {
    const requests = open();
    await toReview();
    const basics = screen.getByRole("heading", { level: 3, name: "Basics" }).closest("section")!;
    expect(within(basics).getByText("Metro Sevens Series")).toBeTruthy();
    expect(within(basics).queryByText("Short name")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Create the edition" }));

    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(`/t/kmsa/competitions/${series.id}/editions/${created.id}`));
    expect(posts(requests, "/api/admin/v1/competitions")).toEqual([]);
    expect(posts(requests, editionsPath(series))[0]?.body).toEqual({
      label: "2028",
      startDate: "2028-02-05",
      endDate: "2028-11-25",
      entryMode: "DIRECT",
      registrationOpensOn: null,
      registrationClosesOn: null,
      rules: {
        template: { code: "RING_LEAGUE", version: 2 },
        format: { code: "LADDER_CLIMB", version: 3, parameters: {} },
        overrides: {},
      },
    });
  });

  it("puts a refusal of the edition under its field on Basics, without saying a competition was created", async () => {
    const requests = open({
      answers: {
        [`POST ${editionsPath(series)}`]: {
          status: 409,
          body: problem("EDITION_LABEL_TAKEN", 409, { errors: [{ field: "label", code: "EDITION_LABEL_TAKEN" }] }),
        },
      },
    });
    await toReview("2027");
    fireEvent.click(screen.getByRole("button", { name: "Create the edition" }));

    await stepHeading("Basics");
    expect(
      (await screen.findAllByText("Another edition of this competition that isn't cancelled already has this label.")).length,
    ).toBeGreaterThan(0);
    expect(screen.queryByText(/was created/)).toBeNull();
    expect(posts(requests, editionsPath(series))).toHaveLength(1);
    expect(navigation.push).not.toHaveBeenCalled();
  });

  it("says when the competition stopped taking editions while the wizard was open", async () => {
    open({
      answers: {
        [`POST ${editionsPath(series)}`]: { status: 409, body: problem("COMPETITION_UNAVAILABLE", 409) },
      },
    });
    await toReview();
    fireEvent.click(screen.getByRole("button", { name: "Create the edition" }));

    expect(
      await screen.findByText("The competition is inactive or archived: make it active before adding an edition."),
    ).toBeTruthy();
    expect(screen.queryByText(/was created/)).toBeNull();
    expect(screen.getByRole("heading", { level: 2, name: "Review" })).toBeTruthy();
    expect(navigation.push).not.toHaveBeenCalled();
  });

  it.each([
    ["an inactive", underSeventeen, "Metro Under-17 Cup is inactive: reactivate it before adding an edition."],
    [
      "an archived",
      competition({ status: "ARCHIVED" }),
      "Metro Sevens Series is archived: unarchive and reactivate it before adding an edition.",
    ],
  ] as const)("isn't offered for %s competition", async (_, shown, note) => {
    open({ shown });
    expect(await screen.findByText(note)).toBeTruthy();
    expect(screen.queryByRole("heading", { level: 2, name: "Basics" })).toBeNull();
  });

  it("is for a competition manager at their competition, and not for a viewer", async () => {
    open({ me: moses, tenantWide: tenantCapabilities(everyMember), atCompetition: manager });
    await stepHeading("Basics");
    cleanup();

    open({ tenantWide: tenantCapabilities(viewer) });
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
  });

  it("says why on a read-only tenant", async () => {
    open({ tenantWide: readOnlyCapabilities(viewer, ["edition.create"]) });
    expect(await screen.findByText(/read-only/i)).toBeTruthy();
    expect(screen.queryByRole("heading", { level: 2, name: "Basics" })).toBeNull();
  });
});

describe("New edition on the Editions tab", () => {
  const button = async () => {
    await screen.findByRole("heading", { level: 1, name: /Metro/ });
    return within(screen.getByRole("tabpanel")).findByText("New edition");
  };

  it("opens the wizard for an active competition", async () => {
    navigation.tab = "editions";
    open({ page: <CompetitionPage /> });
    const link = (await button()).closest("a");
    expect(link?.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}/editions/new`);
  });

  it("is disabled with the reason for an inactive competition and on a read-only tenant", async () => {
    navigation.tab = "editions";
    open({ shown: underSeventeen, page: <CompetitionPage /> });
    let control = (await button()).closest("button")!;
    expect(control.disabled).toBe(true);
    expect(document.getElementById(control.getAttribute("aria-describedby")!)?.textContent).toMatch(/is inactive/);
    cleanup();

    open({ tenantWide: readOnlyCapabilities(viewer, ["edition.create"]), page: <CompetitionPage /> });
    control = (await button()).closest("button")!;
    expect(control.disabled).toBe(true);
    expect(document.getElementById(control.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
  });

  it("isn't there for a viewer", async () => {
    navigation.tab = "editions";
    open({ tenantWide: tenantCapabilities(viewer), page: <CompetitionPage /> });
    await screen.findByRole("heading", { level: 1, name: "Metro Sevens Series" });
    expect(within(screen.getByRole("tabpanel")).queryByText("New edition")).toBeNull();
  });
});
