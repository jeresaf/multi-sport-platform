// What the user may do in the workspace on screen (docs/architecture/authorization.md, "UI behaviour"): the screens
// hide what the capabilities don't allow; the server still refuses it.
import { useQuery } from "@tanstack/react-query";
import { api, call, tenantApi } from "./api";

export function useTenantCapabilities(tenantId: string, enabled: boolean) {
  return useQuery({
    queryKey: ["capabilities", "tenant", tenantId],
    queryFn: () => call(tenantApi(tenantId).GET("/api/admin/v1/me/capabilities")),
    enabled,
  });
}

/**
 * The actions the user may perform on one team (S08 D20): the tenant-wide ones and those their roles at the team grant
 * (a team manager's). Under the tenant's key, so whatever refreshes the tenant's capabilities refreshes these too.
 */
export function useTeamCapabilities(tenantId: string, teamId: string) {
  return useQuery({
    queryKey: ["capabilities", "tenant", tenantId, "TEAM", teamId],
    queryFn: () =>
      call(
        tenantApi(tenantId).GET("/api/admin/v1/me/capabilities", {
          params: { query: { scopeType: "TEAM", scopeId: teamId } },
        }),
      ),
  });
}

/**
 * The actions the user may perform on one competition (S09 D21): the tenant-wide ones and those their roles at the
 * competition grant (a competition manager's). Under the tenant's key, as a team's.
 */
export function useCompetitionCapabilities(tenantId: string, competitionId: string) {
  return useQuery({
    queryKey: ["capabilities", "tenant", tenantId, "COMPETITION", competitionId],
    queryFn: () =>
      call(
        tenantApi(tenantId).GET("/api/admin/v1/me/capabilities", {
          params: { query: { scopeType: "COMPETITION", scopeId: competitionId } },
        }),
      ),
  });
}

export function usePlatformCapabilities(enabled: boolean) {
  return useQuery({
    queryKey: ["capabilities", "platform"],
    queryFn: () => call(api.GET("/api/platform/v1/me/capabilities")),
    enabled,
  });
}

/** A suspended or archived tenant's status and why; the server answers whoever holds `tenant.access.read`. */
export function useTenantAccess(tenantId: string, enabled: boolean) {
  return useQuery({
    queryKey: ["tenant-access", tenantId],
    queryFn: () => call(tenantApi(tenantId).GET("/api/admin/v1/tenant/access")),
    enabled,
  });
}
