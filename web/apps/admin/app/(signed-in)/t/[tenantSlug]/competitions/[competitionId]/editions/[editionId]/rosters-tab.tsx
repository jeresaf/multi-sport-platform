"use client";

// An edition's **Rosters** tab (S09 D9, D11, D21): one row per entrant's roster with its team (linking to the roster's
// page), status, active entries and how many are eligible, conditional, not eligible, overridden or not checked yet.
// **Lock all approved rosters** locks every approved roster at once (`edition.rosters.lock`). A read-only tenant, an
// archived competition or a cancelled edition disables it with the reason; a viewer reads.
import { Button } from "@msp/ui/components/button";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { Lock } from "lucide-react";
import Link from "next/link";
import { useRef, useState } from "react";
import { ActionDialog } from "@/components/action-dialog";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { editionsClosedNote, type Competition } from "../../../competitions-data";
import type { Edition } from "../edition-data";
import { registrationStatusWords } from "../registration-data";
import { lockableCount, useLockAllRosters, useRosters, type RosterSummary } from "../roster-data";

const noteId = "rosters-note";
const lockAllAction = "edition.rosters.lock";

/** A roster's eligibility counts in words: only the counts that aren't zero. */
export function eligibilitySummary(counts: RosterSummary["eligibility"]): string {
  const parts = [
    [counts.eligible, "eligible"],
    [counts.conditional, "conditional"],
    [counts.ineligible, "not eligible"],
    [counts.overridden, "overridden"],
    [counts.notEvaluated, "not checked yet"],
  ] as const;
  const said = parts.filter(([count]) => count > 0).map(([count, words]) => `${count} ${words}`);
  return said.length === 0 ? "No entries" : said.join(", ");
}

const entriesWords = (count: number) => (count === 1 ? "1 entry" : `${count} entries`);

export function RostersTab({
  edition,
  competition,
}: Readonly<{ edition: Edition; competition: Pick<Competition, "name" | "status"> | undefined }>) {
  const { tenant, can, unavailable } = useTenantWorkspace();
  const rosters = useRosters(edition);
  const lockAll = useLockAllRosters(edition);
  const [confirming, setConfirming] = useState(false);
  // A ref: the dialog closes with the handlers of its last render, before the answer.
  const locked = useRef(false);
  const [announcement, setAnnouncement] = useState("");

  const closed =
    (competition ? editionsClosedNote(competition) : null) ??
    (edition.status === "CANCELLED" ? "The edition is cancelled: its rosters stay as they are." : null);
  const refusal = can(lockAllAction) ? null : unavailable(lockAllAction);
  const note = refusal ?? closed;
  const loaded = competition !== undefined;
  const items = rosters.data?.items ?? [];
  const lockable = lockableCount(items);
  const offered = can(lockAllAction) || refusal !== null;
  const held = can(lockAllAction) && loaded && closed === null && lockable > 0;
  const rosterHref = (roster: RosterSummary) =>
    `${tenantPath(tenant.slug)}/competitions/${edition.competitionId}/editions/${edition.id}/rosters/${roster.id}`;

  return (
    <>
      <p role="status" className="sr-only">
        {announcement}
      </p>
      {note ? (
        refusal ? (
          <UnavailableNote id={noteId} reason={refusal} />
        ) : (
          <p id={noteId} className="text-sm text-muted-foreground">
            {note}
          </p>
        )
      ) : null}
      {offered && rosters.isSuccess && items.length > 0 ? (
        <div className="grid gap-1">
          <Button
            variant="outline"
            className="w-fit"
            onClick={() => setConfirming(true)}
            {...(held ? {} : { disabled: true, "aria-describedby": note ? noteId : "rosters-lock-all-hint" })}
          >
            <Lock aria-hidden="true" />
            Lock all approved rosters
          </Button>
          <p id="rosters-lock-all-hint" className="text-sm text-muted-foreground">
            {lockable === 0
              ? "No roster is approved yet."
              : lockable === 1
                ? "1 roster is approved and can be locked."
                : `${lockable} rosters are approved and can be locked.`}
          </p>
        </div>
      ) : null}

      {rosters.isPending ? <Loading /> : null}
      {rosters.isError ? <ProblemAlert error={rosters.error} /> : null}
      {rosters.isSuccess ? (
        <ViewerSection title={`Rosters (${items.length})`} headingId="rosters-list">
          {items.length === 0 ? (
            <p className="text-muted-foreground">No rosters yet: each entrant gets one when its registration is approved.</p>
          ) : (
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>Team</TableHead>
                  <TableHead className={wide}>Status</TableHead>
                  <TableHead className={wide}>Entries</TableHead>
                  <TableHead className={wide}>Eligibility</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {items.map((roster) => {
                  const removed = roster.registrationStatus !== "APPROVED";
                  const status = (
                    <span className="flex flex-wrap items-center gap-1">
                      <StatusBadge status={roster.status} />
                      {removed ? (
                        <span className="text-sm text-muted-foreground">
                          Entrant {registrationStatusWords[roster.registrationStatus].toLowerCase()}
                        </span>
                      ) : null}
                    </span>
                  );
                  const eligibility = eligibilitySummary(roster.eligibility);
                  return (
                    <TableRow key={roster.id}>
                      <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                        <RowName
                          name={
                            <Link href={rosterHref(roster)} className="break-words text-primary underline-offset-4 hover:underline">
                              {roster.team.name}
                            </Link>
                          }
                          details={[
                            ["Status", status],
                            ["Entries", entriesWords(roster.activeEntries)],
                            ["Eligibility", eligibility],
                          ]}
                        />
                      </TableHead>
                      <TableCell className={wide}>{status}</TableCell>
                      <TableCell className={wide}>{entriesWords(roster.activeEntries)}</TableCell>
                      <TableCell className={`${wide} max-w-80 whitespace-normal`}>{eligibility}</TableCell>
                    </TableRow>
                  );
                })}
              </TableBody>
            </Table>
          )}
        </ViewerSection>
      ) : null}

      {confirming ? (
        <ActionDialog
          open
          onOpenChange={(value) => {
            if (!value) {
              setConfirming(false);
              lockAll.reset();
            }
          }}
          title={`Lock all approved rosters: ${edition.label}`}
          description={`${lockable === 1 ? "1 approved roster is" : `${lockable} approved rosters are`} locked and checked again. Rosters that aren't approved stay as they are. A locked roster takes no change until it is reopened with a reason.`}
          confirmLabel="Lock all"
          pending={lockAll.isPending}
          error={lockAll.error}
          onConfirm={() =>
            lockAll.mutate(undefined, {
              onSuccess: (answer) => {
                locked.current = true;
                const before = new Set(items.filter((item) => item.status === "LOCKED").map((item) => item.id));
                const count = answer.items.filter((item) => item.status === "LOCKED" && !before.has(item.id)).length;
                setAnnouncement(count === 1 ? "1 roster locked." : `${count} rosters locked.`);
                setConfirming(false);
              },
            })
          }
          onCloseAutoFocus={(event) => {
            // Once all are locked its button is disabled: the focus goes to the list instead of nowhere.
            if (locked.current) {
              locked.current = false;
              event.preventDefault();
              document.getElementById("rosters-list")?.focus();
            }
          }}
          onReload={() => {
            void rosters.refetch();
            setConfirming(false);
          }}
        />
      ) : null}
    </>
  );
}
