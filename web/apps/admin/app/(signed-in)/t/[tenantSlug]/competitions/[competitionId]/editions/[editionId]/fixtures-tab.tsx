"use client";

// The edition's Fixtures tab (S10 D23, T6a1; for `fixture.read`): the rounds with their counts, then one round's fixtures by
// day with its byes, or every fixture with a conflict, which to show being in the address (`?round=`, `?conflicts=true`). For their
// action holders: **Generate fixtures**, saying first which drafts it deletes; **Set dates and venues** and **Add a fixture**; and
// on a draft its date and venue, or its deletion (T6a2, fixture-dialogs.tsx); **Publish fixtures** (T6b1);
// on a published fixture its changes, a replacement and its history (T6b2, fixture-change-dialogs.tsx). Times are by each fixture's own clocks.
import { Button } from "@msp/ui/components/button";
import { cn } from "@msp/ui/lib/utils";
import { TriangleAlert } from "lucide-react";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useRef, useState, type ReactNode, type RefObject } from "react";
import { ActionDialog } from "@/components/action-dialog";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { RefreshAlert, unread } from "@/components/refresh-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { ViewerSection } from "@/components/viewer/facts";
import { useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { editionsClosedNote, type Competition } from "../../../competitions-data";
import type { Edition } from "../edition-data";
import { cancelAction, postponeAction, replaceable, rescheduleAction } from "../fixture-changes";
import {
  createAction,
  discardAction,
  generateAction,
  publishAction,
  scheduleAction,
  useGenerateFixtures,
  type PlanResult,
} from "../fixture-commands";
import {
  fixtureName,
  formatWeekday,
  generatedWords,
  groupBy,
  replacedDrafts,
  replacedWords,
  roundCounts,
  roundDays,
  roundName,
  sideName,
  startTime,
  totalOf,
  useDrafts,
  useFixtureRounds,
  useFixtures,
  useReloadFixtures,
  type Fixture,
  type FixtureRound,
} from "../fixture-data";
import { useStructure } from "../structure-data";
import {
  FixtureHistoryDialog,
  MoveFixtureDialog,
  ReplaceFixtureDialog,
  RescheduleFixtureDialog,
} from "./fixture-change-dialogs";
import { ConflictList } from "./fixture-conflicts";
import { AddFixtureDialog, DiscardFixtureDialog, ScheduleFixtureDialog, ScheduleRoundsDialog } from "./fixture-dialogs";
import { PublishFixturesDialog } from "./publish-fixtures-dialog";

/** The rounds' heading, focused after generating. */
const roundsHeadingId = "fixture-rounds";
/** The shown fixtures' heading, focused when another round is chosen. */
const shownHeadingId = "fixture-shown";
const refusalId = "fixture-actions-unavailable";
const blockedId = "fixture-actions-blocked";
const publishBlockedId = "fixture-publish-blocked";

/** The dialog open: on the edition, or on one fixture. */
type Open =
  | { kind: "generate" | "plan" | "publish" | "add" }
  | { kind: "schedule" | "discard" | "reschedule" | "postpone" | "cancel" | "history"; fixture: Fixture }
  | { kind: "replace"; fixture: Fixture; pairingId: string };

/** What fixtures offer, under every list. `disabled` is on the buttons of whoever can't use them now, with the reason above. */
type FixtureActions = {
  offered: (action: string) => boolean;
  disabled: DisabledProps;
  open: (open: Open) => void;
};
type DisabledProps = { disabled?: true; "aria-describedby"?: string };

export function FixturesTab({
  edition,
  competition,
}: Readonly<{ edition: Edition; competition: Pick<Competition, "name" | "status"> | undefined }>) {
  const { can, unavailable } = useTenantWorkspace();
  const pathname = usePathname();
  const router = useRouter();
  const searchParams = useSearchParams();
  const rounds = useFixtureRounds(edition);
  const { timeZone, isLoading: zoneLoading } = useTenantTimeZoneOnceRead();
  const structure = useStructure(edition);
  const [dialog, setDialog] = useState<Open | null>(null);
  const [announcement, setAnnouncement] = useState("");
  /** The bulk plan's fixtures without a venue, until the next change. */
  const [withoutVenue, setWithoutVenue] = useState<PlanResult["withoutVenue"]>([]);
  /** The heading that takes the focus once the dialog of a change made closes. */
  const focusNext = useRef<string | null>(null);
  // Choosing what to show replaces the list below: its heading then takes the focus, so it is heard.
  const chosenRef = useRef(false);

  if (unread([rounds])) {
    return <ProblemAlert error={rounds.error} />;
  }
  if (!rounds.data || zoneLoading) {
    return <Loading />;
  }
  const { items, structurePublished } = rounds.data;
  const severalStages = new Set(items.map((item) => item.stage.code)).size > 1;
  const conflicts = items.reduce((total, item) => total + item.conflicts, 0);
  const onlyConflicts = searchParams.get("conflicts") === "true";
  // Without a round in the address (or one that is gone): the first with a draft, where there is work left.
  const shown =
    items.find((item) => item.round.id === searchParams.get("round")) ?? items.find((item) => item.drafts > 0) ?? items[0];

  const offered = (action: string) => can(action) || unavailable(action) !== null;
  const planning = [generateAction, scheduleAction, publishAction, createAction].some(offered);
  const changes = [discardAction, rescheduleAction, postponeAction, cancelAction];
  const refusal = [generateAction, scheduleAction, publishAction, createAction, ...changes].reduce<string | null>(
    (found, action) => found ?? (can(action) ? null : unavailable(action)),
    null,
  );
  // No fixture changes in a cancelled edition or an archived competition; a draft's own changes need no published draw.
  const closed =
    edition.status === "CANCELLED"
      ? "The edition is cancelled: its fixtures can't be changed."
      : competition
        ? editionsClosedNote(competition)
        : null;
  const blocked =
    closed ?? (structurePublished ? null : "Publish the draw on the Structure tab first: fixtures are made from its pairings.");
  // Publishing also waits for the edition to leave draft (D12).
  const unopened =
    blocked === null && edition.status === "DRAFT"
      ? `Fixtures can be published once ${edition.entryMode === "DIRECT" ? "the edition starts" : "registration opens"}.`
      : null;
  const disabledBy = (reason: string | null, reasonId = blockedId): DisabledProps =>
    refusal || reason
      ? { disabled: true, "aria-describedby": [...(refusal ? [refusalId] : []), ...(reason ? [reasonId] : [])].join(" ") }
      : {};

  const current = items.filter((item) => !item.structureChanged);
  const drafts = current.some((item) => item.drafts > 0);
  // An extra fixture goes to a league round (D7); another stage's fixtures are its bracket's.
  const leagues = new Set(structure.data?.stages.filter((stage) => stage.type === "LEAGUE").map((stage) => stage.code));
  const leagueRounds = current.filter((item) => leagues.has(item.stage.code));

  const start = (next: Open) => {
    setAnnouncement("");
    setWithoutVenue([]);
    setDialog(next);
  };
  const finish = (words: string, headingId: string) => {
    focusNext.current = headingId;
    setAnnouncement(words);
    setDialog(null);
  };
  const handlers = {
    edition,
    onOpenChange: (open: boolean) => {
      if (!open) setDialog(null);
    },
    onCloseAutoFocus: (event: Event) => {
      if (focusNext.current) {
        event.preventDefault();
        document.getElementById(focusNext.current)?.focus();
        focusNext.current = null;
      }
    },
  };
  const fixtureActions: FixtureActions = {
    offered,
    disabled: disabledBy(closed),
    open: start,
  };

  const show = (name: "round" | "conflicts", value: string) => {
    const next = new URLSearchParams(searchParams.toString());
    next.delete("round");
    next.delete("conflicts");
    next.set(name, value);
    const already = name === "round" ? !onlyConflicts && value === shown?.round.id : onlyConflicts;
    if (already) {
      document.getElementById(shownHeadingId)?.focus();
      return;
    }
    chosenRef.current = true;
    router.replace(`${pathname}?${next.toString()}`, { scroll: false });
  };

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-6">
      {/* Read out, and shown: generating can also change nothing. */}
      <p role="status" className={announcement ? "rounded-md border p-3 text-sm" : "sr-only"}>
        {announcement}
      </p>
      <RefreshAlert reads={[rounds]} />
      {withoutVenue === null ? (
        <p className="text-sm">Those without a venue couldn&apos;t be listed: look for &quot;Venue to be confirmed&quot; in their rounds.</p>
      ) : withoutVenue.length > 0 ? (
        <ul aria-label="Fixtures without a venue" className="grid gap-1 text-sm">
          {groupBy(withoutVenue, (item) => item.round.id).map(({ key, items: ofRound }) => (
            <li key={key} className="break-words">
              <Button variant="link" className="h-auto min-h-11 p-0" onClick={() => show("round", key)}>
                {roundName(ofRound[0]!, severalStages)}
              </Button>
              {`: ${ofRound.map(fixtureName).join("; ")}`}
            </li>
          ))}
        </ul>
      ) : null}
      {planning || changes.some(offered) ? (
        <div className="grid gap-2">
          <div className="flex flex-wrap gap-2 empty:hidden">
            {offered(generateAction) ? (
              <Button
                variant={items.some((item) => totalOf(item) > 0) ? "outline" : "default"}
                onClick={() => start({ kind: "generate" })}
                {...disabledBy(blocked)}
              >
                Generate fixtures
              </Button>
            ) : null}
            {offered(scheduleAction) && drafts ? (
              <Button variant="outline" onClick={() => start({ kind: "plan" })} {...disabledBy(blocked)}>
                Set dates and venues
              </Button>
            ) : null}
            {offered(publishAction) && drafts ? (
              <Button
                variant="outline"
                onClick={() => start({ kind: "publish" })}
                {...(unopened ? disabledBy(unopened, publishBlockedId) : disabledBy(blocked))}
              >
                Publish fixtures
              </Button>
            ) : null}
            {offered(createAction) && leagueRounds.length > 0 ? (
              <Button variant="outline" onClick={() => start({ kind: "add" })} {...disabledBy(blocked)}>
                Add a fixture
              </Button>
            ) : null}
          </div>
          {refusal ? <UnavailableNote id={refusalId} reason={refusal} /> : null}
          {/* Changing a published fixture needs no published draw. */}
          {closed || (blocked && planning) ? (
            <p id={blockedId} className="text-sm text-muted-foreground">
              {closed ?? blocked}
            </p>
          ) : null}
          {unopened && drafts && offered(publishAction) ? (
            <p id={publishBlockedId} className="text-sm text-muted-foreground">
              {unopened}
            </p>
          ) : null}
        </div>
      ) : null}

      <ViewerSection title="Rounds" headingId={roundsHeadingId}>
        {items.length === 0 ? (
          <p className="text-muted-foreground">No rounds yet: they come from the edition&apos;s published draw.</p>
        ) : (
          <>
            {conflicts > 0 || onlyConflicts ? (
              <Button
                variant="outline"
                className="w-fit"
                aria-pressed={onlyConflicts}
                onClick={() => (onlyConflicts && shown ? show("round", shown.round.id) : show("conflicts", "true"))}
              >
                <TriangleAlert aria-hidden="true" />
                Only fixtures with conflicts ({conflicts})
              </Button>
            ) : null}
            <ol aria-label="Rounds" className="grid grid-cols-2 gap-2 tablet:grid-cols-3 desktop:grid-cols-4">
              {items.map((item) => {
                const selected = !onlyConflicts && item === shown;
                const days = roundDays(item);
                return (
                  <li key={item.round.id} className="grid min-w-0">
                    <button
                      type="button"
                      aria-current={selected ? "true" : undefined}
                      onClick={() => show("round", item.round.id)}
                      className={cn(
                        "grid min-h-11 content-start gap-0.5 rounded-md border p-3 text-left text-sm outline-none hover:bg-muted focus-visible:ring-2 focus-visible:ring-ring",
                        selected && "border-primary bg-muted",
                      )}
                    >
                      <span className="break-words font-medium">{roundName(item, severalStages)}</span>{" "}
                      {days ? <span>{days}</span> : null}{" "}
                      <span className="text-muted-foreground">{roundCounts(item)}</span>
                    </button>
                  </li>
                );
              })}
            </ol>
          </>
        )}
      </ViewerSection>

      {onlyConflicts ? (
        <ConflictedFixtures edition={edition} timeZone={timeZone} severalStages={severalStages} actions={fixtureActions} chosenRef={chosenRef} />
      ) : shown ? (
        <RoundFixtures
          key={shown.round.id}
          edition={edition}
          round={shown}
          name={roundName(shown, severalStages)}
          timeZone={timeZone}
          actions={fixtureActions}
          chosenRef={chosenRef}
        />
      ) : null}

      {dialog?.kind === "generate" ? (
        <GenerateDialog {...handlers} onGenerated={(words) => finish(words, roundsHeadingId)} />
      ) : dialog?.kind === "plan" ? (
        <ScheduleRoundsDialog
          {...handlers}
          rounds={current}
          onSaved={(words, result) => {
            setWithoutVenue(result.withoutVenue);
            finish(words, roundsHeadingId);
          }}
        />
      ) : dialog?.kind === "publish" ? (
        <PublishFixturesDialog
          {...handlers}
          rounds={current}
          startRoundId={onlyConflicts ? undefined : shown?.round.id}
          timeZone={timeZone}
          onSaved={(words) => finish(words, roundsHeadingId)}
        />
      ) : dialog?.kind === "add" ? (
        <AddFixtureDialog
          {...handlers}
          rounds={leagueRounds}
          startRoundId={onlyConflicts ? undefined : shown?.round.id}
          onSaved={(words, roundId) => {
            finish(words, shownHeadingId);
            if (onlyConflicts || roundId !== shown?.round.id) show("round", roundId);
          }}
        />
      ) : dialog?.kind === "schedule" ? (
        <ScheduleFixtureDialog
          {...handlers}
          fixture={dialog.fixture}
          timeZone={timeZone}
          onSaved={(words) => finish(words, shownHeadingId)}
        />
      ) : dialog?.kind === "discard" ? (
        <DiscardFixtureDialog {...handlers} fixture={dialog.fixture} onSaved={(words) => finish(words, shownHeadingId)} />
      ) : dialog?.kind === "reschedule" ? (
        <RescheduleFixtureDialog
          {...handlers}
          fixture={dialog.fixture}
          timeZone={timeZone}
          onSaved={(words) => finish(words, shownHeadingId)}
        />
      ) : dialog?.kind === "postpone" || dialog?.kind === "cancel" ? (
        <MoveFixtureDialog
          {...handlers}
          fixture={dialog.fixture}
          move={dialog.kind}
          onSaved={(words) => finish(words, shownHeadingId)}
        />
      ) : dialog?.kind === "replace" ? (
        <ReplaceFixtureDialog
          {...handlers}
          fixture={dialog.fixture}
          pairingId={dialog.pairingId}
          onSaved={(words) => finish(words, shownHeadingId)}
        />
      ) : dialog?.kind === "history" ? (
        <FixtureHistoryDialog edition={edition} fixture={dialog.fixture} timeZone={timeZone} onOpenChange={handlers.onOpenChange} />
      ) : null}
    </div>
  );
}

/** Focuses the shown list's heading when it was chosen above, not when the tab opens. */
function useFocusWhenChosen(chosenRef: RefObject<boolean>) {
  useEffect(() => {
    if (chosenRef.current) {
      chosenRef.current = false;
      document.getElementById(shownHeadingId)?.focus();
    }
  }, [chosenRef]);
}

/** One round: its byes, then its fixtures by day, those without a date last. */
function RoundFixtures({
  edition,
  round,
  name,
  timeZone,
  actions,
  chosenRef,
}: Readonly<{
  edition: Edition;
  round: FixtureRound;
  name: string;
  timeZone: string;
  actions: FixtureActions;
  chosenRef: RefObject<boolean>;
}>) {
  useFocusWhenChosen(chosenRef);
  const fixtures = useFixtures(edition, { roundId: round.round.id });
  const items = fixtures.data?.pages.flatMap((page) => page.items) ?? [];
  return (
    <ViewerSection title={name} headingId={shownHeadingId}>
      {round.byes.length > 0 ? (
        <ul aria-label={`Byes of ${name}`} className="grid gap-1 text-sm">
          {round.byes.map((bye) => (
            <li key={bye.pairingCode} className="break-words">
              {bye.team?.name ?? "An entrant"}
              {bye.removed ? " (no longer an entrant)" : ""}
              <span className="text-muted-foreground">: a bye</span>
            </li>
          ))}
        </ul>
      ) : null}
      <FixturePages query={fixtures}>
        {items.length === 0 ? (
          <p className="text-muted-foreground">No fixtures in this round yet.</p>
        ) : (
          <FixtureDays items={items} edition={edition} timeZone={timeZone} actions={actions} level={4} />
        )}
      </FixturePages>
    </ViewerSection>
  );
}

/** Every draft with a conflict, whatever its round. */
function ConflictedFixtures({
  edition,
  timeZone,
  severalStages,
  actions,
  chosenRef,
}: Readonly<{
  edition: Edition;
  timeZone: string;
  severalStages: boolean;
  actions: FixtureActions;
  chosenRef: RefObject<boolean>;
}>) {
  useFocusWhenChosen(chosenRef);
  const fixtures = useFixtures(edition, { conflicts: true });
  const items = fixtures.data?.pages.flatMap((page) => page.items) ?? [];
  return (
    <ViewerSection title="Fixtures with conflicts" headingId={shownHeadingId}>
      <FixturePages query={fixtures}>
        {items.length === 0 ? (
          <p className="text-muted-foreground">No draft has a conflict.</p>
        ) : (
          groupBy(items, (item) => item.round.id).map((group) => (
            <section key={group.key} className="grid gap-3">
              <h4 className="font-semibold">{roundName(group.items[0]!, severalStages)}</h4>
              <FixtureDays items={group.items} edition={edition} timeZone={timeZone} actions={actions} level={5} />
            </section>
          ))
        )}
      </FixturePages>
    </ViewerSection>
  );
}

/** A list's fixtures once read, its refusal, and Show more while it has more. */
function FixturePages({ query, children }: Readonly<{ query: ReturnType<typeof useFixtures>; children: ReactNode }>) {
  return (
    <>
      {query.isError ? <ProblemAlert error={query.error} /> : null}
      {query.data ? children : query.isError ? null : <Loading />}
      {query.hasNextPage ? (
        <Button variant="outline" className="w-fit" disabled={query.isFetchingNextPage} onClick={() => void query.fetchNextPage()}>
          {query.isFetchingNextPage ? "Loading…" : "Show more"}
        </Button>
      ) : null}
    </>
  );
}

function FixtureDays({
  items,
  edition,
  timeZone,
  actions,
  level,
}: Readonly<{ items: readonly Fixture[]; edition: Edition; timeZone: string; actions: FixtureActions; level: 4 | 5 }>) {
  const Heading = level === 4 ? "h4" : "h5";
  const replaceableIds = replaceable(items);
  return groupBy(items, (item) => item.schedule?.localDate ?? "").map(({ key, items: ofDay }) => {
    const day = key ? formatWeekday(key) : "Without a date";
    return (
      <div key={key} className="grid gap-2">
        <Heading className="font-medium">{day}</Heading>
        <ul aria-label={day} className="grid gap-2">
          {ofDay.map((fixture) => (
            <FixtureItem key={fixture.id} fixture={fixture} edition={edition} timeZone={timeZone} actions={actions} replaces={replaceableIds.has(fixture.id)} />
          ))}
        </ul>
      </div>
    );
  });
}

function FixtureItem({
  fixture,
  edition,
  timeZone,
  actions,
  replaces,
}: Readonly<{ fixture: Fixture; edition: Edition; timeZone: string; actions: FixtureActions; replaces: boolean }>) {
  const name = fixtureName(fixture);
  const { offered, open } = actions;
  const draft = fixture.publication === "DRAFT";
  const waiting = !draft && fixture.status === "NOT_STARTED";
  const changeable = waiting || fixture.status === "POSTPONED";
  const buttons: Array<{ label: string; of: Open } | null> = [
    draft && offered(scheduleAction) ? { label: "Set date and venue", of: { kind: "schedule", fixture } } : null,
    draft && offered(discardAction) && fixture.source === "MANUAL" ? { label: "Delete fixture", of: { kind: "discard", fixture } } : null,
    changeable && offered(rescheduleAction) ? { label: "Reschedule", of: { kind: "reschedule", fixture } } : null,
    waiting && offered(postponeAction) ? { label: "Postpone", of: { kind: "postpone", fixture } } : null,
    changeable && offered(cancelAction) ? { label: "Cancel fixture", of: { kind: "cancel", fixture } } : null,
    replaces && fixture.pairingId !== null && offered(createAction)
      ? { label: "Add a replacement", of: { kind: "replace", fixture, pairingId: fixture.pairingId } }
      : null,
  ];
  const shownButtons = buttons.filter((button) => button !== null);
  const removed = [fixture.home, fixture.away].filter((side) => side.removed).map(sideName);
  // A draft or a published fixture still to start says which it is; any other status implies it is published.
  const status = fixture.status === "NOT_STARTED" ? fixture.publication : fixture.status;
  return (
    <li className="grid min-w-0 gap-2 rounded-md border p-3">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="grid min-w-0 gap-0.5">
          <p className="break-words font-medium">{fixtureName(fixture)}</p>
          <p className="break-words text-sm text-muted-foreground">
            {[
              fixture.schedule ? startTime(fixture.schedule, timeZone) : fixture.status === "CANCELLED" ? "No date" : "No date yet",
              // No venue will be confirmed for a cancelled one.
              ...(fixture.venue
                ? [`${fixture.venue.name}, ${fixture.venue.city}`]
                : fixture.status === "CANCELLED"
                  ? []
                  : ["Venue to be confirmed"]),
              ...(fixture.source === "MANUAL" ? ["added by hand"] : []),
            ].join(" · ")}
          </p>
        </div>
        <StatusBadge status={status} />
      </div>
      {removed.length > 0 ? (
        <p className="text-sm">{`${removed.join(" and ")} ${removed.length === 1 ? "is" : "are"} no longer in the edition.`}</p>
      ) : null}
      {fixture.structureChanged ? <p className="text-sm">It isn&apos;t of the published draw.</p> : null}
      {fixture.conflicts.length > 0 ? (
        <ConflictList fixture={fixture} conflicts={fixture.conflicts} editionId={edition.id} timeZone={timeZone} />
      ) : null}
      {shownButtons.length > 0 || !draft ? (
        <div className="flex flex-wrap gap-2">
          {shownButtons.map(({ label, of }) => (
            <Button key={of.kind} variant="outline" aria-label={`${label}: ${name}`} onClick={() => open(of)} {...actions.disabled}>
              {label}
            </Button>
          ))}
          {draft ? null : (
            <Button variant="outline" aria-label={`History: ${name}`} onClick={() => open({ kind: "history", fixture })}>
              History
            </Button>
          )}
        </div>
      ) : null}
    </li>
  );
}

/** Says what generating makes and, counted when it opens, which drafts of an earlier draw it deletes first. */
function GenerateDialog({
  edition,
  onOpenChange,
  onGenerated,
  onCloseAutoFocus,
}: Readonly<{
  edition: Edition;
  onOpenChange: (open: boolean) => void;
  onGenerated: (words: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  const generate = useGenerateFixtures(edition);
  const reload = useReloadFixtures(edition);
  const drafts = useDrafts(edition);
  // Counted again on opening: an earlier count isn't shown as if it were this one.
  const counted = drafts.isSuccess && !drafts.isFetching;
  const replaced = replacedDrafts(drafts.data ?? []);
  const deletes = counted && replaced.total > 0 ? `First it deletes ${replacedWords(replaced.total, replaced.manual)}.` : null;
  const note = deletes ?? (counted || drafts.isError ? null : "Checking which drafts it deletes first…");
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Generate fixtures: ${edition.label}`}
      description={
        <>
          Each pairing of the published draw without a fixture gets a draft, without a date. Drafts aren&apos;t public.
          {note ? <span className="mt-2 block font-medium text-foreground">{note}</span> : null}
        </>
      }
      confirmLabel="Generate fixtures"
      destructive={deletes !== null}
      pending={generate.isPending}
      error={generate.error ?? drafts.error}
      confirmDisabled={!counted}
      onConfirm={() => generate.mutate(undefined, { onSuccess: (generated) => onGenerated(generatedWords(generated)) })}
      onReload={() => {
        void reload();
        onOpenChange(false);
      }}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}
