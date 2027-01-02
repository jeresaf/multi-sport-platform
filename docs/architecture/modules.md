# Modules — ownership, boundaries and dependencies

This is the map of the backend. Every entity has exactly **one owning module**. Other modules may hold its ID,
consume its integration events, or call its **Contracts** (query interfaces, and a few approved command
interfaces used by imports and seeding) — nothing else. Decision record: ADR-0001.

Each module owns one PostgreSQL schema (Platform also owns `audit`). Modules are created **only when the first
slice that needs them begins** (see "First slice" below).

---

## Dependency order

Arrows point from a module to what it may depend on (upstream). Upstream modules never call downstream ones;
they publish integration events instead.

```text
Platform ◄── everything

Tenancy & Commercial ──► Platform, Sports Configuration (read: sport variants for enablement)
Identity & Access    ──► Platform, Tenancy
Sports Configuration ──► Platform
Registry             ──► Platform, Tenancy, Sports Configuration
Team Operations      ──► Registry, Sports Configuration, Tenancy (the tenant's date, Q64)
Competitions         ──► Registry, Team Operations, Sports Configuration, Tenancy
Match Operations     ──► Competitions, Team Operations, Registry, Sports Configuration, Tenancy (the tenant's date, Q88; its settings, S11-T2a)
Standings & Progression ──► Competitions, Match Operations, Sports Configuration
Insights             ──► (reads) all modules above via Contracts + events; writes only its own projections
Data Exchange        ──► approved command/query Contracts of Registry, Team Ops, Competitions, Match Ops
Engagement           ──► events from any module; Identity (users, preferences); Branding (templates)
Branding & Sponsorship ──► Platform (media), Tenancy (entitlements), Competitions (sponsor associations)
```

The **authorization evaluator** (docs/architecture/authorization.md) is implemented in Identity & Access and
injected everywhere through an interface defined in BuildingBlocks, so modules never reference Identity
directly.

---

## 1. Platform

**Purpose:** cross-cutting foundations that are not business domains.
**Owns:** reference data (countries, currencies, languages, IANA time zones, units); `audit.audit_entries`
(append-only, tenant RLS; written and read across tenants by `PlatformAuditDbContext` on `sp_platform`); media assets (`platform.media_assets`, tenant RLS; files through `IFileStorage`; ADR-0014, ADR-0017); product analytics events; seed runner bookkeeping; transactional email transport (`IEmailSender` and its adapter).
**Provides (Contracts):** `IReferenceData`, `IAuditLog` (also used automatically by AuditScope and the audit middleware),
`IEmailSender` (from integration event consumers only, S03 D13), `IMediaAssets` (store, remove, open, signed URLs,
public paths, stored bytes), analytics recording.
**Also lives here (code, not data):** action catalogue export, error catalogue export, outbox processor host,
seed framework.
**Does not own:** domain statuses, rules, permissions — those stay in their modules (no "constants" bucket).
**Media as built (S06-T5a).** `IMediaAssets` works under the scope's tenant: `StoreAsync(stream, purpose)` reads at most
the purpose's limit (photos 5 MB, evidence 10 MB; `MEDIA_TOO_LARGE`), judges the type by the first bytes
(`MEDIA_TYPE_NOT_ALLOWED`), re-encodes a photo into WebP `THUMBNAIL`/`MEDIUM`/`LARGE` (160/640/1600 px, never
upscaled, EXIF orientation applied and metadata dropped; over 40 megapixels or undecodable: `MEDIA_IMAGE_UNREADABLE`)
or keeps a document as `ORIGINAL` (a PDF as uploaded; a JPEG or PNG re-encoded once at its own size, without its
metadata: review #104 Q1, owner), writes the files under `{tenantId}/{assetId}/` and saves the row without
the request's audit entry (the owning module's save records it). If the owning module's save then fails, the asset
stays `ACTIVE` and unreferenced (owner, T5a plan). `RemoveAsync` marks it `REMOVED`; files stay until a retention job.
`GetSignedUrlAsync` answers a 10-minute URL; `GetStoredBytesAsync` sums active assets. The only `IFileStorage` adapter
is `LocalDiskFileStorage` (`Media:LocalRoot`; Azure Blob with the first deployment, Q41). SkiaSharp is used only in
`Infrastructure/Media` (architecture test). The owning module checks its permission and `STORAGE_GB` before calling.
**Public images as built (S07-T4a, D15).** `ORG_LOGO`, `TEAM_LOGO` and `TEAM_BADGE` are stored `PUBLIC` (visibility
follows the purpose; `ck_media_assets_public_purpose` keeps every other purpose `PRIVATE`): JPEG, PNG or WebP up to
2 MB, at least 64 px on the shorter side (`MEDIA_IMAGE_TOO_SMALL`, checked from the header), WebP `THUMBNAIL`/`MEDIUM`
only, transparency kept. `GetPublicPath(assetId, variant)` builds `/api/public/v1/assets/{assetId}/{thumbnail|medium}`
without a read; that route (`.RequirePublicTenant()`, `OpenPublicAsync`) streams only an active `PUBLIC` asset of the
host's tenant, else `404 MEDIA_NOT_FOUND`, with `Cache-Control: public, max-age=86400`.
**First slice:** S01.
**Absorbs:** pack specs 40 (Audit), 41 (Analytics), 42 (Seed), 43 (Data Governance → enforced as
conventions/tests), Reference Data. Owner's managers: **Constant, Seed, Audit, Data Integrity, Analytics**.

## 2. Identity & Access

**Purpose:** who you are and what you may do.
**Owns:** users and credentials (ASP.NET Core Identity), tenant memberships, invitations, roles,
role → action-code sets, scoped role assignments (`TENANT | COMPETITION | TEAM | CONTEST`), platform staff roles,
the data protection key ring (`identity.data_protection_keys`: cookies and Identity's tokens, S03 D14).
Later: public fan accounts.
**Provides:** authentication (the session cookie, the API's only scheme, and the account API under
`/api/account/v1`, S03-T2), `IPermissionQueries`, the authorization evaluator implementation, the membership check
of tenant resolution (`ITenantMembershipChecker`, through the identity directory, S03-T4), membership queries
(e.g. "users with role X in scope Y" for notifications). The actor context (`ActorContext`, `ICurrentActor`) stays
in BuildingBlocks: the Host sets it from the principal's `sub`, and Identity never sets it.
**Does not own:** Person biodata (a user *may* be linked to a Person in Registry by ID), entitlements, tenant
lifecycle.
**First slice:** S03.
**Absorbs:** gap in the pack (users/roles were unspecified); the pack's permission lists become action codes.

## 3. Tenancy & Commercial

**Purpose:** customers and what they've paid for.
**Owns:** tenants (lifecycle + history), tenant domains, tenant settings (time zone, locale, currency,
public visibility, policies such as "minor consent required for registration"), enabled sports per tenant,
entitlement definitions, plans, plan entitlements, subscriptions (periods), tenant entitlement overrides, usage
counters.
**Provides:** `ITenantDirectory` (resolve by host/slug/id), `ITenantAccess` (computed access mode:
`FULL | READ_ONLY | BLOCKED`; step 1 for an action, asking Identity's `ITenantSetupAccess` for a `PROVISIONING` tenant; `GetAccessAsync`: status, mode, time zone and current subscription period, S04-T2b), `IEntitlements` (effective value with its source, `CanUse`, `GetLimit`, `CheckQuota`; for the scope's tenant, cached inputs, S04-T3a2), enabled sports; `ITenantSettings` (the tenant's `minor_registration_consent`, S09-T4b1, and `starting_soon_minutes`, S11-T2a, under the scope's tenant); `IQuotaUsage` with `AddQuotaUsage<TCounter>(code)`, which a module implements to count a quota's items for the usage reads (Identity: `MAX_STAFF_USERS`, S04-T3b1; Tenancy: `MAX_ENABLED_SPORTS`, S05-T5a2); `IEnabledSports` (the scope's tenant's enabled variants and since when, `IsEnabledAsync`; S05-T5a2: `tenancy.tenant_sports`, one row per enablement, variants checked through Sports Configuration's `ISportDefinitions`). Usage-counter tables wait for a count too costly to take live (storage); until then the module that owns the items counts them under a per-tenant lock (S04 D12).
**Does not own:** branding (module 13), users (module 2), billing/payment processing (out of scope).
**First slice:** S02 (tenants), S04 (plans & entitlements), S05 (sport enablement).
**Absorbs:** pack specs 06, 07. Owner's managers: **Tenant, Subscription/Feature**.

## 4. Sports Configuration

**Purpose:** what sports and competition formats are, and the rules templates that combine them.
**Owns (platform-global, no tenant_id):** sport definitions (versioned, hashed; seeded from repo YAML embedded under
`Definitions/Sports`, checked by JSON Schema and the reference rules in code at Host startup, S05-T1a; stored in
`config.sport_definitions` with the RFC 8785 content hash, immutable per version, S05-T1b1),
scoring-family engine registry, format definitions (seeded from repo YAML under `Definitions/Formats`, checked by JSON
Schema and the generator rules in code at Host startup; stored in `config.format_definitions`, immutable per version,
S05-T3a) + fixture generators, ruleset templates and their parameter schemas, tiebreaker catalogue.
**Provides:** `ISportDefinitions` (as built: published variants at their latest version; the resolved, typed
definition by variant and optional version, kept in memory until restart; over HTTP, S05-T1b2: `GET
/api/admin/v1/sports` and `…/sports/{variant}?version=` with `sport.read`, the same under `/api/platform/v1` with
`platform.sport.read`, the definition's `ETag` its content hash, `SPORT_DEFINITION_NOT_FOUND`), `IScoringEngines` (as built, S05-T2a: the engine by `scoring_family` and the generic
`Fold` of a timeline into `ContestLiveState`; the engine contract and its input types are in Contracts' `Engines`),
`IFormatDefinitions` (as built, S05-T3a: published formats at their latest version; the typed format by code and
optional version, kept in memory until restart; over HTTP: `GET /api/admin/v1/formats` and `…/formats/{code}?version=`
with `format.read`, the same under `/api/platform/v1` with `platform.sport.read`, the format's `ETag` its content
hash, `FORMAT_DEFINITION_NOT_FOUND`; what each generator reads is `FormatGeneratorKinds` in Contracts' `Formats`),
`IFormatGenerators` (as built, S05-T3b: pure functions of a format, the ordered entrant keys, its parameters and a
`ulong` seed → stages, rounds and pairings (entrant, `WINNER_OF`/`LOSER_OF` slot, or bye) with an output hash over the
inputs and the structure; Contracts' `Formats.Generation`; no endpoint until the draws of S09/S10),
`IRulesetTemplates` (as built, S05-T4a: published ruleset templates at their latest version; the typed template by
code and optional version, with its editable parameters and their defaults, kept in memory until restart; the
tiebreaker catalogue; over HTTP: `GET /api/admin/v1/ruleset-templates` and `…/ruleset-templates/{code}?version=` with
`ruleset.read`, the same under `/api/platform/v1` with `platform.sport.read`, the template's `ETag` its content hash,
`RULESET_TEMPLATE_NOT_FOUND`; Contracts' `Rulesets`),
`IRulesetResolver` (as built, S05-T4b: a template and version, one of its formats with its parameters, and the
changes a competition makes → the effective-rules snapshot with its canonical JSON and hash, or every problem on its
field; nothing stored; over HTTP: `POST /api/admin/v1/ruleset-templates/{code}/preview` with `ruleset.read`; Contracts'
`Rulesets`).
**Does not own:** any tenant data, competitions, fixtures, results.
**First slice:** S05.
**Absorbs:** pack specs 03, 04, 05. Owner's systems: **Sports Management System, Competition Format
Management System**. Details: docs/architecture/sport-engine.md, docs/domain/formats.md,
docs/domain/rulesets.md.

## 5. Registry

**Purpose:** the canonical records of people, organisations, teams and venues — the base for future national
registers.
**Owns:**
- **People:** Person (biodata with field classification), aliases, external identifiers, duplicate candidates,
  merge records, guardian consent (minors), public-profile settings.
- **Role profiles:** athlete profiles (per sport variant), staff profiles (role capabilities), official profiles
  (role capabilities per sport, grades/licences, availability).
- **Organisations:** clubs, schools, academies, federations, companies (+ parent/child relationships).
- **Teams:** persistent playing identities (name, short name, slug, logo, badge, motto, colours, sport variant,
  category e.g. Senior Men/U19 Women, parent organisation, home venue, aliases).
- **Venues:** location, time zone, capacity, surfaces, supported sports.
**Provides:** summaries for other modules (`IPeopleDirectory`, `IOrganisationDirectory`, `ITeamDirectory`,
`IVenueDirectory`), duplicate
check, approved commands for imports (`IRegistryCommands`), external-ID lookup.
**Does not own:** who plays for whom (Team Operations), who is entered in a competition (Competitions).
**As built (S06-T1b):** the people reads under `/api/admin/v1/people` (the directory, a person's record, the private
read, the status history) and `IPeopleDirectory.GetSummariesAsync(ids)` in Contracts: id, display name, status and age
status of the scope's tenant's people, with no name parts and no date of birth. The directory checks no action; the
calling module checks its own. Whether a person is a minor is computed on the tenant's date on every read
(`AgeStatus`: `ADULT`, `MINOR`, `UNKNOWN` without a date of birth).
**As built (S06-T2a):** the duplicate check, `POST /api/admin/v1/people/duplicate-check`, and
`registry.duplicate_decisions` (data-conventions.md, Duplicate prevention). `DuplicateFinder` is what create and
update run again under their lock (S06-T2b, T3).
**As built (S06-T2b):** `POST /api/admin/v1/people` creates a person after the check: the check answers a token
(Data Protection, 30 minutes), create runs the check again under `registry.people:<tenantId>`, and proceeding past
candidates records "not the same person" decisions (data-conventions.md, Duplicate prevention).
**As built (S06-T3a):** `PUT /api/admin/v1/people/{id}` replaces the biodata; a change to what the check compares
needs a check run with `personId` and runs it again under the same lock. The lifecycle actions (`deactivate`,
`reactivate`, `archive`, `unarchive`, `mark-deceased`) move the person along docs/domain/state-machines.md and write
`person_status_changes`.
**As built (S06-T3b):** `POST …/people/{id}/aliases` and `…/aliases/{aliasId}/remove`, `POST
…/people/{id}/external-identifiers` and `…/external-identifiers/{identifierId}/end`. An archived or deceased person
takes no new alias or identifier (`Person.EnsureAcceptsNewChildren`, which T4–T6 reuse for profiles, consents and
photos); removing and ending stay allowed. A new identifier is checked exactly (authority and value, ended ones
included) under `registry.people:<tenantId>`.
**As built (S06-T4a):** athlete profiles (`registry.athlete_profiles`) and the profiles' status history
(`registry.profile_status_changes`, append-only, one table for every kind) are children of the person: each change
moves the person's version, and `POST …/people/{id}/athlete-profiles`, `PUT …/athlete-profiles/{profileId}` and `POST
…/athlete-profiles/{profileId}/status` answer the person. `SportCodes` checks a new profile's variant through
Tenancy's `IEnabledSports` and every position code through Sports Configuration's `ISportDefinitions` (the latest
definition); the API carries codes, and labels come from `GET /sports/{variant}`. The directory filters by `profile`
and `variant`; duplicate-check candidates carry their athlete variants.
**As built (S06-T4b1):** staff profiles (`registry.staff_profiles`, one open per person) with their capabilities
(`registry.staff_capabilities`: variant, a `staff_roles` code of its definition, optional qualification; 1–10, one per
variant and role) are children of the person in the same way (`POST …/staff-profiles`, `PUT …/staff-profiles/{profileId}`
replacing the capabilities as a whole, `POST …/staff-profiles/{profileId}/status`). `SportCodes` checks a capability's
variant through `IEnabledSports` unless the profile already holds it, and its role through `ISportDefinitions`. The
directory's `variant` matches an athlete profile's variant or a staff capability's.
**As built (S06-T4b2):** official profiles (`registry.official_profiles`, one open per person) with their capabilities
(`registry.official_capabilities`: variant, an `official_roles` code of its definition, optional grade, licence number
and licence valid-until date; 1–10, one per variant and role) work as staff profiles do (`…/official-profiles`). The
person read shows `licenceExpired` on the tenant's date; nothing blocks on it in S06. The directory takes
`profile=OFFICIAL`, and `variant` also matches an official capability's.
**First slice:** S06 (people), S07 (organisations, teams, venues).
**As built (S06-T6b):** the public profile (`POST …/people/{id}/public-profile/enable` and `…/disable`; turning it on
needs `PUBLIC_PROFILE` consent unless the person is an adult on the tenant's date) and the module's first public reads,
`GET /api/public/v1/people/{id}` and `…/photo?variant=` under the request host's tenant. Both decide what to show with
`PublicExposure` on every request (status, flag, age status, active consent scopes); the photo route streams the
variant from Platform media with `Cache-Control: public, max-age=300`.
**As built (S06-T1a):** schema `registry`, every table tenant-owned (RLS): `persons` (classified columns, name keys),
`person_aliases`, `person_status_changes` (append-only), `external_identifiers`. No endpoints or Contracts yet.
**As built (S07-T1a, T1b-1):** venues (`registry.venues`, `registry.venue_status_changes`, append-only) under
`/api/admin/v1/venues`: the duplicate check, create and `PUT …/{id}` (a whole replacement in every status; a change to
the name, city or coordinates runs the lighter warning again under `registry.venues:<tenantId>`, data-conventions.md),
the record (`ETag`), `POST …/{id}/status` (the venue machine, state-machines.md) and `…/{id}/status-changes`.
`RegistryDbContext` answers the conflict of the root whose version failed (`PERSON_…`, `VENUE_CONCURRENCY_CONFLICT`).
**As built (S07-T1b-2, T1c):** `GET /venues` (search by name, current alias and an identifier's exact value);
`registry.venue_aliases` and `VENUE` external identifiers (`…/{id}/aliases`, `…/{id}/external-identifiers`); and
`IVenueDirectory.GetSummariesAsync(ids)` in Contracts: id, name, short name, time zone, city, country, supported
variants and status, the scope's tenant only, no action checked.
**As built (S07-T2a):** organisations (`registry.organisations`, `registry.organisation_status_changes`, append-only)
under `/api/admin/v1/organisations`: the duplicate check, create (the lighter warning under
`registry.organisations:<tenantId>`, data-conventions.md) and the record (`ETag`, the primary venue as id, name and
slug). A primary venue is the tenant's own (composite foreign key). `ORGANISATION_CONCURRENCY_CONFLICT` joins the
per-root conflicts. S07-T2b-1: the update (`PUT`, a correction in every status; the warning again when a name, the
type or the city changes, under the same lock), the lifecycle (`POST …/status`, state-machines.md) and the status
history (`GET …/status-changes`). S07-T2c-1: the parent (`POST …/parent`, `registry.organisation_parent_links` with
dated links; the cycle check under the same lock) and its history (`GET …/parent-links`). S07-T2c-2: the record shows
the current `parent` and `children` (archived children left out); the directory takes `parentId` (direct children).
S07-T2d: `registry.organisation_aliases` and `ORGANISATION` external identifiers (`…/{id}/aliases`,
`…/{id}/external-identifiers`; the record shows both), the directory's `q` by current alias and an identifier's exact
value, current aliases in the duplicate warning on both sides, and `IOrganisationDirectory.GetSummariesAsync(ids)` in
Contracts: id, display name, short name, type, status and logo asset ID, the scope's tenant only, no action checked.
**As built (S07-T3a):** teams (`registry.teams`, `registry.team_status_changes`, append-only) under `/api/admin/v1/teams`:
the duplicate check, create and the record (`ETag`, the organisation and home venue as id, name and slug). The variant is
enabled for the tenant (`IEnabledSports`) and never changes; the category is three generic codes (`gender_category`,
`age_group`, `level`). Create holds `registry.teams:<tenantId>` while it checks the slug, `MAX_TEAMS` (`TeamCount`,
registered with `AddQuotaUsage`: teams `ACTIVE`, `INACTIVE` or `SUSPENDED`) and the lighter warning (the same variant and
category only). The organisation and home venue are the tenant's own (composite foreign keys).
`TEAM_CONCURRENCY_CONFLICT` joins the per-root conflicts.
**As built (S07-T3b-1):** update (`PUT`, every status, not the variant or the name: another name is
`TEAM_RENAME_REQUIRED`; a change to the short name, the category or the organisation runs the warning again under the
lock), the lifecycle (`POST …/status`, `TeamTransitions`; a reform or an unarchive to a status that counts checks
`MAX_TEAMS` under `registry.teams:<tenantId>`) and the status history read. A variant disabled since doesn't stop
either. Duplicate candidates carry the organisation (id, display name, slug).
**As built (S07-T3b-2):** the directory (`GET /teams`: `q` by name or short name, `variant`, `organisationId`, the three
category codes, `status`; sorted by name, then category — age group, gender, level in declared order — then ID; the
cursor carries the category rank, `TeamOrder`). The organisation record lists its teams (archived ones left out) in the
same order.
**As built (S07-T6a-1):** the admin directory also takes `homeVenueId` (the teams whose home venue it is, for the venue's
Teams tab; beyond D19, owner); the public team list doesn't.
**As built (S07-T3c):** `registry.team_aliases` (former names, nicknames, spellings). `POST …/{id}/rename`
(`effectiveOn` after the current name's start, not after the tenant's today) keeps the old name, with its short name and
code, as a `FORMER_NAME` alias dated from the old `name_since` to the day before; the slug stays; a change to the name's or
short name's key runs the warning again under `registry.teams:<tenantId>`. `…/{id}/aliases` adds and removes nicknames
and spellings; former names are never removed. `Team.NameOn(date)` answers the name, short name and code on a date (the
first name before `name_since`). The record shows `formerNames` (`PUBLIC`) and
`aliases` (`INTERNAL`); the directory's `q` and the duplicate warning (`LIKELY`, both sides) match current aliases,
former names included. Disbanded and archived teams
take no new name or alias (`TEAM_DISBANDED`, `TEAM_ARCHIVED`).
**As built (S07-T3d):** team external identifiers (`…/{id}/external-identifiers`, add and end; `TEAM` in
`registry.external_identifiers`), shown on the record (`INTERNAL`) and matched exactly by the directory's `q`, ended
ones included. `ITeamDirectory.GetSummariesAsync(ids, onDate?)` in Contracts: id, the name, short name and code on that
date (`Team.NameOn`; the current ones without a date), variant, category codes, organisation id, status, slug, logo and
badge asset IDs, with its own `TeamStatus`, `GenderCategory`, `AgeGroup` and `TeamLevel`; the scope's tenant only, any
status, no action checked.
**As built (S07-T4b):** logos and badges (D15) through Platform media: `PUT`/`DELETE …/organisations/{id}/logo`,
`…/teams/{id}/logo`, `…/teams/{id}/badge` store `ORG_LOGO`, `TEAM_LOGO`, `TEAM_BADGE` assets (`PUBLIC`) after the
`STORAGE_GB` check (`RegistryMedia`, shared with person photos and consent evidence), name the new asset, then mark the
old one `REMOVED`. A dissolved or archived organisation, or a disbanded or archived team, takes no new image; removing
works in any status. The organisation and team reads carry the images' signed URLs (`RegistryImageUrls`).
**As built (S07-T5a):** public reads of organisations and venues under the request host's tenant (D17):
`GET /api/public/v1/organisations` and `…/venues` (one status, `ACTIVE` by default, never `ARCHIVED`; search on public
names only) and `…/{idOrSlug}` (a UUID is an ID, anything else a slug), `PUBLIC` fields only, cacheable for a minute.
An archived record is not found; an archived primary venue or parent is embedded as null. Logos are linked by the
public asset route's paths (`PublicImages`, through `IMediaAssets.GetPublicPath`), in the directory too.

**As built (S07-T5b):** public reads of teams, as organisations' and venues': `GET /api/public/v1/teams` (`q`,
`variant`, `organisationId`, `genderCategory`, `ageGroup`, `level`, `status`, `limit`, `cursor`; the admin directory's
order) and `…/teams/{idOrSlug}` with the organisation and home venue (null when archived), the former names with their
dates, and the logo and badge as public paths. `q` matches the name, the short name and a former name; never a
nickname, a spelling or an identifier.
**As built (S08-T1a):** `IPeopleDirectory.GetRoleProfilesAsync(ids, variant)` in Contracts: for each person of the
scope's tenant, the open athlete profile for the variant (status, primary position) and the open staff profile's
capabilities in it (role, status); archived profiles left out, no action checked. **S11-T1** adds the open official
profile's capabilities in the variant (role, grade, last day of the licence, status; never the licence number) and
`PeopleSearchFilter.Officials(variant, role)` for `SearchAsync`.
**As built (S09-T4b1):** `IPeopleDirectory.GetEligibilityFactsAsync(ids, onDate, ageReferenceDate)` in Contracts: per
person of the scope's tenant, the status, the age status on `onDate`, the age in whole years on the reference date
(null without a date of birth) and the scopes of the guardian consents active on `onDate` (given on or before it, not
withdrawn; `PersonConsentScope`); never the date of birth.
**As built (S08-T4b):** `IPeopleDirectory.SearchAsync(text, filter, limit)` in Contracts: the scope's tenant's people
matching `text` as the directory's `q` does (name or alias by prefix or similarity, an external identifier exactly; the
shared `PeopleSearch`), archived people left out, optionally only those with a non-archived athlete profile in a variant
or a non-archived staff profile with a capability in a variant (and role); with `Past` (a past membership, S08 D3) no
profile is required and archived people are kept. Sorted by last name, first name, at most `limit`, with `HasMore`.
Each candidate has id, display name, birth year (the year only), age status, status and the status of the profile the
filter names (null without one). No action checked.
**As built (S08-T6a):** `ITeamDirectory.FindBySlugsAsync(slugs)` in Contracts: the scope's tenant's teams with those
slugs (current names), any status, no action checked; for Team Operations' DEMO seeder (D21).
**As built (S09-T3b):** `ITeamDirectory.SearchAsync(text, variant, limit)` in Contracts: at most `limit` of the scope's
tenant's teams of the variant that aren't archived, matched as the Teams directory's `q` (one shared `TeamSearch`), in
the directory's order, with `hasMore`; no action checked; Competitions' entrant candidates (S09 D16).
**As built (S10-T1a):** for Match Operations, no action checked: `IVenueDirectory.SearchAsync(text, variant, limit)`,
at most `limit` venues neither closed nor archived, matched as the Venues directory's `q` (one shared `VenueSearch`),
those listing the variant first, then in the directory's order, with `hasMore`; `VenueSummary.Slug` and
`TeamSummary.HomeVenueId` (the home venue now, whatever its status);
`ITeamDirectory.GetSummariesOnDatesAsync(teams and days)`, each team as it was on each day, with one read.
**Absorbs:** pack specs 08–14. Owner's systems: **Player Management System**, the identity half of
**Team Management System**. Owner's rule "duplicate players within the same tenant should be avoided at all
costs" is implemented here (docs/build/slices/S06-people-registry.md).

## 6. Team Operations

**Purpose:** the permanent, effective-dated relationships that make a team.
**Owns:** player memberships (start/end, status, position, default shirt number, loan flag), staff
assignments (role, start/end), transfers and loans (later: windows, approvals), team documents (later).
**Provides:** `ITeamMembers` (members on a date, membership history), `TeamMembershipChanged`,
`TransferCompleted` events, approved commands for imports.
**Does not own:** competition rosters (Competitions, ADR-0008), people/team identity (Registry).
**First slice:** S08 (memberships, staff), S24 (transfers).
**As built (S08-T1a):** schema `teamops`; it references the Contracts of Registry (people, teams, role profiles),
Sports Configuration (positions) and Tenancy (the tenant's date, its own `TenantToday`, Q64); an architecture test
(`ModuleDependencyTests`) holds every module to the arrows above. `teamops.player_memberships` (its own root, with
`player_membership_status_changes`, append-only): `POST /api/admin/v1/teams/{teamId}/player-memberships` (current or
past; with `endCurrent`, a move ends the person's current membership the day before, in one save and one audit entry),
`GET …/player-memberships` (open by default, `status`, `onDate`) and `GET …/{membershipId}` (with its history);
`POST …/{membershipId}/suspend`, `/reinstate` and `/end` (S08-T1b-1; no lock: none takes a place or a number). One
person's memberships in one team never share a day, whatever the loan flag (Q66; `EXISTS` names it in `current`, Q69). A
membership ended as `ADDED_IN_ERROR` is void: kept, but in no rule and no one's membership on any day (Q68); an ended one recorded by mistake can be voided too (Q70). `PUT …/{membershipId}`
(S08-T1b-2) corrects an open membership's start, position and number, checked again only where they change. The
concurrency rule and the shirt numbers are checked under `teamops.memberships:<tenantId>` (create and update) with the
tenant's team rules: `teamops.team_policies` (one row per tenant, its own root; the defaults `ONE_PER_VARIANT` and
`REFUSE` at version 0 until the first `PUT /api/admin/v1/team-policies`); `ANY` keeps only the same-team rule, `WARN`
lets a taken number through with `shirtNumberReviewed`. `teamops.staff_assignments` (S08-T2; its own root, with
`staff_assignment_status_changes`, append-only): `POST`/`GET /api/admin/v1/teams/{teamId}/staff-assignments`, `GET
…/{assignmentId}` and `POST …/{assignmentId}/suspend`, `/reinstate` and `/end`; the role is a `staff_roles` code of the
team's variant and a current assignment needs an active staff capability for it (`GetRoleProfilesAsync`). A person may
hold several roles and teams; one person's assignments to one role in one team never share a day, open or past (owner,
as Q66), checked under `teamops.staff:<tenantId>`. `ADDED_IN_ERROR` voids as for players; `LOAN_RETURNED` is refused.
Contracts (S08-T4a): `ITeamMembers.GetPlayersAsync(teamId, onDate)` and `GetStaffAsync(teamId, onDate)` (the members
on a day, a suspended one included) and `GetHistoryAsync(personId)` (newest first); void memberships are left out of
all three. `TeamMembershipChanged.V1` (tenant, membership, kind `PLAYER`/`STAFF`, team, person, variant, status, dates,
change `CREATED`/`UPDATED`/`SUSPENDED`/`REINSTATED`/`ENDED`/`VOIDED`) is raised by the membership or assignment on every
change (an update that changes nothing raises none) and written to the `teamops` outbox in the same save; a move
publishes two. Each event carries the membership's whole state after the change, and only one membership's events are
ordered: a move's `CREATED` may arrive before its `ENDED`, so consumers must not rely on order across memberships.
`GetStaffAsync` sorts by role code; a screen wanting the definition's role order sorts itself. No consumer until S09's
rosters.
Reads (S08-T4b): `GET /api/admin/v1/teams/{teamId}/player-candidates?q=` and `…/staff-candidates?q=&role=` (the add
forms' searches, scoped by the team: at most 20 people with the athlete profile, or the staff capability for the
variant and role (with `past=true`, anyone, archived people included), each with the profile's status and their open
memberships or assignments in the variant, the team named as now, and `hasMore`), and
`GET /api/admin/v1/people/{personId}/player-memberships` and `…/staff-assignments` (every membership of the person in
every team and variant, void ones included, newest first, each team named as on the start date; tenant-wide only).
DEMO seed (S08-T6a): `teamops.demo.memberships` (order 40, after Registry's teams) from the embedded
`Seed/Demo/Data/demo-memberships.json`, through `player_membership.create` and `staff_assignment.create` as the system
(docs/product/pilot-customer.md, "Demo memberships").
**Absorbs:** pack specs 15, 17, and the missing staff-assignment piece. Owner's managers: **Staff Manager,
Transfer Manager** (Roster Manager's UI lives on the team page; its data is in Competitions).

## 7. Competitions

**Purpose:** competitions, their editions/seasons, who is entered, and the structure they play in.
**Owns:** competitions (persistent identity), editions (dates, bound configuration, frozen effective-rules
snapshot, lifecycle), registrations, **entrants** (approved registrations — the team or athlete that appears in
fixtures and standings), **rosters** and roster members, eligibility evaluations (+ overrides), stages,
groups/pools, rounds, bracket slots, seeding and draw records.
**Provides:** `ICompetitionDirectory` (editions with their competition's names; archived competitions),
`ICompetitionStructure` (edition, effective rules snapshot, stages/groups/rounds/slots, approved entrants), `IRosters`
(eligible roster members for lineups), scope chain for authorization, events (`EditionRulesFrozen`,
`EditionRulesAmended`, `EditionCancelled`, `RegistrationApproved`, `EntrantRemoved`, `RosterLocked`,
`StageStructurePublished`).
**Does not own:** fixtures and results (Match Operations), standings (Progression).
**First slice:** S09.
**As built (S09-T1a):** schema `competition`; it references the Contracts of Platform (media), Registry (the governing
organisation), Sports Configuration and Tenancy (enabled variants). `competition.competitions` (its own root, with
`competition_status_changes`, append-only): a variant fixed at creation, a name unique per variant among competitions
that aren't archived (by name key: case, accents, punctuation and word order ignored; checked under
`competition.competitions:<tenantId>` and backed by a partial unique index), a short name, a slug proposed from the
name and never changed (`-2`, `-3` among every status), an optional governing organisation (any of the tenant's that
isn't archived, kept if archived later), a description and a logo. `POST`/`GET /api/admin/v1/competitions` (the
directory: `q`, `variant`, `status`, archived left out by default, keyset paging by name), `GET`/`PUT
…/{competitionId}`, `POST …/{competitionId}/status` (reason always), `GET …/status-changes` and `PUT`/`DELETE
…/logo` (`COMPETITION_LOGO`, public, the rules of a team badge). Endpoints with `{competitionId}` are scoped by the
competition. **S09-T1b:** `CompetitionScopeChain` provides the `COMPETITION` scope (no ancestors; a role is held at a
competition of the tenant that isn't archived; named by its name), so Identity assigns and invites at a competition.
**S09-T2b:** `competition.editions` (with `edition_status_changes`, append-only; a creation row for now): a label
(≤ 50, unique per competition among editions that aren't cancelled, by a trimmed, lower-cased key with single spaces;
`EDITION_LABEL_TAKEN` with `heldBy`), a slug proposed from the label and never changed, start and end days, optional
registration days (each on or before the end, opens ≤ closes), an entry mode (`REGISTRATION` or `DIRECT`) and the draft
rules: the request (template and format codes and pinned versions, parameters, overrides as `jsonb`), the snapshot's
canonical JSON (`text`, so its bytes stay as hashed) and its `sha256:` hash. Rules resolve through Sports
Configuration's `IRulesetJsonResolver` (Contracts; the preview's own reader), so an edition's hash equals the preview's
for the same request. `POST …/{competitionId}/editions` (only for an `ACTIVE` competition, else
`COMPETITION_UNAVAILABLE`; `MAX_ACTIVE_EDITIONS` checked and counted under `competition.editions:<tenantId>`; Tenancy
reads the count through `IQuotaUsage`), `GET`/`PUT …/editions/{editionId}` (a draft only; the rules are resolved again
and the template's latest version pinned when the request names none), and `GET …/{competitionId}` lists its editions
(latest start first).
**S09-T2c:** the edition's lifecycle (`POST …/editions/{editionId}/registration/open`, `…/registration/close`,
`…/cancel` with a reason; start comes with S09-T5b) and its rules versions: `competition.edition_rules` (append-only,
RLS), one row per version with the resolver's inputs, the snapshot's canonical text and hash, a reason (null for
version 1), the actor and `effective_from` (the instant it was stored). The first move out of `DRAFT` stores version 1
(cancelling a draft too); `POST …/rules/amendments` (`overrides` and a reason only; the template, format, versions and
parameters stay) stores the next; `editions.current_rules_version` names the current one and the edition's `rules_*`
columns mirror it. `GET …/rules` answers the draft snapshot, or every version newest first, each read through Sports
Configuration's `IRulesSnapshots` and answered as its `RulesSnapshotResponse` (moved to Sports Configuration's
Contracts so both answer one shape). Events (Contracts' `Editions`): `EditionRulesFrozen.V1` and
`EditionRulesAmended.V1` (IDs, version, hash, `effectiveFrom`), published from the edition's domain event; no consumer
yet.
**S09-T3a:** `competition.registrations` (RLS, the child of an edition; `team_id` without a foreign key, checked
through Registry's `ITeamDirectory`; with `registration_status_changes`, append-only): status, source (`DIRECT`,
`APPLIED`), submitted and decided instants, the decision's reason, a note. One registration per team and edition that
isn't withdrawn or rejected (checked under `competition.registrations:<tenantId>`, backed by a partial unique index;
`REGISTRATION_EXISTS` with `current`). The competition's door under `…/editions/{editionId}/registrations`: `POST` (a
direct entry, `APPROVED` at once), `POST …/{registrationId}/approve|reject|waitlist|withdraw|disqualify`, `GET` (the list,
`status` filter) and `GET …/{registrationId}` (with its history), each team named as it was on the edition's start.
Every change share-locks the competition's and the edition's rows; approving and entering count the entrants against
the format's `participants.max` (Sports Configuration's `IFormatDefinitions`; `EDITION_ENTRANTS_FULL`). The edition read
counts approved, submitted and waitlisted registrations. Events (Contracts' `Registrations`):
`RegistrationApproved.V1` and `EntrantRemoved.V1` (IDs and `removal`: `WITHDRAWN` or `DISQUALIFIED`), published from
the registration's domain events; no consumer yet.
**S09-T3b:** the team's door under `/api/admin/v1/teams/{teamId}/…`, scoped by `TEAM` (D15): `GET open-editions`
(editions of the team's variant in `REGISTRATION_OPEN` whose competition isn't archived, with the team's registration
there), `GET competition-entries` (the team's registrations, newest first, with their editions), `POST registrations`
(apply: a `DRAFT`, `APPLIED`), `POST registrations/{registrationId}/submit|withdraw`. Applying and submitting need
`REGISTRATION_OPEN` (`EDITION_REGISTRATION_CLOSED`); an unknown team is `COMPETITION_TEAM_NOT_FOUND` and another team's
registration `REGISTRATION_NOT_FOUND`. The competition's `GET …/editions/{editionId}/entrant-candidates?q=&limit=` asks
Registry's `ITeamDirectory.SearchAsync` for the competition's variant and adds each team's registration that holds its
place. Changes take the same locks as the competition's door.
**S09-T4a1:** `competition.rosters` (RLS, one per registration by a composite one-to-one key, created `DRAFT` by a
`RegistrationBecameEntrant` subscriber in the approval's save), `roster_entries` (a person, the membership it came from,
a shirt number and position; `REMOVED` keeps the day and reason; partial unique indexes on the active person and number)
and `roster_status_changes` (append-only). It now references Team Operations' Contracts (`ITeamMembers`: the team's
players on the roster's day). Entry changes take the advisory lock `competition.rosters:<tenantId>`, then the
competition, edition and registration rows `FOR SHARE`, so a person is on one roster per edition and a withdrawal or
cancel can't cross a change. Routes under `…/editions/{editionId}/rosters` (list, read, candidates, entries) and
`/teams/{teamId}/rosters/{rosterId}` (the same but the list). The edition read counts rosters by status;
`competition-entries` shows each registration's roster.
**S09-T4a2:** the roster's lifecycle: `…/submit` through either door, `…/approve`, `…/return`, `…/lock`, `…/reopen` through
the competition's, with the entry changes' locks and `If-Match`. Locking publishes `RosterLocked.V1` (Contracts
`Rosters/`, outbox aggregate `Roster`).
**S09-T4b1:** eligibility v1 (`RosterEligibility`): append-only `eligibility_evaluations` per active entry, from Team
Operations' `ITeamMembers` (memberships on the roster's day), Registry's `IPeopleDirectory.GetEligibilityFactsAsync`,
Tenancy's `ITenantSettings` and the edition's current rules. Evaluated on add, submit, approve, lock and
`…/eligibility/recheck` (both doors); only the outcome and its codes are stored (ADR-0015). **S09-T4b2:** append-only
`eligibility_overrides` (competition's door), read with the evaluations by `RosterEligibility.CurrentAsync`.
**S09-T4c:** consumes Team Operations' `TeamMembershipChanged.V1` (`competitions.roster_eligibility`, players only) to
evaluate the person's entries on current rosters again; `POST …/editions/{editionId}/rosters/lock` locks every approved
roster; Contracts `IRosters.GetRosterAsync(editionId, teamId, onDate)` gives a roster's status and its entries active on
the day with their eligibility on it (null without a roster). **S11-T1:** `IRosters.CheckEligibilityAsync(editionId,
teamId, personIds, onDate)` judges the entries active on a contest's day afresh, with the recheck's rules and any override
that holds, answers the result without its reasons and stores nothing.
**S09-T5a:** draws and the structure: `draws` → `stages` → `rounds` → `pairings` (append-only, one set per draw) built by
Sports Configuration's `IFormatGenerators` from the edition's rules snapshot and its approved entrants;
`editions.current_draw_id` and `structure_status` name the structure; `GET …/editions/{editionId}/structure` and
`…/draws`, `POST …/structure/draw` and `…/draw/override`.
**S09-T5b1:** `POST …/structure/publish` (a stale draw refused, a draft's rules frozen first) and `…/structure/reopen`
(reason), `POST …/editions/{editionId}/start`; append-only `structure_status_changes` (every draw, publish and
reopen); Contracts event `StageStructurePublished.V1` (no consumer: S10 generates fixtures on request, and reads the structure
then).
**S09-T5b2:** Contracts `ICompetitionStructure.GetAsync(editionId)`: the edition, its frozen rules versions with their
`RulesSnapshot`, its approved entrants and, once published, the structure (draw ID and hash; stages, rounds and
pairings with their IDs). `Competitions.Contracts` references `SportsConfiguration.Contracts` for the snapshot and the
stage and pairing kinds. **S11-T5a:** `GetOutlinesAsync(editionIds)`: status, rules versions and entrants of many editions at once.
**S10-T1a:** Contracts `ICompetitionDirectory`, no action checked: `GetEditionsAsync(ids)` and
`FindEditionAsync(competitionSlug, editionSlug)` (label, slug, dates and status, with the competition's names, slug,
variant, logo and whether it is archived; any status), `ExistsAsync(competitionId)` (any status, S11-T2b2) and `ListArchivedIdsAsync()` (the archived competitions, for
public reads to leave out). A pairing's entrant side gives its team, a removed entrant's too. Contracts event
`EditionCancelled.V1`, published by `edition.cancel` after a draft's `EditionRulesFrozen.V1` (consumed by
Match Operations' `operations.edition_cancelled`, S10-T3b2).
**S10-T4a:** `POST …/{competitionId}/editions/single-contest` adds the edition of one contest in one transaction under
`competition.editions:<tenantId>`: direct entry, both teams entered, drawn home and away as sent, published and started,
through the domain methods of those steps, so with their histories and events. **S10-T4b:** `GET
…/{competitionId}/team-candidates?q=&limit=` is `entrant-candidates` without an edition.
**S10-T5a:** the module's first public reads, under the request host's tenant: `GET /api/public/v1/competitions` (by
name, paged, `variant`) and `…/{idOrSlug}` with its public editions, the latest start first. A competition is public
while it isn't archived and has a public edition; an edition once it has left `DRAFT`, so never one cancelled from there
(its status history tells). `PUBLIC` fields only, the logo by its public paths, cacheable for a minute.
**Absorbs:** pack specs 16, 18–22. Owner's system: **Competition Management System** (+ roster data).

## 8. Match Operations

**Purpose:** everything about individual contests, from fixture to official result. One module because every
part acts on the same Contest and must stay consistent (ADR-0001, ADR-0002).
**Owns:**
- **Fixtures:** contests, contest participants (each references an entrant, or a slot until it is resolved),
  schedule versions (time, venue, reason), publication state, fixture generation runs.
- **Match day:** official assignments, check-in/readiness, squads & lineups (from rosters), captaincy.
- **Live:** contest status + history, current phase, clock state, **timeline events** (append-only),
  score snapshots (cache), scorer device sessions/locks.
- **Results:** contest results and result versions (draft → submitted → approved), walkovers/forfeits,
  replays (link to replay contest).
**Provides:** `IContests` (fixtures by date/competition/team, contest detail), realtime hub (SignalR groups),
events (`FixturesPublished`, `ContestRescheduled`, `ContestStatusChanged`, `TimelineEventRecorded`,
`TimelineEventCorrected`, `ResultApproved`, `ResultSuperseded`), approved commands for backfill
(`contest.record_historical_result`).
**As built (S10-T1b1):** schema `operations`: `contests` (a contest's place in the structure copied from the published
draw, publication, status, and schedule columns that stay empty until S10-T2a), `contest_participants` (home and away: an
entrant's registration and team, or a slot naming the pairing whose winner or loser takes it) and
`fixture_generation_runs` (append-only). A pairing has at most one contest that isn't cancelled (partial unique index).
Admin API `/api/admin/v1/competitions/{competitionId}/editions/{editionId}/fixtures`: `POST /generate`
(`fixture.generate`) reads `ICompetitionDirectory` and `ICompetitionStructure`, deletes the drafts of an earlier draw and
creates a draft for each pairing that isn't a bye and has no contest. It stores a run with the output's hash when it
changed anything. The Contracts are empty and there are no events until S10-T3a1.
**As built (S10-T1b2):** the admin reads (`fixture.read`), which take no lock: `GET` (cursor, by stage, round and
sequence; filters `stageId`, `roundId`, `publication`, `status`, `teamId`), `GET /rounds` (each round's counts, with its
byes from the structure) and `GET /{contestId}` (`ETag`). Teams come from `ITeamDirectory`, named as today. A fixture is
flagged when it isn't of the published structure (`structureChanged`) or names a removed entrant (`entrantRemoved`).
**As built (S10-T2a1):** `PUT …/fixtures/{contestId}/schedule` (`fixture.schedule`) replaces a draft's date, time and venue
in place, under the advisory lock `operations.fixtures:<tenantId>`. The time is local to the venue's zone, or the tenant's
without one (`ITenantAccess`); the instant, zone, local day and planned end (every period of the edition's current rules) are
stored. `GET …/fixtures/venue-candidates` (`fixture.venue_candidates`) searches `IVenueDirectory`. The reads gain the
schedule, the venue, teams named as on the fixture's day, `from`/`to`, time order within a round (undated last), and each
round's undated count and first and last day.
**As built (S10-T2a2):** `POST …/fixtures/schedule` (`fixture.schedule`) dates the drafts of many rounds of the published
structure at once, under the same lock and all or nothing. `RoundSchedulePlan`, a pure function, gives the days and
kick-offs; it skips kick-offs the edition's other fixtures hold at a venue that day, not another edition's.
**As built (S10-T2b1):** `POST …/fixtures` (`fixture.create`) adds an extra draft (`source: MANUAL`, no pairing) between two
approved entrants, last in a round of a league stage; `DELETE …/fixtures/{contestId}` (`fixture.discard`) deletes such a
draft. `fixture_policies` holds the tenant's fixture rules (`FixtureRules`): `GET`/`PUT /api/admin/v1/fixture-policies`
(`fixture_policy.read`, `fixture_policy.update`), version 0 while the tenant has the defaults. All three changes take the
lock `operations.fixtures:<tenantId>`.
**As built (S10-T2b2):** the reads list each draft's conflicts (`FixtureConflicts`), found against the edition's own fixtures
and the tenant's published ones; the list filters by them and the rounds count them.
**As built (S10-T3a1):** `POST …/fixtures/publish` (`fixture.publish`) publishes the drafts asked for, all or nothing apart
from those that name a removed entrant. Under the lock `operations.fixtures:<tenantId>` it finds the conflicts again, among
those drafts and with the tenant's published fixtures. Each contest gets version 1 in `contest_schedule_versions`
(append-only), which the detail read lists. `FixturesPublished.V1` is the module's first event (no consumer yet).
**As built (S10-T3a2):** `POST …/fixtures/{contestId}/reschedule` (`fixture.reschedule`) moves a published fixture that hasn't
started, under the same lock and conflict rules, and adds the next schedule version with its reason. `Contest.Reschedule`
raises `ContestMoved`, published as `ContestRescheduled.V1` (no consumer yet).
**As built (S10-T3b1):** `POST …/fixtures/{contestId}/postpone` and `…/cancel` (`contest.postpone`, `contest.cancel`), under the
same lock, each with a row in `contest_status_changes` (append-only) and `ContestStatusChanged.V1`. A postponed contest has no
date until it is rescheduled. `POST …/fixtures { pairingId }` replaces a pairing's cancelled contests.
**As built (S10-T3b2):** `IStructureUsage` (Competitions' Contracts, implemented here) stops `stage.reopen` while the edition has
a published contest that isn't cancelled (`STAGE_STRUCTURE_IN_USE`). `operations.edition_cancelled` consumes
`EditionCancelled.V1`: it cancels the edition's published contests as the system, each audited, and deletes its drafts.
**As built (S10-T5b):** the module's public read, `GET /api/public/v1/fixtures`, under the request host's tenant: published
contests, without archived competitions' (left out in the query by `ICompetitionDirectory.ListArchivedIdsAsync`). By day,
whole, with the nearest days that have fixtures; or by edition or team, paged. A contest's day is its current schedule
version's, which a postponed one keeps. Badges are linked by `IMediaAssets.GetPublicPath`.
**As built (S10-T5c):** the team's door, `GET /api/admin/v1/teams/{teamId}/fixtures` (`fixture.read` at the team): the
team's published contests in every competition, archived ones included, paged by day (`from`, `to`), with what the public read
shows and the planned end. Both lists read through `PublishedFixtureReader`.
**As built (S11-T2a):** `ContestStatus` (Contracts) has all ten statuses; `EngineStatuses.ToEngine` is the one mapping to the
engines' own. A contest that has started holds its teams, venue and kick-off for conflicts and planning; an abandoned one
doesn't, and rounds count it on its own. The public read's `startingSoon` uses Tenancy's
`ITenantSettings.GetStartingSoonMinutesAsync`. The moves to the new statuses come with S11-T5.
**As built (S11-T2b1):** `ContestScopeChain` provides the `CONTEST` scope (authorization.md). `GET /api/admin/v1/contests/{contestId}`
(`contest.read`, at the tenant, the competition or the contest) answers one published contest with its place, sides, schedule,
venue, status, rules version and history. `ContestTiming` derives `startingSoon` and `late` (`NOT_STARTED` more than 15
minutes past its planned start), never stored. The rules version is the one in force at the planned start; once that has passed and the
contest is still to start, the one in force now, until T5b stores it at the start.
**As built (S11-T2b2):** the match board, `GET /api/admin/v1/contests` and `GET /api/admin/v1/competitions/{competitionId}/contests`
(`contest.read`): published contests by day, the tenant's today by default, through `PublishedFixtureReader`, in a number of
queries that doesn't grow with the page.
**As built (S11-T3a):** officials (`operations.contest_officials`), under `/api/admin/v1/contests/{contestId}/officials`: a list,
with the removed ones, assign and remove. Roles and their maximum come from the definition version the contest's rules pin; the
person and capability from Registry's `IPeopleDirectory`. An assignment keeps the grade and the licence's last day it was
judged on (owner, Q92), never the licence number.
**As built (S11-T3b1):** `OfficialChecks`, one place for what stands against someone officiating a contest: another contest at
that time, an expired licence and a tie to one of the two teams, read from Team Operations' `ITeamMembers`. The assignment
refuses the first and asks to confirm the others (`reviewed`); `GET …/officials/candidates` shows them all.
**As built (S11-T3b2):** the same checks flag assigned officials on read, never stored, so a reschedule doesn't fail because of
one: `flags` on a contest's officials, and `officialFlags` on the match board (clashes and expired
licences only), whose number of queries now grows with the sports on the page.
**As built (S11-T4a1):** lineups (`operations.contest_lineups`, `contest_lineup_players`, `contest_lineup_staff`), read and saved
at `/api/admin/v1/contests/{contestId}/lineups/{home|away}`. A save replaces a draft's whole selection under the contest's row
lock; players are matched to the team's roster on the contest's day (`IRosters`), staff to the team's (`ITeamMembers`), codes to
the definition the rules pin. The history tables come with submitting (T4b).
**As built (S11-T4a2):** `GET …/lineups/{home|away}/candidates` lists whom a side can pick. `LineupCheck` is a pure function that
answers every problem of a lineup at once, from the contest's rules version (T2b1), the definition it pins, the
roster (`IRosters`, eligibility judged for the contest's day), people's status and the team's staff. Reading or saving a draft
answers its `problems`; submitting (T4b) refuses on them.
**As built (S11-T4b1):** `POST …/lineups/{home|away}/submit`, `/approve` and `/return`, under the contest's row lock. Submitting
keeps the whole selection as canonical JSON (IDs and codes) in `contest_lineup_revisions`; every move is a row of
`contest_lineup_status_changes`. Both are append-only. The lineup has its `revision`, the rules version it was last checked under
and whether a short team was confirmed.
**As built (S11-T4b2):** `POST …/lineups/{home|away}/late-change` replaces an approved lineup's selection before the start, checked
as a submission, as the next revision. `GET …/lineups/{home|away}/history` answers the revisions and the moves, newest first.
**As built (S11-T4c):** the team's door, `/teams/{teamId}/contests/{contestId}/lineup` (`GET`, `PUT`, `/submit`, `/candidates`), finds the
team's side and uses the contest door's handlers. It adds why the lineup was returned, whether the opponent's is in and, once play
has begun, the opponent's approved lineup.
**As built (S11-T5a):** readiness, judged on read and never stored. `ReadinessChecks` is a pure function that answers every check with
what is missing: the two sides and the running edition always, and the lineups, officials and venue when the rules ask for them.
The contest's read has it as `readiness`; the board has `failedChecks`, judged without looking at an approved lineup's players
again, in a number of queries that doesn't grow with the page. `POST /contests/{contestId}/readiness/overrides` keeps a
manager's overrides in `operations.contest_readiness_overrides` (append-only), each for one check and one schedule version.
**As built (S11-T5b):** `POST /contests/{contestId}/start` (`contest.start`) locks the contest's row and nothing else, judges readiness by
the rules in force, locks the approved lineups and stores `started_at`, `rules_version` and `coverage`. Every read of a contest's
rules version uses the stored one from then on. Postponing, cancelling, rescheduling and `operations.edition_cancelled` lock the same rows after
`operations.fixtures:<tenantId>`, so a start and a cancellation can't both succeed. The consumer abandons the contests being played.
**As built (S11-T5c):** `POST /contests/{contestId}/{delay|interrupt|resume|suspend|abandon|end|reopen}`, one handler (`MoveContestHandler`) that
locks the contest's row as the start does, each with a row in `contest_status_changes`, an audit entry and `ContestStatusChanged.V1`. Postponing
and cancelling stay at the fixture's address and also take a delayed contest.
**DEMO seed (S10-T8a):** `operations.demo.fixtures` (order 60, after Competitions' editions) from the embedded
`Seed/Demo/Data/demo-fixtures.json`, through the module's own commands as the system (docs/product/pilot-customer.md,
"Demo fixtures").
**Does not own:** standings/brackets (Progression), statistics (Insights), sport definitions (Config).
**First slice:** S10 (fixtures), S11 (match day), S12 (live), S13 (results).
**Absorbs:** pack specs 23–28. Owner's systems: **Schedule Management System** and **Score (Live Score)
Management System** — answered: *one module, not two*.

## 9. Standings & Progression

**Purpose:** turn approved results into tables, brackets, series and qualification.
**Owns:** standings tables and rows (per stage/group), bracket slot resolutions (who fills "Winner QF1"),
series state, leaderboards (field sports, later), qualification decisions, progression runs (inputs, versions,
output hash), manual overrides (reason + audit).
**Provides:** `IStandings`, `IBrackets`, events (`StandingsRecalculated`, `SlotResolved`, `StageCompleted`).
Match Operations reacts to `SlotResolved` by filling TBD contest participants.
**Does not own:** results (Match Operations), competition structure templates (Competitions/Config).
**Rules:** consumes **approved** result versions only; recalculation is deterministic and idempotent
(same inputs → same output hash).
**First slice:** S13.
**Absorbs:** pack spec 29. Owner's need: "display the competition within its ruleset such as brackets or a
table".

## 10. Insights

**Purpose:** the read side — fast, rebuildable views and statistics. Never a source of truth.
**Owns:** sports statistics (contest/player/team/edition/career aggregates with coverage + provisional flags),
historical records (champions, past editions, career summaries, records), public read models (contest cards,
match detail, competition pages, team/player pages), search documents (PostgreSQL full-text + trigram),
report definitions/runs/artifacts, tenant dashboards.
**Provides:** public query API (`/api/public/v1/...`), admin dashboards/reports, rebuild commands.
**Does not own:** anything it displays; it only projects.
**First slice:** S12/S13 (match and competition read models), S14 (public web), S18 (statistics & history),
S20 (search, reports).
**Absorbs:** pack specs 30–34. Owner's manager: **History/Statistics Manager** — answered: *standalone module,
but read-only and rebuildable*.

## 11. Data Exchange

**Purpose:** getting data in and out safely.
**Owns:** import jobs (source file, template version, column mapping, rows, issues, resolutions, dry-run
results, execution batches, provenance), import templates (XLSX/JSON), export jobs, provider connections and
sync runs, provider entity mappings (later).
**Rules:** every write goes through the owning module's approved commands (same validation, authorization,
audit as the UI). Dry run never mutates. Re-running an import is idempotent via source row keys.
**First slice:** S19 (historical backfill & bulk import); providers later.
**Absorbs:** pack specs 35, 36. Owner's manager: **Backlog Manager** — answered: *standalone module that writes
only through other modules' commands*. Past matches are entered with Match Operations'
`contest.record_historical_result` (final score + optional key events, no live clock), then approved like any
result.

## 12. Engagement

**Purpose:** telling people what happened.
**Owns:** notification definitions and templates, user notification preferences, follows/favourites (teams,
competitions, contests), deliveries (dedup keys, status), reminder schedules.
**Rules:** never sends every detailed timeline event; respects preferences; tenant-branded templates;
deduplicates by event ID.
**First slice:** S21.
**Absorbs:** pack spec 37; the owner's Schedule Manager requirement "sending reminders and notifications of
game statuses".

## 13. Branding & Sponsorship

**Purpose:** each tenant's look and its commercial partners.
**Owns:** tenant brand versions (logo, colours mapped to tokens, typography choice, theme defaults, email
identity, white-label mobile config), sponsors, campaigns, assets (via media), placements (positions on public
pages), sponsor-free mode, ad-network slot configuration (e.g. Google AdSense) as a placement source type.
**Rules:** semantic colours (live, error, warning, success) cannot be overridden unsafely; contrast checks
before publish; removing sponsors never breaks layouts.
**First slice:** S22 (branding), S23 (sponsorship).
**Absorbs:** pack specs 38, 39. Owner's managers: **White label/Branding, Sponsor**.

---

## Owner's managers → modules (quick reference)

| Owner's manager / system | Where it lives now |
|---|---|
| Constant Manager | Split on purpose: reference data → Platform; statuses/rules → owning module's code; tunable values → Sports Configuration / tenant settings; app settings → environment config. Catalogues of actions, errors and events are **generated from code** (docs/generated/). |
| Seed Manager | Platform seed framework + per-module seeders (stable keys, environment guards) |
| Audit Manager | Platform (`audit` schema), recorded automatically by AuditScope and the audit middleware |
| Data Integrity Manager | Conventions + tests + DB constraints (docs/architecture/data-conventions.md, architecture tests) — not a runtime module |
| Analytics Manager | Platform (product analytics); never mixed with sports statistics |
| Sports Management System | Sports Configuration |
| Competition Format Management System | Sports Configuration |
| Tenant Manager | Tenancy & Commercial |
| Subscription/Feature Manager | Tenancy & Commercial (entitlements) + action catalogue |
| White label/Branding Manager | Branding & Sponsorship |
| Sponsor Manager | Branding & Sponsorship |
| Player Management System | Registry (Person + Athlete Profile) |
| Team Management System | Registry (team identity) + Team Operations (players, staff, transfers) + Competitions (rosters; UI on team page) |
| Competition Management System | Competitions |
| Schedule Management System | Match Operations (Fixtures) |
| Score / Live Score Management System | Match Operations (Live + Results) |
| History/Statistics Manager | Insights (+ Standings & Progression for tables/brackets) |
| Backlog Manager | Data Exchange (historical backfill via Match Operations commands) |
| (missing before) Users, roles, login | Identity & Access |
| (missing before) Files/photos/logos | Platform media (ADR-0014) |

## Pack specifications → modules (for looking up detail)

The 43 specs in docs/reference/chatgpt-pack/specifications/ remain useful for field lists, command names and
edge cases. Where they conflict with an ADR or this file, the ADR/this file wins.

| Pack spec | Module |
|---|---|
| 01 Master context map, 02 template | (superseded by this file) |
| 03 Sports Definition, 04 Competition Format, 05 Ruleset Registry | Sports Configuration |
| 06 Tenant, 07 Subscription & Entitlements | Tenancy & Commercial |
| 08 Person, 09 Participant/Athlete, 10 Organisation, 11 Team, 12 Staff, 13 Official, 14 Venue | Registry |
| 15 Team Membership, 17 Transfer | Team Operations |
| 16 Roster, 18 Competition, 19 Edition, 20 Registration, 21 Eligibility, 22 Stage/Group | Competitions |
| 23 Scheduling, 24 Contest Ops, 25 Lineup, 26 Live Scoring, 27 Timeline, 28 Results | Match Operations |
| 29 Progression | Standings & Progression |
| 30 Statistics, 31 Historical Records, 32 Read Models, 33 Search, 34 Reporting | Insights |
| 35 Historical Backfill, 36 Provider Integration | Data Exchange |
| 37 Notifications | Engagement |
| 38 Sponsorship, 39 Branding | Branding & Sponsorship |
| 40 Audit, 41 Analytics, 42 Seed, 43 Data Governance | Platform (+ conventions) |

**Known deviations from the pack** (intentional): the pack's polymorphic "Participant Registry" (spec 09) is
replaced by athlete profiles and teams in Registry plus **entrants** in Competitions — pairs, crews and relay
teams are added later as needed; Live Scoring has no separate score store (ADR-0002);
schedule status reduced to publication state + versions (ADR-0007); tenant/subscription states separated
(ADR-0007); rosters moved to Competitions (ADR-0008); configuration editors deferred (ADR-0006); contest shapes
reduced to `HEAD_TO_HEAD`/`FIELD` (ADR-0003); error-code prefixes use readable names (docs/architecture/api-conventions.md).
