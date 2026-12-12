"use client";

import { Button } from "@msp/ui/components/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@msp/ui/components/dropdown-menu";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@msp/ui/components/table";
import { MoreHorizontal, UserPlus } from "lucide-react";
import Link from "next/link";
import { useRef, useState } from "react";
import { Loading } from "@/components/loading";
import { AgeBadge } from "@/components/people/person-badges";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { RowName, ViewerSection, wide } from "@/components/viewer/facts";
import { formatDay } from "@/lib/entitlements";
import { todayIn, useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { actionAccess } from "@/lib/action-access";
import { tenantPath } from "@/lib/workspace";
import { useSportLabels } from "../../people/[personId]/sport-labels";
import { endReasonLabels } from "../end-reasons";
import { addStaffActions, staffAssignmentActions, useTeamStaff, type StaffAssignment } from "../staff-data";
import type { Team } from "../teams-data";
import { recordDays } from "../membership-words";
import { StaffDialog, type StaffDialogKind } from "./staff-dialogs";

const menuLabels: Readonly<Record<StaffDialogKind, string>> = {
  suspend: "Suspend",
  reinstate: "Reinstate",
  end: "End assignment",
  void: "Mark as added in error",
};

const actionOf: Readonly<Record<StaffDialogKind, string>> = {
  suspend: staffAssignmentActions.suspend,
  reinstate: staffAssignmentActions.reinstate,
  end: staffAssignmentActions.end,
  void: staffAssignmentActions.end,
};

/** The changes the state machine allows from an assignment's status (D10 as D5; Q70 for a past one). */
function changesFor(assignment: StaffAssignment): StaffDialogKind[] {
  switch (assignment.status) {
    case "ACTIVE":
      return ["suspend", "end"];
    case "SUSPENDED":
      return ["reinstate", "end"];
    case "ENDED":
      return assignment.endReason === "ADDED_IN_ERROR" ? [] : ["void"];
  }
}

const noteId = "staff-unavailable";
const addNoteId = "add-staff-unavailable";
const pastHeadingId = "past-staff";

/**
 * Staff (S08 D10, D17, D20): the open assignments in the definition's staff-role order (as the API sorts them), each
 * with its role named from the team's variant's definition (AR-29), since when and status; then **Past staff** with
 * their days and end reason, void ones marked "Added in error". One person may hold several roles: each is a row. Each
 * row's menu offers the moves its status allows to a holder of the action; when the actions are only unavailable now (a
 * read-only tenant), the menus are disabled with the reason. A team's status never changes its assignments: a disbanded
 * team's stay open, and the tab says so. **Add staff** (T5b2) opens its page for holders of the create and the search.
 */
export function StaffTab({ team }: Readonly<{ team: Team }>) {
  const { tenant, can, canTenantWide, unavailable } = useTenantWorkspace();
  const current = useTeamStaff(team.id);
  const past = useTeamStaff(team.id, true);
  const labels = useSportLabels([team.variant]);
  // The last day defaults to the tenant's today: the menus wait for its time zone, never showing a day in UTC first.
  const zone = useTenantTimeZoneOnceRead();
  const today = todayIn(zone.timeZone);
  const [open, setOpen] = useState<{ kind: StaffDialogKind; assignment: StaffAssignment } | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const ended = useRef(false);

  const kinds = Object.keys(actionOf) as StaffDialogKind[];
  const allowed = (kind: StaffDialogKind) => can(actionOf[kind]);
  const refusal = kinds.some(allowed) ? null : (kinds.map((kind) => unavailable(actionOf[kind])).find((reason) => reason) ?? null);
  const adding = actionAccess(addStaffActions, can, unavailable);
  const addHref = `${tenantPath(tenant.slug)}/teams/${team.id}/staff/new`;
  // A disbanded or archived team takes no new current staff (D3); a past assignment can still be recorded.
  const addNote = team.status === "ARCHIVED" || team.status === "DISBANDED" ? "Only past staff can be added." : "";
  const role = (assignment: StaffAssignment) => labels.staffRole(team.variant, assignment.role);
  const personHref = (assignment: StaffAssignment) =>
    canTenantWide("person.read") ? `${tenantPath(tenant.slug)}/people/${assignment.person.id}` : null;

  const menu = (assignment: StaffAssignment) => {
    const offered = changesFor(assignment).filter((kind) => allowed(kind) || refusal !== null);
    if (offered.length === 0) {
      return null;
    }
    const label = `Change ${assignment.person.displayName}'s assignment as ${role(assignment)}`;
    if (refusal !== null) {
      return (
        <Button variant="ghost" size="icon" aria-label={label} disabled aria-describedby={noteId}>
          <MoreHorizontal aria-hidden="true" />
        </Button>
      );
    }
    return (
      <DropdownMenu>
        <DropdownMenuTrigger asChild>
          <Button variant="ghost" size="icon" aria-label={label} disabled={zone.isLoading}>
            <MoreHorizontal aria-hidden="true" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end">
          {offered.map((kind) => (
            <DropdownMenuItem
              key={kind}
              variant={kind === "reinstate" ? "default" : "destructive"}
              onSelect={() => setOpen({ kind, assignment })}
            >
              {menuLabels[kind]}
            </DropdownMenuItem>
          ))}
        </DropdownMenuContent>
      </DropdownMenu>
    );
  };

  const name = (assignment: StaffAssignment) => {
    const href = personHref(assignment);
    return (
      <span className="inline-flex flex-wrap items-center gap-2">
        {href ? (
          <Link href={href} className="break-words text-primary underline-offset-4 hover:underline">
            {assignment.person.displayName}
          </Link>
        ) : (
          assignment.person.displayName
        )}
        <AgeBadge ageStatus={assignment.person.ageStatus} />
      </span>
    );
  };

  const currentItems = current.data?.items ?? [];
  const pastItems = past.data?.items ?? [];

  return (
    <>
      <p role="status" className="sr-only">
        {announcement}
      </p>
      {team.status === "DISBANDED" ? (
        <p className="rounded-md border bg-muted p-3 text-sm">
          {team.name} is disbanded. Its staff stay assigned until each assignment is ended.
        </p>
      ) : null}
      {refusal ? <UnavailableNote id={noteId} reason={refusal} /> : null}

      {adding.allowed ? (
        <div className="flex flex-wrap items-center gap-3">
          <Button asChild>
            <Link href={addHref}>
              <UserPlus aria-hidden="true" />
              Add staff
            </Link>
          </Button>
          {addNote ? <span className="text-sm text-muted-foreground">{addNote}</span> : null}
        </div>
      ) : adding.reason ? (
        <div>
          <Button disabled aria-describedby={refusal ? noteId : addNoteId}>
            <UserPlus aria-hidden="true" />
            Add staff
          </Button>
          {refusal ? null : <UnavailableNote id={addNoteId} reason={adding.reason} />}
        </div>
      ) : null}

      <ViewerSection title="Current staff">
        {current.isPending ? <Loading /> : null}
        {current.isError ? <ProblemAlert error={current.error} /> : null}
        {current.isSuccess && currentItems.length === 0 ? (
          <p className="text-muted-foreground">{team.name} has no staff yet.</p>
        ) : null}
        {currentItems.length > 0 ? (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Staff member</TableHead>
                <TableHead className={wide}>Role</TableHead>
                <TableHead className={wide}>Since</TableHead>
                <TableHead className={wide}>Status</TableHead>
                <TableHead>
                  <span className="sr-only">Changes</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {currentItems.map((assignment) => {
                const since = formatDay(assignment.startDate);
                const status = <StatusBadge status={assignment.status} />;
                return (
                  <TableRow key={assignment.id}>
                    <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                      <RowName
                        name={name(assignment)}
                        details={[
                          ["Role", role(assignment)],
                          ["Since", since],
                          ["Status", status],
                        ]}
                      />
                    </TableHead>
                    <TableCell className={`${wide} whitespace-normal`}>{role(assignment)}</TableCell>
                    <TableCell className={wide}>{since}</TableCell>
                    <TableCell className={wide}>{status}</TableCell>
                    <TableCell className="w-12 text-right align-top">{menu(assignment)}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        ) : null}
      </ViewerSection>

      <ViewerSection title="Past staff" headingId={pastHeadingId}>
        {past.isPending ? <Loading /> : null}
        {past.isError ? <ProblemAlert error={past.error} /> : null}
        {past.isSuccess && pastItems.length === 0 ? <p className="text-muted-foreground">None</p> : null}
        {pastItems.length > 0 ? (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Staff member</TableHead>
                <TableHead className={wide}>Role</TableHead>
                <TableHead className={wide}>Served</TableHead>
                <TableHead className={wide}>Why it ended</TableHead>
                <TableHead>
                  <span className="sr-only">Changes</span>
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {pastItems.map((assignment) => {
                const days = recordDays(assignment);
                const reason = assignment.endReason ? endReasonLabels[assignment.endReason] : "None";
                return (
                  <TableRow key={assignment.id}>
                    <TableHead scope="row" className="h-auto max-w-64 py-2 align-top whitespace-normal tablet:max-w-80">
                      <RowName
                        name={name(assignment)}
                        details={[
                          ["Role", role(assignment)],
                          ["Served", days],
                          ["Why it ended", reason],
                        ]}
                      />
                    </TableHead>
                    <TableCell className={`${wide} whitespace-normal`}>{role(assignment)}</TableCell>
                    <TableCell className={`${wide} whitespace-normal`}>{days}</TableCell>
                    <TableCell className={wide}>{reason}</TableCell>
                    <TableCell className="w-12 text-right align-top">{menu(assignment)}</TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        ) : null}
      </ViewerSection>

      {open ? (
        <StaffDialog
          kind={open.kind}
          teamId={team.id}
          assignment={open.assignment}
          role={role(open.assignment)}
          today={today}
          onOpenChange={(value) => !value && setOpen(null)}
          onSaved={(message) => {
            // An ended assignment leaves the current list, and a voided one loses its menu: the focus goes to Past staff.
            ended.current = open.kind === "end" || open.kind === "void";
            setAnnouncement(message);
            setOpen(null);
          }}
          onCloseAutoFocus={(event) => {
            const target = ended.current ? document.getElementById(pastHeadingId) : null;
            ended.current = false;
            if (target) {
              event.preventDefault();
              target.focus();
            }
          }}
        />
      ) : null}
    </>
  );
}
