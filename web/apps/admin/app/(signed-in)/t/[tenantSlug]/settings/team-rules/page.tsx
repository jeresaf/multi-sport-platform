"use client";

import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView } from "@/components/status-page";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { teamPolicyActions, useTeamPolicy } from "./team-rules-data";
import { TeamRulesForm } from "./team-rules-form";

/** Settings → Team rules (S08 D11, D20): read with `team_policy.read`, changed with `team_policy.update`. */
export default function TeamRulesPage() {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const policy = useTeamPolicy();

  if (!can(teamPolicyActions.read)) {
    return <ForbiddenView />;
  }

  return (
    <section className="grid max-w-2xl gap-6">
      <header className="grid gap-1">
        <h1 className="text-2xl font-semibold">Team rules</h1>
        <p className="text-muted-foreground">How {tenant.displayName} adds players to teams.</p>
      </header>
      {policy.isPending ? <Loading /> : null}
      {policy.isError ? <ProblemAlert error={policy.error} /> : null}
      {policy.data ? (
        <TeamRulesForm
          policy={policy.data}
          editable={can(teamPolicyActions.update)}
          unavailable={unavailable(teamPolicyActions.update)}
          onReload={() => void policy.refetch()}
        />
      ) : null}
    </section>
  );
}
