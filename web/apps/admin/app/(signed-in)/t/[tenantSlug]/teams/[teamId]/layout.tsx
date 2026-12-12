"use client";

import { useParams } from "next/navigation";
import type { ReactNode } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { NotFoundView } from "@/components/status-page";
import { isApiProblem, isUnauthenticated } from "@/lib/api";
import { useTeamCapabilities } from "@/lib/capabilities";
import { ScopedCapabilitiesProvider, useTenantWorkspace } from "@/lib/tenant-workspace";

/**
 * A team's pages (S08 D20): they decide with the capabilities for this team, so a team manager, whose roles are held
 * at their team only, gets the team page and its controls, and a tenant-wide role gets what it gets anywhere. An
 * address whose team ID isn't one (the capabilities refuse it as a bad query) is "Page not found".
 */
export default function TeamLayout({ children }: Readonly<{ children: ReactNode }>) {
  const { teamId } = useParams<{ teamId: string }>();
  const { tenant } = useTenantWorkspace();
  const capabilities = useTeamCapabilities(tenant.tenantId, teamId);

  if (isApiProblem(capabilities.error) && capabilities.error.status === 400) {
    return <NotFoundView />;
  }
  if (!capabilities.data) {
    // A 401 is the guard's: it sends the user to sign in.
    return capabilities.isError && !isUnauthenticated(capabilities.error) ? (
      <ProblemAlert error={capabilities.error} />
    ) : (
      <Loading />
    );
  }

  const { actions, unavailable } = capabilities.data;
  return <ScopedCapabilitiesProvider value={{ actions, unavailable }}>{children}</ScopedCapabilitiesProvider>;
}
