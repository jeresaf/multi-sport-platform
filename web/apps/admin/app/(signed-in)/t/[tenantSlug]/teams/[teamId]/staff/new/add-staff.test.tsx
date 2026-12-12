// Registry → Teams → a team → Staff → Add staff (S08-T5b2; D3, D10, D17, D20): the role first, named by the definition,
// then the people who hold it (birth year and current roles tell two people of one name apart); a registrar may widen
// the search to anyone with a staff role in the sport and, refused with `STAFF_ASSIGNMENT_CAPABILITY_REQUIRED`, add the
// capability (the person's dialog with the role filled in), after which the assignment is saved again; the same open
// role twice is said on the role; a past assignment takes its last day and reason and searches with `past=true`.
import { cleanup, fireEvent, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { denis, john } from "@/test/people";
import { fakeApi, problem, renderWithQuery, type Answers, type RecordedRequest } from "@/test/render";
import { ringball } from "@/test/sport-definitions";
import { meteors, team, teamAnswers, tenantSports } from "@/test/teams";
import TenantWorkspaceLayout from "../../../../layout";
import AddStaffPage from "./page";

const navigation = vi.hoisted(() => ({ push: vi.fn(), teamId: "" }));

vi.mock("next/navigation", () => ({
  useParams: () => ({ tenantSlug: "kmsa", teamId: navigation.teamId }),
  usePathname: () => `/t/kmsa/teams/${navigation.teamId}/staff/new`,
  useSearchParams: () => new URLSearchParams(),
  useRouter: () => ({ replace: vi.fn(), push: navigation.push }),
}));

const teamManager = [
  "team.read",
  "sport.read",
  "tenant.settings.read",
  "staff_assignment.read",
  "staff_assignment.create",
  "staff_assignment.candidates",
];
const registrar = [...teamManager, "person.read", "tenant.sport.read", "staff_profile.create", "staff_profile.update"];
const createPath = `/api/admin/v1/teams/${meteors.id}/staff-assignments`;
const candidatesPath = `/api/admin/v1/teams/${meteors.id}/staff-candidates`;
const staffHref = `/t/kmsa/teams/${meteors.id}?tab=staff`;
// Labels the codes' words can't give: a role named "Equipment steward" read the definition (AR-29).
const definition = {
  ...ringball,
  staffRoles: [
    { code: "HEAD_COACH", label: "Lead trainer" },
    { code: "KIT_KEEPER", label: "Equipment steward" },
  ],
};
const kestrels = {
  id: "0199a3f0-0000-7000-8000-0000000000d1",
  name: "Kisaasi Kestrels FC",
  slug: "kisaasi-kestrels-fc",
  genderCategory: "MEN" as const,
  ageGroup: "SENIOR" as const,
  level: "FIRST" as const,
};

function candidate(
  { id, displayName, birthYear }: { id: string; displayName: string; birthYear: number | null },
  current: Array<{ id: string; role: string; startDate: string }>,
  profileStatus: "ACTIVE" | "INACTIVE" | "RETIRED" | null = "ACTIVE",
) {
  return {
    person: { id, displayName, birthYear, ageStatus: "ADULT", status: "ACTIVE", profileStatus, primaryPosition: null },
    current: current.map((assignment) => ({ ...assignment, team: kestrels, isLoan: null })),
  };
}

const opoka = candidate(denis, [{ id: "0199a3f0-0000-7000-8000-000000000c11", role: "HEAD_COACH", startDate: "2025-02-01" }]);
const ssekandi = candidate(john, []);
const retired = candidate({ id: "0199a3f0-0000-7000-8000-0000000000c9", displayName: "Denis Okello", birthYear: 1970 }, [], "RETIRED");
const created = { status: 201, body: { id: "0199a3f0-0000-7000-8000-000000000c21" } };

function open(answers: Answers = {}, capabilities: string[] = registrar, shown = meteors, beforeRender?: () => void) {
  navigation.teamId = shown.id;
  const requests = fakeApi({
    ...teamAnswers(capabilities),
    [`GET /api/admin/v1/teams/${shown.id}`]: { status: 200, body: shown },
    "GET /api/admin/v1/sports/RINGBALL_SEVENS": { status: 200, body: definition },
    "GET /api/admin/v1/tenant/sports": tenantSports(),
    [`GET /api/admin/v1/teams/${shown.id}/staff-candidates`]: {
      status: 200,
      body: { items: [opoka, ssekandi, retired], hasMore: false },
    },
    ...answers,
  });
  beforeRender?.();
  renderWithQuery(
    <TenantWorkspaceLayout>
      <AddStaffPage />
    </TenantWorkspaceLayout>,
  );
  return requests;
}

/** Answers each request in turn (the last answer repeats). */
function inTurn(...answers: Array<{ status: number; body?: unknown }>) {
  let sent = 0;
  return () => answers[Math.min(sent++, answers.length - 1)]!;
}

const sent = (requests: RecordedRequest[], method: string, path: string) =>
  requests.filter((request) => request.method === method && request.path === path);
const searches = (requests: RecordedRequest[]) =>
  sent(requests, "GET", candidatesPath).map((request) => new URLSearchParams(request.search));

async function chooseRole(label: string) {
  fireEvent.change(await screen.findByLabelText("Role"), {
    target: { value: definition.staffRoles.find((role) => role.label === label)!.code },
  });
}

async function choosePerson(name: string) {
  fireEvent.change(await screen.findByLabelText(/^Find (a|another) person$/), { target: { value: "Denis" } });
  fireEvent.click(await screen.findByRole("button", { name: `Choose ${name}` }));
}

const submit = () => fireEvent.click(screen.getByRole("button", { name: "Add staff" }));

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

describe("Add staff", () => {
  it("names the roles by the definition and searches only once one is chosen, for that role", async () => {
    const requests = open();
    const role = (await screen.findByLabelText("Role")) as HTMLSelectElement;
    await waitFor(() => expect(within(role).getByRole("option", { name: "Equipment steward" })).toBeTruthy());
    expect(screen.getByText(/Choose the role first/)).toBeTruthy();
    expect(screen.queryByLabelText(/^Find (a|another) person$/)).toBeNull();

    await chooseRole("Equipment steward");
    fireEvent.change(await screen.findByLabelText("Find a person"), { target: { value: "Denis" } });
    expect(await screen.findByText("Born 1991 · Lead trainer, Kisaasi Kestrels FC Senior Men since 1 Feb 2025")).toBeTruthy();
    expect(screen.getByText("Born 1998 · No current staff role")).toBeTruthy();
    const [query] = searches(requests);
    expect(query?.get("q")).toBe("Denis");
    expect(query?.get("role")).toBe("KIT_KEEPER");
    expect(query?.get("past")).toBeNull();
  });

  it("can't choose someone whose staff profile isn't active, and says why", async () => {
    open();
    await chooseRole("Lead trainer");
    fireEvent.change(await screen.findByLabelText("Find a person"), { target: { value: "Denis" } });
    expect(await screen.findByText(/Their staff profile is retired: make it active on their page first\./)).toBeTruthy();
    expect((screen.getByRole("button", { name: "Choose Denis Okello" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("adds a current assignment and returns to the Staff tab", async () => {
    const requests = open({ [`POST ${createPath}`]: created });
    await chooseRole("Lead trainer");
    await choosePerson("Denis Opoka");
    submit();
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(staffHref));
    expect(sent(requests, "POST", createPath)[0]?.body).toEqual({
      personId: denis.id,
      role: "HEAD_COACH",
      startDate: "2026-12-11",
    });
  });

  it("sends one create for two quick clicks", async () => {
    const requests = open({ [`POST ${createPath}`]: created });
    await chooseRole("Lead trainer");
    await choosePerson("Denis Opoka");
    submit();
    submit();
    await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(staffHref));
    expect(sent(requests, "POST", createPath)).toHaveLength(1);
  });

  it("asks for the role and the person before sending", async () => {
    const requests = open();
    await screen.findByLabelText("Role");
    submit();
    expect(await screen.findByText("Choose the role they hold.")).toBeTruthy();
    expect(screen.getByText("Find and choose the person who joins the staff.")).toBeTruthy();
    expect(sent(requests, "POST", createPath)).toHaveLength(0);
  });

  it("lets a registrar widen the search to anyone with a staff role in the sport", async () => {
    const requests = open();
    await chooseRole("Equipment steward");
    fireEvent.click(await screen.findByLabelText("Include people with another staff role in this sport"));
    fireEvent.change(await screen.findByLabelText("Find a person"), { target: { value: "Denis" } });
    await screen.findByRole("button", { name: "Choose Denis Opoka" });
    const query = searches(requests).at(-1)!;
    expect(query.get("role")).toBeNull();
    expect(query.get("q")).toBe("Denis");
  });

  it("says the same open role on the role field", async () => {
    open({
      [`POST ${createPath}`]: {
        status: 409,
        body: problem("STAFF_ASSIGNMENT_EXISTS", 409, {
          errors: [{ field: "role", code: "STAFF_ASSIGNMENT_EXISTS" }],
          current: { id: "0199a3f0-0000-7000-8000-000000000c11", role: "HEAD_COACH", startDate: "2025-02-01", endDate: null },
        }),
      },
    });
    await chooseRole("Lead trainer");
    await choosePerson("Denis Opoka");
    submit();
    expect(
      await screen.findByText(
        "Denis Opoka is already Lead trainer of Mutundwe Meteors FC since 1 Feb 2025. Choose another role, or end that assignment first.",
      ),
    ).toBeTruthy();
    await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText("Role")));
    expect(screen.queryByRole("alert", { name: /STAFF_ASSIGNMENT_EXISTS/ })).toBeNull();
  });

  describe("Add capability", () => {
    const refused = {
      status: 422,
      body: problem("STAFF_ASSIGNMENT_CAPABILITY_REQUIRED", 422, {
        errors: [{ field: "personId", code: "STAFF_ASSIGNMENT_CAPABILITY_REQUIRED" }],
      }),
    };
    const profilePath = `/api/admin/v1/people/${denis.id}/staff-profiles/${denis.staffProfiles[0]!.id}`;

    it("adds the role to the person's staff profile, then adds them to the staff", async () => {
      const requests = open({
        [`POST ${createPath}`]: inTurn(refused, created),
        [`GET /api/admin/v1/people/${denis.id}`]: { status: 200, body: denis },
        [`PUT ${profilePath}`]: { status: 200, body: { ...denis, version: 8 } },
      });
      await chooseRole("Equipment steward");
      fireEvent.click(await screen.findByLabelText("Include people with another staff role in this sport"));
      await choosePerson("Denis Opoka");
      submit();

      expect(await screen.findByRole("heading", { name: "Denis Opoka doesn't hold Equipment steward for Ringball sevens" })).toBeTruthy();
      fireEvent.click(screen.getByRole("button", { name: "Add capability" }));
      const dialog = within(await screen.findByRole("dialog"));
      expect(dialog.getByText(/Adds Equipment steward for Ringball sevens/)).toBeTruthy();
      await waitFor(() => expect((dialog.getByLabelText("Role", { selector: "#capability-1-role" }) as HTMLSelectElement).value).toBe("KIT_KEEPER"));
      fireEvent.click(dialog.getByRole("button", { name: "Save profile" }));

      await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(staffHref));
      const put = sent(requests, "PUT", profilePath)[0]!;
      expect(put.headers.get("If-Match")).toBe('"7"');
      expect(put.body).toEqual({
        capabilities: [
          { variant: "RINGBALL_SEVENS", role: "HEAD_COACH", qualification: "Level 1 coaching certificate" },
          { variant: "RINGBALL_SEVENS", role: "KIT_KEEPER", qualification: null },
        ],
      });
      const posts = sent(requests, "POST", createPath);
      expect(posts).toHaveLength(2);
      expect(posts[1]!.body).toEqual(posts[0]!.body);
    });

    it("creates a staff profile holding the role for someone without one", async () => {
      const requests = open({
        [`POST ${createPath}`]: inTurn(refused, created),
        [`GET /api/admin/v1/people/${john.id}`]: { status: 200, body: john },
        [`POST /api/admin/v1/people/${john.id}/staff-profiles`]: { status: 201, body: { ...john, version: 8 } },
      });
      await chooseRole("Equipment steward");
      fireEvent.click(await screen.findByLabelText("Include people with another staff role in this sport"));
      await choosePerson("John Ssekandi");
      submit();
      fireEvent.click(await screen.findByRole("button", { name: "Add capability" }));
      const dialog = within(await screen.findByRole("dialog"));
      fireEvent.click(await dialog.findByRole("button", { name: "Add profile" }));

      await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(staffHref));
      expect(sent(requests, "POST", `/api/admin/v1/people/${john.id}/staff-profiles`)[0]!.body).toEqual({
        capabilities: [{ variant: "RINGBALL_SEVENS", role: "KIT_KEEPER", qualification: null }],
      });
    });

    it("names the person's page instead when their staff profile isn't active", async () => {
      const inactive = { ...denis, staffProfiles: [{ ...denis.staffProfiles[0]!, status: "INACTIVE" as const }] };
      const requests = open({
        [`POST ${createPath}`]: refused,
        [`GET /api/admin/v1/people/${denis.id}`]: { status: 200, body: inactive },
      });
      await chooseRole("Equipment steward");
      await choosePerson("Denis Opoka");
      submit();
      fireEvent.click(await screen.findByRole("button", { name: "Add capability" }));
      expect(await screen.findByText(/Denis Opoka's staff profile is inactive: make it active on their page/)).toBeTruthy();
      expect(screen.queryByRole("dialog")).toBeNull();
      expect(screen.queryByRole("button", { name: "Add capability" })).toBeNull();
      expect(screen.queryByText(/Add it to their profile, and they are added to the staff\./)).toBeNull();
      expect(screen.getByRole("link", { name: "Open their page" }).getAttribute("href")).toBe(`/t/kmsa/people/${denis.id}`);
      expect(sent(requests, "POST", createPath)).toHaveLength(1);
    });

    it("focuses the refusal, and a cancelled dialog changes nothing and gives the focus back", async () => {
      const requests = open({
        [`POST ${createPath}`]: refused,
        [`GET /api/admin/v1/people/${denis.id}`]: { status: 200, body: denis },
      });
      await chooseRole("Equipment steward");
      await choosePerson("Denis Opoka");
      submit();
      const heading = await screen.findByRole("heading", { name: /doesn't hold Equipment steward/ });
      await waitFor(() => expect(document.activeElement).toBe(heading));
      const add = screen.getByRole("button", { name: "Add capability" });
      add.focus();
      fireEvent.click(add);
      const dialog = within(await screen.findByRole("dialog"));
      fireEvent.click(await dialog.findByRole("button", { name: "Cancel" }));
      await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
      await waitFor(() => expect(document.activeElement).toBe(screen.getByRole("button", { name: "Add capability" })));
      expect(sent(requests, "PUT", profilePath)).toHaveLength(0);
      expect(sent(requests, "POST", createPath)).toHaveLength(1);
    });

    it("keeps saying the capability was added when the save that follows is refused", async () => {
      open({
        [`POST ${createPath}`]: inTurn(refused, {
          status: 409,
          body: problem("STAFF_ASSIGNMENT_EXISTS", 409, {
            errors: [{ field: "role", code: "STAFF_ASSIGNMENT_EXISTS" }],
            current: { id: "0199a3f0-0000-7000-8000-000000000c12", role: "KIT_KEEPER", startDate: "2026-03-01", endDate: "2026-12-10" },
          }),
        }),
        [`GET /api/admin/v1/people/${denis.id}`]: { status: 200, body: denis },
        [`PUT ${profilePath}`]: { status: 200, body: { ...denis, version: 8 } },
      });
      await chooseRole("Equipment steward");
      await choosePerson("Denis Opoka");
      submit();
      fireEvent.click(await screen.findByRole("button", { name: "Add capability" }));
      fireEvent.click(await within(await screen.findByRole("dialog")).findByRole("button", { name: "Save profile" }));
      expect(
        await screen.findByText(
          "Denis Opoka was Equipment steward of Mutundwe Meteors FC from 1 Mar 2026 to 10 Dec 2026. Change the days, or mark that assignment as added in error first.",
        ),
      ).toBeTruthy();
      expect(screen.getByText("The staff profile is saved.")).toBeTruthy();
      expect(navigation.push).not.toHaveBeenCalled();
    });

    it("focuses the refusal of the save that follows, once the section is gone", async () => {
      open({
        [`POST ${createPath}`]: inTurn(refused, { status: 500, body: problem("PLATFORM_UNEXPECTED_ERROR", 500) }),
        [`GET /api/admin/v1/people/${denis.id}`]: { status: 200, body: denis },
        [`PUT ${profilePath}`]: { status: 200, body: { ...denis, version: 8 } },
      });
      await chooseRole("Equipment steward");
      await choosePerson("Denis Opoka");
      submit();
      fireEvent.click(await screen.findByRole("button", { name: "Add capability" }));
      fireEvent.click(await within(await screen.findByRole("dialog")).findByRole("button", { name: "Save profile" }));
      const alert = await screen.findByText(/PLATFORM_UNEXPECTED_ERROR|went wrong|unexpected/i);
      await waitFor(() => {
        const focused = document.activeElement!;
        expect(focused).not.toBe(document.body);
        expect(focused.contains(alert)).toBe(true);
      });
      expect(screen.getByText("The staff profile is saved.")).toBeTruthy();
    });

    it("focuses the person's search when the save that follows is refused on the person", async () => {
      open({
        [`POST ${createPath}`]: inTurn(refused, {
          status: 422,
          body: problem("STAFF_ASSIGNMENT_PERSON_UNAVAILABLE", 422, {
            detail: "Only an active person can join a team's staff.",
            errors: [{ field: "personId", code: "STAFF_ASSIGNMENT_PERSON_UNAVAILABLE" }],
          }),
        }),
        [`GET /api/admin/v1/people/${denis.id}`]: { status: 200, body: denis },
        [`PUT ${profilePath}`]: { status: 200, body: { ...denis, version: 8 } },
      });
      await chooseRole("Equipment steward");
      await choosePerson("Denis Opoka");
      submit();
      fireEvent.click(await screen.findByRole("button", { name: "Add capability" }));
      fireEvent.click(await within(await screen.findByRole("dialog")).findByRole("button", { name: "Save profile" }));
      expect(await screen.findByText("Only an active person can join a team's staff.")).toBeTruthy();
      await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText("Find another person")));
    });

    it("focuses the field the save that follows is refused on", async () => {
      open({
        [`POST ${createPath}`]: inTurn(refused, {
          status: 422,
          body: problem("STAFF_ASSIGNMENT_START_IN_FUTURE", 422, {
            detail: "The first day can't be after today.",
            errors: [{ field: "startDate", code: "STAFF_ASSIGNMENT_START_IN_FUTURE" }],
          }),
        }),
        [`GET /api/admin/v1/people/${denis.id}`]: { status: 200, body: denis },
        [`PUT ${profilePath}`]: { status: 200, body: { ...denis, version: 8 } },
      });
      await chooseRole("Equipment steward");
      await choosePerson("Denis Opoka");
      submit();
      fireEvent.click(await screen.findByRole("button", { name: "Add capability" }));
      fireEvent.click(await within(await screen.findByRole("dialog")).findByRole("button", { name: "Save profile" }));
      expect(await screen.findByText("The first day can't be after today.")).toBeTruthy();
      await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText("First day")));
    });

    it("gives neither the wider search nor Add capability without all three of its actions", async () => {
      open({ [`POST ${createPath}`]: refused }, [...teamManager, "person.read", "staff_profile.update"]);
      await chooseRole("Equipment steward");
      expect(screen.queryByLabelText("Include people with another staff role in this sport")).toBeNull();
      await choosePerson("Denis Opoka");
      submit();
      expect(await screen.findByText(/Ask someone who manages people to add it, then add them here\./)).toBeTruthy();
      expect(screen.queryByRole("button", { name: "Add capability" })).toBeNull();
      expect(screen.getByRole("link", { name: "Open their page" })).toBeTruthy();
    });

    it("keeps the person when the role changes, and the refusal goes", async () => {
      const requests = open({ [`POST ${createPath}`]: inTurn(refused, created) });
      await chooseRole("Equipment steward");
      await choosePerson("Denis Opoka");
      submit();
      await screen.findByRole("button", { name: "Add capability" });
      await chooseRole("Lead trainer");
      expect(screen.queryByRole("button", { name: "Add capability" })).toBeNull();
      submit();
      await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(staffHref));
      const [first, second] = sent(requests, "POST", createPath);
      expect(second!.body).toEqual({ ...(first!.body as object), role: "HEAD_COACH" });
    });

    it("gives a team manager neither the wider search nor Add capability", async () => {
      open({ [`POST ${createPath}`]: refused }, teamManager);
      await chooseRole("Equipment steward");
      expect(screen.queryByLabelText("Include people with another staff role in this sport")).toBeNull();
      await choosePerson("Denis Opoka");
      submit();
      expect(await screen.findByText(/Ask someone who manages people to add it, then add them here\./)).toBeTruthy();
      expect(screen.queryByRole("button", { name: "Add capability" })).toBeNull();
      expect(screen.queryByRole("link", { name: "Open their page" })).toBeNull();
    });
  });

  describe("a past assignment", () => {
    it("searches anyone and sends the last day, reason and note", async () => {
      const requests = open({ [`POST ${createPath}`]: created });
      await chooseRole("Lead trainer");
      fireEvent.click(screen.getByLabelText("They no longer work here"));
      expect(screen.queryByLabelText("Include people with another staff role in this sport")).toBeNull();
      await choosePerson("Denis Okello");
      fireEvent.change(screen.getByLabelText("First day in the role"), { target: { value: "2020-01-01" } });
      fireEvent.change(screen.getByLabelText("Last day in the role"), { target: { value: "2023-12-31" } });
      const reason = screen.getByLabelText("Why it ended") as HTMLSelectElement;
      expect(within(reason).queryByRole("option", { name: "Loan returned" })).toBeNull();
      expect(within(reason).queryByRole("option", { name: "Added in error" })).toBeNull();
      fireEvent.change(reason, { target: { value: "OTHER" } });
      submit();
      expect(await screen.findByText('Say why: "Other" needs a note.')).toBeTruthy();
      fireEvent.change(screen.getByLabelText("Note"), { target: { value: "Moved to another association" } });
      submit();

      await waitFor(() => expect(navigation.push).toHaveBeenCalledWith(staffHref));
      expect(searches(requests).at(-1)!.get("past")).toBe("true");
      expect(searches(requests).at(-1)!.get("role")).toBeNull();
      expect(sent(requests, "POST", createPath)[0]!.body).toEqual({
        personId: retired.person.id,
        role: "HEAD_COACH",
        startDate: "2020-01-01",
        endDate: "2023-12-31",
        endReason: "OTHER",
        endNote: "Moved to another association",
      });
    });

    it("is the only choice on a disbanded team", async () => {
      open({}, registrar, team({ status: "DISBANDED" }));
      const past = (await screen.findByLabelText("They no longer work here")) as HTMLInputElement;
      expect(past.getAttribute("aria-checked") ?? String(past.checked)).toBe("true");
      expect(past.hasAttribute("disabled")).toBe(true);
      expect(screen.getByText(/is disbanded: only a past assignment can be recorded\./)).toBeTruthy();
    });
  });

  it("says it reads the roles until the definition is read", async () => {
    let release = () => {};
    const held = new Promise<void>((resolve) => {
      release = resolve;
    });
    // The definition's answer waits until released: the select says the roles are being read meanwhile.
    open({}, registrar, meteors, () => {
      const answer = globalThis.fetch;
      vi.stubGlobal("fetch", async (request: Request) => {
        if (new URL(request.url).pathname === "/api/admin/v1/sports/RINGBALL_SEVENS") {
          await held;
        }
        return answer(request);
      });
    });
    const role = (await screen.findByLabelText("Role")) as HTMLSelectElement;
    expect(role.disabled).toBe(true);
    expect(within(role).getByRole("option", { name: "Reading the sport's staff roles…" })).toBeTruthy();
    release();
    await waitFor(() => expect(role.disabled).toBe(false));
    expect(within(role).getByRole("option", { name: "Equipment steward" })).toBeTruthy();
  });

  it("is the only choice on an archived team", async () => {
    open({}, registrar, team({ status: "ARCHIVED" }));
    const past = await screen.findByLabelText("They no longer work here");
    expect(past.getAttribute("aria-checked")).toBe("true");
    expect(past.hasAttribute("disabled")).toBe(true);
    expect(screen.getByText(/is archived: only a past assignment can be recorded\./)).toBeTruthy();
  });

  it("is forbidden without the create", async () => {
    open({}, teamManager.filter((action) => action !== "staff_assignment.create"));
    expect(await screen.findByText(/can't open this page/i)).toBeTruthy();
  });
});
