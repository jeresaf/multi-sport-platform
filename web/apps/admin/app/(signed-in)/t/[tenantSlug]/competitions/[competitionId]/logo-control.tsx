"use client";

import { RecordImageControl, type RecordImageConfig } from "@/components/registry/image-control";
import { competitionClosedNote, useCompetitionLogoApi, type Competition } from "../competitions-data";

/**
 * The competition's logo (S09 D20), in the header under the actions as a team's: `competition.logo.set` adds or
 * replaces it, `.remove` takes it down. An archived competition gets no new logo; removing works in any status.
 */
export function CompetitionLogoControl({ competition }: Readonly<{ competition: Competition }>) {
  const api = useCompetitionLogoApi(competition.id);
  const config: RecordImageConfig = {
    id: "competition-logo",
    image: "logo",
    name: competition.name,
    actions: { set: "competition.logo.set", remove: "competition.logo.remove" },
    hasImage: competition.logo !== null,
    closedNote: competitionClosedNote(competition),
  };
  return <RecordImageControl record={competition} config={config} api={api} />;
}
