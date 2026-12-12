"use client";

// Add player's form (S08 D3, D4, D6–D8, D17, D20). The server decides every membership rule; its refusals come back
// as choices: a membership in another team that is in the way (`PLAYER_MEMBERSHIP_CONFLICT`, open) can be ended the day
// before the new start and the player added here in one step (`endCurrent`, "End it and add here"); a number another
// member wears is "Choose another number" or, when the team rules warn instead of refusing, "Use it anyway"
// (`shirtNumberReviewed`). A past membership ("They no longer play here") takes its last day and end reason, searches
// anyone who exists (D3) and has no `endCurrent`: what is in its way is said, not offered. Every word is generic (AR-11).
import { zodResolver } from "@hookform/resolvers/zod";
import { Alert, AlertDescription, AlertTitle } from "@msp/ui/components/alert";
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import { Label } from "@msp/ui/components/label";
import { Textarea } from "@msp/ui/components/textarea";
import { TriangleAlert } from "lucide-react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { createContext, useContext, useEffect, useId, useRef, useState } from "react";
import { Controller, useForm, useWatch } from "react-hook-form";
import { z } from "zod";
import { FormField } from "@/components/form-field";
import { ProblemAlert } from "@/components/problem-alert";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { SelectField } from "@/components/select-field";
import { isApiProblem } from "@/lib/api";
import { formatDay } from "@/lib/entitlements";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { humanizeCode } from "@/lib/codes";
import { useSportLabels } from "../../../../people/[personId]/sport-labels";
import {
  closingReasons,
  endNoteMaxLength,
  endReasonLabels,
  membershipRefusal,
  shirtNumberPattern,
  useAddPlayer,
  usePlayerCandidates,
  type AddPlayerRequest,
  type CurrentMembership,
  type MembershipEndReason,
  type PlayerChoice,
} from "../../../players-data";
import type { Team } from "../../../teams-data";
import { membershipSpan, teamWithCategory } from "../../../membership-words";
import { answeredCodes, clashMessage, conflictCode, shirtNumberMessage } from "../../membership-refusals";

export type AddPlayerValues = {
  personId: string;
  past: boolean;
  startDate: string;
  endDate: string;
  endReason: string;
  endNote: string;
  position: string;
  shirtNumber: string;
  isLoan: boolean;
};

/** The form's fields by the API's names for them. */
const apiFields = {
  personId: "personId",
  startDate: "startDate",
  endDate: "endDate",
  endReason: "endReason",
  endNote: "endNote",
  position: "position",
  shirtNumber: "shirtNumber",
  isLoan: "isLoan",
} as const;

const keptHint = "Kept in the membership's history and the audit trail with your name. Don't include personal details.";

export function addPlayerSchema(today: string) {
  return z
    .object({
      personId: z.string(),
      past: z.boolean(),
      startDate: z.string(),
      endDate: z.string(),
      endReason: z.string(),
      endNote: z.string(),
      position: z.string(),
      shirtNumber: z.string(),
      isLoan: z.boolean(),
    })
    .superRefine((values, context) => {
      const issue = (path: keyof AddPlayerValues, message: string) => context.addIssue({ code: "custom", path: [path], message });
      if (!values.personId) {
        issue("personId", "Find and choose the person who joins the team.");
      }
      if (!values.startDate) {
        issue("startDate", "Give their first day as a member.");
      } else if (values.startDate > today) {
        issue("startDate", "The first day can't be after today.");
      }
      const number = values.shirtNumber.trim();
      if (number && !shirtNumberPattern.test(number)) {
        issue("shirtNumber", "One to three digits, such as 9 or 00.");
      }
      if (!values.past) {
        return;
      }
      if (!values.endDate) {
        issue("endDate", "Give their last day as a member.");
      } else if (values.startDate && values.endDate < values.startDate) {
        issue("endDate", "The last day can't be before the first.");
      } else if (values.endDate > today) {
        issue("endDate", "The last day can't be after today.");
      }
      if (!values.endReason) {
        issue("endReason", "Choose why the membership ended.");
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

/** The membership to end so the player can be added here (D6's `endCurrent`), with its team's name for the words. */
type Move = { membershipId: string; endReason: MembershipEndReason; note: string | null; team: string };

// The candidate search reads its team and mode from here: RecordSearchField calls `useChoices(q)` with the text only.
const CandidateSearch = createContext({ teamId: "", past: false });

function useCandidateChoices(q: string) {
  const { teamId, past } = useContext(CandidateSearch);
  return usePlayerCandidates(teamId, q, past);
}

/** "Born 1998 · Bukoto Comets FC Senior Men since 1 Mar 2025": what tells two people of one name apart. */
function candidateFacts(candidate: PlayerChoice): string {
  const born = candidate.person.birthYear ? `Born ${candidate.person.birthYear}` : "Birth year not recorded";
  const teams =
    candidate.current.length === 0
      ? ["No current team"]
      : candidate.current.map(
          (membership) =>
            `${teamWithCategory(membership.team)} ${membershipSpan({ ...membership, endDate: null, isLoan: membership.isLoan ?? false })}`,
        );
  return [born, ...teams].join(" · ");
}

/** Why a candidate can't join now (D3), or null. A past membership only needs the person to exist. */
function candidateRefusal(candidate: PlayerChoice, past: boolean): string | null {
  if (past) {
    return null;
  }
  if (candidate.person.status !== "ACTIVE") {
    return `${humanizeCode(candidate.person.status)}: only an active person can join a team.`;
  }
  if (candidate.person.profileStatus === null) {
    return "No athlete profile for this sport: add one on their page first.";
  }
  if (candidate.person.profileStatus !== "ACTIVE") {
    return `Their athlete profile for this sport is ${humanizeCode(candidate.person.profileStatus).toLowerCase()}.`;
  }
  return null;
}

/** `2026-12-01` → `2026-11-30`: the day before, as `YYYY-MM-DD` (the last day of a membership a move ends, D6). */
function dayBefore(day: string): string {
  const [year, month, date] = day.split("-").map(Number);
  return new Date(Date.UTC(year!, month! - 1, date! - 1)).toISOString().slice(0, 10);
}

const endCurrentGoneCode = "PLAYER_MEMBERSHIP_END_CURRENT_INVALID";

export function AddPlayerForm({
  team,
  today,
  playersHref,
  initialChoice = null,
  initialSearch,
  onAddNew,
  onChosenChange,
}: Readonly<{
  team: Team;
  today: string;
  playersHref: string;
  /** The person to start with (a person quick-created with their athlete profile, D19). */
  initialChoice?: PlayerChoice | null;
  /** The search's text to start from (back from quick-create). */
  initialSearch?: string;
  /** Quick-create (D19), offered under the search's answer with its text; only for a current membership. */
  onAddNew?: (text: string) => void;
  /** The person chosen changed (null: none), so the page's words about the person it started with can go. */
  onChosenChange?: (chosen: PlayerChoice | null) => void;
}>) {
  // A disbanded or archived team takes no new current member (D3): only a past membership can be recorded.
  const pastOnly = team.status === "DISBANDED" || team.status === "ARCHIVED";
  const router = useRouter();
  const add = useAddPlayer(team.id);
  const labels = useSportLabels([team.variant]);
  const positions = labels.definition(team.variant)?.positions ?? [];
  const form = useForm<AddPlayerValues>({
    resolver: zodResolver(addPlayerSchema(today)),
    defaultValues: {
      personId: initialChoice?.id ?? "",
      past: pastOnly,
      startDate: today,
      endDate: "",
      endReason: "",
      endNote: "",
      position: "",
      shirtNumber: "",
      isLoan: false,
    },
  });
  const [past, startDate, endReason, shirtNumber] = useWatch({
    control: form.control,
    name: ["past", "startDate", "endReason", "shirtNumber"],
  });
  const [chosen, setChosen] = useState<PlayerChoice | null>(initialChoice);
  // The decisions the refusals asked for: a move chosen, then a number refused, is sent again with both. The move is
  // dropped when its reason or note changes, when it is refused, or with a new person or mode; "Use it anyway" holds
  // only for the number it was given for.
  const [move, setMove] = useState<Move | null>(null);
  const [reviewedNumber, setReviewedNumber] = useState<string | null>(null);
  const [moveReason, setMoveReason] = useState("");
  const [moveNote, setMoveNote] = useState("");
  const [moveErrors, setMoveErrors] = useState<{ reason?: string; note?: string }>({});
  // The open membership a refusal put in the way: its choice stays while it is answered (a refused move included).
  const [inTheWay, setInTheWay] = useState<CurrentMembership | null>(null);
  // The move the last request carried: a refusal of it (the user can't end that membership) is said in its choice.
  const [movedWith, setMovedWith] = useState<Move | null>(null);
  const choiceHeading = useRef<HTMLHeadingElement>(null);
  // Set while a create is on its way: a second click before the buttons are disabled sends nothing.
  const sending = useRef(false);
  const ids = useId();
  const { errors } = form.formState;

  const error = add.error;
  const person = chosen?.person.displayName ?? "This person";
  // An open membership in another team is in the way: it can be ended here (D6). A past membership takes no endCurrent.
  const current = past ? null : inTheWay;
  const offerMove = current !== null;
  // The choice answers the conflict it was offered for; another membership in the way (an ended one on the new days,
  // say) is explained beside it.
  const answeredByChoice =
    isApiProblem(error, conflictCode) && current !== null && membershipRefusal(error).current?.id === current.id;
  const clash = answeredByChoice ? undefined : clashMessage(error, person);
  const refusedMove = movedWith !== null && isApiProblem(error, "AUTH_FORBIDDEN") ? movedWith : null;
  // The membership the move named is no longer in the way (ended meanwhile, or the loan flag changed): said in words,
  // and the move is dropped, so the next save adds without it.
  const endCurrentGone = isApiProblem(error, endCurrentGoneCode);
  const answered = isApiProblem(error) && answeredCodes.includes(error.problem.code);
  const showAlert =
    error !== null && !answered && !endCurrentGone && refusedMove === null && needsAlert(error, apiFields);
  const reviewOffered = errors.shirtNumber?.type === "review";

  useEffect(() => {
    if (offerMove) {
      choiceHeading.current?.focus();
    }
  }, [offerMove]);

  const send = (values: AddPlayerValues, decisions: { move?: Move | null; reviewed?: boolean } = {}) => {
    if (sending.current) {
      return;
    }
    sending.current = true;
    const chosenMove = values.past ? null : (decisions.move ?? move);
    const number = values.shirtNumber.trim();
    const body: AddPlayerRequest = {
      personId: values.personId,
      startDate: values.startDate,
      position: values.position || null,
      shirtNumber: number || null,
      isLoan: values.isLoan,
      shirtNumberReviewed: number !== "" && (decisions.reviewed === true || reviewedNumber === number),
      ...(values.past
        ? {
            endDate: values.endDate,
            endReason: values.endReason as MembershipEndReason,
            endNote: values.endNote.trim() || null,
          }
        : {
            endCurrent: chosenMove
              ? { membershipId: chosenMove.membershipId, endReason: chosenMove.endReason, note: chosenMove.note }
              : null,
          }),
    };
    setMovedWith(chosenMove);
    add.mutate(body, {
      onSuccess: () => router.push(playersHref),
      onSettled: () => {
        sending.current = false;
      },
      onError: (refusal) => {
        if (chosenMove && isApiProblem(refusal, "AUTH_FORBIDDEN")) {
          // The user can't end that membership: the move isn't sent again (its refusal stays explained).
          setMove(null);
        }
        if (isApiProblem(refusal, endCurrentGoneCode)) {
          dropMove();
          return;
        }
        const { current: found } = membershipRefusal(refusal);
        if (isApiProblem(refusal, conflictCode) && !values.past && found !== null && found.endDate === null) {
          setInTheWay(found);
        }
        const message = shirtNumberMessage(refusal, number);
        if (message) {
          form.setError(
            "shirtNumber",
            {
              type: isApiProblem(refusal, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED") ? "review" : "server",
              message,
            },
            { shouldFocus: true },
          );
        } else if (!(isApiProblem(refusal) && answeredCodes.includes(refusal.problem.code))) {
          applyFieldErrors(refusal, apiFields, form.setError);
        }
      },
    });
  };

  const useAnyway = () => {
    setReviewedNumber(shirtNumber.trim());
    void form.handleSubmit((values) => send(values, { reviewed: true }))();
  };
  const endAndAdd = () => {
    if (!current) {
      return;
    }
    const note = moveNote.trim();
    const found: { reason?: string; note?: string } = {};
    if (!moveReason) {
      found.reason = "Choose why that membership ends.";
    }
    if (moveReason === "OTHER" && !note) {
      found.note = 'Say why: "Other" needs a note.';
    } else if (note.length > endNoteMaxLength) {
      found.note = `Keep the note under ${endNoteMaxLength} characters.`;
    }
    setMoveErrors(found);
    if (found.reason || found.note) {
      document.getElementById(found.reason ? `${ids}-move-reason` : `${ids}-move-note`)?.focus();
      return;
    }
    const chosenMove: Move = {
      membershipId: current.id,
      endReason: moveReason as MembershipEndReason,
      note: note || null,
      team: teamWithCategory(current.team),
    };
    setMove(chosenMove);
    void form.handleSubmit((values) => send(values, { move: chosenMove }))();
  };
  // The move answers one conflict: when the loan flag changes (the conflict was for the other flag) or the server says
  // that membership is no longer in the way, the choice goes; the number's decisions stay.
  const dropMove = () => {
    setMove(null);
    setMoveReason("");
    setMoveNote("");
    setMoveErrors({});
    setInTheWay(null);
    setMovedWith(null);
  };
  // A new person or mode starts over: the decisions made for another person don't carry.
  const startOver = () => {
    setMove(null);
    setMoveReason("");
    setMoveNote("");
    setMoveErrors({});
    setInTheWay(null);
    setMovedWith(null);
    setReviewedNumber(null);
    form.clearErrors("shirtNumber");
    add.reset();
  };
  // The position follows the person chosen (D8) until the user picks one: their athlete profile's, if the definition
  // has it, else none.
  const startPosition = (candidate: PlayerChoice | null) => {
    if (form.getFieldState("position").isDirty) {
      return;
    }
    const primary = candidate?.person.primaryPosition;
    form.setValue("position", primary && positions.some((item) => item.code === primary) ? primary : "");
  };

  // The definition may arrive after the person is chosen: the position then starts from their profile (D8).
  const positionsRead = positions.length > 0;
  useEffect(() => {
    if (positionsRead && chosen) {
      startPosition(chosen);
    }
    // Only when the positions first arrive: a later choice sets the position itself.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [positionsRead]);

  const moveNoteHint = moveErrors.note ? `${ids}-move-note-error` : `${ids}-move-note-hint`;
  const startedBefore = current ? formatDay(current.startDate) : "";
  const chosenTeams = chosen && !past ? chosen.current : [];

  return (
    <form className="grid max-w-2xl gap-6" noValidate onSubmit={(event) => void form.handleSubmit((values) => send(values))(event)}>
      {showAlert ? <ProblemAlert error={error} /> : null}

      <div className="flex min-h-11 items-start gap-3">
        <Controller
          control={form.control}
          name="past"
          render={({ field }) => (
            <Checkbox
              id="add-player-past"
              className="mt-0.5"
              checked={field.value}
              disabled={pastOnly}
              onCheckedChange={(checked) => {
                field.onChange(checked === true);
                // The past search finds other people (D3): the person chosen is chosen again.
                form.setValue("personId", "");
                setChosen(null);
                onChosenChange?.(null);
                startOver();
                startPosition(null);
              }}
              onBlur={field.onBlur}
              aria-describedby="add-player-past-hint"
            />
          )}
        />
        <div className="grid gap-1">
          <Label htmlFor="add-player-past">They no longer play here</Label>
          <p id="add-player-past-hint" className="text-sm text-muted-foreground">
            {pastOnly
              ? `${team.name} is ${team.status === "ARCHIVED" ? "archived" : "disbanded"}: only a past membership can be recorded.`
              : "Records a past membership: the days they were a member and why it ended."}
          </p>
        </div>
      </div>

      <CandidateSearch.Provider value={{ teamId: team.id, past }}>
        <Controller
          control={form.control}
          name="personId"
          render={({ field }) => (
            <RecordSearchField<PlayerChoice>
              key={past ? "past" : "current"}
              id="add-player-person"
              noun="person"
              legend="Player"
              hint={
                past
                  ? "Anyone in the registry, archived people included."
                  : "People with an athlete profile for this sport. At most 20 are listed: type more of the name to find others."
              }
              value={field.value}
              initialName={initialChoice?.person.displayName}
              initialSearch={initialSearch}
              onChange={(id, candidate) => {
                field.onChange(id);
                setChosen(candidate);
                onChosenChange?.(candidate);
                startOver();
                startPosition(candidate);
              }}
              error={errors.personId?.message}
              canSearch
              noAccess=""
              useChoices={useCandidateChoices}
              nameOf={(candidate) => candidate.person.displayName}
              describe={(candidate) => ({ facts: candidateFacts(candidate), unavailable: candidateRefusal(candidate, past) })}
              clearLabel="No one"
              chosenMessage={(name) => `${name} chosen.`}
              footer={
                onAddNew && !past
                  ? (text) => (
                      <p className="text-sm">
                        Not in the list?{" "}
                        <Button
                          type="button"
                          variant="link"
                          className="h-auto min-h-11 p-0 whitespace-normal"
                          onClick={() => onAddNew(text)}
                        >
                          {`Add “${text}” as a new person`}
                        </Button>
                      </p>
                    )
                  : undefined
              }
              note={
                chosenTeams.length > 0 ? (
                  <ul className="grid gap-1">
                    {chosenTeams.map((membership) => (
                      <li key={membership.id}>
                        {`Plays for ${teamWithCategory(membership.team)} ${membershipSpan({
                          ...membership,
                          endDate: null,
                          isLoan: membership.isLoan ?? false,
                        })}.`}
                      </li>
                    ))}
                  </ul>
                ) : null
              }
            />
          )}
        />
      </CandidateSearch.Provider>

      {offerMove && current ? (
        <section aria-labelledby={`${ids}-move`} className="grid gap-4 rounded-md border p-4">
          <h2 id={`${ids}-move`} ref={choiceHeading} tabIndex={-1} className="text-lg font-semibold outline-none">
            {`${person} plays for ${teamWithCategory(current.team)}`}
          </h2>
          <p className="text-sm">
            {`A member ${membershipSpan(current)}. Unless your team rules allow more, a person is a member of one team at a time in a sport (and of one more on loan). End that membership the day before ${startDate ? formatDay(startDate) : "their first day here"} and add them here?`}
          </p>
          {move && !refusedMove ? (
            <p role="status" className="rounded-md border bg-muted p-3 text-sm">
              {`Chosen: that membership ends on ${startDate ? formatDay(dayBefore(startDate)) : "the day before their first day here"} (${endReasonLabels[move.endReason]}). Adding ${person} ends it.`}
            </p>
          ) : null}
          {refusedMove ? (
            <Alert variant="destructive">
              <TriangleAlert aria-hidden="true" />
              <AlertTitle>That membership can&apos;t be ended by you</AlertTitle>
              <AlertDescription>
                {`You can't change the players of ${refusedMove.team}. Ask someone who manages that team to end the membership, then add ${person} here.`}
              </AlertDescription>
            </Alert>
          ) : null}
          <SelectField
            id={`${ids}-move-reason`}
            label="Why that membership ends"
            error={moveErrors.reason}
            value={moveReason}
            onChange={(event) => {
              setMoveReason(event.target.value);
              setMove(null);
            }}
          >
            <option value="">Choose a reason</option>
            {closingReasons.map((reason) => (
              <option key={reason} value={reason}>
                {endReasonLabels[reason]}
              </option>
            ))}
          </SelectField>
          <div className="grid gap-2">
            <Label htmlFor={`${ids}-move-note`}>{moveReason === "OTHER" ? "Note" : "Note (optional)"}</Label>
            <Textarea
              id={`${ids}-move-note`}
              maxLength={endNoteMaxLength}
              value={moveNote}
              aria-invalid={moveErrors.note ? true : undefined}
              aria-describedby={moveNoteHint}
              onChange={(event) => {
                setMoveNote(event.target.value);
                setMove(null);
              }}
            />
            {moveErrors.note ? (
              <p id={`${ids}-move-note-error`} className="text-sm text-destructive">
                {moveErrors.note}
              </p>
            ) : (
              <p id={`${ids}-move-note-hint`} className="text-sm text-muted-foreground">
                {keptHint}
              </p>
            )}
          </div>
          <div className="flex flex-wrap gap-3">
            <Button
              type="button"
              // Refused for this user (403): sending the same move again would be refused again.
              disabled={add.isPending || refusedMove?.membershipId === current.id}
              onClick={endAndAdd}
            >
              End it and add here
            </Button>
            <Button
              type="button"
              variant="outline"
              disabled={add.isPending}
              onClick={() => {
                startOver();
                // The section and its button go: the focus moves to the first day, the next thing to change.
                document.getElementById("add-player-start")?.focus();
              }}
            >
              Keep it
            </Button>
          </div>
          <p className="text-sm text-muted-foreground">
            {`The new first day must be after ${startedBefore}, when that membership started.`}
          </p>
        </section>
      ) : null}

      {endCurrentGone ? (
        <Alert>
          <TriangleAlert aria-hidden="true" />
          <AlertTitle>That membership is no longer in the way</AlertTitle>
          <AlertDescription>
            It may have been ended meanwhile, or it doesn&apos;t clash with these details. Nothing was changed: add again.
          </AlertDescription>
        </Alert>
      ) : null}

      {clash ? (
        <Alert variant="destructive">
          <TriangleAlert aria-hidden="true" />
          <AlertTitle>These days clash with another membership</AlertTitle>
          <AlertDescription>{clash}</AlertDescription>
        </Alert>
      ) : null}

      <FormField
        id="add-player-start"
        label={past ? "First day as a member" : "First day"}
        type="date"
        max={today}
        hint="Today or earlier: a squad registered late starts on the day it joined."
        error={errors.startDate?.message}
        {...form.register("startDate")}
      />

      {past ? (
        <>
          <FormField
            id="add-player-end"
            label="Last day as a member"
            type="date"
            max={today}
            error={errors.endDate?.message}
            {...form.register("endDate")}
          />
          <SelectField id="add-player-end-reason" label="Why it ended" error={errors.endReason?.message} {...form.register("endReason")}>
            <option value="">Choose a reason</option>
            {closingReasons.map((reason) => (
              <option key={reason} value={reason}>
                {endReasonLabels[reason]}
              </option>
            ))}
          </SelectField>
          <div className="grid gap-2">
            <Label htmlFor="add-player-end-note">{endReason === "OTHER" ? "Note" : "Note (optional)"}</Label>
            <Textarea
              id="add-player-end-note"
              maxLength={endNoteMaxLength}
              aria-invalid={errors.endNote ? true : undefined}
              aria-describedby={errors.endNote ? "add-player-end-note-error" : "add-player-end-note-hint"}
              {...form.register("endNote")}
            />
            {errors.endNote ? (
              <p id="add-player-end-note-error" className="text-sm text-destructive">
                {errors.endNote.message}
              </p>
            ) : (
              <p id="add-player-end-note-hint" className="text-sm text-muted-foreground">
                {keptHint}
              </p>
            )}
          </div>
        </>
      ) : null}

      <SelectField
        id="add-player-position"
        label="Position (optional)"
        hint={
          labels.definitionFailed(team.variant)
            ? "The sport's positions can't be read now: add the position later with Edit."
            : "Starts from the position on their athlete profile."
        }
        error={errors.position?.message}
        {...form.register("position")}
      >
        <option value="">None</option>
        {positions.map((item) => (
          <option key={item.code} value={item.code}>
            {item.label}
          </option>
        ))}
      </SelectField>

      <div className="grid gap-2">
        <FormField
          id="add-player-number"
          label="Shirt number (optional)"
          inputMode="numeric"
          autoComplete="off"
          maxLength={3}
          hint="One to three digits. 0 and 00 are different numbers."
          error={errors.shirtNumber?.message}
          {...form.register("shirtNumber", { onChange: () => setReviewedNumber(null) })}
        />
        {reviewOffered ? (
          <div>
            <Button type="button" variant="outline" disabled={add.isPending} onClick={useAnyway}>
              {`Use ${shirtNumber.trim()} anyway`}
            </Button>
          </div>
        ) : null}
      </div>

      <div className="flex min-h-11 items-start gap-3">
        <Controller
          control={form.control}
          name="isLoan"
          render={({ field }) => (
            <Checkbox
              id="add-player-loan"
              className="mt-0.5"
              checked={field.value}
              onCheckedChange={(checked) => {
                field.onChange(checked === true);
                // A conflict is for one loan flag (D6): its choice and its refusal don't hold for the other.
                if (inTheWay !== null || move !== null) {
                  dropMove();
                  add.reset();
                }
              }}
              onBlur={field.onBlur}
              aria-describedby="add-player-loan-hint"
            />
          )}
        />
        <div className="grid gap-1">
          <Label htmlFor="add-player-loan">On loan</Label>
          <p id="add-player-loan-hint" className="text-sm text-muted-foreground">
            A loan is held besides the membership of their own team.
          </p>
        </div>
      </div>

      <div className="flex flex-wrap gap-3">
        <Button type="submit" disabled={add.isPending}>
          {add.isPending ? "Adding…" : "Add player"}
        </Button>
        <Button asChild variant="outline">
          <Link href={playersHref}>Cancel</Link>
        </Button>
      </div>
    </form>
  );
}
