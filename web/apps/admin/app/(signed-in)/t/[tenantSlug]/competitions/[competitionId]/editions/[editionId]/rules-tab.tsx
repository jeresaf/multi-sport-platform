"use client";

// The edition's Rules tab (S09 D6, D7, D21): the rules it uses, read with the template view's pieces, the rules it
// changed from its template marked. A draft's rules are the snapshot they resolve to now (they change with Edit
// edition); frozen rules are versions, the current one first, then the earlier ones newest first, each with when it
// took effect, why, and what it changed. **Amend rules** stores the next version, for `edition.rules.amend`, while the
// edition takes amendments; everyone who reads the edition reads the rules. Labels come from the template and the
// pinned sport definition (AR-29).
import { Button } from "@msp/ui/components/button";
import { useRef, useState } from "react";
import { Loading } from "@/components/loading";
import { ProblemAlert } from "@/components/problem-alert";
import { RefreshAlert, unread } from "@/components/refresh-alert";
import { RulesetRules } from "@/components/rulesets/ruleset-template-view";
import { UnavailableNote } from "@/components/unavailable-note";
import { Facts, ViewerSection } from "@/components/viewer/facts";
import { humanizeCode } from "@/lib/codes";
import type { RulesetTemplate } from "@/lib/rulesets";
import { formatDateTime, useTenantTimeZone } from "@/lib/tenant-settings";
import { useTenantWorkspace } from "@/lib/tenant-workspace";
import { useFormats } from "../../../../formats/formats-data";
import { useRulesetTemplate } from "../../../../rules-templates/rules-templates-data";
import { useSportDefinition } from "../../../../sports/sports-data";
import { editionsClosedNote, type Competition } from "../../../competitions-data";
import type { Edition } from "../edition-data";
import {
  amendAction,
  amendClosedNote,
  rulesChanged,
  takesAmendment,
  useEditionRules,
  type Overrides,
  type RulesVersion,
} from "../rules-data";
import { AmendRulesDialog } from "./amend-rules-dialog";
import { RuleChanges } from "./rule-changes";

const amendNoteId = "amend-rules-note";
/** The current rules' heading, focused after an amendment. */
const currentHeadingId = "rules-current";

export function RulesTab({
  edition,
  competition,
}: Readonly<{ edition: Edition; competition: Pick<Competition, "name" | "status"> | undefined }>) {
  const { can, unavailable } = useTenantWorkspace();
  const timeZone = useTenantTimeZone();
  const rules = useEditionRules(edition.competitionId, edition.id);
  const { template: pinned, format } = edition.rules;
  // An amendment keeps the template and format versions (D7): every version reads with the edition's template.
  const template = useRulesetTemplate(pinned.code, pinned.version);
  const formats = useFormats();
  const snapshot = rules.data ? (rules.data.draft ?? rules.data.versions[0]?.snapshot ?? null) : null;
  const definition = useSportDefinition(snapshot?.sport.variant ?? "", snapshot?.sport.version, snapshot !== null);
  const [amending, setAmending] = useState(false);
  const [announcement, setAnnouncement] = useState("");
  const amended = useRef(false);

  const failed = unread([rules, template]);
  if (failed) {
    return <ProblemAlert error={failed.error} />;
  }
  if (!rules.data || !template.data || !snapshot) {
    return <Loading />;
  }
  const read = rules.data;
  const rulesTemplate = template.data;
  const formatName = formats.data?.items.find((item) => item.code === format.code)?.name ?? humanizeCode(format.code);
  const current = read.versions[0];
  const overrides: Overrides = current ? current.overrides : edition.rules.overrides;
  const changedFromTemplate = Object.keys(overrides).filter((path) => rulesTemplate.parameters[path]);

  // Amend is offered while the edition takes amendments, held or unavailable with a reason; a reader gets neither.
  const amendable = takesAmendment(edition);
  const refusal = can(amendAction) ? null : unavailable(amendAction);
  const offered = amendable && (can(amendAction) || refusal !== null);
  const closed = competition ? editionsClosedNote(competition) : null;
  // The dialog's prefill is the rules read and its If-Match the edition read: Amend waits until they agree (after an
  // amendment the edition is the new version before the rules read is), so an amendment never replaces one it hasn't
  // seen.
  const settled = !rules.isFetching && (current?.version ?? null) === edition.rules.currentVersion;
  const held = can(amendAction) && closed === null && settled;

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-6">
      <p role="status" className="sr-only">
        {announcement}
      </p>
      <RefreshAlert reads={[rules, template]} />
      <div className="grid gap-2">
        <p className="text-muted-foreground">
          {read.frozen
            ? "Frozen: a change is an amendment, a new version with its reason. Earlier versions are kept."
            : "A draft: these are the rules as they resolve now."}
        </p>
        {offered ? (
          <>
            <Button
              className="w-fit"
              onClick={() => setAmending(true)}
              {...(held ? {} : { disabled: true, "aria-describedby": amendNoteId })}
            >
              Amend rules
            </Button>
            {refusal ? (
              <UnavailableNote id={amendNoteId} reason={refusal} />
            ) : closed ? (
              <p id={amendNoteId} className="text-sm text-muted-foreground">
                {closed}
              </p>
            ) : !settled ? (
              <p id={amendNoteId} className="text-sm text-muted-foreground">
                Reading the rules…
              </p>
            ) : null}
          </>
        ) : amendable ? null : (
          <p className="text-sm text-muted-foreground">{amendClosedNote(edition)}</p>
        )}
      </div>

      <ViewerSection title={current ? `Version ${current.version} (current)` : "Draft rules"} headingId={currentHeadingId}>
        <Facts
          items={[
            ["Rules", `${rulesTemplate.name} (version ${pinned.version})`],
            ["Format", `${formatName} (version ${format.version})`],
            ...(current
              ? ([
                  ["In effect since", formatDateTime(current.effectiveFrom, timeZone)],
                  ["Reason", current.reason ?? "The draft's rules, frozen as version 1"],
                ] as const)
              : []),
            [
              "Changed from the template",
              changedFromTemplate.length === 0 ? (
                "Nothing: the template's rules as they are"
              ) : (
                <RuleChanges
                  key="changed"
                  template={rulesTemplate}
                  label="Rules changed from the template"
                  changes={changedFromTemplate.map((path) => ({ path, before: undefined, after: overrides[path] }))}
                />
              ),
            ],
            ["Content hash", <code key="hash" className="font-mono text-xs break-all">{snapshot.hash}</code>],
          ]}
        />
      </ViewerSection>
      <RulesetRules
        template={rulesTemplate}
        values={snapshot.values}
        definition={definition.data}
        note={(paths) => (paths.some((path) => Object.hasOwn(overrides, path)) ? "changed" : null)}
      />

      {read.versions.length > 1 ? (
        <ViewerSection title="Earlier versions">
          <ol aria-label="Earlier versions" className="grid gap-3">
            {read.versions.slice(1).map((version, index) => (
              <EarlierVersion
                key={version.version}
                version={version}
                next={read.versions[index]!}
                template={rulesTemplate}
                timeZone={timeZone}
                definition={definition.data}
              />
            ))}
          </ol>
        </ViewerSection>
      ) : null}

      {amending && current ? (
        <AmendRulesDialog
          edition={edition}
          template={rulesTemplate}
          current={current}
          onOpenChange={(open) => !open && setAmending(false)}
          onSaved={(message) => {
            amended.current = true;
            setAnnouncement(message);
            setAmending(false);
          }}
          onCloseAutoFocus={(event) => {
            const target = amended.current ? document.getElementById(currentHeadingId) : null;
            amended.current = false;
            if (target) {
              event.preventDefault();
              target.focus();
            }
          }}
        />
      ) : null}
    </div>
  );
}

/** An earlier version: when it took effect and why, what the next version changed, and its rules on demand. */
function EarlierVersion({
  version,
  next,
  template,
  timeZone,
  definition,
}: Readonly<{
  version: RulesVersion;
  next: RulesVersion;
  template: RulesetTemplate;
  timeZone: string;
  definition: Parameters<typeof RulesetRules>[0]["definition"];
}>) {
  const changes = rulesChanged(template, version.overrides, next.overrides);
  return (
    <li className="grid gap-2 rounded-md border p-3">
      <p className="font-medium">
        Version {version.version} · from {formatDateTime(version.effectiveFrom, timeZone)}
      </p>
      <p className="text-sm text-muted-foreground">{version.reason ?? "The draft's rules, frozen as version 1"}</p>
      <div className="grid gap-1 text-sm">
        <p>{`Version ${next.version} changed:`}</p>
        {changes.length > 0 ? (
          <RuleChanges template={template} changes={changes} label={`Changed in version ${next.version}`} />
        ) : (
          <p className="text-muted-foreground">No rule the template lets a competition change.</p>
        )}
      </div>
      <details className="grid gap-4">
        <summary className="flex min-h-11 cursor-pointer items-center text-sm font-medium text-primary">
          Rules of version {version.version}
        </summary>
        <div className="grid gap-6 pt-2">
          <RulesetRules
            template={template}
            values={version.snapshot.values}
            definition={definition}
            note={(paths) => (paths.some((path) => Object.hasOwn(version.overrides, path)) ? "changed" : null)}
          />
        </div>
      </details>
    </li>
  );
}
