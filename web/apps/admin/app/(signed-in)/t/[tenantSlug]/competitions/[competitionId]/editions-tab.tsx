"use client";

import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { StatusBadge } from "@/components/status-badge";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { humanizeCode } from "@/lib/codes";
import { formatDay } from "@/lib/entitlements";
import type { Competition, EditionSummary } from "../competitions-data";

/** An edition's dates: "6 Feb 2027 to 27 Nov 2027". */
export function editionDates(edition: Pick<EditionSummary, "startDate" | "endDate">): string {
  return `${formatDay(edition.startDate)} to ${formatDay(edition.endDate)}`;
}

const entryModes: Readonly<Record<EditionSummary["entryMode"], string>> = {
  REGISTRATION: "Registration",
  DIRECT: "Direct entry",
};

/**
 * Editions (S09 D21): every edition of the competition, the latest start first, with its dates, how teams enter and
 * its status. Each opens its dashboard once that exists (T6c); **New edition** comes with the wizard (T6b).
 */
export function EditionsTab({ competition }: Readonly<{ competition: Competition }>) {
  return (
    <ViewerSection title="Editions">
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
                      name={edition.label}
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
