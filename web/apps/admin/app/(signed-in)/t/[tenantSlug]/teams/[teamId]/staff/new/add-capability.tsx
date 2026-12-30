"use client";

// Add staff's **Add capability** (S08 D10; owner, T5b2 plan): the person's staff capability dialog (S06 D12) with the
// refused role filled in. The person is read first, so the change is based on their current version: their active
// staff profile gains the role, or, without a staff profile, a new one holds it. A staff profile that isn't active
// (inactive or retired) isn't changed here: adding a role wouldn't let them hold it (default 3), so its page is named.
// Shown in Add staff's capability section, after the button that opened it (kept, so the dialog gives the focus back
// to it); when the person can't be given the role here, `onUnavailable` lets the section drop the button.
import { Button } from "@msp/ui/components/button";
import Link from "next/link";
import { useEffect } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { unread } from "@/components/refresh-alert";
import { humanizeCode } from "@/lib/codes";
import { CapabilityDialog } from "../../../../people/[personId]/capability-dialog";
import { isOpen } from "../../../../people/[personId]/profile-data";
import { useSportLabels } from "../../../../people/[personId]/sport-labels";
import { usePerson, type Person } from "../../../../people/people-data";
import { useTenantSports } from "../../../../settings/sports/sports-settings-data";

export function AddCapability({
  personId,
  variant,
  role,
  personHref,
  onUnavailable,
  onClose,
  onAdded,
}: Readonly<{
  personId: string;
  variant: string;
  role: string;
  personHref: string | null;
  /** The person's staff profile isn't active: the role can't be added here (default 3). */
  onUnavailable: () => void;
  onClose: () => void;
  /** The capability is saved (its announcement and the person it answered): the caller saves the assignment again. */
  onAdded: (announcement: string, saved: Person) => void;
}>) {
  const person = usePerson(personId, true);
  const tenantSports = useTenantSports();
  const sports = (tenantSports.data?.variants ?? [])
    .filter((sport) => sport.enabled)
    .map(({ variant: code, name }) => ({ variant: code, name }));
  const profile = person.data?.staffProfiles.find(isOpen);
  const inactive = profile !== undefined && profile.status !== "ACTIVE";
  useEffect(() => {
    if (inactive) {
      onUnavailable();
    }
  }, [inactive, onUnavailable]);
  const labels = useSportLabels([
    variant,
    ...(profile?.capabilities.map((capability) => capability.variant) ?? []),
    ...sports.map((sport) => sport.variant),
  ]);

  // Not a read that fails behind the dialog: what is chosen in it would be lost.
  const failed = unread([person, tenantSports]);
  if (failed) {
    return (
      <div className="grid gap-2">
        <ProblemAlert error={failed.error} />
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
  if (profile && inactive) {
    return (
      <p role="alert" className="text-sm">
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
    <>
      {/* The dialog's own submit stops here: through React's tree it would also submit Add staff's form, portal or not. */}
      <div onSubmit={(event) => event.stopPropagation()}>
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
      </div>
    </>
  );
}
