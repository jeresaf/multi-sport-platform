"use client";

// Quick match (S10 D20): choose the competition or create one, then the rules, the teams, the day, the time and the venue;
// the rest is done for the user. Conflicts are reviewed as Publish fixtures does. When a step fails, the dialog says what
// exists already and links to the edition's Fixtures tab, where it can be finished.
import { zodResolver } from "@hookform/resolvers/zod";
import { Button } from "@msp/ui/components/button";
import { Checkbox } from "@msp/ui/components/checkbox";
import { Label } from "@msp/ui/components/label";
import { Zap } from "lucide-react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { useForm, useWatch } from "react-hook-form";
import { CommandDialog } from "@/components/command-dialog";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { applyFieldErrors, needsAlert } from "@/lib/form-errors";
import { useTenantTimeZone } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useRulesetTemplates } from "../rules-templates/rules-templates-data";
import { ConflictList } from "./[competitionId]/editions/[editionId]/fixture-conflicts";
import { publishConflicts } from "./[competitionId]/editions/fixture-commands";
import { nameHolder, useCreateCompetition } from "./competitions-data";
import { canRetry, labelHolder, progressWords, quickMatchTemplates, useQuickMatch } from "./quick-match-data";
import {
  ChooseCompetition,
  choiceFields,
  choiceSchema,
  MatchFields,
  matchFields,
  matchSchema,
  type ChoiceValues,
  type MatchCompetition,
  type MatchValues,
} from "./quick-match-steps";

const summaryId = "quick-match-summary";
const noRulesId = "quick-match-no-rules";
const reviewedId = "quick-match-reviewed-label";
const linkClass = "text-primary underline-offset-4 hover:underline";

/** Opens Quick match; `disabledBy` is the id of what says why it can't be used now. */
export function QuickMatchButton({
  competition,
  disabledBy,
}: Readonly<{
  /** The competition it is for; left out, the dialog asks. */
  competition?: MatchCompetition;
  disabledBy: string | null;
}>) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <Button
        variant="outline"
        disabled={disabledBy !== null}
        aria-describedby={disabledBy ?? undefined}
        onClick={() => setOpen(true)}
      >
        <Zap aria-hidden="true" />
        Quick match
      </Button>
      {open ? <QuickMatchDialog competition={competition} onClose={() => setOpen(false)} /> : null}
    </>
  );
}

function QuickMatchDialog({ competition: given, onClose }: Readonly<{ competition?: MatchCompetition; onClose: () => void }>) {
  const { tenant } = useTenantWorkspace();
  const timeZone = useTenantTimeZone();
  const router = useRouter();
  // The competition it opened on, else the one chosen or created in the first step.
  const [competition, setCompetition] = useState<MatchCompetition | null>(given ?? null);
  const [created, setCreated] = useState(false);
  const [reviewed, setReviewed] = useState(false);
  const create = useCreateCompetition();
  const { progress, run } = useQuickMatch(competition?.id ?? "");
  const templates = useRulesetTemplates();
  const rules = competition && templates.data ? quickMatchTemplates(templates.data.items, competition.variant) : null;
  const choice = useForm<ChoiceValues>({
    resolver: zodResolver(choiceSchema),
    defaultValues: { mode: "EXISTING", competitionId: "", variant: "", name: "" },
  });
  const mode = useWatch({ control: choice.control, name: "mode" });
  const match = useForm<MatchValues>({
    resolver: zodResolver(matchSchema),
    defaultValues: {
      templateCode: "",
      date: "",
      time: "",
      homeTeamId: "",
      awayTeamId: "",
      venue: "HOME",
      venueId: "",
      label: "",
    },
  });
  // The chosen record, whose name and sport the next step says.
  const [found, setFound] = useState<MatchCompetition | null>(null);
  useEffect(() => {
    applyFieldErrors(create.error, choiceFields, choice.setError);
  }, [create.error, choice.setError]);
  useEffect(() => {
    applyFieldErrors(run.error, matchFields, match.setError);
  }, [run.error, match.setError]);

  // The second step replaces the first under the focus: it starts from what it is about.
  const intro = useRef<HTMLParagraphElement>(null);
  const chosenHere = given === undefined && competition !== null;
  useEffect(() => {
    if (chosenHere) intro.current?.focus();
  }, [chosenHere]);

  const editionHref = (id: string) => `${tenantPath(tenant.slug)}/competitions/${competition?.id}/editions/${id}?tab=fixtures`;
  const refused = publishConflicts(run.error);
  const stopped = progress !== null && run.error !== null && !canRetry(run.error);
  const waitsForTick = refused?.confirmable === true && !reviewed;
  const pending = create.isPending || run.isPending;
  const error = competition === null ? create.error : run.error;
  const heldName = competition === null ? nameHolder(error)?.name : undefined;
  const heldLabel = labelHolder(error);

  const submitChoice = choice.handleSubmit((values) => {
    if (values.mode === "EXISTING") {
      setCompetition(found);
      return;
    }
    create.mutate(
      { variant: values.variant, name: values.name.trim(), shortName: null, governingOrganisationId: null, description: null },
      {
        onSuccess: ({ id, name, variant }) => {
          setCreated(true);
          setCompetition({ id, name, variant });
        },
      },
    );
  });
  const submitMatch = match.handleSubmit((values) =>
    run.mutate(
      { match: values, conflictsReviewed: refused?.confirmable === true && reviewed },
      {
        onSuccess: (edition) => {
          onClose();
          router.push(editionHref(edition.id));
        },
        // Whatever it lists now is reviewed anew.
        onError: () => setReviewed(false),
      },
    ),
  );

  return (
    <CommandDialog
      title={given ? `Quick match: ${given.name}` : "Quick match"}
      description="Two teams, one day: it makes the edition and its fixture, and publishes the fixture at once."
      submitLabel={
        competition === null
          ? mode === "NEW"
            ? "Create and continue"
            : "Next"
          : progress === null
            ? "Create and publish"
            : refused
              ? "Publish fixture"
              : "Try again"
      }
      dismissLabel={created || progress ? "Close" : "Cancel"}
      pending={pending}
      error={error}
      showAlert={
        error !== null &&
        (progress !== null ||
          heldName !== undefined ||
          heldLabel !== null ||
          needsAlert(error, competition === null ? choiceFields : matchFields))
      }
      errorDetail={
        heldName !== undefined ? (
          <p>{`${heldName} exists already: choose it instead of creating it.`}</p>
        ) : heldLabel && competition ? (
          <p>
            <Link href={editionHref(heldLabel.id)} className={linkClass}>
              {heldLabel.label}
            </Link>{" "}
            has it. If that is this contest, finish it there; for another that day, give a label of its own.
          </p>
        ) : null
      }
      confirmDisabled={stopped || waitsForTick || (competition !== null && !rules?.length)}
      confirmDescribedBy={stopped ? summaryId : waitsForTick ? reviewedId : rules?.length === 0 ? noRulesId : undefined}
      onSubmit={() => void (competition === null ? submitChoice() : submitMatch())}
      onOpenChange={(open) => !open && onClose()}
    >
      {competition === null ? (
        <ChooseCompetition form={choice} disabled={pending} onFound={setFound} />
      ) : (
        <>
          <div className="grid gap-2">
            {given ? null : (
              <p ref={intro} tabIndex={-1} className="rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring">
                {created ? `${competition.name} was created. Now its first contest.` : `For ${competition.name}.`}
              </p>
            )}
            {/* Always there, so that what it comes to say is read out. */}
            <div id={summaryId} role="status" className="font-medium">
              {run.isPending ? "Making and publishing the fixture…" : progress ? progressWords(progress) : null}
            </div>
            {progress && !run.isPending ? (
              <p>
                <Link href={editionHref(progress.edition.id)} className={linkClass}>
                  Finish it on the edition&apos;s Fixtures tab
                </Link>
              </p>
            ) : null}
          </div>
          {progress === null ? (
            rules === null ? (
              templates.isError ? <ProblemAlert error={templates.error} /> : <Loading />
            ) : rules.length === 0 ? (
              <p id={noRulesId}>No rules for a single contest are published for this sport yet.</p>
            ) : (
              <MatchFields form={match} competition={competition} rules={rules} disabled={pending} />
            )
          ) : null}
          {refused && progress?.fixture ? (
            <ConflictList
              fixture={progress.fixture}
              conflicts={refused.items.flatMap((item) => item.conflicts)}
              editionId={progress.edition.id}
              timeZone={timeZone}
            />
          ) : null}
          {refused?.confirmable ? (
            <div className="flex min-h-11 items-center gap-3">
              <Checkbox
                id="quick-match-reviewed"
                checked={reviewed}
                onCheckedChange={(checked) => setReviewed(checked === true)}
              />
              <Label id={reviewedId} htmlFor="quick-match-reviewed" className="font-normal">
                I&apos;ve reviewed these conflicts: publish anyway
              </Label>
            </div>
          ) : null}
        </>
      )}
    </CommandDialog>
  );
}
