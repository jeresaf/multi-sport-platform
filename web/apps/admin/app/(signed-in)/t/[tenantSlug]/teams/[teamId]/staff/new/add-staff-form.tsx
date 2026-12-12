"use client";

// Add staff's form (S08 D3, D10, D17, D20). The role comes first: the search lists the people whose staff profile holds
// it for the team's sport. A registrar may widen the search to anyone with a staff role in the sport; someone found that
// way who doesn't hold the role is refused (`STAFF_ASSIGNMENT_CAPABILITY_REQUIRED`) and offered **Add capability**, the
// person's capability dialog with the role filled in, after which the assignment is saved again (owner, T5b2 plan).
// The same open role twice (`STAFF_ASSIGNMENT_EXISTS`) is said on the role (#151 R4). A past assignment ("They no
// longer work here") takes its last day and end reason and searches anyone who exists (D3). Every word is generic
// (AR-11): roles are named by the sport's definition.
import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { createContext, useCallback, useContext, useEffect, useRef, useState } from "react";
import { Controller, useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { SelectField } from "@/components/select-field";
import { isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { formatDay } from "@/lib/entitlements";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useSportLabels } from "../../../../people/[personId]/sport-labels";
import { endNoteMaxLength, endReasonLabels, type MembershipEndReason } from "../../../end-reasons";
import {
  staffAssignmentRefusal,
  staffEndReasons,
  useAddStaff,
  useStaffCandidates,
  type AddStaffRequest,
  type StaffChoice,
} from "../../../staff-data";
import type { Team } from "../../../teams-data";
import { teamWithCategory } from "../../membership-refusals";
import { AddCapability } from "./add-capability";

export type AddStaffValues = {
  role: string;
  personId: string;
  past: boolean;
  wide: boolean;
  startDate: string;
  endDate: string;
  endReason: string;
  endNote: string;
};

/** The form's fields by the API's names for them. `personId`'s capability refusal is answered on its own. */
const apiFields = {
  role: "role",
  personId: "personId",
  startDate: "startDate",
  endDate: "endDate",
  endReason: "endReason",
  endNote: "endNote",
} as const;

export const existsCode = "STAFF_ASSIGNMENT_EXISTS";
export const capabilityCode = "STAFF_ASSIGNMENT_CAPABILITY_REQUIRED";
/** Answered in the form's own words, never repeated in its alert. */
const answeredCodes: readonly string[] = [existsCode, capabilityCode];

/** A past assignment's reasons: staff aren't loaned, and a past record can't be "added in error" (Q68). */
const pastReasons: readonly MembershipEndReason[] = staffEndReasons.filter((reason) => reason !== "ADDED_IN_ERROR");

const keptHint = "Kept in the assignment's history and the audit trail with your name. Don't include personal details.";

export function addStaffSchema(today: string) {
  return z
    .object({
      role: z.string(),
      personId: z.string(),
      past: z.boolean(),
      wide: z.boolean(),
      startDate: z.string(),
      endDate: z.string(),
      endReason: z.string(),
      endNote: z.string(),
    })
    .superRefine((values, context) => {
      const issue = (path: keyof AddStaffValues, message: string) => context.addIssue({ code: "custom", path: [path], message });
      if (!values.role) {
        issue("role", "Choose the role they hold.");
      }
      if (!values.personId) {
        issue("personId", "Find and choose the person who joins the staff.");
      }
      if (!values.startDate) {
        issue("startDate", "Give their first day in the role.");
      } else if (values.startDate > today) {
        issue("startDate", "The first day can't be after today.");
      }
      if (!values.past) {
        return;
      }
      if (!values.endDate) {
        issue("endDate", "Give their last day in the role.");
      } else if (values.startDate && values.endDate < values.startDate) {
        issue("endDate", "The last day can't be before the first.");
      } else if (values.endDate > today) {
        issue("endDate", "The last day can't be after today.");
      }
      if (!values.endReason) {
        issue("endReason", "Choose why the assignment ended.");
      }
      const note = values.endNote.trim();
      if (values.endReason === "OTHER" && !note) {
        issue("endNote", 'Say why: "Other" needs a note.');
      }
      if (note.length > endNoteMaxLength) {
        issue("endNote", `Keep the note under ${endNoteMaxLength} characters.`);
      }
    });
}

// The candidate search reads its team, role and mode from here: RecordSearchField calls `useChoices(q)` with the text.
const CandidateSearch = createContext<{ teamId: string; role: string | null; past: boolean }>({
  teamId: "",
  role: null,
  past: false,
});

function useCandidateChoices(q: string) {
  const { teamId, role, past } = useContext(CandidateSearch);
  return useStaffCandidates(teamId, q, role, past);
}

/** Why a candidate can't join now (D3, D10), or null. A past assignment only needs the person to exist. */
function candidateRefusal(candidate: StaffChoice, past: boolean): string | null {
  if (past) {
    return null;
  }
  if (candidate.person.status !== "ACTIVE") {
    return `${humanizeCode(candidate.person.status)}: only an active person can join a team's staff.`;
  }
  if (candidate.person.profileStatus === null) {
    return "No staff profile for this sport: add one on their page first.";
  }
  if (candidate.person.profileStatus !== "ACTIVE") {
    return `Their staff profile is ${humanizeCode(candidate.person.profileStatus).toLowerCase()}: make it active on their page first.`;
  }
  return null;
}

export function AddStaffForm({
  team,
  today,
  staffHref,
  canWiden,
  personHref,
}: Readonly<{
  team: Team;
  today: string;
  staffHref: string;
  /** Widening the search and **Add capability** (a registrar or an admin; not a team manager). */
  canWiden: boolean;
  /** The person's page, for those who can read people; null otherwise. */
  personHref: (personId: string) => string | null;
}>) {
  // A disbanded or archived team takes no new current staff (D3): only a past assignment can be recorded.
  const pastOnly = team.status === "DISBANDED" || team.status === "ARCHIVED";
  const router = useRouter();
  const add = useAddStaff(team.id);
  const labels = useSportLabels([team.variant]);
  const definition = labels.definition(team.variant);
  const roles = definition?.staffRoles ?? [];
  // Until the definition is read the roles aren't known: the select says so instead of looking empty (review #160 R5).
  const rolesFailed = labels.definitionFailed(team.variant);
  const rolesPending = definition === undefined && !rolesFailed;
  const form = useForm<AddStaffValues>({
    resolver: zodResolver(addStaffSchema(today)),
    defaultValues: {
      role: "",
      personId: "",
      past: pastOnly,
      wide: false,
      startDate: today,
      endDate: "",
      endReason: "",
      endNote: "",
    },
  });
  const [role, past, wide, endReason] = useWatch({ control: form.control, name: ["role", "past", "wide", "endReason"] });
  const [chosen, setChosen] = useState<StaffChoice | null>(null);
  // The capability the last refusal asked for, while it is answered: the dialog that adds it is open.
  const [addingCapability, setAddingCapability] = useState(false);
  // Said once Add capability saved: a refusal of the save that follows mustn't hide that the profile changed.
  const [capabilityAdded, setCapabilityAdded] = useState("");
  // Add capability found the staff profile inactive: its button goes, the reason stays (default 3).
  const [capabilityBlocked, setCapabilityBlocked] = useState(false);
  const blockCapability = useCallback(() => setCapabilityBlocked(true), []);
  // Set while a create is on its way: a second click before the buttons are disabled sends nothing.
  const sending = useRef(false);
  const capabilityHeading = useRef<HTMLHeadingElement>(null);
  // The save sent again after Add capability: the section and its button are gone, so a refusal takes the focus
  // (the field it names, else the alert), never leaving it on the page's body (review #160 R2).
  const alertRef = useRef<HTMLDivElement>(null);
  // The refusal's target and a count, so each refusal moves the focus once it is shown: after the render, as the
  // capability dialog closing hands the focus back to a button that then goes.
  const [refocus, setRefocus] = useState<{ target: "alert" | keyof AddStaffValues; count: number }>({
    target: "alert",
    count: 0,
  });
  const { errors } = form.formState;

  const error = add.error;
  const person = chosen?.person.displayName ?? "This person";
  const roleName = role ? labels.staffRole(team.variant, role) : "this role";
  const sport = labels.variant(team.variant);
  const needsCapability = !past && isApiProblem(error, capabilityCode);
  const answered = isApiProblem(error) && answeredCodes.includes(error.problem.code);
  const showAlert = error !== null && !answered && needsAlert(error, apiFields);

  useEffect(() => {
    if (needsCapability) {
      capabilityHeading.current?.focus();
    }
  }, [needsCapability]);

  useEffect(() => {
    if (refocus.count === 0) {
      return;
    }
    if (refocus.target === "alert") {
      alertRef.current?.focus();
    } else if (refocus.target === "personId") {
      // The person's field takes no ref (RecordSearchField): its search, which its error describes, takes the focus
      // (review #160 N1).
      document.getElementById("add-staff-person-search")?.focus();
    } else {
      form.setFocus(refocus.target);
    }
    // Only a new refusal moves the focus.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [refocus]);

  const send = (values: AddStaffValues, resent = false) => {
    if (sending.current) {
      return;
    }
    sending.current = true;
    const body: AddStaffRequest = {
      personId: values.personId,
      role: values.role,
      startDate: values.startDate,
      ...(values.past
        ? {
            endDate: values.endDate,
            endReason: values.endReason as MembershipEndReason,
            endNote: values.endNote.trim() || null,
          }
        : {}),
    };
    add.mutate(body, {
      onSuccess: () => router.push(staffHref),
      onSettled: () => {
        sending.current = false;
      },
      onError: (refusal) => {
        if (isApiProblem(refusal, existsCode)) {
          const current = staffAssignmentRefusal(refusal);
          const name = labels.staffRole(team.variant, values.role);
          const message = current
            ? current.endDate === null
              ? `${person} is already ${name} of ${team.name} since ${formatDay(current.startDate)}. Choose another role, or end that assignment first.`
              : `${person} was ${name} of ${team.name} from ${formatDay(current.startDate)} to ${formatDay(current.endDate)}. Change the days, or mark that assignment as added in error first.`
            : `${person} is already ${name} of ${team.name} on these days.`;
          form.setError("role", { type: "server", message }, { shouldFocus: true });
        } else if (!isApiProblem(refusal, capabilityCode)) {
          applyFieldErrors(refusal, apiFields, form.setError);
          if (resent) {
            const field = (isApiProblem(refusal) ? (refusal.problem.errors ?? []) : [])
              .map((failure) => failure.field)
              .find((name): name is keyof typeof apiFields => Object.hasOwn(apiFields, name));
            setRefocus((last) => ({ target: field ? apiFields[field] : "alert", count: last.count + 1 }));
          }
        }
      },
    });
  };
  /** Sends the form again once Add capability has saved the role (default 2). */
  const resend = () => void form.handleSubmit((values) => send(values, true))();

  // A new person, role or mode starts over: a refusal for another choice doesn't hold.
  const startOver = () => {
    setAddingCapability(false);
    setCapabilityAdded("");
    setCapabilityBlocked(false);
    form.clearErrors("role");
    add.reset();
  };

  const capabilityLink = chosen ? personHref(chosen.id) : null;
  const addCapabilityButton = (
    <div>
      <Button type="button" disabled={add.isPending} onClick={() => setAddingCapability(true)}>
        Add capability
      </Button>
    </div>
  );

  return (
    <form className="grid max-w-2xl gap-6" noValidate onSubmit={(event) => void form.handleSubmit((values) => send(values))(event)}>
      <div ref={alertRef} tabIndex={-1} className="outline-none empty:hidden">
        {showAlert ? <ProblemAlert error={error} /> : null}
      </div>

      <SelectField
        id="add-staff-role"
        label="Role"
        hint={
          rolesFailed
            ? "The sport's staff roles can't be read now. Try again later."
            : definition && roles.length === 0
              ? "The sport's definition has no staff roles: no one can be added to the staff."
              : "Named by the sport's definition. A staff role grants no access to the platform."
        }
        error={errors.role?.message}
        disabled={rolesPending}
        {...form.register("role", { onChange: startOver })}
      >
        <option value="">{rolesPending ? "Reading the sport's staff roles…" : "Choose a role"}</option>
        {roles.map((item) => (
          <option key={item.code} value={item.code}>
            {item.label}
          </option>
        ))}
      </SelectField>

      <div className="flex min-h-11 items-start gap-3">
        <Controller
          control={form.control}
          name="past"
          render={({ field }) => (
            <Checkbox
              id="add-staff-past"
              className="mt-0.5"
              checked={field.value}
              disabled={pastOnly}
              onCheckedChange={(checked) => {
                field.onChange(checked === true);
                // The past search finds other people (D3): the person is chosen again.
                form.setValue("personId", "");
                setChosen(null);
                startOver();
              }}
              onBlur={field.onBlur}
              aria-describedby="add-staff-past-hint"
            />
          )}
        />
        <div className="grid gap-1">
          <Label htmlFor="add-staff-past">They no longer work here</Label>
          <p id="add-staff-past-hint" className="text-sm text-muted-foreground">
            {pastOnly
              ? `${team.name} is ${team.status === "ARCHIVED" ? "archived" : "disbanded"}: only a past assignment can be recorded.`
              : "Records a past assignment: the days they held the role and why it ended."}
          </p>
        </div>
      </div>

      {canWiden && !past ? (
        <div className="flex min-h-11 items-start gap-3">
          <Controller
            control={form.control}
            name="wide"
            render={({ field }) => (
              <Checkbox
                id="add-staff-wide"
                className="mt-0.5"
                checked={field.value}
                onCheckedChange={(checked) => {
                  field.onChange(checked === true);
                  startOver();
                }}
                onBlur={field.onBlur}
                aria-describedby="add-staff-wide-hint"
              />
            )}
          />
          <div className="grid gap-1">
            <Label htmlFor="add-staff-wide">Include people with another staff role in this sport</Label>
            <p id="add-staff-wide-hint" className="text-sm text-muted-foreground">
              Someone who doesn&apos;t hold the role yet can be given it on the way.
            </p>
          </div>
        </div>
      ) : null}

      <CandidateSearch.Provider value={{ teamId: team.id, role: wide || past ? null : role || null, past }}>
        <Controller
          control={form.control}
          name="personId"
          render={({ field }) => (
            <RecordSearchField<StaffChoice>
              key={past ? "past" : "current"}
              id="add-staff-person"
              noun="person"
              legend="Person"
              hint={
                past
                  ? "Anyone in the registry, archived people included."
                  : wide
                    ? `People with a staff role in ${sport}. At most 20 are listed: type more of the name to find others.`
                    : `People whose staff profile holds the role chosen. At most 20 are listed: type more of the name to find others.`
              }
              value={field.value}
              onChange={(id, candidate) => {
                field.onChange(id);
                setChosen(candidate);
                startOver();
              }}
              error={errors.personId?.message}
              canSearch={past || wide || role !== ""}
              noAccess="Choose the role first: the search lists the people who hold it."
              useChoices={useCandidateChoices}
              nameOf={(candidate) => candidate.person.displayName}
              describe={(candidate) => ({
                facts: candidateFacts(candidate, (code) => labels.staffRole(team.variant, code)),
                unavailable: candidateRefusal(candidate, past),
              })}
              clearLabel="No one"
              chosenMessage={(name) => `${name} chosen.`}
            />
          )}
        />
      </CandidateSearch.Provider>

      {needsCapability ? (
        <section aria-labelledby="add-staff-capability" className="grid gap-3 rounded-md border p-4">
          <h2 id="add-staff-capability" ref={capabilityHeading} tabIndex={-1} className="text-lg font-semibold outline-none">
            {`${person} doesn't hold ${roleName} for ${sport}`}
          </h2>
          {canWiden && chosen ? (
            <>
              {capabilityBlocked ? null : (
                <>
                  <p className="text-sm">
                    {`Their staff profile needs ${roleName} for ${sport} before they can hold it here. Add it to their profile, and they are added to the staff.`}
                  </p>
                  {addCapabilityButton}
                </>
              )}
              {addingCapability && chosen ? (
                <AddCapability
                  personId={chosen.id}
                  variant={team.variant}
                  role={role}
                  personHref={capabilityLink}
                  onUnavailable={blockCapability}
                  onClose={() => setAddingCapability(false)}
                  onAdded={(announcement) => {
                    setAddingCapability(false);
                    setCapabilityAdded(announcement);
                    // The capability is held now: the assignment is saved again (owner, T5b2 plan, default 2).
                    resend();
                  }}
                />
              ) : null}
            </>
          ) : (
            <p className="text-sm">
              {`Their staff profile needs ${roleName} for ${sport}. Ask someone who manages people to add it, then add them here.`}
              {capabilityLink ? (
                <>
                  {" "}
                  <Link href={capabilityLink} className="text-primary underline-offset-4 hover:underline">
                    Open their page
                  </Link>
                </>
              ) : null}
            </p>
          )}
        </section>
      ) : null}

      <FormField
        id="add-staff-start"
        label={past ? "First day in the role" : "First day"}
        type="date"
        max={today}
        hint="Today or earlier."
        error={errors.startDate?.message}
        {...form.register("startDate")}
      />

      {past ? (
        <>
          <FormField
            id="add-staff-end"
            label="Last day in the role"
            type="date"
            max={today}
            error={errors.endDate?.message}
            {...form.register("endDate")}
          />
          <SelectField id="add-staff-end-reason" label="Why it ended" error={errors.endReason?.message} {...form.register("endReason")}>
            <option value="">Choose a reason</option>
            {pastReasons.map((reason) => (
              <option key={reason} value={reason}>
                {endReasonLabels[reason]}
              </option>
            ))}
          </SelectField>
          <div className="grid gap-2">
            <Label htmlFor="add-staff-end-note">{endReason === "OTHER" ? "Note" : "Note (optional)"}</Label>
            <Textarea
              id="add-staff-end-note"
              maxLength={endNoteMaxLength}
              aria-invalid={errors.endNote ? true : undefined}
              aria-describedby={errors.endNote ? "add-staff-end-note-error" : "add-staff-end-note-hint"}
              {...form.register("endNote")}
            />
            {errors.endNote ? (
              <p id="add-staff-end-note-error" className="text-sm text-destructive">
                {errors.endNote.message}
              </p>
            ) : (
              <p id="add-staff-end-note-hint" className="text-sm text-muted-foreground">
                {keptHint}
              </p>
            )}
          </div>
        </>
      ) : null}

      <p role="status" className="text-sm">
        {capabilityAdded}
      </p>

      <div className="flex flex-wrap gap-3">
        <Button type="submit" disabled={add.isPending}>
          {add.isPending ? "Adding…" : "Add staff"}
        </Button>
        <Button asChild variant="outline">
          <Link href={staffHref}>Cancel</Link>
        </Button>
      </div>
    </form>
  );
}

/** "Born 1980 · Kit keeper, Kisaasi Kestrels FC Senior Men since 1 Mar 2025" (the test sport's role): what tells two people of one name apart. */
function candidateFacts(candidate: StaffChoice, roleLabel: (code: string) => string): string {
  const born = candidate.person.birthYear ? `Born ${candidate.person.birthYear}` : "Birth year not recorded";
  const roles =
    candidate.current.length === 0
      ? ["No current staff role"]
      : candidate.current.map(
          (assignment) =>
            `${assignment.role ? roleLabel(assignment.role) : "Staff"}, ${teamWithCategory(assignment.team)} since ${formatDay(assignment.startDate)}`,
        );
  return [born, ...roles].join(" · ");
}
