"use client";

// A staff assignment's status changes (S08 D10; state-machines.md, Team Operations, as players' D5): suspend (`ACTIVE →
// SUSPENDED`, reason required: `REQUIRED_WITH_REASON`), reinstate (`SUSPENDED → ACTIVE`, reason optional), end
// (`ACTIVE | SUSPENDED → ENDED`: the end reason, the last day on the staff, a note, needed with "Other"; the form shared
// with players) and, for a past assignment recorded by mistake, "Added in error" (Q70: it keeps its last day). Each
// sends the version its dialog opened on; a conflict offers to read the list again. There is no edit (D13).
import { ActionDialog } from "@/components/action-dialog";
import {
  staffEndReasons,
  useChangeAssignmentStatus,
  useReloadTeamStaff,
  type StaffAssignment,
} from "../staff-data";
import { recordDays } from "../membership-words";
import { EndDialog, keptHint } from "./end-dialog";

export type StaffDialogKind = "suspend" | "reinstate" | "end" | "void";

type DialogProps = Readonly<{
  teamId: string;
  assignment: StaffAssignment;
  /** The role as the team's definition names it (AR-29). */
  role: string;
  /** The tenant's today (`YYYY-MM-DD`): the latest last day. */
  today: string;
  onOpenChange: (open: boolean) => void;
  onSaved: (message: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>;

const assignmentHint = keptHint("assignment");

const endWords = {
  noun: "assignment",
  lastDay: "on the staff",
  // A person may hold another role here: the assignment moves, not the person.
  moves: "The assignment moves to the team's past staff",
  voidEffect: "puts no one on the staff, on any day",
} as const;

export function StaffDialog({ kind, ...props }: DialogProps & { kind: StaffDialogKind }) {
  switch (kind) {
    case "suspend":
      return <SuspendDialog {...props} />;
    case "reinstate":
      return <ReinstateDialog {...props} />;
    case "end":
      return <EndAssignmentDialog {...props} />;
    case "void":
      return <VoidDialog {...props} />;
  }
}

/** "Charles Mwesigwa (Kit keeper)": a person may hold several roles in one team. */
const who = (assignment: StaffAssignment, role: string) => `${assignment.person.displayName} (${role})`;

function useDialogChange(teamId: string, assignment: StaffAssignment, onOpenChange: (open: boolean) => void) {
  const change = useChangeAssignmentStatus(teamId, assignment);
  const reload = useReloadTeamStaff(teamId);
  return {
    change,
    onReload: () => {
      void reload();
      onOpenChange(false);
    },
  };
}

function SuspendDialog({ teamId, assignment, role, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const { change, onReload } = useDialogChange(teamId, assignment, onOpenChange);
  const name = who(assignment, role);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Suspend: ${name}`}
      description="They stay on the staff in this role: the assignment keeps its days. It can be reinstated."
      confirmLabel="Suspend"
      destructive
      withReason
      reasonHint={assignmentHint}
      pending={change.isPending}
      error={change.error}
      onConfirm={(reason) =>
        change.mutate({ kind: "suspend", reason: reason ?? "" }, { onSuccess: () => onSaved(`${name}: suspended.`) })
      }
      onReload={onReload}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

function ReinstateDialog({ teamId, assignment, role, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const { change, onReload } = useDialogChange(teamId, assignment, onOpenChange);
  const name = who(assignment, role);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Reinstate: ${name}`}
      description="The assignment is active again."
      confirmLabel="Reinstate"
      withReason="optional"
      reasonHint={assignmentHint}
      pending={change.isPending}
      error={change.error}
      onConfirm={(reason) =>
        change.mutate({ kind: "reinstate", reason }, { onSuccess: () => onSaved(`${name}: reinstated.`) })
      }
      onReload={onReload}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

function EndAssignmentDialog({ teamId, assignment, role, today, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const { change, onReload } = useDialogChange(teamId, assignment, onOpenChange);
  return (
    <EndDialog
      words={endWords}
      name={who(assignment, role)}
      record={assignment}
      today={today}
      reasons={staffEndReasons}
      pending={change.isPending}
      error={change.error}
      onEnd={(end, handlers) => change.mutate({ kind: "end", ...end }, handlers)}
      onSaved={onSaved}
      onOpenChange={onOpenChange}
      onReload={onReload}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

function VoidDialog({ teamId, assignment, role, onOpenChange, onSaved, onCloseAutoFocus }: DialogProps) {
  const { change, onReload } = useDialogChange(teamId, assignment, onOpenChange);
  const name = who(assignment, role);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Added in error: ${name}`}
      description={`This past assignment (${recordDays(assignment)}) was recorded by mistake. It stays in the history but puts no one on the staff. This can't be undone.`}
      confirmLabel="Mark as added in error"
      destructive
      withReason="optional"
      reasonLabel="Note"
      reasonHint={`A note replaces the assignment's note. ${assignmentHint}`}
      pending={change.isPending}
      error={change.error}
      onConfirm={(note) =>
        change.mutate(
          { kind: "end", endReason: "ADDED_IN_ERROR", note },
          { onSuccess: () => onSaved(`${name}: marked as added in error.`) },
        )
      }
      onReload={onReload}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}
