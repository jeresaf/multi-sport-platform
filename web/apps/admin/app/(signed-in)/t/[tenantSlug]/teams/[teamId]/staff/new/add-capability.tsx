"use client";

// Add staff's **Add capability** (S08 D10; owner, T5b2 plan): the person's staff capability dialog (S06 D12) with the
// refused role filled in. The person is read first, so the change is based on their current version: their active
// staff profile gains the role, or, without a staff profile, a new one holds it. A staff profile that isn't active
// (inactive or retired) isn't changed here: adding a role wouldn't let them hold it (default 3), so its page is named.
import { Button } from "@msp/ui/components/button";
import Link from "next/link";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { humanizeCode } from "@/lib/codes";
import { CapabilityDialog } from "../../../../people/[personId]/capability-dialog";
import { isOpen } from "../../../../people/[personId]/profile-data";
import { useSportLabels } from "../../../../people/[personId]/sport-labels";
import { usePerson } from "../../../../people/people-data";
import { useTenantSports } from "../../../../settings/sports/sports-settings-data";

export function AddCapability({
  personId,
  variant,
  role,
  personHref,
  onClose,
  onAdded,
}: Readonly<{
  personId: string;
  variant: string;
  role: string;
  personHref: string | null;
  onClose: () => void;
  /** The capability is saved: the caller saves the assignment again. */
  onAdded: () => void;
}>) {
  const person = usePerson(personId, true);
  const tenantSports = useTenantSports();
  const sports = (tenantSports.data?.variants ?? [])
    .filter((sport) => sport.enabled)
    .map(({ variant: code, name }) => ({ variant: code, name }));
  const profile = person.data?.staffProfiles.find(isOpen);
  const labels = useSportLabels([
    variant,
    ...(profile?.capabilities.map((capability) => capability.variant) ?? []),
    ...sports.map((sport) => sport.variant),
  ]);

  if (person.isError || tenantSports.isError) {
    return (
      <div className="grid gap-2">
        <ProblemAlert error={person.error ?? tenantSports.error} />
        <div>
          <Button type="button" variant="outline" onClick={onClose}>
            Close
          </Button>
        </div>
      </div>
    );
  }
  if (!person.data || !tenantSports.data) {
    return <Loading />;
  }
  if (profile && profile.status !== "ACTIVE") {
    return (
      <p role="alert" className="rounded-md border bg-muted p-3 text-sm">
        {`${person.data.displayName}'s staff profile is ${humanizeCode(profile.status).toLowerCase()}: make it active on their page, then add them here.`}
        {personHref ? (
          <>
            {" "}
            <Link href={personHref} className="text-primary underline-offset-4 hover:underline">
              Open their page
            </Link>
          </>
        ) : null}
      </p>
    );
  }
  return (
    <CapabilityDialog
      kind="STAFF"
      person={person.data}
      profile={profile}
      sports={sports}
      labels={labels}
      addRole={{ variant, role }}
      onOpenChange={(open) => !open && onClose()}
      onSaved={onAdded}
    />
  );
}
