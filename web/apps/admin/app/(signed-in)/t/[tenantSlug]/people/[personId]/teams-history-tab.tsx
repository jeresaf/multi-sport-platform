"use client";

import { Badge } from "@msp/ui/components/badge";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import Link from "next/link";
import type { ReactNode } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import type { Person } from "../people-data";
import { endReasonLabels } from "../../teams/end-reasons";
import { recordDays } from "../../teams/[teamId]/end-dialog";
import { teamWithCategory } from "../../teams/[teamId]/membership-refusals";
import {
  personMembershipActions,
  usePersonPlayerMemberships,
  usePersonStaffAssignments,
  type PersonPlayerMembership,
  type PersonStaffAssignment,
} from "./person-memberships-data";
import { useSportLabels, type SportLabels } from "./sport-labels";

type TeamRecord = PersonPlayerMembership | PersonStaffAssignment;

/** The tab shows for holders of either read; each section only with its own. */
export function showsTeamsHistory(can: (action: string) => boolean): boolean {
  return can(personMembershipActions.players) || can(personMembershipActions.staff);
}

const isVoid = (record: TeamRecord) => record.endReason === "ADDED_IN_ERROR";

/** The team as named on the record's first day with its category, a link for holders of `team.read`, with its sport under it. */
function TeamName({ record, labels }: Readonly<{ record: TeamRecord; labels: SportLabels }>) {
  const { tenant, can } = useTenantWorkspace();
  // "Bukoto Comets FC Senior Men": the name alone is the club's, shared by its teams.
  const team = teamWithCategory(record.team);
  const name = can("team.read") ? (
    <Link
      href={`${tenantPath(tenant.slug)}/teams/${record.team.id}`}
      className="break-words text-primary underline-offset-4 hover:underline"
    >
      {team}
    </Link>
  ) : (
    team
  );
  return (
    <span className="grid gap-0.5">
      {name}
      <span className="text-sm font-normal text-muted-foreground">{labels.variant(record.variant)}</span>
    </span>
  );
}

/** The days served, struck through for a void record: it made no one a member on any day (Q68). */
function Days({ record }: Readonly<{ record: TeamRecord }>) {
  const days = recordDays(record);
  return isVoid(record) ? <s className="text-muted-foreground">{days}</s> : <>{days}</>;
}

/** The status, and for an ended record why it ended; a void one reads "Added in error" instead of "Ended". */
function Status({ record, extra }: Readonly<{ record: TeamRecord; extra?: ReactNode }>) {
  if (isVoid(record)) {
    return <Badge variant="outline">Added in error</Badge>;
  }
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      <StatusBadge status={record.status} />
      {extra}
      {record.endReason ? <span className="text-sm">{endReasonLabels[record.endReason]}</span> : null}
    </span>
  );
}

function Rows<T extends TeamRecord>({
  items,
  detailLabel,
  detail,
  extra,
  labels,
}: Readonly<{
  items: readonly T[];
  detailLabel: string;
  detail: (record: T) => string;
  extra?: (record: T) => ReactNode;
  labels: SportLabels;
}>) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Team</TableHead>
          <TableHead className={wide}>Dates</TableHead>
          <TableHead className={wide}>{detailLabel}</TableHead>
          <TableHead className={wide}>Status</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {items.map((record) => {
          const days = <Days record={record} />;
          const status = <Status record={record} extra={extra?.(record)} />;
          return (
            <TableRow key={record.id}>
              <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                <RowName
                  name={<TeamName record={record} labels={labels} />}
                  details={[
                    ["Dates", days],
                    [detailLabel, detail(record)],
                    ["Status", status],
                  ]}
                />
              </TableHead>
              <TableCell className={`${wide} whitespace-normal align-top`}>{days}</TableCell>
              <TableCell className={`${wide} whitespace-normal align-top`}>{detail(record)}</TableCell>
              <TableCell className={`${wide} align-top`}>{status}</TableCell>
            </TableRow>
          );
        })}
      </TableBody>
    </Table>
  );
}

function PlayerSection({ person }: Readonly<{ person: Person }>) {
  const memberships = usePersonPlayerMemberships(person.id);
  const items = memberships.data?.items ?? [];
  const labels = useSportLabels(items.map((item) => item.variant));
  const position = (record: PersonPlayerMembership) => {
    const words = [
      record.position ? labels.position(record.variant, record.position) : null,
      record.shirtNumber ? `No. ${record.shirtNumber}` : null,
    ].filter((word) => word !== null);
    return words.length > 0 ? words.join(", ") : "None";
  };
  return (
    <ViewerSection title="As a player">
      {memberships.isPending ? <Loading /> : null}
      {memberships.isError ? <ProblemAlert error={memberships.error} /> : null}
      {memberships.isSuccess && items.length === 0 ? (
        <p className="text-muted-foreground">{person.displayName} hasn&apos;t played for a team.</p>
      ) : null}
      {items.length > 0 ? (
        <Rows
          items={items}
          detailLabel="Position and number"
          detail={position}
          extra={(record) => (record.isLoan ? <Badge variant="outline">On loan</Badge> : null)}
          labels={labels}
        />
      ) : null}
    </ViewerSection>
  );
}

function StaffSection({ person }: Readonly<{ person: Person }>) {
  const assignments = usePersonStaffAssignments(person.id);
  const items = assignments.data?.items ?? [];
  const labels = useSportLabels(items.map((item) => item.variant));
  return (
    <ViewerSection title="As staff">
      {assignments.isPending ? <Loading /> : null}
      {assignments.isError ? <ProblemAlert error={assignments.error} /> : null}
      {assignments.isSuccess && items.length === 0 ? (
        <p className="text-muted-foreground">{person.displayName} hasn&apos;t been on a team&apos;s staff.</p>
      ) : null}
      {items.length > 0 ? (
        <Rows
          items={items}
          detailLabel="Role"
          detail={(record) => labels.staffRole(record.variant, record.role)}
          labels={labels}
        />
      ) : null}
    </ViewerSection>
  );
}

/**
 * Teams & history (S08 D17, D20): the person's player memberships and staff assignments in every team, each newest
 * first, with the team named as on the record's first day (a link for holders of `team.read`), its sport, dates,
 * position and number or role (in the definition's words, AR-29) and status with why it ended. A record added in error
 * stays listed, marked and its days struck through (owner, T5c plan). Read-only: changes are made on the team's page.
 */
export function TeamsHistoryTab({ person }: Readonly<{ person: Person }>) {
  const { can } = useTenantWorkspace();
  return (
    <>
      {can(personMembershipActions.players) ? <PlayerSection person={person} /> : null}
      {can(personMembershipActions.staff) ? <StaffSection person={person} /> : null}
    </>
  );
}
