"use client";

import { Tabs, TabsContent, TabsList, TabsTrigger } from "@msp/ui/components/tabs";
import { CheckCircle2, Circle } from "lucide-react";
import Link from "next/link";
import { useParams, usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useRef, type RefObject } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { StatusBadge } from "@/components/status-badge";
import { ForbiddenView, NotFoundView } from "@/components/status-page";
import { BackLink, Facts, ViewerSection } from "@/components/viewer/facts";
import { isApiProblem } from "@/lib/api";
import { humanizeCode } from "@/lib/codes";
import { formatDay } from "@/lib/entitlements";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { tenantPath } from "@/lib/workspace";
import { useFormats } from "../../../../formats/formats-data";
import { useRulesetTemplates } from "../../../../rules-templates/rules-templates-data";
import { useCompetition } from "../../../competitions-data";
import { editionDates, entryModes } from "../../editions-tab";
import { editionChecklist, useEdition, type ChecklistStep, type Edition } from "../edition-data";
import { fixtureReadAction, fixtureSteps, useFixtureRounds } from "../fixture-data";
import { EditionActions, editionStatusId } from "./edition-actions";
import { EntrantsTab } from "./entrants-tab";
import { FixturesTab } from "./fixtures-tab";
import { RostersTab } from "./rosters-tab";
import { RulesTab } from "./rules-tab";
import { StructureTab } from "./structure-tab";

type EditionTab = "overview" | "entrants" | "rosters" | "structure" | "fixtures" | "rules";

/** A tab's heading, focused when a checklist link opens the tab. */
const tabHeadingId = (tab: EditionTab) => `edition-tab-${tab}`;

/** The checklist steps whose work is on a tab, and that tab. */
const stepTabs: Partial<Record<ChecklistStep["key"], EditionTab>> = {
  entry: "entrants",
  approve: "entrants",
  rosters: "rosters",
  structure: "structure",
  generate: "fixtures",
  schedule: "fixtures",
  publishFixtures: "fixtures",
};

/**
 * A competition → an edition (S09 D21): the edition's dashboard. The header (the competition, the edition's label,
 * status, dates and how teams enter) with its status moves, the next-actions checklist and the edition's overview:
 * registration days and the rules it uses. Under the competition's layout, so a competition manager has it. Under the
 * checklist, the tabs Overview, Entrants & registrations (T6c2; for `registration.read`) and Rosters (T6d1; for
 * `roster.read`), Structure (T6e3; for `stage.read`), Fixtures (S10-T6a1; for `fixture.read`) and Rules (T6e2; for everyone who reads the edition), the tab in
 * the address (`?tab=`).
 */
export default function EditionPage() {
  const { competitionId, editionId } = useParams<{ competitionId: string; editionId: string }>();
  const searchParams = useSearchParams();
  const pathname = usePathname();
  const router = useRouter();
  const { tenant, can } = useTenantWorkspace();
  const competition = useCompetition(competitionId);
  const edition = useEdition(competitionId, editionId);
  // A checklist link changes the tab under the link: the tab's heading then takes the focus, so it is heard.
  const followedRef = useRef(false);

  if (!can("edition.read")) {
    return <ForbiddenView />;
  }
  if (isApiProblem(edition.error, "EDITION_NOT_FOUND") || isApiProblem(competition.error, "COMPETITION_NOT_FOUND")) {
    return <NotFoundView />;
  }
  const back = (
    <BackLink href={`${tenantPath(tenant.slug)}/competitions/${competitionId}?tab=editions`}>
      {competition.data?.name ?? "Back"}
    </BackLink>
  );
  if (!edition.data) {
    return (
      <section className="grid gap-4">
        {back}
        {edition.isError ? <ProblemAlert error={edition.error} /> : <Loading />}
      </section>
    );
  }
  const data = edition.data;
  const tabs: ReadonlyArray<{ value: EditionTab; label: string }> = [
    { value: "overview", label: "Overview" },
    ...(can("registration.read") ? [{ value: "entrants" as const, label: "Entrants & registrations" }] : []),
    ...(can("roster.read") ? [{ value: "rosters" as const, label: "Rosters" }] : []),
    ...(can("stage.read") ? [{ value: "structure" as const, label: "Structure" }] : []),
    ...(can(fixtureReadAction) ? [{ value: "fixtures" as const, label: "Fixtures" }] : []),
    { value: "rules", label: "Rules" },
  ];
  const tab: EditionTab = tabs.find((item) => item.value === searchParams.get("tab"))?.value ?? "overview";
  const tabHref = (value: EditionTab) => {
    const next = new URLSearchParams(searchParams.toString());
    next.set("tab", value);
    return `${pathname}?${next.toString()}`;
  };
  const stepHref = (step: ChecklistStep) => {
    const target = stepTabs[step.key];
    return target && tabs.some((item) => item.value === target) ? tabHref(target) : null;
  };

  return (
    <section className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <header className="grid gap-3">
        {back}
        <div className="grid min-w-0 gap-2">
          {competition.data ? (
            <p className="text-sm text-muted-foreground break-words">{competition.data.name}</p>
          ) : null}
          <h1 className="text-2xl font-semibold break-words">{data.label}</h1>
          <div className="flex flex-wrap items-center gap-2">
            <span
              id={editionStatusId}
              tabIndex={-1}
              className="rounded-md outline-none focus-visible:ring-2 focus-visible:ring-ring"
            >
              <StatusBadge status={data.status} />
            </span>
            <span className="text-muted-foreground">
              {editionDates(data)} · {entryModes[data.entryMode]}
            </span>
          </div>
        </div>
        <EditionActions edition={data} competition={competition.data} />
      </header>

      <Checklist
        edition={data}
        hrefOf={stepHref}
        onFollow={(step) => {
          // The tab already open has its heading: focus it now; another tab's heading focuses itself once shown.
          const heading = stepTabs[step.key] === tab ? document.getElementById(tabHeadingId(tab)) : null;
          if (heading) {
            heading.focus();
          } else {
            followedRef.current = true;
          }
        }}
      />

      <Tabs
        value={tab}
        onValueChange={(value) => router.replace(tabHref(value as EditionTab), { scroll: false })}
        className="min-w-0"
      >
        <TabsList aria-label="Edition">
          {tabs.map(({ value, label }) => (
            <TabsTrigger key={value} value={value}>
              {label}
            </TabsTrigger>
          ))}
        </TabsList>
        <TabsContent value="overview" className="grid grid-cols-[minmax(0,1fr)] gap-6">
          <Overview edition={data} />
        </TabsContent>
        {tabs.some((item) => item.value === "entrants") ? (
          <TabsContent value="entrants" className="grid grid-cols-[minmax(0,1fr)] gap-6">
            <TabHeading tab="entrants" label="Entrants & registrations" followedRef={followedRef} />
            <EntrantsTab edition={data} competition={competition.data} />
          </TabsContent>
        ) : null}
        {tabs.some((item) => item.value === "rosters") ? (
          <TabsContent value="rosters" className="grid grid-cols-[minmax(0,1fr)] gap-6">
            <TabHeading tab="rosters" label="Rosters" followedRef={followedRef} />
            <RostersTab edition={data} competition={competition.data} />
          </TabsContent>
        ) : null}
        {tabs.some((item) => item.value === "structure") ? (
          <TabsContent value="structure" className="grid grid-cols-[minmax(0,1fr)] gap-6">
            <TabHeading tab="structure" label="Structure" followedRef={followedRef} />
            <StructureTab
              edition={data}
              competition={competition.data}
              fixturesHref={can(fixtureReadAction) ? `${pathname}?tab=fixtures` : null}
              onFollow={() => {
                followedRef.current = true;
              }}
            />
          </TabsContent>
        ) : null}
        {tabs.some((item) => item.value === "fixtures") ? (
          <TabsContent value="fixtures" className="grid grid-cols-[minmax(0,1fr)] gap-6">
            <TabHeading tab="fixtures" label="Fixtures" followedRef={followedRef} />
            <FixturesTab edition={data} competition={competition.data} />
          </TabsContent>
        ) : null}
        <TabsContent value="rules" className="grid grid-cols-[minmax(0,1fr)] gap-6">
          <TabHeading tab="rules" label="Rules" followedRef={followedRef} />
          <RulesTab edition={data} competition={competition.data} />
        </TabsContent>
      </Tabs>
    </section>
  );
}

/** A tab's heading (read by screen readers only); shown after a checklist link, it takes the focus. */
function TabHeading({
  tab,
  label,
  followedRef,
}: Readonly<{ tab: EditionTab; label: string; followedRef: RefObject<boolean> }>) {
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    if (followedRef.current) {
      followedRef.current = false;
      heading.current?.focus();
    }
  }, [followedRef]);
  return (
    <h2 ref={heading} id={tabHeadingId(tab)} tabIndex={-1} className="sr-only">
      {label}
    </h2>
  );
}

function Checklist({
  edition,
  hrefOf,
  onFollow,
}: Readonly<{
  edition: Edition;
  hrefOf: (step: ChecklistStep) => string | null;
  onFollow: (step: ChecklistStep) => void;
}>) {
  const { can } = useTenantWorkspace();
  const rounds = useFixtureRounds(edition);
  const steps = editionChecklist(
    edition,
    can(fixtureReadAction) ? fixtureSteps(rounds.data ?? (rounds.isError ? undefined : null)) : [],
  );
  if (steps.length === 0) {
    return null;
  }
  return (
    <ViewerSection title="Next actions" level={2}>
      <ol aria-label="Next actions" className="grid gap-2">
        {steps.map((step, position) => {
          const href = hrefOf(step);
          return (
          <li key={step.key} className="flex min-w-0 items-start gap-3 rounded-md border p-3">
            {step.done ? (
              <CheckCircle2 aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-success" />
            ) : (
              <Circle aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-muted-foreground" />
            )}
            <div className="grid min-w-0 gap-0.5">
              <p className="font-medium">
                {position + 1}. {step.label}
                <span className="sr-only">{step.done ? ": done" : ": to do"}</span>
              </p>
              <p className="text-sm text-muted-foreground">{step.facts}</p>
              {href ? (
                <Link
                  href={href}
                  scroll={false}
                  onClick={() => onFollow(step)}
                  className="inline-flex min-h-11 w-fit items-center text-sm text-primary underline-offset-4 hover:underline"
                >
                  Go to {stepLinkWords[step.key] ?? step.label}
                </Link>
              ) : null}
            </div>
          </li>
          );
        })}
      </ol>
    </ViewerSection>
  );
}

/** What a step's link opens, after "Go to". */
const stepLinkWords: Partial<Record<ChecklistStep["key"], string>> = {
  entry: "entrants & registrations",
  approve: "entrants & registrations",
  rosters: "rosters",
  structure: "structure",
  generate: "fixtures",
  schedule: "fixtures",
  publishFixtures: "fixtures",
};

function Overview({ edition }: Readonly<{ edition: Edition }>) {
  const formats = useFormats();
  const templates = useRulesetTemplates();
  const { rules } = edition;
  const template =
    templates.data?.items.find((item) => item.code === rules.template.code)?.name ?? humanizeCode(rules.template.code);
  const format = formats.data?.items.find((item) => item.code === rules.format.code)?.name ?? humanizeCode(rules.format.code);
  const changed = Object.keys(rules.overrides ?? {}).length;
  const day = (value: string | null) => (value ? formatDay(value) : "Not set");
  const registration = edition.entryMode === "REGISTRATION";

  return (
    <ViewerSection title="Edition" level={2}>
      <Facts
        items={[
          ["Label", edition.label],
          ["Dates", editionDates(edition)],
          ["How teams enter", entryModes[edition.entryMode]],
          ...(registration
            ? ([
                ["Registration opens", day(edition.registrationOpensOn)],
                ["Registration closes", day(edition.registrationClosesOn)],
              ] as const)
            : []),
          ["Rules", `${template} (version ${rules.template.version})`],
          ["Format", `${format} (version ${rules.format.version})`],
          [
            "Rules changed from the template",
            changed === 0 ? "None" : changed === 1 ? "1 rule" : `${changed} rules`,
          ],
          [
            "Rules version",
            rules.currentVersion === null
              ? "A draft: the rules can still change until the edition leaves draft"
              : `Version ${rules.currentVersion} (frozen)`,
          ],
        ]}
      />
    </ViewerSection>
  );
}
