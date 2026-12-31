"use client";

// Quick match's two steps (S10 D20): the competition, one that exists or a new one, then the contest.
import { createContext, useContext, useEffect } from "react";
import { Controller, type UseFormReturn } from "react-hook-form";
import { z } from "zod";
import { FormField } from "@/components/form-field";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { unread } from "@/components/refresh-alert";
import { RecordSearchField } from "@/components/registry/record-search-field";
import { RuleChoices, type RuleChoice } from "@/components/rule-choices";
import { SelectField } from "@/components/select-field";
import type { RulesetTemplate } from "@/lib/rulesets";
import { teamCategoryLabel } from "@msp/ui/lib/team-category";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useVenueChoices } from "../organisations/organisations-data";
import { choosableVenue } from "../organisations/primary-venue-field";
import { useTenantSports } from "../settings/sports/sports-settings-data";
import { useSportVariants } from "../sports/sports-data";
import { teamStatusRefusal } from "./[competitionId]/editions/registration-data";
import { limits, text } from "./competition-form";
import {
  enabledSports,
  newEditionClosedNote,
  useCompetitionChoices,
  type Competition,
  type CompetitionListItem,
} from "./competitions-data";
import { teamLimit, useTeamCandidates, type TeamCandidate } from "./quick-match-data";

/** What the second step needs of its competition. */
export type MatchCompetition = Pick<Competition, "id" | "name" | "variant">;

export const choiceSchema = z
  .object({
    mode: z.enum(["EXISTING", "NEW"]),
    competitionId: z.string(),
    variant: z.string(),
    name: text(limits.name, "the name"),
  })
  .superRefine(({ mode, competitionId, variant, name }, context) => {
    const missing = (path: string, message: string) => context.addIssue({ code: "custom", path: [path], message });
    if (mode === "EXISTING") {
      if (competitionId === "") missing("competitionId", "Choose the competition.");
      return;
    }
    if (variant === "") missing("variant", "Choose a sport.");
    if (name.trim() === "") missing("name", "Enter the competition's name.");
  });
export type ChoiceValues = z.infer<typeof choiceSchema>;
export const choiceFields = { variant: "variant", name: "name" } as const;

const modes: ReadonlyArray<RuleChoice<ChoiceValues["mode"]>> = [
  { value: "EXISTING", label: "One you have", detail: "It gets another edition, for this contest only." },
  { value: "NEW", label: "A new one", detail: "For contests outside your competitions: Friendlies, say." },
];

/** The competition: found by name, or a new one's sport and name, for whoever can create one. */
export function ChooseCompetition({
  form,
  disabled,
  onFound,
}: Readonly<{
  form: UseFormReturn<ChoiceValues>;
  disabled: boolean;
  onFound: (competition: MatchCompetition | null) => void;
}>) {
  const { can } = useTenantWorkspace();
  const creates = can("competition.create") && can("tenant.sport.read");
  const tenantSports = useTenantSports(creates);
  const published = useSportVariants();
  const sports = enabledSports(tenantSports.data?.variants ?? [], published.data?.items ?? []);
  const { setValue } = form;
  const { errors } = form.formState;
  const [mode, variant] = form.watch(["mode", "variant"]);
  // The search forgets its choice's name when it leaves the page, so the choice goes with it.
  const modeField = form.register("mode", {
    onChange: () => {
      setValue("competitionId", "");
      onFound(null);
    },
  });
  const only = sports.length === 1 ? sports[0]!.variant : null;
  useEffect(() => {
    // Once the choices are shown: the select takes the value of an option it has.
    if (mode === "NEW" && only && variant === "") setValue("variant", only);
  }, [mode, only, variant, setValue]);

  return (
    <fieldset disabled={disabled} className="grid gap-4">
      {creates ? (
        <RuleChoices name="quick-match-competition" legend="Competition" choices={modes} registration={modeField} />
      ) : null}
      {mode === "EXISTING" ? (
        <Controller
          control={form.control}
          name="competitionId"
          render={({ field }) => (
            <RecordSearchField<CompetitionListItem>
              id="quick-match-existing"
              noun="competition"
              legend="Which competition"
              hint="Only an active competition takes a new edition."
              placeholder="Name"
              value={field.value}
              onChange={(id, chosen) => {
                field.onChange(id);
                onFound(chosen);
              }}
              error={errors.competitionId?.message}
              canSearch
              noAccess=""
              useChoices={useCompetitionChoices}
              nameOf={(item) => item.name}
              describe={(item) => ({
                facts: item.currentEdition ? `Current edition: ${item.currentEdition.label}` : "No edition yet",
                unavailable: newEditionClosedNote(item),
              })}
              clearLabel="No competition"
              chosenMessage={(name) => `${name} chosen.`}
            />
          )}
        />
      ) : unread([tenantSports]) ? (
        <ProblemAlert error={tenantSports.error} />
      ) : tenantSports.isPending ? (
        <Loading />
      ) : sports.length === 0 ? (
        <p className="text-muted-foreground">No sport is enabled for your organisation yet: enable one in Settings first.</p>
      ) : (
        <>
          <SelectField id="quick-match-sport" label="Sport" error={errors.variant?.message} {...form.register("variant")}>
            <option value="">Choose…</option>
            {sports.map((sport) => (
              <option key={sport.variant} value={sport.variant}>
                {sport.name}
              </option>
            ))}
          </SelectField>
          <FormField
            id="quick-match-name"
            label="Name"
            autoComplete="off"
            maxLength={limits.name}
            error={errors.name?.message}
            {...form.register("name")}
          />
        </>
      )}
    </fieldset>
  );
}

export const matchSchema = z
  .object({
    templateCode: z.string().min(1, "Choose the rules."),
    homeTeamId: z.string().min(1, "Choose the home team."),
    awayTeamId: z.string().min(1, "Choose the away team."),
    date: z.string().min(1, "Give the day."),
    time: z.string().min(1, "Give the start time."),
    venue: z.enum(["HOME", "KEEP", "VENUE"]),
    venueId: z.string(),
    label: text(limits.label, "the label"),
  })
  .superRefine(({ venue, venueId }, context) => {
    if (venue === "VENUE" && venueId === "") {
      context.addIssue({ code: "custom", path: ["venueId"], message: "Choose the venue." });
    }
  });
export type MatchValues = z.infer<typeof matchSchema>;
export const matchFields = {
  "template.code": "templateCode",
  homeTeamId: "homeTeamId",
  awayTeamId: "awayTeamId",
  date: "date",
  label: "label",
} as const;

// The team search reads its competition from here: RecordSearchField calls `useChoices(q)` with the text only.
const TeamSearch = createContext("");

function useTeamChoicesHere(q: string) {
  return useTeamCandidates(useContext(TeamSearch), q);
}

/** The contest: its rules, teams, day, time and venue, and a label when the one made from the teams won't do. */
export function MatchFields({
  form,
  competition,
  rules: offered,
  disabled,
}: Readonly<{
  form: UseFormReturn<MatchValues>;
  competition: MatchCompetition;
  /** The rules it can be played by; the only one is chosen at once. */
  rules: readonly RulesetTemplate[];
  disabled: boolean;
}>) {
  const { can } = useTenantWorkspace();
  const only = offered.length === 1 ? offered[0]!.code : null;
  const { setValue, register, control } = form;
  const { errors } = form.formState;
  const [templateCode, homeTeamId, awayTeamId, venue] = form.watch(["templateCode", "homeTeamId", "awayTeamId", "venue"]);
  useEffect(() => {
    if (only && templateCode === "") setValue("templateCode", only);
  }, [only, templateCode, setValue]);

  const team = (name: "homeTeamId" | "awayTeamId", legend: string, other: string) => (
    <Controller
      control={control}
      name={name}
      render={({ field }) => (
        <RecordSearchField<TeamCandidate>
          id={`quick-match-${name}`}
          noun="team"
          legend={legend}
          hint={`Teams of the competition's sport, at most ${teamLimit}: type more of the name to find others.`}
          value={field.value}
          onChange={field.onChange}
          error={errors[name]?.message}
          canSearch={can("edition.team_candidates")}
          noAccess="You can't search the teams."
          useChoices={useTeamChoicesHere}
          nameOf={(item) => item.name}
          describe={(item) => ({
            facts: teamCategoryLabel(item),
            unavailable: item.id === other ? "Chosen as the other team." : teamStatusRefusal(item.status),
          })}
          clearLabel={`No ${legend.toLowerCase()}`}
          chosenMessage={(chosen) => `${chosen} chosen.`}
        />
      )}
    />
  );

  return (
    <TeamSearch.Provider value={competition.id}>
      <fieldset disabled={disabled} className="grid gap-4">
        <SelectField id="quick-match-rules" label="Rules" error={errors.templateCode?.message} {...register("templateCode")}>
          <option value="">Choose…</option>
          {offered.map((template) => (
            <option key={template.code} value={template.code}>
              {template.name}
            </option>
          ))}
        </SelectField>
        {team("homeTeamId", "Home team", awayTeamId)}
        {team("awayTeamId", "Away team", homeTeamId)}
        <div className="grid items-start gap-4 tablet:grid-cols-2">
          <FormField id="quick-match-date" type="date" label="Date" error={errors.date?.message} {...register("date")} />
          <FormField
            id="quick-match-time"
            type="time"
            label="Start time"
            hint="By the venue's clocks."
            error={errors.time?.message}
            {...register("time")}
          />
        </div>
        <SelectField
          id="quick-match-venue"
          label="Venue"
          hint={venue === "HOME" ? "To be confirmed when the home team has no open venue of its own." : undefined}
          {...register("venue", { onChange: () => setValue("venueId", "") })}
        >
          <option value="HOME">The home team&apos;s own venue</option>
          <option value="KEEP">To be confirmed</option>
          {can("venue.read") ? <option value="VENUE">Another venue</option> : null}
        </SelectField>
        {venue === "VENUE" ? (
          <Controller
            control={control}
            name="venueId"
            render={({ field }) => (
              <RecordSearchField
                id="quick-match-other-venue"
                noun="venue"
                legend="Which venue"
                hint="A closed venue can't be chosen."
                value={field.value}
                onChange={field.onChange}
                error={errors.venueId?.message}
                canSearch
                noAccess=""
                useChoices={useVenueChoices}
                nameOf={(item) => item.name}
                describe={(item) => ({
                  facts: item.supportedVariants.includes(competition.variant)
                    ? item.city
                    : `${item.city} · doesn't list the competition's sport`,
                  unavailable: choosableVenue(item.status) ? null : "Closed: no fixture can be played there.",
                })}
                clearLabel="No venue"
                chosenMessage={(name) => `${name} chosen.`}
              />
            )}
          />
        ) : null}
        <FormField
          id="quick-match-label"
          label="Edition label (optional)"
          hint="Left empty, it is made from the teams and the day."
          autoComplete="off"
          maxLength={limits.label}
          error={errors.label?.message}
          {...register("label")}
        />
      </fieldset>
    </TeamSearch.Provider>
  );
}
