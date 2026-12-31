"use client";

// The edition's Structure tab (S09 D13, D21): where the structure is (not drawn, drawn, published) and whether the draw
// still matches the edition; the current draw (how it drew, its seed, an override's reason, its hash); the stages with
// their rounds and pairings, entrants named as on the edition's start; the earlier draws. **Run the draw** (an order
// given with Move up and Move down when the format seeds or places by hand), **Override the draw** (a manual order and
// a reason, when the format seeds or draws at random), **Publish** and **Reopen** (with a reason), each for its action
// holder; everyone with `stage.read` reads the tab. Words come from the format and the entrants (AR-29).
import { Button } from "@msp/ui/components/button";
import { slotWords } from "@msp/ui/lib/words";
import Link from "next/link";
import { useRef, useState } from "react";
import { ActionDialog } from "@/components/action-dialog";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { RefreshAlert, unread } from "@/components/refresh-alert";
import { UnavailableNote } from "@/components/unavailable-note";
import { Facts, ViewerSection } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { formatDateTime, useTenantTimeZone } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useFormat, useFormats } from "../../../../formats/formats-data";
import { editionsClosedNote, type Competition } from "../../../competitions-data";
import type { Edition } from "../edition-data";
import { registrationStatusWords, useRegistrations } from "../registration-data";
import {
  byesFor,
  drawAction,
  drawOverridable,
  drawTakesOrder,
  overrideAction,
  publishAction,
  reopenAction,
  seedingOf,
  seedingWords,
  staleWords,
  startingOrder,
  useDraws,
  usePublishStructure,
  useReloadStructure,
  useReopenStructure,
  useRunDraw,
  useStructure,
  type Draw,
  type PairingSide,
  type Structure,
} from "../structure-data";
import { DrawOrderDialog } from "./draw-order-dialog";

/** The structure's heading, focused after a command. */
const currentHeadingId = "structure-current";
const actionsNoteId = "structure-actions-note";

type Command = "run" | "order" | "override" | "publish" | "reopen";

const statusWords: Readonly<Record<Structure["status"], string>> = {
  NONE: "Not drawn",
  DRAFT: "Drawn, not published",
  PUBLISHED: "Published",
};

function sideWords(side: PairingSide): string {
  if (side.kind === "ENTRANT" && side.entrant) {
    const removed = side.entrant.status === "WITHDRAWN" || side.entrant.status === "DISQUALIFIED";
    const status = registrationStatusWords[side.entrant.status].toLowerCase();
    return removed ? `${side.entrant.team.name} (${status})` : side.entrant.team.name;
  }
  return slotWords(side.kind, side.pairing) ?? "Bye";
}

/** Where the Fixtures tab is, null for who can't read it; following the link focuses its heading. */
type FixturesLink = Readonly<{ fixturesHref: string | null; onFollow: () => void }>;

export function StructureTab({
  edition,
  competition,
  fixturesHref,
  onFollow,
}: Readonly<{ edition: Edition; competition: Pick<Competition, "name" | "status"> | undefined }> & FixturesLink) {
  const { can, unavailable } = useTenantWorkspace();
  const timeZone = useTenantTimeZone();
  const structure = useStructure(edition);
  const draws = useDraws(edition);
  const format = useFormat(edition.rules.format.code, edition.rules.format.version);
  // A draw names its own format: a stale or earlier one may have read another.
  const formats = useFormats();
  const registrations = useRegistrations(edition);
  const [command, setCommand] = useState<Command | null>(null);
  const [announcement, setAnnouncement] = useState("");
  const done = useRef(false);

  const failed = unread([structure, format]);
  if (failed) {
    return <ProblemAlert error={failed.error} />;
  }
  if (!structure.data || !format.data) {
    return <Loading />;
  }
  const read = structure.data;
  const definition = format.data;
  const seeding = seedingOf(edition, definition);
  const entrants = registrations.data
    ? registrations.data.items
        .filter((item) => item.status === "APPROVED")
        .map((item) => ({ id: item.id, name: item.team.name }))
    : null;
  const { min, max } = definition.participants;
  const entrantsShort =
    entrants !== null && (entrants.length < min || entrants.length > max)
      ? `The format takes ${min} to ${max} approved entrants; there are ${entrants.length}.`
      : null;

  // What can be done here, by whom; closed (an archived competition, a cancelled edition) says why.
  const closed =
    edition.status === "CANCELLED"
      ? "The edition is cancelled: its structure stays as it is."
      : competition
        ? editionsClosedNote(competition)
        : null;
  const offered: Command[] =
    read.status === "PUBLISHED"
      ? ["reopen"]
      : [
          drawTakesOrder(seeding) ? ("order" as const) : ("run" as const),
          ...(drawOverridable(seeding) ? (["override"] as const) : []),
          ...(read.status === "DRAFT" ? (["publish"] as const) : []),
        ];
  const actionOf: Record<Command, string> = {
    run: drawAction,
    order: drawAction,
    override: overrideAction,
    publish: publishAction,
    reopen: reopenAction,
  };
  const shown = offered.filter((item) => can(actionOf[item]) || unavailable(actionOf[item]) !== null);
  const refusal = shown.flatMap((item) => (can(actionOf[item]) ? [] : [unavailable(actionOf[item])]))[0] ?? null;
  // A drawn order needs the entrants read; a draw needs the format's number of them.
  const needsEntrants = (item: Command) => item === "order" || item === "override";
  const blockedWhy = (item: Command): string | null => {
    if (item === "publish") return read.stale ? "Run the draw again first: it no longer matches the edition." : null;
    if (item === "reopen") return null;
    if (needsEntrants(item) && entrants === null) {
      if (!can("registration.read")) return "Giving an order needs the entrants, which you can't read.";
      return registrations.isError ? "The entrants couldn't be read: reload the page to give an order." : "Reading the entrants…";
    }
    return entrantsShort;
  };
  const labels: Record<Command, string> = {
    run: read.status === "DRAFT" ? "Run the draw again" : "Run the draw",
    order: read.status === "DRAFT" ? "Run the draw again" : "Run the draw",
    override: "Override the draw",
    publish: "Publish",
    reopen: "Reopen",
  };
  // Each disabled button points to its own reasons: not held (the refusal), closed, or what it waits for.
  const refusalId = `${actionsNoteId}-unavailable`;
  const notes = [
    ...(closed ? [closed] : []),
    ...new Set(shown.map(blockedWhy).filter((note): note is string => note !== null)),
  ];
  const noteId = (note: string) => `${actionsNoteId}-${notes.indexOf(note)}`;
  const reasonsOf = (item: Command) =>
    [
      ...(can(actionOf[item]) ? [] : [refusalId]),
      ...(closed ? [noteId(closed)] : []),
      ...(blockedWhy(item) ? [noteId(blockedWhy(item)!)] : []),
    ].join(" ");

  const saved = (message: string) => {
    done.current = true;
    setAnnouncement(message);
    setCommand(null);
  };
  const closeFocus = (event: Event) => {
    const target = done.current ? document.getElementById(currentHeadingId) : null;
    done.current = false;
    if (target) {
      event.preventDefault();
      target.focus();
    }
  };
  const byes = entrants ? byesFor(definition, entrants.length, seeding === "MANUAL" || command === "override") : 0;
  const current = read.draw;
  const earlier = (draws.data?.items ?? []).filter((draw) => !draw.current);
  const formatNameOf = (code: string) =>
    code === definition.code ? definition.name : (formats.data?.items.find((item) => item.code === code)?.name ?? humanizeCode(code));

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <p role="status" className="sr-only">
        {announcement}
      </p>
      <RefreshAlert reads={[structure, format]} />
      {shown.length > 0 ? (
        <div className="grid gap-2">
          <div className="flex flex-wrap gap-2">
            {shown.map((item) => {
              const why = blockedWhy(item);
              const held = can(actionOf[item]) && closed === null && why === null;
              return (
                <Button
                  key={item}
                  variant={item === "publish" || (item !== "override" && read.status === "NONE") ? "default" : "outline"}
                  onClick={() => setCommand(item)}
                  {...(held ? {} : { disabled: true, "aria-describedby": reasonsOf(item) })}
                >
                  {labels[item]}
                </Button>
              );
            })}
          </div>
          {refusal ? <UnavailableNote id={refusalId} reason={refusal} /> : null}
          {notes.length > 0 ? (
            <div className="grid gap-1 text-sm text-muted-foreground">
              {notes.map((note) => (
                <p key={note} id={noteId(note)}>
                  {note}
                </p>
              ))}
            </div>
          ) : null}
        </div>
      ) : null}

      <ViewerSection title={statusWords[read.status]} headingId={currentHeadingId}>
        {read.status === "DRAFT" && read.stale ? (
          <div role="note" className="grid gap-1 rounded-md border border-warning p-3">
            <p className="font-medium">The draw no longer matches the edition</p>
            {read.staleReasons.map((reason) => (
              <p key={reason} className="text-sm">
                {staleWords[reason]}
              </p>
            ))}
          </div>
        ) : null}
        {current ? (
          <DrawFacts draw={current} timeZone={timeZone} formatName={formatNameOf(current.formatCode)} />
        ) : (
          <p className="text-muted-foreground">
            {seeding === "RANDOM"
              ? "Running the draw takes the approved entrants at random, with a seed that is kept."
              : drawTakesOrder(seeding)
                ? "Running the draw takes the approved entrants in the order you give."
                : "Running the draw takes the approved entrants in the order they were registered."}{" "}
            {`${definition.name} makes the rounds and pairings from them; publishing makes them the edition's structure.`}
          </p>
        )}
      </ViewerSection>

      {read.stages.map((stage) => (
        <ViewerSection key={stage.code} title={humanizeCode(stage.code)}>
          <ol aria-label={`Rounds of ${humanizeCode(stage.code)}`} className="grid gap-4 tablet:grid-cols-2 desktop:grid-cols-3">
            {stage.rounds.map((round) => (
              <li key={round.code} className="grid content-start gap-2 rounded-md border p-3">
                <h4 className="font-medium">
                  {humanizeCode(round.code)}
                  {round.bracketPlaces !== null ? (
                    <span className="font-normal text-muted-foreground">{` · ${round.bracketPlaces} left`}</span>
                  ) : null}
                </h4>
                <ol aria-label={`Pairings of ${humanizeCode(round.code)}`} className="grid gap-1 text-sm">
                  {round.pairings.map((pairing) => (
                    <li key={pairing.code} className="break-words">
                      {pairing.bye ? (
                        <>
                          {sideWords(pairing.home.kind === "BYE" ? pairing.away : pairing.home)}
                          <span className="text-muted-foreground">: a bye</span>
                        </>
                      ) : (
                        <>
                          {sideWords(pairing.home)}
                          <span className="text-muted-foreground"> v </span>
                          {sideWords(pairing.away)}
                        </>
                      )}
                    </li>
                  ))}
                </ol>
              </li>
            ))}
          </ol>
        </ViewerSection>
      ))}

      {draws.isError ? <ProblemAlert error={draws.error} /> : null}
      {earlier.length > 0 ? (
        <ViewerSection title="Earlier draws">
          <ol aria-label="Earlier draws" className="grid gap-3">
            {earlier.map((draw) => (
              <li key={draw.id} className="rounded-md border p-3">
                <DrawFacts draw={draw} timeZone={timeZone} formatName={formatNameOf(draw.formatCode)} />
              </li>
            ))}
          </ol>
        </ViewerSection>
      ) : null}

      {command === "run" ? (
        <RunDrawDialog
          edition={edition}
          replaces={read.status === "DRAFT"}
          random={seeding === "RANDOM"}
          onOpenChange={(open) => !open && setCommand(null)}
          onSaved={saved}
          onCloseAutoFocus={closeFocus}
        />
      ) : null}
      {(command === "order" || command === "override") && entrants ? (
        <DrawOrderDialog
          edition={edition}
          mode={command === "order" ? "run" : "override"}
          start={startingOrder(entrants, byes)}
          seeded={seeding === "SEEDED"}
          replaces={read.status === "DRAFT"}
          onOpenChange={(open) => !open && setCommand(null)}
          onSaved={saved}
          onCloseAutoFocus={closeFocus}
        />
      ) : null}
      {command === "publish" && current ? (
        <PublishDialog
          edition={edition}
          drawId={current.id}
          onOpenChange={(open) => !open && setCommand(null)}
          onSaved={saved}
          onCloseAutoFocus={closeFocus}
        />
      ) : null}
      {command === "reopen" ? (
        <ReopenDialog
          edition={edition}
          fixturesHref={fixturesHref}
          onFollow={onFollow}
          onOpenChange={(open) => !open && setCommand(null)}
          onSaved={saved}
          onCloseAutoFocus={closeFocus}
        />
      ) : null}
    </div>
  );
}

/** A draw's facts: how it drew (the format's draw, or a manual order and why), its seed, when, and its hash. */
function DrawFacts({ draw, timeZone, formatName }: Readonly<{ draw: Draw; timeZone: string; formatName: string }>) {
  const seeding = draw.seeding === "SEEDED" || draw.seeding === "RANDOM" || draw.seeding === "MANUAL" ? draw.seeding : null;
  return (
    <Facts
      items={[
        ["Drawn", formatDateTime(draw.drawnAt, timeZone)],
        [
          "How",
          draw.kind === "OVERRIDE"
            ? "A manual order, overriding the format's draw"
            : seeding
              ? seedingWords[seeding]
              : "In the order the entrants were registered",
        ],
        ...(draw.kind === "OVERRIDE" && draw.reason ? ([["Reason", draw.reason]] as const) : []),
        ...(seeding === "RANDOM" && draw.kind === "RUN" ? ([["Seed", draw.seed]] as const) : []),
        ["Format", `${formatName} (version ${draw.formatVersion})`],
        ["Content hash", <code key="hash" className="break-all text-xs">{draw.outputHash}</code>],
      ]}
    />
  );
}

type DialogProps = Readonly<{
  edition: Edition;
  onOpenChange: (open: boolean) => void;
  onSaved: (announcement: string) => void;
  onCloseAutoFocus: (event: Event) => void;
}>;

/** Runs the format's draw as it is: at random (the server draws the seed) or in registration order. */
function RunDrawDialog({
  edition,
  replaces,
  random,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: DialogProps & Readonly<{ replaces: boolean; random: boolean }>) {
  const run = useRunDraw(edition);
  const reload = useReloadStructure(edition);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Run the draw: ${edition.label}`}
      description={`${
        random
          ? "The approved entrants are drawn at random; the seed is kept, so the draw can be checked."
          : "The approved entrants are drawn in the order they were registered."
      }${replaces ? " This replaces the draw that isn't published; every draw is kept in the history." : ""}`}
      confirmLabel="Run the draw"
      pending={run.isPending}
      error={run.error}
      onConfirm={() => run.mutate(null, { onSuccess: () => onSaved("The draw ran: its rounds are below.") })}
      onReload={() => void reload()}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

/** Publishes the draw shown when it opened; another draw since, or a stale one, is refused with what to do. */
function PublishDialog({
  edition,
  drawId: shownDrawId,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: DialogProps & Readonly<{ drawId: string }>) {
  // A read behind the dialog can bring another draw, which nobody has looked at.
  const [drawId] = useState(shownDrawId);
  const publish = usePublishStructure(edition);
  const reload = useReloadStructure(edition);
  const replaced = isApiProblem(publish.error, "STAGE_DRAW_NOT_CURRENT") || isApiProblem(publish.error, "STAGE_DRAW_STALE");
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Publish the structure: ${edition.label}`}
      description={`These rounds and pairings become the edition's structure.${
        edition.rules.currentVersion === null
          ? " The draft's rules freeze as version 1: from then on they change only by an amendment."
          : ""
      }`}
      confirmLabel="Publish"
      pending={publish.isPending}
      error={publish.error}
      confirmDisabled={replaced}
      errorDetail={replaced ? "Close this and read the structure again." : undefined}
      onConfirm={() =>
        publish.mutate(drawId, {
          onSuccess: () => onSaved("The structure is published."),
          onError: (error) => {
            if (isApiProblem(error, "STAGE_DRAW_NOT_CURRENT") || isApiProblem(error, "STAGE_DRAW_STALE")) void reload();
          },
        })
      }
      onReload={() => void reload()}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}

/** Reopens the published structure with a reason, so it can be drawn again; the rules stay frozen. */
function ReopenDialog({
  edition,
  fixturesHref,
  onFollow,
  onOpenChange,
  onSaved,
  onCloseAutoFocus,
}: DialogProps & FixturesLink) {
  const reopen = useReopenStructure(edition);
  const reload = useReloadStructure(edition);
  return (
    <ActionDialog
      open
      onOpenChange={onOpenChange}
      title={`Reopen the structure: ${edition.label}`}
      description="The structure goes back to a draft so the draw can run again; the rules stay frozen."
      confirmLabel="Reopen"
      withReason
      reasonHint="Kept in the structure's history and the audit trail with your name. Don't include personal details."
      pending={reopen.isPending}
      error={reopen.error}
      errorDetail={
        isApiProblem(reopen.error, "STAGE_STRUCTURE_IN_USE") && fixturesHref ? (
          <Link
            href={fixturesHref}
            scroll={false}
            onClick={() => {
              onFollow();
              onOpenChange(false);
            }}
            className="inline-flex min-h-11 items-center underline underline-offset-4"
          >
            Go to fixtures
          </Link>
        ) : undefined
      }
      onConfirm={(reason) => reopen.mutate(reason ?? "", { onSuccess: () => onSaved("The structure is reopened as a draft.") })}
      onReload={() => void reload()}
      onCloseAutoFocus={onCloseAutoFocus}
    />
  );
}
