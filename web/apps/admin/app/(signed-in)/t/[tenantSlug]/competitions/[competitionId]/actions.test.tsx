// A competition's status moves and logo (S09 T6a2, D2, D20): the moves the status allows, each with a reason and the
// version the dialog opened on, the badge focused after a move; an unarchive refused for a taken name says which
// competition holds it; a conflict offers Reload; the logo is added, changed and removed, an archived competition takes
// no new one but can lose its own; a read-only tenant disables the controls with the reason; a viewer gets none; a
// competition manager, whose roles are at this competition only, gets them.
import type { components } from "@msp/api-client";
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cancelledAccess, tenantCapabilities } from "@/test/capabilities";
import { competition, competitionAnswers, createdStatus, moses, series, underSeventeen } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import TenantWorkspaceLayout from "../../layout";
import type { Competition } from "../competitions-data";
import CompetitionLayout from "./layout";
import CompetitionPage from "./page";

type TenantCapabilities = components["schemas"]["TenantCapabilitiesResponse"];

const navigation = vi.hoisted(() => ({ competitionId: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", competitionId: navigation.competitionId }),
  usePathname: () => `/t/kmsa/competitions/${navigation.competitionId}`,
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
}));

const everyMember = ["tenant.capabilities.read", "tenant.settings.read", "sport.read", "tenant.sport.read"];
const viewer = [...everyMember, "competition.read", "organisation.read"];
const changes = ["competition.status.change", "competition.logo.set", "competition.logo.remove"];
const manager = [...viewer, ...changes];

const logo = {
  thumbnailUrl: "/media/0199a3f0-0000-7000-8000-0000000000a3/thumbnail?token=signed",
  mediumUrl: "/media/0199a3f0-0000-7000-8000-0000000000a3/medium?token=signed",
  expiresAt: "2026-12-23T12:00:00Z",
};

/** The tenant-wide capabilities, and the competition's (with `atCompetition` added) when asked with its scope. */
function capabilities(tenantWide: TenantCapabilities, atCompetition: string[]) {
  return (request: RecordedRequest): Answer => {
    const query = new URLSearchParams(request.search);
    const scoped = query.get("scopeType") === "COMPETITION" && query.get("scopeId") === navigation.competitionId;
    if (!scoped) {
      return { status: 200, body: tenantWide };
    }
    const scope = { type: "COMPETITION" as const, id: navigation.competitionId };
    return { status: 200, body: { ...tenantWide, actions: [...tenantWide.actions, ...atCompetition], scope } };
  };
}

function open(
  { shown = series, tenantWide = tenantCapabilities(manager), atCompetition = [], me, answers = {} }: {
    shown?: Competition;
    tenantWide?: TenantCapabilities;
    atCompetition?: string[];
    me?: Answer;
    answers?: Answers;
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
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionLayout>
        <CompetitionPage />
      </CompetitionLayout>
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const seriesPath = `/api/admin/v1/competitions/${series.id}`;
const loaded = (name = series.name) => screen.findByRole("heading", { level: 1, name });
const header = () => screen.getByRole("heading", { level: 1 }).closest("header")!;
const dialog = () => screen.getByRole("dialog");
const press = (name: string) => fireEvent.click(within(dialog()).getByRole("button", { name }));
const giveReason = (reason: string) =>
  fireEvent.change(within(dialog()).getByLabelText("Reason"), { target: { value: reason } });
const closed = () => waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
const announced = (text: string) =>
  waitFor(() => expect(screen.getAllByRole("status").map((item) => item.textContent)).toContain(text));
const sent = async (requests: RecordedRequest[], method: string, path: string) => {
  let found: RecordedRequest | undefined;
  await waitFor(() => {
    found = requests.find((request) => request.method === method && request.path === path);
    expect(found).toBeTruthy();
  });
  return found!;
};
const moveButtons = () =>
  within(header())
    .getAllByRole("button")
    .map((button) => button.textContent)
    .filter((label) => ["Reactivate", "Make inactive", "Archive", "Unarchive"].includes(label ?? ""));

beforeEach(() => {
  // jsdom has no blob: URLs; the preview only needs one to show.
  URL.createObjectURL = vi.fn(() => "blob:logo");
  URL.revokeObjectURL = vi.fn();
});

afterEach(() => {
  navigation.competitionId = "";
  cleanup();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe("A competition's status moves", () => {
  it.each([
    ["an active", series, ["Make inactive", "Archive"]],
    ["an inactive", underSeventeen, ["Reactivate", "Archive"]],
    ["an archived", competition({ status: "ARCHIVED" }), ["Unarchive"]],
  ] as const)("offers %s competition the moves its status allows", async (_, shown, expected) => {
    open({ shown });
    await loaded(shown.name);
    await waitFor(() => expect(moveButtons()).toEqual(expected));
  });

  it("makes it inactive with the reason and the version the dialog opened on, then focuses the new status", async () => {
    const requests = open({
      answers: { [`POST ${seriesPath}/status`]: { status: 200, body: competition({ status: "INACTIVE", version: 4 }) } },
    });
    fireEvent.click(await within(await loaded().then(header)).findByRole("button", { name: "Make inactive" }));
    expect(within(dialog()).getByRole("heading", { name: "Make inactive: Metro Sevens Series" })).toBeTruthy();
    press("Make inactive");
    expect(await within(dialog()).findByText("Give a reason: it is kept in the audit trail.")).toBeTruthy();

    giveReason("No 2028 season planned yet");
    press("Make inactive");
    const move = await sent(requests, "POST", `${seriesPath}/status`);
    expect(move.headers.get("If-Match")).toBe('"3"');
    expect(move.body).toEqual({ status: "INACTIVE", reason: "No 2028 season planned yet" });
    await closed();
    expect(within(header()).getByText("Inactive")).toBeTruthy();
    await announced("Metro Sevens Series: made inactive.");
    await waitFor(() => expect(document.activeElement?.id).toBe("competition-status"));
    expect(moveButtons()).toEqual(["Reactivate", "Archive"]);
  });

  it("unarchives to inactive, and names the competition holding the name when it is taken", async () => {
    const archived = competition({ status: "ARCHIVED" });
    const holder = { id: "0199a3f0-0000-7000-8000-0000000009c9", name: "Metro Sevens Series" };
    const requests = open({
      shown: archived,
      answers: {
        [`POST ${seriesPath}/status`]: {
          status: 409,
          body: problem("COMPETITION_NAME_TAKEN", 409, {
            errors: [{ field: "name", code: "COMPETITION_NAME_TAKEN" }],
            heldBy: holder,
          }),
        },
      },
    });
    fireEvent.click(await within(await loaded().then(header)).findByRole("button", { name: "Unarchive" }));
    giveReason("Brought back for the 2028 season");
    press("Unarchive");
    expect((await sent(requests, "POST", `${seriesPath}/status`)).body).toEqual({
      status: "INACTIVE",
      reason: "Brought back for the 2028 season",
    });
    expect(await within(dialog()).findByText(/Held by/)).toBeTruthy();
    expect(within(dialog()).getByRole("link", { name: holder.name }).getAttribute("href")).toBe(
      `/t/kmsa/competitions/${holder.id}`,
    );
  });

  it("names the holder without a link for a competition manager, who can't open the directory", async () => {
    const holder = { id: "0199a3f0-0000-7000-8000-0000000009c9", name: "Metro Sevens Series" };
    open({
      shown: competition({ status: "ARCHIVED" }),
      me: moses,
      tenantWide: tenantCapabilities(everyMember),
      atCompetition: manager,
      answers: {
        [`POST ${seriesPath}/status`]: {
          status: 409,
          body: problem("COMPETITION_NAME_TAKEN", 409, {
            errors: [{ field: "name", code: "COMPETITION_NAME_TAKEN" }],
            heldBy: holder,
          }),
        },
      },
    });
    fireEvent.click(await within(await loaded().then(header)).findByRole("button", { name: "Unarchive" }));
    giveReason("Brought back for the 2028 season");
    press("Unarchive");
    expect(await within(dialog()).findByText(/Held by Metro Sevens Series\./)).toBeTruthy();
    expect(within(dialog()).queryByRole("link", { name: holder.name })).toBeNull();
  });

  it("offers Reload when the competition changed since the dialog opened", async () => {
    open({
      answers: { [`POST ${seriesPath}/status`]: { status: 409, body: problem("COMPETITION_CONCURRENCY_CONFLICT", 409) } },
    });
    fireEvent.click(await within(await loaded().then(header)).findByRole("button", { name: "Archive" }));
    giveReason("Replaced by the new series");
    press("Archive");
    expect(await within(dialog()).findByText("This record changed since you opened it")).toBeTruthy();
    expect(within(dialog()).getByRole("button", { name: "Reload" })).toBeTruthy();
  });
});

describe("A competition's logo", () => {
  const chooseFile = (file: File) => fireEvent.change(within(dialog()).getByLabelText("Logo"), { target: { files: [file] } });
  const png = () => new File(["\x89PNG logo"], "logo.png", { type: "image/png" });

  it("adds a logo from the version the dialog opened on, then shows it in the header", async () => {
    const requests = open({
      answers: { [`PUT ${seriesPath}/logo`]: { status: 200, body: competition({ logo, version: 4 }) } },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Add logo" }));
    expect(within(dialog()).getByRole("heading", { name: "Add the logo of Metro Sevens Series" })).toBeTruthy();
    chooseFile(png());
    press("Add logo");
    expect((await sent(requests, "PUT", `${seriesPath}/logo`)).headers.get("If-Match")).toBe('"3"');
    await closed();
    expect(screen.getByRole("img", { name: "Logo of Metro Sevens Series" }).getAttribute("src")).toBe(logo.mediumUrl);
    await announced("Logo added.");
  });

  it("removes the logo", async () => {
    const requests = open({
      shown: competition({ logo }),
      answers: { [`DELETE ${seriesPath}/logo`]: { status: 200, body: competition({ logo: null, version: 4 }) } },
    });
    fireEvent.click(await screen.findByRole("button", { name: "Remove logo" }));
    press("Remove logo");
    expect((await sent(requests, "DELETE", `${seriesPath}/logo`)).headers.get("If-Match")).toBe('"3"');
    await closed();
    expect(screen.getByRole("img", { name: "No logo for Metro Sevens Series" })).toBeTruthy();
  });

  it("adds no logo to an archived competition, but removes its own", async () => {
    open({ shown: competition({ logo, status: "ARCHIVED" }) });
    const change = await screen.findByRole("button", { name: "Change logo" });
    expect(change).toHaveProperty("disabled", true);
    expect(document.getElementById(change.getAttribute("aria-describedby")!)?.textContent).toBe(
      "Metro Sevens Series is archived: no new logo can be added.",
    );
    expect(screen.getByRole("button", { name: "Remove logo" })).toHaveProperty("disabled", false);
  });
});

describe("Who gets the controls", () => {
  it("disables them with the reason on a read-only tenant", async () => {
    open({
      shown: competition({ logo }),
      tenantWide: tenantCapabilities(viewer, {
        unavailable: changes.map((action) => ({ action, code: "TENANT_READ_ONLY", entitlement: null, plans: null })),
        access: cancelledAccess,
      }),
    });
    for (const name of ["Make inactive", "Archive", "Change logo", "Remove logo"]) {
      const button = await screen.findByRole("button", { name });
      expect(button).toHaveProperty("disabled", true);
      expect(document.getElementById(button.getAttribute("aria-describedby")!)?.textContent).toMatch(/read-only/i);
    }
  });

  it("gives a viewer none", async () => {
    open({ shown: competition({ logo }), tenantWide: tenantCapabilities(viewer) });
    await loaded();
    expect(screen.getByRole("img", { name: "Logo of Metro Sevens Series" })).toBeTruthy();
    expect(within(header()).queryAllByRole("button")).toEqual([]);
  });

  it("gives a competition manager this competition's controls", async () => {
    open({ me: moses, tenantWide: tenantCapabilities(everyMember), atCompetition: manager });
    await loaded();
    await waitFor(() => expect(moveButtons()).toEqual(["Make inactive", "Archive"]));
    expect(screen.getByRole("button", { name: "Add logo" })).toBeTruthy();
  });
});
