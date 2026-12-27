// A fixture's conflicts in words (S10 D10, D23): each says whether it stops publishing or only needs a check.
import { cn } from "@msp/ui/lib/utils";
import { TriangleAlert } from "lucide-react";
import { conflictWords, fixtureName, type Fixture, type FixtureConflict } from "../fixture-data";

export function ConflictList({
  fixture,
  conflicts,
  editionId,
  timeZone,
  stops = "Fix before publishing",
}: Readonly<{
  fixture: Fixture;
  conflicts: readonly FixtureConflict[];
  editionId: string;
  timeZone: string;
  /** What a conflict that refuses the change says. */
  stops?: string;
}>) {
  return (
    <ul aria-label={`Conflicts of ${fixtureName(fixture)}`} className="grid gap-1 text-sm">
      {conflicts.map((conflict) => (
        <li key={`${conflict.code}-${conflict.other?.id ?? ""}`} className="flex items-start gap-2">
          <TriangleAlert
            aria-hidden="true"
            className={cn("mt-0.5 size-4 shrink-0", conflict.severity === "REFUSE" ? "text-destructive" : "text-warning")}
          />
          <span className="min-w-0 break-words">
            <span className="font-medium">{conflict.severity === "REFUSE" ? stops : "Check"}</span>
            {`: ${conflictWords(conflict, fixture, editionId, timeZone)}`}
          </span>
        </li>
      ))}
    </ul>
  );
}
