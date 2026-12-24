# S09 — Competitions and editions

> Written by the S08 slice review (2026-12-12) against what S01–S08 actually built. It replaces the outline. Changes
> from the outline: the decisions below (D1–D26) are written out as reviewer defaults; the owner confirms or changes
> them in each task's plan. The module's schema is `competition` (ADR-0001). Registrations and rosters have two sets
> of routes: the competition's, scoped by `COMPETITION`, and the team's, scoped by `TEAM` (D15, Q77), so the team page
> calls the Competitions API as ADR-0008 says. Age limits and a per-edition consent rule need new template versions
> with a `date` parameter type and optional whole numbers (Q73). Rosters lock by hand in S09; the first-contest lock
> comes with contests (S11) and a deadline lock with scheduled jobs (Q75). The edition's lifecycle stops at
> `IN_PROGRESS` and `CANCELLED`: completing, closing and archiving need results (S13). Task sizes are estimated and the
> likely PR splits named. The owner accepted Q73–Q78's defaults (2026-12-12, #168).

**Goal:** a competition manager sets up a football league season — competition, edition with frozen rules, entrants,
rosters and the league structure — so S10 can generate fixtures from a published structure.
**Modules touched:** Competitions (new: competitions, editions, rules snapshots, registrations and entrants, rosters,
eligibility, stages and draws, `ICompetitionStructure`, `IRosters`, the `COMPETITION` scope provider), Sports
Configuration (new template versions with eligibility parameters, the `date` and optional-integer parameter types, the
snapshot reader), Registry (Contracts: team search, eligibility facts of people), Team Operations (none: `ITeamMembers`
and `TeamMembershipChanged` are used as built), Tenancy (Contracts: the tenant's minor-consent setting; the
`MAX_ACTIVE_EDITIONS` count), Identity (competition-scoped assignments and invitations, the configuration reads for
every member), Platform (the competition logo's media purpose), Host, admin web.
**Depends on:** S08.
**Demo:** Grace Nakato, KMSA's owner, opens **Competitions** → **New competition**: Basics ("Metro Football League",
edition "2027", 6 February – 27 November 2027) → Sport (Football) → Format (League, two cycles) → Rules (Football
league; she changes the bench from 9 to 7 and the smallest squad from 18 to 11 and sees the preview) → Entry
(registration window) → Review → **Create**. The edition dashboard shows `DRAFT` and its checklist. She invites Moses
Okello as **Competition manager — Metro Football League**. Moses signs in and sees **My competitions**; he opens
registration (the Rules tab now shows version 1, frozen, with its hash) and enters five Senior Men teams directly. Joan
Nansubuga, team manager of Kisaasi Kestrels FC Senior Men, opens her team's **Competitions & Rosters** tab, sees "Metro
Football League 2027 — registration open", registers and submits; Moses approves: six entrants. Joan builds the roster
from the team's current players (shirt numbers from the memberships; she gives Peter Ochieng 10 for this competition),
submits it; Moses approves it and the five other rosters, which their teams have submitted. He closes registration and
amends the bench back to 9 with the reason "Board decision, 12 January": version 2, version 1 kept. **Structure** →
**Run the draw** (random; the seed is shown) → ten rounds of three pairings → **Publish**. Metro Women's League's
address tells Moses "You can't open this page"; ELSSC's owner, Agnes Namutebi, sees none of it. Age limits, the minors'
consent rule, overrides, a withdrawn entrant and a membership ended after the roster was approved are shown by their
tests. The story uses KMSA's people; the slice demo e2e (T7) plays it on a test tenant of its own (KMSA's seed already
has a Metro Football League, D23), whose six teams each get at least 11 players through the API helpers; its setup
builds and submits the five other rosters through the API, and creates the other competition Moses can't open.

Read first: ADR-0001, ADR-0004, ADR-0006 (snapshots), ADR-0007, ADR-0008 (rosters are Competitions'), ADR-0009, ADR-0015
(minors' consent before registration), docs/architecture/modules.md (Competitions; Team Operations and Registry as
built), rules.md (AR-02, AR-04–AR-07, AR-11, AR-13–AR-16, AR-18–AR-22, AR-24, AR-27, AR-29–AR-31), authorization.md
(Roles and scopes, the `TEAM` scope as built, entitlements: `MAX_ACTIVE_EDITIONS`), data-conventions.md (Standard
columns; Uniqueness and references; Serializing changes; Aggregate versions and child rows; Deleting, archiving,
history; Seeding), multi-tenancy.md, events-and-jobs.md, docs/domain/state-machines.md (Competitions), formats.md
(Instantiation; generators as built), rulesets.md (the snapshot; as built), glossary.md (Competitions),
docs/product/pilot-customer.md (competitions, people and roles), docs/product/ux/admin-app.md (Competitions; Teams),
docs/reference/chatgpt-pack/specifications/16, 18–22 (background only; the ADRs and this spec win).

## What S01–S08 give you (use it, don't rebuild it)

- **Sports Configuration (S05):** `ISportDefinitions`, `IFormatDefinitions`, `IFormatGenerators` (pure; ordered entrant
  keys, parameters and a `ulong` seed → stages, rounds and pairings with `OutputHash`), `IRulesetTemplates`,
  `IRulesetResolver` (template, format and its parameters, overrides → `RulesSnapshot` with `CanonicalJson` and `Hash`,
  or one problem per field), the preview endpoint `POST /ruleset-templates/{code}/preview`, the templates
  `FOOTBALL_LEAGUE@1` (`ROUND_ROBIN`, `SINGLE_CONTEST`) and `FOOTBALL_CUP@1` (`KNOCKOUT`, `SINGLE_CONTEST`), the formats
  `SINGLE_CONTEST`, `ROUND_ROBIN` (2–40) and `KNOCKOUT` (2–256), the admin Formats and Rules templates pages and
  `RulesetTemplateView`.
- **Registry (S06–S07):** `IPeopleDirectory` (`GetSummariesAsync`, `GetRoleProfilesAsync`, `SearchAsync`),
  `ITeamDirectory` (`GetSummariesAsync(ids, onDate)` with the name on a day, `FindBySlugsAsync`),
  `IOrganisationDirectory`, guardian consents with scopes (`DATA_PROCESSING`, `PUBLIC_PROFILE`, `PHOTO`), `AgeStatus` on
  the tenant's date, the logo and badge pattern (S07-T4: Platform media purposes, `PUT`/`DELETE …/logo`, public paths).
  Its `Slugs`, name keys, `IdOrSlug`, `TeamCategoryWords` and `TenantToday` are internal to Registry: Competitions has
  its own copies, as Team Operations has its own `TenantToday` (AR-02).
- **Team Operations (S08):** `ITeamMembers.GetPlayersAsync(teamId, onDate)` (void memberships left out),
  `GetStaffAsync`, `GetHistoryAsync`; `TeamMembershipChanged.V1` (`CREATED`, `UPDATED`, `SUSPENDED`, `REINSTATED`,
  `ENDED`, `VOIDED`), published and catalogued with no consumer yet.
- **Authorization (S03, S08):** `.RequireAction(…).ScopedBy(AssignmentScope.X, "routeValue")`, the startup checks,
  `IScopeChainProvider` (`GetAncestorsAsync`, `ExistsAsync`, `GetNamesAsync`) and `ScopeChains`, Registry's
  `TeamScopeChain` as the model, scoped role assignments and invitations (`roles: [{ code, scopeType, scopeId }]`), `me`
  with `assignments`, `grantedToEveryMember`, `AuthorizationMatrixTests` with the team pass, `422 AUTH_SCOPE_NOT_FOUND`
  for every `COMPETITION` and `CONTEST` scope until a module provides it.
- **Tenancy:** `ITenantAccess` (time zone, mode), `IEnabledSports`, `IEntitlements.CheckQuotaAsync`, `IQuotaUsage` +
  `AddQuotaUsage<TCounter>(code)` (Registry's `TeamCount` is the model); `MAX_ACTIVE_EDITIONS` is declared (STANDARD 8,
  PRO 60; ELSSC's event pass overrides it to 1) and measured by no module yet. The tenant setting
  `minor_registration_consent` (`REQUIRED`, `RECOMMENDED`, `OFF`; default `RECOMMENDED`, Q11) exists but isn't in
  Contracts.
- **Persistence, messaging, API, web, e2e:** as listed in S08's spec, plus `TenantToday` per module, the
  `ModuleDependencyTests` allow-list, `IsolationSamples`, `RlsCoverageTests`, `DocumentsQueryText`, the admin web's team
  page with tabs, `RecordSearchField`, `team-roles-field.tsx`, `useTeamNames`, My teams and
  `ScopedCapabilitiesProvider`, `web/e2e/tests/support/teamops.ts`.

## Decisions (reviewer defaults; confirm or change in each task's plan)

- **D1 — The module.** `SportsPlatform.Modules.Competitions` and `.Contracts`, schema `competition` (ADR-0001),
  `CompetitionsDbContext`, `CompetitionsActions`, `CompetitionsErrors`. It references the Contracts of Platform,
  Tenancy, Sports Configuration, Registry and Team Operations (modules.md's arrow already names them, and
  `ModuleDependencyTests` already checks it); only the Host references it (Match Operations will, in S10). Every table
  is tenant-owned (`tenant_id`, RLS in its migration, an isolation sample, a table policy); keys inside `competition`
  are composite; team, person, organisation and membership IDs point outside and are checked through Contracts. Status
  histories are append-only. Error areas `COMPETITION_`, `EDITION_`, `REGISTRATION_`, `ROSTER_`, `ELIGIBILITY_`,
  `STAGE_` (api-conventions.md), each conflict its own `…_CONCURRENCY_CONFLICT` through `ConcurrencyConflictErrorFor`.
- **D2 — The competition.** `competition.competitions`: `name` (≤ 100), `short_name` (≤ 30, optional), `slug` (unique
  per tenant, made as S07 D9's slugs with Competitions' own helper), `variant` (an enabled variant when created; never
  changes, as a team's, RULE-CMP-002), `governing_organisation_id` (optional; an organisation of the tenant that isn't
  archived, through `IOrganisationDirectory`), `description` (≤ 1,000), `logo` (D20), `status`, `name_key` (normalised
  as Registry's, with Competitions' own copy). Two competitions of one variant whose name keys match and neither
  archived are `409 COMPETITION_NAME_TAKEN` (a tenant has a handful of competitions: no duplicate review). Lifecycle
  (state-machines.md): created `ACTIVE` (`DRAFT` isn't built: a competition is only a name until it has an edition;
  state-machines.md says "as built"), `ACTIVE ⇄ INACTIVE`, `ACTIVE | INACTIVE → ARCHIVED` (reason), `ARCHIVED →
  INACTIVE` (unarchive, reason; not in the canonical machine, Q76). An inactive or archived competition takes no new
  edition (`409 COMPETITION_UNAVAILABLE`); its editions keep running. Nothing is deleted.
- **D3 — The edition.** `competition.editions`: `competition_id`, `label` (≤ 50, "2027"; unique per competition among
  editions not cancelled), `slug` (from the label, unique per competition among all its editions: a label reused after a
  cancellation gets the next free slug, `2027-2`), `start_date`, `end_date` (end on or after start; `422
  EDITION_DATES_INVALID`), `registration_opens_on`, `registration_closes_on` (optional, informative: no job opens or
  closes anything, Q75; within the edition's dates or before its start), `entry_mode` (`REGISTRATION` or `DIRECT`),
  `status`, the rules (D5–D7), `structure_status` (D13). Created `DRAFT` under the competition's variant.
- **D4 — Edition lifecycle as built in S09 (state-machines.md).** `DRAFT → REGISTRATION_OPEN`
  (`edition.registration.open`; only `entry_mode: REGISTRATION`), `REGISTRATION_OPEN → REGISTRATION_CLOSED`
  (`edition.registration.close`), `DRAFT → IN_PROGRESS` (`entry_mode: DIRECT` only, as state-machines.md's "start
  (direct entry)") and `REGISTRATION_CLOSED → IN_PROGRESS` (`edition.start`: needs at least two approved entrants and
  the structure `PUBLISHED`, `422 EDITION_NOT_READY` naming what is missing), any of these `→ CANCELLED`
  (`edition.cancel`, reason). `COMPLETED`, `CLOSED`, `ARCHIVED` and reopening need results (S13); the automatic start on
  the first live contest is S12's. Leaving `DRAFT` freezes the rules (D6). `DRAFT`, `REGISTRATION_OPEN`,
  `REGISTRATION_CLOSED` and `IN_PROGRESS` count toward `MAX_ACTIVE_EDITIONS`: `edition.create` names the entitlement and
  the handler counts under `competition.editions:<tenantId>` (Competitions registers the quota usage, as Registry's
  teams); cancelling frees a place. A cancelled edition keeps everything it had.
- **D5 — Rules while `DRAFT`.** The edition stores what it asked the resolver (`ruleset_template_code` and version,
  `format_code` and version, the format's parameters, the overrides, all as JSON) and the snapshot the resolver answered
  (`CanonicalJson`, `Hash`), resolved again whenever the request changes. Create and `PUT …/editions/{editionId}`
  (`edition.update`) take `{ template: { code, version? }, format: { code, version?, parameters? }, overrides? }` and
  pin the versions the resolver used (a later template version never changes a draft). The template must be for the
  competition's variant (`422 EDITION_TEMPLATE_VARIANT_MISMATCH`); every resolver problem is a `422` on its field under
  `rules.` (`rules.overrides.lineup.bench_max`), as the preview answers.
- **D6 — Freezing (ADR-0006, AR-14).** When the edition first leaves `DRAFT` (S10 adds "or fixtures are first
  generated"), its snapshot becomes version 1 of `competition.edition_rules` (append-only: `edition_id`, `version`, the
  resolver inputs, `canonical_json`, `hash`, `reason` (null for version 1), `effective_from` (the instant the version
  was stored: ADR-0006's effective-from point), `created_at`, `created_by`); the edition points at its current version;
  `EditionRulesFrozen.V1` is published. After that `edition.update` changes the label, dates and registration days only;
  a rules change is `409 EDITION_RULES_FROZEN`. Publishing the structure (D13) also freezes the rules of an edition
  still in `DRAFT` (a direct-entry edition), as generating fixtures will in S10: a published structure never sits on
  rules that can still change.
- **D7 — Amending (`edition.rules.amend`, audit `REQUIRED_WITH_REASON`, `If-Match`).** Allowed in `REGISTRATION_OPEN`,
  `REGISTRATION_CLOSED` and `IN_PROGRESS`. It takes new `overrides` only (the template, format, their versions and the
  format's parameters stay: the structure depends on them; `400` on any other member), resolves them against the pinned
  versions, and stores version n+1 with the reason; the same hash as the current version is `422
  EDITION_RULES_UNCHANGED`. Its `effective_from` is the time it is stored (no back-dating, no future date: a later
  change is another amendment), and `EditionRulesAmended.V1` carries it. Earlier versions stay readable. A contest that
  starts at or after a version's `effective_from` plays under it and keeps it (S11 reads the field and records the
  version at the start); rosters read the current one (D10).
- **D8 — Registrations and entrants (state-machines.md).** `competition.registrations`: `edition_id`, `team_id`,
  `status`, `submitted_at`, `decided_at`, `decision_reason`, `note` (≤ 500), `source` (`DIRECT`, `APPLIED`), with
  `registration_status_changes`. Built: `DRAFT → SUBMITTED → APPROVED | REJECTED (reason) | WAITLISTED`, `WAITLISTED →
  APPROVED | WITHDRAWN`, `DRAFT | SUBMITTED | APPROVED → WITHDRAWN` (the first two not in the canonical machine, Q76),
  `APPROVED → DISQUALIFIED (reason)`; a direct entry is created `APPROVED`. An **entrant** is an approved registration
  (no table of its own: `ICompetitionStructure` and the reads say "entrant" for it, glossary.md). Rules: the team is in
  the tenant, of the competition's variant (`422 REGISTRATION_TEAM_VARIANT_MISMATCH`), and `ACTIVE` or `INACTIVE` (`409
  REGISTRATION_TEAM_UNAVAILABLE` otherwise); one registration per team and edition that isn't `WITHDRAWN` or `REJECTED`
  (`409 REGISTRATION_EXISTS` with `current`); applying and submitting need `REGISTRATION_OPEN` (`409
  EDITION_REGISTRATION_CLOSED`: a draft not submitted in time stays a draft; a late entry is the competition manager's
  direct entry); a direct entry needs `DRAFT`, `REGISTRATION_OPEN` or `REGISTRATION_CLOSED`; approving needs fewer
  approved entrants than the format's `participants.max` (`409 EDITION_ENTRANTS_FULL`). Withdrawing or disqualifying an
  entrant once the structure is published leaves the structure as it is (its pairings show the entrant as withdrawn;
  S10/S13 decide forfeits); before that the draw goes stale (D13). Category and age group of a team aren't checked (S07
  D7: descriptive; a player's age is eligibility's). `RegistrationApproved.V1` on approval or direct entry,
  `EntrantRemoved.V1` on withdrawal or disqualification of an approved one (IDs and codes, ADR-0015).
- **D9 — Rosters (ADR-0008).** One roster per approved registration, created with it (`DRAFT`). `competition.rosters`
  (`registration_id`, `status`, the rules version it was last checked against) with `roster_status_changes`, and
  `competition.roster_entries`: `person_id`, `membership_id` (the S08 membership it came from), `shirt_number` (text as
  S08 D7; optional; unique among the roster's active entries, `409 ROSTER_SHIRT_NUMBER_TAKEN` with `heldBy`), `position`
  (optional; a position code of the snapshot's sport version), `status` (`ACTIVE`, `REMOVED` with date and reason;
  `TRANSFERRED_OUT` is S24's), `added_on`. Built: `DRAFT → SUBMITTED → APPROVED` (`SUBMITTED → APPROVED` happens at
  submit when the snapshot's `roster.requires_approval` is false), `SUBMITTED → DRAFT` (return, notes), `APPROVED →
  LOCKED` (`roster.lock`, by hand; `edition.rosters.lock` locks every approved roster of the edition), `LOCKED →
  REOPENED` (reason) `→ SUBMITTED`. Entries change only in `DRAFT` and `REOPENED` (`409 ROSTER_STATUS_INVALID`). A
  removed entry stays (AR-18); adding the person again makes a new entry.
- **D10 — Building a roster.** Candidates are the team's players on the roster's day (`ITeamMembers.GetPlayersAsync`:
  the later of the edition's start and the tenant's today, and not after the edition's end), each with the membership's
  shirt number and position as the entry's defaults (RULE-ROS-004: the roster's number may differ). Adding takes
  `personId` (must be among the candidates: `422 ROSTER_PERSON_NOT_A_MEMBER`, unless the snapshot's
  `eligibility.membership_required` is false, when any `ACTIVE` person with an athlete profile for the variant may be
  added; no template sets it false in v1), and refuses a person already active on another roster of the same edition
  (`409 ROSTER_PERSON_ON_ANOTHER_ROSTER`, RULE-REG-001's spirit for players). `roster.max` counts active entries (`409
  ROSTER_FULL`); `roster.min` is checked at submit (`422 ROSTER_TOO_SMALL`). Limits come from the edition's current
  rules version.
- **D11 — Eligibility v1.** An evaluation per active roster entry: `competition.eligibility_evaluations` (append-only:
  entry, `result` `ELIGIBLE | CONDITIONAL | INELIGIBLE`, `reasons` as codes, the rules version and the day evaluated on,
  `evaluated_at`); the latest is current. Checks, on the roster's day (D10): **membership** — an `ACTIVE` membership in
  the team (`MEMBERSHIP_MISSING` → `INELIGIBLE`; `SUSPENDED` → `CONDITIONAL`, `MEMBERSHIP_SUSPENDED`; a loan counts);
  **age** — with `min_age` or `max_age` set, the person's age in whole years on `age_reference_date` (or the edition's
  start when null) within the limits (`AGE_OUT_OF_RANGE` → `INELIGIBLE`; no date of birth → `INELIGIBLE`, `AGE_UNKNOWN`,
  Q38); **minors' consent** — for a person not known to be an adult on the roster's day, the stricter of the tenant's
  setting (`minor_registration_consent`, ADR-0015: the tenant decides) and the snapshot's `minor_consent_required`
  (`TENANT_DEFAULT` is the tenant's setting; an edition can tighten the rule, never loosen it; Q73, Q74): `REQUIRED` and
  no active consent with `DATA_PROCESSING` → `INELIGIBLE` (`CONSENT_MISSING`), `RECOMMENDED` → `CONDITIONAL`, `OFF` →
  nothing. The facts come from Registry (D16) and Team Operations; nothing about the person is copied but the result and
  its codes (ADR-0015).
  - **When.** On add, on submit, approve and lock (each re-evaluates the whole roster), on `roster.eligibility.recheck`,
    and when `TeamMembershipChanged.V1` arrives for a person on an active entry (the consumer re-evaluates that entry;
    inbox-deduplicated, AR-16). Registry publishes nothing for a changed date of birth or consent in S09 (Q78): recheck
    and the next submit catch it. The roster's day is worked out again at each evaluation, so a membership whose last
    day was yesterday fails the next one; with no jobs, nothing re-evaluates by itself when a day passes. Reads show an
    override past its `expiresOn` as the result it overrode.
  - **Effect.** Submit refuses a roster with an `INELIGIBLE` entry that isn't overridden (`422
    ROSTER_INELIGIBLE_ENTRIES` listing them); `CONDITIONAL` passes and is shown. An entry that becomes `INELIGIBLE`
    after approval stays on the roster, flagged (RULE-ROS-005: never silently rewritten); S11's lineups refuse it.
  - **Overrides** (`roster.eligibility.override`, `REQUIRED_WITH_REASON`; competition manager only): the entry's
    evaluation is `OVERRIDDEN` until an optional `expiresOn` or the next evaluation whose result differs from the one
    overridden. `CONSENT_MISSING` under `REQUIRED` can't be overridden (`422 ELIGIBILITY_OVERRIDE_NOT_ALLOWED`: a legal
    requirement, ADR-0015).
- **D12 — Eligibility parameters (Q73).** `FOOTBALL_LEAGUE@2` and `FOOTBALL_CUP@2` (new files; `@1` unchanged, AR-13)
  make `eligibility.min_age` and `eligibility.max_age` (optional whole numbers 5–99: a new `nullable` flag on `int`),
  `eligibility.age_reference_date` (a new `date` parameter type: an ISO day, optional) and
  `eligibility.minor_consent_required` (`TENANT_DEFAULT`, `REQUIRED`, `RECOMMENDED`, `OFF`; the enum gains three values
  with a schema change; D11 applies the stricter of it and the tenant's setting) editable. The resolver and preview
  accept a day as `"2027-01-01"` and `null` for an optional value; `min_age ≤ max_age` is a rule between values. The
  wizard offers the latest versions. Seeds and tests that pinned `@1` keep working.
- **D13 — Structure and draws (formats.md, Instantiation).** One structure per edition from its format (stages, rounds,
  pairings as `IFormatGenerators` answers them); groups come with `GROUPS_THEN_KNOCKOUT` (S15).
  - **The draw** (`stage.draw.run`, audit `REQUIRED`): the approved entrants in the order the request gives (`SEEDED`,
    `MANUAL`) or registration order (`RANDOM`), the format's parameters from the current rules version, and a seed: the
    server draws a random `ulong` for `RANDOM` (stored and shown), `0` otherwise. `competition.draws` (append-only:
    inputs as entrant registration IDs, parameters, seed, format code and version, `output_hash`, the generated
    structure as JSON, reason, actor, time) and `competition.stages`, `rounds`, `pairings` (side kinds and references as
    the generator answers: an entrant's registration, `WINNER_OF`/`LOSER_OF` a pairing code, or a bye) for the current
    draw. In `DRAFT` (a direct-entry edition) the draw reads the draft rules, and a change to the template, the format
    or its parameters makes an unpublished draw stale; publishing freezes the rules (D6), so a published structure's
    rules change only by amendment, which can't touch the format (D7), and `stage.reopen` doesn't unfreeze them. A draw
    needs the edition's entrants within the format's participants (`422 FORMAT_PARTICIPANT_COUNT_INVALID` from the
    generator, said on the entrants).
  - **States:** `structure_status` `NONE → DRAFT` (a draw ran) `→ PUBLISHED` (`stage.publish`;
    `StageStructurePublished.V1`) and `PUBLISHED → DRAFT` (`stage.reopen`, reason; while no contest has started: S09 has
    none, S10/S12 add the check). Running the draw again in `DRAFT` replaces the current structure; every draw stays in
    `draws`. `stage.draw.override` (`REQUIRED_WITH_REASON`) is a draw with `MANUAL` order given by hand when the
    format's `seeding` isn't `MANUAL`. A change to the approved entrants while `DRAFT` marks the draw stale (the
    dashboard says so; publish refuses with `409 STAGE_DRAW_STALE`); while `PUBLISHED` it changes nothing (D8).
  - **Reproducible (Q34).** A test re-runs every stored draw's inputs and seed and compares `output_hash`; a format
    version's output never changes (Q34's default).
- **D14 — Actions and roles.** Reads (audit `NONE`, available while read-only): `competition.read`, `edition.read`,
  `registration.read`, `roster.read` (with eligibility), `stage.read`, for `TENANT_OWNER`, `TENANT_ADMIN`, `REGISTRAR`,
  `VIEWER`, `COMPETITION_MANAGER`, `RESULTS_OFFICER`, `SCORER` and `DATA_ENTRY` (the team manager's reads are below).
  Changes (audit `REQUIRED` unless said): `competition.create` (tenant only), `competition.update`,
  `competition.status.change` (`REQUIRED_WITH_REASON` for archive and unarchive), `competition.logo.set`, `.remove`;
  `edition.create` (`MAX_ACTIVE_EDITIONS`), `edition.update`, `edition.registration.open`, `.close`, `edition.start`,
  `edition.cancel` (reason), `edition.rules.amend` (reason); `registration.enter` (direct entry),
  `registration.approve`, `.reject` (reason), `.waitlist`, `.disqualify` (reason); `registration.create`, `.submit`,
  `.withdraw` (applying); `roster.entry.add`, `.update` (number, position), `.remove` (reason), `roster.submit`,
  `roster.approve`, `roster.return` (notes), `roster.lock`, `edition.rosters.lock`, `roster.reopen` (reason),
  `roster.eligibility.recheck` (audit `NONE`: it decides nothing, it records computed facts with their time),
  `roster.eligibility.override` (reason); `stage.draw.run`, `stage.draw.override` (reason), `stage.publish`,
  `stage.reopen` (reason). `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER` hold them all; the competition ones
  are `scopableBy: [TENANT, COMPETITION]` except `competition.create`. `TEAM_MANAGER` holds `registration.read`,
  `.create`, `.submit`, `.withdraw`, `roster.read`, `roster.entry.*`, `roster.submit` and `roster.eligibility.recheck`,
  `scopableBy` `TEAM` too (authorization.md's table; Q65's spirit: the team's side, never approval). `REGISTRAR` and
  `VIEWER` read. `format.read` and `ruleset.read` become `grantedToEveryMember` (global configuration, as `sport.read`),
  so a competition-only manager can amend rules and read the wizard's choices. Names follow docs/generated/actions.md;
  each task's plan confirms them.
- **D15 — Two doors (Q77).** The competition's routes are under `/api/admin/v1/competitions/{competitionId}/…`
  (editions, registrations, rosters, structure), `.ScopedBy(AssignmentScope.Competition, "competitionId")`; the team's
  are under `/api/admin/v1/teams/{teamId}/…` (`competition-entries`: the team's registrations with their editions and
  rosters; `open-editions`: editions of the team's variant in `REGISTRATION_OPEN`; registration create, submit,
  withdraw; the roster, its candidates (D10, under `roster.entry.add`), its entries, submit and recheck),
  `.ScopedBy(AssignmentScope.Team, "teamId")`. Each handler checks that the IDs in its route belong together (`404`
  otherwise, as S08 D12). The middleware stays one scope per route: no multi-scope chain in S09.
- **D16 — Contracts used and added.** Registry: `ITeamDirectory.SearchAsync(text, variant, limit)` (teams of the tenant
  not archived, matched as the Teams directory's `q`, with name, category and status: the entrant candidates) and
  `IPeopleDirectory.GetEligibilityFactsAsync(personIds, onDate, ageReferenceDate)` → per person: status, age status on
  `onDate`, age in whole years on the reference date (null without a date of birth), active consent scopes on `onDate`;
  never the date of birth. Tenancy: `ITenantSettings.GetMinorRegistrationConsentAsync(tenantId)`. Sports Configuration:
  `IRulesSnapshots.Read(canonicalJson)` → `RulesSnapshot` (the S05 carry-over: a stored snapshot read through
  Contracts). Team Operations: `ITeamMembers` as built. No action is checked by these; the caller checks its own.
- **D17 — Competitions Contracts.** `ICompetitionStructure`: an edition (competition, variant, dates, status, current
  rules version with its `RulesSnapshot` and every earlier one), its approved entrants (registration ID, team ID), its
  published stages, rounds and pairings, for S10. `IRosters.GetRosterAsync(editionId, teamId, onDate)`: active entries
  with the current eligibility and shirt numbers, for S11's lineups. Events (ADR-0009, IDs and codes only):
  `EditionRulesFrozen.V1`, `EditionRulesAmended.V1`, `RegistrationApproved.V1`, `EntrantRemoved.V1`, `RosterLocked.V1`,
  `StageStructurePublished.V1`; no consumer in S09. The `COMPETITION` scope provider (`CompetitionScopeChain`: no
  ancestors; exists = in the tenant and not archived; named by its name) is registered, so assigning and inviting at
  `COMPETITION` work and `AUTH_SCOPE_NOT_FOUND` applies only to unknown, another tenant's and archived competitions.
- **D18 — Reads (admin).** `GET /competitions` (`competition.read`: `q`, `variant`, `status` default all but `ARCHIVED`,
  cursor and `limit` as S07's directories), `GET /competitions/{competitionId}` (an ID only: the route is scoped, and
  the middleware takes a UUID; slugs are for S14's public routes) with its editions, `…/status-changes`; `GET
  …/editions/{editionId}` (dates, status, entry mode, rules summary, the checklist's facts: entrants approved and
  waiting, rosters by status, structure status), `…/rules` (every version: hash, reason, who and when, the snapshot in
  the API's names), `…/registrations` (`status` filter; each with the team named on the edition's start),
  `…/registrations/{registrationId}` with history, `…/rosters` (each with counts by eligibility), `…/rosters/{rosterId}`
  (entries with the person from `IPeopleDirectory.GetSummariesAsync`, number, position, the current evaluation and its
  reasons; removed entries listed apart), `…/entrant-candidates?q=` (D16's team search, each with its registration if
  any), `…/rosters/{rosterId}/candidates` (D10), `…/structure` (stages, rounds, pairings with entrants named; the
  current draw's seed and hash) and `…/draws` (history).
- **D19 — Classification.** `PUBLIC`: the competition's name, short name, slug, variant, logo, status, governing
  organisation; the edition's label, slug, dates, status; entrants; the published structure; roster entries' person,
  number and position (S14 shows them with the minors' rule, ADR-0015). `INTERNAL`: descriptions, registration notes and
  reasons, rules versions' reasons, draws' seeds and inputs, eligibility results, reasons and overrides, roster status
  and histories, `source`. No `PRIVATE` field; no public endpoint in S09 (S14).
- **D20 — The competition logo.** As S07-T4's team logo: a Platform media purpose `COMPETITION_LOGO` (JPEG, PNG, WebP,
  SVG as the team logo allows; the same size limit and variants), `PUT`/`DELETE …/competitions/{competitionId}/logo`
  (`competition.logo.set`, `.remove`), the public path ready for S14. The wizard's Basics doesn't upload: the logo is
  set on the competition page (one request per screen, no half-created state).
- **D21 — Screens.** Navigation **Competitions** (for `competition.read`).
  - **Competitions** list (name, sport, current edition and its status) and the competition page (header with logo,
    status and its actions; tabs Overview, Editions, History).
  - **New competition** (a page, six steps, state in the page): Basics (an existing competition or a new one: name,
    short name, governing organisation; the edition's label and dates), Sport (the tenant's enabled variants; fixed for
    an existing competition), Format (the variant's formats via the templates for it, with their parameters), Rules (the
    template for that sport and format, its editable parameters with plain help, the preview from the resolver on each
    change, problems on their fields), Entry (registration window and its days, or direct entry; the roster rules from
    the snapshot, read-only here), Review (everything, then **Create**: the competition, then the edition; a failure
    after the competition exists says so and keeps it, as S08 D19). **New edition** on a competition opens the wizard at
    Basics with the competition chosen.
  - **Edition dashboard** (`/competitions/{competitionId}/editions/{editionId}`): status and its actions, the
    **next-actions checklist** (open registration or enter teams → approve entrants → rosters approved → run the draw
    and publish; the steps S10–S11 build are not listed until they exist, AR-30), tabs **Entrants & registrations**
    (enter a team, approve, reject, waitlist, withdraw, disqualify), **Rosters** (by entrant with counts; a roster page
    with entries, eligibility with reasons in words, override, return, approve, lock, reopen), **Structure** (run the
    draw, override with a manual order, the rounds and pairings, publish, reopen), **Rules** (the current version read
    with `RulesetTemplateView`'s pieces, earlier versions, **Amend** with reason).
  - The team page's **Competitions & Rosters** tab (`registration.read` for the team): the team's entries by edition
    with status, **Register** for an open edition, the roster editor (add from current players with numbers, positions,
    remove with reason, submit, recheck), read-only once submitted.
  - Members & roles: **Roles for one competition** beside S08's team roles (`team-roles-field.tsx` generalised); a
    member's scoped role reads "Competition manager — Metro Football League". **My competitions** in a competition-only
    member's navigation, as My teams.

  Labels from definitions and the snapshot (AR-29), no sport word in web code (the ESLint rule). Phone, tablet and
  desktop, light and dark.
- **D22 — Locks.** One key per rule and tenant, never two at once: `competition.editions:<tenantId>` (the quota on
  create; slugs), `competition.registrations:<tenantId>` (one registration per team and edition; the entrant limit),
  `competition.rosters:<tenantId>` (shirt numbers, one roster per person per edition, `roster.max`),
  `competition.structure:<tenantId>` (draw, publish, reopen). Reads and evaluations take none.
- **D23 — Seeds.** `competition.demo.competitions` (order 50), from `demo-competitions.json` in Competitions, through
  its commands as the system. KMSA: **Metro Football League** (no governing organisation: KMSA isn't one of its own
  seeded organisations) with edition **2027** (6 February – 27 November 2027, `FOOTBALL_LEAGUE@2`, `ROUND_ROBIN` with
  two cycles, `roster.min` 11), the ten Senior Men teams entered directly, rosters in `DRAFT` from each team's seeded
  players (no submit: the seeded squads are smaller than the minimum), registration closed, the structure drawn in
  `SEEDED` order (the file's order, so no random seed is needed and the seed goes through the command as any caller's
  would) and published, so S10's demo starts from it; **Metro Under-17 Cup** with edition **2027** (`FOOTBALL_CUP@2`,
  `KNOCKOUT`, `max_age` 16 on 1 January 2027, `minor_consent_required: REQUIRED`), registration open, three under-17
  teams registered (two `SUBMITTED`, one `APPROVED`); **Metro Women's League** with edition **2027** in `DRAFT`. ELSSC:
  **Inter-Schools Football Festival** with one edition (its event pass allows one). Competition managers aren't seeded
  (an invitation needs a competition ID, as S08's team managers): the demo invites Moses Okello. Idempotent by slug; a
  tenant that isn't `ACTIVE` is skipped. Tests use API helpers (`CompetitionRequests`, `EditionRequests`,
  `RegistrationRequests`, `RosterRequests`) and `TestSportDefinitions`.
- **D24 — Isolation and authorization tests.** A sample for every new table; `RlsCoverageTests`' exception list
  unchanged. `AuthorizationMatrixTests` gains the competition pass: every route scoped by `COMPETITION` passes for its
  competition's manager and is `403` for another competition's; every team-door route passes for the team's manager and
  is `403` for another team's; every other admin route is `403` for a competition-only member.
- **D25 — No sport words.** Competitions reads every sport fact from the snapshot and definitions (AR-11):
  `SportLiteralTests` covers the module, and the web ESLint rule its screens.
- **D26 — Docs.** modules.md (Competitions as built; Registry's and Tenancy's new Contracts), authorization.md (the
  `COMPETITION` scope, the two doors, the new actions, `grantedToEveryMember` on `format.read` and `ruleset.read`),
  state-machines.md (competition, edition, registration, roster, eligibility and structure as built), rulesets.md (the
  `@2` templates, the new parameter types, the snapshot reader), formats.md (Instantiation as built), events-and-jobs.md
  and the events catalogue, glossary.md (entrant, roster entry, draw), admin-app.md (Competitions, the wizard, the
  edition dashboard, the team tab, My competitions), pilot-customer.md (the seeded competitions, S09's test tenants),
  roadmap.

## Out of scope

Fixtures, dates, venues and contests (S10); lineups, readiness and the first-contest roster lock (S11); results,
completing, closing, archiving and reopening an edition (S13); public competition pages (S14); groups and multi-stage
formats (S15); athlete (individual) entrants and `FIELD` contests (later sports); a team category on the competition and
checking teams against it; registration fees, documents and forms; deadlines that act by themselves (Q75); transfers and
`TRANSFERRED_OUT` (S24); a quick match (later); imports (Data Exchange); merges (S25).

## Tasks

### T1 — Module, competitions and the `COMPETITION` scope (~2 PRs, about 1,200 lines)
Deliver:
- D1, D2, D20: the module, first migration with RLS and table policies, actions, errors, catalogue entries,
  `ModuleDependencyTests`; competitions with create, update, lifecycle, logo, the reads (D18's competition part);
  isolation samples.
- D17's `CompetitionScopeChain` (exists, names); assigning and inviting at `COMPETITION`; D14's `grantedToEveryMember`
  for `format.read` and `ruleset.read`; `AuthorizationMatrixTests`' competition pass (D24).
- Likely T1a (module, competitions, reads, logo) and T1b (the scope provider, scoped assignment and invitations, the
  matrix).

Acceptance:
- [x] A competition of a variant the tenant hasn't enabled and a second one with the same name key are refused with
      their codes (tests).
- [x] Assigning or inviting a Competition manager at an unknown, another tenant's or an archived competition is
      `AUTH_SCOPE_NOT_FOUND`; at an existing one it works (tests).
- [x] Every new table has RLS and an isolation sample; the exception list is unchanged.

### T2 — Editions and rules (~3 PRs, about 1,700 lines)
Deliver:
- D12 in Sports Configuration: the `date` type, `nullable` integers, `FOOTBALL_LEAGUE@2` and `FOOTBALL_CUP@2`, the
  preview's handling; D16's `IRulesSnapshots.Read` (the carried-over item).
- D3–D7: editions with create (quota), update, lifecycle, freeze, amend, the rules reads; `EditionRulesFrozen`,
  `EditionRulesAmended`; Tenancy's `MAX_ACTIVE_EDITIONS` usage.
- Likely T2a (Sports Configuration's templates and types, the reader), T2b (editions, draft rules, quota, the reads),
  T2c (lifecycle, freeze, amend, events).

Acceptance:
- [x] An edition is created with `FOOTBALL_LEAGUE` and a changed bench size; the stored snapshot equals the preview's
      for the same request (hash compared) (test).
- [x] Leaving `DRAFT` freezes version 1: a rules change is `EDITION_RULES_FROZEN`; an amendment stores version 2 with
      its reason and keeps version 1 unchanged (tests, including the row's bytes).
- [x] `MAX_ACTIVE_EDITIONS` refuses the ninth active edition on STANDARD and the second under ELSSC's override;
      cancelling frees a place (tests).
- [x] `@1` templates still resolve as before; `@2` takes an age limit with its reference date (tests).
- [x] A new edition of an inactive or archived competition is `COMPETITION_UNAVAILABLE` (test).

### T3 — Registrations and entrants (~2 PRs, about 1,200 lines)
Deliver:
- D8, D15: direct entry, applying through the team's door, approve, reject, waitlist, withdraw, disqualify; the
  registration reads and the team's `competition-entries` and `open-editions`; D16's `ITeamDirectory.SearchAsync` and
  the entrant candidates; `RegistrationApproved`, `EntrantRemoved`; rosters created with approval (empty, `DRAFT`).
- Likely T3a (direct entry, the competition's door, decisions) and T3b (the team's door, candidates, events).

Acceptance:
- [x] A team of another variant, a disbanded team, a second registration of one team and an application while
      registration is closed are refused with their codes (tests).
- [x] A team manager registers and submits their team and gets `403` on another team's door and on approval; a
      competition manager approves (authorization tests).
- [x] Approving beyond the format's participants is `EDITION_ENTRANTS_FULL` (test).

### T4 — Rosters and eligibility (~3 PRs, about 1,800 lines)
Deliver:
- D9–D11: rosters and entries, candidates, numbers, limits, the lifecycle with return, lock, lock all and reopen;
  evaluations with membership, age and consent checks, recheck, overrides; the `TeamMembershipChanged` consumer; D16's
  `GetEligibilityFactsAsync` and `ITenantSettings`; D17's `IRosters`, `RosterLocked`.
- Likely T4a (rosters, entries, limits, numbers, lifecycle), T4b (eligibility and overrides), T4c (the consumer,
  `IRosters`, lock all).

Acceptance:
- [x] Only the team's current players can be added; a person on another roster of the edition, a taken number and a full
      roster are refused; submit refuses a roster below `roster.min` (tests).
- [x] An over-age player, one without a date of birth under an age limit and a minor without consent under `REQUIRED`
      are `INELIGIBLE` with their reasons; `RECOMMENDED` is `CONDITIONAL`; an override with a reason passes submit, a
      consent refusal can't be overridden (tests).
- [x] A membership ended after approval makes the entry `INELIGIBLE` through the consumer and leaves the roster as it is
      (test with the outbox).
- [x] A roster without required approval goes from submit to `APPROVED`; a locked roster takes no change until reopened
      with a reason (tests).

### T5 — Structure and draws (~2 PRs, about 1,100 lines)
Deliver:
- D13: the draw (random seed, seeded and manual orders, override), stages, rounds and pairings, publish and reopen,
  staleness; the reads; D4's `edition.start`; D17's `ICompetitionStructure`, `StageStructurePublished`; the
  reproducibility test (Q34).
- Likely T5a (draws, structure, reads) and T5b (publish, reopen, start, the contract, events).

Acceptance:
- [x] Six entrants in a double round robin give ten rounds of three pairings; every stored draw re-runs to its
      `output_hash` (tests).
- [x] A change to the entrants after a draw makes publish refuse with `STAGE_DRAW_STALE`; after publishing it changes
      nothing (tests).
- [x] `edition.start` needs the published structure and two entrants (test).

### T6 — Screens (~5 PRs, about 3,000 lines)
Deliver:
- D21: the Competitions list and page (T6a), the wizard (T6b), the edition dashboard with Entrants and the checklist
  (T6c), Rosters on both sides with eligibility (T6d), Structure, Rules and Members & roles with competition scopes and
  My competitions (T6e); Vitest for the wizard's steps and preview, the checklist, the roster editor and overrides;
  screenshots.

Acceptance:
- [x] The wizard shows the resolver's problems on their fields and creates the competition and edition; a failure after
      the competition exists is said (Vitest: `competitions/new/wizard.test.tsx`, S09-T6b1 #186).
- [x] A team manager sees **Competitions & Rosters** with **Register** and the roster editor for their team only; a
      competition manager sees **My competitions** and only that competition's controls (Vitest).
- [x] Labels come from definitions and the snapshot; no sport word in web code (ESLint rule).

### T7 — Demo data and slice close (~2 PRs, about 1,000 lines)
Deliver:
- D23's seeder and data; the slice demo e2e (`admin-competitions-demo`, the Demo above with at least 11 players per team
  from the API helpers) on two test tenants of its own (for example Oxpecker Sports Association and Waxbill Schools
  Sports Circle, added to pilot-customer.md's test-only names); docs (D26); slice acceptance with its evidence.

Acceptance:
- [x] `seed --category DEMO` twice gives KMSA its three competitions and ELSSC its festival, with no change on the
      second run (test: `DemoCompetitionSeederTests.Seeding_DEMO_twice_…`, S09-T7a #196).
- [x] The slice demo runs in CI (T7b e2e `admin-competitions-demo`, green in #197's E2E job on c4b5b03).

## Carried over from S08 (slice review 2026-12-12)

- A Contracts-level reader of a stored snapshot (`CanonicalJson` → `RulesSnapshot`) for Competitions and Contest
  Operations; today only Sports Configuration's `RulesetTemplateContent.ReadValues` reads the values (review #85 Q1;
  PROGRESS tech debt "From S05"). T2a (D16's `IRulesSnapshots.Read`). Done in T2a.
- Q34 (does a generator change need a new format version?): S09 stores draws with their hash and re-runs them (D13).
  T5a: the reproducibility test; the owner confirms Q34's default in T5a's plan.
- `TeamMembershipChanged.V1` has no consumer (S08 D16): T4c's eligibility consumer is the first. **Done (S09-T4c).**
- Assigning at `COMPETITION` is `AUTH_SCOPE_NOT_FOUND` for every competition (S08-T3a): T1b registers the provider.
  Done in T1b (#170).
- `RosterLockPolicy` holds only `FIRST_CONTEST` and `MinorConsentRequirement` only `TENANT_DEFAULT` (S05-T4a: "the
  slices that use them add more with a schema change"): T2a adds the consent values (D12); the lock policy stays until
  S11 (Q75). The consent values are done in T2a.

The rest of S08's tech debt keeps its trigger in PROGRESS.md ("From S08").

## Slice acceptance

- [x] "Metro Football League — 2027" is set up end to end: a double round robin on `FOOTBALL_LEAGUE` with an edited
      bench size, six entrants, rosters approved, the structure drawn and published; the snapshot is immutable after
      freezing and an amendment creates a new version (tests and the e2e). Evidence: e2e `admin-competitions-demo`
      (T7b); `EditionRulesTests` (freeze, version 2 keeps version 1), `StructureDrawTests`, `StructurePublishTests`; the
      DEMO seed's league (`DemoCompetitionSeederTests`).
- [x] A competition manager scoped to one competition can't manage another; a team manager works only through their
      team's door (authorization tests for every scoped endpoint). Evidence: `AuthorizationMatrixTests` (the team and
      competition passes over every scoped route), `TeamDoorRegistrationTests`; the e2e (another competition's address).
- [x] Eligibility v1 judges membership, age and minors' consent, with overrides by reason, and reacts to membership
      changes (tests). Evidence: `RosterEligibilityTests`, `RosterTeamChangesTests` (the `TeamMembershipChanged.V1`
      consumer).
- [x] Competitions, editions, rules versions, registrations, rosters, entries, evaluations, draws and structure are
      covered by the isolation harness; the RLS exception list is unchanged; every new endpoint has allowed and denied
      authorization tests. Evidence: `IsolationSamples` (Competition, CompetitionStatusChange, Edition,
      EditionStatusChange, EditionRulesVersion, Registration, RegistrationStatusChange, Roster, RosterEntry,
      RosterStatusChange, EligibilityEvaluation, EligibilityOverride, Draw, Stage, Round, Pairing, StructureStatusChange),
      `RlsCoverageTests` unchanged, `AuthorizationMatrixTests.Every_admin_and_platform_endpoint_is_authorized_by_its_action`.
- [x] `ICompetitionStructure`, `IRosters` and the events are ready for S10 and S11.
- [x] No sport code in generic backend or web code; the DEMO seed and the slice demo run (#197's CI on c4b5b03). Evidence: `SportLiteralTests`
      (every module but the engines and renderers), the web ESLint rule over identifiers and JSX text (T6e3),
      `DemoCompetitionSeederTests`, e2e `admin-competitions-demo`.
- [x] Docs updated (D26); the S08 carry-overs above are done or moved, and PROGRESS.md says where. The carry-overs are
      done (T1b, T2a, T4c, T5a); the lock policy stays with S11 (Q75). D26 as built: see T7b's note below.

## Implementation notes

(The builder adds notes here as tasks merge.)

- **T1a (#169):** the module, competitions (create, update, lifecycle, logo) and their reads. Evidence for T1's first
  and third boxes: `CreateCompetitionTests` (`COMPETITION_SPORT_NOT_ENABLED`, `COMPETITION_NAME_TAKEN`), the
  `CompetitionSample` and `CompetitionStatusChangeSample` isolation samples, `RlsCoverageTests` unchanged.
- **T1b:** `CompetitionScopeChain` in Competitions (as Registry's `TeamScopeChain`, not in Contracts): no ancestors;
  exists = in the tenant and not archived (an inactive competition takes roles); named by its name, whatever its
  status. `format.read` and `ruleset.read` are `grantedToEveryMember`. `AuthorizationMatrixTests` runs the team and
  competition passes through one routine; a competition-only manager gets `403` on `GET /competitions` and `POST
  /competitions` (D24), so T6e's **My competitions** reads `me.assignments`, as My teams. Tests:
  `CompetitionScopeChainTests`, `MemberEndpointsTests` and `ScopedInvitationTests` (assign, invite, lookup name,
  accept; refusals), the matrix. The duplicate-provider startup test no longer adds a fake `COMPETITION` provider (the
  real one would make a second). Closes the S08 carry-over "Assigning at `COMPETITION` is `AUTH_SCOPE_NOT_FOUND` for
  every competition". Review #169 Q1 (owner): `COMPETITION_NAME_TAKEN` keeps `heldBy` for a competition-scoped caller.
- **T2a (#171):** Sports Configuration only (D12, D16). Parameter type `date` and `nullable` on `int`/`date`
  (`ParameterValue.Null`; a string written exactly as `yyyy-MM-dd` reads as a day, any other as a code);
  `MinorConsentRequirement` gains `REQUIRED`, `RECOMMENDED`, `OFF` and may be a tenant's choice; `FOOTBALL_LEAGUE@2` and
  `FOOTBALL_CUP@2` are new files (`football-league-2.yaml`, `football-cup-2.yaml`), version 1's rules plus the four
  eligibility parameters; a request without a version now resolves `@2`. `IRulesSnapshots.Read` is a singleton that
  reads no stored definition. Evidence for T2's fourth box: `RulesetVersion2Tests` (`@1` keeps the pinned demo hash
  beside `@2`; `@2` with `max_age` 17 and `age_reference_date` 2027-01-01), `RulesetPreviewEndpointTests`
  (`Version_2_takes_an_age_limit_with_its_reference_day_and_null_for_no_limit`, the `@1` demo pinned at `?version=1`).
- **T2b:** editions with draft rules, the quota and the reads (D3–D5, D14, D15, D18, D22). Owner-approved defaults:
  `edition_status_changes` now, with the creation row; `422 EDITION_TEMPLATE_NOT_FOUND` on `rules.template.code` (on
  `rules.template.version` when only that version is missing); `409 EDITION_LABEL_TAKEN` with `heldBy`; registration
  days on or before the end (they may be before the start), opens ≤ closes, else `EDITION_DATES_INVALID` on the field;
  an archived competition's editions can't be changed (`COMPETITION_ARCHIVED`), an inactive one's can; the preview's
  body reader moved into Sports Configuration Contracts (`IRulesetJsonResolver`); the full snapshot read (`…/rules`)
  waits for T2c, the edition read shows the request and the hash; `entryMode` changes only in `DRAFT`. Resolver
  problems come back under `rules.` (`rules.format.parameters.<code>`, `rules.overrides.<path>`). Evidence for T2's
  first box: `CreateEditionTests.An_edition_is_created_with_a_changed_bench_size_and_stores_the_preview_s_snapshot` ( hash
  compared, and the stored text's SHA-256); fifth box: `CreateEditionTests` (`COMPETITION_UNAVAILABLE` for inactive
  and archived). Third box partly: `EditionQuotaTests` refuses the ninth on STANDARD and the second under ELSSC's
  override; a cancel is set in SQL until T2c's `edition.cancel`, so the box stays open.
- **T2c:** the edition's lifecycle, freezing and amending (D4, D6, D7, D18's `…/rules`). Owner-approved defaults (plan
  2026-12-18): `edition.start` stays with T5b with the structure's publish freeze (its readiness needs entrants and a
  published structure); cancelling a draft freezes its rules too (ADR-0006's "leaves `DRAFT`"); an update after the
  freeze must send the current rules (the same hash, else `409 EDITION_RULES_FROZEN` on `rules`), may change the label,
  dates and registration days, and not the entry mode (`409 EDITION_STATUS_INVALID` on `entryMode`); a cancelled edition
  takes no change; the edition's `rules_*` columns mirror the current version and `current_rules_version` names it;
  `RulesSnapshotResponse` and `RulesetValuesResponse` moved to Sports Configuration's Contracts (the OpenAPI schema names
  are unchanged); routes `POST …/registration/open`, `…/registration/close`, `…/cancel`, `…/rules/amendments` (problems
  under `overrides.`), `GET …/rules`. Builder: every edition change refuses an archived competition's edition
  (`COMPETITION_ARCHIVED`, as T2b's update); `EDITION_STATUS_INVALID`, `EDITION_RULES_FROZEN`, `EDITION_RULES_UNCHANGED`
  added. Evidence for T2's second box: `EditionRulesTests.Leaving_draft_freezes_version_1_and_an_amendment_stores_version_2_keeping_version_1_unchanged`
  (version 1's whole row as text before and after the amendment); third box: `EditionQuotaTests` now cancels through
  `edition.cancel`. Other tests: `EditionLifecycleTests`, `EditionRulesTests`, `EditionTests` (unit), the
  `EditionRulesVersion` isolation sample and table policy.
- **T3a:** direct entry and the competition's decisions (D8, D15, D18, D22). Owner-approved defaults (plan 2026-12-18):
  `RegistrationApproved.V1` and `EntrantRemoved.V1` come with T3a, where the changes that raise them are built; rosters
  are created with approval in T4a, where their table arrives (with an empty `DRAFT` roster for every registration
  approved before it); the competition's routes have `…/withdraw` too (`registration.withdraw`, no reason); approve,
  reject and waitlist need the edition `REGISTRATION_OPEN` or `REGISTRATION_CLOSED`, withdraw and disqualify any status
  but `CANCELLED`, a direct entry `DRAFT`, `REGISTRATION_OPEN` or `REGISTRATION_CLOSED`. Routes under
  `…/editions/{editionId}/registrations`: `POST` (enter), `GET` (list, `status`), `GET …/{registrationId}`, `POST
  …/{registrationId}/approve|reject|waitlist|withdraw|disqualify`. Builder: `REGISTRATION_TEAM_NOT_FOUND` (422, an unknown
  or another tenant's team), `REGISTRATION_STATUS_INVALID`, `REGISTRATION_NOT_FOUND`, `REGISTRATION_CONCURRENCY_CONFLICT`
  added; approving checks the team again (`REGISTRATION_TEAM_UNAVAILABLE` for a team suspended since it applied); a
  disqualified registration keeps its team's place; owner (PR #174 review): a draft's new format must take the entrants it already has (`PUT …/editions/{id}` is `EDITION_ENTRANTS_FULL` on `rules` otherwise; the edition row is locked for update, so an entry made at once is counted or sees the new format; `UpdateEditionTests.A_draft_s_new_format_must_take_the_entrants_it_has`); the edition read gains `registrations` (approved, submitted,
  waitlisted counts) for the checklist. Evidence for T3's first box, the parts on the competition's door:
  `RegistrationTests.A_team_of_another_sport_a_disbanded_or_unknown_team_and_a_second_registration_are_refused` (an
  application while registration is closed needs the team's door: T3b); third box:
  `RegistrationTests.Approving_beyond_the_format_s_participants_is_entrants_full_and_a_withdrawal_frees_a_place`; the
  second box's competition-manager half: `RegistrationTests.A_competition_manager_decides_for_their_competition_only_and_a_registrar_reads`
  and the matrix's competition pass (the team manager's half is T3b's). Other tests: `RegistrationTests` (unit), the
  `Registration` and `RegistrationStatusChange` isolation samples and table policies.
- **T3b:** the team's door, its reads and the entrant candidates (D8, D15, D16, D18). Owner-approved defaults (plan
  2026-12-19): `registration.candidates` is its own action (audit `NONE`, granted with `registration.enter`), so the
  search writes no audit entry per request; an unknown team in a team's route is `404 COMPETITION_TEAM_NOT_FOUND`
  (`REGISTRATION_TEAM_NOT_FOUND` stays `422` for the direct entry's body); `TENANT_OWNER`, `TENANT_ADMIN` and
  `COMPETITION_MANAGER` hold `registration.create` and `.submit` too (tenant-wide only: neither is scopable by
  `COMPETITION`); `open-editions` lists editions where the team already holds a place, with that registration. Routes:
  `GET /teams/{teamId}/open-editions`, `GET …/competition-entries` (rosters join in T4), `POST …/registrations`
  (`{ editionId, note? }`), `POST …/registrations/{registrationId}/submit|withdraw` (`If-Match`), and the competition's
  `GET …/editions/{editionId}/entrant-candidates?q=&limit=` (1–50, default 20, `hasMore`). Builder:
  `EDITION_REGISTRATION_CLOSED` (409) added; Registry's `ITeamDirectory.SearchAsync` shares the directory's matching
  (`TeamSearch`); the domain's `Apply`/`Submit` are unchanged (the handlers check the edition is open, as T3a's note on
  `Apply` said); a change through the team's door answers with `Location` at the competition's registration path (the
  resource's one address; a team manager reads it through `competition-entries`). Evidence for T3's first box, the
  team's door: `TeamDoorRegistrationTests.Applying_while_registration_is_closed_a_team_of_another_sport_a_disbanded_team_and_a_second_application_are_refused`;
  second box: `TeamDoorRegistrationTests.A_team_manager_applies_and_submits_and_the_competition_approves` and
  `…A_team_manager_gets_403_on_another_team_s_door_and_on_the_competition_s_routes`, and the matrix's team pass (every
  team-door route). Other tests: the rest of `TeamDoorRegistrationTests`, `EntrantCandidatesTests`,
  `TeamDirectoryContractTests.The_search_finds_the_scopes_tenants_teams_of_a_variant_that_aren_t_archived_in_the_directory_s_order`,
  `RoleCatalogueTests` (the new grants). No migrations, events or isolation samples (no new tables).
- **T4a1:** rosters, their entries, candidates and reads (D9, D10, D14, D15, D18, D22, D24). Owner-approved split and
  defaults (plan 2026-12-19): T4a2 builds submit, approve, return, lock and reopen with `roster.min` and
  `RosterLocked.V1`; rosters change in every edition status but `CANCELLED` (an archived competition's are
  `COMPETITION_ARCHIVED`); a withdrawn or disqualified registration's roster takes no change (`409
  ROSTER_ENTRANT_REMOVED`); entry changes take no `If-Match` (an advisory lock on the tenant's rosters serialises them);
  `eligibility.membership_required: false` waits for T4b. Tables `rosters`, `roster_entries`, `roster_status_changes`
  (append-only) with RLS; the migration gives every registration already `APPROVED` a `DRAFT` roster and its first
  history row (actor and instant of the approval). Routes, on the competition's door
  (`/competitions/{id}/editions/{editionId}/rosters…`) and the team's (`/teams/{teamId}/rosters/{rosterId}…`): `GET`
  (list: competition only), `GET …/{rosterId}` (ETag), `GET …/candidates` (the team's players on the roster's day: the
  edition's start, or today once it has started, capped at its end), `POST …/entries` (`{ personId, shirtNumber?,
  position? }`; a missing number or position takes the membership's), `PUT …/entries/{entryId}` (replaces both),
  `POST …/entries/{entryId}/remove` (reason). Builder: `roster.candidates` is its own action (audit `NONE`, granted with
  `roster.entry.add`), as T3b's `registration.candidates`, where D15 put the candidates under `roster.entry.add`;
  `ROSTER_ENTRY_REMOVED` and `ROSTER_POSITION_UNKNOWN` (a position the sport doesn't define) added to the planned codes;
  a taken number and a person on another roster answer with `heldBy`. The edition read gains `rosters` (counts by
  status, entrants only) and `competition-entries` each entry's `roster` (id, status, active entries). Tests:
  `RosterTests` (unit and integration), `RostersMigrationTests`, the `Roster`, `RosterEntry` and `RosterStatusChange`
  isolation samples and table policies, the matrix's two passes, `RoleCatalogueTests`.
- **T4a2:** the roster's lifecycle (D9, D14, D15, D17's `RosterLocked.V1`). Owner-approved defaults (plan 2026-12-19):
  submit through either door, approve, return, lock and reopen through the competition's only; locking is by hand
  whatever the rules' lock policy; the moves work in every edition status but `CANCELLED`; return's notes are its audit
  reason; reopen publishes no event. Routes `POST …/rosters/{rosterId}/submit|approve|lock` (body optional, `{ version }`),
  `…/return` (`{ notes }`), `…/reopen` (`{ reason }`), each with `If-Match`. Submit takes `roster.min` and
  `roster.requires_approval` from the edition's current rules and records `checked_rules_version`. Builder: `Roster.Lock`
  takes the roster's edition so the event carries its competition; a roster's history reads as its chain
  (`RosterStatusChange.InOrder`), since a submit straight to approved writes two rows at one instant and version 7 IDs
  made in one millisecond aren't ordered (the full run caught it). No template sets `requires_approval` false and it isn't
  a parameter, so `RosterLifecycleTests` sets it in the stored snapshot as its starting point. Evidence for T4's first
  box, the submit part: `RosterLifecycleTests.A_roster_is_submitted_from_its_minimum_then_approved_and_locked_publishing_RosterLocked`
  (`ROSTER_TOO_SMALL` with ten of eleven); fourth box: `RosterLifecycleTests.Without_required_approval_submit_goes_straight_to_approved_recording_the_frozen_rules_version`
  and `…A_returned_roster_takes_changes_again_and_a_locked_one_only_once_reopened_with_a_reason`. Other tests: `…A_team_manager_submits_through_the_team_s_door_and_only_the_competition_decides`,
  `RosterTests` (unit: the lock's event), the matrix, `RoleCatalogueTests`. No migration.
- **T4b1:** eligibility evaluations (D11, D16). T4b is two PRs (owner, plan 2026-12-20): T4b1 evaluations, recheck and
  the submit refusal; T4b2 overrides with expiry and `ELIGIBILITY_OVERRIDE_NOT_ALLOWED`. Owner-approved defaults: add
  evaluates the new entry, submit, approve and lock the whole roster; approve and lock refuse nothing for eligibility;
  every evaluation appends a row; a person's status isn't checked (Q79); with `membership_required` false the
  membership check is skipped; recheck works in any roster status. Built: `competition.eligibility_evaluations`
  (append-only, RLS, composite key to the entry, a `sequence` identity column orders an entry's rows, since version 7
  IDs made in one millisecond aren't ordered); the consent rule applied is stored with each row (T4b2 needs it for
  "`CONSENT_MISSING` under `REQUIRED`"). Builder: `RECOMMENDED` without consent is `CONDITIONAL` with the same code
  `CONSENT_MISSING` (the plan named no other); the refused submit lists `ineligibleEntries` (entry, person, reasons)
  and stores nothing; the roster read shows each entry's latest `eligibility`, the list counts active entries by result.
  Registry's Contracts enum is `PersonConsentScope` (Registry's domain already has `ConsentScope`). Evidence for T4's
  second box, the evaluation part: `RosterEligibilityTests.An_over_age_player_one_without_a_date_of_birth_and_a_minor_without_consent_stop_the_submit`,
  `…A_minor_without_consent_under_RECOMMENDED_is_conditional_and_passes_the_submit`; overrides follow in T4b2. Other
  tests: `EligibilityEvaluatorTests`, `AgeTests` (whole years), `PeopleDirectoryEligibilityFactsTests`,
  `TenantSettingsReaderTests`, the rest of `RosterEligibilityTests`, the isolation sample, `RoleCatalogueTests`.
- **T4b2:** eligibility overrides (D11). Owner-approved defaults (plan 2026-12-20): an override ends when a later
  evaluation's result or reasons differ from the ones it overrode, or one has `CONSENT_MISSING` under `REQUIRED`, and
  after its `expiresOn` (the tenant's date, today or later when given); `INELIGIBLE` and `CONDITIONAL` can be overridden
  in any roster status, through the competition's door only, by the roles of the roster decisions; `ELIGIBLE`, never
  evaluated and `CONSENT_MISSING` under `REQUIRED` are `422 ELIGIBILITY_OVERRIDE_NOT_ALLOWED` (cause in `detail`); no
  `If-Match`, no event. Built: `competition.eligibility_overrides` (append-only, RLS, composite keys to the entry and the
  evaluation, `sequence`); reads show `OVERRIDDEN` with `override` (result overridden, reason, by, at, last day) and the
  list counts `overridden`; an ended override isn't shown. The roster's `ETag` comes from the roster row, which neither
  an override nor a recheck changes. Evidence for T4's second box, the override part:
  `RosterEligibilityTests.An_override_with_a_reason_passes_the_submit_and_a_required_consent_can_t_be_overridden`. Other
  tests: `…An_override_ends_after_its_last_day_or_when_a_later_evaluation_differs`,
  `…A_conditional_entry_can_be_overridden_and_one_never_evaluated_can_t`,
  `…An_override_needs_the_competition_s_permission_and_an_active_entry`, `EligibilityOverrideTests` (unit), the isolation
  sample, `RoleCatalogueTests`.
- **T4c:** the consumer, lock all and `IRosters` (D9, D11, D17). Owner-approved defaults (plan 2026-12-21): the consumer
  `competitions.roster_eligibility` takes every change kind of a **player** membership (staff are ignored) and evaluates
  the person's active entries again on the team's rosters, under the rosters lock, where the registration is `APPROVED`,
  the edition isn't `CANCELLED` and hasn't ended (end day before the tenant's today) and the competition isn't archived;
  it never changes a roster's status, and a redelivery is skipped by the inbox. `POST …/editions/{editionId}/rosters/lock`
  (`edition.rosters.lock`, audit `REQUIRED`, the roles of the roster decisions, competition's door) locks every
  `APPROVED` roster of the edition's approved registrations, evaluates each and publishes `RosterLocked.V1` for each;
  it takes no `If-Match`, answers the edition's rosters (200 with nothing to lock, nothing saved), refuses a cancelled
  edition (`EDITION_STATUS_INVALID`) and an archived competition, and the audit's metadata lists the locked roster IDs.
  `IRosters.GetRosterAsync(editionId, teamId, onDate)` (Contracts) returns the roster's status and its entries active on
  `onDate` (by shirt number) with their eligibility judged on that day (an override past its last day no longer counts),
  or null without a roster; S11 reads it for lineups. No migration, no new codes. Evidence for T4's third box:
  `RosterTeamChangesTests.A_membership_ended_after_approval_makes_the_entry_ineligible_through_the_consumer_and_leaves_the_roster`.
  Other tests: `…A_cancelled_edition_s_rosters_aren_t_evaluated_again`,
  `…A_withdrawn_entrant_s_roster_and_an_ended_edition_s_rosters_aren_t_evaluated_again`,
  `…Lock_all_locks_every_approved_roster_and_leaves_the_others`,
  `…Lock_all_refuses_a_cancelled_edition_an_edition_of_another_competition_and_an_archived_competition`,
  `…IRosters_reads_the_entries_active_on_a_day_with_their_eligibility_on_it`, `RoleCatalogueTests`. The slice box
  "`ICompetitionStructure`, `IRosters` and the events are ready" waits for T5's `ICompetitionStructure`.
- **T5a:** the draw, the structure and its reads (D13, D22). Owner-approved defaults (plan 2026-12-22): T5b builds
  publish, reopen, `edition.start`, `ICompetitionStructure` and `StageStructurePublished.V1`. Every draw is kept with its
  own rows: `draws` (inputs: entrants in order, generator parameters, seed, format and rules versions, `output_hash`,
  kind, reason, actor, instant) and `stages` → `rounds` → `pairings`, all append-only with RLS, never updated or
  deleted; `editions.current_draw_id` names the structure and `editions.structure_status` is `NONE` until the first
  draw, then `DRAFT` (the spec said the tables hold the current draw; history over overwrite instead). Staleness is
  derived when the structure is read: `ENTRANTS_CHANGED` (the drawn set differs from the approved registrations) and
  `RULES_CHANGED` (template, format or format parameters differ from the edition's current rules; overrides such as a
  bench size don't count); only a `DRAFT` structure is stale. A draw runs in every edition status but `CANCELLED` (`409
  EDITION_STATUS_INVALID`), never on a `PUBLISHED` structure (`409 STAGE_STRUCTURE_STATUS_INVALID`), and an archived
  competition's is `COMPETITION_ARCHIVED`. Routes on the competition's door (`…/editions/{editionId}`): `GET
  …/structure` and `GET …/draws` (`stage.read`, newest first, `current`), `POST …/structure/draw` (`stage.draw.run`, `{
  order? }`) and `POST …/structure/draw/override` (`stage.draw.override`, `{ order, reason }`). Seeding: RANDOM takes
  no order (`422 STAGE_DRAW_ORDER_INVALID` on `order`) and draws a new 64-bit seed over the approved entrants in
  registration order (the order the registrations were created); SEEDED and MANUAL need an order naming every approved entrant once (`null` places a bye, which
  the generator judges); a format without seeding (`SINGLE_CONTEST`) takes an optional order. An override runs the
  format with seeding `MANUAL` and the order given; it is refused for a format without seeding or already `MANUAL` (`422
  STAGE_DRAW_OVERRIDE_NOT_ALLOWED`). Generator refusals pass through with their codes: `FORMAT_PARTICIPANT_COUNT_INVALID`
  on `entrants`, `FORMAT_ENTRANTS_INVALID` on `order`, `FORMAT_PARAMETER_INVALID` on `rules.format.parameters`. Draws
  take the tenant's structure advisory lock, the competition's registration lock, the edition `FOR UPDATE` and the
  approved registrations `FOR SHARE`. The edition read gains `structure { status, stale }`. Builder: no structure JSON
  on `draws` (the per-draw tables keep it); `stage.read` is granted with the competition reads (VIEWER, SCORER
  included). Evidence for T5's first box: `StructureDrawTests.Six_entrants_in_a_double_round_robin_give_ten_rounds_of_three_pairings_and_every_draw_re_runs_to_its_hash`
  (every test of the class re-runs each stored draw and compares `output_hash`, Q34). Other tests: the rest of
  `StructureDrawTests`, `DrawTests` (unit), the isolation samples for the four tables, `TableAccessPolicies`,
  `RoleCatalogueTests`.
- **T5b1:** publish, reopen, start and the event (D4, D6, D13, D17's `StageStructurePublished.V1`, D22). T5b is two PRs
  (owner, plan 2026-12-22): T5b1 these, T5b2 `ICompetitionStructure`. Owner-approved defaults: every structure move is
  kept in `competition.structure_status_changes` (append-only, RLS, `sequence`; edition, draw, from, to, reopen's reason,
  actor, instant), the migration copying one row per earlier draw; publish takes an optional `{ drawId }` (`409
  STAGE_DRAW_NOT_CURRENT` when another draw replaced it); a direct-entry draft frozen at publish keeps D7's statuses for
  amendments (none before it starts) and its entry mode (the PROGRESS tech debt item, now keyed on `RulesFrozen` too).
  Routes `POST …/editions/{editionId}/structure/publish` (`stage.publish`, `REQUIRED`) and `…/structure/reopen`
  (`stage.reopen`, `REQUIRED_WITH_REASON`, `{ reason }`), both in every edition status but `CANCELLED`, under the
  structure lock, a share lock on the competition and the edition `FOR UPDATE`; publish reads the approved registrations
  `FOR SHARE`, refuses a stale draw with `409 STAGE_DRAW_STALE` and `staleReasons`, freezes a draft's rules as version 1
  first (`EditionRulesFrozen.V1`, then `StageStructurePublished.V1`, both on the edition's outbox aggregate); reopen
  keeps the draw current and the rules frozen. `POST …/editions/{editionId}/start` (`edition.start`, `REQUIRED`, `{
  version? }`, `If-Match`): `REGISTRATION_CLOSED` or a `DIRECT` draft, at least two approved entrants and a published
  structure, else `422 EDITION_NOT_READY` with `missing` (`ENTRANTS`, `STRUCTURE`); it locks the edition for update
  (no advisory lock: draws, publishes and registration changes all lock that row). The structure read gives each entrant
  its registration's `status`, so a published pairing shows a withdrawn or disqualified entrant (D8). Evidence for T5's
  second box: `StructurePublishTests.A_change_to_the_entrants_after_a_draw_makes_publish_stale_and_after_publishing_changes_nothing`;
  third box: `EditionStartTests.Start_needs_the_published_structure_and_two_entrants`. Other tests: the rest of
  `StructurePublishTests` and `EditionStartTests`, `StructureHistoryMigrationTests`, `DrawTests` (unit: publish, reopen,
  start, the entry mode), the `StructureStatusChange` isolation sample and table policy, `RoleCatalogueTests`;
  `StructureDrawTests` now publishes and reopens through the API instead of setting the status.
- **T5b2:** `ICompetitionStructure` (D17). Owner decision (plan 2026-12-22): `Competitions.Contracts` references
  `SportsConfiguration.Contracts` (the first Contracts-to-Contracts reference; `ModuleBoundaryTests` allows it), so the
  contract gives the `RulesSnapshot` itself and reuses `StageType` and `PairingSideKind`. Owner-approved defaults:
  `GetAsync(editionId)` returns the edition (competition, variant, dates, `EditionState`), `CurrentRules` (null while
  the rules are a draft) and every frozen version oldest first (version, snapshot read through `IRulesSnapshots`,
  `EffectiveFrom`), the approved entrants (registration ID, team ID) in registration order (the order a draw takes
  them), and `Structure` only when `PUBLISHED` (null for `NONE`, `DRAFT` and a reopened structure): the draw's ID and
  `output_hash` (as in `StageStructurePublished.V1`, so S10 can tell a replaced draw) and its stages, rounds and
  pairings with their row IDs. A published pairing keeps a registration withdrawn or disqualified since (D8); it is no
  longer in the entrants. Null for an unknown or another tenant's edition; checks no action and takes no lock. No
  migration, no endpoint, no new codes. Evidence for the slice box "`ICompetitionStructure`, `IRosters` and the events
  are ready": `CompetitionStructureContractTests` (with T4c's `IRosters` test and the events' tests).
- **T6a1:** owner split T6a in two (plan 2026-12-22): T6a1 the list and a competition's page read-only, T6a2 the
  status moves and the logo control; **Edit details** moves to T6b, which builds the same fields for the wizard's Basics.
  Owner decision: `CompetitionListItem` gains `currentEdition` (ID, label, status; `PUBLIC`): the latest start that
  isn't `CANCELLED`, else the latest start, null without an edition (T1a's handler said T2 would add it; it hadn't). No
  migration, no new codes. Web: the **Competitions** navigation group and entry (`competition.read`), the directory,
  and `competitions/[competitionId]` under a layout with the competition's capabilities (`useCompetitionCapabilities`,
  `scopeType=COMPETITION`), so T6e's My competitions needs no change to the page; editions aren't linked until T6c, no
  New competition or New edition until T6b (AR-30). Tests: `CompetitionReadsTests`
  (`Each_competition_has_its_latest_edition_that_isn_t_cancelled_else_its_latest`), `competitions.test.tsx`,
  `competition.test.tsx` (a competition manager's page without the back link), `navigation.test.ts`; screenshots from
  `admin-screenshots.spec.ts` ("competition screens", tenant `sandgrouse-sports`).
- **T6a2:** the competition page's status moves and logo control, web only (the API is T1a's). Owner-approved defaults
  (plan 2026-12-23): unarchiving always goes back to inactive, as the API does; a refused unarchive names the
  competition holding the name (`heldBy`), linked for whoever may open the directory (`ActionDialog` gains
  `errorDetail`, shown under the refusal's message); archiving a competition with an edition open or in progress is
  allowed and not warned about (a block would be a backend rule); no SVG logo (the team logo takes PNG, JPEG and WebP).
  No migration, codes, events or dependencies. Tests: `actions.test.tsx` (the moves per status, reason and
  `If-Match`, the name refusal, a conflict, the logo, read-only, viewer, a competition manager); screenshots
  `competition-overview` with the controls and `competition-archive-dialog`.
- **T6b1:** the owner split T6b in two (plan 2026-12-23): T6b1 the New competition wizard, T6b2 New edition on a
  competition (under its layout, so a competition manager has it) and Edit details. Owner-approved defaults: Basics
  also asks for the description (the same fields as Edit details); no logo in the wizard (D20 over admin-app.md's
  list); the answers live in the page only, with no warning on leaving; Create opens the competition's Editions tab
  until T6c's dashboard. Web only: no migration, codes, events or dependencies. Builder: the template page's rules
  sections are a piece of their own (`RulesetRules`), which the preview shows for the resolved snapshot; the edition
  pins the template and format versions the preview answered (`rules.template.version`, `rules.format.version`), and
  only values changed from their defaults are sent; Next on Rules waits for a preview without problems (pressed
  while the rules are checked, it goes on when the answer comes); the format's
  settings are checked for range before the preview (`checkParameters`), the rest is the resolver's. Evidence for
  T6's first box: `wizard.test.tsx` (`shows the resolver's problems on their fields …`, `creates the competition, then
  its edition pinned …`, `says when the edition fails after the competition exists …`); `parameter-input.test.tsx`;
  screenshots `competition-wizard-basics`, `-rules`, `-review`. The third box (ESLint rule) stays open until T6e.
  Size: about 1,380 production lines in one PR (owner, 2026-12-23).
- **T6b2:** New edition on a competition and its Edit details, web only (the API exists). Owner-approved
  defaults (plan 2026-12-23): New competition's Basics doesn't offer an existing competition (D21's "an existing
  competition or a new one"): **New edition** on the competition's Editions tab opens the same wizard with it chosen
  (`/competitions/{id}/editions/new`, under the competition's layout, so a competition manager has it), only while the
  competition is active; Edit details is its own page (`/competitions/{id}/edit`), as a team's. Builder: the
  competition's fields are `CompetitionFields` and `competition-form.ts`, shared by Basics and Edit details; with a
  competition chosen, Basics checks only the edition's fields. No migration, codes, events or dependencies. Evidence
  for T6's first box (the existing-competition path): `new-edition.test.tsx` (`creates only the edition, pinned to the
  versions previewed …`, `puts a refusal of the edition under its field on Basics …`); Edit details:
  `edit-competition.test.tsx`; screenshots `competition-edit-details`, `competition-new-edition-basics`.
- **T6c1:** the owner split T6c in two (plan 2026-12-23): T6c1 the edition dashboard, T6c2 the Entrants &
  registrations tab. Owner-approved defaults: editing an edition (`edition.update`) comes with T6e beside the Rules
  tab; checklist steps whose tab doesn't exist yet show their facts without a link. Web only (the API exists). The
  checklist (`editionChecklist`) reads the edition's counts: **Open registration** done once it leaves draft (or
  **Enter teams**, direct entry, done at two approved), **Approve entrants** done at two approved and none submitted or
  waitlisted, **Rosters approved** done when every roster is approved or locked, **Run the draw and publish** done when
  the structure is published, **Start** done in progress; none for a cancelled edition; S10–S11's steps aren't listed
  (AR-30). Evidence for T6's "Vitest for … the checklist": `edition-data.test.ts`; the dashboard and its moves:
  `edition-dashboard.test.tsx`; screenshots `edition-dashboard`, `edition-open-registration-dialog`.
- **T6c2:** the edition's Entrants & registrations tab, web only (the API exists; owner-approved plan 2026-12-23, one
  PR). The dashboard gets tabs (Overview, Entrants & registrations, `?tab=`), and the checklist's Enter teams and
  Approve entrants steps link to the new one. Owner-approved defaults: registrations in three sections (waiting,
  entrants, others); each row's menu has History and the decisions its status and the edition's allow; **Enter a
  team** is a dialog over `entrant-candidates` (`RecordSearchField`) with an optional note. Builder: the entrant limit
  isn't shown (`EditionResponse` doesn't carry the format's `participants.max`); `CommandDialog` takes an
  `errorDetail`, as `ActionDialog`; refusals keep the catalogue's message and add only what to do next (a full edition,
  a team already registered). No migration, codes, events or dependencies. Evidence: `registration-data.test.ts`
  (moves per status, sections, what a removal says about the structure, teams that can't be entered);
  `entrants.test.tsx` (the list, decisions with `If-Match` and reasons, a conflict, history, Enter a team, read-only,
  archived, viewer, competition manager, the checklist's links); screenshots `edition-entrants`,
  `edition-enter-team-dialog`.
- **T6d1:** the edition's Rosters tab and a roster's page, the competition's side, web only (the API is T4's;
  owner-approved plan 2026-12-23: T6d in two PRs, T6d2 the roster editor on both doors and the team's Competitions &
  Rosters tab). Owner-approved defaults: positions in the sport's latest definition's words (`useSportLabels`, as the
  Players tab: the pinned version is only in the edition's rules read, which the team's door can't reach); reasons in
  words from the response's day and consent rule (the age limits aren't in it, so they aren't named); the roster's
  page is a route. The checklist's Rosters approved step links to the tab. Builder: Override is offered only where the
  API allows it (an overridden entry too: the new override replaces it); a roster whose entrant is withdrawn or
  disqualified, or of a cancelled edition, offers no decision or recheck and says why (`ROSTER_ENTRANT_REMOVED`,
  `EDITION_STATUS_INVALID`); `StatusBadge` gains icons for Locked and Reopened. No migration, codes, events or
  dependencies. Evidence for T6's "Vitest for … overrides": `roster-data.test.ts` (moves per status, closed notes,
  reasons in words, which entries can be overridden, what Lock all locks); `rosters.test.tsx` (the tab and its counts,
  Lock all, the page's entries and labels, approve, return with notes, reopen with a reason, a conflict, recheck, an
  override with a last day and none where refused, history, read-only, archived, a withdrawn entrant, viewer,
  competition manager, the checklist's link); screenshots `edition-rosters`, `roster-page`, `roster-override-dialog`.
- **T6d2a:** the shared roster view and the roster editor on the competition's side, web only (the API is T4's;
  owner-approved plan 2026-12-23: T6d2 in two PRs, T6d2b the team's Competitions & Rosters tab and the team's roster
  page). Owner-approved defaults: Add players picks one player at a time and stays open for the next; the competition
  door gets the editor too (the competition manager role holds its actions). Builder: the roster page's body is
  `RosterView`, given a door (`RosterDoor`, the competition's here) and the facts the door reads (edition status,
  sport, closed note); only a number or position that differs from the membership's is sent; Submit is disabled below
  `roster.min` with how many entries are missing; a refused submit (`ROSTER_INELIGIBLE_ENTRIES`) lists the players
  with their reasons in words and checks the roster again, since a refused submit saves no evaluation (else the table
  would show older results than the refusal). Adding can't leave a number or position out (null is the membership's,
  D10), so Add says an empty field keeps the membership's and Number and position clears it. No migration, codes, events or dependencies. Evidence for
  T6's "Vitest for … the roster editor": `roster-editor-data.test.ts` (when entries change, what a submit still needs,
  what submitting does, refusals in words) and `roster-editor.test.tsx` (add with and without changed defaults, a taken
  number, a player on another roster, a full roster, number and position, remove with a reason, submit with `If-Match`
  and approved at once, a refused submit's list, a conflict, read-only once submitted, a read-only tenant, viewer,
  competition manager); screenshots `roster-page` (now with the editor) and `roster-add-players-dialog`. No screenshot
  of a refused submit: the demo's roster stays below its minimum of 11, so Submit is disabled there.
- **T6d2b:** the team's Competitions & Rosters tab and the team's roster page, web only (the API is T4's team door,
  D21). Owner-approved defaults (2026-12-23): Register creates the draft and submits it, with an optional note; a
  refused submit keeps the draft, submittable from its row; a row offers Withdraw with a confirm step. Builder: the
  editor's hooks take the door (`RosterDoor` is the competition's or the team's) and call that door's routes; a team
  door's change refreshes the team's entries. The team's door builds and submits only: approve, return, lock, reopen
  and override stay on the competition's side even for someone who holds them there. The edition on the team's roster
  page comes from the team's entries (the roster's registration), the sport from the team. The menu's moves follow
  the domain (`Registration.Withdraw`: draft, submitted, waitlisted or approved, the edition not cancelled; submit
  only a draft while registration is open, and only for an active or inactive team, as the API checks again). Pre-review:
  Submit follows Register's team check; the roster page asks `registration.read` too; a refused Register's draft is
  tested on its row. No migration, codes, events or dependencies. Evidence for T6 box 2's team
  manager half: `competitions.test.tsx` (lists, Register with a note and `If-Match`, a refused submit keeping the
  draft, Submit and Withdraw, a conflict, a disbanded team, a read-only tenant, a reader, the tab hidden without
  `registration.read`), `team-roster.test.tsx` (the team's routes for add, submit and recheck, no decisions or
  override, not found, forbidden) and `competitions-data.test.ts`; screenshots `team-competitions`,
  `team-register-dialog`, `team-roster`. Box 2 stays open for T6e's My competitions.
- **T6e1:** roles for one competition in Members & roles, and My competitions, web only (the API is T1b's competition
  scope). Owner-approved plan 2026-12-23: T6e in three PRs (T6e1 roles and My competitions; T6e2 the edition's Rules
  tab with Amend, and Edit edition; T6e3 the Structure tab and the ESLint rule over sport codes in JSX text). Builder:
  the team roles field became one field per kind of record (`ScopedRolesField`, TEAM or COMPETITION), so the roles
  dialog and the invitation carry role, scope type and record; a competition is found by name only (the
  competitions' search reads the name), an archived one is listed but can't be chosen (`CompetitionScopeChain` knows
  no archived competition). My competitions reads `me`'s assignments, since a competition-only manager can't read
  the competitions' list (403). The Overview and the accept page name competition roles too. No migration, codes,
  events or dependencies. Evidence for T6 box 2's competition manager half: `competition-manager.test.tsx` (My
  competitions named by the read and no Competitions directory, the Overview's link, the competition's controls,
  another competition refused); `members.test.tsx` (competition roles listed with links, granted, removed beside a
  team role, an archived competition kept out, Scorer chosen with its description, no read without
  `competition.read`, invited alone with its refusal; `roleChanges` tells a competition role
  from a team role at the same ID); `accept-invitation.test.tsx`; screenshots `roles-dialog-competition-role`,
  `competition-manager-overview`.
- **T6e2:** the edition's Rules tab with Amend, and Edit edition, web only (the API is T2c's and T3's). Owner-approved
  plan 2026-12-23: the Rules tab reads with the template view's pieces, earlier versions newest first; Amend is
  prefilled with the current values and needs a reason; Edit edition reuses the wizard, everything open in draft,
  the rules pointing to Amend and the entry mode fixed once frozen; the tab shows the facts to every reader, its
  button only to holders. Builder: each earlier version says what the next one changed (`rulesChanged`, the template's
  parameters only); an amendment sends every rule that differs from the template, since it replaces the current
  version's changes; Save version N is disabled until a rule changes (the API would answer `EDITION_RULES_UNCHANGED`).
  Edit edition is the wizard given an edition (`editionSteps`, `editionValues`, `toUpdateEdition`): frozen rules are
  sent as the edition has them so they resolve to its hash; a draft's rules are pinned to the versions previewed, and
  Review says when that is a later template or format version. A draft can be frozen by its published structure
  (direct entry), so "frozen" is the rules' version, not the status. No migration, codes, events or dependencies.
  Tests: `rules.test.tsx`, `rules-data.test.ts`, `edit-edition.test.tsx`; screenshots `edition-edit-entry`,
  `edition-amend-rules-dialog`, `edition-rules`.
- **T6e3:** the edition's Structure tab, and the sport-literal rule over JSX text, web only (the API is T5's).
  Owner-approved plan 2026-12-23: a manual order with Move up and Move down; codes caught in JSX text, not English sport
  words. Builder: how the format draws is its `seeding` parameter (the rules' value, else the format's default; none:
  registration order), so the tab offers the confirmation for RANDOM, the order dialog for SEEDED and MANUAL, and
  Override for SEEDED and RANDOM (`STAGE_DRAW_OVERRIDE_NOT_ALLOWED` otherwise); a manual order on a format whose stage
  uses the KNOCKOUT generator holds the bracket's byes (the next power of two of lines, as `KnockoutGenerator`): it starts
  with the entrants on the seed lines (`PlaceSeeds`), so no pair is two byes, which `CheckBracketLines` refuses and the
  dialog checks before sending; publish sends the `drawId` read; a draw is held while the approved entrants are outside the format's
  participants. Words come from the format, the stage and round codes and the entrants. The checklist's stale text no
  longer says the entrants changed (the rules can too). Evidence for T6's third box: `sport-rules.test.js` (JSX text
  cases), `pnpm lint` clean. No migration, codes, events or dependencies. Tests: `structure.test.tsx`,
  `structure-data.test.ts`; screenshots `edition-draw-override-dialog`, `edition-structure`.
- **T7a:** `competition.demo.competitions` (order 50) from `Seed/Demo/Data/demo-competitions.json` in Competitions,
  through the module's own handlers as the system (`competition.create`, `edition.create`, `edition.registration.open`,
  `registration.enter`, `registration.create`, `registration.submit`, `registration.approve`, `roster.entry.add`,
  `edition.registration.close`, `stage.draw.run`, `stage.publish`). A competition is found by its slug (the slug the
  create proposes from the name: Metro Women's League is `metro-women-s-league`; another slug stops the run), its
  edition by its label; each step reads the state it starts from and runs only what is missing, so a run that stopped
  partway resumes and a complete one changes nothing (owner, T7 plan). Metro Football League's edition takes
  registrations (`REGISTRATION`: only that mode reaches `REGISTRATION_CLOSED`), its ten teams entered directly, each
  draft roster holding the team's players on the roster's day, the structure drawn `SEEDED` in the file's order and
  published. The under-17 cup's three applications go through the team's door (Ntinda Swifts approved), dates 13 March
  – 26 June 2027. The Women's League (6 March – 31 July 2027) and ELSSC's festival (17–18 April 2027, `FOOTBALL_CUP@2`,
  `max_age` 15, direct entry; owner: a draft edition only) stay `DRAFT`. Evidence for T7's first box:
  `DemoCompetitionSeederTests` (seed twice; the league, the cup; commands as the system; a run resumed after four
  entries and one after an unpublished draw and unapproved applications; a team withdrawn and a player removed since
  left as they are; an unknown slug; an inactive tenant). A registration of the team in any status, and a roster entry
  in any status, counts as there; `structure` is `DRAFT` (drawn) or `PUBLISHED`. No migration, codes, events or dependencies.
- **T7b:** the slice demo e2e `admin-competitions-demo` on two tenants of its own (Oxpecker Sports Association,
  Waxbill Schools Sports Circle). The setup, through the API: six senior men's teams of six clubs, eleven adult
  players each (numbers 1–9, 11 and 12, so Peter Ochieng's 10 is free), the five other teams' rosters built and
  submitted once Moses has entered them, and a second competition (Metro Women's League). Through the screens: Grace
  creates Metro Football League in the wizard (two cycles; the bench two below the template's default and the
  smallest squad 11, read by their labels; a registration window) and invites Moses as Competition manager — Metro
  Football League from Members & roles; Moses accepts by the emailed link, opens the league from My competitions, opens
  registration (version 1, frozen, its hash), enters five teams; Joan (invited through the API as Team manager of
  Kisaasi Kestrels FC Senior Men) registers from Competitions & Rosters; Moses approves (six entrants); Joan adds her
  eleven players one by one from the Add players dialog, giving Peter Ochieng 10, and submits; Moses approves the six
  rosters, closes registration, amends the bench back with "Board decision, 12 January" (version 2, version 1 kept),
  runs the draw (at random, the seed shown: ten rounds of three pairings) and publishes; Metro Women's League's address
  is "You can't open this page" to him; Waxbill's owner sees "No competitions yet", and Oxpecker's competition and structure
  are `404` to her (`COMPETITION_NOT_FOUND`, `EDITION_NOT_FOUND`). The audit trail keeps the amendment's reason and the
  draw. The test names no sport: the template is the first with a round robin, a bench size and a smallest squad. D26:
  the earlier tasks wrote modules.md, authorization.md, state-machines.md, rulesets.md, formats.md, events-and-jobs.md
  and admin-app.md as built; T7b adds glossary.md's roster entry, the test tenants in pilot-customer.md, the slice
  demo in admin-app.md and the roadmap.

**Slice review (2026-12-24).** All acceptance items are met on main (308ebc2, #197): every test class, test method and
web test file named above exists. CI on #197's head (96c3876) ran 5,077 backend, 1,273 web and 53 e2e tests
(`admin-competitions-demo` among them), none failing or skipped. CI on the merge commit is green (backend, web, e2e,
contracts, infra). (The review's container has no .NET SDK, so nothing was run locally.) The 17 new tables each have
their RLS policy in their migration and an isolation sample; `RlsCoverageTests` and its exception list are unchanged;
no migration was changed after it merged. Competitions references only the Contracts of Platform, Registry, Sports
Configuration, Team Operations and Tenancy. No `IgnoreQueryFilters`, no clock call outside `TimeProvider`, no row
deleted, no skipped test, no sport word in Competitions' code but an example name in a comment. No new dependency (a
YamlDotNet patch update); no ADR changed. D1–D26 are built, with the agreed deviations in PROGRESS.md. The owner's
manual demo is not recorded. Drift, no code changed: `CompetitionsContractsAssembly`'s comment and a line of
rulesets.md describe finished work as still to come, and modules.md expects a consumer of `StageStructurePublished.V1`
in S10, which has none (S10-T1a); Q80 was due before S09 closed and has no answer. Gaps S10 has to close, each with a
decision in its spec: `stage.reopen` can't see fixtures (D15); cancelling an edition publishes no event, and
Competitions' Contracts carry no names or archived state (D3). S10's spec is written
(docs/build/slices/S10-fixtures-schedule.md, Q81–Q89). Run in the builder's session at the owner's request (the
reviewer's role, as the S06, S07 and S08 slice reviews were).
