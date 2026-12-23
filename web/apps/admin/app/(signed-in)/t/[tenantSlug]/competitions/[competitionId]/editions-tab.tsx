"use client";

import { Button } from "@msp/ui/components/button";
import { Plus } from "lucide-react";
import Link from "next/link";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { humanizeCode } from "@/lib/codes";
import { formatDay } from "@/lib/entitlements";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { newEditionAction, newEditionClosedNote, type Competition, type EditionSummary } from "../competitions-data";

/** An edition's dates: "6 Feb 2027 to 27 Nov 2027". */
export function editionDates(edition: Pick<EditionSummary, "startDate" | "endDate">): string {
  return `${formatDay(edition.startDate)} to ${formatDay(edition.endDate)}`;
}

export const entryModes: Readonly<Record<EditionSummary["entryMode"], string>> = {
  REGISTRATION: "Registration",
  DIRECT: "Direct entry",
};

/**
 * Editions (S09 D21): every edition of the competition, the latest start first, with its dates, how teams enter and
 * its status. Each opens its dashboard (T6c1) for whoever reads editions. **New edition** (T6b2) opens the wizard with this
 * competition chosen, for whoever holds `edition.create` here; only an active competition takes one.
 */
export function EditionsTab({ competition }: Readonly<{ competition: Competition }>) {
  const { tenant, can } = useTenantWorkspace();
  const editionHref = (id: string) => `${tenantPath(tenant.slug)}/competitions/${competition.id}/editions/${id}`;
  return (
    <ViewerSection title="Editions">
      <NewEdition competition={competition} />
      {competition.editions.length === 0 ? (
        <p className="text-muted-foreground">{competition.name} has no edition yet.</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Edition</TableHead>
              <TableHead className={wide}>Dates</TableHead>
              <TableHead className={wide}>Entry</TableHead>
              <TableHead className={wide}>Status</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {competition.editions.map((edition) => {
              const dates = editionDates(edition);
              const entry = entryModes[edition.entryMode];
              return (
                <TableRow key={edition.id}>
                  <TableHead scope="row" className="h-auto py-2 align-top whitespace-normal">
                    <RowName
                      name={
                        can("edition.read") ? (
                          <Link
                            href={editionHref(edition.id)}
                            className="break-words text-primary underline-offset-4 hover:underline"
                          >
                            {edition.label}
                          </Link>
                        ) : (
                          edition.label
                        )
                      }
                      details={[
                        ["Dates", dates],
                        ["Entry", entry],
                        ["Status", humanizeCode(edition.status)],
                      ]}
                    />
                  </TableHead>
                  <TableCell className={wide}>{dates}</TableCell>
                  <TableCell className={wide}>{entry}</TableCell>
                  <TableCell className={wide}>
                    <StatusBadge status={edition.status} />
                  </TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      )}
    </ViewerSection>
  );
}

const newEditionNoteId = "new-edition-note";

/** New edition, disabled with the reason on a read-only tenant or for a competition that isn't active; none for a viewer. */
function NewEdition({ competition }: Readonly<{ competition: Competition }>) {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const refusal = can(newEditionAction) ? null : unavailable(newEditionAction);
  if (!can(newEditionAction) && refusal === null) {
    return null;
  }
  const closed = refusal === null ? newEditionClosedNote(competition) : null;
  const label = (
    <>
      <Plus aria-hidden="true" />
      New edition
    </>
  );
  return (
    <div className="grid justify-items-start gap-2">
      {refusal === null && closed === null ? (
        <Button asChild>
          <Link href={`${tenantPath(tenant.slug)}/competitions/${competition.id}/editions/new`}>{label}</Link>
        </Button>
      ) : (
        <Button disabled aria-describedby={newEditionNoteId}>
          {label}
        </Button>
      )}
      {refusal !== null ? <UnavailableNote id={newEditionNoteId} reason={refusal} /> : null}
      {closed !== null ? (
        <p id={newEditionNoteId} className="text-sm text-muted-foreground">
          {closed}
        </p>
      ) : null}
    </div>
  );
}
