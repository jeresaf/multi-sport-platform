// A competition's Edit details (S09 T6b2, D2, D21): the form starts from the competition read on arrival, the PUT
// replaces every detail from the version the page opened on, a taken name names the competition holding it, a conflict
// offers Reload, an archived competition's details don't change; the header's Edit details follows the capabilities
// (a competition manager at their competition has it, a viewer doesn't, a read-only tenant says why).
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { readOnlyCapabilities, tenantCapabilities } from "@/test/capabilities";
import { competition, competitionAnswers, createdStatus, moses, series } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import TenantWorkspaceLayout from "../../../layout";
import type { Competition } from "../../competitions-data";
import CompetitionLayout from "../layout";
import CompetitionPage from "../page";
import EditCompetitionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "", push: vi.fn() }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}/edit`,
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: navigation.push }),
}));

const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read"];
const viewer = [...everyMember, "competition.read", "organisation.read"];
const editor = [...viewer, "competition.update"];
/**
 * A competition manager's grants at their competition that Edit details uses: `organisation.read` is scopable by the
 * tenant only (authorization.md), so it isn't among them.
 */
const managerHere = ["competition.read", "competition.update"];

const governed = competition({
  governingOrganisation: { id: "0199a3f0-0000-7000-8000-0000000000e1", displayName: "Ntinda Swifts SC", status: "ACTIVE" },
});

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

function open(
  {
    shown = governed,
    tenantWide = tenantCapabilities(editor),
    atCompetition = [],
    me,
    answers = {},
    page = <EditCompetitionPage />,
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
  const path = `/api/admin/v1/competitions/${shown.id}`;
  const requests = fakeApi({
    ...competitionAnswers(tenantWide.actions),
    ...(me ? { "GET /api/account/v1/me": me } : {}),
    "GET /api/admin/v1/me/capabilities": capabilities(tenantWide, atCompetition),
    [`GET ${path}`]: { status: 200, body: shown },
    [`GET ${path}/status-changes`]: { status: 200, body: { items: [createdStatus] } },
    [`PUT ${path}`]: (request) => ({ status: 200, body: { ...shown, ...(request.body as object), version: shown.version + 1 } }),
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>{page}</CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const seriesPath = `/api/admin/v1/competitions/${series.id}`;
const loaded = () => screen.findByRole("heading", { level: 1, name: "Edit details" });
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
const save = () => fireEvent.click(screen.getByRole("button", { name: "Save" }));
const sent = async (requests: RecordedRequest[], method: string, path: string) => {
  let found: RecordedRequest | undefined;
  await waitFor(() => {
    found = requests.find((request) => request.method === method && request.path === path);
    expect(found).toBeTruthy();
  });
  return found!;
};

beforeEach(() => navigation.push.mockReset());

afterEach(() => {
  navigation.competitionId = "";
  cleanup();
  vi.unstubAllGlobals();
});

describe("A competition's Edit details", () => {
  it("starts from the competition and shows the sport and slug without changing them", async () => {
    open();
    await loaded();
    expect((await screen.findByLabelText("Name") as HTMLInputElement).value).toBe("Metro Sevens Series");
    expect((screen.getByLabelText("Short name (optional)") as HTMLInputElement).value).toBe("Sevens Series");
    expect((screen.getByLabelText("Description (optional)") as HTMLTextAreaElement).value).toBe(series.description);
    expect(screen.getAllByText("Ntinda Swifts SC").length).toBeGreaterThan(0);
    expect(screen.getByText("metro-sevens-series")).toBeTruthy();
    expect(screen.queryByLabelText("Sport")).toBeNull();
  });

  it("replaces the details from the version the page opened on, then goes back to the competition", async () => {
    const requests = open();
    await loaded();
    type("Name", "  Metro Sevens League ");
    type("Short name (optional)", "");
    type("Description (optional)", "Saturdays, February to November.");
    save();

    const put = await sent(requests, "PUT", seriesPath);
    expect(put.headers.get("If-Match")).toBe('"3"');
    expect(put.body).toEqual({
      name: "Metro Sevens League",
      shortName: null,
      governingOrganisationId: "0199a3f0-0000-7000-8000-0000000000e1",
      description: "Saturdays, February to November.",
    });
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(`/t/kmsa/competitions/${series.id}`));
  });

  it("checks the name before saving", async () => {
    const requests = open();
    await loaded();
    type("Name", " ");
    save();
    expect(await screen.findByText("Enter the competition's name.")).toBeTruthy();
    expect(requests.some((request) => request.method === "PUT")).toBe(false);
  });

  it("names the competition holding the name when it is taken", async () => {
    open({
      answers: {
        [`PUT ${seriesPath}`]: {
          status: 409,
          body: problem("COMPETITION_NAME_TAKEN", 409, {
            errors: [{ field: "name", code: "COMPETITION_NAME_TAKEN" }],
            heldBy: { id: "0199a3f0-0000-7000-8000-0000000009c4", name: "Metro Sevens League" },
          }),
        },
      },
    });
    await loaded();
    type("Name", "Metro Sevens League");
    save();
    const held = await screen.findByText(/^Held by/);
    expect(held.textContent).toBe(
      "Held by Metro Sevens League. Choose another name, or rename or archive Metro Sevens League first.",
    );
    expect(within(held).getByRole("link", { name: "Metro Sevens League" }).getAttribute("href")).toBe(
      "/t/kmsa/competitions/0199a3f0-0000-7000-8000-0000000009c4",
    );
    expect(screen.getByLabelText("Name").getAttribute("aria-invalid")).toBe("true");
    expect(navigation.push).not.toHaveBeenCalled();
  });

  it("offers Reload when the competition changed since the page opened", async () => {
    open({ answers: { [`PUT ${seriesPath}`]: { status: 409, body: problem("COMPETITION_CONCURRENCY_CONFLICT", 409) } } });
    await loaded();
    type("Name", "Metro Sevens League");
    save();
    expect(await screen.findByText("This record changed since you opened it")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Reload" })).toBeTruthy();
  });

  it("starts again from the competition as it is now after Reload, and saves from its version", async () => {
    let reads = 0;
    const renamed = { ...governed, name: "Metro Sevens Championship", version: 4 };
    const requests = open({
      answers: {
        [`GET ${seriesPath}`]: () => ({ status: 200, body: ++reads === 1 ? governed : renamed }),
        [`PUT ${seriesPath}`]: (request) =>
          request.headers.get("If-Match") === '"3"'
            ? { status: 409, body: problem("COMPETITION_CONCURRENCY_CONFLICT", 409) }
            : { status: 200, body: { ...renamed, version: 5 } },
      },
    });
    await loaded();
    type("Name", "Metro Sevens League");
    save();
    fireEvent.click(await screen.findByRole("button", { name: "Reload" }));

    await waitFor(() =>
      expect((screen.getByLabelText("Name") as HTMLInputElement).value).toBe("Metro Sevens Championship"),
    );
    type("Short name (optional)", "Championship");
    save();
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(`/t/kmsa/competitions/${series.id}`));
    const puts = requests.filter((request) => request.method === "PUT");
    expect(puts.map((request) => request.headers.get("If-Match"))).toEqual(['"3"', '"4"']);
    expect(puts[1]?.body).toMatchObject({ name: "Metro Sevens Championship", shortName: "Championship" });
  });

  it("doesn't change an archived competition's details", async () => {
    open({ shown: competition({ status: "ARCHIVED" }) });
    expect(
      await screen.findByText("Metro Sevens Series is archived: unarchive it before changing its details."),
    ).toBeTruthy();
    expect(screen.queryByLabelText("Name")).toBeNull();
  });

  it("keeps a governing organisation dissolved since it was chosen", async () => {
    const requests = open({
      shown: competition({
        governingOrganisation: {
          id: "0199a3f0-0000-7000-8000-0000000000e1",
          displayName: "Ntinda Swifts SC",
          status: "DISSOLVED",
        },
      }),
    });
    await loaded();
    expect(screen.getAllByText("Ntinda Swifts SC").length).toBeGreaterThan(0);
    type("Short name (optional)", "Sevens");
    save();
    expect((await sent(requests, "PUT", seriesPath)).body).toMatchObject({
      shortName: "Sevens",
      governingOrganisationId: "0199a3f0-0000-7000-8000-0000000000e1",
    });
  });

  it("is for a competition manager at their competition, who keeps its organisation but can't search for another", async () => {
    const requests = open({ me: moses, tenantWide: tenantCapabilities(everyMember), atCompetition: managerHere });
    await loaded();
    expect(await screen.findByLabelText("Name")).toBeTruthy();
    expect(screen.getByText("Choosing an organisation needs access to the organisations.")).toBeTruthy();
    expect(screen.queryByLabelText(/Find/)).toBeNull();
    expect(screen.getAllByText("Ntinda Swifts SC").length).toBeGreaterThan(0);
    type("Description (optional)", "Saturdays, February to November.");
    save();
    expect((await sent(requests, "PUT", seriesPath)).body).toMatchObject({
      governingOrganisationId: "0199a3f0-0000-7000-8000-0000000000e1",
      description: "Saturdays, February to November.",
    });
  });

  it("isn't for a viewer", async () => {

    open({ tenantWide: tenantCapabilities(viewer) });
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
  });
});

describe("Edit details in the competition's header", () => {
  const header = async () =>
    (await screen.findByRole("heading", { level: 1, name: "Metro Sevens Series" })).closest("header")!;

  it("opens the page for whoever may change the details", async () => {
    open({ page: <CompetitionPage /> });
    const link = await within(await header()).findByRole("link", { name: "Edit details" });
    expect(link.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}/edit`);
  });

  it("is disabled with the reason for an archived competition and on a read-only tenant", async () => {
    open({ shown: competition({ status: "ARCHIVED" }), page: <CompetitionPage /> });
    let button = await within(await header()).findByRole("button", { name: "Edit details" });
    expect(button).toHaveProperty("disabled", true);
    expect(document.getElementById(button.getAttribute("aria-describedby")!)?.textContent).toMatch(/is archived/);
    cleanup();

    open({ tenantWide: readOnlyCapabilities(viewer, ["competition.update"]), page: <CompetitionPage /> });
    button = await within(await header()).findByRole("button", { name: "Edit details" });
    expect(button).toHaveProperty("disabled", true);
    expect(document.getElementById(button.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
  });

  it("is a competition manager's at their competition, and isn't there for a viewer", async () => {
    open({ me: moses, tenantWide: tenantCapabilities(everyMember), atCompetition: managerHere, page: <CompetitionPage /> });
    expect(await within(await header()).findByRole("link", { name: "Edit details" })).toBeTruthy();
    cleanup();

    open({ tenantWide: tenantCapabilities(viewer), page: <CompetitionPage /> });
    await header();
    expect(within(await header()).queryByText("Edit details")).toBeNull();
  });
});
