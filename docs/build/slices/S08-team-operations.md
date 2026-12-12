# S08 — Team operations

> Written by the S07 slice review (2026-12-02) against what S01–S07 actually built. It replaces the outline. Changes
> from the outline: the decisions below (D1–D24) are written out as reviewer defaults; the owner confirms or changes
> them in each task's plan. The module's schema is `teamops` (ADR-0001), not a name the outline implied. A membership
> starts `ACTIVE`: `PENDING` waits for an approval flow or transfers (Q62). The membership and shirt-number policies
> are Team Operations' own per-tenant settings (Q63). Requests learn to carry a `TEAM` scope from the route, and a
> member whose only role is below the tenant can use the admin app (Q61). The team manager gets the team's read, its
> images, its memberships and its staff, not the registrar's team edits (Q65). Task sizes are estimated and the likely
> PR splits named. The owner accepted Q60–Q65's defaults (2026-12-02, #147).

**Goal:** the owner's team flow — open a team → add staff → add players — with full, dated history, and team managers
limited to their own team, so S09 can build rosters from a team's memberships.
**Modules touched:** Team Operations (new: player memberships, staff assignments, team policies, `ITeamMembers`,
`TeamMembershipChanged`), Registry (Contracts: people and team lookups; the `TEAM` scope provider; `TEAM_MANAGER` on
the team's read and images), Identity (team-scoped role assignments and invitations, the scope in requests, the
capabilities and `me` of a team-only member), Host (catalogues, the route scope), Tenancy (the tenant's date, Q64),
admin web.
**Depends on:** S07.
**Demo:** Brian Ssemakula, KMSA's registrar, opens **Teams** → Ntinda Swifts FC Senior Men → **Staff**: Charles Mwesigwa
is head coach → **Players**: the squad with shirt numbers and positions (John Ssekandi, 9, Striker) → **Add player**:
he types "Peter Ochieng" and sees two people, each with a birth year and current team: Peter Ochieng (Kisaasi Kestrels
FC Senior Men) and Peter Ochieng Okot (Bukoto Comets FC Senior Men) → he picks Peter Ochieng Okot and number 9: the form
says John Ssekandi wears 9; he picks 15 → the form says Peter Ochieng Okot plays for Bukoto Comets FC Senior Men; he
chooses **End it and add him here** with "Transferred out": Bukoto Comets' Players tab lists him under **Past
players** until yesterday, and his person page's **Teams & history** shows both → on Kisaasi Kestrels FC Women he
quick-creates Shamim Nankya: the duplicate review shows her twin Mariam Nankya as "Possibly the same person"; he
continues with "Twin sister, different first name", and she joins with an athlete profile → Grace Nakato, the owner,
invites Joan Nansubuga as **Team manager** of Kisaasi Kestrels FC Senior Men → Joan signs in and sees only **My
teams: Kisaasi Kestrels FC Senior Men**; she adds Florence Akurut as Physiotherapist and suspends Peter Ochieng's
membership with "Registration fee unpaid"; Ntinda Swifts FC Senior Men's address tells her "You can't open this page"
→ ELSSC's owner, Agnes Namutebi, sees none of it. The concurrency policy, loans, the shirt-number warning mode and a
team manager's denials are also shown by their tests.

Read first: ADR-0001 (the `teamops` schema), ADR-0004, ADR-0007, ADR-0008 (rosters are S09's, never here), ADR-0009,
ADR-0015, docs/architecture/modules.md (Team Operations; Registry as built), rules.md (AR-02, AR-04–AR-07, AR-15,
AR-16, AR-18–AR-22, AR-24, AR-27, AR-29, AR-31), authorization.md (Roles and scopes, the decision formula as built,
Members and owners, Invitations, UI behaviour), data-conventions.md (Deleting, archiving, history; Standard columns;
Uniqueness and references; Serializing changes; Aggregate versions and child rows; Seeding), multi-tenancy.md (isolation samples, composite keys),
events-and-jobs.md (outbox, events catalogue), docs/domain/state-machines.md (Team Operations), glossary.md (Team
operations), docs/product/pilot-customer.md (people and their roles; the seed set), docs/product/ux/admin-app.md
(Registry → Teams; Members & roles), docs/reference/chatgpt-pack/specifications/15 (background only; the ADRs and this
spec win).

## What S01–S07 give you (use it, don't rebuild it)

- **Registry (S06–S07):** people with athlete, staff and official profiles (`AthleteProfile` per variant with
  positions; `StaffProfile` with capabilities, one per variant and role), the duplicate check and its review screen,
  `IPeopleDirectory.GetSummariesAsync` (id, display name, status, age status), teams with an immutable variant, a
  category and statuses (`ITeamDirectory.GetSummariesAsync(ids, onDate)` with the name on a date), organisations and
  venues, `TenantToday`, `DirectoryCursor`, `IdOrSlug`, `RegistryTestData`, the API test helpers (`TeamRequests`,
  `PersonRequests`…), the DEMO seeders (`registry.demo.people` 20, `.venues` 30, `.organisations` 31, `.teams` 32)
  and their JSON files. `demo-people.json` notes each person's `club` "for S08's team memberships".
- **Authorization (S03–S04):** actions with `scopableBy`, roles with assignment scopes (`TEAM_MANAGER` is assignable
  at `TEAM` only and holds no action yet), `AuthorizationRequest.Scope`, `IScopeChainProvider` and `ScopeChains`
  (none registered), the evaluator's chain rule (`IdentityAuthorizationEvaluator`), `GET /me/capabilities` with
  `scopeType`/`scopeId`, `AuthorizationMatrixTests`, `RoleCatalogueTests`. What is missing: the middleware never sets a
  scope (`ActionAuthorizationMiddleware.cs:76`), `AssignRoleHandler` refuses every scope but `TENANT`, invitations
  carry tenant-wide roles only, and `me` lists role codes without scopes.
- **Persistence and messaging:** `ModuleDbContext` (versions, child-row bumps, `ConcurrencyConflictErrorFor`), RLS
  helpers, `AppendOnly`, `TableAccessPolicies`, composite tenant keys, advisory locks (`<schema>.<purpose>:<id>`),
  `IsolationSamples`, `RlsCoverageTests`, the outbox with `Publish` and the events catalogue (ADR-0009).
- **Sports Configuration and Tenancy Contracts:** `ISportDefinitions` (positions and `staff_roles` per variant),
  `IEnabledSports`, `ITenantAccess` (the tenant's time zone).
- **API:** `StrictJsonBody`, `.ValidateRequest<T>()`, `IfMatch`, cursors, `.ProducesErrors(...)`,
  `DocumentsQueryInteger(name, min, max, default)`, `DocumentsQueryUuid`, Problem Details with extra members (S07's
  `candidates`).
- **Admin web:** the Registry group, the team page with its header, tabs in `?tab=`, `ActionDialog`,
  `ConflictAlert`, `ProblemAlert`, `FormField`, `SelectField`, `StatusBadge`, `StatusHistory`,
  `RecordSearchField`, `lib/team-category.ts`, People's Add person flow and duplicate review, Members & roles,
  labels from definitions, the generated client.
- **e2e:** `web/e2e/tests/support` (`registry.ts`, `people.ts`, `createTenant`/`ownTenant`), the slice demos on test
  tenants of their own.

## Decisions (reviewer defaults; confirm or change in each task's plan)

- **D1 — The module.** `SportsPlatform.Modules.TeamOperations` and `.Contracts`, schema `teamops` (ADR-0001),
  `TeamOperationsDbContext`, `TeamOperationsActions`, `TeamOperationsErrors`. It references the Contracts of Registry,
  Sports Configuration and Tenancy (the tenant's date: Q64; modules.md gains the arrow), and nothing references it
  but the Host (Competitions will, in S09). Every table is tenant-owned (`tenant_id`, RLS in its migration, an
  isolation sample, a table policy). Foreign keys inside `teamops` are composite; team and person IDs point into
  Registry and are checked through its Contracts (no cross-module key, ADR-0001). The first task adds an
  architecture test for modules.md's dependency arrows (carried over from S07).
- **D2 — The player membership.** `teamops.player_memberships`: `team_id`, `person_id`, `variant` (copied from the
  team when created; a team's variant never changes, S07 D6), `start_date`, `end_date` (null while open; the last day
  as a member), `status`, `end_reason`, `end_note` (≤ 500), `position` (optional), `shirt_number` (optional, D7),
  `is_loan`, `source`. Its root is the membership itself (its own version); `player_membership_status_changes` (from,
  to, reason, actor, time; the first row at creation; append-only, composite key to the membership) is its child.
  At most one open membership per team and person (a partial unique index on `(tenant_id, team_id, person_id)` where
  `end_date` is null: `409 PLAYER_MEMBERSHIP_EXISTS`).
- **D3 — Who can join.** The team exists in the tenant (`404 PLAYER_MEMBERSHIP_TEAM_NOT_FOUND`) and isn't `DISBANDED`
  or `ARCHIVED` (`409 PLAYER_MEMBERSHIP_TEAM_UNAVAILABLE`; any other status, and a variant the tenant has since
  disabled, is accepted, as S07's teams). The person is `ACTIVE` (`422 PLAYER_MEMBERSHIP_PERSON_UNAVAILABLE` on
  `personId`) and holds an `ACTIVE` athlete profile for the team's variant (`422
  PLAYER_MEMBERSHIP_ATHLETE_PROFILE_REQUIRED`). A past membership (D4) only needs the person to exist. No age or gender
  check against the team's category: the category is descriptive (S07 D7); S09's eligibility judges an edition's
  rules. A minor needs no consent to be a member (Q11 is S09's).
- **D4 — Dates.** Days in the tenant's calendar (`TenantToday`). `startDate` defaults to the tenant's today and may
  be in the past (a squad registered late); a later day is `422 PLAYER_MEMBERSHIP_START_IN_FUTURE` until scheduled
  jobs exist (Q62). A **past membership** is created whole: `startDate`, `endDate` (on or after the start, not after
  today; `422 PLAYER_MEMBERSHIP_DATES_INVALID`) and `endReason`; it is stored `ENDED`, takes part in the concurrency
  rule for its dates (two past memberships in one variant may not overlap unless the policy allows it), and records
  history ("played for Bunga Breakers FC in 2024"). A member on day D: `start_date ≤ D` and (`end_date` is null or
  `≥ D`).
- **D5 — Lifecycle (state-machines.md, Team Operations; Q62).** Built: `ACTIVE ⇄ SUSPENDED` (suspend with a reason,
  reinstate with an optional one), `ACTIVE | SUSPENDED → ENDED` (end), `ENDED` final. `PENDING` is not built (Q62):
  state-machines.md gets "as built". Ending takes `endReason` (`RELEASED`, `TRANSFERRED_OUT`, `CONTRACT_EXPIRED`,
  `RETIRED`, `LOAN_RETURNED`, `OTHER`; `OTHER` needs `note`), `endDate` (default today; not before the start or after
  today) and an optional `note`. Any other move is `409 PLAYER_MEMBERSHIP_STATUS_INVALID`. A suspended member is still
  a member (D4's dates); S09 decides whether a suspended member may be on a roster. Nothing is deleted (AR-18): a
  membership added by mistake is ended with `OTHER` and a note. A team's status never changes its memberships:
  disbanding keeps them open and the Players tab says so.
- **D6 — Concurrency policy and moving (Q63).** With the default policy `ONE_PER_VARIANT`, a person holds at most one
  open non-loan membership per variant and, besides it, at most one open loan (`is_loan`); with `ANY` only D2's
  same-team rule applies. A clash is `409 PLAYER_MEMBERSHIP_CONFLICT` with `current` in the Problem Details (the open
  membership: id, team as id, name, slug and category, start date, loan flag). The request may then send `endCurrent:
  { membershipId, endReason, note? }`: the current membership ends the day before the new start, in the same save,
  both audited in one entry (`metadata` names the ended membership). The new start must then be after the current
  one's start (`422 PLAYER_MEMBERSHIP_DATES_INVALID`). The check and the save hold `teamops.memberships:<tenantId>` (D22).
  A move is not a transfer: no approval, no `TRANSFERS` entitlement, no `TransferCompleted` (S24).
- **D7 — Shirt numbers (Q63).** Optional, `^[0-9]{1,3}$` as text, compared exactly ("0" and "00" differ, as some sports
  use both). Unique among the team's open memberships. With the default policy `REFUSE`, a taken number is `409
  PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN` on `shirtNumber` with `heldBy` (membership id, person's display name); with
  `WARN` it is `422 PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED` until the request says `shirtNumberReviewed:
  true`. Checked under D6's lock. A competition's own numbers are roster data (S09, ADR-0008).
- **D8 — Position.** Optional, a position code of the team's variant's latest published definition
  (`ISportDefinitions`; `422 PLAYER_MEMBERSHIP_POSITION_UNKNOWN`). The form starts from the athlete profile's primary
  position. Labels from the definition (AR-29).
- **D9 — Changing a membership.** `PUT …/player-memberships/{membershipId}` (`player_membership.update`, audit
  `REQUIRED`, `If-Match`) replaces `position`, `shirtNumber` and `startDate` of an open membership (a correction; the
  start is checked as on create, and against the concurrency rule); an ended one is `409
  PLAYER_MEMBERSHIP_STATUS_INVALID`. The loan flag and the dates of an ended membership don't change: end it and add
  another.
- **D10 — Staff assignments.** `teamops.staff_assignments`: `team_id`, `person_id`, `variant`, `role` (a `staff_roles`
  code of the variant's definition, `422 STAFF_ASSIGNMENT_ROLE_UNKNOWN`), `start_date`, `end_date`, `status`,
  `end_reason`, `end_note`, `source`, with `staff_assignment_status_changes`. The same lifecycle, dates, past
  assignments and end reasons as D4–D5 (`STAFF_ASSIGNMENT_*` codes). The person is `ACTIVE` with an `ACTIVE` staff
  profile holding a capability for the variant and role (`422 STAFF_ASSIGNMENT_CAPABILITY_REQUIRED`; the screen offers
  the registrar **Add capability**). One person may hold several roles in one team and work for several teams; the
  same open role twice in one team is `409 STAFF_ASSIGNMENT_EXISTS`. No concurrency policy and no shirt numbers. A staff
  role named like an access role (football's `TEAM_MANAGER`) grants nothing: access roles are Identity's (D14).
- **D11 — Team policies (Q63).** `teamops.team_policies`, one row per tenant (absent = the defaults):
  `membership_concurrency` (`ONE_PER_VARIANT` default, `ANY`) and `shirt_number_clash` (`REFUSE` default, `WARN`).
  `GET /api/admin/v1/team-policies` (`team_policy.read`, audit `NONE`, available while read-only) and `PUT` (`team_policy.update`,
  audit `REQUIRED`, `If-Match`; `TENANT_OWNER`, `TENANT_ADMIN`). A change applies to later requests only: memberships
  that clash under a stricter policy stay (the Players tab doesn't flag them).
- **D12 — Errors and concurrency.** Codes per area (`PLAYER_MEMBERSHIP_*`, `STAFF_ASSIGNMENT_*`, `TEAM_POLICY_*`),
  each conflict its own (`PLAYER_MEMBERSHIP_CONCURRENCY_CONFLICT`, `STAFF_ASSIGNMENT_CONCURRENCY_CONFLICT`,
  `TEAM_POLICY_CONCURRENCY_CONFLICT`) through `ConcurrencyConflictErrorFor`, as S07 D2. Every change takes `If-Match`
  except create. A membership or assignment ID under another team's route is `404` (the handler checks the pair). A
  clash past the lock meets the unique index and answers `…_EXISTS`, never a 500.
- **D13 — Actions and roles.** Reads `player_membership.read`, `staff_assignment.read` (audit `NONE`, available
  while read-only) for every role holding `team.read`. Changes for `TENANT_OWNER`, `TENANT_ADMIN`, `REGISTRAR`:
  `player_membership.create`, `.update` (audit `REQUIRED`), `.suspend` (`REQUIRED_WITH_REASON`), `.reinstate`,
  `.end` (`REQUIRED`; the end reason and note are in the entry), and `staff_assignment.create`, `.suspend`,
  `.reinstate`, `.end` alike; the candidate searches (D17) are granted with the create actions. Every one of these is
  `scopableBy: [TENANT, TEAM]` and granted to `TEAM_MANAGER` too (Q65). Names follow docs/generated/actions.md; each
  task's plan confirms them.
- **D14 — The `TEAM` scope (Q61).**
  - **In requests.** An endpoint names where its resource comes from: `.RequireAction(action).ScopedBy(
    AssignmentScope.Team, "teamId")` (endpoint metadata; the Host's startup check refuses a scope on an action that
    isn't `scopableBy` it and a route without the named value). The middleware parses the value as a UUID and sends
    `AuthorizationRequest.Scope`; a value that isn't one is refused as the route's 404. Team Operations' routes are
    under `/api/admin/v1/teams/{teamId}/…`; Registry's `GET /teams/{id}`, `…/status-changes` and the image endpoints
    name `"id"`.
  - **The provider.** Registry implements `IScopeChainProvider` for `TEAM`: no scope above a team yet (an empty
    chain), and a new `ExistsAsync(resourceId)` (the team is in the request's tenant and isn't `ARCHIVED`) that
    Identity calls before assigning or inviting at that scope (`422 AUTH_SCOPE_NOT_FOUND` on `scopeId`). The member's
    access to an archived team's actions ends with the team's own rules (Registry refuses changes to it).
  - **Assigning.** `POST …/members/{id}/roles` accepts `scopeType: TEAM` with `scopeId` for roles assignable there
    (only `TEAM_MANAGER`); a role held tenant-wide and at a team are two assignments. Invitations take roles with a
    scope (`roles: [{ code, scopeType, scopeId }]`, the codes-only form kept), stored per role (an Identity migration);
    an invitation may carry a team role alone (Q61). Accepting grants each as invited.
  - **A team-only member.** `GET /api/account/v1/me` lists each tenant's assignments (`roleCode`, `scopeType`,
    `scopeId`) beside the codes. The context reads `tenant.capabilities.read`, `tenant.settings.read`, `sport.read`
    and `tenant.sport.read` are allowed to an active member holding any role at any scope (Q61: a flag on the action,
    `grantedToEveryMember`, honoured by the evaluator), so the shell, labels and the team page work; the capabilities
    answer per team with `scopeType=TEAM&scopeId=` (S03-T5, unchanged).
- **D15 — Registry Contracts.** `IPeopleDirectory.SearchAsync(text, filter, limit)` → candidates (id, display name,
  birth year, age status, status) matching as the People directory's `q` (name, alias, identifier), with `filter`
  `{ athleteVariant? | staffVariant?, role? }` keeping people with that open profile or capability; and
  `GetRoleProfilesAsync(personIds, variant)` → each person's athlete profile for the variant (status, primary
  position) and staff capabilities for it (role, status). `ITeamDirectory.FindBySlugsAsync(slugs)` for the DEMO seeder
  (D21). No action checked, as the existing methods; the caller checks its own.
- **D16 — Team Operations Contracts.** `ITeamMembers.GetPlayersAsync(teamId, onDate)` and `GetStaffAsync(teamId,
  onDate)` (membership id, person id, status, dates, position, shirt number, loan flag; staff role) for S09's rosters,
  and `GetHistoryAsync(personId)`. `TeamMembershipChanged.V1` (ADR-0009) on every create, update, move, suspend,
  reinstate and end of a player membership or staff assignment: tenant, membership id, kind (`PLAYER`, `STAFF`), team
  id, person id, variant, status, start and end dates, change (`CREATED`, `UPDATED`, `SUSPENDED`, `REINSTATED`,
  `ENDED`); IDs and codes only (ADR-0015). No consumer in S08 (S09's rosters subscribe); it is in the events catalogue.
- **D17 — Reads (admin).**
  - `GET /api/admin/v1/teams/{teamId}/player-memberships` (`player_membership.read`; `status` default open:
    `ACTIVE` and `SUSPENDED`; `ENDED`; `onDate` keeps the members on a day; sorted by shirt number as a number, then
    the person's display name; not paged: a squad is a few dozen rows, past ones included) with the person (id, display name, status, age status, from `IPeopleDirectory`) and
    position; `…/{membershipId}` with its status history and `ETag`; staff alike under `…/staff-assignments`.
  - `GET /api/admin/v1/people/{personId}/player-memberships` and `…/staff-assignments` (tenant-wide reads only: a
    person spans teams) with each team's name on the membership's dates (`ITeamDirectory` with `onDate` = the start).
  - `GET /api/admin/v1/teams/{teamId}/player-candidates?q=` and `…/staff-candidates?q=&role=`
    (`player_membership.candidates`, `staff_assignment.candidates`, `grantedWith` the create actions, scoped by
    `TEAM`): D15's search for the team's variant, at most 20, each with the person's open memberships in the variant
    (team name and since when), so two people of one name can be told apart.
- **D18 — Classification; nothing public.** `PUBLIC`: team, person, dates, position, shirt number, loan flag, role,
  status (S14 shows squads, with the minors' rule). `INTERNAL`: end reasons and notes, suspension reasons, status
  history, `source`, the policies. No `PRIVATE` field. S08 adds no public endpoint; the public team page's squad is
  S14's, which applies the minors' rule (ADR-0015).
- **D19 — Quick-create.** On the Players tab, a holder of `person.create` (not the team manager, Q65) adds someone who
  isn't in the registry: S06's Add person flow (check, review, create) opens with the name typed, then the athlete
  profile for the team's variant (`athlete_profile.create`), then the membership. Three requests, each audited; a
  failure after the person exists leaves the person and says what is left to do (no fake rollback).
- **D20 — Screens.** The team page gains **Players** and **Staff** (S07 hid them):
  - Players: open members (shirt number, name with age status, position, since, loan, status) with **Add player**,
    and **Past players** (dates and end reason). Add player: the candidate search (birth year and current teams shown),
    the start date, position, shirt number and loan; the conflict and shirt-number answers shown as choices (**End it
    and add here** with a reason; another number, or "Use it anyway" under `WARN`); quick-create (D19). Each member's
    menu: **Edit** (position, number, start), **Suspend**, **Reinstate**, **End membership** (reason, date, note), each
    sending the version it opened on.
  - Staff: open and past assignments by role, **Add staff** (candidates with a capability for the role), suspend,
    reinstate, end.
  - The person page: **Teams & history** (player memberships and staff assignments, newest first, each team named as
    on its dates, with links).
  - Members & roles: assigning and inviting **Team manager** asks for the team (`RecordSearchField` over `GET
    /teams?q=`); a member's scoped role reads "Team manager — Kisaasi Kestrels FC Senior Men".
  - A team-only member's shell: the navigation shows **My teams** (from `me`), each opening the team page with only
    what the capabilities for that team allow; other pages answer "You can't open this page".
  - Settings → **Team rules** (D11), for those holding `team_policy.read`, editable with `team_policy.update`.

  Labels from definitions (AR-29), no sport word in web code (the ESLint rule). Phone, tablet and desktop, light and dark.
- **D21 — Seeds (Q60).** `teamops.demo.memberships` (order 40) from `demo-memberships.json` (embedded in Team
  Operations): teams by slug (`ITeamDirectory.FindBySlugsAsync`), people by display name (`IPeopleDirectory
  .SearchAsync`, exactly one exact match or the run stops naming the person), start dates relative to the tenant's
  date, through Team Operations' commands as the system. KMSA: every athlete of `demo-people.json` in the team its
  `club` names (a club name alone is its Senior Men team; the under-17 girls in their club's women's team, Q60), with
  positions from the profile and shirt numbers (John Ssekandi 9); Charles Mwesigwa head coach of Ntinda Swifts FC
  Senior Men; Denis Opoka player and assistant coach of Kansanga Harriers FC Senior Men; one past membership (Ivan
  Mukasa, Nakawa Nomads FC Senior Men, ended "Released" before he was archived: a past membership needs only that the
  person exists, D3); Florence Akurut, Peter Ochieng Okot's move and Shamim Nankya are left for the demo. ELSSC: each
  pupil in their school's under-16 boys' or girls' team by gender. Team managers aren't seeded: the demo invites Joan
  Nansubuga (an invitation needs a team ID, which Identity's seeder can't look up). Idempotent: a person already in
  the team (open or ended) is skipped; a tenant that isn't `ACTIVE` is skipped. Tests use the API helpers
  (`MembershipRequests`, `StaffAssignmentRequests`) and `TestSportDefinitions` for two variants.
- **D22 — Locks.** One key per rule and tenant, never two at once (data-conventions.md, Serializing changes): a
  membership's create, update, move and reinstate hold `teamops.memberships:<tenantId>` for the concurrency rule and
  the shirt numbers together; a staff create holds `teamops.staff:<tenantId>`. Suspend and end take no lock (they
  free a place, never take one); reads take none. Per-tenant keys are enough at a tenant's volume, as S07's.
- **D23 — Isolation and authorization tests.** An isolation sample for each new table (memberships, assignments,
  both status histories, policies); `RlsCoverageTests`' exception list unchanged. `AuthorizationMatrixTests` learns
  scoped endpoints: for each action `scopableBy` `TEAM`, a `TEAM_MANAGER` of the route's team passes authorization and
  one of another team gets `403 AUTH_FORBIDDEN`.
- **D24 — Docs.** modules.md (Team Operations as built, the Tenancy arrow, Registry's new Contracts), authorization.md
  (the `TEAM` scope in requests, scoped assignments and invitations, the context reads, the team manager, the new
  actions; the "(S06)" sentences fixed), state-machines.md (membership and assignment as built), data-conventions.md
  (effective-dated relationships as built; the date-column names, carried over), events-and-jobs.md and the events
  catalogue, admin-app.md (Players, Staff, Teams & history, team-scoped roles, My teams, Team rules),
  pilot-customer.md (the seeded memberships, Q60, S08's test tenants), glossary.md if a term changes, roadmap.

## Out of scope

Rosters, competition shirt numbers, registrations and the team page's Competitions & Rosters tab (S09, ADR-0008);
transfers and loans as workflows with approvals and windows (S24, `TRANSFERS`); the `PENDING` state and future-dated
starts and ends (Q62, scheduled jobs); a public squad or staff list (S14); eligibility by age, gender or consent
(S09); team documents, contracts and fees; ending a disbanded team's memberships in bulk; imports (Data Exchange);
team-scoped roles other than `TEAM_MANAGER`, and `COMPETITION`/`CONTEST` scopes in requests (S09, S11); a team
manager editing the team's details or creating people (Q65); merges (S25).

## Tasks

### T1 — Module and player memberships (~2 PRs, about 1,300 lines)
Deliver:
- The module (D1): projects, `teamops` schema, context, first migration with RLS and table policies, actions, errors,
  catalogue entries, the dependency-arrow architecture test; `TenantToday` for the module (Q64).
- D2–D9 for players: create (current and past), the policy check with defaults (D11's table may come in T1b), the
  move, shirt numbers in `REFUSE` mode, position, update, suspend, reinstate, end, the status history; D17's team
  reads; D15's `GetRoleProfilesAsync`; isolation samples.
- Likely T1a (module, model, create, the team's list and one membership, D15's profile lookup, the move) and T1b
  (lifecycle, update, shirt numbers, `team_policies` with `WARN` and `ANY`).

Acceptance:
- [x] A person without an active athlete profile for the team's variant, an inactive person, a disbanded team and a
      start date after today are refused with their codes (tests).
- [x] A second open membership in the variant is `PLAYER_MEMBERSHIP_CONFLICT` naming the current one; with
      `endCurrent` the old one ends the day before and both keep their history; two requests for one person don't
      both pass (a test holding the lock); a loan alongside the parent membership is accepted, a second loan isn't;
      under `ANY` both pass (tests with two test variants).
- [x] A taken shirt number is refused under `REFUSE` and needs `shirtNumberReviewed` under `WARN` (tests).
- [x] A past membership is stored `ENDED` with its dates and reason and counts in the concurrency rule (test).
- [x] Every new table has RLS and an isolation sample; the exception list is unchanged.

### T2 — Staff assignments (~1 PR, about 900 lines)
Deliver:
- D10: model, create (current and past), suspend, reinstate, end, history; reads; the capability check through
  `GetRoleProfilesAsync`; isolation samples.

Acceptance:
- [x] A role not in the variant's `staff_roles`, or a person without a staff capability for it, is refused (tests).
- [x] One person holds two roles in one team and a role in another team; the same open role twice is
      `STAFF_ASSIGNMENT_EXISTS` (tests).

### T3 — The `TEAM` scope (~2 PRs, about 1,300 lines)
Deliver:
- D14: route-scoped actions in the middleware and the startup check; Registry's `TEAM` provider with `ExistsAsync`;
  team-scoped assignment and invitations (Identity migration); `me` with assignments; the context reads for
  team-only members; `TEAM_MANAGER`'s actions (D13, Q65) and Registry's team read and images scoped by `TEAM`;
  `AuthorizationMatrixTests` for scoped endpoints (D23); authorization.md.
- Likely T3a (the middleware, the provider, assigning at `TEAM`, the matrix) and T3b (invitations with scoped roles,
  `me`, the context reads, the team manager's actions).

Acceptance:
- [x] A team manager of one team reads and changes that team's memberships and staff and gets `403 AUTH_FORBIDDEN` on
      another team's (authorization tests for every scoped endpoint).
- [x] Assigning or inviting at an unknown, another tenant's or an archived team is `AUTH_SCOPE_NOT_FOUND` (tests).
- [x] A team-only member reads `me`, the settings, the sports and the capabilities for their team; a tenant-wide read
      such as `GET /people` stays `403` (tests).

### T4 — Contracts, events and history (~1 PR, about 800 lines)
Deliver:
- D16's `ITeamMembers` and `TeamMembershipChanged.V1` (published by T1–T2's handlers from here on); D17's person reads
  and candidate searches with D15's `SearchAsync`; the events catalogue.

Acceptance:
- [x] `ITeamMembers` answers the members on a date: before a move the old team, after it the new one (tests).
- [x] Every change publishes one `TeamMembershipChanged` with IDs and codes only; a move publishes two (tests).
- [x] The candidate search finds both Peter Ochiengs with their current teams, and only people with the profile or
      capability asked for (tests).

### T5 — Screens (~4 PRs, about 2,200 lines)
Deliver:
- D20: Players (T5a), Staff (T5b), the person's Teams & history and Team rules (T5c), Members & roles with team
  scopes and the team-only shell (T5d); quick-create (D19); Vitest for forms, the conflict and number choices and
  dialogs; screenshots. The dialogs' focus fix (carried over).

Acceptance:
- [x] Add player shows the conflict and the taken number as choices, and **End it and add here** ends the old
      membership (Vitest).
- [x] A team manager sees **My teams** and only that team's controls; a viewer sees the tabs without change controls
      (Vitest).
- [x] Positions and staff roles are named from definitions; no sport word in web code (ESLint rule).

### T6 — Demo data and slice close (~2 PRs, about 1,000 lines)
Deliver:
- D21's seeder and data; the slice demo e2e (`admin-teams-demo`) on two test tenants of its own (for example Mannikin
  Sports Association and Whydah Schools Sports Circle, added to pilot-customer.md's test-only names); docs (D24);
  slice acceptance with its evidence.

Acceptance:
- [x] `seed --category DEMO` twice gives KMSA's and ELSSC's teams their players and staff, with no change on the second
      run (test: `DemoMembershipSeederTests.Seeding_DEMO_twice_…`, S08-T6a).
- [x] The slice demo runs in CI. (T6b e2e `admin-teams-demo`, green in #166's E2E job.)

## Carried over from S07 (slice review 2026-12-02)

- A member with no tenant-wide role reads no capabilities (#52 R1; Identity tech debt, trigger S08); `TEAM_MANAGER`
  gets `sport.read` and `tenant.sport.read` if the owner wants them (S05-T1b2, T5a2 deviations); `IdentityRoles.cs:37`
  and `:164` and authorization.md:357 still say "S06". T3 (D14, Q61). Done in T3b: the context reads are granted to
  every active member (`grantedToEveryMember`), so `TEAM_MANAGER` reads them too; the "S06" sentences fixed (the
  role's comment worded as built in T6b).
- The dependency arrows of modules.md aren't tested: `ModuleBoundaryTests` checks that modules reference Contracts
  only, not which modules. T1a adds the allow-list before Team Operations, the first module downstream of Registry,
  lands (S07 slice review). Done in T1a (`ModuleDependencyTests`).
- Integration tests share one `TestApp.Clock` that nothing resets (S07-T1b-1): S08's tests are date-heavy. Reset it in
  `DatabaseTest` before each test in T1a. Done in T1a.
- Members' and invitations' `status` and `limit` are strings in OpenAPI (S03-T6c1; S07-T1b-2): T3 touches both
  endpoints; declare them as their enum and `DocumentsQueryInteger("limit", 1, 100, 25)`, the client regenerated.
  Done in T3b.
- `ActionDialog` and `CommandDialog` drop the focus after Cancel or Escape when opened from a plain button (S07-T6b-1
  re-review N1): T5a adds dialogs of the same kind; fix it once in the two components, with a test. Done in T5a1
  (`useReturnFocus`).
- Date columns: data-conventions.md says `_date` ("pick `_date` and keep it") and `start_date`/`end_date` for
  effective dating; Registry's are `given_on`, `name_since`, `valid_from`, `valid_to`, `licence_valid_until`. S08
  uses `start_date`/`end_date`; T6 records the as-built names in data-conventions.md (no migration). Done in T6b
  (Schemas and naming, with Tenancy's `starts_on`, `ends_on`, `effective_until`).
- D11 as built (a child bumps every loaded root it points at, #95 Q4) named "S08 memberships" as its trigger: a
  membership is its own root in `teamops` (D2) and a move changes two roots, not one child of two. The item is
  re-triggered (imports or S25's merges) in PROGRESS.md. Moved there by the S07 slice review.

The rest of S07's tech debt keeps its trigger in PROGRESS.md ("From S07").

## Slice acceptance

- [x] The owner's flow works: open a team, add staff, add players (existing or quick-created with the duplicate
      check), with dated history on the team and the person. (T1–T2 create and lifecycle tests, `PersonMembershipsTests`;
      T5's Vitest tests (`add-player`, `quick-create`, `add-staff`, `teams-history`); the e2e `admin-teams-demo`, green in #166's E2E job.)
- [x] Moving a player to another team ends the old membership and keeps its history; the concurrency and
      shirt-number policies behave as D6, D7 and D11 say. (`CreatePlayerMembershipTests` (the move with `endCurrent`,
      `ONE_PER_VARIANT` with a loan, `REFUSE`), `TeamPolicyTests` (`ANY`, `WARN`), `UpdatePlayerMembershipTests`,
      `PlayerMembershipPersistenceTests`; the e2e's move and refused number.)
- [x] A team manager works only on their own team (authorization tests for every scoped endpoint); a team-only member
      can use the admin app. (`AuthorizationMatrixTests` for every action scopable by `TEAM`, `TeamManagerTests`,
      `TeamOnlyMemberTests`, `ScopedInvitationTests`, `CapabilitiesTests`; the e2e's team manager.)
- [x] Memberships, assignments and policies are covered by the isolation harness; the RLS exception list is
      unchanged; every new endpoint has allowed and denied authorization tests. (Membership, assignment, both status
      change and policy samples in `IsolationSamples`; `RlsCoverageTests` still lists `outbox_messages` and
      `tenant_domains` only; `AUTH_FORBIDDEN` cases in each endpoint's test class and `AuthorizationMatrixTests`.)
- [x] `ITeamMembers` and `TeamMembershipChanged` are ready for S09. (`TeamMembersContractsTests`; the event in
      docs/generated/events.md; `DemoMembershipSeederTests` counts the seed's events.)
- [x] No sport code in generic backend or web code; the DEMO seed and the slice demo run. (`SportLiteralTests`, the
      web ESLint rule; `DemoMembershipSeederTests`; `admin-teams-demo`, which names no sport, green in #166's E2E job.)
- [x] Docs updated (D24); the S07 carry-overs above are done or moved, and PROGRESS.md says where. (modules.md,
      authorization.md, state-machines.md, events-and-jobs.md and admin-app.md with their tasks; data-conventions.md,
      pilot-customer.md, glossary.md and admin-app.md's e2e in T6b; the roadmap when the slice demo is green in CI; each
      carry-over above says where it was done; the roadmap once #166's E2E job was green.)

## Implementation notes

(The builder adds notes here as tasks merge.)

- **S08-T1a:** module `TeamOperations` (`teamops`), `player_memberships` and `player_membership_status_changes`;
  create (current, past, the move with `endCurrent`), the team's list and one membership; shirt numbers under `REFUSE`
  (brought forward from T1b). The policy is `MembershipPolicy.Default` until T1b reads `team_policies`. The
  concurrency rule compares dates: memberships of the person in the variant with the same loan flag may not share a
  day, so a past membership counts (D4) and a conflict can name an ended one. `endCurrent` with nothing in the way is
  `PLAYER_MEMBERSHIP_END_CURRENT_INVALID`. A past membership needs only that the team and the person exist, whatever
  their status (owner). A past membership takes no `endCurrent`: T5's form offers **End it and add here** only for a
  current one. Error area `PLAYER_` added to api-conventions.md. T1's acceptance boxes are
  ticked when T1b lands (`ANY`, `WARN`).
- **S08-T1b-1:** suspend (reason required), reinstate (optional reason) and end (reason, date, note) as
  `POST …/player-memberships/{membershipId}/{suspend|reinstate|end}`; none takes the lock (owner: reinstate takes
  nothing a suspended member didn't hold). A suspended member keeps the number and the place in the rule. Q66: the
  same-team rule compares dates for every membership, open or ended, loan or not (`PLAYER_MEMBERSHIP_EXISTS`); Q67 is
  end then add, tested.
  An end date is bounded by the start and today only (D5), so it may fall before a later history row (suspended on the
  10th, then ended with the 1st as the last day): the history records when each change was made, the end date the last
  day as a member.
  Review #149 (owner): Q68 adds the end reason `ADDED_IN_ERROR`, which voids a membership (kept in the history; in no
  membership rule; no one's membership on any day; T4's `ITeamMembers` leaves it out), replacing D5's "ended with
  `OTHER` and a note" for a mistake; a past membership and `endCurrent` can't take it. Q69: `PLAYER_MEMBERSHIP_EXISTS`
  carries `current` as the conflict does. An `end` of an ended membership is `STATUS_INVALID` whatever the date, except Q70 (re-review): `ADDED_IN_ERROR`
  voids an ended one as it stands (its last day kept, an `ENDED → ENDED` history row), so a past membership recorded
  by mistake can be corrected.
- **S08-T1b-2:** `PUT …/player-memberships/{membershipId}` (`player_membership.update`) replaces an open membership's
  `startDate` (required), `position` and `shirtNumber` (left out: cleared) under the memberships lock; an ended one is
  `STATUS_INVALID`, the loan flag never changes. A changed start is checked as on create (today, Q66, D6 under
  `ONE_PER_VARIANT`; the membership itself left out; no `endCurrent`), a changed position and number as on create; what
  didn't change isn't checked again, and the person, the athlete profile and the team's status aren't checked (owner,
  plan). `teamops.team_policies` (its own root, one row per tenant, RLS): `GET`/`PUT /api/admin/v1/team-policies`
  (`team_policy.read` for every role with `team.read`, `team_policy.update` for owner and admin; both `TENANT` only);
  without a row the defaults at version 0, the first `PUT` creates it, two first `PUT`s meet the unique index
  (`TEAM_POLICY_CONCURRENCY_CONFLICT`). Under `WARN` a taken number is `422
  PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED` with `heldBy` until `shirtNumberReviewed: true` (only with a number;
  ignored under `REFUSE`). The rules live in `MembershipRules`, shared by create and update. Review #150 (owner, Q1):
  the update's audit entry keeps the start, position and number as they were before (`previous…`), as well as the
  changed fields' names. D22 as built: create and update take the memberships lock; reinstate, suspend and end take
  none (owner, S08-T1b-1).
- **S08-T2:** `teamops.staff_assignments` (its own root) and `staff_assignment_status_changes` (append-only);
  `POST`/`GET …/teams/{teamId}/staff-assignments`, `GET …/{assignmentId}`, `POST …/{assignmentId}/{suspend|reinstate|end}`
  (`staff_assignment.read`, `.create`, `.suspend`, `.reinstate`, `.end`; no update, as D13). The role is checked against
  the variant's latest definition, the capability through `GetRoleProfilesAsync` (an active staff profile holding the
  variant and role); a past assignment needs only the team and the person to exist, as players. Owner (plan): the
  same-role rule compares dates for every assignment, open or ended, as Q66 (`STAFF_ASSIGNMENT_EXISTS` with `current`;
  the open-only unique index is its backstop); `ADDED_IN_ERROR` voids an open or ended assignment as Q68 and Q70;
  `LOAN_RETURNED` is refused (validation, and a check constraint). The create holds `teamops.staff:<tenantId>`; suspend,
  reinstate and end take no lock. The list sorts by the definition's staff-role order, then the person's name. The end
  reasons reuse `MembershipEndReason`; the end's audit metadata reuses `MembershipEndAuditMetadata`. `STAFF_ASSIGNMENT_EXISTS`
  names the field `role` (players' `EXISTS` names `personId`): the clash is per role, so T5b's Add staff form shows it on the
  role it was asked for (review #151 R4).
- **S08-T3a:** `.ScopedBy(AssignmentScope.Team, "teamId")` (`RequiresScopeMetadata`) on Registry's `GET /teams/{teamId}`,
  `…/status-changes` and the four image endpoints (the route value is `teamId`, not D14's `"id"`) and on Team
  Operations' two route groups; the middleware sends the route's team as `AuthorizationRequest.Scope`. Startup rules:
  a scope's action is scopable by it, the route has the value, and an admin route with `{teamId}` whose action a team
  can grant declares the scope. `IScopeChainProvider.ExistsAsync` and `ScopeChains.ExistsAsync`; Registry's
  `TeamScopeChain` (no ancestors; exists = in the tenant and not archived; it resolves its context when asked, as the
  startup check makes every provider without a database). `team.read` and the team image actions are scopable by
  `TEAM`; `TEAM_MANAGER` grants Q65's actions (not `team_policy.read`, owner). Assigning at `TEAM`: `422
  AUTH_SCOPE_NOT_FOUND` on `scopeId` for an unknown, another tenant's or an archived team, and for every competition and
  contest until their modules provide them (owner, plan); `scopeId` required below the tenant. `AuthorizationMatrixTests`
  gains the team pass (D23): every team-scoped endpoint passes for its team's manager and is `403` for another team's,
  and every other admin and platform endpoint is `403` for a team-only member. Invitations, `me` and the context reads
  are T3b. Review #152 R1 (owner): a move ends the player's membership in another team, so the create also asks the
  evaluator for `player_membership.end` at that team (`403 AUTH_FORBIDDEN` otherwise): a team manager moves a player
  only from a team they also manage.
- **S08-T3b:** invitations take `roles: [{ code, scopeType, scopeId }]` beside `roleCodes` (exactly one of the two); each
  role is checked as when assigning (`AUTH_ROLE_NOT_ASSIGNABLE`; `422 AUTH_SCOPE_NOT_FOUND` on `roles[i].scopeId` for an
  unknown, another tenant's or an archived team); a team role may come alone and takes a seat. Stored per role in
  `identity.invitation_roles` (tenant-owned, RLS, append-only, with its place in the invitation); the migration copies
  each invitation's `role_codes` as tenant-wide roles and drops the column (tested down and up). Responses, the lookup
  and the audit metadata keep `roleCodes` and add `roles`. Accepting grants each role as invited, at a team archived
  since as well (owner, plan). `ActionDefinition.grantedToEveryMember` (tenant reads available while read-only only) on
  `tenant.capabilities.read`, `tenant.settings.read`, `sport.read` and `tenant.sport.read`, honoured by
  `HeldRoles.Allows` (any tenant role at any scope), so the evaluator and the capabilities agree; the actions catalogue
  gains the column. `me` lists each tenant's `assignments` (`roleCode`, `scopeType`, `scopeId`). Members' and
  invitations' `status` and `limit` documented in OpenAPI (S07 carry-over). One PR (owner, plan).
- **S08-T4a:** `ITeamMembers` (`GetPlayersAsync`, `GetStaffAsync` on a day, `GetHistoryAsync` newest first; void
  memberships left out) and `TeamMembershipChanged.V1`, raised by the membership or assignment as a domain event and
  written to the `teamops` outbox in the same save. Owner (plan): `change` adds `VOIDED` for an end as `ADDED_IN_ERROR`
  (open or ended), so S09's rosters drop a void membership; an update that changes nothing publishes nothing. T4 is two
  PRs; T4b brings `SearchAsync`, the candidate searches and the person reads.
- **S08-T4b:** `IPeopleDirectory.SearchAsync` shares the directory's matching (`PeopleSearch`). The candidate searches
  (`player_membership.candidates`, `staff_assignment.candidates`, granted with the create actions, not available while
  read-only) need `q` (1–100 characters); `role` is optional, a `staff_roles` code of the team's variant (`422
  STAFF_ASSIGNMENT_ROLE_UNKNOWN` otherwise). Candidates show their open memberships (players) or assignments (staff) in
  the variant. The person reads reuse `player_membership.read` and `staff_assignment.read` without a team scope, so they
  are tenant-wide only; an unknown person is `404 PLAYER_MEMBERSHIP_PERSON_NOT_FOUND` or
  `STAFF_ASSIGNMENT_PERSON_NOT_FOUND` (owner, plan).
  The searches answer for a team of any status (a disbanded or archived team's create then refuses with
  `…_TEAM_UNAVAILABLE`); staff candidates' `isLoan` is null (staff have no loan flag). Review #155: each candidate has
  `profileStatus` (the athlete profile, or the staff profile holding the capability; a current add needs it `ACTIVE`),
  the answer has `hasMore` (more than 20 matched), and `past=true` drops the profile filter and keeps archived people
  for the add of a past membership, which only needs the person to exist (D3; owner, Q1). OpenAPI marks `q` required
  text of 1–100 characters (`DocumentsQueryText`).
- **S08-T5 plan (owner, 2026-12-11):** T5a is three PRs: T5a1 the Players tab (members, past players, suspend,
  reinstate, end) and the dialogs' focus fix; T5a2 Add player and Edit (the conflict and number choices); T5a3
  quick-create (D19). The player candidates gain `primaryPosition` (the athlete profile's), so Add player starts from
  it for a team manager too, who can't read people (D8, Q65; T5a2). Add player offers a past membership ("They no
  longer play here": end date and reason, candidates with `past=true`; T5a2).
- **S08-T5a1:** the team page's **Players** tab (`player_membership.read`): current and past players, row menus by
  status (suspend, reinstate, end; **Mark as added in error** for a past membership, Q70), each with the version the
  list showed. "Added in error" asks for no last day (the API's default, today, is kept but makes no one a member).
  The carried-over focus fix is `useReturnFocus` in `ActionDialog` and `CommandDialog`: the focused element when the
  dialog opened, or the trigger of the menu it was in (a menu item leaves the page with its menu). The team manager sees the tab once T5d reads the team's
  capabilities.
- **S08-T5a2:** player candidates gain `primaryPosition` (the athlete profile's, through `GetRoleProfilesAsync`; a
  retired profile's too; null for staff and without a profile). **Add player** is a page
  (`teams/{teamId}/players/new`), not a dialog: the search, the fields and the choices fit a phone better. The choices
  follow the server's refusals (the candidate list already names each person's current teams): an open
  `PLAYER_MEMBERSHIP_CONFLICT` offers **End it and add here** (`endCurrent`; its end reasons leave out
  `ADDED_IN_ERROR`, Q68), a `403` on it says the user can't change that team's players; `EXISTS`, an ended membership in
  the way and any clash of a past membership are explained. A taken number is said on the field from `heldBy`, with
  **Use it anyway** (`shirtNumberReviewed`) under `WARN`; the web doesn't read the team rules, it answers the code. A
  move chosen is kept when the number is then refused. **Edit** (D9) is in an open member's menu; a clashing first day is
  said on the field. A save returns to the Players tab without an announcement of its own (the list shows the change).
  Review #157: a move is dropped when the loan flag changes, and when the server answers
  `PLAYER_MEMBERSHIP_END_CURRENT_INVALID` (that membership ended meanwhile, or no longer clashes: said in words, the
  next save adds without it); a move chosen is said in its section ("Chosen: that membership ends on …"); after a `403`
  **End it and add here** is disabled; a disbanded or archived team's Add player records past players only (D3).
- **S08-T5a3:** quick-create (D19) on Add player: `RecordSearchField` gains a `footer` with the text searched, which
  offers "Add “…” as a new person" to holders of `person.create` and `athlete_profile.create`, for a current membership
  only (owner, plan Q1). Add person's steps are `AddPersonFlow` (`people/new/add-person-flow.tsx`), shared by Add person
  and quick-create, which opens it with the search text split into first and last name (the last word). Then the
  athlete profile for the team's variant (primary position and dominant side only, plan Q2), then the membership form
  with the person chosen. The stages are kept in the page, not the URL (plan Q3). A failed profile keeps the person and
  says what is left (their page, **Try again**). A concurrency conflict or `PERSON_ATHLETE_PROFILE_EXISTS` reads the person
  again: with an open profile for the variant (an answer lost on the way, or someone else added it) the step goes on to
  the membership, otherwise the retry sends the current version (pre-review). **Back to the search** keeps the text
  searched (`RecordSearchField` `initialSearch`), and the membership step's words about the person quick-created go once
  another person is chosen (review #158). No backend change.
- **S08-T5b plan (owner, 2026-12-11):** T5b is two PRs: T5b1 the Staff tab (current and past staff, suspend,
  reinstate, end, added in error; the end form shared with Players) and T5b2 **Add staff** (a page: the role first,
  candidates holding it; a registrar can widen the search to anyone with a staff role in the sport, and
  `STAFF_ASSIGNMENT_CAPABILITY_REQUIRED` offers **Add capability**, the person's capability dialog with the role filled
  in, then the save again; a past assignment, "They no longer work here", as Add player).
- **S08-T5b1:** the team page's **Staff** tab (`staff_assignment.read`), after Players: current staff in the API's
  order (the definition's staff-role order, then name), one row per role a person holds, and **Past staff** (role, days
  served, why it ended); row menus by status (suspend, reinstate, end; **Mark as added in error** for a past
  assignment, Q70) with the version the list showed, no Edit (D13). The end form is `end-dialog.tsx`, shared with
  Players (words per record; staff leave out `LOAN_RETURNED`, which the API refuses). Dialogs name the person with the
  role ("Suspend: Charles Mwesigwa (Head coach)"). No backend change.
- **S08-T5b2:** **Add staff** is a page (`teams/{teamId}/staff/new`), linked from the Staff tab for holders of
  `staff_assignment.create` and `.candidates`. The role comes first (the definition's `staff_roles`, in its order); the
  search waits for it and asks `staff-candidates?role=`. Holders of `person.read`, `staff_profile.create` and
  `staff_profile.update` (a registrar or an admin, not the team manager; owner, plan default 1) may widen the search to
  anyone with a staff role in the sport (no `role`), and on `STAFF_ASSIGNMENT_CAPABILITY_REQUIRED` get **Add
  capability**: the person is read again, the capability dialog opens with the role added to their active staff profile
  (or a new profile holding it), and the save is sent again once it is saved (default 2). A staff profile that isn't
  active is explained with a link to the person's page, not changed (default 3); a team manager is told to ask someone
  who manages people. A candidate whose person or staff profile isn't active can't be chosen for a current assignment.
  A changed role keeps the person chosen; the server decides (default 4). `STAFF_ASSIGNMENT_EXISTS` is said on the role
  with the assignment in the way. A past assignment ("They no longer work here") searches with `past=true`, takes its
  last day, reason (without "Loan returned" and "Added in error") and note; a disbanded or archived team records past
  staff only. `CapabilityDialog` gains `addRole`. Inside Add staff's `<form>`, the dialog sits in a wrapper that stops
  its submit event: through React's tree it would also submit the enclosing form, portal or not (pre-review). The **Add
  capability** button stays mounted beside it, so the focus goes back to it when the dialog closes; once the capability
  is saved, the page says so while the save that follows runs, and a refusal of that save takes the focus (review #160
  R2). The role select says it is reading the roles until the definition is read (R5). No backend change.
- **S08-T5c:** the person page's **Teams & history** tab (after Roles, `?tab=teams`), for holders of
  `player_membership.read` or `staff_assignment.read`: **As a player** and **As staff** (owner, plan), each with its own
  read and answer, newest first; the team named on the record's first day with its category (a link with `team.read`) and its sport, the
  days, position and number or role from the definition, status, "On loan" and the end reason. A record added in error
  stays listed, marked "Added in error" with its days struck through (owner, plan). Settings → **Team rules**
  (`settings/team-rules`, `team_policy.read`; editable with `team_policy.update`): both rules as explained radio
  choices, sent whole with `If-Match` (0 for the defaults), a conflict offering **Reload**. One PR (owner, plan). No
  backend change.
- **S08-T5d plan (owner, 2026-12-12):** T5d is two PRs: T5d1 the team-only shell (a team's pages decide with the team's
  capabilities, My teams, the overview's scoped roles) and T5d2 Members & roles with team scopes (assigning, inviting
  and showing **Team manager — {team}**).
- **S08-T5d1:** `teams/[teamId]/layout.tsx` reads the capabilities with `scopeType=TEAM&scopeId=` (for every user: the
  server's rule is the only one, owner, plan) and hands them down (`ScopedCapabilitiesProvider`), so `can` and
  `unavailable` on a team's pages are the team's; `canTenantWide` keeps the tenant-wide answer for links that leave the
  team (the back link to Teams). A team ID that isn't a UUID is "Page not found" (the capabilities' `400`). **My teams**
  lists the teams of `me`'s `TEAM` assignments, named by `GET /teams/{teamId}` under the team page's query key with the
  category (review #162 R1: two teams of one club);
  `currentItem` picks the most specific entry. The overview names scoped roles with a link to the team. `me` fixtures in
  the Vitest tests gained `assignments`; the e2e `inviteMember` takes team roles. No backend change.
- **S08-T5d2:** Members & roles name team roles ("Team manager — Kisaasi Kestrels FC Senior Men", a link with
  `team.read`; no team read without it) for members and invitations (`roles`). Change roles and Invite gain **Roles for
  one team** (`team-roles-field.tsx`): a team found with `RecordSearchField` over `GET /teams?q=` (archived teams left out
  by the directory), the roles from the catalogue's `TEAM` roles, each removable; grants send `scopeType: TEAM` with `scopeId`
  in the same chain as tenant roles; invitations always send `roles`, a team role alone allowed, a refused role under
  where it is shown. `useTeamNames` (My teams and Members & roles); #161 R1's formatters moved to
  `teams/membership-words.ts`. No backend change. The invitee's accept page and the anonymous lookup naming the team
  (#153 R2's rest) are S08-T5d3 (owner, finish 2026-12-12).
- **S08-T5d3:** the anonymous lookup (`POST /api/account/v1/invitations/lookup`) names each scoped role:
  `roles[].scopeName` ("Kisaasi Kestrels FC Senior Men"; null tenant-wide or unnamed). Identity reads it through
  `ScopeChains.NamesAsync` over `IScopeChainProvider.GetNamesAsync` (BuildingBlocks), not a Registry reference (owner,
  plan 2026-12-12); Registry's `TeamScopeChain` names a team of any status with its current name and category
  (`TeamCategoryWords`, the words of the admin web's `lib/team-category.ts`). The accept page reads `roles`: "You're
  invited as Team manager for Kisaasi Kestrels FC Senior Men. The invitation is for … and works until …"; a team it
  can't name is "a team whose name isn't available".
- **S08-T6 plan (owner, 2026-12-12):** T6 is two PRs: T6a the DEMO seeder and T6b the slice demo e2e on Mannikin Sports
  Association and Whydah Schools Sports Circle, the D24 docs and the slice close.
- **S08-T6a:** `teamops.demo.memberships` (order 40) from `demo-memberships.json` in Team Operations: explicit entries
  per tenant (team slug, person's display name, days before the tenant's date, shirt number; a past membership's last day
  and reason; a staff role), not derived from demo-people.json's `club`, which stays a note. Display names are first and
  last name unless the people file gives one: review #165 Q1 (owner) gives Peter Ochieng Okot `displayName` "Peter Ochieng
  Okot" (`DemoPerson.DisplayName`, through `person.create`), so the demo's search for "Peter Ochieng" finds both Peters. Positions come from the athlete profiles. `ITeamDirectory.FindBySlugsAsync`
  answers the slugs (D15). Seeded records keep `source` `MANUAL` (the create handlers set it, as Registry's seeded records).
- **S08-T6b:** slice demo e2e `admin-teams-demo` on Mannikin Sports Association and Whydah Schools Sports Circle
  (`support/teamops.ts` for the scene's memberships and assignments). As built the server answers the membership in the
  way before a shirt number (T5a2), so the demo's order is: Peter Ochieng Okot with 9 → **End it and add here**
  ("Transferred out") → "John Ssekandi wears 9" → 15, the move kept (owner, plan 2026-12-12). Joan is invited in
  Members & roles and accepts by the emailed link (owner). The test names no sport: the head coach is the definition's
  first staff role and Florence Akurut's role its last (football's Performance analyst), so the Demo's Physiotherapist
  isn't shown by name (owner, review #166 R1). D24: data-conventions.md (effective-dated relationships
  as built; the as-built date column names), pilot-customer.md (S08's test tenants; the Under-17 Cup is the boys',
  Q60), glossary.md (a staff assignment is a person in a staff role), admin-app.md (the e2e).

**Slice review (2026-12-12).** All acceptance items are met on main (5789e78, #166; #167 updated PROGRESS.md's Now):
each item's evidence is named above and the tests exist. CI on #166's head (a6755b9) ran 4,567 backend tests and 50
e2e tests with `admin-teams-demo`, all passing; CI on the merge commit is green (backend, web, e2e, contracts, infra).
(The builder's container has no .NET SDK, so nothing was run locally.) The RLS exception list is unchanged
(`outbox_messages`, `tenant_domains`); each new table (`teamops.player_memberships`, `staff_assignments`, both status
histories, `team_policies`; `identity.invitation_roles`) has its RLS policy in its migration and an isolation sample,
and both status histories are append-only. Team Operations references only the Contracts of Registry, Sports
Configuration and Tenancy, and `ModuleDependencyTests` now checks modules.md's arrows. No `IgnoreQueryFilters`, no
clock call outside `TimeProvider`, no row deleted (a mistake is voided with `ADDED_IN_ERROR`, Q68, Q70), no sport word
in generic code (`SportLiteralTests`, the ESLint rule; a search of Team Operations, Identity and the admin app found
only a comment in `web/apps/admin/lib/rulesets.ts` that names positions as an example). No new dependency (.NET and EF
Core patch updates only); no ADR changed. D1–D24 are built, with the agreed deviations in PROGRESS.md (S08-T1a …
T6b). The owner's manual demo is not recorded. Drift found, none of it a code change: none beyond the comment above.
S09's spec is written (docs/build/slices/S09-competitions-editions.md, Q73–Q78); the items whose trigger is S09 are in
its "Carried over from S08", the rest keep their triggers in PROGRESS.md. Run in the builder's session at the owner's
request (the reviewer's role, as the S06 and S07 slice reviews were).
