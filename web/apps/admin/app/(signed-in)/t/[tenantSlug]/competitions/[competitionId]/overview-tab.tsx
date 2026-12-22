"use client";

import Link from "next/link";
import { Facts, ViewerSection } from "@/components/viewer/facts";
import { humanizeCode } from "@/lib/codes";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useSportVariants } from "../../sports/sports-data";
import type { Competition } from "../competitions-data";

const linkClass = "break-words text-primary underline-offset-4 hover:underline";

/**
 * Overview (S09 D21): what the competition is (name, short name, sport named from its definition, the slug its public
 * pages will use) and who governs it, with that organisation's status when it isn't active (it is named whatever its
 * status now), then its description.
 */
export function OverviewTab({ competition }: Readonly<{ competition: Competition }>) {
  const { tenant, canTenantWide } = useTenantWorkspace();
  const sports = useSportVariants();
  const sport =
    sports.data?.items.find((item) => item.variant === competition.variant)?.name ?? humanizeCode(competition.variant);
  const governing = competition.governingOrganisation;
  const governingName =
    governing === null
      ? "None"
      : governing.status === "ACTIVE"
        ? governing.displayName
        : `${governing.displayName} (${humanizeCode(governing.status).toLowerCase()})`;

  return (
    <>
      <ViewerSection title="Competition">
        <Facts
          items={[
            ["Name", competition.name],
            ["Short name", competition.shortName ?? "None"],
            ["Sport", sport],
            ["Slug", competition.slug],
            [
              "Governing organisation",
              governing !== null && canTenantWide("organisation.read") ? (
                <Link href={`${tenantPath(tenant.slug)}/organisations/${governing.id}`} className={linkClass}>
                  {governingName}
                </Link>
              ) : (
                governingName
              ),
            ],
          ]}
        />
      </ViewerSection>
      <ViewerSection title="Description">
        {competition.description ? (
          <p className="whitespace-pre-line break-words">{competition.description}</p>
        ) : (
          <p className="text-muted-foreground">None</p>
        )}
      </ViewerSection>
    </>
  );
}
