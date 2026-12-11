// Add player's quick-create (S08-T5a3, D19): someone not in the registry is added from the search with the name typed,
// through Add person's duplicate check and review, then their athlete profile for the team's sport, then the
// membership: three requests. A failure after the person exists keeps them and says what is left. Not offered to a
// user who can't create people (the team manager, Q65) or athlete profiles, nor for a past membership (plan Q1).
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { person } from "@/test/people";
import { fakeApi, problem, renderWithQuery, type Answer, type Answers, type RecordedRequest } from "@/test/render";
import { ringball } from "@/test/sport-definitions";
import { meteors, teamAnswers } from "@/test/teams";
import TenantWorkspaceLayout from "../../../../layout";
import AddPlayerPage from "./page";

const navigation = vi.hoisted(() => ({ push: vi.fn() }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: "0199a3f0-0000-7000-8000-0000000000f1" }),
  usePathname: () => "/t/kmsa/teams/0199a3f0-0000-7000-8000-0000000000f1/players/new",
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: navigation.push }),
}));

const registrar = [
  "team.read",
  "sport.read",
  "tenant.settings.read",
  "person.read",
  "person.create",
  "athlete_profile.create",
  "player_membership.read",
  "player_membership.create",
  "player_membership.candidates",
];
const candidatesPath = `/api/admin/v1/teams/${meteors.id}/player-candidates`;
const createPath = `/api/admin/v1/teams/${meteors.id}/player-memberships`;
const playersHref = `/t/kmsa/teams/${meteors.id}?tab=players`;

/** Shamim Nankya once added (pilot-customer.md: the demo's quick-create), without a profile yet. */
const shamim = person({
  id: "0199a3f0-0000-7000-8000-0000000000a7",
  firstName: "Shamim",
  lastName: "Nankya",
  displayName: "Shamim Nankya",
  gender: "FEMALE",
  birthYear: 2009,
  ageStatus: "MINOR",
  version: 1,
});
const profilePath = `/api/admin/v1/people/${shamim.id}/athlete-profiles`;
const withProfile = person({
  ...shamim,
  version: 2,
  athleteProfiles: [
    {
      id: "0199a3f0-0000-7000-8000-0000000000a8",
      variant: "RINGBALL_SEVENS",
      primaryPosition: "CENTRE_RINGER",
      otherPositions: [],
      dominantSide: "RIGHT",
      publicName: null,
      status: "ACTIVE",
    },
  ],
});

/** Her twin, already registered: the duplicate check names her. */
const mariam = {
  personId: "0199a3f0-0000-7000-8000-0000000000a6",
  displayName: "Mariam Nankya",
  birthYear: 2009,
  status: "ACTIVE",
  confidence: "POSSIBLE",
  evidence: [
    { code: "SAME_LAST_NAME", value: null },
    { code: "BIRTH_YEAR_WITHIN_ONE", value: null },
  ],
  athleteVariants: ["RINGBALL_SEVENS"],
};

const listPage = (items: unknown[]) => ({ status: 200, body: { items, page: { nextCursor: null, hasMore: false } } });

function open(answers: Answers = {}, capabilities: string[] = registrar) {
  const requests = fakeApi({
    ...teamAnswers(capabilities),
    [`GET /api/admin/v1/teams/${meteors.id}`]: { status: 200, body: meteors },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    [`GET ${candidatesPath}`]: { status: 200, body: { items: [], hasMore: false } },
    "GET /api/public/v1/reference/countries": listPage([{ code: "UG", alpha3Code: "UGA", numericCode: "800", name: "Uganda" }]),
    "GET /api/admin/v1/people": listPage([]),
    "POST /api/admin/v1/people/duplicate-check": { status: 200, body: { candidates: [mariam], checkToken: "token-1" } },
    "POST /api/admin/v1/people": { status: 201, body: shamim },
    [`POST ${profilePath}`]: { status: 201, body: withProfile },
    [`POST ${createPath}`]: { status: 201, body: { id: "0199a3f0-0000-7000-8000-000000000a09" } },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <AddPlayerPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

const sent = (requests: RecordedRequest[], method: string, path: string) =>
  requests.filter((request) => request.method === method && request.path === path);

async function find(text: string) {
  fireEvent.change(await screen.findByLabelText(/^Find (a|another) person$/), { target: { value: text } });
}

/** From the search to the review of Mariam Nankya, then past it with the reason. */
async function createShamim() {
  await find("Shamim Nankya");
  fireEvent.click(await screen.findByRole("button", { name: "Add “Shamim Nankya” as a new person" }));
  await screen.findByRole("heading", { name: "Who are you adding?" });
  fireEvent.click(screen.getByRole("button", { name: "Continue" }));
  await screen.findByRole("heading", { name: "Their details" });
  fireEvent.click(screen.getByRole("button", { name: "Check and add" }));
  await screen.findByRole("heading", { name: "Is this someone you already have?" });
  fireEvent.change(screen.getByLabelText("Why is Shamim Nankya a different person?"), {
    target: { value: "Twin sister, different first name" },
  });
  fireEvent.click(screen.getByRole("button", { name: "Add as a new person" }));
  await screen.findByRole("heading", { name: "Their athlete profile" });
}

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true, now: new Date("2026-12-11T06:00:00Z") });
});

afterEach(() => {
  vi.useRealTimers();
  navigation.push.mockReset();
  cleanup();
  vi.unstubAllGlobals();
});

describe("Add player: quick-create", () => {
  it("adds a new person past the duplicate review, their athlete profile, then the membership", async () => {
    const requests = open();
    await find("Shamim Nankya");
    fireEvent.click(await screen.findByRole("button", { name: "Add “Shamim Nankya” as a new person" }));

    // Add person's steps, with the name typed in the search; the first step's heading takes the focus.
    expect(await screen.findByText(/Add player to Mutundwe Meteors FC · New person · Step 1 of 5/)).toBeTruthy();
    const first = screen.getByRole("heading", { name: "Who are you adding?" });
    await waitFor(() => expect(document.activeElement).toBe(first));
    expect((screen.getByLabelText("First name") as HTMLInputElement).value).toBe("Shamim");
    expect((screen.getByLabelText("Last name") as HTMLInputElement).value).toBe("Nankya");
    fireEvent.click(screen.getByRole("button", { name: "Continue" }));
    await screen.findByRole("heading", { name: "Their details" });
    fireEvent.click(screen.getByRole("button", { name: "Check and add" }));

    const review = await screen.findByRole("list", { name: "People who may match" });
    expect(within(review).getByText("Mariam Nankya")).toBeTruthy();
    expect(within(review).getAllByText("Possibly the same person").length).toBeGreaterThan(0);
    fireEvent.change(screen.getByLabelText("Why is Shamim Nankya a different person?"), {
      target: { value: "Twin sister, different first name" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Add as a new person" }));

    // The profile, for the team's sport, its positions from the definition.
    const heading = await screen.findByRole("heading", { name: "Their athlete profile" });
    await waitFor(() => expect(document.activeElement).toBe(heading));
    expect(sent(requests, "POST", "/api/admin/v1/people")[0]!.body).toMatchObject({
      firstName: "Shamim",
      lastName: "Nankya",
      checkToken: "token-1",
      overrideReason: "Twin sister, different first name",
    });
    expect(navigation.push).not.toHaveBeenCalled();
    fireEvent.change(await screen.findByLabelText("Primary position (optional)"), { target: { value: "CENTRE_RINGER" } });
    fireEvent.change(screen.getByLabelText("Dominant side (optional)"), { target: { value: "RIGHT" } });
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));

    // The membership, the person chosen and the position from the profile; the page's heading takes the focus.
    expect(await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/)).toBeTruthy();
    const addPlayer = screen.getByRole("heading", { name: "Add player" });
    await waitFor(() => expect(document.activeElement).toBe(addPlayer));
    const profile = sent(requests, "POST", profilePath)[0]!;
    expect(profile.body).toEqual({
      variant: "RINGBALL_SEVENS",
      primaryPosition: "CENTRE_RINGER",
      otherPositions: [],
      dominantSide: "RIGHT",
      publicName: null,
    });
    expect(profile.headers.get("If-Match")).toBe('"1"');
    expect(screen.getByText("Shamim Nankya")).toBeTruthy();
    await waitFor(() => expect((screen.getByLabelText("Position (optional)") as HTMLSelectElement).value).toBe("CENTRE_RINGER"));
    fireEvent.change(screen.getByLabelText(/^Shirt number/), { target: { value: "15" } });
    fireEvent.click(screen.getByRole("button", { name: "Add player" }));

    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(sent(requests, "POST", createPath)[0]!.body).toMatchObject({
      personId: shamim.id,
      startDate: "2026-12-11",
      position: "CENTRE_RINGER",
      shirtNumber: "15",
      isLoan: false,
    });
  });

  it("splits a single word as a first name, and goes back to the search", async () => {
    open();
    await find("Shamim");
    fireEvent.click(await screen.findByRole("button", { name: "Add “Shamim” as a new person" }));
    await screen.findByRole("heading", { name: "Who are you adding?" });
    expect((screen.getByLabelText("First name") as HTMLInputElement).value).toBe("Shamim");
    expect((screen.getByLabelText("Last name") as HTMLInputElement).value).toBe("");

    fireEvent.click(screen.getByRole("button", { name: "Back to the search" }));
    const heading = await screen.findByRole("heading", { name: "Add player" });
    await waitFor(() => expect(document.activeElement).toBe(heading));
  });

  it("keeps the person when the profile fails, says what is left, and tries again", async () => {
    let round = 0;
    const requests = open({
      [`POST ${profilePath}`]: (): Answer =>
        ++round === 1 ? { status: 503, body: problem("PLATFORM_SERVICE_UNAVAILABLE", 503) } : { status: 201, body: withProfile },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));

    expect(await screen.findByText(/Shamim Nankya stays in the registry without an athlete profile/)).toBeTruthy();
    // Said in a status region that was there before the failure, so it is read out (pre-review 4, review #158 R2).
    expect(screen.getByRole("status", { name: "" }).textContent).toMatch(/stays in the registry without an athlete profile/);
    expect(screen.getByRole("link", { name: "Open Shamim Nankya's page" }).getAttribute("href")).toBe(
      `/t/kmsa/people/${shamim.id}`,
    );
    expect(sent(requests, "POST", "/api/admin/v1/people")).toHaveLength(1);

    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/)).toBeTruthy();
    // Never created twice.
    expect(sent(requests, "POST", "/api/admin/v1/people")).toHaveLength(1);
    expect(sent(requests, "POST", profilePath)).toHaveLength(2);
  });

  it("reads the person again after a concurrency conflict, so the next try sends their version", async () => {
    let round = 0;
    const requests = open({
      [`POST ${profilePath}`]: (): Answer =>
        ++round === 1 ? { status: 409, body: problem("PERSON_CONCURRENCY_CONFLICT", 409) } : { status: 201, body: withProfile },
      [`GET /api/admin/v1/people/${shamim.id}`]: { status: 200, body: { ...shamim, version: 3 } },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    await screen.findByText(/Shamim Nankya stays in the registry without an athlete profile/);
    await waitFor(() => expect(sent(requests, "GET", `/api/admin/v1/people/${shamim.id}`)).toHaveLength(1));

    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/);
    expect(sent(requests, "POST", profilePath)[1]!.headers.get("If-Match")).toBe('"3"');
  });

  it("goes on to the membership when the person read again already has the profile (an answer lost on the way)", async () => {
    let round = 0;
    const requests = open({
      [`POST ${profilePath}`]: (): Answer =>
        ++round === 1
          ? { status: 503, body: problem("PLATFORM_SERVICE_UNAVAILABLE", 503) }
          : { status: 409, body: problem("PERSON_CONCURRENCY_CONFLICT", 409) },
      [`GET /api/admin/v1/people/${shamim.id}`]: { status: 200, body: withProfile },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    await screen.findByText(/Shamim Nankya stays in the registry without an athlete profile/);
    fireEvent.click(screen.getByRole("button", { name: "Try again" }));

    expect(await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/)).toBeTruthy();
    expect(sent(requests, "POST", profilePath)).toHaveLength(2);
    await waitFor(() => expect((screen.getByLabelText("Position (optional)") as HTMLSelectElement).value).toBe("CENTRE_RINGER"));
  });

  it("goes on to the membership when the server says the profile already exists", async () => {
    const requests = open({
      [`POST ${profilePath}`]: { status: 409, body: problem("PERSON_ATHLETE_PROFILE_EXISTS", 409) },
      [`GET /api/admin/v1/people/${shamim.id}`]: { status: 200, body: withProfile },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    expect(await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/)).toBeTruthy();
    expect(sent(requests, "POST", profilePath)).toHaveLength(1);
  });

  it("says so when the person can't be read again", async () => {
    open({
      [`POST ${profilePath}`]: { status: 409, body: problem("PERSON_CONCURRENCY_CONFLICT", 409) },
      [`GET /api/admin/v1/people/${shamim.id}`]: { status: 503, body: problem("PLATFORM_SERVICE_UNAVAILABLE", 503) },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    expect((await screen.findByText(/Shamim Nankya couldn.t be read again/)).getAttribute("role")).toBe("alert");
    expect(screen.getByRole("button", { name: "Try again" })).toBeTruthy();
  });

  it("disables the button while the person is read again", async () => {
    let release: () => void = () => undefined;
    const held = new Promise<void>((resolve) => {
      release = resolve;
    });
    open({
      [`POST ${profilePath}`]: { status: 409, body: problem("PERSON_CONCURRENCY_CONFLICT", 409) },
      [`GET /api/admin/v1/people/${shamim.id}`]: { status: 200, body: { ...shamim, version: 3 } },
    });
    // The re-read waits until released.
    const answer = globalThis.fetch;
    vi.stubGlobal("fetch", async (request: Request) => {
      if (request.method === "GET" && new URL(request.url).pathname === `/api/admin/v1/people/${shamim.id}`) {
        await held;
      }
      return answer(request);
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    const busy = await screen.findByRole("button", { name: "Adding…" });
    await waitFor(() => expect(screen.getByText(/stays in the registry without an athlete profile/)).toBeTruthy());
    expect((busy as HTMLButtonElement).disabled).toBe(true);
    release();
    expect(((await screen.findByRole("button", { name: "Try again" })) as HTMLButtonElement).disabled).toBe(false);
  });

  it("says when the sport's positions can't be read, and adds the profile without one", async () => {
    const requests = open({
      "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 503, body: problem("PLATFORM_SERVICE_UNAVAILABLE", 503) },
    });
    await createShamim();
    expect((await screen.findByText(/The sport's positions couldn't be read/)).getAttribute("role")).toBe("alert");
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/);
    expect(sent(requests, "POST", profilePath)[0]!.body).toMatchObject({ primaryPosition: null });
  });

  it("says the positions are being read until the definition arrives", async () => {
    let release: () => void = () => undefined;
    const held = new Promise<void>((resolve) => {
      release = resolve;
    });
    open();
    // The definition is read once and cached (Add player and the profile step share it): held from the start.
    const answer = globalThis.fetch;
    vi.stubGlobal("fetch", async (request: Request) => {
      if (new URL(request.url).pathname === "/api/admin/v1/sports/RINGBALL_SEVENS") {
        await held;
      }
      return answer(request);
    });
    await createShamim();
    expect(screen.getByText("Reading the sport's positions…")).toBeTruthy();
    release();
    await waitFor(() => expect(screen.queryByText("Reading the sport's positions…")).toBeNull());
    expect(screen.getByRole("option", { name: "Centre ringer" })).toBeTruthy();
  });

  it("drops the words about the person quick-created once another is chosen", async () => {
    open({
      [`GET ${candidatesPath}`]: {
        status: 200,
        body: {
          items: [
            {
              person: {
                id: "0199a3f0-0000-7000-8000-0000000000c2",
                displayName: "Peter Ochieng",
                birthYear: 1998,
                ageStatus: "ADULT",
                status: "ACTIVE",
                profileStatus: "ACTIVE",
                primaryPosition: null,
              },
              current: [],
            },
          ],
          hasMore: false,
        },
      },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/);
    expect(screen.getByText(/Step 5 of 5/)).toBeTruthy();

    fireEvent.click(screen.getByRole("button", { name: "No one" }));
    await waitFor(() => expect(screen.queryByText(/Shamim Nankya is in the registry with an athlete profile/)).toBeNull());
    expect(screen.queryByText(/Step 5 of 5/)).toBeNull();
    await find("Peter");
    fireEvent.click(await screen.findByRole("button", { name: "Choose Peter Ochieng" }));
    expect(screen.queryByText(/Shamim Nankya is in the registry/)).toBeNull();
  });

  it("keeps the search's text when going back from quick-create", async () => {
    open();
    await find("Shamim Nankya");
    fireEvent.click(await screen.findByRole("button", { name: "Add “Shamim Nankya” as a new person" }));
    fireEvent.click(await screen.findByRole("button", { name: "Back to the search" }));
    expect(((await screen.findByLabelText("Find a person")) as HTMLInputElement).value).toBe("Shamim Nankya");
    expect(await screen.findByRole("button", { name: "Add “Shamim Nankya” as a new person" })).toBeTruthy();
  });

  it("drops the earlier re-read's failure when a new try fails otherwise", async () => {
    let round = 0;
    open({
      [`POST ${profilePath}`]: (): Answer =>
        ++round === 1
          ? { status: 409, body: problem("PERSON_CONCURRENCY_CONFLICT", 409) }
          : { status: 503, body: problem("PLATFORM_SERVICE_UNAVAILABLE", 503) },
      [`GET /api/admin/v1/people/${shamim.id}`]: { status: 503, body: problem("PLATFORM_SERVICE_UNAVAILABLE", 503) },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    expect(await screen.findByText(/Shamim Nankya couldn't be read again/)).toBeTruthy();

    fireEvent.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(round).toBe(2));
    await waitFor(() => expect(screen.queryByText(/Shamim Nankya couldn't be read again/)).toBeNull());
    expect(screen.getByText(/stays in the registry without an athlete profile/)).toBeTruthy();
  });

  it("says the positions aren't available without sport.read", async () => {
    open({}, registrar.filter((action) => action !== "sport.read"));
    await createShamim();
    expect(
      screen.getByText(
        "The sport's positions aren't available to you: add the profile without one, or choose it later on their page.",
      ),
    ).toBeTruthy();
  });

  it("still answers a taken number with its choice after quick-create", async () => {
    open({
      [`POST ${createPath}`]: {
        status: 409,
        body: problem("PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN", 409, {
          errors: [{ field: "shirtNumber", code: "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN" }],
          heldBy: { membershipId: "0199a3f0-0000-7000-8000-000000000b09", displayName: "John Ssekandi" },
        }),
      },
    });
    await createShamim();
    fireEvent.click(screen.getByRole("button", { name: "Add profile and continue" }));
    await screen.findByText(/Shamim Nankya is in the registry with an athlete profile/);
    fireEvent.change(screen.getByLabelText(/^Shirt number/), { target: { value: "9" } });
    fireEvent.click(screen.getByRole("button", { name: "Add player" }));
    expect(await screen.findByText(/John Ssekandi wears 9/)).toBeTruthy();
    expect(navigation.push).not.toHaveBeenCalled();
  });

  it.each([
    ["without person.create (the team manager)", registrar.filter((action) => action !== "person.create")],
    ["without athlete_profile.create", registrar.filter((action) => action !== "athlete_profile.create")],
  ])("isn't offered %s", async (_, capabilities) => {
    open({}, capabilities);
    await find("Shamim Nankya");
    expect(await screen.findByText(/No person found for/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: /as a new person/ })).toBeNull();
  });

  it("isn't offered for a past membership", async () => {
    open();
    fireEvent.click(await screen.findByLabelText("They no longer play here"));
    await find("Shamim Nankya");
    expect(await screen.findByText(/No person found for/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: /as a new person/ })).toBeNull();
  });
});
