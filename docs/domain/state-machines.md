# Canonical state machines

Decision: ADR-0007. These are the **only** lifecycle states in the system (AR-15). Each machine has one owning
module. Transitions are commands (action codes); "reason" means the request must include a reason that is
stored in status history and audit. Derived states are computed, never stored.

---

## Tenancy & Commercial

### Tenant (stored)

```text
PROVISIONING ──activate──► ACTIVE ◄──restore── SUSPENDED
                             │  └──suspend (reason)──►┘
                             └──archive (reason)──► ARCHIVED ◄──archive (reason)── SUSPENDED
ARCHIVED ──unarchive (platform, reason)──► SUSPENDED
```

### Tenant domain (stored)

Added by the owner, 2026-10-19 (S02-T3b). A host name that serves a tenant's public site (`tenancy.tenant_domains`).

```text
PENDING_VERIFICATION ──verify──► ACTIVE ──disable──► DISABLED
                                   ▲                    │
                                   └──────enable────────┘
```

- Only `ACTIVE` domains resolve a public request to their tenant.
- A platform subdomain (`<slug>.<base domain>`) is created `ACTIVE` with its tenant: it needs no verification.
- Custom domains start in `PENDING_VERIFICATION`. Verification arrives with Branding/PRO; until then no command
  changes a domain's status.

### Subscription period (derived from stored dates)

Stored: `plan_code, kind (PAID | TRIAL | COMPLIMENTARY), starts_on, ends_on, grace_days, expiring_window_days,
cancelled_at, cancel_reason`. `kind` is for reporting only and never affects the derived status or access.

```text
cancelled_at <= now                       → CANCELLED
now < starts_on                           → SCHEDULED
now <= ends_on - expiring_window_days     → ACTIVE
now <= ends_on                            → EXPIRING
now <= ends_on + grace_days               → GRACE
otherwise                                 → EXPIRED
```

Renewal = a new period row. History is never overwritten.

Agreed with the owner in the S04-T2a plan, 2026-10-23 (S04 D3, D4):
- Dates are `date`s in the tenant's time zone (settings); `now` above is the tenant's date today, by the app's clock.
  `ends_on` is the last day included; a cancellation takes effect when it is made. Both dates are from 2000-01-01 to
  2100-12-31, so no period is without an end (owner, 2026-12-30).
- Non-cancelled periods never share a day (checked under the tenant's lock `tenancy.subscription:<tenantId>`). A row
  never changes except to be cancelled.
- The **current period** is the latest-started period in effect today (`ACTIVE`, `EXPIRING`, or `GRACE` while no later
  non-cancelled period has started: grace only bridges the gap to the next period, #65 R5); with none,
  the latest-started period of any kind (so an expired or cancelled one says why); with none started, the earliest
  non-cancelled period (`SCHEDULED`; Q27, S05-T5a1), and with every period cancelled, the latest; with no periods,
  none. A period cancelled by mistake never hides a valid one still in effect (refined by the owner in #65 R2). The
  **next period** is the earliest non-cancelled period that starts after today and after the current period, so a
  period is never both; any later non-cancelled period is `SCHEDULED` too.
- Commands (platform, `PLATFORM_ADMIN`): `subscription.assign` (a new period, refused if it overlaps),
  `subscription.renew` (from the day after the latest non-cancelled period ends, or today if that day has passed),
  `subscription.change_plan` (now, to a higher-ranked plan only, while the current period is `ACTIVE` or `EXPIRING`:
  cancels it with "Changed to <plan>" and adds one from today to the same `ends_on`), `subscription.cancel` (reason;
  every period not cancelled or `EXPIRED`: those in effect, an earlier one still in `GRACE` included, and every
  scheduled one).

### Access mode (derived)

| Tenant status | Current subscription | Access mode |
|---|---|---|
| PROVISIONING | any | `FULL` for tenant owners/admins (setup); public site hidden |
| ACTIVE | ACTIVE, EXPIRING, GRACE | `FULL` (banner when EXPIRING/GRACE) |
| ACTIVE | EXPIRED, CANCELLED, SCHEDULED only, none | `READ_ONLY` (live contests may finish; results may be submitted for 24 h) |
| SUSPENDED, ARCHIVED | any | `BLOCKED` |

How (S03-T4b2, D11):
- `PROVISIONING`: `FULL` for a member holding `TENANT_OWNER` or `TENANT_ADMIN` tenant-wide (an `ACTIVE` membership,
  an unrevoked assignment); every other member gets `403 TENANT_PROVISIONING` on every tenant action until the tenant
  is activated.
- `BLOCKED`: every tenant action is `403 TENANT_BLOCKED` except those marked `availableWhenBlocked` in the action
  catalogue, which only `TENANT_OWNER` holds: `tenant.access.read` (`GET /api/admin/v1/tenant/access`), so the owner
  sees the status and the reason for it. Platform actions are not affected (staff restore and unarchive).

How `READ_ONLY` is applied (S04-T2b, D8; plan approved by the owner 2026-10-23):
- Step 1 reads an `ACTIVE` tenant's current period (above) on the tenant's date: `ACTIVE`, `EXPIRING` or `GRACE` is
  `FULL`; `EXPIRED`, `CANCELLED`, a `SCHEDULED` period with none in effect, or no period is `READ_ONLY`. Activating a
  tenant doesn't need a period (D9): until one is assigned it is `READ_ONLY`.
- While `READ_ONLY`, tenant actions marked `availableWhenReadOnly` in the action catalogue pass; every other tenant
  action is `403 TENANT_READ_ONLY`. A startup rule requires the flag on every tenant action whose code ends in
  `.read`. Later writes that must work while read-only (finishing a live contest, submitting its result within 24 h,
  exports) set the flag and check their own window in the handler through `ITenantAccess.GetAccessAsync` (status,
  mode, time zone, current period).
- No job runs: the mode and "today" are derived on every request, so the mode changes at midnight in the tenant's
  time zone. The stored periods are read uncached until S04-T3 caches them per instance for up to 60 s (D7), so a
  renewal restores writes on the next request (within 60 s from T3). Platform actions and the public site are not affected.

---

## Identity & Access

### Tenant membership (stored)

Added with the owner's approval, 2026-10-20 (S03-T4). A user's membership of a tenant (`identity.tenant_memberships`).

```text
ACTIVE ──suspend (reason)──► SUSPENDED ──restore──► ACTIVE
ACTIVE | SUSPENDED ──remove (reason)──► REMOVED
```

- Only an `ACTIVE` membership passes the `X-Tenant-Id` check and grants its roles' actions. A `SUSPENDED` one keeps
  its roles for when it is restored.
- `REMOVED` is terminal and takes no role changes; a user who rejoins gets a new membership (through an
  invitation), so the old row stays as history. At most one membership per tenant and user is not `REMOVED`.
- A role assignment is granted and revoked, never changed; revoking keeps the row with who and when.
- A tenant keeps at least one active `TENANT_OWNER` (S03 D17): removing, suspending or revoking the last one is
  refused (`409 AUTH_LAST_OWNER`, S03-T4b). Only `ACTIVE` memberships count as owners.

### Invitation (stored; `EXPIRED` derived)

Added with the owner's approval, 2026-10-20 (S03-T4c, D12). An invitation to join a tenant with roles
(`identity.invitations`).

```text
PENDING ──accept──► ACCEPTED (accepted_by, accepted_at, membership_id)
PENDING ──revoke | a new invitation to the same email | the inviter suspended, removed or no longer able to give its roles──► REVOKED
PENDING and now ≥ expires_at (7 days after it was made) ⇒ EXPIRED (derived, never stored; final)
```

- Suspending or removing a membership revokes the pending, unexpired invitations that member sent in the tenant, in
  the same save (Q20, owner, S03-T5); the member change's audit entry lists their IDs. Invitations are matched by the
  inviting user, so a platform user who is also a member of the tenant loses the owner invitations they sent from the
  platform console too (#54 R1); the system's are never touched. Expired and accepted ones stay as they are, and
  restoring the member brings none back.
- Revoking a member's role revokes, in the same save, the pending, unexpired invitations with roles they could give until then
  and no longer can: all they sent once they hold no role that invites, those with `TENANT_OWNER` once they aren't an owner
  (owner, 2026-12-30). What they sent from the platform console without being able to as a member stays.
- An invitation works only while its inviter may still give its roles: the system, an active member who may invite (an owner, for
  `TENANT_OWNER`), or platform staff who may invite owners. Otherwise its link answers like an unknown one. This closes the case of
  an invitation sent at the same instant as the inviter's suspension or role change, which can commit after it and stay `PENDING`.

- At most one invitation per tenant and email is `PENDING`: a new one revokes the pending one, expired or not.
- An expired invitation can't be accepted or revoked; inviting again makes a new one.
- The token is made when the email is sent; only its SHA-256 is stored, and a resent email's token replaces the
  earlier one. A token works once: accepting ends the `PENDING` state.
- Accepting (S03-T4c2) creates the membership with the invitation's roles, tenant-wide and granted by the inviter, in
  the same save as `ACCEPTED`; a new user gets the invited email, confirmed. An expired invitation is
  `410 AUTH_INVITATION_EXPIRED`, an accepted one `409 AUTH_INVITATION_ALREADY_ACCEPTED`, a revoked one answers like an
  unknown token (`404 AUTH_INVITATION_TOKEN_INVALID`). No one joins an `ARCHIVED` tenant.

---

## Sports Configuration (file metadata in v1, ADR-0006)

```text
Definition / format / ruleset-template version: PUBLISHED → DEPRECATED → ARCHIVED
```
Drafts exist only on branches. Published content is immutable (hash-checked). `DEPRECATED` = not selectable for
new editions; existing editions keep working. `ARCHIVED` = hidden from pickers, still readable.

---

## Registry

| Entity | States |
|---|---|
| Person | `ACTIVE`, `INACTIVE`, `DECEASED`, `MERGED` (+ `merged_into_id`), `ARCHIVED` |
| Athlete / Staff / Official profile | `ACTIVE`, `INACTIVE`, `SUSPENDED`, `RETIRED`, `ARCHIVED` |
| Organisation | `ACTIVE`, `INACTIVE`, `SUSPENDED`, `DISSOLVED`, `ARCHIVED` |
| Team | `ACTIVE`, `INACTIVE`, `SUSPENDED`, `DISBANDED`, `ARCHIVED` |
| Venue | `ACTIVE`, `TEMPORARILY_UNAVAILABLE`, `CLOSED`, `ARCHIVED` |

Merged persons accept no new relationships. Archive never deletes history.

### Person (stored, as built in S06-T3a)

```text
ACTIVE ──deactivate (optional reason)──► INACTIVE ──reactivate (optional reason)──► ACTIVE
ACTIVE | INACTIVE ──archive (reason)──► ARCHIVED ──unarchive (reason)──► ACTIVE
ACTIVE | INACTIVE ──mark-deceased (reason)──► DECEASED   (final in S06)
```

Every change writes a row to `registry.person_status_changes` (from, to, reason, actor, time); any other change is
`409 PERSON_STATUS_INVALID`. `MERGED` comes with merges (S25). An `ARCHIVED` or `DECEASED` person's biodata can still
be corrected; it takes no new profile, alias, identifier, consent or photo (S06 D9; owner, S06-T3 plan).

### Role profile (stored, as built in S06-T4a, T4b1)

```text
ACTIVE ──(reason)──► INACTIVE ──(reason)──► ACTIVE
ACTIVE | INACTIVE ──retire (reason)──► RETIRED ──(reason)──► ACTIVE
ACTIVE | INACTIVE | RETIRED ──archive (reason)──► ARCHIVED   (final)
```

One endpoint per profile kind (`POST …/athlete-profiles/{profileId}/status`, `POST …/staff-profiles/{profileId}/status`,
`POST …/official-profiles/{profileId}/status`, with `{status, reason}`); any other move is
`409 PERSON_PROFILE_STATUS_INVALID`. Every move writes a row to `registry.profile_status_changes` (kind, profile, from,
to, reason, actor, time; the first row at creation). A profile is open until archived: a person holds one open athlete
profile per variant, one open staff profile and one open official profile (a retired one is reactivated, not doubled). An archived profile takes no change: an update is
`409 PERSON_PROFILE_ARCHIVED`, a move `409 PERSON_PROFILE_STATUS_INVALID`. On an archived or
deceased person a profile can be corrected, deactivated, retired or archived, but not moved to `ACTIVE`, and no new
profile starts (owner, S06-T4 plan); a staff or official profile's correction there may keep, remove or re-qualify
(re-license) its roles but not add one (owner, review #102; S06-T4b2). An official's expired licence changes no status. `SUSPENDED` comes with discipline (S13+).

### Venue (stored, as built in S07-T1b-1)

```text
ACTIVE ──(reason)──► TEMPORARILY_UNAVAILABLE ──(reason)──► ACTIVE
ACTIVE | TEMPORARILY_UNAVAILABLE ──close (reason)──► CLOSED ──reopen (reason)──► ACTIVE
ACTIVE | TEMPORARILY_UNAVAILABLE | CLOSED ──archive (reason)──► ARCHIVED ──unarchive (reason)──► the status before archiving
```

One endpoint, `POST …/venues/{id}/status` with `{status, reason}` (`venue.status.change`); any other move is
`409 VENUE_STATUS_INVALID`. Unarchiving goes back only to the status the venue had before it was archived, read from
the history (the source of the latest move to `ARCHIVED`), so archiving a closed venue and unarchiving it never reopens
it (Q55). Every move writes a row to `registry.venue_status_changes` (from, to, reason, actor, time; the first row at
creation), read newest first at `GET …/venues/{id}/status-changes`. A venue's details can be corrected in every status.
The pack's venue `INACTIVE` isn't built. Nothing is deleted (AR-18).

### Organisation (stored, as built in S07-T2b-1)

```text
ACTIVE ⇄ INACTIVE ⇄ SUSPENDED ⇄ ACTIVE   (every pair, each way, with a reason)
ACTIVE | INACTIVE | SUSPENDED ──dissolve (reason)──► DISSOLVED   (final, but for archiving)
ACTIVE | INACTIVE | SUSPENDED | DISSOLVED ──archive (reason)──► ARCHIVED ──unarchive (reason)──► the status before archiving
```

One endpoint, `POST …/organisations/{id}/status` with `{status, reason}` (`organisation.status.change`); any other move
is `409 ORGANISATION_STATUS_INVALID`. Unarchiving goes back only to the status the organisation had before it was
archived (as venues'), so archiving a dissolved organisation and unarchiving it never undoes the dissolution (Q55).
`SUSPENDED` is an administrative stop set by staff; discipline's suspensions come later. An organisation's status never
changes its teams' (pack RULE-ORG-005). Every move writes a row to `registry.organisation_status_changes` (the first at
creation), read newest first at `GET …/organisations/{id}/status-changes`. An organisation's details can be corrected in
every status. Nothing is deleted (AR-18).

### Team (stored, as built in S07-T3b-1)

```text
ACTIVE ⇄ INACTIVE ⇄ SUSPENDED ⇄ ACTIVE   (every pair, each way, with a reason)
ACTIVE | INACTIVE | SUSPENDED ──disband (reason)──► DISBANDED ──reform (reason)──► ACTIVE
ACTIVE | INACTIVE | SUSPENDED | DISBANDED ──archive (reason)──► ARCHIVED ──unarchive (reason)──► the status before archiving
```

One endpoint, `POST …/teams/{id}/status` with `{status, reason}` (`team.status.change`); any other move is
`409 TEAM_STATUS_INVALID`. Unarchiving goes back only to the status the team had before it was archived (as venues'),
so archiving a disbanded team and unarchiving it never reforms it (Q55). Teams in `ACTIVE`, `INACTIVE` or `SUSPENDED`
count toward `MAX_TEAMS` (S07 D14): disbanding or archiving frees a place; a reform, or an unarchive to one of those
statuses, checks the quota under `registry.teams:<tenantId>` (`403 ENTITLEMENT_QUOTA_EXCEEDED`), which every move to a
counting status takes before reading the team. A team whose variant
the tenant has disabled since still moves. `SUSPENDED` is an administrative stop set by staff. Every move writes a row to
`registry.team_status_changes` (the first at creation), read newest first at `GET …/teams/{id}/status-changes`. A
team's details can be corrected in every status (not its variant, nor its name, which changes by rename). Nothing is
deleted (AR-18).

---

## Team Operations

### Player membership / staff assignment

```text
PENDING ──activate──► ACTIVE ◄──reinstate── SUSPENDED
                        │  └──suspend (reason)──►┘
                        └──end (end_reason)──► ENDED
end_reason ∈ RELEASED | TRANSFERRED_OUT | CONTRACT_EXPIRED | RETIRED | LOAN_RETURNED | OTHER | ADDED_IN_ERROR
```
ADDED_IN_ERROR (player memberships, Q68) voids the membership: it stays in the history but counts in no membership
rule and makes no one a member. An ENDED membership recorded by mistake is voided too (ENDED → ENDED, its last day
kept; Q70).
Concurrent ACTIVE memberships in different teams are allowed or forbidden by tenant/sport policy (default:
one active membership per sport variant, plus loans).

As built (S08-T1, player memberships): `PENDING` is not built (Q62): a membership starts `ACTIVE`, or `ENDED` when
recorded as past (whole, with its dates and end reason). Suspend needs a reason, reinstate takes an optional one; end
takes an end reason (`OTHER` needs a note) and a last day between the start and today. `ENDED` is final except for
Q70's void. A suspended member keeps the membership's days, its shirt number and its place in the rules. An open
(`ACTIVE` or `SUSPENDED`) membership's start, position and number can be corrected without a status change
(`PUT …/{membershipId}`). The policy is the tenant's team rules (`teamops.team_policies`): `ONE_PER_VARIANT` (default:
one open membership per variant plus one open loan; dates compared, so past memberships count) or `ANY` (only one
person's memberships in one team may not share a day, Q66, under either rule).

As built (S08-T2, staff assignments): the same lifecycle, dates and past records, without loans or shirt numbers: the
end reasons are a membership's except `LOAN_RETURNED` (owner, S08-T2 plan), and `ADDED_IN_ERROR` voids an assignment as
it voids a membership (Q68, Q70). No concurrency policy: one person's assignments to one role in one team may not share
a day (open or past); several roles and several teams are allowed.

### Transfer (Phase 7)

```text
DRAFT ──submit──► SUBMITTED ──approve──► APPROVED ──complete──► COMPLETED
                      └──reject (reason)──► REJECTED
DRAFT | SUBMITTED | APPROVED ──cancel (reason)──► CANCELLED
```
Completion ends the source membership and starts the destination membership in one transaction.

---

## Competitions

### Competition

`DRAFT → ACTIVE ⇄ INACTIVE`, `ACTIVE | INACTIVE → ARCHIVED`.

As built (S09-T1a, D2, Q76): a competition is created `ACTIVE` (`DRAFT` isn't built: a competition is only a name
until it has an edition). `ACTIVE ⇄ INACTIVE`, `ACTIVE | INACTIVE → ARCHIVED`, and `ARCHIVED → INACTIVE` (unarchive,
not in the canonical machine). Every change needs a reason (owner, S09-T1a plan) and adds a row to
`competition.competition_status_changes`. An archived competition takes no change to its details or a new logo; its
logo can still be removed. Unarchiving checks the name again against the variant's other competitions.

### Edition

```text
DRAFT ──open_registration──► REGISTRATION_OPEN ──close_registration──► REGISTRATION_CLOSED
  │                                                                          │
  └───────────────start (direct entry)──────────────┐                        │
                                                    ▼                        ▼
                                              IN_PROGRESS ◄──────────── start
                                                    │
                       (auto: all contests CLOSED/CANCELLED, or complete)
                                                    ▼
                                               COMPLETED ──close──► CLOSED ──archive──► ARCHIVED
                                                    ▲                   │
                                                    └──reopen (reason)──┘
DRAFT | REGISTRATION_OPEN | REGISTRATION_CLOSED | IN_PROGRESS ──cancel (reason)──► CANCELLED
```
The effective-rules snapshot is frozen when the edition first leaves `DRAFT` or when fixtures are first
generated, whichever comes first (ADR-0006). `IN_PROGRESS` is entered explicitly or automatically when the first
contest goes `LIVE`.

As built (S09-T2c, D4, D6): `DRAFT → REGISTRATION_OPEN` (`edition.registration.open`, only with `entry_mode`
`REGISTRATION`), `REGISTRATION_OPEN → REGISTRATION_CLOSED` (`edition.registration.close`), and any status but
`CANCELLED` `→ CANCELLED` (`edition.cancel`, reason; publishes `EditionCancelled.V1`, S10-T1a). Start (S09-T5b, `edition.start`): `REGISTRATION_CLOSED →
IN_PROGRESS`, and `DRAFT → IN_PROGRESS` for `entry_mode` `DIRECT` only; it needs at least two approved entrants and a
`PUBLISHED` structure (`422 EDITION_NOT_READY` with `missing`: `ENTRANTS`, `STRUCTURE`). `COMPLETED`, `CLOSED`, `ARCHIVED` and reopening come with S13. Any other move is `409 EDITION_STATUS_INVALID`. Every
move adds a row to `competition.edition_status_changes`. The first move out of `DRAFT` freezes the rules as version 1,
whatever it moves to: a cancelled draft's rules freeze too (owner, S09-T2c plan). Once frozen, an update changes the
label, dates and registration days only (`EDITION_RULES_FROZEN`, `EDITION_STATUS_INVALID` on `entryMode`); a cancelled
edition takes no change. An archived competition's editions don't move (`COMPETITION_ARCHIVED`). Publishing the
structure of a direct-entry draft freezes its rules too, without a status change (D6): from then on its entry mode is
fixed as well (S09-T5b), and its rules change only by amendment, which D7 allows from `REGISTRATION_OPEN` on (owner,
S09-T5b plan), so not before it starts.

### Registration (competition entry)

```text
DRAFT ──submit──► SUBMITTED ──approve──► APPROVED ──withdraw──► WITHDRAWN
                      │                     └──disqualify (reason)──► DISQUALIFIED
                      ├──reject (reason)──► REJECTED
                      └──waitlist──► WAITLISTED ──approve──► APPROVED / ──withdraw──► WITHDRAWN
(direct entry by a competition manager creates the registration as APPROVED)
```

As built (S09-T3a, D8, Q76): also `DRAFT | SUBMITTED → WITHDRAWN` (a team withdraws its application before the
decision). A direct entry (`registration.enter`) is created `APPROVED` with `source` `DIRECT`, in an edition that is
`DRAFT`, `REGISTRATION_OPEN` or `REGISTRATION_CLOSED`; an application (`source` `APPLIED`) starts `DRAFT` (the team's
routes, S09-T3b). Approve, reject and waitlist need the edition `REGISTRATION_OPEN` or `REGISTRATION_CLOSED`; withdraw
and disqualify need it not `CANCELLED` (owner, S09-T3a plan); otherwise `409 EDITION_STATUS_INVALID`. Any other move is
`409 REGISTRATION_STATUS_INVALID`. Every move adds a row to `competition.registration_status_changes`. A registration
in any status but `WITHDRAWN` and `REJECTED` holds its team's place in the edition (`REGISTRATION_EXISTS`): a
disqualified team can't register again. An `APPROVED` registration is an entrant; approving or entering one beyond the
format's `participants.max` is `409 EDITION_ENTRANTS_FULL`. Becoming an entrant publishes `RegistrationApproved.V1`;
an entrant withdrawn or disqualified publishes `EntrantRemoved.V1`.

As built (S09-T3b, D8, D15): the team applies (`registration.create`, a `DRAFT`), submits (`registration.submit`) and
withdraws (`registration.withdraw`) through its own routes (`/teams/{teamId}/…`). Applying and submitting need the
edition `REGISTRATION_OPEN` (else `409 EDITION_REGISTRATION_CLOSED`): a draft not submitted before registration closes
stays a draft, and a late entry is the competition's direct entry. Submitting checks the team again (a team suspended
since it applied is `409 REGISTRATION_TEAM_UNAVAILABLE`).

### Roster (belongs to an approved registration, ADR-0008)

```text
DRAFT ──submit──► SUBMITTED ──approve──► APPROVED ──lock (manual / deadline / first contest)──► LOCKED
                      └──return (notes)──► DRAFT
LOCKED ──reopen (reason)──► REOPENED ──submit──► SUBMITTED
```
Roster entry: `ACTIVE`, `REMOVED` (date + reason), `TRANSFERRED_OUT`. If rules say approval isn't required,
`submit` goes straight to `APPROVED`.

As built (S09-T4a1, D9, D10, D15): approving a registration (`RegistrationBecameEntrant`) creates its `DRAFT` roster in
the same save, with the first history row; registrations approved before rosters existed got one in the migration.
Entries change only in `DRAFT` and `REOPENED` (`409 ROSTER_STATUS_INVALID`), in an edition that isn't `CANCELLED`, and
while the registration is `APPROVED` (a withdrawn or disqualified entrant's roster is `409 ROSTER_ENTRANT_REMOVED`). A
person is on one roster per edition, a shirt number on one active entry per roster, and `roster.max` caps the active
entries; `roster.min` and `roster.max` are checked at submit (an amendment may have lowered the limit: `422
ROSTER_TOO_LARGE`). A withdrawn or disqualified team's roster doesn't count for "one roster per edition": its players may
join a team still in. Changing the edition's dates evaluates everyone on its rosters again. Removing an entry keeps it (`REMOVED`, the day and the reason); the person
may be added again as a new entry. `TRANSFERRED_OUT` waits for transfers.

As built (S09-T4a2): `POST …/rosters/{rosterId}/submit` through either door (the team manager's too); `…/approve`,
`…/return` (notes), `…/lock` and `…/reopen` (reason) through the competition's only. Every move takes `If-Match` or
`version` and refuses as entry changes do (cancelled edition, archived competition, removed entrant); any other move is
`409 ROSTER_STATUS_INVALID`. Submit reads `roster.min` and `roster.requires_approval` from the edition's current rules
and records the version it checked (null before the freeze). Locking is by hand, whatever the rules' lock policy (the
deadline and first-contest locks wait for jobs and S11), and publishes `RosterLocked.V1`; reopening publishes nothing.
Eligibility at submit, approve and lock comes with T4b, locking every roster of an edition with T4c.

As built (S09-T4c): `POST …/editions/{editionId}/rosters/lock` moves every `APPROVED` roster of the edition's approved
registrations to `LOCKED` in one save, evaluating each and publishing `RosterLocked.V1` for each; rosters in any other
status are left as they are. A membership change (`TeamMembershipChanged.V1`) evaluates the person's entries again but
never moves a roster.

### Eligibility evaluation

Result: `ELIGIBLE`, `INELIGIBLE`, `CONDITIONAL`. Override → `OVERRIDDEN` (reason, by, optional expiry).
Evaluations are recomputed when inputs change; the latest is current, older ones are history.

As built (S09-T4b1): `competition.eligibility_evaluations` is append-only, one row per active entry each time it is
evaluated: on add (the new entry), at submit, approve and lock, and on `…/eligibility/recheck` (every active entry, in
any roster status). The latest row by `sequence` is current. Reasons: `MEMBERSHIP_MISSING` (ineligible),
`MEMBERSHIP_SUSPENDED` (conditional), `AGE_OUT_OF_RANGE` and `AGE_UNKNOWN` (ineligible), `CONSENT_MISSING` (ineligible
when the consent rule applied is `REQUIRED`, conditional when `RECOMMENDED`); the worst result wins. Submit refuses an
`INELIGIBLE` entry (`422 ROSTER_INELIGIBLE_ENTRIES`); approve and lock record the results and refuse nothing.
As built (S09-T4b2): `competition.eligibility_overrides` (append-only) records an override of an entry's latest
evaluation, `INELIGIBLE` or `CONDITIONAL` (reason, by, optional `expiresOn`), in any roster status
(`roster.eligibility.override`). The entry reads `OVERRIDDEN` while the newest override holds: through `expiresOn` (the
tenant's date) and while every later evaluation has the result and the reasons it overrode; the first that differs, or
that has `CONSENT_MISSING` under `REQUIRED`, ends it for good. An `ELIGIBLE` or never evaluated entry and `CONSENT_MISSING`
under `REQUIRED` can't be overridden (`422 ELIGIBILITY_OVERRIDE_NOT_ALLOWED`). Submit lets an overridden entry through.

### Stage structure

`DRAFT → PUBLISHED`; `PUBLISHED → DRAFT` (reopen, reason) only while no contest in that stage has started.

As built (S09-T5a, per edition): `NONE` until the first draw; each draw (`stage.draw.run`, `stage.draw.override`)
makes the structure `DRAFT` with that draw as current, in every edition status but `CANCELLED`; no draw on a
`PUBLISHED` structure. Staleness (`ENTRANTS_CHANGED`, `RULES_CHANGED`) is derived on read, not a status. S09-T5b:
`DRAFT → PUBLISHED` (`stage.publish`; refused while stale, `409 STAGE_DRAW_STALE` with `staleReasons`; freezes a
draft's rules first; publishes `StageStructurePublished.V1`) and `PUBLISHED → DRAFT` (`stage.reopen`, reason; the draw
stays current until the next one; the rules stay frozen), both in every edition status but `CANCELLED`. S10-T3b2:
reopening is refused while the edition has a published contest that isn't cancelled (`409 STAGE_STRUCTURE_IN_USE`), which
is stricter than "no contest has started". Once published, a change to the entrants leaves the structure as it is. Every move
(draw, publish, reopen) adds a row to `competition.structure_status_changes` naming its draw.

---

## Match Operations

### Fixture publication (per contest)

`DRAFT → PUBLISHED`. After publication, time/venue changes only via `fixture.reschedule` (reason), which adds a
schedule version and notifies followers. "Rescheduled" = schedule version > 1 (derived).

As built (S10-T1b1): `fixture.generate` creates contests as `DRAFT` and `NOT_STARTED`, and deletes the drafts of an
earlier draw. S10-T2b1: `fixture.create` adds a manual draft, the only kind `fixture.discard` deletes. The database refuses a draft with another status or a schedule version.
S10-T3a1: `fixture.publish` moves dated drafts to `PUBLISHED` with schedule version 1. S10-T3a2:
`fixture.reschedule` adds the next version to a published `NOT_STARTED` contest. S10-T3b1:
`contest.postpone` and `contest.cancel` move published contests as below, and a reschedule puts a postponed one back to
`NOT_STARTED`. The database refuses a postponed contest with a date and one not yet played without one.
S10-T3b2: cancelling an edition cancels its published contests that haven't started, as the system, and deletes its drafts.

### Contest status (stored) — sport phase is separate

```text
NOT_STARTED ──start (readiness passed or overridden)──► LIVE
NOT_STARTED ──delay (reason)──► DELAYED ──start──► LIVE
NOT_STARTED | DELAYED ──postpone (reason)──► POSTPONED ──reschedule──► NOT_STARTED
NOT_STARTED | DELAYED | POSTPONED ──cancel (reason)──► CANCELLED

LIVE ──interrupt (reason)──► INTERRUPTED ──resume──► LIVE
INTERRUPTED ──suspend (reason)──► SUSPENDED ──resume──► LIVE
LIVE | INTERRUPTED | SUSPENDED ──abandon (reason)──► ABANDONED

LIVE ──end──► ENDED ──(result approved)──► CLOSED
ENDED ──reopen (reason, e.g. ended by mistake)──► LIVE
CLOSED ──(result reopened for correction)──► ENDED
```

Derived display states (not stored): **Starting soon** = `NOT_STARTED` and scheduled start within the tenant's
window (default 30 min); **Late** = `NOT_STARTED` past start + tolerance. Walkover/forfeit are result methods:
the contest goes to `ENDED → CLOSED` with no timeline. An abandoned contest's outcome (awarded, void + replay) is
set by the result workflow; a replay is a new contest linked by `replay_of_contest_id`.

**As built (S11-T5b):** `contest.start` moves `NOT_STARTED` or `DELAYED` to `LIVE` once the contest is ready (`409 CONTEST_NOT_READY`) and its
day has come where it is played (`409 CONTEST_START_TOO_EARLY`). It fixes the start time, the rules version and the coverage. Cancelling an edition
cancels its contests that haven't started and moves those being played to `ABANDONED`, as the system. A start has no reason.

**As built (S11-T5c):** the other moves above, each an action of its own; resuming and ending take no reason either. A delayed contest keeps its
schedule and is rescheduled only once postponed. `ENDED → LIVE` clears the end time and keeps what the start fixed; a past contest entered by hand
was never started here and can't be reopened. A cancelled edition's contests take no move. An archived competition's may finish, but aren't delayed
or reopened. `CLOSED` and the moves around a result come with S13.

### Readiness (derived, as built in S11-T5a)

For a contest that is `NOT_STARTED` or `DELAYED`, each check is `PASSED`, `FAILED` or `OVERRIDDEN`; it is ready when none is
`FAILED`. `PARTICIPANTS_CONFIRMED` and `EDITION_IN_PROGRESS` are always checked and never overridden. `LINEUPS_APPROVED`,
`OFFICIALS_MINIMUM` and `VENUE_SET` are checked when the rules name them, and `contest.readiness.override` (reason) lets the
contest start without one that fails, whatever the cause. An override can't be withdrawn; a reschedule ends it. The start judges
readiness again, by the rules in force at that moment.

### Sport phase (derived from PERIOD events, stored for convenience)

`current_period_code` + `period_occurrence` + `phase_kind` ∈ `PLAY | BREAK | SHOOTOUT`. Phase codes come from
the sport definition (e.g. football `FIRST_HALF`, `HALF_TIME`, `SECOND_HALF`; basketball `Q1`…`Q4`, `OVERTIME`;
cricket `FIRST_INNINGS`, `INNINGS_BREAK`, `SECOND_INNINGS`, `SUPER_OVER`). Between regulation and extra periods
the phase is a `BREAK` such as `AWAITING_EXTRA_TIME`. Never combine status and phase (`LIVE_SECOND_HALF` is
forbidden).

### Official assignment (stored, as built in S11-T3a)

`ASSIGNED ──contest.official.remove (reason)──► REMOVED`, for good: the row stays, and the person can be assigned again as
another assignment. Both changes need a published contest that isn't `ENDED`, `CLOSED`, `ABANDONED` or `CANCELLED`. A
postponed contest keeps its officials.

### Lineup

```text
DRAFT ──submit──► SUBMITTED ──approve──► APPROVED ──lock (at start)──► LOCKED
SUBMITTED | APPROVED ──return (reason)──► DRAFT
APPROVED: late changes before the start via lineup.late_change (reason) — stays APPROVED, every revision kept
```
If rules say lineup approval isn't required, `submit` goes straight to `APPROVED`. Every move and late change needs a published
contest that is `NOT_STARTED` or `DELAYED`; after the start only match events change who plays (Q90). Submitting, approving
and changing late check the whole lineup. The start locks an `APPROVED` lineup (S11-T5b); one that isn't approved keeps its status.

### Timeline event (derived effective status — ADR-0002)

`ACTIVE` · `SUPERSEDED` (a later event that is not `REVERSED` has `supersedes_event_id` = this) · `REVERSED` (a
later `ACTIVE` event has `reverses_event_id` = this; docs/architecture/sport-engine.md §3). Offline clients additionally show `PENDING`, `SYNCING`, `REJECTED` locally.

### Result version

```text
DRAFT ──submit──► SUBMITTED ──approve──► APPROVED ──(newer version approved)──► SUPERSEDED
                      └──reject (reason)──► REJECTED   (a new DRAFT is created to fix and resubmit)
APPROVED ──reopen (reason)──► new DRAFT version (the APPROVED one stays official until the new one is approved)
```
Contest result holds `official_version_id`, `pending_version_id`, `dispute_open` (disputes: later slice).
Result methods: `REGULATION`, `EXTRA_TIME`, `OVERTIME`, `SUDDEN_DEATH`, `SHOOTOUT`, `SUPER_OVER`, `WALKOVER`,
`FORFEIT`, `AWARDED`, `NO_RESULT`, `ABANDONED_VOID`.

---

## Data Exchange, Insights, Engagement, Branding

| Machine | States |
|---|---|
| Import job | `CREATED → UPLOADED → MAPPED → VALIDATED → DRY_RUN_COMPLETE → EXECUTING → COMPLETED | COMPLETED_WITH_ERRORS | FAILED`; `CANCELLED` before executing |
| Report run | `QUEUED → RUNNING → COMPLETED | FAILED`; `COMPLETED → EXPIRED` |
| Notification delivery | `PENDING → SENT | FAILED | SUPPRESSED` |
| Brand version | `DRAFT → PUBLISHED → SUPERSEDED` |
| Sponsor campaign | `DRAFT → ACTIVE ⇄ PAUSED → ENDED` (active window also bounded by dates) |

---

## Platform

### Outbox message (stored, in each module's `outbox_messages`)

```text
PENDING ──every consumer handled it (or it has none)──► PROCESSED
PENDING ──attempt failed, attempts < max──► PENDING   (next_attempt_at = now + backoff)
PENDING ──attempt failed, attempts = max──► FAILED
FAILED  ──re-drive (platform.outbox.redrive, reason)──► PENDING   (attempts reset)
```

Delivery state, not a business lifecycle: no status history table. Per aggregate, messages move in `sequence`
order: one stays `PENDING` while an earlier message of its aggregate is not `PROCESSED`. The outbox processor makes the automatic
transitions; the re-drive is a platform action and is audited (docs/architecture/events-and-jobs.md).

---

### Guardian consent (stored, `registry.guardian_consents`, S06-T6a; Q39)

```text
ACTIVE ──withdraw scopes (reason)──► WITHDRAWN   (final; scopes that remain go to a new ACTIVE consent)
```

A consent is recorded `ACTIVE` for a person whose age status on the tenant's date isn't `ADULT`
(`422 PERSON_CONSENT_NOT_NEEDED` otherwise), and not for an archived or deceased person (D9). Withdrawing some or all
of its scopes closes it with who, when and why; when scopes remain, a new `ACTIVE` consent with them is recorded (the
same guardian, date and evidence) and names the closed one (`replaces_consent_id`). A withdrawn consent takes no
change (`409 PERSON_CONSENT_WITHDRAWN`); withdrawing is allowed whatever the person's status or age, and the new
consent it records for the remaining scopes is not a "new consent" in D9's sense (it narrows what was given). Several
consents can be active at once (one per guardian, say; nothing refuses a second from the same guardian); the person's
active scopes are theirs together (owner, S06-T6a plan).

---

### Media asset (stored, `platform.media_assets`, S06-T5a; Q39)

```text
ACTIVE ──remove (by the owning module's action)──► REMOVED
```

`REMOVED` is final: no URL or read serves the asset and it no longer counts toward `STORAGE_GB`. Removing a removed
asset changes nothing. Who and when are on the row (`removed_by_*`, `removed_at`); the owning module's action is
audited. Files stay on storage until a retention job (Later).

---

## Match-day flow (how the machines meet)

```text
Fixture PUBLISHED ─► officials assigned ─► lineups APPROVED ─► readiness passes
   ─► contest LIVE (lineups LOCKED) ─► PERIOD events … scoring events … ─► contest ENDED
   ─► result DRAFT (proposed from score fold) ─► SUBMITTED ─► APPROVED ─► contest CLOSED
   ─► ResultApproved ─► standings recalculated ─► public pages updated ─► notifications
```

Readiness checks are configured by rules (defaults per sport): lineups approved, minimum officials assigned,
venue set, both participants confirmed. A competition manager can override a failed check with a reason.
