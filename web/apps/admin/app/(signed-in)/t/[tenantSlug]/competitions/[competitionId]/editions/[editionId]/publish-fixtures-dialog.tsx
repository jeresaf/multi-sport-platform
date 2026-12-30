"use client";

// Publish fixtures (S10 D12, D23; T6b1): a round's drafts or every one. It first says what it publishes, leaves out and waits
// for (drafts without a date); a refusal for conflicts lists them in words, and those that only warn take a tick.
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import { Label } from "@msp/ui/components/label";
import { useState } from "react";
import { CommandDialog } from "@/components/command-dialog";
import { ProblemAlert } from "@/components/problem-alert";
import { SelectField } from "@/components/select-field";
import type { Edition } from "../edition-data";
import {
  publishConflicts,
  publishedWords,
  publishPlan,
  usePublishFixtures,
  type ConflictedFixture,
} from "../fixture-commands";
import { count, fixtureName, formatWeekday, roundName, startTime, useDrafts, type Fixture, type FixtureRound } from "../fixture-data";
import { ConflictList } from "./fixture-conflicts";

const everyRound = "all";
const blockedId = "publish-blocked";
const reviewedId = "publish-reviewed-label";
/** How much a long list shows before Show all: fixtures, and conflicts of each. */
const shownFixtures = 10;
const shownConflicts = 5;
/** The API's `MaxContestIds`. */
const mostAtOnce = 2000;

export function PublishFixturesDialog({
  edition,
  rounds: shownRounds,
  startRoundId,
  timeZone,
  onSaved,
  onOpenChange,
  onCloseAutoFocus,
}: Readonly<{
  edition: Edition;
  /** The published draw's rounds. */
  rounds: readonly FixtureRound[];
  /** The round chosen first, when it has drafts. */
  startRoundId: string | undefined;
  timeZone: string;
  onSaved: (words: string) => void;
  onOpenChange: (open: boolean) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  // The rounds the dialog opened on: a refusal reads them again.
  const [rounds] = useState(() => shownRounds.filter((round) => round.drafts > 0));
  const severalStages = new Set(shownRounds.map((round) => round.stage.code)).size > 1;
  const [scope, setScope] = useState(rounds.find((round) => round.round.id === startRoundId)?.round.id ?? everyRound);
  const [reviewed, setReviewed] = useState(false);
  const drafts = useDrafts(edition);
  const publish = usePublishFixtures(edition);

  const roundId = scope === everyRound ? null : scope;
  /** With several rounds chosen, a fixture says which it is in. */
  const nameOf = (fixture: Fixture) =>
    roundId === null ? `${roundName(fixture, severalStages)}: ${fixtureName(fixture)}` : fixtureName(fixture);
  // Read again on opening and after a refusal: earlier drafts aren't shown as if they were these.
  const checking = drafts.isFetching;
  const plan = drafts.data && !checking && !publish.isPending ? publishPlan(drafts.data, roundId) : null;
  const refused = publishConflicts(publish.error);
  // A tick confirms what is shown: with a fixture that is gone meanwhile, publishing asks for the conflicts again.
  const gone = refused !== null && !refused.items.every((item) => drafts.data?.some((draft) => draft.id === item.id));
  const confirmable = refused?.confirmable === true && !gone;
  const blocked =
    plan === null
      ? null
      : plan.earlier.length > 0
        ? `${count(plan.earlier.length, "draft is", "drafts are")} of an earlier draw: generate the fixtures again first.`
        : plan.undated.length > 0
          ? `${count(plan.undated.length, "draft has", "drafts have")} no date yet: set ${plan.undated.length === 1 ? "it" : "them"} first.`
          : plan.publishes.length === 0
            ? "There is no draft to publish here."
            : plan.publishes.length > mostAtOnce
              ? `At most ${mostAtOnce} drafts are published at once: choose a round.`
              : null;
  const waitsForTick = confirmable && !reviewed;

  const submit = () => {
    if (plan === null) return;
    // What was shown and nothing else: a draft added since stays one.
    publish.mutate(
      { contestIds: plan.publishes.map(({ id }) => id), conflictsReviewed: confirmable && reviewed },
      {
        onSuccess: (answer) => {
          const withRemovedEntrant = [...plan.leftOut.map(({ id }) => id), ...answer.withRemovedEntrant];
          onSaved(publishedWords({ ...answer, withRemovedEntrant }, drafts.data ?? []));
        },
        // Whatever it lists now is reviewed anew.
        onError: () => setReviewed(false),
      },
    );
  };

  return (
    <CommandDialog
      title={`Publish fixtures: ${edition.label}`}
      description="Published fixtures are public. A published fixture can't go back to a draft: it can only be rescheduled, postponed or cancelled."
      submitLabel="Publish fixtures"
      pending={publish.isPending}
      error={publish.error}
      showAlert={publish.error !== null}
      confirmDisabled={!drafts.isSuccess || checking || blocked !== null || waitsForTick}
      confirmDescribedBy={checking || blocked ? blockedId : waitsForTick ? reviewedId : undefined}
      onSubmit={submit}
      onOpenChange={onOpenChange}
      onCloseAutoFocus={onCloseAutoFocus}
    >
      <SelectField
        id="publish-scope"
        label="What to publish"
        value={scope}
        disabled={publish.isPending}
        onChange={(event) => {
          setScope(event.target.value);
          setReviewed(false);
          publish.reset();
        }}
      >
        <option value={everyRound}>Every draft</option>
        {rounds.map((round) => (
          <option key={round.round.id} value={round.round.id}>
            {roundName(round, severalStages)}
          </option>
        ))}
      </SelectField>
      {drafts.isError ? <ProblemAlert error={drafts.error} /> : null}
      <div role="status" className="text-sm">
        {publish.isPending ? (
          <p>Publishing…</p>
        ) : checking ? (
          <p id={blockedId}>Checking the drafts…</p>
        ) : blocked ? (
          <p id={blockedId} className="font-medium">
            {blocked}
          </p>
        ) : plan ? (
          <p>{planWords(plan.publishes)}</p>
        ) : null}
      </div>
      {plan ? (
        <>
          {plan.undated.length > 0 && plan.earlier.length === 0 ? (
            <NamedFixtures key={`undated-${scope}`} title="Without a date" items={plan.undated} nameOf={nameOf} />
          ) : null}
          {plan.leftOut.length > 0 ? (
            <NamedFixtures key={`left-${scope}`} title="Left out, with a team no longer in the edition" items={plan.leftOut} nameOf={nameOf} />
          ) : null}
        </>
      ) : null}
      {refused ? (
        <ConflictReview
          key={publish.submittedAt}
          items={refused.items}
          drafts={drafts.data ?? []}
          nameOf={nameOf}
          editionId={edition.id}
          timeZone={timeZone}
        />
      ) : null}
      {gone && !checking ? <p className="text-sm">Some of these fixtures changed meanwhile: publish again to see their conflicts as they are now.</p> : null}
      {confirmable ? (
        <div className="flex min-h-11 items-center gap-3">
          <Checkbox id="publish-reviewed" checked={reviewed} onCheckedChange={(checked) => setReviewed(checked === true)} />
          <Label id={reviewedId} htmlFor="publish-reviewed" className="font-normal">
            I&apos;ve reviewed these conflicts: publish anyway
          </Label>
        </div>
      ) : null}
    </CommandDialog>
  );
}

/** "Publishes 9 fixtures. 2 have no venue yet and read \"Venue to be confirmed\"." */
function planWords(publishes: readonly Fixture[]): string {
  const withoutVenue = publishes.filter((fixture) => fixture.venue === null).length;
  return [
    `Publishes ${count(publishes.length, "fixture", "fixtures")}.`,
    ...(withoutVenue > 0
      ? [`${withoutVenue} ${withoutVenue === 1 ? "has no venue yet and reads" : "have no venue yet and read"} "Venue to be confirmed".`]
      : []),
  ].join(" ");
}

function NamedFixtures({
  title,
  items,
  nameOf,
}: Readonly<{ title: string; items: readonly Fixture[]; nameOf: (fixture: Fixture) => string }>) {
  const [all, setAll] = useState(false);
  return (
    <div className="grid gap-1 text-sm">
      <p className="font-medium">{title}</p>
      <ul aria-label={title} className="grid gap-1">
        {(all ? items : items.slice(0, shownFixtures)).map((fixture) => (
          <li key={fixture.id} className="break-words">
            {nameOf(fixture)}
          </li>
        ))}
      </ul>
      {!all && items.length > shownFixtures ? <ShowAll onClick={() => setAll(true)}>{`Show all ${items.length}`}</ShowAll> : null}
    </div>
  );
}

/** The conflicts of a refusal, by fixture; a long list is cut until asked for in full, but always says so. */
function ConflictReview({
  items,
  drafts,
  nameOf,
  editionId,
  timeZone,
}: Readonly<{
  items: readonly ConflictedFixture[];
  drafts: readonly Fixture[];
  nameOf: (fixture: Fixture) => string;
  editionId: string;
  timeZone: string;
}>) {
  const [all, setAll] = useState(false);
  const cut = items.length > shownFixtures || items.some((item) => item.conflicts.length > shownConflicts);
  return (
    <section aria-label="Conflicts" className="grid gap-3">
      <p className="text-sm font-medium">{count(items.length, "fixture has", "fixtures have")} conflicts</p>
      <ul aria-label="Fixtures in conflict" className="grid gap-3">
        {(all ? items : items.slice(0, shownFixtures)).map(({ id, conflicts }) => {
          const fixture = drafts.find((draft) => draft.id === id);
          return (
            <li key={id} className="grid min-w-0 gap-1 rounded-md border p-3">
              <p className="break-words font-medium">{fixture ? nameOf(fixture) : "A fixture that changed meanwhile"}</p>
              {fixture?.schedule ? (
                <p className="text-sm text-muted-foreground">
                  {`${formatWeekday(fixture.schedule.localDate)}, ${startTime(fixture.schedule, timeZone)}`}
                </p>
              ) : null}
              {fixture ? (
                <ConflictList
                  fixture={fixture}
                  conflicts={all ? conflicts : conflicts.slice(0, shownConflicts)}
                  editionId={editionId}
                  timeZone={timeZone}
                />
              ) : null}
              {!all && conflicts.length > shownConflicts ? (
                <p className="text-sm text-muted-foreground">{`And ${conflicts.length - shownConflicts} more.`}</p>
              ) : null}
            </li>
          );
        })}
      </ul>
      {cut && !all ? <ShowAll onClick={() => setAll(true)}>Show every conflict</ShowAll> : null}
    </section>
  );
}

function ShowAll({ onClick, children }: Readonly<{ onClick: () => void; children: string }>) {
  return (
    <Button variant="outline" className="w-fit" onClick={onClick}>
      {children}
    </Button>
  );
}
