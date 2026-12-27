import { teamCategoryLabel } from "@msp/ui/lib/team-category";
import { humanizeCode } from "@msp/ui/lib/words";
import { RecordImage } from "@/components/record-image";
import type { Team } from "@/lib/teams";

/** Who a team is: its badge, names, category, organisation and home venue. */
export function TeamHeader({ team, sport }: { team: Team; sport: string }) {
  const facts = [
    { term: "Organisation", value: team.organisation?.displayName },
    { term: "Home venue", value: team.homeVenue?.name },
    { term: "Short name", value: team.shortName },
    // A name can have come back in between: each is said once.
    { term: "Formerly", value: [...new Set(team.formerNames.map((former) => former.name))].filter((name) => name !== team.name).join(", ") },
  ].filter((fact) => fact.value);
  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-center gap-4">
        <RecordImage name={team.name} url={team.badge?.mediumUrl ?? null} size="large" />
        <div className="flex min-w-0 flex-col gap-1">
          <h1 className="text-2xl font-semibold wrap-anywhere tablet:text-3xl">{team.name}</h1>
          <p className="text-text-muted">
            {teamCategoryLabel(team)} · {sport}
          </p>
          {team.status === "ACTIVE" ? null : <p className="font-medium text-warning">{humanizeCode(team.status)}</p>}
        </div>
      </div>
      {facts.length === 0 ? null : (
        <dl className="flex flex-wrap gap-x-8 gap-y-3">
          {facts.map(({ term, value }) => (
            <div key={term} className="min-w-0">
              <dt className="text-sm text-text-muted">{term}</dt>
              <dd className="font-medium wrap-anywhere">{value}</dd>
            </div>
          ))}
        </dl>
      )}
    </div>
  );
}
