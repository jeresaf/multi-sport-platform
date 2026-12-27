"use client";

// The edition's Fixtures tab (S10 D23, T6a1; for `fixture.read`): the rounds with their counts, then one round's fixtures by
// day with its byes, or every fixture with a conflict, which to show being in the address (`?round=`, `?conflicts=true`). **Generate
// fixtures** for its action holder, saying first which drafts it deletes. Times are by each fixture's own clocks.
import { Button } from "@msp/ui/components/button";
import { cn } from "@msp/ui/lib/utils";
import { TriangleAlert } from "lucide-react";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useRef, useState, type ReactNode, type RefObject } from "react";
import { ActionDialog } from "@/components/action-dialog";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { UnavailableNote } from "@/components/unavailable-note";
import { ViewerSection } from "@/components/viewer/facts";
import { useTenantTimeZoneOnceRead } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { editionsClosedNote, type Competition } from "../../../competitions-data";
import type { Edition } from "../edition-data";
import {
  conflictWords,
  fixtureName,
  formatWeekday,
  generateAction,
  generatedWords,
  groupBy,
  replacedWords,
  replacesDrafts,
  roundCounts,
  roundDays,
  roundName,
  sideName,
  startTime,
  totalOf,
  useFixtureRounds,
  useFixtures,
  useGenerateFixtures,
  useReloadFixtures,
  useReplacedDrafts,
  type Fixture,
  type FixtureRound,
  type FixtureRounds,
} from "../fixture-data";

/** The rounds' heading, focused after generating. */
const roundsHeadingId = "fixture-rounds";
/** The shown fixtures' heading, focused when another round is chosen. */
const shownHeadingId = "fixture-shown";
const refusalId = "fixture-actions-unavailable";
const blockedId = "fixture-actions-blocked";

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
  const [generating, setGenerating] = useState(false);
  const [announcement, setAnnouncement] = useState("");
  const done = useRef(false);
  // Choosing what to show replaces the list below: its heading then takes the focus, so it is heard.
  const chosenRef = useRef(false);

  if (rounds.isError) {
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

  const refusal = can(generateAction) ? null : unavailable(generateAction);
  const blocked =
    edition.status === "CANCELLED"
      ? "The edition is cancelled: its fixtures stay as they are."
      : ((competition ? editionsClosedNote(competition) : null) ??
        (structurePublished ? null : "Publish the draw on the Structure tab first: fixtures are made from its pairings."));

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
      {can(generateAction) || refusal ? (
        <div className="grid gap-2">
          <Button
            className="w-fit"
            variant={items.some((item) => totalOf(item) > 0) ? "outline" : "default"}
            onClick={() => {
              setAnnouncement("");
              setGenerating(true);
            }}
            {...(refusal || blocked
              ? {
                  disabled: true,
                  "aria-describedby": [...(refusal ? [refusalId] : []), ...(blocked ? [blockedId] : [])].join(" "),
                }
              : {})}
          >
            Generate fixtures
          </Button>
          {refusal ? <UnavailableNote id={refusalId} reason={refusal} /> : null}
          {blocked ? (
            <p id={blockedId} className="text-sm text-muted-foreground">
              {blocked}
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
        <ConflictedFixtures edition={edition} timeZone={timeZone} severalStages={severalStages} chosenRef={chosenRef} />
      ) : shown ? (
        <RoundFixtures
          key={shown.round.id}
          edition={edition}
          round={shown}
          name={roundName(shown, severalStages)}
          timeZone={timeZone}
          chosenRef={chosenRef}
        />
      ) : null}

      {generating ? (
        <GenerateDialog
          edition={edition}
          rounds={rounds.data}
          onOpenChange={(open) => !open && setGenerating(false)}
          onGenerated={(words) => {
            done.current = true;
            setAnnouncement(words);
            setGenerating(false);
          }}
          onCloseAutoFocus={(event) => {
            if (done.current) {
              done.current = false;
              event.preventDefault();
              document.getElementById(roundsHeadingId)?.focus();
            }
          }}
        />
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
  chosenRef,
}: Readonly<{ edition: Edition; round: FixtureRound; name: string; timeZone: string; chosenRef: RefObject<boolean> }>) {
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
          <FixtureDays items={items} edition={edition} timeZone={timeZone} level={4} />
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
  chosenRef,
}: Readonly<{ edition: Edition; timeZone: string; severalStages: boolean; chosenRef: RefObject<boolean> }>) {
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
              <FixtureDays items={group.items} edition={edition} timeZone={timeZone} level={5} />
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
  level,
}: Readonly<{ items: readonly Fixture[]; edition: Edition; timeZone: string; level: 4 | 5 }>) {
  const Heading = level === 4 ? "h4" : "h5";
  return groupBy(items, (item) => item.schedule?.localDate ?? "").map(({ key, items: ofDay }) => {
    const day = key ? formatWeekday(key) : "Without a date";
    return (
      <div key={key} className="grid gap-2">
        <Heading className="font-medium">{day}</Heading>
        <ul aria-label={day} className="grid gap-2">
          {ofDay.map((fixture) => (
            <FixtureItem key={fixture.id} fixture={fixture} edition={edition} timeZone={timeZone} />
          ))}
        </ul>
      </div>
    );
  });
}

function FixtureItem({ fixture, edition, timeZone }: Readonly<{ fixture: Fixture; edition: Edition; timeZone: string }>) {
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
              fixture.schedule ? startTime(fixture.schedule, timeZone) : "No date yet",
              fixture.venue ? `${fixture.venue.name}, ${fixture.venue.city}` : "Venue to be confirmed",
              ...(fixture.source === "MANUAL" ? ["added by hand"] : []),
            ].join(" · ")}
          </p>
        </div>
        <StatusBadge status={status} />
      </div>
      {removed.length > 0 ? (
        <p className="text-sm">{`${removed.join(" and ")} ${removed.length === 1 ? "is" : "are"} no longer in the edition.`}</p>
      ) : null}
      {fixture.structureChanged ? <p className="text-sm">It is of an earlier draw.</p> : null}
      {fixture.conflicts.length > 0 ? (
        <ul aria-label={`Conflicts of ${fixtureName(fixture)}`} className="grid gap-1 text-sm">
          {fixture.conflicts.map((conflict) => (
            <li key={`${conflict.code}-${conflict.other?.id ?? ""}`} className="flex items-start gap-2">
              <TriangleAlert
                aria-hidden="true"
                className={cn("mt-0.5 size-4 shrink-0", conflict.severity === "REFUSE" ? "text-destructive" : "text-warning")}
              />
              <span className="min-w-0 break-words">
                <span className="font-medium">{conflict.severity === "REFUSE" ? "Fix before publishing" : "Check"}</span>
                {`: ${conflictWords(conflict, fixture, edition.id, timeZone)}`}
              </span>
            </li>
          ))}
        </ul>
      ) : null}
    </li>
  );
}

/** Says what generating makes and, counted when it opens, which drafts of an earlier draw it deletes first. */
function GenerateDialog({
  edition,
  rounds,
  onOpenChange,
  onGenerated,
  onCloseAutoFocus,
}: Readonly<{
  edition: Edition;
  rounds: FixtureRounds;
  onOpenChange: (open: boolean) => void;
  onGenerated: (words: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>) {
  const generate = useGenerateFixtures(edition);
  const reload = useReloadFixtures(edition);
  const replaces = replacesDrafts(rounds);
  const replaced = useReplacedDrafts(edition, replaces);
  // Counted again on opening: an earlier count isn't shown as if it were this one.
  const counted = !replaces || (replaced.isSuccess && !replaced.isFetching);
  const deletes = !replaces
    ? null
    : counted && replaced.data
      ? replaced.data.total > 0
        ? `First it deletes ${replacedWords(replaced.data.total, replaced.data.manual)}.`
        : null
      : replaced.isError
        ? null
        : "Counting the drafts of an earlier draw, which are deleted first…";
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Generate fixtures: ${edition.label}`}
      description={
        <>
          Each pairing of the published draw without a fixture gets a draft, without a date. Drafts aren&apos;t public.
          {deletes ? <span className="mt-2 block font-medium text-foreground">{deletes}</span> : null}
        </>
      }
      confirmLabel="Generate fixtures"
      destructive={deletes !== null}
      pending={generate.isPending}
      error={generate.error ?? replaced.error}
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
