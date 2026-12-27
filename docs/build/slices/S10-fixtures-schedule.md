# S10 — Fixtures and schedule

> Written by the S09 slice review (2026-12-24) against what S01–S09 actually built. It replaces the outline. The
> decisions below (D1–D26) are reviewer defaults; the owner confirms or changes them in each task's plan. Changes from
> the outline: the first public fixtures are read from Match Operations, as Registry serves its own public reads;
> Insights starts with S12, as modules.md says (Q81). Conflict rules are a tenant policy, not part of the rules
> snapshot (Q83). Postponing and cancelling are built here; the rest of the contest's machine is S11's. A quick match is
> one command in Competitions, then the ordinary fixture commands (Q84). The owner accepted Q81–Q89's defaults
> (2026-12-24, #198). Task sizes are estimated and the likely PR splits named.

**Goal:** a competition manager turns a published structure into fixtures, gives them dates, times and venues, sees the
conflicts, and publishes them. After that a fixture changes only by a reschedule, a postponement or a cancellation, each
with a reason. Fans see the fixtures on the tenant's site.
**Modules touched:** Match Operations (new: contests, schedule versions, generation runs, the fixture policy, public
fixtures), Competitions (Contracts: `ICompetitionDirectory`, `IStructureUsage`, `EditionCancelled`; the `stage.reopen`
guard; the single-contest edition; public competition reads), Registry (Contracts: venue search, a team's home venue,
team names on many days), Host, admin web, public web.
**Depends on:** S09.
**Demo:** Moses Okello opens Metro Football League 2027 (six entrants, a double round robin, published) → **Fixtures** →
**Generate fixtures**: ten rounds, 30 fixtures, all drafts. **Set dates and venues**: rounds 1–10, first day Saturday 6
February 2027, every 7 days, kick-offs 14:00 and 16:30, each at the home team's ground. The list flags one conflict: a
ground has two fixtures at overlapping times. He moves one to another ground, publishes round 1, then the rest. He
reschedules a round 2 fixture to the Sunday ("Ground waterlogged"): it shows version 2, and version 1 stays in its
history. He postpones another. Joan Nansubuga, team manager of Kisaasi Kestrels FC Senior Men, sees her team's fixtures
on the team page. On the association's public site a fan opens 6 February, sees round 1 with times and grounds, opens
Metro Football League's **Fixtures**, and sees the rescheduled fixture marked with its new time. A round still in draft
appears nowhere public. The other tenant's site shows none of it. Policies, slots of a knockout, a removed entrant, a
cancelled edition and the quick match's failures are shown by their tests. The slice demo e2e (T8) plays the story on a
test tenant of its own.

Read first: ADR-0001, ADR-0002, ADR-0003 (contest shapes), ADR-0006, ADR-0007 (schedule and status), ADR-0009, ADR-0010,
ADR-0015; docs/architecture/modules.md (Match Operations; Competitions as built; Insights), rules.md (AR-02–AR-07, AR-11,
AR-14–AR-18, AR-20, AR-21, AR-27–AR-31), authorization.md, data-conventions.md (Time; Serializing changes; Aggregate
versions; Deleting, archiving, history), events-and-jobs.md, docs/domain/state-machines.md (Match Operations; Stage
structure), formats.md (Instantiation), rulesets.md (the snapshot), docs/product/ux/public-app.md, admin-app.md
(Competitions), docs/product/pilot-customer.md. Background only: pack specification 23.

## What S01–S09 give you (use it, don't rebuild it)

- **Competitions (S09):** `ICompetitionStructure.GetAsync(editionId)`: competition ID, variant, dates, `EditionState`,
  frozen rules versions with their `RulesSnapshot`, approved entrants (registration and team), and the structure only
  while `PUBLISHED` (draw ID, output hash, stages, rounds and pairings with row IDs; a side is an entrant, `WINNER_OF` or
  `LOSER_OF` a pairing code, or a bye). It has no names and doesn't say whether the competition is archived (D3).
  `StageStructurePublished.V1`, `EntrantRemoved.V1`, `EditionRulesAmended.V1` have no consumer. Cancelling an edition
  publishes nothing (D3). `stage.reopen` checks no contests (D15).
- **Registry (S07):** `ITeamDirectory.GetSummariesAsync(ids, onDate)` (one day per call, no home venue),
  `IVenueDirectory.GetSummariesAsync(ids)` (time zone, supported variants, status; no search), public reads of teams and
  venues by ID or slug.
- **Tenancy:** `ITenantAccess` (time zone), the public site's access check behind `.RequirePublicTenant()`.
- **Sports Configuration:** `ISportDefinitions` (names and terminology), `IRulesSnapshots`; the snapshot's
  `contest.period_seconds`.
- **Patterns:** `.RequireAction(…).ScopedBy(…)`, the two doors (S09 D15), advisory locks (one key per command),
  append-only histories, status moves with `If-Match`, `CacheableJson` with `ETag` for public reads, tenant policies
  (`teamops.team_policies`), entrant candidates (`registration.candidates`), `EnableTenantRls`, `IsolationSamples`,
  `AuthorizationMatrixTests`, DEMO seeders through commands, the edition dashboard with its checklist.
- **Public web (S02):** the tenant shell and a "Coming soon" home page; nothing else.

## Decisions (reviewer defaults; confirm or change in each task's plan)

### The module and its contracts

- **D1 — The module.** `SportsPlatform.Modules.MatchOperations` and `.Contracts`, schema `operations` (ADR-0001),
  `MatchOperationsDbContext`, `MatchOperationsActions`, `MatchOperationsErrors`. It references the Contracts of Platform,
  Competitions, Registry, Sports Configuration and **Tenancy** (the tenant's date and time zone, its own `TenantToday`;
  modules.md's arrow gains Tenancy, as Q64 did for Team Operations, Q88). Team Operations' stays unused until S11. Every
  table is tenant-owned (RLS in its migration, an isolation sample, a table policy); keys inside `operations` are
  composite; competition, edition, stage, round, pairing, registration, team and venue IDs point outside, have no
  foreign key and are checked through Contracts. Error areas `FIXTURE_`, `FIXTURE_POLICY_` and `CONTEST_`.
- **D2 — The contest.** `operations.contests`, one aggregate root for a fixture and, from S11, its live state:
  - where it belongs: `competition_id`, `edition_id`, `variant`, `shape` (`HEAD_TO_HEAD`), `source` (`GENERATED`,
    `MANUAL`), `draw_id`, `stage_id`, `stage_code`, `round_id`, `round_number`, `round_code`, `pairing_id` and
    `pairing_code` (null for an extra contest, D7), `sequence` (its order in the round);
  - publication: `publication` (`DRAFT`, `PUBLISHED`), `published_at`;
  - status: `status` (`NOT_STARTED`, `POSTPONED`, `CANCELLED` in S10; S11 and S12 add the others);
  - the current schedule: `starts_at` (instant), `time_zone` (IANA), `local_date` (the day in that zone, for "by date"
    reads), `planned_end_at` (D9), `venue_id`, `schedule_version` (null while `DRAFT`).

  `operations.contest_participants`: `side` (`HOME`, `AWAY`), `kind` (`ENTRANT`, `WINNER_OF`, `LOSER_OF`),
  `registration_id` and `team_id` for an entrant, `source_pairing_code` for a slot. S13's `SlotResolved` fills slots.
  Codes and IDs of the structure are copied because a draw's rows never change (S09-T5a). No sport word (AR-11).
- **D3 — Contracts added upstream.**
  - Competitions: `ICompetitionDirectory.GetEditionsAsync(editionIds)` → competition ID, name, short name, slug, logo
    asset, variant and whether it is archived; edition label, slug, dates, `EditionState`; `ListArchivedIdsAsync` (the
    tenant's archived competitions, D21); `FindEditionAsync(competitionSlug, editionSlug)` (the seeder, D25).
    `PairingSideView.TeamId` for an entrant side, whatever its registration's status now: `Entrants` lists only approved
    ones. `EditionCancelled.V1` (tenant, competition, edition, `cancelledAt`), published by `edition.cancel`.
    `IStructureUsage` (D15).
  - Registry: `IVenueDirectory.SearchAsync(text, variant, limit)` (venues neither `CLOSED` nor `ARCHIVED`, matched as the
    directory's `q`; those listing the variant first); `VenueSummary.Slug` and
    `TeamSummary.HomeVenueId` (added at the end);
    `ITeamDirectory.GetSummariesOnDatesAsync(teams and days)`, so a season's list names every team as it was on each
    day with one call.
  - No action is checked by these; the caller checks its own.

### From structure to draft fixtures

- **D4 — Generate (`fixture.generate`, audit `REQUIRED`).** `POST …/fixtures/generate` reads the edition's published
  structure and creates one `DRAFT` contest for each pairing that isn't a bye and has no contest yet, whatever that
  contest's status (a cancelled one isn't made again). A pairing that names a removed entrant
  gets its contest too, flagged (D16). Drafts of an earlier draw are deleted first, manual ones included: they were never
  published or referenced (AR-18). The answer counts them, the manual ones apart, and the screen asks before it runs.
  Running it again on the same draw creates nothing. Refused: no published structure
  (`409 FIXTURE_STRUCTURE_NOT_PUBLISHED`), a cancelled edition (`409 FIXTURE_EDITION_STATUS_INVALID`), an archived
  competition (`409 FIXTURE_COMPETITION_ARCHIVED`; every change below refuses these last two too).
- **D5 — Generation runs.** `operations.fixture_generation_runs` (append-only): edition, draw ID and its output hash,
  current rules version, contests created and drafts removed, `output_hash` (`sha256:` over the canonical JSON of the
  contests the structure gives, in order: stage, round, pairing code and sides), actor, instant. The mapping is a pure
  function, so a structure always gives the same hash; tests map the same structure again and compare. A request
  that creates and removes nothing stores no run.
- **D6 — Byes.** A bye makes no contest. The admin list shows it in its round, read from the structure.
- **D7 — A fixture by hand (`fixture.create`, audit `REQUIRED`).** `POST …/fixtures` creates a `DRAFT` with `source:
  MANUAL`, in two forms: `{ pairingId }`, a replacement for a pairing whose contests are all `CANCELLED` (else `409
  FIXTURE_PAIRING_IN_USE`); or `{ roundId, homeRegistrationId, awayRegistrationId }`, an extra contest between two
  different approved entrants in a round of a `LEAGUE` stage (`422 FIXTURE_STAGE_INVALID` for another stage, whose
  contests are the bracket's). An extra contest is labelled as one, since it counts in the table like any other (Q85).
  A manual draft can be deleted (`fixture.discard`, `DELETE …/fixtures/{contestId}`, audit `REQUIRED`; `409
  FIXTURE_PUBLICATION_INVALID` once published). A generated draft can't: generating would only bring it back.

### Dates, venues and conflicts

- **D8 — Draft schedules (`fixture.schedule`, audit `REQUIRED`).** While `DRAFT`, a schedule is edited in place and keeps
  no versions (ADR-0007: versions start at publication).
  - **One fixture:** `PUT …/fixtures/{contestId}/schedule` with `{ date, time, venueId }`, `If-Match`; all may be null.
    `date` and `time` go together and are local to the venue's time zone, or the tenant's without a venue. The server
    works out the instant and stores the zone. A local time that doesn't exist that day (a clock change) is `422
    FIXTURE_TIME_INVALID`; one that happens twice takes the earlier instant. An unknown venue is `422
    FIXTURE_VENUE_NOT_FOUND`; a `CLOSED` or `ARCHIVED` one `409 FIXTURE_VENUE_UNAVAILABLE`.
  - **Many by round:** `POST …/fixtures/schedule` with `{ stageId, fromRound, toRound, firstDate, intervalDays (1–60),
    kickOffs (1–12 times, ascending), venue: HOME | KEEP | { venueId }, overwrite }` (`venue` as built: the
    S10-T2a2 note). Round `fromRound + n` is played on `firstDate + n × intervalDays`. `HOME` is the home team's home venue; a slot, or a team whose home venue is
    missing, `CLOSED` or `ARCHIVED`, gets none, and the answer lists those fixtures. Within a round, fixtures at the
    same venue take the kick-offs in turn, in `sequence` order; past the last kick-off they share it, which shows as a
    conflict. Fixtures without a venue all take the first. Only drafts change, and with `overwrite: false` only those
    without a date; fixtures already dated at a venue that day keep their kick-offs, which the others then skip. All
    or nothing. The planning is a pure function with its own unit tests.
- **D9 — How long a contest takes.** `planned_end_at` = the start plus every period in the edition's current snapshot
  (`contest.period_seconds`, breaks included), stored whenever the schedule is. A later amendment doesn't move it until
  the fixture is scheduled again. It is for planning only and never public.
- **D10 — Conflicts.** Found on read for drafts, and again under the lock at publish and reschedule. Each has a code, a
  severity and the other contest where there is one:

  | Code | When | Severity |
  |---|---|---|
  | `ENTRANT_OVERLAP` | a team has another contest less than the policy's gap away | the policy's |
  | `VENUE_OVERLAP` | the venue has another contest less than the policy's buffer away | the policy's |
  | `VENUE_UNAVAILABLE` | the venue is `TEMPORARILY_UNAVAILABLE`, or closed or archived since | `WARN` |
  | `VENUE_VARIANT_UNLISTED` | the venue doesn't list the sport | `WARN` |
  | `OUTSIDE_EDITION` | the day is outside the edition's dates | `WARN` |
  | `BEFORE_FEEDER` | a slot's contest starts before the one that fills it ends | `WARN` |

  A fixture is compared with the drafts of its own edition and with every **published** contest of the tenant, across
  editions, by team. `POSTPONED` and `CANCELLED` contests never conflict. Another edition's drafts aren't compared, so
  a competition manager never learns of them. Publishing compares the chosen fixtures with each other and with
  published contests only: a draft left behind never stops it. A person in two teams isn't checked.
- **D11 — The policy (Q83).** `operations.fixture_policies`, one row per tenant, as `teamops.team_policies` (version 0 is
  the defaults until the first change): `entrant_conflict` (`REFUSE`), `entrant_gap_minutes` (0–10,080; 0),
  `venue_conflict` (`WARN`: many grounds have more than one pitch, and a venue is one place here), `venue_buffer_minutes`
  (0–240; 15). `GET`/`PUT /api/admin/v1/fixture-policies` (`fixture_policy.read`, `fixture_policy.update`). `REFUSE` is
  `409 FIXTURE_CONFLICT`. `WARN` is `422 FIXTURE_CONFLICT_REVIEW_REQUIRED` until the request says `conflictsReviewed:
  true`, as the duplicate reviews do. Both list the conflicts.

### Publishing and after

- **D12 — Publish (`fixture.publish`, audit `REQUIRED`).** `POST …/fixtures/publish` with `{ stageId?, roundIds?,
  contestIds?, conflictsReviewed? }`; nothing named is every draft. It needs the edition in `REGISTRATION_OPEN`,
  `REGISTRATION_CLOSED` or `IN_PROGRESS` (`409 FIXTURE_EDITION_STATUS_INVALID`; a direct-entry draft is started first), a
  structure still published with the same draw (`409 FIXTURE_STRUCTURE_CHANGED`), and a date and time on each fixture
  (`422 FIXTURE_NOT_SCHEDULED`, listing them). No venue is allowed and reads "Venue to be confirmed". Slots are allowed.
  A draft naming a removed entrant is left out, and the answer says which. All or nothing for the rest. Each published
  contest gets schedule version 1; `FixturesPublished.V1` carries the edition and the contest IDs. There is no unpublish.
- **D13 — Schedule versions and reschedule (`fixture.reschedule`, `REQUIRED_WITH_REASON`).**
  `operations.contest_schedule_versions` (append-only): `version`, `starts_at`, `time_zone`, `local_date`,
  `planned_end_at`, `venue_id`, `reason` (null for version 1), `public_note`, actor, instant. The contest mirrors the
  current one. `POST …/fixtures/{contestId}/reschedule` with `{ date, time, venueId, reason, publicNote?,
  conflictsReviewed? }` and `If-Match`, for a published contest `NOT_STARTED` or `POSTPONED`, which goes back to
  `NOT_STARTED`. A `NOT_STARTED` one with the same time and venue is `422 FIXTURE_SCHEDULE_UNCHANGED`. "Rescheduled" is
  `version > 1`, never stored. The new time may be in the past (a correction). `ContestRescheduled.V1`: contest, edition,
  version, the old and new start and venue. The reason stays inside the organisation; `publicNote` (≤ 200) is what fans
  read (Q86).
- **D14 — Postpone and cancel.** `contest.postpone` and `contest.cancel` (`POST …/fixtures/{contestId}/postpone` and
  `…/cancel`, `REQUIRED_WITH_REASON`, `If-Match`, optional `publicNote`) on a published contest: `NOT_STARTED →
  POSTPONED`, `NOT_STARTED | POSTPONED → CANCELLED`; anything else is `409 CONTEST_STATUS_INVALID`, a draft `409
  FIXTURE_PUBLICATION_INVALID`. A postponed contest keeps its last schedule in its history; reads show no date for it.
  Every move is a row of `operations.contest_status_changes` (append-only) and publishes `ContestStatusChanged.V1`.
  Nothing is uncancelled: a replacement is D7's.
- **D15 — Reopening the structure (Q82).** state-machines.md allows `stage.reopen` while no contest has started. S10 is
  stricter: it is refused while the edition has a published contest that isn't `CANCELLED` (`409
  STAGE_STRUCTURE_IN_USE`), since a new draw would leave published fixtures that match nothing. Draft fixtures don't stop
  it. Competitions can't call Match Operations (modules.md), so it asks through `IStructureUsage`, declared in its
  Contracts and implemented downstream, as Tenancy's `IQuotaUsage`. **The race** with a publish: reopen takes
  `operations.fixtures:<tenantId>` (the key comes from `IStructureUsage`) on its own transaction **instead of**
  `competition.structure:<tenantId>`, then the edition row `FOR UPDATE`, which already queues it behind draws and
  publishes (S09-T5b1 relies on the same row for `edition.start`). So no command holds two keys.
- **D16 — When Competitions changes.**
  - *An entrant is removed* (Q87): nothing happens by itself. Reads flag the contests that name it, from the edition's
    current entrants; the manager cancels them, and S13 brings walkovers.
  - *An edition is cancelled* (Q89): the consumer `operations.edition_cancelled` takes D17's lock, then cancels its
    published contests as the system, with a fixed reason and an audit entry of `contest.cancel` for each, and deletes
    its drafts. Repeated delivery changes nothing.
  - *Rules are amended:* nothing in S10; S11 reads the version when a contest starts.
- **D17 — Locks.** `operations.fixtures:<tenantId>` for every command that creates, publishes, reschedules, postpones,
  cancels or deletes contests, for the policy's update, and for the `operations.edition_cancelled` consumer. It is
  taken before the structure is read, because conflicts span editions. Reads take none.

### Actions, routes and reads

- **D18 — Actions and roles.** `fixture.read` (audit `NONE`, available while read-only; `scopableBy` `TENANT`,
  `COMPETITION`, `TEAM`) for every role that holds `edition.read`, and `TEAM_MANAGER`. `fixture.generate`, `.create`,
  `.discard`, `.schedule`, `.publish`, `.reschedule`, `contest.postpone`, `contest.cancel` and `fixture.venue_candidates`
  (audit `NONE`) for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER` (`TENANT`, `COMPETITION`).
  `fixture_policy.read` for the roles holding `team_policy.read`; `.update` for `TENANT_OWNER` and `TENANT_ADMIN`; both
  tenant-wide only. No new entitlement.
- **D19 — Routes and admin reads.** Under `/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures`,
  scoped by `COMPETITION`; the handler checks that the IDs belong together (`404` otherwise). No `CONTEST` scope until
  S11, which needs it for scorers.
  - `GET …/fixtures`: filters `stageId`, `roundId`, `publication`, `status`, `teamId`, `from`, `to`, `conflicts=true`;
    cursor and `limit` (1–100, 50) in round order, then time, then sequence. Each has its teams (named as on its day, or
    today without one), venue, schedule, version, conflicts and the removed-entrant and changed-structure flags.
  - `GET …/fixtures/rounds`: per round, its byes and how many are drafts, undated, published, postponed, cancelled and
    in conflict, with its first and last day; the round navigation and the checklist read it.
  - `GET …/fixtures/{contestId}` (`ETag`): with schedule versions and status changes.
  - `GET …/fixtures/venue-candidates?q=`: a manager of one competition holds no tenant-wide `venue.read`.
  - The team's door: `GET /api/admin/v1/teams/{teamId}/fixtures` (scoped by `TEAM`): published contests only, `from`,
    `to`, cursor.

### The quick match

- **D20 — A single-contest edition (Q84).** `POST /api/admin/v1/competitions/{competitionId}/editions/single-contest`
  (`edition.quick_create`, audit `REQUIRED`, `MAX_ACTIVE_EDITIONS`, scoped by `COMPETITION`; the roles of
  `edition.create`): `{ date, homeTeamId, awayTeamId, template: { code }, label? }`. In one transaction, under
  `competition.editions:<tenantId>` only (no other command can see the new edition's rows): a `DIRECT` edition with
  the template's `SINGLE_CONTEST` format and defaults, starting and ending on `date`; both teams entered; the contest
  drawn in the order given and published; the edition started. It reuses S09's domain methods, so the same events,
  histories and refusals apply. The edition and its draw point at each other, so it takes more than one save: every
  refusal is checked before the first, so that a refusal keeps its audit entry (events-and-jobs.md). Without a label
  it is the two short names (or names) and the day, cut to 50 characters.
  - `GET /api/admin/v1/competitions/{competitionId}/team-candidates?q=` (`edition.team_candidates`, audit `NONE`, the
    same roles, scoped by `COMPETITION`): the teams of the competition's sport that aren't archived, with
    `registration.candidates`' fields, the status among them (owner, plan). That one needs an edition, and a manager of one competition holds no `team.read`.
  - **Quick match** on the Competitions list picks a competition, or creates one first through `competition.create` (for
    example "Friendlies"); then the edition; then generates, schedules and publishes its fixture. A failure part-way says
    what exists and opens the edition's Fixtures tab to finish there, as S09 D21's wizard. The edition counts as active
    until S13 can complete it.

### Public site

- **D21 — Public reads (Q81).** `.RequirePublicTenant()`, `PUBLIC` fields only, `CacheableJson` for a minute, as S07 D17.
  - Match Operations: `GET /api/public/v1/fixtures` with either `date` (default the tenant's today), or `editionId` or
    `teamId` with `from`, `to`, cursor and `limit`; and `variant`. Published contests only, by local day, without
    those of archived competitions (left out in the query through `ListArchivedIdsAsync`, so pages and nearest days
    stay right). Each has its competition, edition, stage and round codes, sides (team ID, name on that day, short
    name, slug, badge path; or a slot), start, time zone, venue (ID, name, slug, city), status, `rescheduled` with the
    previous start, and `publicNote`. With `date`, also `previousDate` and `nextDate`, the nearest days that have
    fixtures.
  - Competitions: `GET /api/public/v1/competitions` (not archived, with a public edition) and `…/{idOrSlug}` with its
    public editions. An edition is public once it has left `DRAFT`; one cancelled from `DRAFT` never was.
  - Never public: drafts, reasons, actors, conflicts, planned ends, generation runs, and whether an entrant was removed.
- **D22 — Classification.** `PUBLIC`: a published contest's fields listed in D21. `INTERNAL`: everything else, reasons
  included. No personal data is stored, and the forms say that notes and reasons must not name people (ADR-0015).

### Screens, seeds, tests and docs

- **D23 — Admin screens.** The edition dashboard gets a **Fixtures** tab (`fixture.read`): rounds with their counts, each
  round's fixtures by day, **Generate fixtures**, **Set dates and venues** (the bulk form, then what it changed and
  couldn't), edit a draft, add or delete a manual one, a conflicts filter, **Publish** (a round or everything, with the
  conflicts to review), and for a published one **Reschedule**, **Postpone**, **Cancel** and its history. The checklist
  gains generate, date, and publish. **Reopen** on the Structure tab says why it is refused. The team page gets
  **Fixtures**. Settings gets **Fixture rules** (D11). **Quick match** (D20). Slot words ("Winner of Quarter-final 1") are
  the Structure tab's, moved to a shared web package that the public app uses too.
- **D24 — Public screens.** The home page by day: previous and next day, a date picker, fixtures by competition and round,
  and an empty day that points to the nearest one with fixtures. `/competitions` and `/competitions/{slug}` with an
  edition switcher and one section, **Fixtures**; results, table and teams aren't shown until they exist (AR-30).
  `/teams/{slug}` with the team's header and fixtures. Server-rendered. Times are in the fixture's zone, which is named
  when it isn't the tenant's. Postponed, cancelled and rescheduled are said in words, not by colour alone. Sport names
  come from definitions (AR-29). Live, favourites, contest and venue pages, and search are S12's and S14's.
- **D25 — Seeds.** `operations.demo.fixtures` (order 60), through the commands as the system, from
  `demo-fixtures.json`, which names the edition and venues (exactly one match each, else the run stops).
  Metro Football League 2027 (ten teams): generated (90 fixtures in 18 rounds), every Saturday from 6 February to 5 June
  2027, kick-offs 09:00, 11:30, 14:00 and 16:30 at the home grounds (at most four of the seeded teams share one), Bunga
  Breakers FC's home fixtures at Seeta Hill Sports Field; no `REFUSE` conflict. Rounds 1–9 published, 10–18 left as dated
  drafts; one round 2 fixture rescheduled with a public note and one postponed. Each step runs only when its state is
  missing (S09-T7a). A tenant that isn't `ACTIVE` is skipped.
- **D26 — Tests and docs.** An isolation sample for each of the six tables (`contests`, `contest_participants`,
  `contest_schedule_versions`, `contest_status_changes`, `fixture_generation_runs`, `fixture_policies`); the RLS exception
  list unchanged; `AuthorizationMatrixTests`' team and competition passes over the new routes; public reads tested to
  leave out drafts and internal fields; `SportLiteralTests` and `ModuleDependencyTests` cover the module. Docs:
  modules.md (the arrow; Match Operations, Competitions and Registry as built; Insights' first slice), state-machines.md
  (publication, contest status and the reopen rule as built), authorization.md, formats.md (Instantiation, step 4),
  events-and-jobs.md, data-conventions.md (the lock keys), glossary.md, admin-app.md, public-app.md, pilot-customer.md
  (seeded fixtures, S10's test tenants), roadmap.

## Out of scope

Officials, lineups, readiness, delay, start and every live status, `CONTEST` roles (S11); scoring and realtime (S12);
results, walkovers, standings, filled slots, completing an edition (S13); contest, venue and live pages, favourites
(S14); groups and festival-day scheduling (S15); series (S16); notifications to followers (S21); pitches or courts within
a venue; blackout days, travel and optimised schedules; fixture imports and calendar exports; a date without a time.

## Tasks

### T1 — Module, contests and generation (~2 PRs, about 1,300 lines)
Deliver:
- D1–D6, D17: D3's upstream contracts with their tests; the module, first migration with RLS and table policies,
  actions, errors, catalogue entries; contests and participants; generation and its runs; D19's list, rounds and detail.
- Likely T1a (the upstream contracts, `EditionCancelled.V1`) and T1b (the module, generation, reads).

Acceptance:
- [x] Six entrants in a double round robin give 30 draft contests in ten rounds; mapping the structure again gives the
      run's hash; generating twice creates nothing the second time (tests).
- [x] A five-entrant knockout gives a contest per pairing that isn't a bye, with slots where a winner isn't known (test).
- [x] After a reopen and a new draw, generating replaces the drafts (test).
- [x] Every new table has RLS and an isolation sample; the exception list is unchanged.

### T2 — Dates, venues and conflicts (~2 PRs, about 1,300 lines)
Deliver:
- D7 (the extra contest, discard) and D8–D11: one fixture's schedule, the bulk plan, venue candidates, conflicts, the
  policy.
- Likely T2a (schedules, the bulk plan, candidates) and T2b (conflicts, the policy, manual fixtures).

Acceptance:
- [x] Ten rounds from 6 February 2027 every 7 days are dated on ten Saturdays at the home grounds; fixtures sharing a
      ground take the kick-offs in turn; teams without a ground are listed (tests).
- [x] A local time becomes the right instant in the venue's zone, on the days its clocks change too (unit tests with a
      zone that has clock changes).
- [x] A team twice in overlapping times and a ground booked twice are flagged; another edition's drafts are never
      shown (tests).

### T3 — Publish, reschedule, postpone, cancel (~2 PRs, about 1,400 lines)
Deliver:
- D12–D16: publishing, versions, the status moves, the events, the reopen guard, the `EditionCancelled` consumer; D7's
  replacement for a cancelled fixture.
- Likely T3a (publish, reschedule, events) and T3b (postpone, cancel, replacements, the consumer, the
  reopen guard).

Acceptance:
- [x] A published fixture refuses a direct edit; a reschedule stores version 2 with its reason and keeps version 1
      unchanged (tests, including the row's bytes).
- [x] `REFUSE` conflicts stop a publish and a reschedule; `WARN` ones pass only once reviewed; conflicts are
      found across editions; two publishes at once can't book one team twice (tests).
- [x] An invalid status move is refused; every move has its reason, history row, audit entry and event (tests).
- [x] Reopening is `STAGE_STRUCTURE_IN_USE` with a published fixture and allowed once all are cancelled; a publish and a
      reopen at once can't both succeed (test).
- [x] Cancelling an edition cancels its published fixtures through the outbox, once, also when a publish runs at the
      same time (tests).

### T4 — The quick match's edition (1 PR, about 500 lines)
Deliver:
- D20's `edition.quick_create` and `edition.team_candidates` in Competitions.

Acceptance:
- [x] One request gives a started edition with two entrants and a published single contest, ready to generate; a refusal
      (another sport's team, the quota, a taken label, an inactive competition) leaves nothing behind but its audit entry
      (tests).
- [x] A manager of one competition finds its sport's teams, and gets `403` for another competition (authorization test).

### T5 — Public reads and the team's fixtures (~2 PRs, about 900 lines)
Deliver:
- D21, D22, D19's team door.
- Likely T5a (Competitions' public reads) and T5b (public fixtures, the team's door).

Acceptance:
- [x] A draft fixture, a draft edition, an archived competition and another tenant's fixtures are never in a public
      answer, and no internal field is (tests).
- [x] A fixture appears on its day in its venue's zone; the nearest days are right; a rescheduled one says so (tests).
- [x] A team manager reads their team's published fixtures and gets `403` for another team's (authorization test).

### T6 — Admin screens (~3 PRs, about 2,200 lines)
Deliver:
- D23: the Fixtures tab with generate, dates and conflicts (T6a), publish and what follows (T6b), the team tab, fixture
  rules and quick match (T6c); Vitest; screenshots.

Acceptance:
- [x] Conflicts are read in words and reviewed before publishing; a refusal names them (Vitest).
- [x] A quick match that fails part-way says what exists and leads to where it can be finished (Vitest).
- [x] No sport word in web code; phone, tablet and desktop, light and dark (ESLint rule, screenshots).

### T7 — Public screens (~2 PRs, about 1,100 lines)
Deliver:
- D24: the home page by day (T7a), competition and team pages (T7b); Vitest, Playwright, screenshots.

Acceptance:
- [x] A fan finds a day's fixtures, a competition's and a team's; empty, postponed, cancelled and rescheduled states read
      right (Vitest, Playwright).
- [x] The pages work without client JavaScript, but for the date picker's convenience (Playwright with it off).

### T8 — Demo data and slice close (~2 PRs, about 900 lines)
Deliver:
- D25's seeder; the slice demo e2e (`admin-fixtures-demo`, admin and public) on two test tenants of its own (Cisticola
  Sports Association, `cisticola-association`, and Tinkerbird Schools Sports Circle, `tinkerbird-schools`, added to
  pilot-customer.md), its teams, grounds and draw order chosen so that the bulk plan gives exactly one conflict; docs
  (D26); the slice acceptance with its evidence.

Acceptance:
- [x] `seed --category DEMO` twice gives KMSA's league its fixtures, with no change on the second run (test).
- [x] The slice demo runs in CI (#225's E2E job on 6f887da).

## Carried over from S09 (slice review 2026-12-24)

- `stage.reopen` checks no contests (S09 D13): T3b (D15). S12 adds "none has started".
- "S10/S13 decide forfeits" for an entrant removed after publication (S09 D8): D16 decides S10's part; walkovers are
  S13's.
- `StageStructurePublished.V1` has no consumer and gets none in S10: generating is a person's decision, and reads the
  structure when it runs.
- The Entrants section shows no limit ("6 of 8", S09-T6c2): keeps its trigger, the next change to the edition read.
- Comments and one line that S09 left behind: `CompetitionsContractsAssembly` says the contracts "arrive with the tasks
  that build them" (they have); rulesets.md says start and fixtures "come later" in its S09-T2c paragraph;
  modules.md says `StageStructurePublished.V1` has "no consumer until S10". T1a.

The rest of S09's tech debt keeps its trigger in PROGRESS.md.

## Slice acceptance

- [x] Six entrants in a double round robin → 30 fixtures, the same for the same draw; conflicts flagged (tests, e2e).
      Evidence: `GenerateFixturesTests`, `FixturePlanTests` (the hash), `FixtureConflictTests`; e2e `admin-fixtures-demo`
      (T8b).
- [x] A published fixture can't be edited; a reschedule makes version 2 with its reason and shows on the public site
      (tests, e2e). Evidence: `PublishFixturesTests`, `ScheduleFixtureTests`, `RescheduleFixtureTests`,
      `PublicFixtureTests`; e2e `admin-fixtures-demo` (the history, then the fan's page), `public-fixtures`.
- [x] Only published fixtures are public, with `PUBLIC` fields only, on the tenant's own host (tests, e2e). Evidence:
      `PublicFixtureTests`; e2e `admin-fixtures-demo` (drafts, reasons and the other organisation's site),
      `public-fixtures`.
- [x] A published structure with live fixtures can't be redrawn (test). Evidence: `StructureGuardTests`.
- [x] Every new table is in the isolation harness, the RLS exception list is unchanged, and every new endpoint has
      allowed and denied authorization tests. Evidence: `IsolationSamples` (Contest, ContestParticipant,
      ContestScheduleVersion, ContestStatusChange, FixturePolicy, FixtureGenerationRun), `RlsCoverageTests` unchanged,
      `AuthorizationMatrixTests`.
- [x] No sport code in generic backend or web code; the DEMO seed and the slice demo run in CI (#225's CI on 6f887da).
      Evidence: `SportLiteralTests`, the web ESLint rule over identifiers and JSX text, `DemoFixtureSeederTests`, e2e
      `admin-fixtures-demo`.
- [x] Docs updated (D26); the S09 carry-overs above are done or moved, and PROGRESS.md says where. The reopen guard is
      done (T3b2), as are the stale descriptions (T1a); "none has started" is S12's, walkovers are S13's, and the Entrants
      limit keeps its trigger in PROGRESS.md.

## Implementation notes

(The builder adds notes here as tasks merge.)

- **S10-T1a:** D3's upstream contracts, with no endpoint, table or migration. `ICompetitionDirectory` answers an edition
  with its competition (`EditionSummary`, `CompetitionSummary`); `GetSummariesOnDatesAsync` takes `TeamOnDate` pairs and
  answers by pair; `IVenueDirectory.SearchAsync` answers `hasMore` as the teams' search does. The Venues directory's match
  moved to `VenueSearch`, shared by both. `EditionCancelled.V1` is also published for an edition cancelled from `DRAFT`.
  `IStructureUsage` moves to T3b with the reopen guard, its only caller, and its implementation (owner, plan
  2026-12-24). The three stale descriptions carried over from S09 are corrected.
- **S10-T1b1:** the module, its first migration and `POST …/fixtures/generate`. `contests` also has `stage_position`, so
  an edition's fixtures sort across its stages without reading the structure. The schedule columns of D2 exist and stay
  empty until T2a. `contest_schedule_versions` comes with T3a, `contest_status_changes` with T3b and `fixture_policies`
  with T2b, the tasks that first write them. `CanonicalJson` moved to Sports Configuration's Contracts, so the generation
  run and the draw hash the same way. The answer counts the manual drafts it deleted apart. A structure reopened and
  redrawn while a generate runs leaves drafts of the old draw: the next generate deletes them (owner, plan 2026-12-24). Until T3b2: a reopen now waits for it.
- **S10-T1b2:** `fixture.read` and D19's list, rounds and detail, without what later tasks bring: dates, venues, the
  `from`/`to` filters, the undated count and the rounds' days (T2a), conflicts (T2b), schedule versions (T3a), status
  changes (T3b) and the team's door (T5c). `structureChanged` is also true while the structure is reopened: nothing is published to
  match. The rounds list an earlier draw's rounds, flagged, while they still have fixtures. A round's fixtures count once
  each: draft, published, postponed or cancelled.
- **S10-T2a1:** one draft's schedule, venue candidates and the reads' dates (D8, D9, D19). `time` is `HH:mm`. A venue may be
  set without a date. A draft of a reopened structure can still be scheduled, but the next generate after a redraw deletes it.
  The planned end counts every period in the rules, so a cup fixture's includes extra time (owner, plan 2026-12-25). A
  round's first and last day leave out postponed and cancelled fixtures. The bulk plan is T2a2.
- **S10-T2a2:** the bulk plan (D8). One venue for all is sent as `venue: "VENUE"` with `venueId` beside it, not as an object
  inside `venue`, so the generated clients get one plain type. It skips the kick-offs of this edition's fixtures only;
  another edition's show as conflicts (T2b). It needs a published structure (`409 FIXTURE_STRUCTURE_NOT_PUBLISHED`) and
  changes that draw's drafts only. A stage or round the structure doesn't have is `422 FIXTURE_ROUND_NOT_FOUND`. A
  postponed or cancelled fixture holds no kick-off. `KEEP` keeps a venue that has closed since, which D10 flags. The answer is `{ scheduled, alreadyDated, withoutHomeVenue }`.
- **S10-T2b1:** the policy and extra fixtures (D7, D11). The body is `{ roundId, homeRegistrationId, awayRegistrationId }`;
  `{ pairingId }`, a replacement for a cancelled fixture, comes with T3b1. One entrant twice or a registration that isn't
  approved is `422 FIXTURE_ENTRANT_INVALID`; deleting a generated draft is `409 FIXTURE_NOT_MANUAL`. An extra fixture comes last
  in its round, after the byes' places. Deleting takes `If-Match`. A draft of a reopened structure can still be deleted.
  Conflicts are T2b2 (owner, plan 2026-12-25).
- **S10-T2b2:** conflicts on the reads (D10, D19). They only flag: nothing is refused until T3a. Only drafts list them. Each
  names the other fixture (competition, edition, sides, schedule) where there is one, also a published fixture of a
  competition the reader doesn't manage. Exactly the gap apart is enough. A venue that lists no sport at all doesn't list this
  one. A venue is judged without a date too. `BEFORE_FEEDER` is on the fixture with the slot, not on the one that fills it.
  `conflicts` takes only `true`; the rounds count the drafts with a conflict (owner, plan 2026-12-25).
- **S10-T3a1:** publishing (D12) with schedule version 1 (D13). Send `contestIds`, or `stageId` and/or `roundIds`, not both. A
  published fixture in `contestIds` is `409 FIXTURE_PUBLICATION_INVALID`; a stage or round without drafts publishes none. The
  answer is `{ published, withRemovedEntrant }`. Conflicts count the drafts being published and published fixtures, so a draft
  left behind stops nothing. The refusals list what they found: `conflicts` by fixture, or the undated `fixtures`. The planned end stays the draft's.
  `BEFORE_FEEDER` is now also on a draft that ends after a published fixture whose slot it fills starts, because a
  published fixture isn't checked again. The detail read lists `scheduleVersions`. Until T3b2, a structure can be reopened and an
  edition cancelled with its fixtures still published (owner, plan 2026-12-25).
- **S10-T3a2:** rescheduling (D13), for a `NOT_STARTED` fixture until T3b1 adds postponed ones; any other status is `409
  CONTEST_STATUS_INVALID`. The body is the whole new schedule: without `venueId` the venue is to be confirmed. The planned
  end follows the edition's current rules. Conflicts are those a publish finds, with published fixtures only. A draft is `409
  FIXTURE_PUBLICATION_INVALID`. The fixture can keep its own venue when that has closed or been archived since: that is D10's
  `VENUE_UNAVAILABLE` warning; another closed venue is refused (D8). Until T3b2 it worked while the structure was reopened. A missing reason is `400
  VALIDATION_INVALID_REQUEST` with `VALIDATION_REASON_REQUIRED` on the field, as elsewhere when there are other fields.
- **S10-T3b1:** postponing, cancelling (D14) and replacements (D7). A postponed contest's row has no date but keeps its venue;
  its versions keep the last schedule, so one cancelled from there has no date either. Rescheduling it adds a version and a
  status change with the same reason and note, may repeat the last time, and sends `ContestStatusChanged.V1` and
  `ContestRescheduled.V1`, whose old start is the last version's. The detail read lists `statusChanges`; the rounds' `undated`
  counts drafts only, as postponed fixtures have their own count. `{ pairingId }` is sent alone: `409
  FIXTURE_PAIRING_IN_USE` also when the pairing has no fixture yet (generating makes it), `422 FIXTURE_ROUND_NOT_FOUND` for one
  that isn't of the published structure or is a bye.
- **S10-T3b2:** the reopen guard (D15) and the cancelled edition's fixtures (D16). `IStructureUsage` answers the lock key and
  whether a published contest that isn't cancelled stands; a cancelled edition or an unpublished structure is refused for that
  first. The consumer also clears an archived competition's edition, writes "The edition was cancelled." without a public
  note, and reads what is left to do, so a second delivery changes nothing. Editions cancelled before it are cleared too: the
  migration `ResendEditionCancelled` puts their processed `EditionCancelled.V1` back in the outbox. Stop an API older than T3b2 before migrating: it would mark
  them processed again without a consumer.
- **S10-T4a:** `edition.quick_create` (D20). Teams are checked as a direct entry's (active or inactive), and `homeTeamId` and
  `awayTeamId` differ (`400`). Every template refusal is on `template.code`. A past day is allowed. The automatic label cuts the
  names to fit 50 characters, never the day, with the names the teams had that day; the same teams twice on one day, or
  other teams whose names give the same label, are `EDITION_LABEL_TAKEN` unless a label is sent (owner, plan). The audit entry names the teams and the draw.
- **S10-T4b:** `edition.team_candidates` (D20). It lists every team that isn't archived, with its status, as
  `registration.candidates` does, instead of active teams only (owner, plan); suspended and disbanded ones are refused by the
  create.
- **S10-T5a:** Competitions' public reads (D21); T5 is three PRs, with public fixtures in T5b and
  the team's door in T5c. The list gives no editions; one competition gives its public
  ones, each with ID, label, slug, dates and status. An inactive competition stays public. One whose only editions are drafts,
  or were cancelled as drafts, is `COMPETITION_NOT_FOUND` like an archived one (owner, plan 2026-12-26).
- **S10-T5b (owner, plan 2026-12-26):** public fixtures. A postponed fixture, and one cancelled while postponed, stays on
  the last day it had, without a start and with the one it had as the previous start. `rescheduled` is more than one
  schedule version; the previous start is the latest earlier one that differs, if any. `publicNote` is the latest change's, so
  a change without a note clears it. An archived team or venue keeps its name without a slug, and an archived team's list is
  empty. Builder: each fixture also gives its day (`localDate`), so a list by edition or team can be grouped by day, and its
  competition's `variant`; `editionId` and `teamId` can be combined.
- **S10-T5c (owner, plan 2026-12-26):** the team's door gives what fans see and the planned end, without the internal
  reasons, and keeps archived competitions' fixtures. A team the tenant doesn't have is `FIXTURE_TEAM_NOT_FOUND`. Builder: teams
  and venues read as in the other admin fixture reads: without slug or badge, with a team's code and a venue's status.
- **S10-T6 (owner, plan 2026-12-26):** six PRs instead of three. The checklist's order is draw, generate, set dates, start,
  publish. T6a1 (builder): the tab opens on the first round with a draft; the round or the conflicts filter is in the address.
  T6a2 (builder): the bulk form's answer gives the fixtures without a venue by ID only, so the screen reads the drafts to name
  them. **Add a fixture** is offered in league stages only, which it learns from the structure.
  T6b1 (builder): Publish starts on the round shown, not on every draft, as there is no unpublish; it waits for undated drafts
  instead of sending what would be refused.
  T6b2: the admin fixture reads gain `pairingId` (never the public ones), which a replacement is asked by (owner, plan). Builder:
  **Add a replacement** shows only on the last cancelled fixture of a pairing that has no other.
  T6c1 (builder): the team's tab opens on today's fixtures and later, with a button for all, as the owner chose for the public
  team page (T7). The rules' gaps are in minutes, as the API's.
  T6c2 (builder): a new competition is created before its teams are asked for, as the team search is by competition; closing
  the dialog then leaves it without an edition. After a step fails on the way, the dialog goes on from that step.
- **S10-T7 (owner, plan 2026-12-27):** three PRs instead of two, as the public API lacks the sport names and the organisation's
  time zone; the owner's choices are in PROGRESS.md. T7a1 also serves images on the site's own address and keeps the site's
  header on its not-found page. T7a2 (builder): the header's links come with `/competitions` in T7b; an edition is named beside
  its competition; an empty day's page isn't indexed; a failed fixtures read is a 500 with the error
  page, not an empty day; as for a failed site lookup, that page is drawn in the browser, so it is blank without JavaScript.
  T7b (builder): the edition switcher is a form with a list, not links, as quick matches can give a competition dozens of
  editions; an unknown edition in the address isn't found. Of several editions running today, the
  one that started last opens. The team category words moved to the shared web package.
- **S10-T8 (owner, plan 2026-12-27):** T8a (builder): Bunga Breakers' home fixtures move to Seeta Hill once the rounds are dated,
  each by its own command, as the bulk plan knows only home venues. A complete run leaves what a user
  changed after it. The demo seeders' shared helpers are `DemoSeed`; Registry keeps its own refusal message, which lists duplicates.
  T8b (builder): the demo's six teams have three grounds. Kisaasi Kestrels, Kansanga Harriers and Kireka Kingfishers share
  one, and are all at home only in round 1, whose two start times then give the one conflict. The draw is `SEEDED`, so the
  rounds are always the same, and the edition starts on a Saturday two to three weeks after the day the test runs. The
  scene up to the started edition goes through the API, as S09's demo shows it. D26's documents were updated with each
  task; T8b adds "conflict" to the glossary.

**Slice review (2026-12-27).** All acceptance items are met on main (eca39b5, #225), in 27 PRs (#199–#225): every test
class, test method and web test file named above and in PROGRESS.md's S10 rows exists. CI on #225's head (860d5d4) ran
5,379 backend, 1,328 admin web (and the other web packages') and 64 e2e tests (`admin-fixtures-demo` among them), none
failing or skipped. On the merge commit, infra, contracts and web are green; backend and e2e were still
running when this was written. Nothing was run again for this review. The six
new tables each have their RLS policy in their migration and an isolation sample; the RLS exception list is unchanged;
the three histories are append-only; no migration was changed after it merged. Match Operations references only the
Contracts of Platform, Competitions, Registry, Sports Configuration and Tenancy. No `IgnoreQueryFilters`, no clock call
outside `TimeProvider`, no skipped test, no sport word in the module's code; only drafts are deleted (AR-18). No new
dependency; no ADR and no reference file changed. D1–D26 are built, with the agreed deviations above and in PROGRESS.md.
The owner's manual demo is not recorded. Found, for S11: `operations.edition_cancelled` cancels every published contest,
which will throw once one can have started, so it changes together with `contest.start` (S11 D15). The carry-over "S12 adds 'none has
started'" to the reopen guard needs nothing: a contest that has started can't be cancelled, so the guard as built
already refuses. Two questions the build raised are still the owner's: which of several editions running today opens first
(built: the one that started last), and a limit on the conflicts a refused publish lists. S11's spec is written
(docs/build/slices/S11-match-day.md, Q90–Q100). Run in the builder's session at the owner's request (the reviewer's
role, as the S06–S09 slice reviews were).
