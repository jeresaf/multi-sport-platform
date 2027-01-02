# Authorization, actions, roles and entitlements

Decision: ADR-0005. This document defines the vocabulary and the first catalogue.

## One catalogue: action codes

An **action code** names a business operation: lowercase, dotted, `<resource>.<verb>` or
`<resource>.<sub>.<verb>`. Examples: `person.create`, `contest.start`, `timeline.event.record`,
`result.approve`.

Every state-changing endpoint/handler declares exactly one action code. Admin read endpoints declare a read
action (e.g. `person.read`, `person.read_private`). Public read endpoints declare none.

Each action is declared once in code (e.g. a static registry class per module with attributes/metadata):

| Field | Meaning |
|---|---|
| `code` | `person.create` |
| `module` | Registry |
| `description` | Human description shown in role editors and docs |
| `scope` | `PLATFORM`, `TENANT` or `ACCOUNT` (the caller's own account, S03 D2) |
| `scopable_by` | Which assignment scopes can grant it: `TENANT`, `COMPETITION`, `TEAM`, `CONTEST` |
| `audit` | `NONE`, `REQUIRED`, `REQUIRED_WITH_REASON` |
| `entitlement` | Optional entitlement code that must be enabled (or quota checked) |
| `idempotent` | Whether an `Idempotency-Key` is required |
| `allows_anonymous` | Account actions only: a caller who is not signed in may perform it (sign-in, password reset, invitations) |
| `granted_to_every_member` | Tenant reads only (available while read-only): any role at any scope allows it (S08-T3b, Q61) |
| `since` | Slice/version introduced |

The catalogue is exported to `docs/generated/actions.md` and `contracts/actions.json` by the CLI; a CI test
fails if the export is stale or if any mapped endpoint lacks an action. This is how the owner's requirement —
"each action should be documented and added to the subscription model … keep track of all system actions as we
expand the system" — is met automatically.

## Decision formula

For every admin request:

```text
1. Access mode   (Tenancy)     FULL / READ_ONLY / BLOCKED  → TENANT_READ_ONLY / TENANT_BLOCKED
2. Entitlement   (Tenancy)     if the action names one     → ENTITLEMENT_REQUIRED / ENTITLEMENT_QUOTA_EXCEEDED
3. Permission    (Identity)    scoped role assignment      → AUTH_FORBIDDEN
4. Domain rules  (owning module, inside the handler)       → e.g. CONTEST_NOT_READY
```

Steps 1–3 run in the Host's authorization middleware (after routing, before the request body is bound) using the
endpoint's declared action; quota checks that need a count run inside the handler via `IEntitlements.CheckQuota` in
the same transaction as the create.

**Pipeline as built (S02-T3a, D8; S03-T2a):** forwarded host (S02-T3b, trusted proxies only) → request logging and
correlation → routing → **actor** (authentication with the session cookie, then `ActorContext` from the principal's
`sub`; the anonymous actor otherwise, including a principal without a GUID `sub`) → **audit** → **CSRF** (a
state-changing request to `/api/account`, `/api/admin` or `/api/platform` without `X-CSRF: 1` → `403
AUTH_CSRF_REQUIRED`) → **tenant resolution** (docs/architecture/multi-tenancy.md) → **authorization** (401, then step
1, then the evaluator) → endpoint. Audit runs before
tenant resolution and authorization, so a refused tenant (`AUTH_TENANT_FORBIDDEN`, `TENANT_BLOCKED`) or a denied
action on an audited endpoint is audited as `DENIED`, with the tenant when one was resolved
(docs/architecture/events-and-jobs.md, "Audit as built"). `SportsPlatformApp.UsePipeline` is the single place the
order is written.

**401 vs 403 (S03 D4).** A caller who is not signed in gets `401 AUTH_UNAUTHENTICATED` on any action that doesn't
allow anonymous callers: tenant resolution answers it before looking at `X-Tenant-Id`, authorization for every other
action. `403` means signed in but not allowed (`AUTH_FORBIDDEN`, `AUTH_TENANT_FORBIDDEN`, access mode) or a missing
CSRF header. Public endpoints are anonymous and need neither.

**Account actions (S03 D1, D2).** Under `/api/account/v1` only, never public: the caller's own account (sign-in and
sign-out, `me`, passwords, invitation acceptance). The evaluator (`IdentityAuthorizationEvaluator`, D10) allows them
to every signed-in user; those marked `allowsAnonymous` also to anonymous callers. They have no tenant and no step 1.

**The context every member reads (S08-T3b, D14, Q61).** `tenant.capabilities.read`, `tenant.settings.read`,
`sport.read` and `tenant.sport.read` are marked `grantedToEveryMember`: an active member holding any tenant role, at
any scope, may perform them, so a member whose only roles are at teams gets the shell, the settings, the sport's
words and their capabilities. `format.read` and `ruleset.read` carry the flag too (S09-T1b, D14: global
configuration, as `sport.read`), so a member whose only roles are at a competition reads the formats and rules
templates the edition wizard offers and its rules amendments need. The evaluator and the capabilities decide it with
the same rule (`HeldRoles.Allows`); a member without any role, a suspended one and a platform role get none of it.
Only a tenant read available while read-only may carry the flag (a rule in `ActionDefinition`). Every other
tenant-wide read (`GET /people`, the members) stays `403`. `GET /api/account/v1/me` lists, for each tenant,
`assignments: [{ roleCode, scopeType, scopeId }]` beside the role codes, so the admin app finds a team manager's
teams.

**Platform actions (S03-T3).** The evaluator allows a platform action when the user holds an unrevoked platform role
(`identity.platform_role_assignments`) that includes it, read per request (no claims cache). Platform roles grant no
tenant actions.

**Tenant actions (S03-T4a, D10).** The evaluator allows a tenant action when the user has an `ACTIVE` membership
(`identity.tenant_memberships`) in the request's tenant and an unrevoked role assignment (`identity.role_assignments`)
such that: the role includes the action; the assignment's scope type is in the action's `scopable_by` (so a
competition-scoped `COMPETITION_MANAGER` gets no `TENANT`-only action, #45 N1); and the scope is the tenant
(`TENANT`, no scope ID) or appears in the scope chain of the request's resource (`AuthorizationRequest.Scope`): the
resource itself plus what its module's `IScopeChainProvider` returns above it (Registry provides `TEAM` from S08-T3a,
Competitions `COMPETITION` from S09-T1b, Match Operations `CONTEST` from S11-T2b1; `ScopeChains` holds them, one per resource type, checked when the Host
starts).

**The scope in requests (S08-T3a, D14).** An endpoint that works on one resource names where its ID comes from:
`.RequireAction(action).ScopedBy(AssignmentScope.Team, "teamId")` (endpoint metadata, also on a route group). The
middleware reads that route value as a UUID and sends it as `AuthorizationRequest.Scope` (scoped routes constrain it to
a UUID; one that isn't fails closed as `404 PLATFORM_ROUTE_NOT_FOUND`). The Host refuses to start when a scope's action
isn't `scopableBy` it, when the route lacks the value, or when an admin route with `{teamId}` has an action scopable by
`TEAM` without `.ScopedBy` (so a team's endpoint can't leave its team manager out by mistake). Scoped by `TEAM`:
`GET /api/admin/v1/teams/{teamId}`, `…/status-changes`, the logo and badge endpoints, and everything under
`…/teams/{teamId}/player-memberships` and `…/staff-assignments`. The directory (`GET /teams`) names no team, so it stays
tenant-wide. A team has nothing above it yet: its chain is the team. The same rules hold for `COMPETITION` with
`{competitionId}` (S09 D15) and `CONTEST` with `{contestId}` (S11-T2b1): `GET /api/admin/v1/contests/{contestId}`.
Memberships and roles are read on every request under the request's tenant (RLS), so a removed or suspended
membership, or a revoked last role, is refused on the next request. A request whose tenant isn't the scope's tenant
is refused (fail closed). Only users hold roles; the system and anonymous actors get no tenant action.

**Members and owners (S03-T4b).** `/api/admin/v1/members` lists the tenant's members and changes them
(`membership.read`, `membership.suspend|restore|remove`, `role.assign|revoke`; owner and admin, and `VIEWER` reads).
Two rules that the handlers check after authorization:
- Only an active `TENANT_OWNER` grants or revokes `TENANT_OWNER`, or suspends, restores or removes an owner; anyone
  else gets `403 AUTH_OWNER_REQUIRED` (owner, S03-T4). The system actor (seeds) passes.
- A tenant keeps at least one active owner (D17): suspending, removing or revoking the owner role of the only `ACTIVE`
  membership holding an unrevoked tenant-wide `TENANT_OWNER` is `409 AUTH_LAST_OWNER`. Suspended owners don't count.
  The change holds a per-tenant transaction lock (`pg_advisory_xact_lock`) while it counts the other owners and saves,
  so two owners removing each other at once can't both succeed.
Assigning (S08-T3a, D14): `POST …/members/{id}/roles` takes `scopeType` (`TENANT` by default, without `scopeId`) and,
below the tenant, `scopeId` (required: `400 VALIDATION_INVALID_REQUEST`). A role that can't be held at that scope type
(only `TEAM_MANAGER` is held at `TEAM`; `TEAM_MANAGER` isn't held tenant-wide; `COMPETITION_MANAGER`,
`RESULTS_OFFICER`, `SCORER` and `DATA_ENTRY` are held at `COMPETITION`; `SCORER` at `CONTEST` too), an unknown role or a platform role is
`400 AUTH_ROLE_NOT_ASSIGNABLE`. Identity then asks the scope type's provider (`IScopeChainProvider.ExistsAsync`): a
team or (S09-T1b) competition that isn't in the tenant or is `ARCHIVED` is `422 AUTH_SCOPE_NOT_FOUND` on `scopeId`,
and so is (S11-T2b1, D1) a contest that is a draft, over or off (`ENDED`, `CLOSED`, `ABANDONED`, `CANCELLED`), or of an
archived competition. A role held tenant-wide and at a team are two
assignments. A team manager keeps the assignment if the team is archived later; Registry refuses changes to an archived
team, and the memberships' own rules apply. The same holds for a competition and Competitions' rules.

**Invitations (S03-T4c, D12).** `/api/admin/v1/invitations` invites a person by email with roles
(`membership.invite`), lists and reads invitations (`membership.read`) and revokes them (`invitation.revoke`); owner
and admin invite and revoke, `VIEWER` reads. Only an owner (or the system actor) invites with `TENANT_OWNER`, or
revokes or replaces a pending invitation that carries it, the platform's included (`AUTH_OWNER_REQUIRED`). The platform console invites a tenant's owner with `tenant.owner.invite` (`PLATFORM_ADMIN`,
`POST /api/platform/v1/tenants/{tenantId}/owner-invitations`, under the route's tenant). A person who is already a
member (active or suspended) is `409 AUTH_ALREADY_MEMBER`; a new invitation to an email with a pending one revokes the
older one. Suspending or removing a member revokes the pending, unexpired invitations they sent, in the same save (Q20,
S03-T5b; docs/domain/state-machines.md), and revoking a role revokes those with roles they can no longer give. An invitation
whose inviter may no longer give its roles doesn't work (owner, 2026-12-30).
Scoped invitations (S08-T3b, D14, Q61): the body takes either `roleCodes` (each tenant-wide, as before) or `roles: [{
code, scopeType, scopeId }]` (`scopeType` `TENANT` by default), exactly one of the two. Each role is checked as when
assigning: one that can't be held at its scope is `400 AUTH_ROLE_NOT_ASSIGNABLE` on `roles[i].code` (or `roleCodes[i]`;
#153 review, owner), and a team or (S09-T1b) competition that isn't in the tenant or is `ARCHIVED`, or a contest that takes no role (above), is `422
AUTH_SCOPE_NOT_FOUND` on that role's `roles[i].scopeId`. An invitation may carry a team, competition or contest role alone, and
it takes a staff user's seat as any other. Each role is stored with its scope (`identity.invitation_roles`,
append-only); the responses, the invitee's lookup and the audit metadata keep `roleCodes` and add `roles`. Accepting
grants each role as invited, at a team or competition archived since the invitation as well, as an assignment stays
when its scope is archived later (owner, S08-T3b); so too at a contest that is over or off since.

**Authorization matrix (S03-T5b).** `AuthorizationMatrixTests` reads the app's endpoints and, for every admin and
platform endpoint with an action, checks that a user holding every other role of the action's scope gets
`403 AUTH_FORBIDDEN` from the evaluator, and that a user holding a granting role passes authorization. A new endpoint is
covered without editing the test; one whose action no role grants, or with a route parameter the test can't fill,
fails it.

**Ending sessions (S03 D5, T2b).** Sessions are not stored on the server; a password change or reset changes the
user's security stamp, and every other session fails its next stamp check (at most 5 minutes later) with `401`. A
change renews the caller's own cookie; a reset ends every session. Wrong current passwords on a change count toward
the sign-in lockout (owner, T2b); a reset clears the lockout.

**Step 1 as built:** for a TENANT-scope action, `ITenantAccess.CheckAdminAccessAsync` on the resolved tenant:
`ACTIVE` → its current subscription period decides (S04-T2b, D8): `ACTIVE`, `EXPIRING` or `GRACE` → `FULL`; expired,
cancelled, scheduled only or none → `READ_ONLY`, where actions marked `availableWhenReadOnly` (every tenant read, a
startup rule) pass and every other tenant action is `TENANT_READ_ONLY` (state-machines.md, "How `READ_ONLY` is
applied"); `PROVISIONING` → `FULL` when `ITenantSetupAccess` (Identity) says the actor
holds `TENANT_OWNER` or `TENANT_ADMIN` tenant-wide, else `TENANT_PROVISIONING`; `SUSPENDED`, `ARCHIVED` → `BLOCKED` →
`TENANT_BLOCKED`, except for actions marked `availableWhenBlocked`, which pass to the evaluator (S03 D11). Only
`TENANT_OWNER` holds such an action (`tenant.access.read`), so an admin asking for it gets `AUTH_FORBIDDEN`. No resolved
tenant fails closed with `AUTH_TENANT_FORBIDDEN`. Platform actions have no step 1: platform staff work on blocked
tenants (restore, unarchive).

**Step 2 as built (S04-T3a2, D10):** after step 1 and before the evaluator, for a TENANT-scope action that names an
entitlement (`ActionDefinition.Entitlement`, a code the startup check `EntitlementRules` requires to be declared): a
`BOOLEAN` or `LEVEL` entitlement → `IEntitlements.CanUseAsync` (on, or any level; a handler that needs a particular
level checks it) or `403 ENTITLEMENT_REQUIRED`, whose `detail` names the entitlement; a `QUOTA` passes, and the handler
that creates the item counts it (`CheckQuotaAsync`, D12). So refusals come in the order `TENANT_*` →
`ENTITLEMENT_REQUIRED` → `AUTH_FORBIDDEN`: a permission without the entitlement and an entitlement without the
permission are both refused. A denied step 2 is audited like any denial. Platform and account actions have no step 2.
OpenAPI lists `ENTITLEMENT_REQUIRED` on the endpoints whose action names a boolean or level entitlement (none before
S05). Step 3 is `IAuthorizationEvaluator` (Identity).

## Roles and scopes

A **role** = set of action codes. A **role assignment** = (membership, role, scope type, scope id).

| Scope type | Example | Grants actions on |
|---|---|---|
| `TENANT` | Tenant admin | everything in the tenant the role allows |
| `COMPETITION` | Competition manager for "Metro Football League" | that competition, its editions, registrations, rosters, fixtures, contests |
| `TEAM` | Team manager for "Ntinda Swifts FC Senior Men" | that team's profile, memberships, staff, its rosters and lineups |
| `CONTEST` | Scorer for one match | that contest's live operations |

Owning modules implement `IScopeChainProvider` in their Contracts: given a resource (e.g. contest ID) they return
its chain (`contest → competition → tenant`; not the participating teams, S11 D1). The evaluator grants an
action if any assignment's scope appears in the chain and the role includes the action. As built: the providers live
in their module (`Features/…`), not in Contracts, since no other module calls them directly; the interface is
in BuildingBlocks (`GetAncestorsAsync`, `ExistsAsync` for assigning, S08-T3a, and `GetNamesAsync`, S08-T5d3, through
`ScopeChains.NamesAsync`); Registry's `TeamScopeChain` is the first provider (no ancestors; a team exists when it is
in the tenant and not archived; a team of any status is named with its current name and category, "Kisaasi Kestrels
FC Senior Men"). Competitions' `CompetitionScopeChain` is the second (S09-T1b, D17): no ancestors (a governing
organisation doesn't grant its competitions' actions); a competition exists when it is in the tenant and not
archived (an inactive one takes roles); a competition of any status is named with its name ("Metro Football
League"). An archived team's or competition's members keep their assignments; the owning module's rules refuse
changes to it. The anonymous invitation lookup names each scoped role that way (`roles[].scopeName`, null for a
tenant-wide role or a scope its module can't name), so Identity names teams, competitions and contests without
referencing their modules. Match Operations' `ContestScopeChain` is the third (S11-T2b1, D1): above a published contest is
its competition, and not its teams, since a team manager's actions would then reach the opponent's side; a draft has nothing
above it and no name. A role can be assigned at a published contest that isn't over or off, in a competition that isn't
archived, and stays when it ends. A published contest of any status is named by its sides, as on its day, and that day:
"Kisaasi Kestrels FC v Nakawa Nomads FC, 6 February 2027", or "Winner of Semi finals, pairing 1" for a side not known yet.

### System roles (defined in code; tenant-custom roles later)

**As built (S03-T3, D9):** Identity's `IdentityRoles` defines each role: its code, the scopes it can be assigned at
("typical scope" below) and its action codes. The Host refuses to start if a role grants an undeclared action, an
action of the other scope (tenant roles only `TENANT` actions, platform roles only `PLATFORM` actions), or a tenant
action that none of the role's assignment scopes can grant (an action's `scopable_by`). Each slice that adds actions
adds them to the roles. `export-catalogues` writes the result to `docs/generated/roles.md`, the authority on who can
do what; the table below is the intent. Owner (S03-T3): every role assigned tenant-wide reads the tenant settings,
only `TENANT_OWNER` and `TENANT_ADMIN` change them; `TEAM_MANAGER` (team scope only) gets no tenant-wide actions. The
sport definitions follow the settings (S05-T1b2): every role holding `tenant.settings.read` also holds `sport.read`
(`GET /api/admin/v1/sports`, `…/sports/{variant}`; available while read-only; audit `NONE`, global configuration), and
the formats go with them (S05-T3a): `format.read` (`GET /api/admin/v1/formats`, `…/formats/{code}`), same roles and
rules, and so do the ruleset templates (S05-T4a): `ruleset.read` (`GET /api/admin/v1/ruleset-templates`,
`…/ruleset-templates/{code}`; T4b adds the preview). Which variants the tenant has enabled goes with them too
(S05-T5a2): `tenant.sport.read` (`GET /api/admin/v1/tenant/sports`; same roles; available while read-only; audit
`NONE`), with the sport quota's usage in the answer only for those who also hold `tenant.subscription.read`.
`TENANT_OWNER` and `TENANT_ADMIN` enable and disable variants: `tenant.sport.enable` (audit `REQUIRED`; names
`MAX_ENABLED_SPORTS`) and `tenant.sport.disable` (`REQUIRED_WITH_REASON`).

People (S06-T1b, D21): `person.read` (`GET /api/admin/v1/people`, `…/people/{id}`, `…/people/{id}/status-changes`;
available while read-only; audit `NONE`) for `TENANT_OWNER`, `TENANT_ADMIN`, `REGISTRAR`, `COMPETITION_MANAGER`,
`RESULTS_OFFICER`, `DATA_ENTRY` and `VIEWER`. It answers `INTERNAL` and `PUBLIC` fields: the birth year, `isMinor` (true unless the person is known to be an adult) and
`ageStatus`, never the date of birth. `person.read_private` (`GET …/people/{id}/private`; available while read-only;
audit `REQUIRED`, one entry per read naming the person by ID, no metadata) for `TENANT_OWNER`, `TENANT_ADMIN` and
`REGISTRAR`. `SCORER` and `TEAM_MANAGER` hold neither (a team manager reads their team's players through the team, Q65). `person.duplicate_check` (`POST
…/people/duplicate-check`, S06-T2a; audit `NONE`; not available while read-only) for `TENANT_OWNER`, `TENANT_ADMIN` and
`REGISTRAR`: it is its own action because the check saves nothing, and every request of an audited action gets an
audit entry (`person.create` is audited). Its evidence can confirm a date of birth the caller guessed, so it declares
`grantedWith: person.read_private`: a startup rule (`RoleRules`) refuses a role that grants it without the private
read (Q42). `person.create` (`POST …/people`, S06-T2b; audit `REQUIRED`, with the override reason; not available while
read-only) for `TENANT_OWNER`, `TENANT_ADMIN` and `REGISTRAR`; it needs the check's token, so it declares
`grantedWith: person.duplicate_check` (a role granting create also grants the check, and so the private read).
`person.update` (`PUT …/people/{id}`, S06-T3a; audit `REQUIRED`, with the override reason when the check found people;
`grantedWith: person.duplicate_check, person.read`) and the lifecycle actions (`POST …/people/{id}/…`;
`grantedWith: person.read`): `person.deactivate` and `person.reactivate` (audit `REQUIRED`, optional reason), `person.archive`,
`person.unarchive` and `person.mark_deceased` (`REQUIRED_WITH_REASON`), all for `TENANT_OWNER`, `TENANT_ADMIN` and
`REGISTRAR`, none available while read-only. Aliases and identifiers (S06-T3b): `person.alias.add`, `person.external_id.add`,
`person.external_id.end` (audit `REQUIRED`) and `person.alias.remove` (`REQUIRED_WITH_REASON`). Athlete profiles (S06-T4a,
D12): `athlete_profile.create`, `athlete_profile.update` (audit `REQUIRED`) and `athlete_profile.status.change`
(`REQUIRED_WITH_REASON`); staff profiles (S06-T4b1) the same: `staff_profile.create`, `staff_profile.update` and
`staff_profile.status.change`; official profiles (S06-T4b2) too: `official_profile.create`, `official_profile.update` and
`official_profile.status.change`. Photos (S06-T5b): `person.photo.set` (names `STORAGE_GB`) and `person.photo.remove`.
Guardian consents (S06-T6a, D14): `person.consent.record` (audit `REQUIRED`), `person.consent.withdraw`
(`REQUIRED_WITH_REASON`) and `person.consent_evidence.upload` (audit `REQUIRED`, names `STORAGE_GB`; D14's
`person.consent.evidence.upload` has four parts, which action codes don't allow: owner, S06-T6a). The public profile
(S06-T6b, D15): `person.public_profile.enable` and `person.public_profile.disable` (audit `REQUIRED`). All of these declare
`grantedWith: person.read` (they answer the person) and are held by `TENANT_OWNER`, `TENANT_ADMIN` and `REGISTRAR`;
none is available while read-only. The guardians' details and the evidence are read with `person.read_private`.
Venues (S07 D20; S07-T1a, T1b-1): `venue.read` (the directory, the record and its status history; audit `NONE`,
available while read-only) for every tenant-wide role that reads people (`SCORER` and `TEAM_MANAGER` aside);
`venue.duplicate_check` (audit `NONE`, `grantedWith: venue.read`), `venue.create` and `venue.update` (`PUT …/venues/{id}`;
audit `REQUIRED`, with the reason when the warning found venues; `grantedWith: venue.duplicate_check, venue.read`) and
`venue.status.change` (`POST …/venues/{id}/status`; `REQUIRED_WITH_REASON`, `grantedWith: venue.read`) for
`TENANT_OWNER`, `TENANT_ADMIN` and `REGISTRAR`, none available while read-only.
Organisations (S07 D20; S07-T2a, T2b-1): `organisation.read` (the record; audit `NONE`, available while read-only) for the
same roles as `venue.read`; `organisation.duplicate_check` (audit `NONE`, `grantedWith: organisation.read`) and
`organisation.create` (audit `REQUIRED`, with the reason when the warning found organisations; `grantedWith:
organisation.duplicate_check, organisation.read`), `organisation.update` (`PUT …/organisations/{id}`; audit
`REQUIRED`, granted as the create) and `organisation.status.change` (`POST …/organisations/{id}/status`;
`REQUIRED_WITH_REASON`, `grantedWith: organisation.read`) for `TENANT_OWNER`, `TENANT_ADMIN` and `REGISTRAR`. The
status history is read with `organisation.read`. The other organisation actions join with S07-T2c–T2d.
Teams (S07 D20; S07-T3a): `team.read` (the record; audit `NONE`, available while read-only) for the same roles as
`venue.read`; `team.duplicate_check` (audit `NONE`, `grantedWith: team.read`) and `team.create` (audit `REQUIRED`, with the
reason when the warning found teams; names `MAX_TEAMS`, checked under `registry.teams:<tenantId>`; `grantedWith:
team.duplicate_check, team.read`) for `TENANT_OWNER`, `TENANT_ADMIN` and `REGISTRAR`, not available while read-only.
`team.update` (audit `REQUIRED`, `grantedWith: team.duplicate_check, team.read`) and `team.status.change`
(`REQUIRED_WITH_REASON`, names `MAX_TEAMS` for reform and unarchive, `grantedWith: team.read`; S07-T3b-1) for the same
three roles; the status history and the directory (S07-T3b-2) are read with `team.read`. `team.read` is scopable by `TEAM` (S08-T3a), so `TEAM_MANAGER` reads its own team (the record and its
status history), not the directory. `team.rename` (audit `REQUIRED`, `grantedWith: team.duplicate_check, team.read`), `team.alias.add` (`REQUIRED`)
and `team.alias.remove` (`REQUIRED_WITH_REASON`; both `grantedWith: team.read`; S07-T3c) for the same three roles. The
identifier actions join with S07-T3d. Images (S07-T4b, D15): `organisation.logo.set`, `team.logo.set` and
`team.badge.set` (audit `REQUIRED`, name `STORAGE_GB`, checked as photos are) and `organisation.logo.remove`,
`team.logo.remove`, `team.badge.remove` (audit `REQUIRED`, any status), granted with the area's read, for the same
three roles. The four team image actions are scopable by `TEAM` (S08-T3a).

Competitions (S09 D14; S09-T1a): `competition.read` (the record, the directory and the status history; audit `NONE`,
available while read-only) for every tenant-wide role but `TEAM_MANAGER`: `TENANT_OWNER`, `TENANT_ADMIN`,
`COMPETITION_MANAGER`, `REGISTRAR`, `RESULTS_OFFICER`, `DATA_ENTRY`, `VIEWER` and `SCORER`. `competition.create`
(audit `REQUIRED`, scopable by `TENANT` only), `competition.update` (`REQUIRED`), `competition.status.change`
(`REQUIRED_WITH_REASON` for every move, owner on the plan) and `competition.logo.set` / `.logo.remove` (`REQUIRED`;
the set names `STORAGE_GB`, as a team image) for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER`, each
`grantedWith: competition.read` and not available while read-only. All but the create are scopable by `TENANT` and
`COMPETITION`, and their endpoints are scoped by the route's `competitionId`; roles are assigned at a competition from
S09-T1b. `COMPETITION_NAME_TAKEN`'s `heldBy` (the other competition's ID and name, both `PUBLIC`) is answered to a
competition-scoped manager too (owner, S09-T1b, review #169 Q1).
Editions (S09-T2b): `edition.read` (audit `NONE`, available while read-only) for every role holding
`competition.read`; `edition.create` (audit `REQUIRED`, entitlement `MAX_ACTIVE_EDITIONS`) and `edition.update`
(`REQUIRED`) for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER`, `grantedWith: edition.read`. All three are
scopable by `TENANT` and `COMPETITION` and scoped by the route's `competitionId`. S09-T2c adds
`edition.registration.open`, `edition.registration.close` (audit `REQUIRED`), `edition.cancel` and
`edition.rules.amend` (`REQUIRED_WITH_REASON`) for the same roles, scopes and `grantedWith`; `edition.read` also reads
the rules versions (`GET …/editions/{editionId}/rules`). S10-T4a adds `edition.quick_create`, as `edition.create` (audit,
entitlement, roles, scopes and `grantedWith`): the quick match's edition, whose teams it enters and whose contest it draws,
publishes and starts, without those steps' own actions. S10-T4b: `edition.team_candidates` (audit `NONE`, the same roles and
scopes, granted with `edition.quick_create`) searches the teams of the competition's sport, since a competition-scoped manager
holds no `team.read` for the directory.
Registrations (S09-T3a): `registration.read` (audit `NONE`, available while read-only) for every role holding
`competition.read`; `registration.enter`, `.approve`, `.waitlist`, `.withdraw` (audit `REQUIRED`) and `.reject`,
`.disqualify` (`REQUIRED_WITH_REASON`) for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER`, `grantedWith:
registration.read`, scopable by `TENANT` and `COMPETITION` and scoped by the route's `competitionId` (the competition's
door, D15). S09-T3b, the team's door: `registration.create` and `.submit` (audit `REQUIRED`, `grantedWith:
registration.read`) are scopable by `TENANT` and `TEAM`; `registration.read` and `.withdraw` are also scopable by `TEAM`.
`TEAM_MANAGER` holds `registration.read`, `.create`, `.submit` and `.withdraw` at its team, never a decision; `TENANT_OWNER`,
`TENANT_ADMIN` and `COMPETITION_MANAGER` hold `.create` and `.submit` too (tenant-wide, so they may apply for any team;
a competition-scoped manager can't, since neither is scopable by `COMPETITION`). `registration.candidates` (audit `NONE`,
`TENANT` and `COMPETITION`, granted with `registration.enter`) is the direct entry's team search, so typing doesn't
write an audit entry per request.
Rosters (S09-T4a1, D15): `roster.read` (audit `NONE`, available while read-only) for every role holding
`competition.read` and for `TEAM_MANAGER`; `roster.entry.add`, `.update` (audit `REQUIRED`) and `.remove`
(`REQUIRED_WITH_REASON`) and `roster.candidates` (audit `NONE`, granted with `roster.entry.add`) for `TENANT_OWNER`,
`TENANT_ADMIN`, `COMPETITION_MANAGER` and `TEAM_MANAGER`. All are scopable by `TENANT`, `COMPETITION` and `TEAM`: the
competition's door (`…/editions/{editionId}/rosters…`) is scoped by the route's `competitionId`, the team's
(`/teams/{teamId}/rosters/{rosterId}…`) by its `teamId`, and a roster of another team is `404 ROSTER_NOT_FOUND` there.
S09-T4a2: `roster.submit` (audit `REQUIRED`, scopable by `TENANT`, `COMPETITION` and `TEAM`, on both doors) for the same
four roles; `roster.approve`, `roster.lock` (`REQUIRED`), `roster.return` and `roster.reopen` (`REQUIRED_WITH_REASON`;
return's notes are its reason) for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER` only, scopable by `TENANT`
and `COMPETITION`, on the competition's door: the team's side builds and submits, never decides (Q65's spirit).
S09-T4b1: `roster.eligibility.recheck` (audit `NONE`: it decides nothing, it records computed facts with their time;
scopable by `TENANT`, `COMPETITION` and `TEAM`, on both doors) with the entry changes, so for `TENANT_OWNER`,
`TENANT_ADMIN`, `COMPETITION_MANAGER` and `TEAM_MANAGER`. S09-T4b2: `roster.eligibility.override`
(`REQUIRED_WITH_REASON`, scopable by `TENANT` and `COMPETITION`, on the competition's door) with the roster decisions, so
for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER`. S09-T4c: `edition.rosters.lock` (lock all; `REQUIRED`,
scopable by `TENANT` and `COMPETITION`, on the competition's door) with the roster decisions, for the same three roles.

Structure (S09-T5a, D13): `stage.read` (audit `NONE`, available while read-only, scopable by `TENANT` and
`COMPETITION`) for every role holding `competition.read`; `stage.draw.run` (`REQUIRED`) and `stage.draw.override`
(`REQUIRED_WITH_REASON`), both granted with `stage.read`, for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER`.
S09-T5b: `stage.publish` (`REQUIRED`) and `stage.reopen` (`REQUIRED_WITH_REASON`), granted with `stage.read`, and
`edition.start` (`REQUIRED`, granted with `edition.read`), all scopable by `TENANT` and `COMPETITION`, for the same three
roles.

Fixtures (S10 D18; S10-T1b1): `fixture.generate` (audit `REQUIRED`, scopable by `TENANT` and `COMPETITION`, scoped by the
route's `competitionId`) for `TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER`, `grantedWith: fixture.read`. S10-T1b2: `fixture.read`
(audit `NONE`, available while read-only) for every role holding `edition.read` and for `TEAM_MANAGER`, scopable by
`TENANT`, `COMPETITION` and `TEAM`. The edition's reads are scoped by the route's `competitionId`; a team manager
reads through the team's door (S10-T5c), `GET /teams/{teamId}/fixtures`, scoped by the route's `teamId`: published fixtures
only, without the reasons of changes. S10-T2a1: `fixture.schedule` (`REQUIRED`, granted with `fixture.read` and
`fixture.venue_candidates`) and `fixture.venue_candidates` (`NONE`), scopable by `TENANT` and `COMPETITION`, for the three
roles of `fixture.generate`. S10-T2a2's bulk plan is `fixture.schedule` too. S10-T2b1: `fixture.create` and `fixture.discard` (as
`fixture.generate`); `fixture_policy.read` (`NONE`, available while read-only) for the roles holding `team_policy.read`, and
`fixture_policy.update` (`REQUIRED`, granted with the read) for `TENANT_OWNER` and `TENANT_ADMIN`, both tenant-wide only.
S10-T3a1: `fixture.publish` (as `fixture.generate`). S10-T3a2: `fixture.reschedule` (`REQUIRED_WITH_REASON`, granted with
`fixture.read` and `fixture.venue_candidates`; the same roles and scopes). S10-T3b1: `contest.postpone` and `contest.cancel`
(`REQUIRED_WITH_REASON`, granted with `fixture.read`; the same roles and scopes).

Match day (S11 D19): `contest.read` (S11-T2b1; audit `NONE`, available while read-only) for every role holding `edition.read`, so not
`TEAM_MANAGER`, scopable by `TENANT`, `COMPETITION` and `CONTEST`. A draft or unknown contest is `404 CONTEST_NOT_FOUND` to a
tenant-wide role and `403` to one held at a competition or contest, since nothing is above it. S11-T2b2: the match board has two
doors with it, `GET /contests` for roles held tenant-wide and `GET /competitions/{competitionId}/contests`, scoped by the
competition; a role held at one contest reaches neither. S11-T3a: `contest.official.assign` (`REQUIRED`) and
`contest.official.remove` (`REQUIRED_WITH_REASON`), both granted with `contest.read` and scopable as it is, for `TENANT_OWNER`,
`TENANT_ADMIN` and `COMPETITION_MANAGER`, never a scorer. An official's other contest in a conflict is named only to someone
with `contest.read` at it. S11-T3b1: `contest.official.candidates` (`NONE`), scopable and granted to the same roles, so that a
manager of one competition, who holds no tenant-wide `person.read`, can look for officials. S11-T4a1: `lineup.read` (`NONE`,
available while read-only) for every role holding `edition.read`, and `lineup.update` (`REQUIRED`, granted with it) for
`TENANT_OWNER`, `TENANT_ADMIN`, `COMPETITION_MANAGER` and `SCORER`, both scopable as `contest.read`, and by `TEAM` since
T4c. S11-T4a2: `lineup.candidates` (`NONE`), granted with `lineup.update` to the same roles, so that a scorer
or a manager of one competition sees whom a side can pick. S11-T4b1: `lineup.submit` (`REQUIRED`) for the same roles;
`lineup.approve` (`REQUIRED`) and `lineup.return` (`REQUIRED_WITH_REASON`) for the first three, never a scorer (Q91). All are
granted with `lineup.read` and scopable as `contest.read`. S11-T4b2: `lineup.late_change` (`REQUIRED_WITH_REASON`), granted with
`lineup.candidates` to the roles that hold `lineup.submit`; the history is read with `lineup.read`.
S11-T5a: `contest.readiness.override` (`REQUIRED_WITH_REASON`), granted with `contest.read` and scopable as it is, for
`TENANT_OWNER`, `TENANT_ADMIN` and `COMPETITION_MANAGER`, never a scorer. S11-T5b: `contest.start` (`REQUIRED`, entitlement
`LIVE_SCORING`) for the same roles and `SCORER`, granted with `contest.read`; not on a read-only tenant. `contest.abandon`
(`REQUIRED_WITH_REASON`) for the managers only; the system uses it too, for a cancelled edition. S11-T5c: `contest.delay`, `.interrupt`
(`REQUIRED_WITH_REASON`), `.resume` and `.end` (`REQUIRED`) for the managers and `SCORER`; `contest.suspend` and `.reopen`
(`REQUIRED_WITH_REASON`) for the managers only. All are granted with `contest.read` and scopable as it is, and none names an entitlement, so a
match that was started can finish after a change of plan. `.interrupt`, `.resume`, `.suspend`, `.abandon` and `.end` stay available while
read-only (Q96); `.start`, `.delay` and `.reopen` don't.
S11-T4c: `TEAM_MANAGER` holds `lineup.read`, `.candidates`, `.update` and `.submit` at its team, for the team's own door
`/teams/{teamId}/contests/{contestId}/lineup`, and never `.approve`, `.return` or `.late_change`. A role at a team doesn't reach the
contest's door (Q99): that is `403 AUTH_FORBIDDEN`, and a contest the team isn't in is `404 CONTEST_NOT_FOUND` at the team's. The
opponent's lineup is null there until play has begun, and after that too if it wasn't approved.

Team operations (S08 D11, D13): `player_membership.read` and `staff_assignment.read` (audit `NONE`, available while
read-only) for every role holding `team.read`; `player_membership.create`, `.update`, `.reinstate`, `.end` and
`staff_assignment.create`, `.reinstate`, `.end` (audit `REQUIRED`), and both `.suspend`s (`REQUIRED_WITH_REASON`), for
`TENANT_OWNER`, `TENANT_ADMIN` and `REGISTRAR`. All of them are scopable by `TENANT` and `TEAM`. `team_policy.read`
(every role holding `team.read`) and `team_policy.update` (owner and admin) are `TENANT` only.
`player_membership.candidates` and `staff_assignment.candidates` (S08-T4b; audit `NONE`, not available while read-only,
scopable by `TENANT` and `TEAM`) are the add forms' person searches: each role granting a create action grants its
candidates action too (`grantedWith`). A person's memberships across teams (`GET /people/{personId}/player-memberships`,
`…/staff-assignments`) need `player_membership.read` or `staff_assignment.read` with no team scope, so a team manager
gets `403 AUTH_FORBIDDEN`.

The team manager (S08-T3a, Q65): `TEAM_MANAGER`, held at a team only, grants there `team.read`, the team's logo and badge
(`team.logo.set|remove`, `team.badge.set|remove`) and every player-membership and staff-assignment action. Not
`team.update`, the rename, status, aliases or identifiers, not the team rules (`team_policy.read`, owner, S08-T3a), and
no people or profiles: those are the registrar's. A move (`endCurrent` on a new membership) ends the player's
membership in their other team, so it also needs `player_membership.end` at that team, which the handler asks the
evaluator for: a manager of both teams moves a player between them, a manager of the new team only gets `403
AUTH_FORBIDDEN` and asks the registrar (owner, review #152 R1). Another team's endpoints, and every endpoint without a team scope
(`GET /teams`, `GET /people`, …), are `403 AUTH_FORBIDDEN` for a member whose only role is at a team.

| Role | Typical scope | Includes (summary) |
|---|---|---|
| `TENANT_OWNER` | TENANT | all tenant actions incl. members, roles, subscription view, tenant settings |
| `TENANT_ADMIN` | TENANT | all tenant actions except ownership transfer |
| `REGISTRAR` | TENANT | people, organisations, teams, venues: create/update, duplicate review; no merges |
| `COMPETITION_MANAGER` | TENANT / COMPETITION | competitions, editions, registrations, rosters approval, stages, fixtures, officials, contest admin, standings recalculation |
| `RESULTS_OFFICER` | TENANT / COMPETITION | result approve/reject/reopen/correct, progression overrides (with reason) |
| `SCORER` | TENANT / COMPETITION / CONTEST | contest check-in/start/periods/clock, timeline record/correct (during and shortly after the contest), result submit |
| `TEAM_MANAGER` | TEAM | team profile (read, logo, badge), memberships, staff assignments (S08); registrations: read, create, submit, withdraw (S09-T3b); roster draft/submit (S09); lineup draft/submit (S11-T4c) |
| `DATA_ENTRY` | TENANT / COMPETITION | historical results entry, import dry runs (execution needs COMPETITION_MANAGER or TENANT_ADMIN) |
| `VIEWER` | TENANT | read-only admin |

Platform roles: `PLATFORM_ADMIN` (tenants, plans, subscriptions, platform config view), `PLATFORM_SUPPORT`
(read-only platform views, audited). As built: `PLATFORM_ADMIN` holds every platform action; `PLATFORM_SUPPORT` holds
the platform `*.read` actions, among them `platform.sport.read` (`GET /api/platform/v1/sports`, `…/sports/{variant}`,
`…/formats`, `…/formats/{code}` (S05-T3a), the tenant reads' DTOs; audit `NONE`: global configuration, no tenant data; S05-T1b2). Platform roles are granted
through the CLI in S03 (`create-platform-admin`).

Rules: merges of people (`person.merge`) and entitlement overrides require explicit roles; reasons are
mandatory where the action says `REQUIRED_WITH_REASON`.

## Entitlements

An **entitlement** is a tenant-level commercial capability or limit, defined in code (like actions) and valued
per plan, with per-tenant overrides.

| Type | Example |
|---|---|
| `BOOLEAN` | `LIVE_SCORING = true` |
| `QUOTA` (integer) | `MAX_ACTIVE_EDITIONS = 5` |
| `LEVEL` (enum) | `REPORTS = BASIC | ADVANCED` |
| `LIST` | `ALLOWED_SPORTS = [FOOTBALL_ASSOCIATION, ...]` (optional; usually all sports allowed) |

Effective value = platform default → plan value → tenant override (→ access mode). Cached per tenant; cache
invalidated on plan/override/subscription change.

**Overrides as built (S04-T3a1, D5).** `tenancy.tenant_entitlement_overrides` (tenant-owned, RLS): an entitlement
code, a value of its type (`{ "enabled" }`, `{ "limit" }`, `{ "level" }`, as plans store them), a reason, an optional
last day (`effective_until`, the tenant's date, included) and who removed it, when and why. At most one unremoved
override per tenant and entitlement (a partial unique index); granting a second one removes the first ("Replaced by a
new override") in the same save, so the history is kept. `entitlement.override` and `entitlement.override.remove`
(`PLATFORM_ADMIN`, audit `REQUIRED_WITH_REASON`) run under the route's tenant
(`/api/platform/v1/tenants/{tenantId}/entitlement-overrides`) and hold `tenancy.entitlement_override:<tenantId>`;
`GET …/subscription` lists them with their reasons and history. Reasons are platform-only: tenants will see the value,
never the reason.

**Effective values as built (S04-T3a2, D6, D7).** `IEntitlements` (Tenancy Contracts), for the scope's tenant:
`GetAsync(code)` → value and source (`DEFAULT`, `PLAN`, `OVERRIDE`, with the current period's plan code),
`CanUseAsync`, `GetLimitAsync` (null = unlimited) and `CheckQuotaAsync(code, used)`. Effective value = the
definition's default (off, 0, no level) → the current period's plan value → an unremoved override in effect on the
tenant's date. The plan is the current period's whatever its status (owner, plan 2026-10-29): step 1 already refuses
writes when the period isn't in effect, and reads keep their plan's gates; an override applies with or without a
period. A stored value that isn't of the entitlement's type is ignored. `CheckQuotaAsync` takes the count before the
create: `used >= limit` is `403 ENTITLEMENT_QUOTA_EXCEEDED`; otherwise `QuotaCheck { Limit, Used, Warning }`, with the
warning when the new item reaches 80 % of the limit. Step 1 and `IEntitlements` read the tenant's time zone, periods
and unremoved overrides through Tenancy's `TenantAccessCache` (60 s; cleared after every subscription and override
command and every time-zone change commits) and the plans' values until restart (configuration, changed by a reviewed
seed); "today" and the statuses are derived on every call. Other API instances catch up within 60 s. The platform's
`GET …/subscription` lists every declared entitlement's effective value with its source.

**Quotas and usage as built (S04-T3b1, D12, D13, D15).** The module that owns the items counts them: it implements
`IQuotaUsage` (Tenancy Contracts, `CountAsync` for the scope's tenant) and registers it with
`AddQuotaUsage<TCounter>(code)`, a singleton `QuotaUsageRegistration` that the Host checks at startup (a declared
`QUOTA` entitlement, at most one counter per code) without creating a counter. Tenancy's `MediaStorageUsage` counts
`STORAGE_GB` from Platform's `IMediaAssets.GetStoredBytesAsync` (every variant of active assets) in whole gigabytes of
2³⁰ bytes, rounded down (S06 D20; `StorageQuota.WholeGigabytes` in Tenancy Contracts). The uploading module checks
it before storing: Registry's `person.photo.set` (S06-T5b) and `person.consent_evidence.upload` (S06-T6a) are `403 ENTITLEMENT_QUOTA_EXCEEDED` at the limit with the
`detail` "Your plan allows N GB of storage.", without a lock (two uploads at the limit may both pass). Identity's `StaffUsers` counts
`MAX_STAFF_USERS`: memberships that aren't removed (`ACTIVE`, `SUSPENDED`) plus pending, unexpired invitations to
emails that aren't members. `membership.invite` holds `identity.staff_users:<tenantId>` while it counts (leaving out a
pending invitation to the same email, which the new one replaces), checks `CheckQuotaAsync` and saves; at the limit it
is `403 ENTITLEMENT_QUOTA_EXCEEDED` with the `detail` "Your plan allows N staff users." The platform's
`tenant.owner.invite` takes a seat but is never refused; accepting is not checked again. Usage is counted on every
read, never cached: `GET /api/admin/v1/tenant/subscription` (`tenant.subscription.read`: `TENANT_OWNER`,
`TENANT_ADMIN`, `VIEWER`; available while read-only; audit `NONE`) and the platform's `GET …/subscription` list every
quota as `{ code, measured, used, limit, warning }` (`warning` from 80 % of the limit, e.g. 4 of 5; `measured: false`
and `used: null` while no module counts it). The tenant's read also has the current and next periods (plan code and
name, kind, status, days) and every entitlement's name, type, unit, levels, value and source; never an override or
cancel reason.

### Entitlements and plan values (adopted 2026-10-17 — open question Q2)

Plain-language plan descriptions, indicative prices and the research behind them: docs/product/pricing-and-plans.md.
This table is the source of truth for the values seeded in S04. As built (S04-T1): Tenancy declares the values in
code (`TenancyPlans`); `tenancy.configuration.plans` seeds them into `tenancy.plans` and `tenancy.plan_entitlements`;
tests compare this table with the code and the seeded rows with the code. Platform staff read them at
`GET /api/platform/v1/plans` (`plan.read`).

| Entitlement | Type | Gates (examples) | STANDARD | PRO |
|---|---|---|---|---|
| `MAX_ENABLED_SPORTS` | QUOTA | `tenant.sport.enable`. Counts distinct **sports**, not variants: `RUGBY_UNION_15` + `RUGBY_UNION_7` = 1 | 3 | unlimited |
| `MAX_ACTIVE_EDITIONS` | QUOTA | `edition.create`, `edition.quick_create`; counts editions in `DRAFT`, `REGISTRATION_OPEN`, `REGISTRATION_CLOSED` or `IN_PROGRESS` | 8 | 60 |
| `MAX_TEAMS` | QUOTA | `team.create`, `team.status.change` (reform and unarchive, S07-T3b-1); teams `ACTIVE`, `INACTIVE` or `SUSPENDED` (Q50) | 120 | 2,000 |
| `MAX_STAFF_USERS` | QUOTA | `membership.invite`; users with a tenant membership (admins, managers, scorers, officials with logins). Public accounts don't count | 100 | 1,000 |
| `STORAGE_GB` | QUOTA | media upload (ADR-0014) | 10 | 100 |
| `LIVE_SCORING` | BOOLEAN | `contest.start`, `timeline.event.record` | ✓ | ✓ |
| `OFFLINE_SCORING` | BOOLEAN | mobile offline scorer (Phase 8) | ✓ | ✓ |
| `PUBLIC_SITE` | BOOLEAN | public site on `<tenant-slug>.<platform-domain>` | ✓ | ✓ |
| `HISTORICAL_RESULTS` | BOOLEAN | `contest.record_historical_result` (past results entered by hand) | ✓ | ✓ |
| `BRANDING` | LEVEL | `brand.publish` | `BASIC`: logo, primary + secondary colour, "Powered by" footer | `FULL`: brand versions, images, footer optional |
| `CUSTOM_DOMAIN` | BOOLEAN | `tenant.domain.add` (custom domain) | – | ✓ |
| `SPONSORSHIP` | LEVEL | `sponsor.*`, `campaign.*`, ad slots | `BASIC`: up to 5 sponsor logos in a site-wide strip | `FULL`: campaigns, placements, scheduling, impression reports |
| `BULK_IMPORT` | LEVEL | `import.*` | `REGISTRY`: people, teams, venues from templates | `FULL`: plus historical results and timelines |
| `REPORTS` | LEVEL | report formats and scheduling | `BASIC`: CSV | `ADVANCED`: XLSX/PDF, scheduled |
| `TRANSFERS` | BOOLEAN | `transfer.*` | – | ✓ |
| `PUBLIC_NOTIFICATIONS` | BOOLEAN | email/push alerts to the public (S21); staff notifications are never gated | – | ✓ |
| `API_ACCESS` | BOOLEAN | tenant API keys | – | ✓ |

- **Event pass** = a STANDARD subscription period of up to 45 days with the override `MAX_ACTIVE_EDITIONS = 1`.
- **Enterprise** (white-label mobile apps, national registry, SSO, dedicated hosting or region, SLA) = PRO plus
  per-tenant overrides until a third plan is justified.
- Subscription periods carry a `kind` — `PAID`, `TRIAL` or `COMPLIMENTARY` — for reporting only; it never changes
  access (docs/domain/state-machines.md).
- Quotas only block creating **new** items. A downgrade never hides or deletes existing data.
- As built (S05-T5a2): `tenant.sport.enable` counts the distinct sports of the tenant's enabled variants (through
  Sports Configuration's `ISportDefinitions`) under the lock `tenancy.tenant_sports:<tenantId>`. Enabling a variant of a
  sport already counted is never refused; another sport at the limit is `403 ENTITLEMENT_QUOTA_EXCEEDED` with "Your
  plan allows N sports.". Lowering the limit disables nothing. Tenancy counts the quota for the usage reads
  (`AddQuotaUsage`), so it shows as "1 of 3 sports" like staff users.

## UI behaviour

- The admin app fetches `GET /api/admin/v1/me/capabilities` (actions allowed for the current user/tenant,
  optionally per scope) and hides or disables controls accordingly, showing why (e.g. "Requires PRO plan").
- As built (S03-T5): `GET /api/admin/v1/me/capabilities` (`tenant.capabilities.read`, granted to every member, S08-T3b)
  answers `{ actions, scope }`: the tenant actions the caller's roles grant tenant-wide, plus, with
  `scopeType` (`COMPETITION`, `TEAM`, `CONTEST`) and `scopeId`, those granted on that resource or the scopes above it.
  `GET /api/platform/v1/me/capabilities` (`platform.capabilities.read`, both platform roles) lists the platform
  actions. Both decide with the evaluator's own rule, so the list is exactly what the evaluator allows (step 3); the
  tenant endpoint answers only when step 1 lets it through (otherwise its 403 says why: `TENANT_BLOCKED`,
  `TENANT_PROVISIONING`). A member with no tenant-wide role reads them too (S08-T3b, Q61; closes #52 R1): tenant-wide,
  the actions granted to every member; with their team as `scopeType=TEAM&scopeId=`, their role's actions there as well.
- As built (S04-T3b2, D14): the tenant list is `{ actions, unavailable, access, scope }`. It answers under
  `READ_ONLY` (it is a read). `actions` is what all three steps allow now. `unavailable` is what the caller's roles grant
  but the tenant can't use now, each `{ action, code, entitlement, plans }` with the refusal a request would get first:
  `TENANT_READ_ONLY` (step 1; `entitlement` and `plans` null) or `ENTITLEMENT_REQUIRED` (step 2: the entitlement the
  action names and the active plans, in rank order, that include it, e.g. `["PRO"]` for "Requires PRO plan"). For an
  `ACTIVE` tenant, step 1's rule is `TenantAccess.Admits` (Tenancy Contracts), shared with the middleware; a quota passes step 2, so usage is
  read on the Subscription page and in the invite dialog, not here. Actions the roles don't grant are in neither list
  (hidden in the UI). `access` is `{ mode, subscriptionStatus, startsOn, endsOn, graceEndsOn,
  cancelledOn, timeZone }` for the banner (the subscription fields null without a period; `cancelledOn`, the tenant's
  date of the cancellation, null unless cancelled; S04-T4b1), so it can say since when a tenant is read-only. OpenAPI lists `scopeType`'s values (`COMPETITION`, `TEAM`, `CONTEST`).
  The platform list is unchanged (`{ actions, scope }`, no steps 1–2).
- The server remains the only enforcement point.

## Audit and analytics reuse

Audit entries and product analytics events record the action code, so "who did what" and "which features are
used" share the same vocabulary.
