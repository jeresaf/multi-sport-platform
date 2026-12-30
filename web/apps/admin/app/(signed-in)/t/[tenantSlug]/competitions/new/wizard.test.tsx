// New competition (S09 T6b1): the six steps with their checks, the formats and rules the templates for the sport offer,
// the resolver's preview after each change with its problems on their fields, and Create: the competition, then its
// edition pinned to the versions previewed; a failure after the competition exists says so and keeps it.
import { act, cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { competition, competitionAnswers, editionDetail } from "@/test/competitions";
import { ladder, showdown } from "@/test/formats";
import { reconnect } from "@/test/reconnect";
import { fakeApi, problem, renderWithQuery, type Answers, type RecordedRequest } from "@/test/render";
import { quickBout, ringLeague } from "@/test/ruleset-templates";
import { ringball } from "@/test/sport-definitions";
import { tenantSport, tenantSports } from "@/test/teams";
import TenantWorkspaceLayout from "../../layout";
import CompetitionsPage from "../page";
import NewCompetitionPage from "./page";

const navigation = vi.hoisted(() => ({ push: vi.fn() }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa" }),
  usePathname: () => "/t/kmsa/competitions/new",
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: navigation.push }),
}));

const reads = [
  "competition.read",
  "organisation.read",
  "sport.read",
  "format.read",
  "ruleset.read",
  "tenant.sport.read",
  "tenant.settings.read",
];
const owner = [...reads, "competition.create", "edition.create"];
const createdEdition = editionDetail({ id: "0199a3f0-0000-7000-8000-0000000009ea", status: "DRAFT" });
const made = competition({
  id: "0199a3f0-0000-7000-8000-0000000009c9",
  name: "Metro Ring League",
  shortName: null,
  slug: "metro-ring-league",
  description: null,
  editions: [],
  version: 1,
});

/** The resolver's answer: the template's values with the changed points for a win, the format with its defaults. */
function snapshot(request: RecordedRequest) {
  const body = request.body as { format: { parameters: Record<string, unknown> }; overrides: Record<string, unknown> };
  const win = (body.overrides["standings.points.win"] as number | undefined) ?? 3;
  const values = ringLeague.values;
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
      values: { ...values, standings: { ...values.standings, points: { ...values.standings.points, win } } },
      hash: "sha256:9a8b7c6d5e4f30211f2e3d4c5b6a79881f2e3d4c5b6a79881f2e3d4c5b6a7988",
    },
  };
}

const previewPath = "POST /api/admin/v1/ruleset-templates/RING_LEAGUE/preview";

function open(answers: Answers = {}, actions: string[] = owner, page = <NewCompetitionPage />) {
  const requests = fakeApi({
    ...competitionAnswers(actions),
    "GET /api/admin/v1/tenant/sports": tenantSports([
      tenantSport("RINGBALL_SEVENS", "Ringball sevens"),
      tenantSport("RINGBALL_FIVES", "Ringball fives", false),
    ]),
    "GET /api/admin/v1/formats": { status: 200, body: { items: [ladder, showdown] } },
    "GET /api/admin/v1/ruleset-templates": { status: 200, body: { items: [ringLeague, quickBout] } },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    [previewPath]: snapshot,
    "POST /api/admin/v1/competitions": { status: 201, body: made },
    [`POST /api/admin/v1/competitions/${made.id}/editions`]: { status: 201, body: createdEdition },
    ...answers,
  });
  renderWithQuery(<TenantWorkspaceLayout>{page}</TenantWorkspaceLayout>);
  return requests;
}

const type = (label: string | RegExp, value: string) =>
  fireEvent.change(screen.getByLabelText(label), { target: { value } });
const next = () => fireEvent.click(screen.getByRole("button", { name: "Next" }));
const stepHeading = (name: string) => screen.findByRole("heading", { level: 2, name });
const posts = (requests: RecordedRequest[], path: string) =>
  requests.filter((request) => request.method === "POST" && request.path === path);
const previews = (requests: RecordedRequest[]) => posts(requests, "/api/admin/v1/ruleset-templates/RING_LEAGUE/preview");

async function basics() {
  await stepHeading("Basics");
  type("Name", "Metro Ring League");
  type("Label", "2027");
  type("First day", "2027-02-06");
  type("Last day", "2027-11-27");
  next();
}

/** Basics, Sport (the only enabled one, chosen at once) and Format (the ladder, three challenges a week). */
async function toRules() {
  await basics();
  await stepHeading("Sport");
  next();
  await stepHeading("Format");
  type("Format", "LADDER_CLIMB");
  type("Challenges per week", "3");
  next();
  await stepHeading("Rules");
}

beforeEach(() => navigation.push.mockReset());

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe("new competition wizard", () => {
  it("checks each step before Next and offers only the tenant's enabled sports", async () => {
    open();
    await stepHeading("Basics");
    type("First day", "2027-03-01");
    type("Last day", "2027-02-01");
    next();
    expect(await screen.findByText("Enter the competition's name.")).toBeTruthy();
    expect(screen.getByText("Enter the edition's label, such as 2027.")).toBeTruthy();
    expect(screen.getByText("The last day can't be before the first.")).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Basics" })).toBeTruthy();

    type("Last day", "2027-11-27");
    type("Name", "Metro Ring League");
    type("Label", "2027");
    next();
    await stepHeading("Sport");
    // The enabled sport only, named from its definition, chosen at once as the only one.
    const sport = screen.getByLabelText("Sport") as HTMLSelectElement;
    expect([...sport.options].map((option) => option.text)).toEqual(["Ringball sevens"]);
    expect(sport.value).toBe("RINGBALL_SEVENS");
    next();

    await stepHeading("Format");
    // The formats the sport's templates list, named from their definitions.
    const format = screen.getByLabelText("Format") as HTMLSelectElement;
    expect([...format.options].map((option) => option.text)).toEqual(["Choose…", "Ladder climb", "Showdown"]);
    next();
    expect(await screen.findByText("Choose a format.")).toBeTruthy();
    type("Format", "LADDER_CLIMB");
    type("Challenges per week", "");
    next();
    expect(await screen.findByText("Enter a whole number.")).toBeTruthy();
    type("Challenges per week", "9");
    next();
    expect(await screen.findByText("Choose a whole number: 1 to 3.")).toBeTruthy();

    // Earlier steps stay open from the step list.
    fireEvent.click(screen.getByRole("button", { name: "1. Basics" }));
    expect((await screen.findByLabelText("Name") as HTMLInputElement).value).toBe("Metro Ring League");
  });

  it("previews the rules after each change, marks the rules changed and shows the roster rules on Entry", async () => {
    const requests = open();
    await toRules();

    // Two templates for the sport, one of them for this format: chosen at once.
    const rules = screen.getByLabelText("Rules") as HTMLSelectElement;
    expect([...rules.options].map((option) => option.text)).toEqual(["Ring league (version 2)"]);
    expect(await screen.findByText("The rules this edition will start with: Ring league, version 2.")).toBeTruthy();
    expect(previews(requests)[0]?.body).toEqual({ format: { code: "LADDER_CLIMB", parameters: { challenges: 3 } }, overrides: {} });
    expect(previews(requests)[0]?.search).toBe("?version=2");

    type("Points for a bout won", "4");
    await waitFor(() => expect(previews(requests)).toHaveLength(2));
    expect(previews(requests)[1]?.body).toEqual({
      format: { code: "LADDER_CLIMB", parameters: { challenges: 3 } },
      overrides: { "standings.points.win": 4 },
    });
    const preview = screen.getByRole("region", { name: "Preview" });
    const winRow = () => within(preview).getByText("Points for a win").nextElementSibling?.textContent;
    await waitFor(() => expect(winRow()).toBe("4 (changed)"));
    // Labels from the pinned definition, not the codes.
    expect(within(preview).getAllByText(/First spell/).length).toBeGreaterThan(0);

    // Back to the template's value: nothing is changed, and the answer already had for that is shown again.
    type("Points for a bout won", "3");
    await waitFor(() => expect(winRow()).toBe("3"));
    expect(previews(requests)).toHaveLength(2);

    next();
    await stepHeading("Entry");
    expect(screen.getByText("10 to 14")).toBeTruthy();
  });

  it("shows the resolver's problems on their fields and doesn't go on until they are fixed", async () => {
    const requests = open({
      [previewPath]: (request) =>
        (request.body as { overrides: Record<string, unknown> }).overrides["standings.points.win"] === 4
          ? {
              status: 422,
              body: problem("RULESET_PARAMETER_OUT_OF_RANGE", 422, {
                detail: "Points for a bout won must be more than points for a draw plus 2.",
                errors: [
                  { field: "overrides.standings.points.win", code: "RULESET_PARAMETER_OUT_OF_RANGE" },
                  { field: "format.parameters.challenges", code: "RULESET_PARAMETER_OUT_OF_RANGE" },
                ],
              }),
            }
          : snapshot(request),
    });
    await toRules();
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");

    type("Points for a bout won", "4");
    const message = "Points for a bout won must be more than points for a draw plus 2.";
    const field = screen.getByLabelText("Points for a bout won");
    await waitFor(() => expect(field.getAttribute("aria-invalid")).toBe("true"));
    expect(document.getElementById(field.getAttribute("aria-describedby")!.split(" ").at(-1)!)?.textContent).toBe(message);
    // A format setting's problem is listed here, by its label.
    expect(screen.getByText(`Challenges per week: ${message}`)).toBeTruthy();
    expect(screen.getByText("The rules can't be checked as they are: see the problems marked.")).toBeTruthy();
    // Next's checks settle (no timer): the step stays.
    await act(async () => next());
    expect(screen.getByRole("heading", { level: 2, name: "Rules" })).toBeTruthy();

    type("Points for a bout won", "3");
    await waitFor(() => expect(field.getAttribute("aria-invalid")).toBeNull());
    expect(await screen.findByText("The rules this edition will start with: Ring league, version 2.")).toBeTruthy();
    expect(previews(requests)).toHaveLength(2);
  });

  it("creates the competition, then its edition pinned to the versions previewed, and opens the edition", async () => {
    const requests = open();
    await toRules();
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");
    type("Points for a bout won", "4");
    await waitFor(() => expect(previews(requests)).toHaveLength(2));
    await screen.findByText("(changed)");
    next();
    await stepHeading("Entry");
    type("Registration opens (optional)", "2027-01-05");
    type("Registration closes (optional)", "2027-01-25");
    next();

    await stepHeading("Review");
    expect(screen.getByText("Metro Ring League")).toBeTruthy();
    expect(screen.getByText("Ladder climb (version 3)")).toBeTruthy();
    expect(within(screen.getByRole("list", { name: "Rules changed" })).getByText("Points for a bout won: 4")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Create" }));

    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(`/t/kmsa/competitions/${made.id}/editions/${createdEdition.id}`));
    expect(posts(requests, "/api/admin/v1/competitions")[0]?.body).toEqual({
      variant: "RINGBALL_SEVENS",
      name: "Metro Ring League",
      shortName: null,
      governingOrganisationId: null,
      description: null,
    });
    expect(posts(requests, `/api/admin/v1/competitions/${made.id}/editions`)[0]?.body).toEqual({
      label: "2027",
      startDate: "2027-02-06",
      endDate: "2027-11-27",
      entryMode: "REGISTRATION",
      registrationOpensOn: "2027-01-05",
      registrationClosesOn: "2027-01-25",
      rules: {
        template: { code: "RING_LEAGUE", version: 2 },
        format: { code: "LADDER_CLIMB", version: 3, parameters: { challenges: 3 } },
        overrides: { "standings.points.win": 4 },
      },
    });
  });

  it("says when the edition fails after the competition exists, keeps it and then creates only the edition", async () => {
    let attempt = 0;
    const editionsPath = `/api/admin/v1/competitions/${made.id}/editions`;
    const requests = open({
      [`POST ${editionsPath}`]: () =>
        ++attempt === 1
          ? {
              status: 409,
              body: problem("EDITION_LABEL_TAKEN", 409, { errors: [{ field: "label", code: "EDITION_LABEL_TAKEN" }] }),
            }
          : { status: 201, body: createdEdition },
    });
    await toRules();
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");
    next();
    await stepHeading("Entry");
    fireEvent.click(screen.getByLabelText("Direct entry"));
    next();
    await stepHeading("Review");
    fireEvent.click(screen.getByRole("button", { name: "Create" }));

    // Basics opens with the refusal under the label, and the competition shown as made.
    await stepHeading("Basics");
    const alert = screen.getAllByRole("alert").find((item) => item.textContent?.includes("was created"));
    expect(alert?.textContent).toContain("Metro Ring League was created; its edition wasn't.");
    expect(
      screen.getAllByText("Another edition of this competition that isn't cancelled already has this label.").length,
    ).toBeGreaterThan(0);
    expect(screen.getByRole("link", { name: "Metro Ring League" }).getAttribute("href")).toBe(
      `/t/kmsa/competitions/${made.id}`,
    );
    expect(screen.queryByLabelText("Name")).toBeNull();

    type("Label", "2027 Season A");
    next();
    await stepHeading("Sport");
    expect(screen.getByText(/a competition's sport doesn't change/)).toBeTruthy();
    for (const step of ["Format", "Rules", "Entry", "Review"]) {
      next();
      await stepHeading(step);
    }
    fireEvent.click(screen.getByRole("button", { name: "Create the edition" }));

    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(`/t/kmsa/competitions/${made.id}/editions/${createdEdition.id}`));
    expect(posts(requests, "/api/admin/v1/competitions")).toHaveLength(1);
    const editions = posts(requests, editionsPath);
    expect(editions).toHaveLength(2);
    expect(editions[1]?.body).toMatchObject({ label: "2027 Season A", entryMode: "DIRECT", registrationOpensOn: null });
  });

  it("waits for the rules to be checked when Next is pressed straight after a change, then goes on", async () => {
    const requests = open();
    await toRules();
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");

    type("Points for a bout won", "4");
    // At once: the change is still waiting for its pause.
    expect(screen.getByText("Checking the rules…")).toBeTruthy();
    expect(screen.queryByText("(changed)")).toBeNull();
    next();
    await stepHeading("Entry");
    expect(previews(requests)).toHaveLength(2);
    expect(previews(requests)[1]?.body).toMatchObject({ overrides: { "standings.points.win": 4 } });
  });

  it("puts a refusal of the edition's rules under its field on the Rules step", async () => {
    open({
      [`POST /api/admin/v1/competitions/${made.id}/editions`]: {
        status: 422,
        body: problem("RULESET_PARAMETER_OUT_OF_RANGE", 422, {
          detail: "Points for a bout won can't be 4 under this version.",
          errors: [{ field: "rules.overrides.standings.points.win", code: "RULESET_PARAMETER_OUT_OF_RANGE" }],
        }),
      },
    });
    await toRules();
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");
    type("Points for a bout won", "4");
    next();
    await stepHeading("Entry");
    next();
    await stepHeading("Review");
    fireEvent.click(screen.getByRole("button", { name: "Create" }));

    await stepHeading("Rules");
    expect(await screen.findByText(/Metro Ring League was created; its edition wasn't/)).toBeTruthy();
    const field = screen.getByLabelText("Points for a bout won");
    expect(field.getAttribute("aria-invalid")).toBe("true");
    expect(document.getElementById(field.getAttribute("aria-describedby")!.split(" ").at(-1)!)?.textContent).toBe(
      "Points for a bout won can't be 4 under this version.",
    );
    // Another value clears it.
    type("Points for a bout won", "3");
    expect(field.getAttribute("aria-invalid")).toBeNull();
  });

  it("says the plan's limit when the edition is refused for it", async () => {
    open({
      [`POST /api/admin/v1/competitions/${made.id}/editions`]: {
        status: 403,
        body: problem("ENTITLEMENT_QUOTA_EXCEEDED", 403, { detail: "Active editions: 8 of 8 on STANDARD." }),
      },
    });
    await toRules();
    await screen.findByText("The rules this edition will start with: Ring league, version 2.");
    next();
    await stepHeading("Entry");
    next();
    await stepHeading("Review");
    fireEvent.click(screen.getByRole("button", { name: "Create" }));

    expect(await screen.findByText(/Metro Ring League was created; its edition wasn't/)).toBeTruthy();
    expect(await screen.findByText(/Active editions: 8 of 8/)).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Review" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Create the edition" })).toBeTruthy();
  });

  it("isn't offered without the actions, and says when no sport is enabled", async () => {
    open({}, reads);
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
    cleanup();

    open({ "GET /api/admin/v1/tenant/sports": tenantSports([tenantSport("RINGBALL_SEVENS", "Ringball sevens", false)]) });
    expect(await screen.findByText(/No sport is enabled for your organisation yet/)).toBeTruthy();
  });

  it("is offered from the directory to whoever may create a competition", async () => {
    const empty = { status: 200, body: { items: [], page: { nextCursor: null, hasMore: false } } };
    open({ "GET /api/admin/v1/competitions": empty }, owner, <CompetitionsPage />);
    const link = await screen.findByRole("link", { name: "New competition" });
    expect(link.getAttribute("href")).toBe("/t/kmsa/competitions/new");
  });
});

describe("what is being typed, when the page is read again behind it", () => {
  it("keeps the wizard, and the competition already created, when a reconnect's read fails", async () => {
    let attempt = 0;
    let fail = false;
    const editionsPath = `/api/admin/v1/competitions/${made.id}/editions`;
    const requests = open({
      "GET /api/admin/v1/tenant/sports": () =>
        fail ? { status: 503, body: problem("PLATFORM_UNAVAILABLE", 503) } : tenantSports([tenantSport("RINGBALL_SEVENS", "Ringball sevens")]) as never,
      [`POST ${editionsPath}`]: () =>
        ++attempt === 1
          ? { status: 409, body: problem("EDITION_LABEL_TAKEN", 409, { errors: [{ field: "label", code: "EDITION_LABEL_TAKEN" }] }) }
          : { status: 201, body: createdEdition },
    });
    const rest = async () => {
      await screen.findByText("The rules this edition will start with: Ring league, version 2.");
      next();
      await stepHeading("Entry");
      fireEvent.click(screen.getByLabelText("Direct entry"));
      next();
      await stepHeading("Review");
    };
    await toRules();
    await rest();
    fireEvent.click(screen.getByRole("button", { name: "Create" }));
    await stepHeading("Basics");
    fail = true;
    await reconnect();
    fail = false;
    await reconnect();
    // The user goes on with what the page shows now: an empty wizard, which creates the competition again.
    if (screen.queryByLabelText("Name")) {
      await toRules();
      await rest();
      fireEvent.click(screen.getByRole("button", { name: "Create" }));
      await waitFor(() => expect(posts(requests, editionsPath)).toHaveLength(2));
    }
    expect(posts(requests, "/api/admin/v1/competitions")).toHaveLength(1);
  });
});
