"use client";

import { useParams } from "next/navigation";
import type { ReactNode } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { NotFoundView } from "@/components/status-page";
import { isApiProblem, isUnauthenticated } from "@/lib/api";
import { useCompetitionCapabilities } from "@/lib/capabilities";
import { ScopedCapabilitiesProvider, useTenantWorkspace } from "@/lib/tenant-workspace";

/**
 * A competition's pages (S09 D21): they decide with the capabilities for this competition, as a team's pages do, so a
 * competition manager, whose roles are held at their competition only, gets its page and its controls, and a
 * tenant-wide role gets what it gets anywhere. An address whose competition ID isn't one (the capabilities refuse it as
 * a bad query) is "Page not found".
 */
export default function CompetitionLayout({ children }: Readonly<{ children: ReactNode }>) {
  const { competitionId } = useParams<{ competitionId: string }>();
  const { tenant } = useTenantWorkspace();
  const capabilities = useCompetitionCapabilities(tenant.tenantId, competitionId);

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
