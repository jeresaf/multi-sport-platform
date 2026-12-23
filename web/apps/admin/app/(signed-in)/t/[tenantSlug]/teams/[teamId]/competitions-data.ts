// A team's competitions (S09 D7, D21), the team's door: its registrations by edition with their roster, the editions
// whose registration is open, registering (a draft, then submitted), and submitting or withdrawing a registration from
// the version shown. A change marks the team's entries and open editions stale.
import type { components } from "@msp/api-client";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { call } from "@/lib/api";
import { ifMatch } from "@/lib/concurrency";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import type { RegistrationStatus } from "../../competitions/[competitionId]/editions/registration-data";
import { teamEntriesQueryKey } from "../../competitions/[competitionId]/editions/roster-editor-data";

type Schemas = components["schemas"];
export type CompetitionEntry = Schemas["CompetitionEntryResponse"];
export type OpenEdition = Schemas["OpenEditionResponse"];
export type TeamDoorEdition = Schemas["TeamDoorEditionResponse"];
type Registration = Schemas["RegistrationResponse"];

function openEditionsQueryKey(tenantId: string, teamId: string) {
  return ["team-open-editions", tenantId, teamId] as const;
}

/** The team's registrations, whatever their status, newest first; an entrant's with its roster. */
export function useCompetitionEntries(teamId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: teamEntriesQueryKey(tenant.tenantId, teamId),
    queryFn: () =>
      call(client.GET("/api/admin/v1/teams/{teamId}/competition-entries", { params: { path: { teamId } } })),
    enabled: can("registration.read"),
  });
}

/** Editions of the team's sport whose registration is open, each with the team's registration there (or null). */
export function useOpenEditions(teamId: string) {
  const { tenant, client, can } = useTenantWorkspace();
  return useQuery({
    queryKey: openEditionsQueryKey(tenant.tenantId, teamId),
    queryFn: () => call(client.GET("/api/admin/v1/teams/{teamId}/open-editions", { params: { path: { teamId } } })),
    enabled: can("registration.read"),
  });
}

function useTeamEntriesChanged(teamId: string) {
  const { tenant } = useTenantWorkspace();
  const queryClient = useQueryClient();
  return () => {
    void queryClient.invalidateQueries({ queryKey: teamEntriesQueryKey(tenant.tenantId, teamId) });
    void queryClient.invalidateQueries({ queryKey: openEditionsQueryKey(tenant.tenantId, teamId) });
  };
}

/** What registering gave: the registration, and why submitting it was refused when it stayed a draft. */
export type Registered = { registration: Registration; submitRefusal: unknown };

/**
 * Registers the team for an edition (D21): the API makes a draft, which is then submitted for the competition's
 * decision. When the submit is refused (registration just closed, say), the draft stays and is said; it can be
 * submitted from its row later.
 */
export function useRegisterTeam(teamId: string) {
  const { client } = useTenantWorkspace();
  const changed = useTeamEntriesChanged(teamId);
  return useMutation({
    mutationFn: async ({ editionId, note }: { editionId: string; note: string | null }): Promise<Registered> => {
      const draft = await call(
        client.POST("/api/admin/v1/teams/{teamId}/registrations", { params: { path: { teamId } }, body: { editionId, note } }),
      );
      try {
        const submitted = await call(
          client.POST("/api/admin/v1/teams/{teamId}/registrations/{registrationId}/submit", {
            params: { path: { teamId, registrationId: draft.id }, header: ifMatch(draft.version) },
          }),
        );
        return { registration: submitted, submitRefusal: null };
      } catch (error) {
        return { registration: draft, submitRefusal: error };
      }
    },
    onSettled: changed,
  });
}

export type TeamRegistrationMove = "submit" | "withdraw";

/** The moves the team's door offers on a registration (state-machines.md, Registration): none in a cancelled edition. */
export function teamMovesFrom(
  entry: { status: RegistrationStatus; edition: Pick<TeamDoorEdition, "status"> },
): TeamRegistrationMove[] {
  if (entry.edition.status === "CANCELLED") {
    return [];
  }
  const moves: TeamRegistrationMove[] = [];
  if (entry.status === "DRAFT" && entry.edition.status === "REGISTRATION_OPEN") {
    moves.push("submit");
  }
  if (["DRAFT", "SUBMITTED", "WAITLISTED", "APPROVED"].includes(entry.status)) {
    moves.push("withdraw");
  }
  return moves;
}

export const teamMoveActions: Readonly<Record<TeamRegistrationMove, string>> = {
  submit: "registration.submit",
  withdraw: "registration.withdraw",
};

/** What a move does, in words, for its dialog. */
export function teamMoveDescription(entry: Pick<CompetitionEntry, "status">, move: TeamRegistrationMove, team: string): string {
  if (move === "submit") {
    return `The competition then approves ${team}'s registration, puts it on the waiting list or rejects it.`;
  }
  return entry.status === "APPROVED"
    ? `${team} leaves the edition as an entrant: its roster stays as it is. The team can apply again while registration is open.`
    : `${team}'s registration is withdrawn. The team can apply again while registration is open.`;
}

/** Submits or withdraws a registration from the version the row showed (`If-Match`). */
export function useMoveTeamRegistration(teamId: string, opened: Pick<CompetitionEntry, "id" | "version">) {
  const { client } = useTenantWorkspace();
  const changed = useTeamEntriesChanged(teamId);
  return useMutation({
    mutationFn: (move: TeamRegistrationMove) => {
      const params = { path: { teamId, registrationId: opened.id }, header: ifMatch(opened.version) };
      return move === "submit"
        ? call(client.POST("/api/admin/v1/teams/{teamId}/registrations/{registrationId}/submit", { params }))
        : call(client.POST("/api/admin/v1/teams/{teamId}/registrations/{registrationId}/withdraw", { params }));
    },
    onSettled: changed,
  });
}

/** Reads the team's entries and open editions again (after a conflict). */
export function useReloadTeamEntries(teamId: string) {
  return useTeamEntriesChanged(teamId);
}
