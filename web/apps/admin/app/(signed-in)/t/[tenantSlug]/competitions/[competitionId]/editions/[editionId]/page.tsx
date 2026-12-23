"use client";

import { Tabs, TabsContent, TabsList, TabsTrigger } from "@msp/ui/components/tabs";
import { CheckCircle2, Circle } from "lucide-react";
import Link from "next/link";
import { useParams, usePathname, useRouter, useSearchParams } from "next/navigation";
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
import { EditionActions, editionStatusId } from "./edition-actions";
import { EntrantsTab } from "./entrants-tab";

type EditionTab = "overview" | "entrants";

/** The checklist steps whose work is on a tab, and that tab. */
const stepTabs: Partial<Record<ChecklistStep["key"], EditionTab>> = { entry: "entrants", approve: "entrants" };

/**
 * A competition → an edition (S09 D21): the edition's dashboard. The header (the competition, the edition's label,
 * status, dates and how teams enter) with its status moves, the next-actions checklist and the edition's overview:
 * registration days and the rules it uses. Under the competition's layout, so a competition manager has it. Under the
 * checklist, the tabs Overview and Entrants & registrations (T6c2; for `registration.read`), the tab in the address
 * (`?tab=`); Rosters, Structure and Rules come with T6d–T6e.
 */
export default function EditionPage() {
  const { competitionId, editionId } = useParams<{ competitionId: string; editionId: string }>();
  const searchParams = useSearchParams();
  const pathname = usePathname();
  const router = useRouter();
  const { tenant, can } = useTenantWorkspace();
  const competition = useCompetition(competitionId);
  const edition = useEdition(competitionId, editionId);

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

      <Checklist edition={data} hrefOf={stepHref} />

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
            <h2 className="sr-only">Entrants & registrations</h2>
            <EntrantsTab edition={data} competition={competition.data} />
          </TabsContent>
        ) : null}
      </Tabs>
    </section>
  );
}

function Checklist({
  edition,
  hrefOf,
}: Readonly<{ edition: Edition; hrefOf: (step: ChecklistStep) => string | null }>) {
  const steps = editionChecklist(edition);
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
