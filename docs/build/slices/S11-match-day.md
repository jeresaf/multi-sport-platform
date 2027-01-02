# S11 — Match day

> Written by the S10 slice review (2026-12-27) against what S01–S10 actually built. It replaces the outline. The
> decisions below (D1–D26) are reviewer defaults; the owner confirms or changes them in each task's plan. Changes from
> the outline: a team short of players may start once that is confirmed (Q97); a contest's scope chain gives its
> competition, not its teams (Q99); "participants confirmed" is always checked and can't be overridden (Q93); team staff
> join the lineup, since the engine lets cards be shown to them; late changes come before the lock, not after it (Q90);
> an edition is started by hand, never by its first contest (Q101). Task sizes are estimated and the likely PR splits
> named: S10 took 27 PRs where its spec named about 15, so the splits here are finer.
> The owner accepted the defaults of Q79 and Q90–Q101 (2026-12-27, #226).

**Goal:** everything needed before kick-off, then the contest's own state. Officials are assigned, both teams' lineups
are in, the readiness checks pass or are overridden with a reason, and the match is started, interrupted, abandoned or
ended, each move kept with who, when and why.
**Modules touched:** Match Operations (officials, lineups, readiness, the status machine, contest reads), Registry
(Contracts: officials), Competitions (Contracts: eligibility on a day, locking rosters), Team Operations (Contracts
read: staff and players), Identity (roles only), Host, admin web, public web.
**Depends on:** S10.
**Demo:** Moses Okello opens Metro Football League → **Matches** → today's fixture → its contest page. Readiness says
what is missing: two lineups and a referee. He assigns Richard Ekwaro as referee; assigning him to another match at the
same time is refused. Joan Nansubuga, team manager of Kisaasi Kestrels FC Senior Men, opens the fixture from her team
page, picks eleven starters and a bench from the approved roster, is told that a goalkeeper is missing, adds one, names
a captain and submits. Moses enters the other team's lineup from a paper sheet. A player is hurt in the warm-up: a late
change with its reason. Ruth Atim, whose only role is scorer of this match, sees it under **My matches**, finds
everything ready and starts it: the lineups are locked. She interrupts it ("Lightning"), resumes it and ends it. The
fan's page says
**Live**, then **Ended**, without a score. The contest page's history shows every move with its reason. Another match,
without a referee, can't start until Moses overrides that check with a reason. The slice demo e2e (T7) plays the story
on a test tenant of its own.

Read first: ADR-0001, ADR-0002, ADR-0003, ADR-0005 (scopes), ADR-0006, ADR-0007 (contest status), ADR-0008, ADR-0009,
ADR-0015; docs/domain/state-machines.md (Match Operations; Match-day flow; Tenant, `READ_ONLY`), rulesets.md (the
snapshot's `lineup` and `operations`), docs/architecture/modules.md (Match Operations, Registry's official profiles,
Competitions as built), authorization.md (Roles and scopes; the scope in requests), rules.md (AR-02–AR-07, AR-11,
AR-14–AR-21, AR-27–AR-31), sport-engine.md (§1 coverage, §4), data-conventions.md, events-and-jobs.md,
docs/product/ux/admin-app.md (Match day), public-app.md, docs/product/pilot-customer.md. Background only: pack
specifications 24 and 25.

## What S01–S10 give you (use it, don't rebuild it)

- **Match Operations (S10):** `Contest` (aggregate, `xmin` version) with its participants, schedule versions and
  `contest_status_changes` (append-only; `reason` is required today, D13); `contest.postpone` and `contest.cancel`;
  `ContestStatusChanged.V1` (no consumer); the lock `operations.fixtures:<tenantId>`; `FixtureReader`,
  `PublishedFixtureReader`, `FixtureEditions.FindForChangeAsync`; the consumer `operations.edition_cancelled`, whose
  `Cancel` throws for a contest that has started (D15).
- **Competitions (S09):** `IRosters.GetRosterAsync(editionId, teamId, onDate)`: the roster's status and its entries
  active on the day, with shirt number, position and **stored** eligibility (D3). `ICompetitionStructure`: the rules
  versions with `EffectiveFrom` and the approved entrants. Rosters lock by hand only.
- **Registry (S06):** official profiles with 1–10 capabilities (variant, official role, grade, licence number, last day
  of the licence); no Contracts read of them (D3). `IPeopleDirectory` summaries, eligibility facts and search.
- **Team Operations (S08):** `ITeamMembers.GetStaffAsync` and `GetPlayersAsync` for a team on a day.
- **Sports Configuration (S05):** the definition's `official_roles` (with `max`), `positions`, `lineup`
  (`special_roles`, `minimum_players_to_continue`); the snapshot's `lineup`, `operations.readiness`,
  `officials_minimum`, `starting_soon_minutes`, `contest.coverage_default`; the engines' `ContestLineup` (starters,
  bench, staff) and their own `ContestStatus`.
- **Authorization:** `AssignmentScope.Contest`; `SCORER` can be held at `CONTEST`, but no module provides contests, so
  assigning there is `422 AUTH_SCOPE_NOT_FOUND`. `.ScopedBy(…)`, capabilities for a resource, `grantedToEveryMember`,
  `availableWhenReadOnly`. The entitlement `LIVE_SCORING` ("Start contests and record play-by-play") names no action
  yet.
- **Web:** My teams and My competitions, the Fixtures tab and its dialogs, the roster screens, the roles dialog, the
  public fixture lists.

## Decisions (reviewer defaults; confirm or change in each task's plan)

### Contests as a resource

- **D1 — The `CONTEST` scope (Q99).** `ContestScopeChain` in Match Operations. Above a contest is its competition. Its
  teams are **not**: a team manager would otherwise hold, at the contest, every action scopable by `TEAM`, the
  opponent's lineup among them. Teams use their own door, as for rosters (Q77). A role can be assigned at a published
  contest that isn't `CANCELLED`, `ABANDONED`, `ENDED` or `CLOSED`, in a competition that isn't archived. Its name is
  the two sides' names and its day ("Kisaasi Kestrels v Nakawa Nomads, 6 February 2027"; slots in the words the admin
  app uses).
- **D2 — Routes and reads.** `/api/admin/v1/contests/{contestId}/…`, `.ScopedBy(AssignmentScope.Contest, "contestId")`,
  so tenant, competition and contest roles all pass through one door. S10's routes under the edition stay for the
  schedule, `postpone` and `cancel`. The Host's startup check that `{teamId}` routes are scoped gains `{contestId}` for
  actions scopable by `CONTEST`.
  - `GET /contests/{contestId}` (`contest.read`, `ETag`): competition, edition, stage and round, sides, schedule, venue,
    status, started and ended times, `startingSoon`, `late`, rules version, readiness (D10), both lineups' states,
    officials, status and schedule history. A draft contest is `404 CONTEST_NOT_FOUND` here.
  - `GET /contests` (tenant-wide) and `GET /competitions/{competitionId}/contests` (that competition): the match board.
    Published contests only; `from` and `to` (default the tenant's today), `status`, `venueId`, `teamId`, cursor; each
    with its readiness in short (which checks fail). Readiness is computed for the page in a fixed number of queries.
  - `startingSoon` is `NOT_STARTED` with the start within the tenant's `starting_soon_minutes`; `late` is `NOT_STARTED`
    more than 15 minutes past the start. Both are derived, never stored (ADR-0007).
- **D3 — Contracts added upstream.**
  - *Registry:* `PersonRoleProfiles` gains the open official profile's capabilities for the variant (role, grade, last
    day of the licence, profile status; never the licence number); `PeopleSearchFilter.Officials(variant, role)`.
  - *Competitions:* `IRosters.CheckEligibilityAsync(editionId, teamId, personIds, onDate)`: judges the entries as
    `roster.eligibility.recheck` does, overrides included, but stores nothing. It closes the gap Q78 left open: a
    consent withdrawn after the roster's approval is seen when the lineup is submitted.
    `IRosterLocks.LockForContestAsync` (D16).

### Officials

- **D4 — Assignments.** `operations.contest_officials` (tenant-owned): `contest_id`, `person_id`, `role` (a code of the
  definition the rules pin), `status` (`ASSIGNED`, `REMOVED`), who and when, `removal_reason`, and what the assignment
  was judged on: `grade` and `licence_valid_until` as they were. That closes S06's debt (review #103 Q1): the record
  says which licence held, without a history table in Registry. ADR-0015 lets other modules copy only display names of a
  person; these two `INTERNAL` facts go beyond that, as evidence of a decision, so the owner agrees to it with Q92. The
  licence number is never copied. One open assignment per person and contest; at most the definition's `max` per role
  (`409 OFFICIAL_ROLE_FULL`). Rows are never deleted.
- **D5 — Rules (Q92).** `POST /contests/{contestId}/officials` (`contest.official.assign`, audit `REQUIRED`) with `{
  personId, role, reviewed? }`; `POST …/officials/{assignmentId}/remove` (`contest.official.remove`,
  `REQUIRED_WITH_REASON`), from a published contest until it is `ENDED`, `ABANDONED` or `CANCELLED` (`409
  CONTEST_STATUS_INVALID`).
  - Refused: a person who isn't `ACTIVE`, or has no `ACTIVE` official profile with that role for the variant (`422
    OFFICIAL_NOT_QUALIFIED`); another assignment whose contest overlaps in time, from start to planned end, unless that
    contest is `POSTPONED`, `CANCELLED`, `ABANDONED`, `ENDED` or `CLOSED` (owner, 2026-12-30: an official is free once
    their earlier contest has ended) (`409 OFFICIAL_CONFLICT`, naming the other contest only by its
    time to a caller who can't read it).
  - Needs `reviewed: true` (`422 OFFICIAL_REVIEW_REQUIRED`, listing them): `LICENCE_EXPIRED` on the contest's day, and
    `TEAM_INVOLVED`, a player or staff member of one of the two teams on that day.
  - Commands take `operations.officials:<tenantId>`, as overlaps span contests. A later reschedule never fails because
    of an official: the contest page and the board flag the overlap or the expired licence, found on read. A postponed
    contest keeps its officials.
  - `GET …/officials/candidates?role=&q=` (`contest.official.candidates`, audit `NONE`): matching people with grade,
    licence state and conflicts, because a manager of one competition holds no tenant-wide `person.read`.

### Lineups

- **D6 — The model.** `operations.contest_lineups`, an aggregate per contest and side: `registration_id`, `team_id`,
  `status` (`DRAFT`, `SUBMITTED`, `APPROVED`, `LOCKED`), `revision`, `rules_version` it was last checked under. Its
  children `contest_lineup_players` (person, roster entry, shirt number, position, `STARTER` or `BENCH`, order, special
  role such as `CAPTAIN`) and `contest_lineup_staff` (person, staff role) hold the current selection.
  `contest_lineup_revisions` (append-only) keeps the whole selection as canonical JSON at each submit and late change,
  with its number, reason and actor; `contest_lineup_status_changes` (append-only) keeps every move. IDs and codes only
  in the JSON. A lineup is created by its first save; a side that is still a slot has none.
- **D7 — Editing and checking.** `PUT …/lineups/{side}` (`lineup.update`, audit `REQUIRED`) replaces the selection while
  `DRAFT`; a draft may be incomplete. The first save has no version to send. Submitting checks it whole, against the
  rules version in force, on the contest's local day, and answers every problem at once (`422 LINEUP_INVALID`, each with
  its code and field):
  - the team's roster is `APPROVED` or `LOCKED` (`LINEUP_ROSTER_NOT_APPROVED`), and each player has an entry active on
    that day;
  - no player is `INELIGIBLE` (D3's check) or anything but `ACTIVE` in Registry (Q79); `CONDITIONAL` is shown, not
    refused;
  - `lineup.starters` starters, at most `lineup.bench_max` on the bench, each person once, the position limits (by code
    or group) among the starters, and each of the definition's `special_roles` held by exactly one starter;
  - staff are the team's active staff on that day, in their role there.
  - **A short team (Q97):** fewer starters, down to the definition's `minimum_players_to_continue`, need
    `shortConfirmed: true`; below that, or when the definition has no minimum, it is refused.
- **D8 — Submit, approve, return, change (Q90).** `lineup.submit` (`REQUIRED`) goes to `SUBMITTED`, or straight to
  `APPROVED` when `lineup.requires_approval` is false (football's templates). `lineup.approve` (`REQUIRED`) checks
  again. `lineup.return` (`REQUIRED_WITH_REASON`) takes `SUBMITTED` or `APPROVED` back to `DRAFT`. `lineup.late_change`
  (`REQUIRED_WITH_REASON`) replaces an `APPROVED` lineup's selection until the start, checked as a submit, and stays
  `APPROVED` with the next revision. Starting the contest moves each `APPROVED` lineup to `LOCKED`. One that is still
  `DRAFT` or `SUBMITTED` (its check was overridden) keeps its status and is never read as the lineup played. After the
  start nothing changes any of them: substitutions are S12's events. Every command here takes `If-Match`, so nobody
  approves or overwrites a selection they haven't seen. `lineup.correct` for a wrong sheet found after the start isn't
  built (S12 decides with the timeline that depends on it). All of these need a published contest that is `NOT_STARTED`
  or `DELAYED`.
- **D9 — Two doors.** The contest's: `/contests/{contestId}/lineups/{home|away}…`, for the competition's side and the
  contest's scorer, who may enter a team's paper sheet. The team's: `/teams/{teamId}/contests/{contestId}/lineup…`
  (`GET`, `PUT`, `submit`), scoped by `TEAM`; a contest the team isn't in is `404 CONTEST_NOT_FOUND`. A team manager
  sees the opponent's lineup only once the contest has started (`null` until then, with a flag that it is in). Each door
  has `…/candidates` (`lineup.candidates`, audit `NONE`, granted with `lineup.update`): the roster's entries with
  eligibility, position and number, and the team's staff.

### Readiness and the status machine

- **D10 — Readiness (Q93).** Computed on read and again at the start, never stored. Checks:
  - always, and never overridden: `PARTICIPANTS_CONFIRMED` (both sides are entrants, neither is a slot nor has been
    removed) and `EDITION_IN_PROGRESS`: a manager starts the edition by hand (`edition.start`). state-machines.md also
    lets the first contest start it; that isn't built (Q101). The board and the contest page say so days ahead;
  - those the snapshot's `operations.readiness` names: `LINEUPS_APPROVED` (both `APPROVED` and still valid under D7, so
    an amended rule, a reschedule or a player since suspended shows), `OFFICIALS_MINIMUM` (per role, counting
    assignments without a conflict) and `VENUE_SET` (a venue that isn't closed or archived).
  Each gives its code, whether it passes, is overridden or fails, and what is missing. No check-in is built: the lineup
  says who came.
- **D11 — Overriding (`contest.readiness.override`, `REQUIRED_WITH_REASON`).** `POST …/readiness/overrides` with `{
  checks: […], reason }`, for checks that fail now (`422 CONTEST_CHECK_NOT_OVERRIDABLE` otherwise).
  `operations.contest_readiness_overrides` is append-only and names the schedule version: a reschedule ends it. So a
  manager can override from elsewhere and the scorer at the ground starts. **Coverage:** `contests.coverage` is set at
  the start: the rules' `coverage_default`, or `BASIC` when it is higher and a side has no approved lineup. S12 reads
  it. It is never raised (sport-engine.md §1).
- **D12 — Start (`contest.start`, audit `REQUIRED`, entitlement `LIVE_SCORING`).** `NOT_STARTED | DELAYED → LIVE`. In
  one transaction, the contest row locked: readiness (`409 CONTEST_NOT_READY`, listing the failing checks), the approved
  lineups to `LOCKED`, `started_at` (the server's time), `rules_version` (the latest whose `effective_from` isn't after
  it, S09 D7) and `coverage`. Refused before the scheduled local day (`409 CONTEST_START_TOO_EARLY`), so tomorrow's
  match isn't started by mistake; later days are fine.
- **D13 — The other moves (state-machines.md, exactly).** Each has its own action and route, `If-Match`, a history row,
  an audit entry and `ContestStatusChanged.V1`; anything else is `409 CONTEST_STATUS_INVALID`:

  | Action | Move | Reason |
  |---|---|---|
  | `contest.delay` | `NOT_STARTED → DELAYED` | yes |
  | `contest.postpone` (S10) | also from `DELAYED` | yes |
  | `contest.cancel` (S10) | also from `DELAYED` | yes |
  | `contest.interrupt` | `LIVE → INTERRUPTED` | yes |
  | `contest.resume` | `INTERRUPTED`, `SUSPENDED → LIVE` | no |
  | `contest.suspend` | `INTERRUPTED → SUSPENDED` | yes |
  | `contest.abandon` | `LIVE`, `INTERRUPTED`, `SUSPENDED → ABANDONED` | yes |
  | `contest.end` | `LIVE → ENDED` | no |
  | `contest.reopen` | `ENDED → LIVE` | yes |

  All but `contest.resume` and `contest.end` need their reason and take S10's optional `publicNote`. The edition and
  competition are read after the row lock: a cancelled edition refuses every move (`409 FIXTURE_EDITION_STATUS_INVALID`;
  D15 finishes its contests), and an archived competition refuses `delay` and `reopen` as S10's commands do, but lets a
  match that has started finish. `contest_status_changes.reason` becomes nullable, with a check that only a start, a
  resume and an end lack one. A delayed contest isn't rescheduled directly: postpone it first. `CLOSED` and what follows
  a result are S13's. S12 adds what the timeline must say before a contest ends. An abandoned contest's outcome and
  replay are S13's; its pairing takes no replacement until then.
- **D14 — Locks.** Lineups, overrides and the moves of D12 and D13 lock the contest's row (`FOR UPDATE`) first and take
  no tenant lock: S12's recording can't queue a whole tenant. S10's commands and the edition-cancelled consumer keep
  `operations.fixtures:<tenantId>` and then lock the same rows, so a start and a cancellation can't both succeed. No
  command holds two advisory keys.
- **D15 — A cancelled edition (Q95).** `operations.edition_cancelled` cancels what hasn't started, as in S10, and moves
  `LIVE`, `INTERRUPTED` and `SUSPENDED` contests to `ABANDONED` as the system, with its fixed reason and an audit entry
  of `contest.abandon`. `ENDED` and `ABANDONED` ones stay. Today it would fail on a started contest and hold back the
  edition's later events, so this ships in the PR that first builds `contest.start`. S10's reopen guard needs nothing
  more: a contest that has started can never be `CANCELLED`, so it already stops `stage.reopen`.
- **D16 — The first-contest roster lock (Q75, Q94).** Match Operations' own consumer `operations.roster_lock` of
  `ContestStatusChanged.V1` (to `LIVE`, from `NOT_STARTED` or `DELAYED`) calls Competitions'
  `IRosterLocks.LockForContestAsync(editionId, teamIds)`: with `lock_policy: FIRST_CONTEST` each `APPROVED` roster
  becomes `LOCKED` as the system, evaluated and published as by hand (`RosterLocked.V1`), audited as `roster.lock`. Any
  other status, a removed entrant, a cancelled edition and an archived competition are skipped, never an error: a
  failing consumer would hold back the contest's later events. Competitions saves on its own, so a second delivery must
  change nothing. Competitions can't consume the event: modules.md lets it depend on nothing downstream, and
  `ModuleDependencyTests` enforces that. This is an approved command in Contracts.
- **D17 — Two enums, one mapping.** Match Operations' `ContestStatus` (Contracts) gets all ten values. The engines' own
  stays in Sports Configuration, which can't depend on Match Operations; one mapping in Match Operations and a test that
  both have the same names. The contract's new values are additive; `ck_contests_status` and
  `ck_contest_status_changes_statuses` change in the migration. For S10's fixture conflicts and round counts, a contest
  that has started still holds its teams and venue; an `ABANDONED` one doesn't.
- **D18 — A read-only tenant (Q96).** `contest.interrupt`, `.resume`, `.suspend`, `.abandon` and `.end` are
  `availableWhenReadOnly`: a match that has started may finish. Nothing else in S11 is; `contest.start` least of all.

### Actions and roles

- **D19 — Who does what (Q91).** Scopable by `TENANT`, `COMPETITION` and `CONTEST` unless said. No new entitlement.

  | Action | Owner, admin, competition manager | `SCORER` | `TEAM_MANAGER` |
  |---|---|---|---|
  | `contest.read`, `lineup.read` | yes | yes | `lineup.read` at the team |
  | `lineup.update`, `.submit`, `.candidates` | yes | yes | at the team |
  | `lineup.late_change` | yes | yes | no |
  | `lineup.approve`, `.return` | yes | no | no |
  | `contest.official.*` | yes | no | no |
  | `contest.readiness.override` | yes | no | no |
  | `contest.start`, `.delay`, `.interrupt`, `.resume`, `.end` | yes | yes | no |
  | `contest.suspend`, `.abandon`, `.reopen` | yes | no | no |
  | `contest.postpone`, `.cancel` (S10) | yes | no | no |

  `contest.read` and `lineup.read` (audit `NONE`, available while read-only) also go to every role holding
  `edition.read`. The `lineup.read`, `.update`, `.submit` and `.candidates` actions are also scopable by `TEAM`.
  **Assigning a scorer (Q98)** stays `role.assign`, the owner's and the administrator's, from Members & roles or the
  contest page.
- **D20 — Classification.** Everything in S11's admin reads is `INTERNAL`: names, numbers, positions, grades, licence
  dates, reasons. Nothing is `PRIVATE`: no birth date, no licence number. Minors are marked as in the rosters. Lineups
  and officials aren't public in S11 (S12 and S14 decide, with ADR-0015's rules for minors). Audit metadata names people
  by ID. Reasons and notes must not name people, as the forms say.
- **D21 — Events.** Only `ContestStatusChanged.V1`, with its new values. Lineups and officials publish nothing until
  something consumes it.

### Screens, public site, seeds, tests

- **D22 — Admin screens.**
  - **Match board** (navigation, tenant-wide `contest.read`; and a **Matches** tab on a competition for a manager of
    one): a day or a week, by status, with venue and competition filters and each match's missing checks in words.
  - **Contest page** (`/t/{slug}/contests/{contestId}`): the sides, status and schedule; **Readiness** with what is
    missing and where to fix it, and **Override**; **Lineups** side by side; **Officials**; the moves the status and the
    caller's capabilities allow, each confirmed, with reason and public note where taken; **History** (status, schedule,
    lineup revisions). It says that scoring isn't available yet (AR-30). The audit explorer is S13's.
  - **Lineup builder**, used by both doors and on a phone: starters, bench, captain and staff from the candidates, live
    counts against the rules, the server's problems beside what they concern.
  - The team's **Fixtures** tab links each fixture to its lineup and says its state. **My matches** (navigation, after
    My competitions): one entry per contest the user holds a role at, as My competitions does. The roles dialog and the
    contest page's **Scorers** panel assign `SCORER` at a contest. The edition's checklist gains officials.
- **D23 — Public site (Q100).** S10's fixture reads and pages show the new statuses in words (Delayed, Live,
  Interrupted, Suspended, Abandoned, Ended) and "Starting soon" (a derived `startingSoon` in the public read, from the
  tenant's setting), never by colour alone and never with a score, which isn't known until S12. The home page stays by
  day. `startedAt` and `endedAt` aren't shown. The existing screens and helpers that switch on a status must handle all
  ten before any contest can start (T2).
- **D24 — Seeds.** KMSA's league starts on 6 February 2027 and its squads have fewer than eleven players, so no demo
  contest can start before that day or have a full lineup. `operations.demo.officials` (order 70) assigns the seeded
  referees and assistants to round 1 fixtures that don't overlap, through the commands, resumable as S10's. No lineup or
  started contest is seeded: that would be fake data (AR-30).
- **D25 — Tests.** An isolation sample for each new table (`contest_officials`, `contest_lineups`,
  `contest_lineup_players`, `contest_lineup_staff`, `contest_lineup_revisions`, `contest_lineup_status_changes`,
  `contest_readiness_overrides`); the RLS exception list unchanged; `AuthorizationMatrixTests` gains a contest pass (a
  scorer of one contest is refused at another, also in the same competition); the whole transition table, allowed and
  refused, from one test source; `SportLiteralTests` and `ModuleDependencyTests` over the new code.
- **D26 — Docs.** state-machines.md (the lineup machine: late changes before the lock, return from `APPROVED`; an
  edition started by hand only; late after 15 minutes; as built),
  authorization.md (the contest's chain without teams; roles), modules.md (as built; the two commands and reads in
  Contracts), rulesets.md (readiness), sport-engine.md (who sets coverage), events-and-jobs.md, data-conventions.md (row
  locks and the officials key), glossary.md (official assignment, override), admin-app.md, public-app.md,
  pilot-customer.md (T7's tenants), roadmap.

## Out of scope

Periods, clock, score, timeline events, the scorer workspace, realtime, scorer leases, a public contest page and public
lineups (S12, S14); results, walkovers, closing, replays, the audit explorer (S13); officials' availability, acceptance,
fees and notifications (S21 or later); check-in and attendance; formations drawn on a pitch; suspensions carried from
earlier matches; correcting a lineup after the start; assigning officials to many fixtures at once.

## Tasks

### T1 — What match day reads upstream (~1 PR, about 600 lines)
Deliver:
- D3: Registry's officials and Competitions' `CheckEligibilityAsync`, with their tests. No screens, no migration.

Acceptance:
- [x] An official is found by variant and role with grade and licence day, never the licence number (tests).
- [x] An eligibility check sees a consent withdrawn and a membership ended since the roster was approved, honours
      overrides, and stores nothing (tests).

### T2 — Contests as a resource (~2 PRs, about 1,200 lines)
Deliver:
- T2a: D17's ten statuses (enum, mapping, constraints), and every place that switches on a status, admin and public
  (D23's words); what they mean for S10's conflicts and counts; the public `startingSoon`.
- T2b: D1's scope chain, D2's contest and board reads without readiness, lineups and officials.

Acceptance:
- [x] The two enums can't drift apart (test); every status has its words on the admin and public screens (Vitest); the
      public read says when a fixture starts soon (test).
- [x] A scorer assigned at one contest reads it and gets `403` at another; an owner can assign and invite there; a
      cancelled contest is `422 AUTH_SCOPE_NOT_FOUND` (tests).
- [x] The board gives a competition manager only their competition's contests, and never a draft (tests).

### T3 — Officials (~2 PRs, about 1,100 lines)
Deliver:
- D4, D5: assignments (T3a), candidates, reviews and flags (T3b).

Acceptance:
- [x] A person without the capability, a full role and an overlap are refused; an expired licence and a tie to a team
      need confirming (tests).
- [x] Two assignments at once can't book one official twice (test).
- [x] The assignment keeps the grade and licence day it was made with when the profile changes later (test).

### T4 — Lineups (~3 PRs, about 1,800 lines)
Deliver:
- T4a: D6, D7: the model, drafts, candidates and the checks, as a pure function with its own unit tests.
- T4b: D8 at the contest's door: submit, approve, return, late change, revisions.
- T4c: D9's team door.

Acceptance:
- [x] The checks follow the snapshot: 11 starters, exactly one goalkeeper, at most the bench's size, one captain; a
      changed rule changes the answer (unit tests with two definitions, so that nothing assumes football).
- [x] An ineligible, unregistered or inactive player is refused; every problem comes in one answer (tests).
- [x] A late change needs a reason and keeps the earlier revision unchanged (test, including the row's bytes).
- [x] A team manager works on their own lineup only and can't see the opponent's before the start (authorization tests).

### T5 — Readiness and the status machine (~4 PRs, about 2,000 lines)
Deliver:
- T5a: D10, D11: readiness in the reads, and overrides.
- T5b: D12, D14, D15: starting, with the edition-cancelled consumer.
- T5c: D13, D18: the other moves.
- T5d: D16: the roster lock.

Acceptance:
- [x] A contest doesn't start until each check passes or is overridden with a reason; a slot, a removed entrant and an
      edition not in progress can't be overridden (tests).
- [x] Starting locks the approved lineups, leaves an unapproved one as it is, and records the rules version and
      coverage; an amendment made after the start changes neither (tests).
- [x] Every pair of statuses is tested: allowed moves write history, audit and event; the rest change nothing (tests).
- [x] A start and a cancellation at once can't both succeed (test).
- [x] Cancelling an edition with a live contest abandons it, once (test).
- [ ] The first start locks both teams' approved rosters, once, and skips any other status, a removed entrant and a
      cancelled edition without failing (tests).
- [x] A cancelled edition's ended contest can't be reopened; an archived competition's live one can be ended (tests).
- [x] On a read-only tenant a live contest can be ended and no contest can be started (tests).

### T6 — Admin screens (~5 PRs, about 3,000 lines)
Deliver:
- D22: the match board and the competition's Matches tab (T6a), the contest page with readiness, moves and history
  (T6b), officials and the checklist's step (T6c), the lineup builder at both doors with the team's Fixtures tab links
  (T6d), My matches and scorers at a contest (T6e); Vitest; screenshots.

Acceptance:
- [ ] What stops a start is read in words, each with where to fix it; a refusal names it (Vitest).
- [ ] A team manager builds and submits a lineup on a phone (Vitest, screenshots).
- [ ] A user whose only role is scorer of one contest finds it and can do only what D19 gives them (Vitest).
- [ ] No sport word in web code; phone, tablet and desktop, light and dark (ESLint rule, screenshots).

### T7 — Demo data and slice close (~2 PRs, about 1,000 lines)
Deliver:
- T7a: D24's seeder.
- T7b: the slice demo e2e (`admin-match-day-demo`, admin and public) on two test tenants of its own (Sandpiper Sports
  Association, `sandpiper-association`, and Honeyguide Schools Sports Circle, `honeyguide-schools`, added to
  pilot-customer.md), with fixtures on the day it runs; docs (D26); the slice acceptance with its evidence.

Acceptance:
- [ ] `seed --category DEMO` twice changes nothing the second time (test).
- [ ] The slice demo runs in CI.

## Carried over from S10 (slice review 2026-12-27)

- Two `ContestStatus` enums (S10-T3b1): T2a (D17).
- Officials' licence history (review #103 Q1, S06): T3a (D4).
- The first-contest roster lock (Q75): T5d (D16).
- "S12 adds 'none has started'" to the reopen guard (S09, S10): nothing to build (D15). Its test joins T5b.
- Q79 (a person's own status): asked again with this spec; the lineup check is T4a's (D7).
- A refused publish lists every conflict without a limit (S10-T3a1): still the owner's to decide; keeps its place in
  PROGRESS.md.

The rest of S10's tech debt keeps its trigger in PROGRESS.md.

## Slice acceptance

- [ ] A contest can't start until readiness passes or is overridden with a reason (tests, e2e).
- [ ] Lineup checks follow the edition's snapshot, not code (tests).
- [ ] Invalid moves are refused; every move has its history, audit entry and event (tests).
- [ ] A scorer assigned to one contest can work there and nowhere else (tests, e2e).
- [ ] Every new table is in the isolation harness, the RLS exception list is unchanged, and every new endpoint has
      allowed and denied authorization tests.
- [ ] No sport code in generic backend or web code; the DEMO seed and the slice demo run in CI.
- [ ] Docs updated (D26); the S10 carry-overs above are done or moved, and PROGRESS.md says where.

## Implementation notes

(Added by each task.)

**S11-T1** (owner's choices on the plan, 2026-12-27)
- `CheckEligibilityAsync` judges on the date it is given (the contest's local day), not the roster's day a recheck uses: a
  player who turns 18 before the match needs no guardian's consent for it. A membership can't be ended ahead of time (S08),
  and one that has ended no longer counts, on its last day either, as in a recheck.
- It answers the result, not its reasons: a missing consent is private to the family. The roster shows them to those who
  may read it.
- The edition's current rules apply, as in a recheck, even when an amendment takes effect after that day.
- It stores nothing, so an override it finds ended by a different result counts again if the facts change back. Only a
  stored evaluation ends one for good.
- A team that withdrew and entered again has a roster per registration (S09). Both `IRosters` reads answer the one whose
  registration holds the place, or the newest when none does; `GetRosterAsync` would have thrown (pre-review).
- A search answers an official's profile status, not the grade or licence: D5's candidates read those with
  `GetRoleProfilesAsync` for the people found.

**S11-T2a** (owner's choices on the plan, 2026-12-28)
- "Starting soon" follows the tenant's setting `starting_soon_minutes` (S02-T4a), as state-machines.md and the Settings
  screen already said, not the edition's rules. D2, D23 and D26 are corrected. The rules' `starting_soon_minutes` is read
  by nothing (PROGRESS.md, "From S11").
- It is true from the window's first instant until the planned start, for a contest that is `NOT_STARTED`. The public
  answer is cached for a minute, so it can appear or go up to a minute late.
- A round counts its abandoned contests on their own (`abandoned`); they keep the round's first and last day. One that is
  delayed, started or over counts as `published`.
- The public site calls a `CLOSED` contest "Ended": the approval of its result is the organisation's step. One that has
  started, abandoned or not, keeps its time without a line through it, and no longer says that it was moved.
- An abandoned contest is left out of every conflict check, the bracket's order too: a final dated before an abandoned
  semi-final isn't warned about.
- The public "Starting soon" has no countdown (design-system.md): the page is rendered on the server and a minute old at most.
- No contest can reach a new status yet: the moves come with T5. The admin list's `status` filter takes all ten values.

**S11-T2b1** (owner's choices on the plan, 2026-12-28)
- T2b is two PRs: this one has the `CONTEST` scope and the contest's own read; T2b2 has the match board's read.
- The read leaves out when the contest started and ended until T5b stores them. Its rules version is the one in force at the
  planned start, or the current one while it has no date (postponed, or cancelled then); T5b fixes it at the start.
- `late` is for a `NOT_STARTED` contest only: a delayed one already says so.
- An archived competition's contests can still be read, but take no new role.
- A draft is `404` to a tenant-wide role, as D2 says, and `403` to a competition's or contest's: the scope chain knows published
  contests only, so it reads as an unknown one.
- `contest.read` goes with `edition.read`: every role that reads editions has it, and the team manager doesn't.
- The history names who made each change by ID, as the fixture's own read does.
- Until T6's screens, a role is given at a contest through the API. The members and invitations screens already show one.

**S11-T2b2** (2026-12-28; the default day, the open end and the archived competitions are the owner's choices on the plan, the
rest the builder's)
- Without `from` and `to` the board is the tenant's today; with one of them, the other end is open. The answer says which days
  it covers, so a next page asked for after midnight can stay on the same day.
- A contest's day is by its own time zone, as on the public site. A postponed contest stays on the last day it had.
- Archived competitions' contests stay on it. An unknown competition in the path is `404
  FIXTURE_COMPETITION_NOT_FOUND`; an unknown venue or team in a filter matches nothing.
- Someone whose only role is at one contest has no board: they open the contest itself.
- The board leaves out the reasons of changes; the contest's own read has them. Readiness comes with T5a.

**S11-T3a** (2026-12-28; the read, the referees, the expired licence and the role change are the owner's choices on the plan,
the rest the builder's)
- `GET /contests/{contestId}/officials` isn't in the spec: the assigned officials, then the removed ones with their reason, for
  everyone with `contest.read`.
- A role's maximum is the definition's. Football gives none for referees, so two can be assigned (Q102).
- An expired licence was accepted and its day kept until T3b1 added the confirmation.
- Changing someone's role is a removal and a new assignment.
- `OFFICIAL_CONFLICT` answers the earliest contest in the way: its time to everyone, the contest to those who may read it.
  Contests that only touch don't overlap. A contest without a time (postponed) is checked against none.
- An unknown person is `OFFICIAL_NOT_QUALIFIED`, as one without the role: the answer doesn't tell them apart.
- The commands hold the contest's row, so it can't move or end meanwhile, but not its version: a change of officials doesn't
  disturb someone editing the contest. A profile retired at the same moment isn't seen: it is another module's.

**S11-T3b1** (2026-12-28; T3b is split: confirmations and the search here, the flags in T3b2. The first three are the owner's
choices on the plan, the rest the builder's)
- What was found and confirmed is in the audit entry (codes and team IDs), not on the assignment.
- A contest without a day (postponed) is judged on the tenant's today.
- The search needs `q`, as the others do; it answers at most 20 people, without `limit`.
- `TEAM_INVOLVED` is answered once for each of the two teams, home first, whether they play or work there. A suspended member
  counts, one who left before the day doesn't, and a side that is still a slot has no team to be tied to.
- `reviewed: true` confirms whatever is found at that moment, as `conflictsReviewed` does, and gets past no refusal.
- The search also shows people who can't be assigned (inactive, a retired profile, another match, already here), so that a
  manager sees why. It has no birth year (D20): the grade tells namesakes apart. It answers for a contest that is over too.

**S11-T3b2** (2026-12-28; the first two are the owner's choices on T3b's plan, the rest the builder's)
- A flag goes by the licence they have now, so a renewal clears it; by the day kept on the assignment when they no longer hold
  the role. That they no longer hold it isn't flagged itself.
- Ties to a team are flagged on the contest's officials, which D5 doesn't ask, and not on the board.
- The flags stay after a confirmation: the next reader hasn't seen it. A clash flags both contests,
  unless one is over.
- A contest that is over or off flags none; a postponed one has no clash and is judged on the tenant's today.
- `contest.read` holders see the flags, a scorer included. The other contest of a clash is named as in T3a.
- The board's number of queries grows with the sports on the page, not its contests or officials.

**S11-T4a1** (2026-12-28; players off the roster, shirt numbers, positions and player-coaches are the owner's choices on T4a's
plan, the rest the builder's)
- T4a is two PRs: T4a1 the model and drafts, T4a2 the candidates and the checks. `revision`, `rules_version` and the two history
  tables come with T4b, which writes them.
- A save refuses who and what doesn't belong, all at once (`LINEUP_INVALID`): a player without an active roster entry on the
  contest's day, someone who isn't active staff in that role then, and a code the sport doesn't have. What the rules ask of a
  whole lineup doesn't stop a draft.
- D6's special role is a list, `specialRoles`: in cricket one player may be captain and wicket-keeper.
- A shirt number may differ from the roster's, may be missing, and can't repeat in a lineup. A position is optional. Someone may
  be both player and staff, and staff in several roles.
- Reading a side nobody has saved answers an empty lineup with `status` null and `version` 0. Once there is one, a save without
  a version is refused, unlike elsewhere (D8: nobody overwrites a selection they haven't seen);
  `If-Match: *` stays the explicit way to replace whatever is there.
- A postponed contest takes no change, as D8 says, and keeps the draft it had.

**S11-T4a2** (2026-12-29; showing problems while drafting is the owner's choice on T4a's plan, the rest the builder's)
- `LineupCheck` is the pure function T4b's submit, approve and late change use too, and T5's readiness. Codes besides D7's:
  `LINEUP_STARTERS_TOO_MANY`, `LINEUP_STARTERS_TOO_FEW`, `LINEUP_SHORT` (Q97: only a confirmation is missing),
  `LINEUP_BENCH_TOO_MANY`, `LINEUP_POSITION_COUNT`, `LINEUP_SPECIAL_ROLE_NOT_ONE`, `LINEUP_PLAYER_INELIGIBLE` and
  `LINEUP_PLAYER_NOT_ACTIVE`.
- Position limits are the frozen rules' (`lineup.positions`), not the definition's defaults, as rulesets.md says. A limit names
  a position or a group; a starter without a position counts for none.
- A draft's `problems` are judged at each read, never stored. They are null without a draft lineup, and for a contest that
  has started, is over, postponed or cancelled. The answer has codes, not why someone is ineligible: the roster shows that.
- Candidates are the roster's active entries, picked already or not; nobody is left out for being ineligible, so that a manager
  sees why someone is missing. They are refused, like a save, for a side without a team and by the contest's
  own status. Neither read looks at an archived competition or a cancelled edition; a save does.
- For T4b: the check knows people, not roster entries. Someone taken off the roster and added again has a new entry, so submit
  and late change store the current entry's ID before they write a revision.
- `LINEUP_SHORT` and `LINEUP_STARTERS_TOO_FEW` give the rules' full number as `min`, not the sport's minimum.

**S11-T4b1** (2026-12-29; the defaults are the owner's on T4b's plan)
- T4b is two PRs: T4b1 submit, approve and return with both history tables, T4b2 late changes and reading the history.
- Whoever submits a short team confirms it (`shortConfirmed`), and approving needs no second word. The lineup keeps the
  confirmation until it is returned; one that wasn't short keeps none, so a team that became short after submission is refused.
- One person may submit and approve. A postponed contest's lineups keep their status and take no move until it has a new date.
- A revision is written at each submission, also of an unchanged selection; approving writes none. The lineup's `rules_version` is
  the last check's, the revision's the submission's.
- Submitting and approving store each player's current roster entry on the lineup; the revision has the submission's.
- `problems` are now also given for a `SUBMITTED` lineup, so that a manager sees why it can't be approved. A problem with the roster
  itself has the field `roster`, as an answer's `errors` need one.
- Moving a side nobody has saved is `409 LINEUP_STATUS_INVALID`.

**S11-T4b2** (2026-12-29; the defaults are the owner's on T4b's plan)
- A late change sends the whole selection with its reason, and stays `APPROVED` whatever the rules say about approval, a scorer's
  too. A short team is confirmed again each time.
- One that changes nothing keeps no revision. A confirmation counts as a change: when amended rules made the same players a short
  team, confirming it is a new revision. So does a player's new roster entry. Otherwise the lineup's `rules_version` stays too, and
  the audit entry shows it: `fromRevision` equals `revision`.
- It is refused with `LINEUP_INVALID` like a submission, which also names people off the roster and codes the sport doesn't have.
- The history is its own read, `GET …/history`, so that a lineup's own answer stays small. It has a submission's and a late change's
  selections, not the drafts between them, and names people as Registry does now.

**S11-T4c** (2026-12-29; the defaults are the owner's on its plan)
- Before the start the opponent's part says only whether its lineup is in (submitted or approved; a draft isn't). It counts as started
  from `LIVE` on, `ABANDONED` included.
- After it, the opponent's lineup shows only if it was approved: names, numbers, positions, special roles and staff. Its problems,
  version and roster entries, and who is a minor, stay with its own team.
- `returnReason` tells the team why its lineup came back, until it is submitted again. The history, with who made each move, is read
  at the contest's door only.
- The team's fixtures don't say their lineup's state yet: T6d adds it with the tab's links.

**S11-T5a** (2026-12-29; the defaults are the owner's on T5's plan, the rest the builder's)
- T5 is the four PRs above, one after another.
- The board judges lineups lightly: whether each side's is approved, not whether its players still may play. The contest's own read
  judges both again, and so will the start. So the board can say nothing is missing when the contest's page does.
- A contest still to start after its planned start is judged by the rules in force now, since that is what it would start under.
  D7's "in force" and the read's `rulesVersion` follow it, for lineups too.
- An override covers its check whatever fails it, also something that goes wrong later. It can't be withdrawn. It shows with
  the check after that has passed on its own, and counts again if it fails again, until a reschedule.
- `readiness` is null unless the contest is `NOT_STARTED` or `DELAYED`. A check the rules don't ask for isn't listed.
- One check in a request that can't be overridden refuses them all, each named in `errors`.
- Readiness says what is wrong with each side's lineup and how many officials are missing. The lineups and officials themselves
  stay at their own reads, instead of D2's copy of them in the contest's.

**S11-T5b** (2026-12-29; the defaults are the owner's on T5's plan, the rest the builder's)
- `409 CONTEST_NOT_READY` answers the whole `readiness`, as the contest's read does, so a screen needs no second request.
- The scheduled day is the contest's own, by the clocks where it is played.
- An approved lineup that is no longer valid, its check overridden, locks as it is. One that isn't approved keeps its status, is never
  read as the lineup played, and makes the coverage `BASIC`.
- The lock names the roster entry each player has at the start, as a submission does; a player without one, let play by an override,
  keeps the entry they were selected with (review of #240).
- A match that starts late: the roster and ages are judged on its scheduled day, but who left the team or its staff since doesn't
  play unless a manager overrides the check (owner, 2026-12-30).
- `contest.abandon` exists from here, for the audit of a cancelled edition's contests. Its endpoint comes with T5c.
- The contest's read has `startedAt`, `endedAt` and `coverage`. The board doesn't.
- The database refuses a start time without a rules version and coverage, and a contest being played without them. It allows a contest that is over without any of the three,
  since past results are entered by hand (`contest.record_historical_result`).
- D15's reopen guard is tested; nothing had to be built.

**S11-T5c** (2027-01-02; the defaults are the owner's on T5c's plan, the rest the builder's)
- Only the start names `LIVE_SCORING`: a match that was started can finish after a change of plan.
- Reopening clears the end time and keeps the start time, rules version, coverage and locked lineups. It has no time limit until results
  come with S13.
- A past contest entered by hand has no start, so it can't be reopened to `LIVE`.
- `contest.reopen` is refused on a read-only tenant, and `contest.delay` too, since a start would be.
- An end is never stored before the start, should two servers' clocks differ.
- No migration: T5b's constraints already allow these moves.
- Reopening doesn't check officials again: an official freed by the end and since assigned elsewhere at that time stays on both, and the
  officials' read shows the conflict.
- The Fixtures tab offers Postpone and Cancel only for a contest that hasn't started. T6 adds them for a delayed one, with the other moves.
