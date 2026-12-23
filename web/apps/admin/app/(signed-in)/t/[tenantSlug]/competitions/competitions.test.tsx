// Competitions (S09 T6a1): the directory, searched and filtered through the address, paged by cursor, with each
// competition's sport named from its definition and its current edition with that edition's status; only for whoever
// holds `competition.read` tenant-wide.
import { act, cleanup, fireEvent, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { competitionAnswers, listItem, listPage, series, underSeventeen, womens } from "@/test/competitions";
import { fakeApi, problem, renderWithQuery, type Answers } from "@/test/render";
import TenantWorkspaceLayout from "../layout";
import CompetitionsPage from "./page";

const navigation = vi.hoisted(() => ({ search: "", replace: vi.fn() }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa" }),
  usePathname: () => "/t/kmsa/competitions",
  useSearchParams: () => new URLSearchParams(navigation.search),
  useRouter: () => ({ replace: navigation.replace, push: vi.fn() }),
}));

const viewer = ["competition.read", "sport.read", "tenant.settings.read"];

function open(actions: string[] = viewer, answers: Answers = {}) {
  const requests = fakeApi({
    ...competitionAnswers(actions),
    "GET /api/admin/v1/competitions": listPage([series, underSeventeen, womens].map(listItem)),
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <CompetitionsPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const directoryRequests = (requests: ReturnType<typeof open>) =>
  requests.filter((request) => request.path === "/api/admin/v1/competitions");
const rowOf = (name: string) => screen.getByRole("link", { name }).closest("tr")!;
const cellsOf = (name: string) => within(rowOf(name)).getAllByRole("cell").map((cell) => cell.textContent);

beforeEach(() => {
  navigation.search = "";
  navigation.replace.mockReset();
});

afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("competitions directory", () => {
  it("lists competitions with their short name, sport, current edition and status, each linking to its page", async () => {
    const requests = open();

    const link = await screen.findByRole("link", { name: "Metro Sevens Series" });
    expect(link.getAttribute("href")).toBe(`/t/kmsa/competitions/${series.id}`);
    expect(within(rowOf("Metro Sevens Series")).getByText("Sevens Series")).toBeTruthy();
    // The sport is named from its definition once the variants are read.
    await within(rowOf("Metro Sevens Series")).findAllByText("Ringball sevens");
    expect(cellsOf("Metro Sevens Series")).toEqual(["Ringball sevens", "2027Registration open", "Active"]);
    // Every edition cancelled: the latest one, as the API answers it.
    expect(cellsOf("Metro Under-17 Cup")).toEqual(["Ringball sevens", "2027Cancelled", "Inactive"]);
    expect(cellsOf("Metro Women's League")).toEqual(["Ringball sevens", "No edition yet", "Active"]);
    // No search or filter: the API's defaults (every status but archived).
    expect(directoryRequests(requests)[0]?.search).toBe("");
    // The navigation's entry, under its own group.
    expect(screen.getAllByRole("link", { name: "Competitions" }).length).toBeGreaterThan(0);
    // A viewer may not create one: no New competition (the wizard's own tests open it as the owner).
    expect(screen.queryByRole("link", { name: /New competition/ })).toBeNull();
  });

  it("names the sport by its code in words for whoever can't read the definitions", async () => {
    open(["competition.read", "tenant.settings.read"]);
    await screen.findByRole("link", { name: "Metro Sevens Series" });
    expect(cellsOf("Metro Sevens Series")[0]).toBe("Ringball sevens");
    expect(screen.queryByLabelText("Sport")).toBeNull();
  });

  it("asks with the search and filters in the address, and leaves out a status the API doesn't know", async () => {
    navigation.search = "q=Metro&variant=RINGBALL_SEVENS&status=INACTIVE";
    const requests = open();

    await screen.findByRole("link", { name: "Metro Sevens Series" });
    expect(Object.fromEntries(new URLSearchParams(directoryRequests(requests)[0]!.search))).toEqual({
      q: "Metro",
      variant: "RINGBALL_SEVENS",
      status: "INACTIVE",
    });
    expect((screen.getByLabelText("Search") as HTMLInputElement).value).toBe("Metro");
    expect((screen.getByLabelText("Status") as HTMLSelectElement).value).toBe("INACTIVE");
    cleanup();

    navigation.search = "status=DRAFT";
    const second = open();
    await screen.findByRole("link", { name: "Metro Sevens Series" });
    expect(directoryRequests(second)[0]?.search).toBe("");
  });

  it("writes the filters to the address at once and the search once the typing pauses", async () => {
    open();
    await screen.findByRole("link", { name: "Metro Sevens Series" });

    fireEvent.change(screen.getByLabelText("Status"), { target: { value: "ARCHIVED" } });
    expect(navigation.replace).toHaveBeenLastCalledWith("/t/kmsa/competitions?status=ARCHIVED", { scroll: false });
    fireEvent.change(await screen.findByLabelText("Sport"), { target: { value: "RINGBALL_SEVENS" } });
    expect(navigation.replace).toHaveBeenLastCalledWith("/t/kmsa/competitions?variant=RINGBALL_SEVENS", {
      scroll: false,
    });

    navigation.replace.mockReset();
    vi.useFakeTimers();
    fireEvent.change(screen.getByLabelText("Search"), { target: { value: "under " } });
    expect(navigation.replace).not.toHaveBeenCalled();
    act(() => vi.advanceTimersByTime(300));
    expect(navigation.replace).toHaveBeenLastCalledWith("/t/kmsa/competitions?q=under", { scroll: false });
  });

  it("shows more from the next page by cursor", async () => {
    const requests = open(viewer, {
      "GET /api/admin/v1/competitions": (request) =>
        new URLSearchParams(request.search).get("cursor") === "page-2"
          ? listPage([listItem(womens)])
          : listPage([series, underSeventeen].map(listItem), "page-2"),
    });

    await screen.findByRole("link", { name: "Metro Sevens Series" });
    expect(screen.queryByRole("link", { name: "Metro Women's League" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Show more" }));

    expect(await screen.findByRole("link", { name: "Metro Women's League" })).toBeTruthy();
    expect(new URLSearchParams(directoryRequests(requests)[1]?.search).get("cursor")).toBe("page-2");
    expect(screen.queryByRole("button", { name: "Show more" })).toBeNull();
  });

  it("says there are no competitions yet, none that match, or why they couldn't be read", async () => {
    open(viewer, { "GET /api/admin/v1/competitions": listPage([]) });
    expect(await screen.findByText("No competitions yet")).toBeTruthy();
    cleanup();

    navigation.search = "q=netball";
    open(viewer, { "GET /api/admin/v1/competitions": listPage([]) });
    expect(await screen.findByText("No competition matches")).toBeTruthy();
    cleanup();

    navigation.search = "";
    open(viewer, {
      "GET /api/admin/v1/competitions": { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) },
    });
    expect(await screen.findByRole("alert")).toBeTruthy();
  });

  it("is refused without competition.read, and the navigation has no entry for it", async () => {
    const requests = open(["tenant.settings.read", "sport.read"]);
    expect(await screen.findByText("You can't open this page")).toBeTruthy();
    expect(screen.queryByRole("link", { name: "Competitions" })).toBeNull();
    expect(directoryRequests(requests)).toEqual([]);
  });
});
