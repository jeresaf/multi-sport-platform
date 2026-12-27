"use client";

import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { ForbiddenView } from "@/components/status-page";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { fixturePolicyActions, useFixturePolicy } from "./fixture-rules-data";
import { FixtureRulesForm } from "./fixture-rules-form";

/** Settings → Fixture rules (S10 D11, D23): read with `fixture_policy.read`, changed with `fixture_policy.update`. */
export default function FixtureRulesPage() {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const policy = useFixturePolicy();

  if (!can(fixturePolicyActions.read)) {
    return <ForbiddenView />;
  }

  return (
    <section className="grid max-w-2xl gap-6">
      <header className="grid gap-1">
        <h1 className="text-2xl font-semibold">Fixture rules</h1>
        <p className="text-muted-foreground">How close together {tenant.displayName} lets fixtures be.</p>
      </header>
      {policy.isPending ? <Loading /> : null}
      {policy.isError ? <ProblemAlert error={policy.error} /> : null}
      {policy.data ? (
        <FixtureRulesForm
          policy={policy.data}
          editable={can(fixturePolicyActions.update)}
          unavailable={unavailable(fixturePolicyActions.update)}
          onReload={() => void policy.refetch()}
        />
      ) : null}
    </section>
  );
}
