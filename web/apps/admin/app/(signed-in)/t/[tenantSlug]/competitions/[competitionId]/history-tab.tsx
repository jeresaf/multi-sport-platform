"use client";

import { StatusHistory } from "@/components/registry/status-history";
import { ViewerSection } from "@/components/viewer/facts";
import { useCompetitionStatusChanges, type Competition } from "../competitions-data";

/** History (S09 D21): the competition's status changes, newest first, each with its time and reason. */
export function HistoryTab({ competition }: Readonly<{ competition: Competition }>) {
  const statusChanges = useCompetitionStatusChanges(competition.id);
  return (
    <ViewerSection title="Status">
      <StatusHistory history={statusChanges} />
    </ViewerSection>
  );
}
