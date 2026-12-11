// Registry → Teams → a team → Players → Add player (S08-T5a2; D3, D4, D6–D8, D20): the candidate search tells two
// people of one name apart by birth year and current team; the position starts from the athlete profile; the server's
// refusals come back as choices: **End it and add here** ends the membership in the way (`endCurrent`), a taken number
// asks for another or, when the team rules warn, **Use it anyway** (`shirtNumberReviewed`); a past membership takes its
// last day and reason, searches with `past=true` and is never offered a move.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { fakeApi, problem, renderWithQuery, type Answers, type RecordedRequest } from "@/test/render";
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
  "player_membership.read",
  "player_membership.create",
  "player_membership.candidates",
];
const createPath = `/api/admin/v1/teams/${meteors.id}/player-memberships`;
const candidatesPath = `/api/admin/v1/teams/${meteors.id}/player-candidates`;
const playersHref = `/t/kmsa/teams/${meteors.id}?tab=players`;

const otherTeam = (name: string, id: string) => ({
  id,
  name,
  slug: name.toLowerCase().replaceAll(" ", "-"),
  genderCategory: "MEN" as const,
  ageGroup: "SENIOR" as const,
  level: "FIRST" as const,
});
const kestrels = otherTeam("Kisaasi Kestrels FC", "0199a3f0-0000-7000-8000-0000000000d1");
const comets = otherTeam("Bukoto Comets FC", "0199a3f0-0000-7000-8000-0000000000d2");

function candidate(
  id: string,
  displayName: string,
  birthYear: number,
  current: Array<{ id: string; team: typeof kestrels; startDate: string }>,
  overrides: { profileStatus?: "ACTIVE" | "RETIRED" | null; primaryPosition?: string | null; status?: string } = {},
) {
  return {
    person: {
      id,
      displayName,
      birthYear,
      ageStatus: "ADULT",
      status: overrides.status ?? "ACTIVE",
      profileStatus: overrides.profileStatus === undefined ? "ACTIVE" : overrides.profileStatus,
      primaryPosition: overrides.primaryPosition === undefined ? "WING_RINGER" : overrides.primaryPosition,
    },
    current: current.map((membership) => ({ ...membership, isLoan: false, role: null })),
  };
}

const peterOchieng = candidate("0199a3f0-0000-7000-8000-0000000000c2", "Peter Ochieng", 1998, [
  { id: "0199a3f0-0000-7000-8000-000000000b01", team: kestrels, startDate: "2025-03-01" },
]);
const peterOkot = candidate(
  "0199a3f0-0000-7000-8000-0000000000c3",
  "Peter Ochieng Okot",
  1996,
  [{ id: "0199a3f0-0000-7000-8000-000000000b02", team: comets, startDate: "2024-07-01" }],
  { primaryPosition: "CENTRE_RINGER" },
);
const retired = candidate("0199a3f0-0000-7000-8000-0000000000c4", "Peter Ocen", 1990, [], { profileStatus: "RETIRED" });

/** The membership in the way, as a refusal names it (`current`). */
const atComets = {
  id: "0199a3f0-0000-7000-8000-000000000b02",
  team: comets,
  startDate: "2024-07-01",
  endDate: null,
  isLoan: false,
};
const created = { status: 201, body: { id: "0199a3f0-0000-7000-8000-000000000a09" } };

function open(answers: Answers = {}, capabilities: string[] = registrar) {
  const requests = fakeApi({
    ...teamAnswers(capabilities),
    [`GET /api/admin/v1/teams/${meteors.id}`]: { status: 200, body: meteors },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: ringball },
    [`GET ${candidatesPath}`]: { status: 200, body: { items: [peterOchieng, peterOkot, retired], hasMore: false } },
    ...answers,
  });
  renderWithQuery(
    <TenantWorkspaceLayout>
      <AddPlayerPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

/** Answers each create in turn (the last answer repeats). */
function creates(...answers: Array<{ status: number; body?: unknown }>) {
  let sent = 0;
  return () => answers[Math.min(sent++, answers.length - 1)]!;
}

const posts = (requests: RecordedRequest[]) =>
  requests.filter((request) => request.method === "POST" && request.path === createPath);

async function find(text: string) {
  fireEvent.change(await screen.findByLabelText(/^Find (a|another) person$/), { target: { value: text } });
}

async function choosePerson(name: string) {
  await find("Peter Ochieng");
  fireEvent.click(await screen.findByRole("button", { name: `Choose ${name}` }));
}

const submit = () => fireEvent.click(screen.getByRole("button", { name: "Add player" }));

// 9:00 in Kampala on 11 Dec 2026: the tenant's today.
beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true, now: new Date("2026-12-11T06:00:00Z") });
});

afterEach(() => {
  vi.useRealTimers();
  navigation.push.mockReset();
  cleanup();
  vi.unstubAllGlobals();
});

describe("Add player", () => {
  it("tells two people of one name apart by birth year and current team", async () => {
    const requests = open();
    await find("Peter Ochieng");
    expect(await screen.findByText("Born 1998 · Kisaasi Kestrels FC Senior Men since 1 Mar 2025")).toBeTruthy();
    expect(screen.getByText("Born 1996 · Bukoto Comets FC Senior Men since 1 Jul 2024")).toBeTruthy();
    const search = requests.find((request) => request.path === candidatesPath)!;
    expect(new URLSearchParams(search.search).get("q")).toBe("Peter Ochieng");
    expect(new URLSearchParams(search.search).get("past")).toBeNull();
  });

  it("can't choose someone whose athlete profile isn't active, and says why", async () => {
    open();
    await find("Peter Ochieng");
    const button = await screen.findByRole("button", { name: "Choose Peter Ocen" });
    expect((button as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByText("Their athlete profile for this sport is retired.")).toBeTruthy();
  });

  it("starts the position from the athlete profile, named from the definition, and says where they play now", async () => {
    open();
    await choosePerson("Peter Ochieng Okot");
    const position = screen.getByLabelText("Position (optional)") as HTMLSelectElement;
    await waitFor(() => expect(position.value).toBe("CENTRE_RINGER"));
    expect(within(position).getAllByRole("option").map((option) => option.textContent)).toEqual([
      "None",
      "Hoop guard",
      "Wing ringer",
      "Centre ringer",
    ]);
    expect(screen.getByText("Plays for Bukoto Comets FC Senior Men since 1 Jul 2024.")).toBeTruthy();
  });

  it("moves the position to the next person's profile unless the user picked one", async () => {
    open();
    await choosePerson("Peter Ochieng");
    const position = screen.getByLabelText("Position (optional)") as HTMLSelectElement;
    await waitFor(() => expect(position.value).toBe("WING_RINGER"));
    await choosePerson("Peter Ochieng Okot");
    await waitFor(() => expect(position.value).toBe("CENTRE_RINGER"));
    // Picked by the user: kept for whoever is chosen next.
    fireEvent.change(position, { target: { value: "HOOP_GUARD" } });
    await choosePerson("Peter Ochieng");
    expect(position.value).toBe("HOOP_GUARD");
  });

  it("starts the position from the profile when the sport's positions arrive after the choice", async () => {
    let release: (() => void) | undefined;
    open();
    // The definition waits until the test lets it through, so the person is chosen before the positions are read.
    const fetch = globalThis.fetch;
    vi.stubGlobal("fetch", (request: Request) =>
      new URL(request.url).pathname === "/api/admin/v1/sports/RINGBALL_SEVENS"
        ? new Promise<Response>((resolve) => (release = () => void fetch(request).then(resolve)))
        : fetch(request),
    );
    await choosePerson("Peter Ochieng Okot");
    const position = screen.getByLabelText("Position (optional)") as HTMLSelectElement;
    await waitFor(() => expect(release).toBeDefined());
    expect(position.value).toBe("");
    release!();
    await waitFor(() => expect(position.value).toBe("CENTRE_RINGER"));
  });

  it("asks who joins before sending anything", async () => {
    const requests = open();
    await screen.findByLabelText("Find a person");
    submit();
    expect(await screen.findByText("Find and choose the person who joins the team.")).toBeTruthy();
    expect(posts(requests)).toHaveLength(0);
  });

  it("adds a player from today with the position, number and loan, then returns to the Players tab", async () => {
    const requests = open({ [`POST ${createPath}`]: created });
    await choosePerson("Peter Ochieng");
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "15" } });
    fireEvent.click(screen.getByLabelText("On loan"));
    submit();
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(posts(requests)[0]!.body).toEqual({
      personId: peterOchieng.person.id,
      startDate: "2026-12-11",
      position: "WING_RINGER",
      shirtNumber: "15",
      isLoan: true,
      shirtNumberReviewed: false,
      endCurrent: null,
    });
  });

  it("says who wears a taken number, and sends the other number chosen", async () => {
    const holder = { membershipId: "0199a3f0-0000-7000-8000-000000000a01", displayName: "John Ssekandi" };
    const requests = open({
      [`POST ${createPath}`]: creates(
        { status: 409, body: problem("PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN", 409, { heldBy: holder, errors: [{ field: "shirtNumber", code: "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN" }] }) },
        created,
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "9" } });
    submit();
    expect(await screen.findByText("John Ssekandi wears 9. Choose another number, or none.")).toBeTruthy();
    // Refused, not a warning: no way to use it anyway.
    expect(screen.queryByRole("button", { name: "Use 9 anyway" })).toBeNull();
    expect(screen.queryByRole("alert", { name: /didn't work/ })).toBeNull();
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "15" } });
    submit();
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(posts(requests).map((request) => (request.body as { shirtNumber: string }).shirtNumber)).toEqual(["9", "15"]);
  });

  it("offers Use it anyway when the team rules warn, and sends shirtNumberReviewed", async () => {
    const holder = { membershipId: "0199a3f0-0000-7000-8000-000000000a01", displayName: "John Ssekandi" };
    const requests = open({
      [`POST ${createPath}`]: creates(
        { status: 422, body: problem("PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED", 422, { heldBy: holder }) },
        created,
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "9" } });
    submit();
    expect(await screen.findByText(/John Ssekandi wears 9\. Your team rules allow two players to wear it/)).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Use 9 anyway" }));
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(posts(requests).map((request) => (request.body as { shirtNumberReviewed: boolean }).shirtNumberReviewed)).toEqual([
      false,
      true,
    ]);
  });

  it("shows the membership in the way as a choice, and End it and add here ends it in the same step", async () => {
    const requests = open({
      [`POST ${createPath}`]: creates(
        { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
        created,
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "15" } });
    submit();
    const heading = await screen.findByRole("heading", { name: "Peter Ochieng Okot plays for Bukoto Comets FC Senior Men" });
    await waitFor(() => expect(document.activeElement).toBe(heading));
    const choice = within(heading.closest("section")!);
    expect(choice.getByText(/A member since 1 Jul 2024\./)).toBeTruthy();
    expect(choice.getByText(/End that membership the day before 11 Dec 2026 and add them here\?/)).toBeTruthy();
    // The reason is asked for; "Other" needs a note.
    fireEvent.click(choice.getByRole("button", { name: "End it and add here" }));
    expect(await choice.findByText("Choose why that membership ends.")).toBeTruthy();
    expect(document.activeElement).toBe(choice.getByLabelText("Why that membership ends"));
    fireEvent.change(choice.getByLabelText("Why that membership ends"), { target: { value: "OTHER" } });
    fireEvent.click(choice.getByRole("button", { name: "End it and add here" }));
    expect(await choice.findByText('Say why: "Other" needs a note.')).toBeTruthy();
    expect(document.activeElement).toBe(choice.getByLabelText("Note"));
    expect(posts(requests)).toHaveLength(1);
    expect(within(choice.getByLabelText("Why that membership ends")).getAllByRole("option").map((o) => o.textContent)).not.toContain(
      "Added in error",
    );

    fireEvent.change(choice.getByLabelText("Why that membership ends"), { target: { value: "TRANSFERRED_OUT" } });
    fireEvent.click(choice.getByRole("button", { name: "End it and add here" }));
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(posts(requests)[1]!.body).toEqual({
      personId: peterOkot.person.id,
      startDate: "2026-12-11",
      position: "CENTRE_RINGER",
      shirtNumber: "15",
      isLoan: false,
      shirtNumberReviewed: false,
      endCurrent: { membershipId: atComets.id, endReason: "TRANSFERRED_OUT", note: null },
    });
  });

  it("explains another membership in the way of the move beside its choice", async () => {
    const ended = {
      ...atComets,
      id: "0199a3f0-0000-7000-8000-000000000b03",
      team: kestrels,
      startDate: "2026-11-01",
      endDate: "2026-11-30",
    };
    open({
      [`POST ${createPath}`]: creates(
        { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
        { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: ended }) },
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    submit();
    fireEvent.change(await screen.findByLabelText("Why that membership ends"), { target: { value: "RELEASED" } });
    fireEvent.click(screen.getByRole("button", { name: "End it and add here" }));
    expect(
      await screen.findByText(
        "Peter Ochieng Okot played for Kisaasi Kestrels FC Senior Men on these days (from 1 Nov 2026 to 30 Nov 2026). Change the days, or end or correct that membership first.",
      ),
    ).toBeTruthy();
  });

  it("gives the focus to the first day when the user keeps the other membership", async () => {
    open({
      [`POST ${createPath}`]: { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
    });
    await choosePerson("Peter Ochieng Okot");
    submit();
    fireEvent.click(await screen.findByRole("button", { name: "Keep it" }));
    await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText("First day")));
  });

  it("drops a move that no longer applies and says so, so the next save adds without it", async () => {
    const holder = { membershipId: "0199a3f0-0000-7000-8000-000000000a01", displayName: "John Ssekandi" };
    const requests = open({
      [`POST ${createPath}`]: creates(
        { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
        { status: 409, body: problem("PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN", 409, { heldBy: holder }) },
        {
          status: 422,
          body: problem("PLAYER_MEMBERSHIP_END_CURRENT_INVALID", 422, {
            detail: "endCurrent names no membership in the way of this one: send it only with the membership a conflict named.",
            errors: [{ field: "endCurrent.membershipId", code: "PLAYER_MEMBERSHIP_END_CURRENT_INVALID" }],
          }),
        },
        created,
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "9" } });
    submit();
    fireEvent.change(await screen.findByLabelText("Why that membership ends"), { target: { value: "RELEASED" } });
    fireEvent.click(screen.getByRole("button", { name: "End it and add here" }));
    expect(await screen.findByText("John Ssekandi wears 9. Choose another number, or none.")).toBeTruthy();
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "15" } });
    submit();
    expect(await screen.findByText("That membership is no longer in the way")).toBeTruthy();
    expect(screen.queryByText(/endCurrent names no membership/)).toBeNull();
    expect(screen.queryByRole("button", { name: "End it and add here" })).toBeNull();
    submit();
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(posts(requests).map((request) => (request.body as { endCurrent: unknown }).endCurrent)).toEqual([
      null,
      { membershipId: atComets.id, endReason: "RELEASED", note: null },
      { membershipId: atComets.id, endReason: "RELEASED", note: null },
      null,
    ]);
  });

  it("drops the move when the loan flag changes: the conflict was for the other flag", async () => {
    const requests = open({
      [`POST ${createPath}`]: creates(
        { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
        created,
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    submit();
    fireEvent.change(await screen.findByLabelText("Why that membership ends"), { target: { value: "RELEASED" } });
    fireEvent.click(screen.getByLabelText("On loan"));
    await waitFor(() => expect(screen.queryByRole("button", { name: "End it and add here" })).toBeNull());
    submit();
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(posts(requests)[1]!.body).toMatchObject({ isLoan: true, endCurrent: null });
  });

  it("sends one request when Add player is pressed twice", async () => {
    let answer: ((value: Response) => void) | undefined;
    let sent = 0;
    open({ [`POST ${createPath}`]: created });
    await choosePerson("Peter Ochieng");
    // The create waits until the test answers it, so the second press comes while it is on its way.
    const fetch = globalThis.fetch;
    vi.stubGlobal("fetch", (request: Request) => {
      if (request.method !== "POST") {
        return fetch(request);
      }
      sent++;
      return new Promise<Response>((resolve) => (answer = resolve));
    });
    submit();
    submit();
    await waitFor(() => expect(answer).toBeDefined());
    // Validation is promise work only, so a task later both presses have reached the send, while the create waits.
    await new Promise((resolve) => setTimeout(resolve, 0));
    answer!(new Response(JSON.stringify(created.body), { status: 201, headers: { "Content-Type": "application/json" } }));
    await waitFor(() => expect(navigation.push).toHaveBeenCalledTimes(1));
    expect(sent).toBe(1);
  });

  it("records only past players for a disbanded team", async () => {
    const requests = open({ [`GET /api/admin/v1/teams/${meteors.id}`]: { status: 200, body: { ...meteors, status: "DISBANDED" } } });
    const pastOnly = (await screen.findByLabelText("They no longer play here")) as HTMLButtonElement;
    expect(pastOnly.getAttribute("aria-checked") ?? pastOnly.getAttribute("data-state")).toMatch(/true|checked/);
    expect(pastOnly.disabled).toBe(true);
    expect(screen.getByText("Mutundwe Meteors FC is disbanded: only a past membership can be recorded.")).toBeTruthy();
    expect(screen.getByLabelText("Last day as a member")).toBeTruthy();
    await find("Peter");
    await screen.findByRole("button", { name: "Choose Peter Ocen" });
    const search = requests.filter((request) => request.path === candidatesPath).at(-1)!;
    expect(new URLSearchParams(search.search).get("past")).toBe("true");
  });

  it("keeps both memberships when the user keeps the other one", async () => {
    const requests = open({
      [`POST ${createPath}`]: { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
    });
    await choosePerson("Peter Ochieng Okot");
    submit();
    fireEvent.click(await screen.findByRole("button", { name: "Keep it" }));
    await waitFor(() => expect(screen.queryByRole("button", { name: "End it and add here" })).toBeNull());
    expect(posts(requests)).toHaveLength(1);
    expect(navigation.push).not.toHaveBeenCalled();
  });

  it("keeps the move chosen when the number is then refused, and sends both decisions", async () => {
    const holder = { membershipId: "0199a3f0-0000-7000-8000-000000000a01", displayName: "John Ssekandi" };
    const requests = open({
      [`POST ${createPath}`]: creates(
        { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
        { status: 422, body: problem("PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED", 422, { heldBy: holder }) },
        created,
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    fireEvent.change(screen.getByLabelText("Shirt number (optional)"), { target: { value: "9" } });
    submit();
    fireEvent.change(await screen.findByLabelText("Why that membership ends"), { target: { value: "RELEASED" } });
    fireEvent.click(screen.getByRole("button", { name: "End it and add here" }));
    // The move chosen is said: the next save ends that membership (review #157 R2).
    expect(
      await screen.findByText("Chosen: that membership ends on 10 Dec 2026 (Released). Adding Peter Ochieng Okot ends it."),
    ).toBeTruthy();
    fireEvent.click(await screen.findByRole("button", { name: "Use 9 anyway" }));
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
    expect(posts(requests)[2]!.body).toMatchObject({
      shirtNumberReviewed: true,
      endCurrent: { membershipId: atComets.id, endReason: "RELEASED", note: null },
    });
  });

  it("says when the user can't end the membership in the way, and doesn't send that move again", async () => {
    const requests = open({
      [`POST ${createPath}`]: creates(
        { status: 409, body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: atComets }) },
        { status: 403, body: problem("AUTH_FORBIDDEN", 403) },
      ),
    });
    await choosePerson("Peter Ochieng Okot");
    submit();
    fireEvent.change(await screen.findByLabelText("Why that membership ends"), { target: { value: "RELEASED" } });
    fireEvent.click(screen.getByRole("button", { name: "End it and add here" }));
    expect(
      await screen.findByText(
        "You can't change the players of Bukoto Comets FC Senior Men. Ask someone who manages that team to end the membership, then add Peter Ochieng Okot here.",
      ),
    ).toBeTruthy();
    expect(navigation.push).not.toHaveBeenCalled();
    // Neither button sends the refused move again (review #157 R3).
    expect((screen.getByRole("button", { name: "End it and add here" }) as HTMLButtonElement).disabled).toBe(true);
    submit();
    await waitFor(() => expect(posts(requests)).toHaveLength(3));
    expect((posts(requests)[2]!.body as { endCurrent: unknown }).endCurrent).toBeNull();
  });

  it("explains a membership of this team on the same days, without offering a move", async () => {
    open({
      [`POST ${createPath}`]: {
        status: 409,
        body: problem("PLAYER_MEMBERSHIP_EXISTS", 409, {
          current: { ...atComets, team: { ...meteors, id: meteors.id } },
          errors: [{ field: "personId", code: "PLAYER_MEMBERSHIP_EXISTS" }],
        }),
      },
    });
    await choosePerson("Peter Ochieng Okot");
    submit();
    expect(
      await screen.findByText(
        "Peter Ochieng Okot is already a member of Mutundwe Meteors FC Senior Men on these days (since 1 Jul 2024). Change the days, or end or correct that membership first.",
      ),
    ).toBeTruthy();
    expect(screen.queryByRole("button", { name: "End it and add here" })).toBeNull();
  });

  describe("a past membership", () => {
    it("searches anyone, asks for the last day and reason, and sends them without a move", async () => {
      const requests = open({ [`POST ${createPath}`]: created });
      fireEvent.click(await screen.findByLabelText("They no longer play here"));
      await choosePerson("Peter Ocen");
      const search = requests.filter((request) => request.path === candidatesPath).at(-1)!;
      expect(new URLSearchParams(search.search).get("past")).toBe("true");

      fireEvent.change(screen.getByLabelText("First day as a member"), { target: { value: "2024-01-01" } });
      submit();
      expect(await screen.findByText("Give their last day as a member.")).toBeTruthy();
      expect(screen.getByText("Choose why the membership ended.")).toBeTruthy();
      expect(within(screen.getByLabelText("Why it ended")).queryByRole("option", { name: "Added in error" })).toBeNull();
      fireEvent.change(screen.getByLabelText("Last day as a member"), { target: { value: "2024-12-31" } });
      fireEvent.change(screen.getByLabelText("Why it ended"), { target: { value: "RELEASED" } });
      submit();
      await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(playersHref));
      expect(posts(requests)[0]!.body).toEqual({
        personId: retired.person.id,
        startDate: "2024-01-01",
        position: "WING_RINGER",
        shirtNumber: null,
        isLoan: false,
        shirtNumberReviewed: false,
        endDate: "2024-12-31",
        endReason: "RELEASED",
        endNote: null,
      });
    });

    it("explains a clash instead of offering to end the other membership", async () => {
      open({
        [`POST ${createPath}`]: {
          status: 409,
          body: problem("PLAYER_MEMBERSHIP_CONFLICT", 409, { current: { ...atComets, endDate: "2025-06-30" } }),
        },
      });
      fireEvent.click(await screen.findByLabelText("They no longer play here"));
      await choosePerson("Peter Ochieng Okot");
      fireEvent.change(screen.getByLabelText("First day as a member"), { target: { value: "2025-01-01" } });
      fireEvent.change(screen.getByLabelText("Last day as a member"), { target: { value: "2025-05-31" } });
      fireEvent.change(screen.getByLabelText("Why it ended"), { target: { value: "RELEASED" } });
      submit();
      expect(
        await screen.findByText(
          "Peter Ochieng Okot played for Bukoto Comets FC Senior Men on these days (from 1 Jul 2024 to 30 Jun 2025). Change the days, or end or correct that membership first.",
        ),
      ).toBeTruthy();
      expect(screen.queryByRole("button", { name: "End it and add here" })).toBeNull();
    });
  });

  it("can't be opened without the create and the candidate search", async () => {
    open({}, registrar.filter((action) => action !== "player_membership.create"));
    expect(await screen.findByText(/can't open this page/i)).toBeTruthy();
  });
});
