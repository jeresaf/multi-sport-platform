# Admin app

Stack: ADR-0011. The admin app is for platform staff and tenant users. Menus and actions are filtered by the
user's capabilities (docs/architecture/authorization.md); the server still enforces everything.

## Shell

- Left navigation grouped by workspace; collapses to a rail on tablet; tenant switcher and user menu at top.
- Every list: server-side pagination, filters, search, sort; bulk actions where useful.
- Every entity detail: header with status badge and primary actions, tabs, and an **Audit** drawer
  (who did what, when, why).
- Concurrency conflicts show "This record changed since you opened it" with a reload/compare option
  (`*_CONCURRENCY_CONFLICT`).
- Errors are mapped from error `code` to friendly messages; unknown codes show the message and correlation ID.
- Actions that need a reason (postpone, override, reopen…) open a confirm dialog with a required reason field.

### As built (S03-T6b2)

- **Workspaces and addresses.** A tenant's workspace is `/t/{slug}` (the user's tenants come from `GET
  /api/account/v1/me`); the platform console is `/platform` (platform staff only). `/` opens the last workspace used
  in this browser, else the first active tenant, else the console; someone with neither is told they belong to no
  organisation yet.
- **Navigation follows the capabilities.** Each entry names the action its screen needs (tenant workspace: People
  `person.read`, Organisation `tenant.settings.read`, Members & roles `membership.read`, Enabled sports
  `tenant.sport.read`, Team rules `team_policy.read`, Fixture rules `fixture_policy.read`, Subscription `tenant.subscription.read`; console: Tenants `tenant.read`, Plans `plan.read`,
  Sports, Formats and Rules templates `platform.sport.read`, Diagnostics `platform.outbox.read`, Audit
  `platform.audit.read`); entries the user's capabilities (`GET /api/admin/v1/me/capabilities`, `GET
  /api/platform/v1/me/capabilities`) don't allow are hidden, and their addresses answer "You can't open this page".
  Entries whose screens don't exist yet open "This screen isn't available yet" (never a made-up screen). A tenant
  workspace's entries are grouped (S06-T7a): Overview, then **My teams** (S08-T5d1: the teams the user holds a role
  at), **My competitions** (S09-T6e1: the competitions the user holds a role at), **Competitions** (S09-T6a1:
  Competitions, `competition.read`), **Registry** (People), **Sports configuration** (Sports,
  Formats, Rules templates) and **Settings** (Organisation, Members & roles, Enabled sports, Team rules, Fixture rules, Subscription); a group with
  no entry the user may open isn't shown. On the tablet rail a group starts after a rule and its heading is for screen
  readers only. The console's entries aren't grouped.
- **Widths.** Desktop (≥ 1200 px): a sidebar with labels. Tablet: an icon rail (the label is the tooltip and the
  accessible name). Phone: the navigation is a sheet behind the menu button. The switcher and the user menu stay in
  the top bar at every width.
- **Switcher.** The user's tenants by name, suspended and archived ones with their status badge, and "Platform
  console" for platform staff. A suspended or archived tenant opens a page saying so; whoever may read
  `tenant.access.read` (the owner) also sees since when and why, the others are told to ask the owner.
- **401, 403, 404.** Without a session every signed-in page goes to sign-in and back to the same address afterwards.
  A refusal shows the code's message (for example `TENANT_PROVISIONING`) and points to the workspace menu; an unknown
  tenant or address is "Page not found". Forms can't be sent until the page is interactive (their button is
  disabled until then). Signing out reloads the sign-in page, so nothing the user saw stays in memory.

### As built (S03-T6c1)

- **Organisation** (`/t/{slug}/settings/organisation`): time zone and currency (pickers from the platform's reference
  data), language code, "starting soon" minutes, guardian consent for minors, public site. Without
  `tenant.settings.update` the form is shown disabled with a note saying who can change it. Saving sends only the
  settings that changed, with `If-Match`. The tenant's name is the platform's (`tenant.update`); the page says so.
- **Members & roles** (`/t/{slug}/settings/members`): members (active by default; suspended or removed on request) with
  their roles, status and the reason for it, and invitations (pending and expired by default; with when the email went
  out, or "Not sent yet" while pending and "Not sent" once it never will be; an expired one shows when it expired). A
  member's menu offers only what the capabilities and the membership state allow: change
  roles (tenant-wide and for one team, S08-T5d2), suspend and remove (each with a required reason, kept in the audit trail), restore. Only an owner
  is offered the owner role, suspending, restoring or removing an owner, and revoking an invitation carrying the owner
  role; the server refuses the rest (`AUTH_OWNER_REQUIRED`, `AUTH_LAST_OWNER`) and the dialog shows why. The user's own
  row is marked "You", and changing their own access or roles says so first. Role changes are one request per role, each
  with the version the previous one returned; if one is refused the dialog says which were already saved. On a phone a
  member's roles and status sit under their email. After a change that takes a row out of the list, focus goes to the
  section's heading.
- **Concurrency.** A change sends the version it was based on (`If-Match`); `*_CONCURRENCY_CONFLICT` shows "This record
  changed since you opened it" with **Reload**. Revoking an invitation is the exception: sending its email changes its
  version moments after it is listed, so the revoke relies on the invitation's state instead.
- **Dates** on these screens are in the tenant's time zone (from the settings), in UTC for someone who can't read them.
- **Change password** (`/account/password`, from the user menu): current and new password; the user's other sessions end within 5
  minutes, this one stays.

### As built (S03-T6c2a)

- **Tenants** (`/platform/tenants`, `tenant.read`): every tenant by slug with its name, country, status and creation
  date (UTC: the list carries no time zone); a status filter (all by default) and "Show more". **New tenant**
  (`tenant.create`) asks for the slug (it never changes), name, legal name, country, time zone, language, currency and
  public site, with the country, zone and currency from the platform's reference data (the zones narrowed to the
  chosen country's, plus those of no country such as Etc/UTC); a taken slug is said under the slug. The new tenant
  opens on its detail page, still provisioning.
- **A tenant** (`/platform/tenants/{id}`): its profile, dates in the tenant's own time zone, and the lifecycle changes
  its status and the user's capabilities allow (state-machines.md, Tenant): activate and restore are confirmed;
  suspend, archive and unarchive ask for a reason, and the dialog says the tenant's owners see it (after an unarchive,
  instead of the earlier one). Each change sends `If-Match`, and a conflict (someone changed the tenant since it was
  read) offers Reload. Should the API still refuse a change for the status (`TENANT_INVALID_TRANSITION`; not expected,
  since the version is checked first), the tenant is read again, the refusal stays in the dialog and the change can't
  be sent again. After a change, focus moves to the tenant's name and the new status is announced. **Invite an owner**
  (`tenant.owner.invite`, not offered for an archived tenant) sends an email invitation to `TENANT_OWNER` and says
  until when the link works (date, time and the tenant's zone). The owner can work in the tenant while it is
  provisioning. Platform support staff (`tenant.read` only) see the same pages without controls, and are told that
  changing its status or inviting its owner needs a platform administrator. Owner invitations sent earlier, the status
  reason and history, members, domains and subscription say they aren't available yet; profile editing
  (`tenant.update`) is not offered.
- Diagnostics and Audit are still "not available yet".

### As built (S04-T4a)

- **Plans** (`/platform/plans`, `plan.read`): every entitlement (name, description, the module that enforces it)
  against every active plan in rank order, read-only: "Included" / "Not included", a limit with its unit ("100
  users") or "Unlimited", a level by name or "None". A value the configuration seed hasn't written yet says "Not
  seeded", never unlimited or none. Plans change by a reviewed seed, not here.
- **A tenant's Subscription panel** (on its page, `subscription.read` and `plan.read`, for the definitions): the current
  period (plan, kind, status, dates, expiring from, grace until; cancelled with when and why) or "No subscription"
  (read-only once active), and when no period is in effect today (scheduled only, expired, cancelled) that the tenant
  is read-only until one starts or is assigned; the next scheduled period, every period with its status and cancel reason, the effective
  entitlements with their source (the plan, an override, or the default without a plan) and the quotas' usage ("Used:
  4 of 5 users", "Near the limit" from 80 %, "At the limit"; "not measured yet" where no module counts), and the
  overrides in place with value, reason and last day, the removed ones under "Earlier overrides". Days are the
  tenant's dates in its time zone. Platform administrators get **Assign a period** (plan, kind, first and last day,
  optional expiring and grace days), **Renew** (says its first day; plan and kind stay unless chosen), **Change plan**
  (only to a higher plan, while the current period is active or expiring and its plan is still active), **Cancel subscription** (reason), **Set an
  override** (the value's input follows the entitlement's type: on/off, a number or Unlimited, a level; reason;
  optional last day) and **Remove** (reason). A refusal (`TENANT_SUBSCRIPTION_OVERLAP`, `…_NOT_FOUND`,
  `…_DOWNGRADE_AT_RENEWAL`, a field) stays in its dialog; the panel shows the subscription the command answered with
  and announces the change; after a refusal that means someone changed the subscription meanwhile (a `409`, or an
  override already removed) it reads the subscription again, and the dialog's button is disabled when the command no
  longer applies (nothing to cancel, no plan to change, the override gone). Reasons are platform-only: the dialogs say the tenant sees the value, not the reason.
  Support staff see the panel without controls. Who created, cancelled or removed something isn't shown (the API gives
  user IDs; the audit trail has the names). The rest of the tenant page says its status history, members and domains
  aren't available yet.
- **Activate** says, for a tenant with no period in effect today (none, scheduled only, expired or cancelled), that it
  will be read-only until one starts or is assigned (S04 D8, D9); while the subscription can't be read, it says it
  couldn't be checked.

### As built (S04-T4b1)

- **Subscription** (`/t/{slug}/settings/subscription`, `tenant.subscription.read`: owners, admins and viewers): the
  current period (plan, kind, status, dates, and the last day of full access while grace applies) or "No subscription";
  when no period is in effect today, until when the workspace is read-only (the first day of a current period that
  hasn't started, else the next period's first day, or until the platform team renews it; S05-T5a1); the next period
  (the one after the current period); what the plan includes, each entitlement with its description,
  its value and where it comes from ("Standard plan", "Arranged for your organisation" for an override, whose reason
  stays the platform's, or "No plan"), and the quotas' usage as in the console. Days are the tenant's, in its time
  zone. No self-service: the page says to contact the platform team.
- **Banner** (every member, every page of the tenant workspace, from the capabilities' `access`): "The subscription
  ends soon" with its last day while `EXPIRING`; "The subscription has ended" with the last day of full access while in
  `GRACE`; "This workspace is read-only" with why and since or until when (expired: since the day after grace;
  cancelled: since the day it was cancelled; not started: until its first day; no subscription). Nothing while access
  is full.
- **Suspended or archived tenant:** "Since" is in the tenant's time zone (`/tenant/access`).
- A refusal at a quota shows the limit the server names ("Your plan allows 5 staff users.").

### As built (S04-T4b2)

- **Disabled with a reason.** A write control the user's roles allow but the tenant can't use now is shown disabled,
  with one line of text saying why (not a tooltip, so it reads on a phone; the controls point to it with
  `aria-describedby`). The reason comes from the capabilities' `unavailable`: "Read-only: the subscription has ended",
  "…was cancelled", "…hasn't started yet" or "…the organisation has no subscription" (`TENANT_READ_ONLY`), and
  "Requires PRO plan" (the lowest plan that includes it) or "Not included in your plan" (`ENTITLEMENT_REQUIRED`).
  Controls the roles don't allow stay hidden. While read-only: the Organisation form and its **Save changes** button,
  each member's menu, **Invite someone** and **Revoke** are disabled, each section saying why once.
- **Staff users.** The invite dialog shows the staff users against the plan ("Used: 4 of 5 staff users", "Near the
  limit" from 80 %); once every seat is taken, **Invite someone** is disabled with "Your plan allows 5 staff users."
  (from `GET /api/admin/v1/tenant/subscription`, for whoever can read it; the server refuses past the limit anyway).
  Revoking an invitation frees a seat, so it stays enabled. Inviting, revoking or a member change reads the usage again.
  At the limit a pending address can't be invited again from the screen either, although the server would allow it
  (it takes no new seat, S04 D13); "Invite again for a new link" isn't offered then. Only someone who can invite reads
  the usage on this page.

### As built (S05-T5b1a)

- **Sports** (`/t/{slug}/sports`, navigation entry after Overview, `sport.read`: every tenant role except Team
  manager, who has no actions yet): every published variant with its sport, scoring family, shape and latest version;
  each opens its definition. Read-only; which sports the tenant uses is Settings → Sports (T5b2).
- **A variant** (`/t/{slug}/sports/{variant}`): a header with the name, sport, version, publication date (tenant time
  zone) and content hash, then tabs **Overview** (terminology, contest, lineup; the lineup numbers and period lengths
  are shown as defaults a competition's rules can change), **Periods**, **Events** (one card per
  event: who takes part, required or optional and from which coverage, the periods it may be recorded in, points (defaults a competition's rules can change; "No
  points" for 0), details, effects, what it needs before it, the rules limiting it, what reverses it; then the events every sport has), **Positions & roles** (positions by group, roles in events,
  staff, officials), **Statistics** (how each is worked out, in words from the definition's labels) and **Scorer pad**.
  The tab is in the address (`?tab=`, the overview for a missing or unknown one) and `?version=` opens an older
  version; an unknown variant or version, or a `?version=` that isn't a version number, is "Page not found". On a phone the tab list wraps onto more rows, and tables keep only their main columns: the others' values are stacked under the row's name (the Members pattern). An empty list says "None".
- **Scorer pad preview:** the definition's `scorer_pad` groups in order, each button labelled by its event (a generic
  event by its generic label), a group's phases written as the definition's period labels ("Only during …") and its
  coverage ("From detailed coverage"). The buttons are list items, not controls: the preview records nothing. A pad kind
  the preview can't draw (cricket's delivery pad) says "Preview not available".
- **Words:** every sport word comes from the definition (labels, terminology). Codes with no label in the definition
  (actor roles, scopes, position groups, closed vocabularies) are written as words from the code (`RINGER_ON` → "Ringer
  on"). The viewer (`components/sports`) takes the definition rather than reading it, so the console's Sports (T5b2)
  reuses it.
- **No sport codes in app code:** ESLint (`@msp/config`'s `apps` config) refuses a string literal equal to a sport or
  variant code from docs/domain/sports, or a name that is one (object key, class field or method, type member, enum
  member, property read such as `renderers.FOOTBALL`), in `apps/**`, except under `renderers/` and in tests (S05 D6). Not caught: a code inside JSX
  text or built from parts.

### As built (S05-T5b1b1)

- **Formats** (`/t/{slug}/formats`, navigation entry after Sports, `format.read`: every tenant role except Team
  manager, who has no actions yet): every published format with its description, participants ("2 to 40
  participants"), contest shapes and latest version; each opens the format. Read-only: a competition chooses its
  format and parameters when it is set up (S09).
- **A format** (`/t/{slug}/formats/{code}`): a header like a variant's (name, version, publication date in the tenant
  time zone, content hash), then **Overview** (description, participants, contest shapes, the stages in order with
  their type and generator, the generator left out when it is named as the stage type) and **Parameters** (label and
  description; type: whole number, yes or no, one of a list; default; what a competition may choose: "1 to 4", "One
  of: Seeded, Random, Manual", "Either" for a yes-or-no one). `?version=` opens an older version; an unknown format or
  version, or a `?version=` that isn't a version number, is "Page not found". On a phone the list keeps the name and
  the parameters table the name and default; the other columns are stacked under the name. No parameters or no
  description says "None".
- **Parameter wording** (`lib/parameters.ts`) is shared with the Rules templates page (T5b1b2), which labels its own
  codes (tiebreakers) and uses the ordered list type. `FormatView` takes the format, so the console (T5b2) reuses it.

### As built (S05-T5b1b2)

- **Rules templates** (`/t/{slug}/rules-templates`, navigation entry after Formats, `ruleset.read`: every tenant role
  except Team manager, who has no actions yet): every published ruleset template with its description, sport, formats
  and latest version; each opens the template. The sport and format names come from the Sports and Formats lists when
  the user may read them, else the codes are written as words. Read-only: a competition picks a template and changes
  its parameters when it is set up (S09); the preview waits for the competition wizard.
- **A template** (`/t/{slug}/rules-templates/{code}`): a header like a format's, then **Overview** (description; the
  pinned sport version ("Football, version 1"), linking to that version's page; the formats, each linking
  to its page), **Parameters** (the Formats table; tiebreakers labelled from the catalogue), **Rules** in sections:
  Contest (period lengths, when the scores are level, extra periods, default coverage), Lineup (starters, bench,
  approval, positions: a position by its label, a group as "Any of: …"), Substitutions, Roster, Standings (points,
  forfeit score, tiebreakers in order, head-to-head applied again), Contest operations (readiness, officials at least,
  scorer corrections, starting soon) and Eligibility (membership, age, the date it is worked out on, consent for
  minors); then **Tiebreakers** (each one the template lists or allows, with its description). A rule a parameter
  changes is marked "(default; a competition may change it)". Period, position and official labels come from the
  pinned sport definition version; without it (no `sport.read`, or its read failed) they are words from the code and
  the page still shows every rule. `?version=` and "Page not found" as for a format.
- **Shared pieces:** the viewers' building blocks are `components/viewer/facts.tsx` (was `components/sports/`, review
  #90 N2) and the parameters table `components/viewer/parameters-table.tsx` (formats and templates).
  `RulesetTemplateView` takes the template, the definition and the format names, so the console (T5b2) reuses it.

### As built (S05-T5b2a)

- **Enabled sports** (`/t/{slug}/settings/sports`, navigation entry after Members & roles, `tenant.sport.read`: every
  tenant role except Team manager). Named so it isn't confused with **Sports** (the definitions). Every published
  variant with its sport and status (an "Enabled" badge with "since 16 Nov 2026" in the tenant's time zone, or "Not enabled"); a variant's
  name opens its definition for someone with `sport.read`. Owners and admins see **Enable** (at once, no dialog; "… is
  enabled." is announced) and **Disable** (a dialog asks for the reason, kept with the enablement and in the audit
  trail; nothing that uses the variant changes). Each change answers the list as it is after it.
- **The sport quota** (for whoever may read the subscription, as `GET …/tenant/sports` sends it): "Used: 1 of 3 sports"
  with the 80 % warning (`QuotaUsage`), and "Two variants of one sport count as one sport". At the limit, Enable on a
  variant of a sport the tenant doesn't have yet is disabled with "Your plan allows N sports." (as invitations, S04-T4b2);
  a variant of a sport already enabled stays enabled (D13). Without the usage the server's refusal is shown.
- **Refusals:** `ENTITLEMENT_QUOTA_EXCEEDED` shows its `detail`; it, `TENANT_SPORT_ALREADY_ENABLED` and
  `TENANT_SPORT_NOT_ENABLED` read the list again (someone else changed it). Read-only: both buttons disabled with the
  reason.
- **e2e** `admin-sports-demo`: the slice demo's enablement on a tenant of its own (enable, disable with a reason, an
  override of 0 refuses by screen and API, removed, enabled again; the audit trail has both enablements, the refusal and
  the reasons).

### As built (S05-T5b2b)

- **Console: Sports, Formats and Rules templates** (`/platform/sports`, `/platform/formats`, `/platform/rules-templates`,
  navigation entries after Plans, `platform.sport.read`: platform administrators and support staff). The workspace's
  pages over the platform reads (`GET /api/platform/v1/…`): the same tables (`SportsTable`, `FormatsTable`,
  `RulesTemplatesTable`) and viewers (`SportViewer`, `FormatView`, `RulesetTemplateView`), with `?tab=` and
  `?version=` and "Page not found" as in a workspace. Links stay in the console (a template's pinned sport version and
  formats). The intro says tenants see the same pages. Read-only: these change only by publishing a new version.
- **Publication dates in UTC say so.** The console has no time zone, so the viewers' publication date is in UTC and
  reads "15 Nov 2026 (UTC)". In a workspace the viewers wait for the tenant's settings (Loading), so the date is
  never shown first in UTC and then on another day (review #93 Q1); for someone who can't read the settings, or when
  their read fails, it is in UTC and labelled (`publishedOn`, `components/viewer/facts.tsx`, with `BackLink`;
  `useTenantTimeZoneOnceRead`). Other workspace dates that fall back to UTC (Enabled sports, members, invitations)
  aren't labelled.
- **e2e** `admin-screenshots`: the console's lists, a variant (Overview, Scorer pad), a format and a template at phone,
  tablet and desktop widths, light and dark.

## Workspaces and screens

### Platform console (platform staff)
Tenants (list, create, detail: lifecycle, domains, subscription, members summary) · Plans & entitlements · Sports,
Formats and Rules templates (read-only, as in a workspace) · Diagnostics (failed outbox messages with re-drive,
background jobs) · Platform audit.

### Tenant settings
Organisation profile (name, time zone, locale, currency, public visibility, policies such as minors' consent) ·
Members & roles (invite, assign roles with scopes) · Sports (enable within entitlement) · Subscription
(read-only plan, usage vs limits; as built S04-T4b1) · Domains and Branding (later).

### Registry
- **People** — directory with filters; **search-first create**: type a name → see matches → open existing or
  continue → biodata → duplicate review (side-by-side, evidence, override reason if proceeding) → save.
  Detail tabs: Overview · Roles (athlete/staff/official profiles) · Teams & history · Competitions · Matches ·
  Statistics · Consent (minors) · External IDs · Audit.
- **Organisations** — directory, create, detail with teams and relationships.
- **Teams** — follows the owner's flow: **create team → add staff → add players → rosters**. Detail tabs:
  Overview · Players (memberships, add existing person or quick-create with duplicate check) · Staff ·
  Competitions & Rosters (entries and rosters per edition; build roster from current players) · Fixtures ·
  Results · Statistics · History.
- **Venues** — directory, create, detail.

#### As built (S06-T7a, read-only)

- **People** (`/t/{slug}/people`, `person.read`: every tenant role but Scorer and Team manager): the directory, sorted
  by last name, 25 a page with **Show more**. **Search** (name, alias by prefix or similarity, an external identifier
  exactly) follows the typing after a 300 ms pause; filters **Status** (default "All but archived"), **Age** (Adult,
  Minor, Age unknown), **Role** (Athlete, Staff, Official) and **Sport** (the tenant's enabled variants, shown when there
  are any). The search and filters are in the address, so going back from a person keeps them. Columns: name (with a
  **Minor** or **Age unknown** badge), born (the year), nationality, status; on a phone the three are stacked under the
  name. A search or filter changed elsewhere (the navigation's People entry, going back) is shown, not overwritten.
  No photos in the directory (its list carries no URLs; owner, T7a plan). Empty: "No people yet", or "No one
  matches" with a search or filter.
- **A person** (`/t/{slug}/people/{id}`): a back link to People; the header with the photo (the medium variant, or the
  initials in a circle), the display name in full (it wraps), the status, the Minor or Age unknown badge and "Public
  profile on/off". Tabs, in the address (`?tab=`): **Overview** (biodata; the date of birth only with
  `person.read_private`, otherwise "Born" with the year; then the status history with each change's time in the
  tenant's zone and its reason), **Roles** (athlete profiles by sport, the staff and official profiles with their
  capabilities, archived ones included, each with its status; sports, positions and roles named by the definitions,
  AR-29; an expired licence is marked; "No roles yet" without any), **Consent** (shown when the age status isn't
  `ADULT` or a consent exists: the scopes agreed now, then each record, active first, with its scopes, dates, status
  and any withdrawal; the guardian's name, relationship and contact and a download of the signed form only with
  `person.read_private`, otherwise "On file" for evidence), **External IDs & aliases** (identifiers with their
  authority and validity, ended ones included; current aliases with their kind). The private read (audited) is asked
  only with `person.read_private`, only on Overview and Consent, once per visit, and isn't kept after it; the photo's URLs are read again a
  minute before they expire, the evidence's only while Consent is open.
  Changes come with T7c (Roles: T7c-1a; Consent and the public profile: T7c-1b; the photo, identifiers and aliases:
  T7c-2a; editing the details and the lifecycle: T7c-2b).

#### As built (S06-T7b, Add person)

- **Add person** on People (`person.create`: owner, administrator, registrar; disabled with the reason on a read-only
  tenant) opens `/t/{slug}/people/new`, three steps with "Step n of 3" and the focus on each step's heading:
  1. **Who are you adding?** First and last name (required), middle and other names. The people the name already
     finds (the directory's search on "first last", 300 ms after typing, the first 10) are listed with their birth year,
     nationality, status and age badge, each linking to their page. **Continue**.
  2. **Their details.** Display name (defaults to "first last"), gender, date of birth, nationality, second nationality,
     height, weight, and up to 10 **external identifiers** (code of the issuer, the identifier, valid from; the code is
     upper-cased). **Check and add** runs the duplicate check: with no one found, the person is added with the check's
     token and their page opens.
  3. **Check for duplicates** (when the check finds anyone). Each candidate next to the new person: how sure the check is
     ("Same identifier", "Likely the same person", "Possibly the same person"), name, birth year (never a date of birth), status (archived ones marked), sports
     played, the evidence in words ("Names 86% alike", "Holds the same KMSA_REG_NO identifier") and **Open {name}**.
     A shared identifier blocks the save ("This identifier is already in use", **Change the details**); otherwise **Add
     as a new person** with a reason (1–500 characters, kept for good, no personal details).
- A check that went stale before the save (someone added a match) runs again and shows the new list with a note; an
  expired one (30 minutes) runs again and saves at once if it finds the same people with the same confidence,
  otherwise it is reviewed again. Empty identifier rows are dropped before the check.
  A refused field opens its step with the error under it; an identifier taken meanwhile goes back to the details.

#### As built (S06-T7c-1a, Roles)

- **Roles** gains its changes, each shown only with its action (`athlete_profile.*`, `staff_profile.*`,
  `official_profile.*`: owner, administrator, registrar) and disabled with the reason on a read-only tenant (one note
  above the profiles). **Add athlete profile** is offered while an enabled sport has no open profile of the person's;
  **Add staff profile** and **Add official profile** while the person has no open one of that kind ("open": not
  archived). Without an enabled sport they are disabled with "No sport is enabled for your organisation yet…" (and
  an error if the tenant's sports can't be read). An
  archived or deceased person is offered none ("… no new role can be added").
- **Athlete profile** dialog: the sport (enabled ones only; only when adding, it never changes), primary position,
  other positions (checkboxes, up to five, never the primary one), dominant side, public name (empty: the display
  name). Positions are the sport's latest definition's, named in its words. One the profile holds that the latest
  definition dropped is shown "(no longer in the sport's definition)" and must be replaced before saving: the API
  refuses it (T4a), so the page says so first.
- **Staff** and **official profile** dialogs: 1–10 roles, each a sport and a role of its definition; a staff role adds a
  qualification, an official one a grade, a licence number and the licence's last day. The same sport and role twice is
  refused on the page. The roles are replaced as a whole. A role held on a sport since disabled may stay (that sport is
  offered only on its own row); a role the latest definition dropped is marked and must be replaced or removed. On an
  archived or deceased person the roles held are shown by name and can be removed or changed in their details, none
  added; a refusal of one shows under it.
- Each open profile has **Edit** and its status moves, each with a reason (`ActionDialog`): **Make inactive**,
  **Retire**, **Archive** from active; **Make active**, **Retire**, **Archive** from inactive; **Make active**,
  **Archive** from retired; none for an archived profile (final). An archived or deceased person's profiles are never
  made active again. After a change the dialog closes, the change is announced, and focus goes to the profile's heading.
- A refused field is shown under it (`otherPositions[i]`, `capabilities[i].role`); a concurrency conflict offers
  **Reload** in the dialog (the shared `CommandDialog`). A change is based on the person as the dialog opened: a
  later read while it is open (the photo's URLs are read again before they expire) doesn't move its `If-Match`, so
  someone else's change in between is a conflict, not overwritten (review #110 R1).
- Until a sport's definition is read, the positions and roles a profile holds are still shown; if it can't be read
  the dialog says so. The Add buttons appear together once the tenant's sports are read. An archived or deceased
  person's only role, if its sport's definition dropped it, can't be corrected: the dialog says to retire or archive
  the profile instead (review #110 R2; owner, Q1: no backend change for it).

#### As built (S06-T7c-1b, Consent and the public profile)

- The header's **Public profile on/off** gains **Turn on public profile** or **Turn off public profile**
  (`person.public_profile.enable`, `.disable`: owner, administrator, registrar), confirmed in an `ActionDialog`
  without a reason. The dialog says what the public site shows: an adult's display name, nationality, photo and
  athlete profiles; for anyone else the display name only, and the photo with consent to it. Turning on is disabled,
  with the reason under it, for an archived or deceased person and for anyone not known to be an adult without an
  active consent to the public profile ("… record it on the Consent tab"); turning off works in any status. A profile
  that is on but not shown says why: "(not shown while the person isn't active)" or "(not shown without a guardian's
  consent to the public profile)". After a change, focus goes to that state text (the button may now be disabled).
- **Consent** gains **Record consent** (`person.consent.record`) for anyone whose age status isn't `ADULT`; an archived
  or deceased person gets a note instead. The dialog: guardian's name, relationship, contact (a phone number or email
  address), what the guardian agrees to (Data processing, Public profile, Photo, each explained), the date given (the
  tenant's today by default, no later; offered once the tenant's time zone is read) and the evidence (optional). Data processing's wording is a placeholder marked
  "Placeholder wording, to be replaced by the approved text" (D14, Q13). With a file, the consent is recorded first and
  the file uploaded next, on the version that answered (D19). If the upload is refused, the consent stays recorded:
  the dialog says so (announced, and the focus goes to the file), locks the consent's fields, clears the refused file
  and offers **Upload evidence** once another is chosen; closing it announces "Consent recorded without its evidence." The private read is asked again once
  for the two calls, at their end.
- Each active consent has **Upload evidence** or **Replace evidence** (`person.consent_evidence.upload`; not on an
  archived or deceased person) and **Withdraw** (`person.consent.withdraw`, at any age and in any status): the
  consent's own scopes as checkboxes (at least one) and a reason. What is left goes on in a new record, which takes
  the focus. The evidence is a PDF, JPEG or PNG up to 10 MB: the picker offers those, a larger file is refused before
  it is sent, and the API's refusal (`MEDIA_*`) shows under the file.
- Every control shows only with its action and is disabled with the reason on a read-only tenant. After a change the
  dialog closes, the change is announced, and focus goes to the consent's heading. A concurrency conflict offers
  **Reload**. The private read (guardians, evidence) is asked again after a consent change.

#### As built (S06-T7c-2a, the photo, external identifiers and aliases)

- The header gains **Add photo** or **Change photo** (`person.photo.set`) and, with a photo, **Remove photo**
  (`person.photo.remove`, confirmed without a reason). The photo dialog takes one JPEG, PNG or WebP up to 5 MB (the
  picker offers those, a larger file is refused before it is sent) and previews it; the API's refusal of the file (`MEDIA_*`)
  shows under it, the storage quota's ("Your plan allows N GB of storage.") in the dialog's alert, and either clears
  the file and focuses the input; a conflict or a server failure keeps it. An archived or deceased person gets no new photo
  (the button is disabled with the reason); removing works in any status. After a change, focus goes to Add or
  Change photo.
- **External IDs & aliases** gains **Add identifier** (`person.external_id.add`): the issuer's code (upper-cased,
  checked as Add person does), the identifier and "valid from", which can't be later than the tenant's today (owner,
  Q46; the API still accepts a later one). A value someone has or had, and the national identity documents, are
  refused under their field. Each open identifier has **End** (`person.external_id.end`): the last day valid (the
  tenant's today by default, not before the start nor after today) and an optional reason. One that starts after
  today can't be ended yet ("Can be ended from …"). Ended identifiers stay listed.
- **Add alias** (`person.alias.add`): the name and its kind (Former name, Nickname, Another spelling); a name the
  person already has is refused under it. Each alias has **Remove** (`person.alias.remove`) with a reason.
- An archived or deceased person takes no new identifier or alias (a note instead of Add); ending and removing work in
  any status. Every control shows only with its action and is disabled with the reason on a read-only tenant. After a
  change the dialog closes, the change is announced, and focus goes to the section's heading. A concurrency conflict
  offers **Reload**; each dialog sends the version it opened on.
- Add person's identifier rows cap "valid from" at the tenant's today too.

#### As built (S06-T7c-2b, Edit details and the status)

- The header gains **Edit details** for whoever holds `person.update`, `person.read_private` and
  `person.duplicate_check` (owner, T7c-2b plan: the update replaces the whole biodata, the date of birth included,
  which only the private read gives; every role with `person.update` holds the other two). It opens
  `/t/{slug}/people/{id}/edit`, a page of its own, in any status (an archived or deceased person can be corrected):
  Add person's names and details, filled from the person and the private read (a default display name, "first last",
  is left empty so it follows the names), without identifiers or aliases (their own tab). The page waits for the list
  of countries, so a nationality is never shown, and saved, empty. It reads the person and the private details afresh
  on opening (one audited read per visit), so a date of birth kept from an earlier read never goes back under a newer
  version (review #113 R1); if either read fails, the error shows and the form doesn't open (R3).
- **Save**: a change to the names, the date of birth or a nationality, as typed, runs the duplicate check with the
  person left out (`personId`, no identifiers); anything else saves at once. The people the check finds are reviewed
  as on Add person, next to "With your changes", and **Save the changes** needs a reason. A check that went stale or
  expired runs again once. A refused field shows under it; a concurrency conflict offers **Reload**, which reads the
  person again and starts the form over. After the save the person's page opens and reads the private details again.
- The header's status moves, each with its action and only from the statuses D9 allows: **Deactivate** (active) and
  **Reactivate** (inactive), with an optional reason; **Archive** (active or inactive) and **Unarchive** (archived),
  with a reason; **Mark as deceased** (active or inactive), with a reason, in the danger colour, the dialog saying it is
  final. A deceased person is offered none. Each dialog sends the version it opened on; after a move it closes, the
  move is announced, the status history is read again and focus goes to the status. On a read-only tenant Edit
  details and the moves are disabled with one reason.

#### As built (S06-T7d-2, slice demo)
- **e2e** `admin-people-demo`: the slice demo on a tenant of its own (Coucal Sports Club). A registrar searches, opens
  a likely match from the review instead of adding it, and adds a twin past the review with a reason, after which the
  pair isn't warned again. They then add an athlete profile and a photo, record a minor's consent with the form and
  turn on her public profile. The public read shows only her name and photo until the photo scope is withdrawn. The
  spec also checks three profiles on one person, an archived person refused a new profile (on the screen and through
  the API), and the second tenant's owner (Francolin Schools Sports Circle) seeing none of the people. The audit
  trail keeps the reasons. Screenshots `add-person-likely-match` and `person-archived-roles`.

#### As built (S07-T6a, Venues)

- **Venues** (`/t/{slug}/venues`, `venue.read`), in the Registry group after People: sorted by name, 25 a page with
  **Show more**. **Search** (name or alias by prefix or similarity, an external identifier exactly) and **City** follow
  the typing after a 300 ms pause; **Status** (default "All but archived") and **Sport** (every published variant: a
  ground can host a sport the tenant doesn't run yet, S07 D3) change at once. All four are in the address. Columns:
  name, type, city and country, sports (named from their definitions), status; on a phone they stack under the name.
- **A venue** (`/t/{slug}/venues/{id}`): the header (name, status, type and city, **Edit details**, the status moves),
  then the tabs
  in `?tab=`: **Overview** (name, short name, type, capacity, surfaces, sports; address, city, region, country,
  coordinates with **Open in a map** (OpenStreetMap, a new tab), time zone), **Teams** (the teams whose home venue it
  is, archived ones left out, with category, sport, organisation and status; needs `team.read`; each name opens the team, S07-T6c-1), **History** (the status changes, newest first, as People's), **Names & IDs** (below).
- **Status moves** (`venue.status.change`, a reason required): from Active **Mark unavailable**, **Close venue**,
  **Archive**; from Temporarily unavailable **Mark available**, **Close venue**, **Archive**; from Closed **Reopen**,
  **Archive**; from Archived **Unarchive**, which names the status it goes back to (the one before archiving, from the
  history). A viewer sees no control; on a read-only tenant the moves are disabled with the reason.
- **Add venue** (`/t/{slug}/venues/new`, `venue.create` and `venue.duplicate_check`; the directory's button, disabled
  with the reason on a read-only tenant): three groups — the venue (name, short name, type, capacity), where it is
  (address, city or town, region, country, time zone, latitude and longitude, both or neither) and playing areas
  (surfaces, up to 5; the sports it can host: every published variant, named from its definition). The time zone
  starts as the organisation's; the country is the organisation's unless one is chosen. No web address: the server
  proposes one from the name (S07 D9; owner, T6a-2 plan). Saved, the venue opens.
- **The duplicate warning** (S07 D13, a panel between "Where it is" and "Playing areas"): 300 ms after the name, the
  city or the coordinates change, `POST …/venues/duplicate-check` lists the venues that may be the same, each with how
  sure (Likely, Possibly), its type, city and status, why it matches (same name, names N% alike, same city, about N m
  away) and **Open {name}**. The save waits until the user opens one or presses **This is a different one** (with
  **Undo** and an optional reason the audit trail keeps); a venue that appears after that shows the choice again. A
  save the server sends back (`VENUE_DUPLICATE_REVIEW_REQUIRED`: someone added a match meanwhile) shows the server's
  list with "Someone added a venue that may match", and moves the focus to the panel. The panel
  (`components/registry/duplicate-panel.tsx`) is shared with the organisation and team forms.
- **Edit details** (`/t/{slug}/venues/{id}/edit`, `venue.update` and `venue.duplicate_check`): every field of Add
  venue plus the **Web address** (the slug: lower case, digits and single hyphens, not shaped like an ID), in any
  status. The `PUT` sends the version the page opened on (`If-Match`) and the venue's country; a conflict shows "This
  record changed since you opened it" with **Reload**. The warning runs only once the name, the city or the
  coordinates change, and never lists the venue itself. "Change" is judged loosely here (case and spacing only);
  the server compares name and city keys, which also ignore accents and punctuation, so a punctuation-only fix may
  show the warning although the server wouldn't check it, and the decision then sent is ignored (review #138 Q1).
- **Names & IDs** (`venue.alias.add`/`.remove`, `venue.external_id.add`/`.end`): the aliases (any kind; removed ones
  not listed) with **Add alias** and **Remove** (a reason required), then the external identifiers (ended ones
  included) with **Add identifier** (authority code in capitals, value, valid from no later than today) and **End**
  (last day valid, optional reason). Each dialog sends the version it opened on and offers **Reload** on a conflict.
  A closed or archived venue takes no new one ("… is closed: no new one can be added."); its aliases can still be
  removed and its identifiers ended. The tab and its dialogs (`components/registry/names-and-ids/`) are shared with
  the organisation and team screens; People's tab stays its own (owner, T6a-2 plan).
- Screenshots `venues`, `venue-overview`, `venue-teams`, `venue-history`, `venue-status-dialog`, `venue-names`,
  `venue-identifier-dialog`, `venue-edit`, `add-venue-duplicates`.

#### As built (S07-T6b-1, Organisations)

- **Organisations** (`/t/{slug}/organisations`, `organisation.read`), in the Registry group between People and Venues:
  sorted by name, 25 a page with **Show more**. **Search** (name, alias or external identifier) follows the typing
  after a 300 ms pause; **Type** and **Status** (default "All but archived") change at once. All three are in the
  address. Columns: name (the short name under it), type, place (city and country, or the country alone), status; on
  a phone they stack under the name. **Add organisation** from T6b-2a (below).
- **An organisation** (`/t/{slug}/organisations/{id}`): the header (logo, or its initials in a square without one;
  name, status, type and city; the status moves), then the tabs in `?tab=`: **Overview** (Organisation: name, legal
  name, short name, type, founded, description; Contact: city, country, website (a link only for an `http(s)` address,
  in a new tab), email, phone, primary venue (a link with `venue.read`); Structure: the parent and the member
  organisations, each a link with its status when not active, and **Set parent** or **Change parent**; a dissolved or
  archived parent stays linked, and the Overview says so: "… is archived. It stays the parent until the parent is
  changed or removed."), **Teams** (its
  teams but archived ones, with category, sport named from its definition and status; with `team.read` each name opens the
  team, S07-T6c-1) and **History** (the status changes, then the parent links with their dates and reasons, the
  current one first).
- **Status moves** (`organisation.status.change`, a reason required): from Active **Make inactive**, **Suspend**,
  **Dissolve**, **Archive**; from Inactive **Reactivate**, **Suspend**, **Dissolve**, **Archive**; from Suspended
  **Make inactive**, **Lift suspension**, **Dissolve**, **Archive**; from Dissolved **Archive**; from Archived
  **Unarchive**, which names the status it goes back to (a dissolved organisation stays dissolved). Each dialog says
  the teams keep their own statuses. A viewer sees no control; on a read-only tenant the moves are disabled with the
  reason.
- **Set parent / Change parent** (`organisation.parent.set`, a reason required): **Find the parent** searches the
  directory 300 ms after the typing pauses (archived ones aren't listed) and lists the matches as choices with their
  type and city; the organisation itself, its current parent and its direct members aren't offered, and a dissolved one
  is shown unavailable ("Dissolved: it can't take member organisations."). With a parent, **No parent** clears it. A
  member further down is refused by the server and the refusal shows under the choice. A cleared search lists nothing,
  and while a new search is asked the earlier list stays without being announced as its answer. The dialog sends the
  version it opened on and offers **Reload** on a conflict. A saved change is announced ("…: parent changed to …",
  "…: parent removed.") and the focus goes to the Structure heading. A dissolved or archived organisation takes no new parent: without one,
  **Set parent** is disabled with "Dissolved: it can't take a parent." (or "Archived: …"); with one, **Remove parent**
  offers only **No parent**, without the search.
- Screenshots `organisations`, `organisation-overview`, `organisation-teams`, `organisation-status-dialog`,
  `organisation-history`, `organisation-parent-dialog`.

#### As built (S07-T6b-2a, Add organisation and Edit details)

- **Add organisation** (`/t/{slug}/organisations/new`, `organisation.create` and `organisation.duplicate_check`; the
  directory's button, disabled with the reason on a read-only tenant, not shown to a viewer): three groups — the
  organisation (name, legal name, short name, type, founded year from 1800 to the tenant's year), where it is (city or
  town, country, **Primary venue**) and contact and description (website with `https://` or `http://`, email and phone
  of the body itself, a plain-text description up to 2,000 characters). The country is the tenant's unless one is
  chosen; no web address (the server proposes one from the name, D9). Saved, the organisation opens; its parent,
  other names, identifiers and logo are set on its page.
- **Primary venue** (optional): **Find a venue** searches the venue directory 300 ms after the typing pauses (needs
  `venue.read`; without it the field says "Choosing a venue needs access to the venues."); archived venues aren't
  listed and a closed one is shown with "Closed: it can't be a primary venue." and can't be chosen. **Choose {name}**
  takes one, **No primary venue** clears it; each choice is announced and the focus goes back to the search. A venue
  closed since it was found (`ORGANISATION_PRIMARY_VENUE_UNAVAILABLE` on `primaryVenueId`) is said under the field, as an
  alert, in the form's own words: "This venue has been closed or archived since you chose it. Choose another venue, or
  no primary venue." (owner, review #140 N5). On Edit, the saved venue removed by mistake can be chosen again from the search, closed or not (the server
  doesn't check the venue an organisation already has; review #140 Q1). A long venue name wraps in its button.
- **The duplicate warning** (D13, between "Where it is" and "Contact and description"): the venue form's, through the
  shared `components/registry/use-duplicate-review.ts`. It asks once there is a type and a name with a letter or
  digit, 300 ms after a name, the type or the city changes; the evidence reads "Same name", "Names N% alike", "Same
  type", "Same city". A save sent back (`ORGANISATION_DUPLICATE_REVIEW_REQUIRED`) shows the server's list with
  "Someone added an organisation that may match".
- **Edit details** (`/t/{slug}/organisations/{id}/edit`, `organisation.update` and `organisation.duplicate_check`; the
  header's button): every field of Add plus the **Web address**, in any status. The `PUT` sends the version the page
  opened on (`If-Match`), the country and the slug; a conflict shows "This record changed since you opened it" with
  **Reload**. The current primary venue stays chosen whatever its status until it is cleared or replaced. The warning
  runs once a name, the type or the city changes (loosely, as venues': case and spacing), the organisation itself left
  out (owner, T6b plan; against Q56's default). The email is checked as the server checks it (one `@` with text on
  both sides, no spaces), so an address the server took can be saved again (review #140 R3). Add's country choice
  reads "Your workspace's country".
- Screenshots `organisation-edit`, `organisation-primary-venue`, `add-organisation-duplicates` (CI's `screenshots`
  artifact).

#### As built (S07-T6c-1, Teams)

- **Teams** (`/t/{slug}/teams`, `team.read`), in the Registry group between Organisations and Venues: sorted by name
  and category, 25 a page with **Show more**. **Search** (name, alias or external identifier) follows the typing after
  a 300 ms pause; **Sport** (every published variant, named from its definition: a team stays listed under a sport the
  tenant has since disabled), **Gender** ("Men / Boys", "Women / Girls", "Mixed": a youth team reads Boys or Girls; owner, #142), **Age group**, **Level** and **Status** (default "All but archived") change
  at once. All six are in the address. Columns: name (the short name under it), category ("Under-17 Boys", "Senior
  Men · Reserve"), sport, organisation (a link with `organisation.read`; "Independent" without one), status; on a phone
  they stack under the name. No organisation filter: the organisation's Teams tab lists its teams (owner, T6c plan).
  **Add team** came with T6c-2a (below).
- **A team** (`/t/{slug}/teams/{id}`): the header (logo, or its initials in a square; name, status, category and
  sport; the status moves), then the tabs in `?tab=`: **Overview** (Team: name, short name, name since, sport, age
  group, gender, level, code, motto, founded; Organisation and ground: the organisation and the home venue, links with
  their read actions; Colours: each a swatch with its hex) and **History** (the status changes, newest first, then the
  former names with the dates each was used, its short name and code). Staff came with S08-T5b1 (below);
  Names & IDs and the logo and badge came with T6c-2b (below); Players with S08-T5a1 (below).
- **Players** (S08 D20, as built in T5a1; `player_membership.read`, the tab isn't shown without it), after Overview:
  **Current players** (`ACTIVE` and `SUSPENDED`, in the API's order: shirt number as a number, then name) with the
  number, the name (a link with `person.read`; "Minor" or "Age unknown" beside it), the position named from the team's
  variant's definition, since when, the status and "On loan"; then **Past players** (`ENDED`) with their days ("1 Feb
  2025 to 30 Jun 2026") and why each ended, a void one "Added in error". A disbanded team's tab says its players stay
  members until each membership is ended (D5). Each row's menu offers what its status allows: an active member
  **Suspend** (a reason, kept in the history) and **End membership**; a suspended one **Reinstate** (an optional
  reason) and **End membership**; a past one **Mark as added in error** (Q70: it keeps its last day; an optional note
  replaces its note); a void one nothing. **End membership** asks why (Released, Transferred out, Contract expired,
  Retired, Loan returned, Other, Added in error), the last day as a member (today by default, from the
  start to today; not asked for "Added in error", which retitles the dialog **Added in error** with **Mark as added
  in error**) and a note (required with Other). Each change sends the version the
  list showed; a conflict offers Reload. After ending or voiding, the focus goes to Past players; after Cancel or
  Escape, back to the row's menu. The menus wait for the tenant's time zone (the last day's default). A viewer sees the lists without
  menus; a read-only tenant sees them disabled with the reason. An open member's menu also offers **Edit**
  (S08-T5a2, D9; `player_membership.update`): the first day, the position (the definition's, a retired code kept until
  changed) and the shirt number, sent with the version the list showed; a number another member wears is said on the
  field ("Brenda Akello wears 15. Choose another number, or none.", or **Use 15 anyway** when the team rules warn), and a
  first day that clashes with another membership is said on the day (an update can't end another membership). The tab
  shows **Add player** to holders of `player_membership.create` and `.candidates` (disabled with the reason on a
  read-only tenant). Quick-create comes with T5a3.
- **Add player** (`/t/{slug}/teams/{id}/players/new`, S08-T5a2; D3, D4, D6–D8): **Player** is a search of the team's
  candidates (`GET …/player-candidates`, debounced, at most 20): each person shows the birth year and current teams
  ("Born 1996 · Bukoto Comets FC Senior Men since 1 Jul 2024"), and one whose athlete profile isn't active, or who isn't
  active, is shown but can't be chosen, with the reason. The chosen person's current teams are listed under them. Then
  the first day (today by default, not after today), the position (from the definition, starting from the athlete
  profile's `primaryPosition`), the shirt number (one to three digits) and **On loan**. **They no longer play here**
  records a past membership: the search finds anyone (`past=true`, archived people too), and the form adds the last
  day, why it ended (not "Added in error") and a note (required with Other). The server's refusals come back as
  choices: a membership in another team in the way (`PLAYER_MEMBERSHIP_CONFLICT`, open) is a section "Peter Ochieng
  Okot plays for Bukoto Comets FC Senior Men" with why it ends, a note, **End it and add here** (sent again with
  `endCurrent`: it ends the day before the new first day) and **Keep it**; refused because the user can't change that
  team's players (`403`), the section says to ask someone who manages it. A membership of this team on the same days
  (`EXISTS`), or any clash for a past membership, is explained, not offered. A taken number is said on the field, with
  **Use 9 anyway** when the team rules warn; a move chosen stays chosen when the number is then refused, and the section
  says so ("Chosen: that membership ends on 10 Dec 2026 (Released). Adding Peter Ochieng Okot ends it."). Changing
  **On loan** drops the move (the conflict was for the other flag); a move the server no longer needs
  (`PLAYER_MEMBERSHIP_END_CURRENT_INVALID`: that membership ended meanwhile) is dropped with "That membership is no
  longer in the way". After a `403` **End it and add here** is disabled. For a disbanded or archived team, **They no
  longer play here** is ticked and can't be changed (D3: only a past membership). Saved, the page returns to the
  Players tab.
- **Quick-create** (S08-T5a3, D19): under the search's answer, "Not in the list? **Add “Shamim Nankya” as a new
  person**", for holders of `person.create` and `athlete_profile.create` (not the team manager, Q65), and not for a
  past membership. It opens Add person's steps (name, details, duplicate check and review) with the text split into
  first name and last name (the last word), then **Their athlete profile** for the team's sport (primary position and
  dominant side, both optional), then Add player with the person chosen and the position from the profile ("Step 5 of
  5"). Three requests, each audited. A failed profile keeps the person: the step says they stay in the registry
  without one, links to their page and offers **Try again**; a concurrency conflict or "profile exists" reads the
  person again, and a profile found there (added after all) goes on to the membership.
  Leaving before the membership keeps the person and the profile; the search then finds them. **Back to the search**
  (on the name step) keeps the text searched. Choosing another person at the membership step drops the words about the
  one quick-created. The stages live in the page: a reload starts over at the search.
- **Staff** (S08 D20, as built in T5b1; `staff_assignment.read`, the tab isn't shown without it), after Players:
  **Current staff** (`ACTIVE` and `SUSPENDED`, in the API's order: the definition's staff-role order, then name) with
  the name (a link with `person.read`; "Minor" or "Age unknown" beside it), the role named from the team's variant's
  definition, since when and the status; one person holding two roles has a row for each. Then **Past staff**
  (`ENDED`) with the role, the days served and why each ended, a void one "Added in error". A disbanded team's tab says
  its staff stay assigned until each assignment is ended. The row menus ("Change Charles Mwesigwa's assignment as Head
  coach") work as Players' without **Edit** (D13 has no update): **Suspend**, **Reinstate**, **End assignment** and,
  on a past one, **Mark as added in error**; the dialogs name the person with the role ("Suspend: Charles Mwesigwa
  (Head coach)"). **End assignment** is Players' end form (shared) with "Last day on the staff" and without "Loan
  returned" (the API refuses it for staff). Each change sends the version the list showed; a conflict offers Reload;
  after ending or voiding the focus goes to Past staff. A viewer sees the lists without menus; a read-only tenant sees
  them disabled with the reason. **Add staff** opens its page for holders of `staff_assignment.create` and
  `.candidates` (disabled with the reason on a read-only tenant); on a disbanded or archived team it says "Only past
  staff can be added."
- **Add staff** (S08-T5b2; D3, D10, D17, D20; `teams/{teamId}/staff/new`, a page): the **Role** first (the
  definition's staff roles, in its order; "Reading the sport's staff roles…" until the definition is read), then the
  person: the search waits for the role and lists the people whose staff profile holds it, each with the birth year and
  their current roles ("Born 1978 · Assistant coach, Kisaasi Kestrels FC Senior Men since 1 Mar 2025"); a person or staff
  profile that isn't active is shown but can't be chosen, with the reason. Changing the role keeps the person chosen
  (the server decides) and drops the last refusal. Then the first day (today by default, not after today). A registrar
  (`person.read`, `staff_profile.create` and `staff_profile.update`; not the team manager) also has **Include people
  with another staff role in this sport**, which searches without the role. Refused with
  `STAFF_ASSIGNMENT_CAPABILITY_REQUIRED`, a section "Denis Opoka doesn't hold Assistant coach for Football" takes the
  focus; a registrar gets **Add capability**: the person is read again and their staff capability dialog opens with
  the role added to their active profile (or a new profile holding it); saved, the page says so and sends the
  assignment again. A staff profile that isn't active is explained ("make it active on their page") with **Open their
  page**, not changed. Without those actions the section says to ask someone who manages people. The same role held on
  the same days (`STAFF_ASSIGNMENT_EXISTS`) is said on the role with that assignment's dates, and the role takes the
  focus. **They no longer work here** records a past assignment: the search finds anyone (`past=true`, archived people
  too) and the form adds the last day, why it ended (not "Loan returned" or "Added in error") and a note (required
  with Other); a disbanded or archived team takes past staff only. Saved, the page returns to the Staff tab.
- **Status moves** (`team.status.change`, a reason required): from Active **Make inactive**, **Suspend**, **Disband**,
  **Archive**; from Inactive **Reactivate**, **Suspend**, **Disband**, **Archive**; from Suspended **Make inactive**,
  **Lift suspension**, **Disband**, **Archive**; from Disbanded **Reform**, **Archive**; from Archived **Unarchive**,
  which names the status it goes back to. Disbanding, and archiving a team that isn't disbanded, say they free a place under the plan's team limit;
  reforming, and unarchiving to an active, inactive or suspended status, say the team counts again. At the limit the
  dialog stays open with the server's "Your plan allows N teams." The dialog sends the version it opened on and offers
  **Reload** on a conflict; a saved move is announced and the focus goes to the status. A viewer sees no control; on a
  read-only tenant the moves are disabled with the reason.
- Team names in a venue's and an organisation's Teams tabs open the team.
- Screenshots `teams`, `team-overview`, `team-history`, `team-status-dialog`, `team-youth`.

#### As built (S08-T5c, Teams & history and Team rules)

- **Teams & history** (S08 D17, D20), the person page's tab after Roles (`?tab=teams`), shown with
  `player_membership.read` or `staff_assignment.read` (tenant-wide reads: the team manager, without `person.read`, never
  opens a person). Two sections, each with its own read and its own answer: **As a player** and **As staff**, each newest
  first as the API sorts them. A row names the team as it was on the record's first day, with its category ("Bukoto Comets FC Senior Men"; a link to the team for holders
  of `team.read`) with its sport under it, the days ("Since 20 Nov 2026" or "1 Feb 2025 to 19 Nov 2026"), the position
  and shirt number ("Wing ringer, No. 15") or the role, in the definition's words, and the status with "On loan" and why
  it ended. A record added in error stays listed (owner, T5c plan): "Added in error" in place of its status, its days
  struck through. An empty section says so ("… hasn't played for a team."). Read-only: changes are made on the team's
  Players and Staff tabs. On a phone the columns stack under the team's name.
- **Team rules** (`/t/{slug}/settings/team-rules`, S08 D11; navigation entry after Enabled sports, `team_policy.read`:
  every role with `team.read` but the team manager). Two sets of choices, each explained: **Players in more than one
  team** ("One team at a time in each sport", the default, or "Several teams at once") and **Shirt numbers** ("Refuse a
  number already worn", the default, or "Warn, then allow"). Owners and admins (`team_policy.update`) save both together
  with the version read (0 for the defaults); a conflict offers **Reload**; on a read-only tenant the form is disabled
  with the reason; others see the rules without controls. The page says a change applies from then on and memberships
  a stricter rule wouldn't allow stay as they are.
- Screenshots `person-teams-history`, `team-rules`.

#### As built (S08-T5d1, My teams and a team's capabilities)

- **A team's pages decide with the team's capabilities** (S08 D20): `teams/[teamId]/layout.tsx` reads `GET
  /api/admin/v1/me/capabilities?scopeType=TEAM&scopeId={teamId}` (the tenant-wide actions plus those the user's roles
  at that team grant), and the team page, its tabs, Add player, Add staff, the row menus, the logo and badge, Edit
  details and Rename show what that answer allows. A tenant-wide role gets what it gets anywhere; a team manager gets
  their team's page with Players and Staff and their controls and the logo and badge, not the registrar's team changes
  (Q65). The answer is cached under the tenant's capabilities, so whatever refreshes those refreshes it. An address
  whose team ID isn't a UUID (the capabilities refuse it) is "Page not found". The back link to **Teams** shows only to
  holders of `team.read` tenant-wide (`canTenantWide`), as do the links to people, the organisation, the venue and, on
  Rename, other teams. On a read-only tenant a team manager's controls show disabled with the reason (the team's
  `unavailable`).
- **My teams** (navigation, after Overview): one entry per team the user holds a role at (`me`'s `assignments` with
  `scopeType: TEAM`), named by the team's own read (shared with the team page's) with its category, as two teams of one
  club are told apart ("Kisaasi Kestrels FC Senior Men"), "Loading team…" until then and
  "Team (name not available)" when it can't be read; each opens the team page and is marked current on its pages
  (the most specific entry wins over Teams). A registrar who also manages a team sees both. A team-only member's other
  entries are the context every member reads (Sports, Organisation, Enabled sports, S08-T3b); every other address answers
  "You can't open this page".
- **Overview**: "Your roles" names the tenant-wide roles, then each role held for part of the organisation, a team's as
  "Team manager — Kisaasi Kestrels FC Senior Men" with a link to the team.
- Screenshots `team-manager-overview`, `team-manager-players`.

#### As built (S08-T5d2, team roles in Members & roles)

- **The lists**: a member's and an invitation's tenant-wide roles are badges; each role held at a team is a line,
  "Team manager — Kisaasi Kestrels FC Senior Men", the team named with its category by its own read and linked to the
  team for holders of `team.read`. Without `team.read` no team is read and each reads "Team (name not available)".
- **Change roles**: under the organisation-wide roles, **Roles for one team** lists the team roles held, each with
  **Remove**, and adds one: a team found in the directory (`GET /teams?q=`, which leaves archived teams out; one archived
  meanwhile is refused with `AUTH_SCOPE_NOT_FOUND`, shown in the dialog; a team already chosen for the role is shown
  but can't be chosen twice), then **Add Team manager — {team}**. The roles offered are the
  catalogue's roles assignable at a team; a choice of role appears only when there is more than one. Save grants
  first, then takes away, one request each with the version the previous one returned (a grant at a team sends
  `scopeType: TEAM` and `scopeId`); a refusal keeps the dialog open with what was already saved. After Add the focus
  goes to the team search, after Remove to the next role or the empty list, each change announced.
- **Invite**: the same team section beside the organisation-wide roles; a team role may come alone. The request
  always sends `roles` (`code`, `scopeType`, `scopeId`). A refused role shows where it is: a tenant-wide one under the
  organisation-wide roles, a team one under its line (and describes its **Remove**).
- **Accept page (S08-T5d3)**: reads the lookup's `roles`, each team role with the team's name and category from
  `scopeName`: "You're invited as Registrar, Team manager for Kisaasi Kestrels FC Senior Men. The invitation is for
  {email} and works until {date}." A team the lookup can't name reads "a team whose name isn't available", never an ID.
  Screenshot `accept-invitation-team-role` (Joan's invitation, opened signed out).
- Screenshots `members-team-roles`, `roles-dialog-team-role`, `invite-dialog-team-role` (the e2e gives Joan Nansubuga
  Team manager of the club's Under-17 team through Change roles against the API).

#### As built (S07-T6b-2b, Names & IDs and the logo)

- **Names & IDs** (`?tab=names`): the shared `components/registry/names-and-ids/` tab of venues (T6a-2) with the
  organisation's words: aliases of any kind (former name, nickname, another spelling; up to 120 characters, the display
  name's limit) with **Add alias** and **Remove** (a reason required), and the external identifiers, ended ones
  included, with **Add identifier** (e.g. `KMSA_CLUB_NO` or `COMPANY_REG_NO`) and **End**. A dissolved or archived
  organisation takes no new one ("Ntinda Swifts SC is dissolved: no new one can be added."), but its aliases can be
  removed and its identifiers ended. Each dialog sends the version it opened on and offers **Reload** on a conflict;
  the API's refusals (`ORGANISATION_ALIAS_EXISTS`, `ORGANISATION_EXTERNAL_ID_EXISTS`, …) show under their fields.
- **The logo** (header, under the actions; owner, T6b-2b plan: beside the logo it changes, as People's photo):
  **Add logo** or **Change logo** (`organisation.logo.set`) opens a dialog with one file (PNG, JPEG or WebP up to 2 MB,
  at least 64 px on the shorter side; a PNG keeps its transparency) and a preview; a file over 2 MB is refused before it
  is sent, and the API's refusal of the file (`MEDIA_TYPE_NOT_ALLOWED`, `MEDIA_TOO_LARGE`, `MEDIA_IMAGE_TOO_SMALL`)
  shows under it and clears it; the storage quota is the dialog's alert. **Remove logo** (`organisation.logo.remove`)
  confirms first. A change is announced ("Logo added.") and the focus goes to Add or Change logo. A dissolved or
  archived organisation gets no new logo (the button disabled with "… is dissolved: no new logo can be added."); its
  logo can be removed in any status. A viewer sees the logo without a control. The control is
  `components/registry/image-control.tsx` (`RecordImageControl`), for a team's logo and badge too (T6c-2).
- Screenshots `organisation-logo-dialog`, `organisation-names` (CI's `screenshots` artifact).

#### As built (S07-T6c-2a, Add team, Edit details, Rename)

- **Add team** (`/t/{slug}/teams/new`, `team.create`; also from an organisation's Teams tab with `?organisationId=`):
  the sport picker lists only the tenant's enabled sports, named from their definitions, and starts from the only one
  when there is one; with none it says "No sport is enabled for your organisation yet…" and shows no form. The live
  duplicate warning (the shared panel with **Open** and **This is a different one**) checks the names, sport, category
  and organisation. The organisation and home venue are chosen with the shared record search
  (`components/registry/record-search-field.tsx`); a dissolved organisation or a closed venue is shown but not offered,
  and a chosen venue that doesn't list the sport is noted. At the plan's limit the alert shows "Your plan allows N
  teams."
- **Edit details** (`team.update`): the sport and the name are shown, not edited (the name with a link to Rename); the
  warning runs again only when the short name, the category or the organisation changes. A conflict offers **Reload**.
- **Rename** is its own page (`team.rename`): the new name, the short name and code from then on (prefilled) and the
  day it takes effect (after the current name's start, not after the tenant's today). It is offered while the team
  isn't disbanded or archived and its name didn't begin today; once saved it opens History, where the old name is
  listed with the dates it was used.

#### As built (S07-T6c-2b, Names & IDs, the logo and the badge)

- **Names & IDs** (`?tab=names`): the shared tab with nicknames and other spellings only (a former name comes from
  Rename and is in History), 120 characters, closed to new ones when the team is disbanded or archived.
- **Logo and badge**: two shared `RecordImageControl`s (`team.logo.set`/`remove`, `team.badge.set`/`remove`) in the
  header under the actions, as the organisation's logo. The header shows the logo, Overview the badge ("None" without
  one). A disbanded or archived team takes no new image; removing works in any status.

#### As built (S07-T7b, slice demo)

- **e2e** `admin-registry-demo`: the slice demo on two tenants of its own (Shoebill Sports Association, Sunbird
  Schools Sports Circle). A registrar sees a club's three teams, adds a venue, is warned that a new team
  looks like an existing one and opens it instead, renames a team from 1 January (the old name stays in History with
  its dates), adds its badge and home venue, and disbands an under-17 team with a reason, which then shows under
  "Disbanded" and lowers the tenant's `MAX_TEAMS` usage by one. The add form offers only the enabled sport. The public
  team read shows the new name, the badge and the home venue and no internal field. The second tenant's owner sees
  none of the first's organisations, teams or venues. The audit trail keeps the reasons.

#### As built (S08-T6b, slice demo)

- **e2e** `admin-teams-demo`: the slice demo on two tenants of its own (Mannikin Sports Association, Whydah Schools
  Sports Circle). A registrar opens a team's Staff (the head coach) and Players (a number and position), searches
  "Peter Ochieng" and tells the two Peters apart by birth year and current team, and adds the one who plays
  elsewhere: the membership in the way comes first (**End it and add here**, "Transferred out"), then the number
  another player wears is refused and a free one chosen, the move kept. The old team lists him under **Past players**
  and his **Teams & history** shows both. On a women's team he quick-creates a twin past the duplicate review ("Possibly
  the same person", with a reason) and her athlete profile. The owner invites a **Team manager** for one team in
  Members & roles; she accepts by the emailed link, sees only **My teams** with that team, adds a staff member in a
  role from the definition, suspends a player with a reason, and another team's page tells her "You can't open this
  page". The second tenant's owner sees no team, and the first's team, players and staff aren't found by ID. The audit
  trail keeps the move, her staff add, the duplicate decision's reason and the suspension's reason.

### Competitions
- **Competition list** and **competition detail** (Overview · Editions · History).
- **New competition wizard** — short, because operating happens in the edition dashboard:
  1. Basics — competition (new or existing), edition label, dates, logo
  2. Sport — from the tenant's enabled variants
  3. Format — with parameters (e.g. single/double round robin)
  4. Rules — choose template; edit exposed parameters with plain-language help (points, periods, roster
     limits, tiebreak order); preview
  5. Entry — registration window or direct entry; roster requirements
  6. Review & create
- **Edition dashboard** — status, a **next-actions checklist** (open registration → approve entrants → rosters
  → draw/structure → generate fixtures → assign dates/venues → publish → assign officials), plus tabs:
  Entrants & registrations · Rosters · Structure · Fixtures · Results · Standings · Officials · Rules (frozen
  snapshot, read-only; amend with reason) · Audit.

#### As built (S09-T6a1, the list and a competition's page)

- **Competitions** (`/t/{slug}/competitions`, `competition.read` held tenant-wide; a competition manager's role at one
  competition doesn't open it, S09 D24): the tenant's competitions sorted by name, 25 a page with **Show more**.
  **Search** (name or one of its words, by prefix, after a 300 ms pause), **Sport** (the published variants, named from
  their definitions; shown when the definitions can be read) and **Status** (default "All but archived"), all in the
  address. Columns: name (with the short name), sport, **current edition** (its label and status: the latest start
  that isn't cancelled, else the latest start; "No edition yet" without one) and status; on a phone they stack under
  the name. Empty: "No competitions yet", or "No competition matches" with a search or filter. **New competition**
  (T6b1) for whoever holds `competition.create` and `edition.create` tenant-wide (disabled with the reason on a
  read-only tenant).
- **A competition** (`/t/{slug}/competitions/{id}`): its pages decide with the capabilities for that competition
  (`scopeType=COMPETITION`), as a team's, so a competition manager gets it from My competitions (T6e); the back link to
  Competitions is only for whoever may open the directory. The header: the logo (medium variant, or the initials in a
  square), the name, the status, the sport and the governing organisation. Tabs, in the address (`?tab=`):
  **Overview** (name, short name, sport, slug, the governing organisation with its status when it isn't active,
  linked for whoever reads organisations; the description), **Editions** (label, dates, Registration or Direct
  entry, status; the latest start first; not linked until the edition dashboard exists, T6c) and **History** (the
  status changes with their reasons). **Edit details** and **New edition**: T6b2, below.

#### As built (S09-T6a2, a competition's status moves and logo)

- Under the header, for whoever holds `competition.status.change` at the competition (disabled with the reason on a
  read-only tenant; no control for a viewer): the moves the status allows (state-machines.md, Competition, as
  built). Active: **Make inactive**, **Archive**; inactive: **Reactivate**, **Archive**; archived: **Unarchive** (back
  to inactive). Each asks for a reason, kept in the status history and the audit trail, and sends the version the
  dialog opened on (a conflict offers Reload); after a move the status badge takes the focus. An unarchive refused
  because another competition of the sport now has the name (`COMPETITION_NAME_TAKEN`) says "Held by" that
  competition, linked for whoever may open the directory.
- The logo (`competition.logo.set`, `.remove`) is the team logo's control: **Add logo**, **Change logo**, **Remove
  logo**; PNG, JPEG or WebP up to 2 MB. An archived competition takes no new logo ("… is archived: no new logo can be
  added.") but its logo can be removed.

#### As built (S09-T6b1, the New competition wizard)

- **New competition** (`/t/{slug}/competitions/new`, `competition.create` and `edition.create`): six steps whose
  answers live in the page (a reload starts again), listed at the top with the current one marked; a step already
  passed opens from the list, **Back** goes one step back, **Next** checks the step's own fields first. With no sport
  enabled: "No sport is enabled for your organisation yet", linking to Settings → Enabled sports.
  1. **Basics** — the competition's name, short name, governing organisation (found by a search; a dissolved one
     can't be chosen) and description; the edition's label, first and last day. No logo: it is added on the
     competition's page (S09 D20).
  2. **Sport** — the tenant's enabled sports, named from their definitions; the only one is chosen at once. Another
     sport clears the format and the rules.
  3. **Format** — the formats the sport's ruleset templates list (their latest versions), named from their
     definitions, with how many entrants they take, then the chosen format's settings with their own help.
  4. **Rules** — the templates for that sport and format (the only one chosen at once), the parameters the template
     lets a competition change, each with its label, help, range and what empty means ("No limit"), and **Preview**:
     the resolver's answer for the template's version, the format and what was changed, asked 400 ms after the last
     change. It shows every rule in the template page's sections, the changed ones marked "(changed)"; its problems
     go under their fields (a format setting's on the Format step, and listed here by label). While a change waits for
     its pause or its answer, "Checking the rules…" is said and the earlier answer is dimmed, unmarked. Next waits for
     an answer without problems: pressed while the rules are checked, it goes on once they are.
  5. **Entry** — Registration (teams apply; optional opening and closing days, shown to teams, not acted on: Q75) or
     Direct entry; the roster size and whether rosters need approval, from the preview, read-only.
  6. **Review** — each part with **Change**; the format's settings with their defaults filled in, and only the rules
     changed. **Create** adds the competition, then its edition, pinned to the template and format versions the
     preview answered, and opens the competition's **Editions** tab (the edition dashboard is T6c's). A refusal puts
     its fields under them and opens the first step that shows one. When the edition fails after the competition was
     made: "Metro Football League was created; its edition wasn't.", the competition shown as made on Basics (linked,
     its sport fixed), and **Create the edition** adds only the edition. A plan's limit (`MAX_ACTIVE_EDITIONS`) is said
     with its detail.

#### As built (S09-T6b2, New edition and Edit details)

- **New edition** (`/t/{slug}/competitions/{id}/editions/new`, `edition.create` at the competition, so a competition
  manager has it): the New competition wizard with the competition chosen. Basics shows it ("Metro Football League
  gets the new edition. Its details change on its page.", linked) and asks only the edition's label and days; Sport
  shows its sport, fixed; Format, Rules and Entry as in New competition; Review lists the competition by name, and
  **Create the edition** adds only the edition, pinned to the versions previewed, then opens its **Editions** tab. A
  refusal goes under its field as in New competition. Offered on the competition's **Editions** tab (above the list,
  and when it has none); disabled with the reason on a read-only tenant, and for a competition that isn't active
  ("… is inactive: reactivate it before adding an edition."; an archived one is unarchived and reactivated first).
  New competition itself doesn't offer an existing competition: an edition is added from the competition's page.
- **Edit details** (`/t/{slug}/competitions/{id}/edit`, `competition.update`, also a competition manager's): the
  sport and the slug shown (neither changes), then the fields of New competition's Basics: name, short name,
  governing organisation, description. The form starts from the competition read on arrival; **Save** replaces the
  details from that version (`If-Match`) and goes back to the competition; a conflict offers Reload. A name another
  competition of the sport has is refused under the field, with "Held by" that competition (linked for whoever may
  open the directory). In the header, before the status moves: disabled with the reason on a read-only tenant, and
  for an archived competition ("… is archived: unarchive it before changing its details."). A governing organisation
  chosen before stays chosen whatever its status now. A competition manager whose role is at the competition only
  doesn't hold `organisation.read` (scopable by the tenant only): they see "Choosing an organisation needs access to
  the organisations.", keep or clear the one chosen, and can't search for another (Q80).

#### As built (S09-T6c1, the edition dashboard)

- **An edition** (`/t/{slug}/competitions/{id}/editions/{editionId}`, `edition.read`, under the competition's layout,
  so a competition manager has it): the back link to the competition's Editions tab, the competition's name, the
  edition's label, status, dates and how teams enter. The Editions tab's rows now link here, and **Create** in New
  competition and New edition opens the new edition here (no longer the Editions tab).
- **Status moves**, only those the status and entry mode allow (state-machines.md, Edition, as built): a draft taking
  registrations **Open registration**; a direct-entry draft **Start**; registration open **Close registration**;
  registration closed **Start**; any status but cancelled **Cancel edition** (a reason, kept in the history and the
  audit trail). Leaving a draft whose rules aren't frozen yet says they freeze as version 1 (publishing the structure
  may have frozen them already). A start refused for what is missing says "It still
  needs at least two approved entrants and a published structure." (either or both). Each move sends the version the
  dialog opened on (a conflict offers Reload); the status badge takes the focus after it, and the move is announced
  even when none is left (a cancel). Disabled with the reason on a read-only tenant and for an archived competition's
  edition ("… is archived: unarchive it before changing its editions."); none for a viewer.
- **Next actions**: **Open registration** ("Open: close it before starting" while open; or **Enter teams**, for direct
  entry: done at two), **Approve entrants**
  ("6 approved, 2 waiting"; done at two approved and none waiting), **Rosters approved** ("3 of 6 approved", "No
  rosters yet"), **Run the draw and publish** ("Not drawn", "Drawn, not published", "Drawn, but the entrants changed
  since: run it again", "Published"), **Start** ("Not started: close registration first" while open). Each marked done or to do with an icon and words; the steps S10–S11
  build aren't listed, and none links to a tab yet (Entrants & registrations is T6c2, Rosters T6d, Structure T6e; T6c2 links its two). A
  cancelled edition has none.
- **Edition**: label, dates, how teams enter, registration days, the rules template and format with their versions
  (named from their definitions), how many rules were changed from the template, and the rules version ("A draft: the
  rules can still change until the edition leaves draft", or "Version 1 (frozen)"). Editing the edition is T6e2's,
  beside its Rules tab.

#### As built (S09-T6c2, the edition's Entrants & registrations tab)

- **Tabs** under the checklist: **Overview** (the Edition facts above) and **Entrants & registrations** (for
  `registration.read`), the tab in the address (`?tab=entrants`). The checklist's **Enter teams** and **Approve
  entrants** link to it ("Go to entrants & registrations"; the tab's heading then takes the focus); the other steps
  link once their tabs exist (Rosters: T6d1; Structure: T6e).
- **Sections**: **Waiting for a decision** (submitted, waitlisted), **Entrants (n)** (approved) and **Other
  registrations** (draft, rejected, withdrawn, disqualified), each oldest first ("None waiting.", "No entrants yet.",
  "None."). Columns: the team as named on the edition's start (linked for `team.read` held tenant-wide), status, how it
  began ("Applied by the team", "Entered by the competition"), submitted, decided (with the decision's reason); on a
  phone they stack under the team. The format's entrant limit isn't shown: the edition's read doesn't give it.
- **A row's menu**: **History** (a direct entry's note, then every status change, newest first, with its time and
  reason) for everyone who reads
  the tab, then the decisions the registration's and the edition's statuses allow (state-machines.md, Registration, as
  built): **Approve** (submitted or waitlisted), **Waitlist** and **Reject** (submitted; a reason), while registration
  is open or closed; **Withdraw** (draft, submitted, waitlisted, approved) and **Disqualify** (approved; a reason) in
  any edition not cancelled. Withdrawing or disqualifying an entrant says the draw must be run again when the structure
  is drawn, or that a published structure stays as it is. Each sends the version its dialog opened on (a conflict
  offers Reload); the change is announced and the section the registration moved to takes the focus.
- **Enter a team** (`registration.enter`, offered only with `registration.candidates` for the search), while the edition is a
  draft or its registration open or closed: a dialog finds the team among the sport's teams (at most 20; a team holding
  a place says "Already registered: submitted.", a suspended, disbanded or archived one can't be chosen), with an
  optional note (at most 500 characters, for the competition's staff only). A full edition adds "Withdraw or disqualify
  an entrant first to make a place."; a team already registered, "Decide that registration on this tab instead."
- A read-only tenant (the reason, once, above the tab) or an archived competition ("… is archived: unarchive it before
  changing its editions.") disables **Enter a team** and leaves only **History** in the menus, as does a competition
  not read yet; a viewer reads; a competition manager decides at their competition.

#### As built (S09-T6d1, the edition's Rosters tab and a roster's page, the competition's side)

- **Rosters** tab (for `roster.read`, `?tab=rosters`), after Entrants & registrations. The checklist's **Rosters
  approved** links to it ("Go to rosters"). **Rosters (n)**: one row per entrant's roster, with the team (linking to
  the roster's page), status (and "Entrant withdrawn" or "Entrant disqualified" when the registration ended), active
  entries ("3 entries") and the eligibility counts that aren't zero ("1 eligible, 1 conditional, 1 not eligible",
  "2 overridden, 1 not checked yet", "No entries"). With none: "No rosters yet: each entrant gets one when its
  registration is approved."
- **Lock all approved rosters** (`edition.rosters.lock`), under it "n rosters are approved and can be locked." or "No
  roster is approved yet." (then disabled). Its dialog says how many lock and that the others stay as they are; the
  answer replaces the list and is announced ("2 rosters locked.").
- **A roster's page** (`/competitions/{competitionId}/editions/{editionId}/rosters/{rosterId}`), back to the tab
  ("2027: rosters"). Header: the competition and edition, "{team}: roster", status, active entries; then the decisions
  its status allows (state-machines.md, Roster, as built): **Approve** and **Return** (submitted; return takes "Notes
  for the team"), **Lock** (approved), **Reopen** (locked; a reason), each from the version its dialog opened on (a
  conflict offers Reload); **Check eligibility again** (no `If-Match`); **History** (every status change, newest
  first, with notes and reasons).
- **Roster rules**: size ("3 to 12 entries"), approval ("The competition approves the roster once it is submitted" or
  "Approved when it is submitted"), the rules version it was last checked against ("Not submitted yet", or "Submitted before the edition's rules were
  frozen").
- **Entries (n)**, by number (none last): number, name, position (the sport's latest definition's words, as the
  Players tab; the code as words until it's read), eligibility: an icon with **Eligible**, **Conditional**, **Not
  eligible**, **Overridden** or **Not checked yet**, the reasons in words ("No current membership in the team on 6 Feb
  2027.", "The membership in the team is suspended.", "Outside the edition's age limits.", "No date of birth recorded,
  and the edition has an age limit.", "A minor without a guardian's consent to data processing: the consent is
  required." or "… recommended."), an override ("Overridden from conditional on …: {reason} Until …") and the day it
  was checked for. On a phone the position and eligibility stack under the name. The response gives no age limits, so
  the words don't name them.
- **Override eligibility** (`roster.eligibility.override`), an entry's menu, only where the API allows it: a
  conditional, not eligible or already overridden entry (the new override replaces the old), never an eligible or
  unchecked one, nor a minor's missing consent under **REQUIRED**. The dialog repeats the reasons and takes a reason
  and an optional last day (the organisation's date, today or later).
- **Removed entries (n)**: name, the day removed and the reason.
- A read-only tenant or a missing entitlement (the reason, once, for the changes it disables), an archived competition, a cancelled edition or an entrant withdrawn or
  disqualified ("{team} is no longer an entrant (withdrawn): its roster stays as it is.") disables the decisions and
  the recheck and hides the overrides; a viewer reads; a competition manager decides at their competition. The roster
  editor (add, number and position, remove, submit) comes with T6d2a, the team's side with T6d2b.

#### As built (S09-T6d2a, the roster editor on the competition's side)

- The roster's page is one view (`RosterView`) for both doors; the competition's page gives it the competition and
  the edition, under the competition's capabilities. The team's door (T6d2b) reuses it.
- While the roster is **Draft** or **Reopened**, for `roster.entry.add` and `roster.submit`:
  - **Add players** (with `roster.candidates`): a dialog over the team's players on the roster's day (`…/candidates`), one radio per player with
    "Number 9 · {position} · On loan · On the roster" (players already on it are disabled). Choosing one fills the
    number and position with the membership's ("The membership's number is 21: an empty field keeps it. This roster's
    may differ."; the position's empty choice reads "The membership's: {position}"); only what differs is sent. Adding
    can't leave a number or position out (the API reads an empty one as the membership's, D10): clear it afterwards
    with **Number and position**. The dialog stays open after each add and announces it ("Ivan Mukasa
    added to Kisaasi Kestrels FC's roster."). A full roster disables the button with "The roster is full: the rules allow
    at most 30 entries. Remove one to add another."
  - An entry's menu: **Number and position** (`roster.entry.update`; for this roster only, the membership keeps its own;
    an empty field clears it) and **Remove from the roster** (`roster.entry.remove`; a reason; the entry moves to
    Removed entries). The menu still holds **Override eligibility** where it is allowed.
  - **Submit roster**: disabled below the rules' minimum, with "Add 8 more entries to submit: the rules ask for at
    least 11."; its dialog says what happens ("The competition then approves … or returns it with notes." or "The
    edition's rules don't ask for approval: … is approved at once.") and sends `If-Match` from the version shown (a
    conflict offers Reload). Refused for players who aren't eligible, it lists them with their reasons in words
    ("Remove these players, or ask the competition to override their eligibility, then submit again"), disables Submit
    and checks the roster again (`roster.eligibility.recheck`; a refused submit saves nothing), so the table shows the
    results the refusal lists; without that action the roster is only read again.
  - Refusals beside their fields: a taken number names who wears it ("Peter Ochieng wears 15. Choose another number:
    an empty field takes the membership's." when adding; "… Choose another number, or none." when changing), a player on another roster of the edition names the team ("Brenda Akello is already on Ntinda Swifts
    FC's roster in this edition. A player can be on one roster of an edition."), an unknown position asks for one of the
    sport's; a full roster says the limit under the alert.
- Once submitted the roster reads: no Add players or Submit, and "Submitted: entries change again if the competition
  returns the roster." (approved or locked: "Entries change only if the competition reopens the roster.").
- A read-only tenant disables the editor with the reason; a viewer reads; a competition manager builds and submits at
  their competition. No API change: a competition manager already holds the editor's actions there.

#### As built (S09-T6d2b, the team's Competitions & Rosters)

- A team's page has a **Competitions & Rosters** tab (`?tab=competitions`, for `registration.read`, under the team's
  capabilities, so a team manager sees it for their team only):
  - **Open for registration (n)**: the editions of the team's sport whose registration is open (`…/open-editions`),
    with dates and the closing day. Where the team has a registration it says "Registered: approved" (its status);
    else **Register** (`registration.create` and `registration.submit`), disabled with the reason on a read-only tenant
    or for a team that isn't active or inactive ("Only an active or inactive team can register."). Register's dialog
    says what follows and takes an optional internal note; it creates a draft and submits it from the draft's version.
    If the submit is refused (registration just closed, say), the dialog says "The registration is saved as a draft:
    submit it from Entries while registration is open."
  - **Entries (n)**: the team's registrations, newest first (`…/competition-entries`): the edition (with "The edition
    is cancelled." for one), the status with the decision's reason, and the roster ("Draft, 4 entries", linking to the
    team's roster page; "After approval" before one exists). A row's menu offers **Submit** (a draft while registration
    is open) and **Withdraw** (draft, submitted, waitlisted or approved, the edition not cancelled; an entrant's roster
    stays as it is), each confirmed and sent with `If-Match` from the version shown (a conflict offers Reload). A team
    that isn't active or inactive keeps its drafts unsubmitted ("… A draft is submitted once the team is."; the API
    checks the team again on submit) and can still withdraw.
- **The team's roster page** (`/teams/{teamId}/rosters/{rosterId}`) is the same roster view through the team's routes:
  the edition is named from the team's entries, positions are in the team's sport's words, and the back link returns
  to the tab. It offers the editor (Add players, Number and position, Remove, Submit, Check eligibility again) and none
  of the competition's decisions or overrides, whoever holds them: those stay on the competition's side. A roster that
  isn't one of the team's entries is "Page not found". It needs `registration.read` with `roster.read` (the edition is
  named from the team's entries; every role holds both). An archived competition isn't known on this side: its refusal
  shows in the dialog.

#### As built (S09-T6e1, roles for one competition and My competitions)

- **Members & roles** offers roles at one competition beside the roles at one team (S08-T5d2), in the same way:
  - **The lists**: each role held at a competition is a line, "Competition manager — Metro League", the competition
    named by its own read and linked to its page for holders of `competition.read` (without it: "Competition (name
    not available)", and nothing is read).
  - **Change roles** and **Invite** have a **Roles for one competition** section under the team one: a **Role** among
    those assignable at a competition (the catalogue's: Competition manager, Results officer, Scorer, Data entry; the
    chosen one's description under it), a competition found by name in the directory (`GET /competitions?q=`, with its
    current edition or "No edition yet"), then **Add {role} — {competition}**.
    An archived competition is listed but can't be chosen ("Archived: unarchive it to give a role there."): a role
    there would be refused. A grant sends `scopeType: COMPETITION` and `scopeId`; an invitation's competition role may
    come alone, and its refusal shows under its line.
  - **Accept page**: "You're invited as Competition manager for Metro League." (the lookup's `scopeName`); a name the
    lookup can't give reads "a competition whose name isn't available".
- **My competitions** (navigation, after My teams): one entry per competition the user holds a role at (`me`'s
  `assignments` with `scopeType: COMPETITION`), named by the competition's read, linking to its page. A competition
  manager whose only role is at one competition sees it there and no **Competitions** directory (which they can't
  read); the competition's page decides with the capabilities at that competition, so another competition's page
  says "You can't open this page". The **Overview** names the competition of each such role with a link.
- Screenshots `roles-dialog-competition-role` and `competition-manager-overview` (the e2e invites Moses Okello as
  Competition manager of Metro League, then signs in as him and opens his competition from My competitions).

#### As built (S09-T6e2, the edition's Rules tab and Edit edition)

- **Rules** tab (`?tab=rules`, for everyone who reads the edition), after Rosters:
  - A draft's rules are the snapshot they resolve to now ("Draft rules"), with "the rules change with Edit edition
    until the edition leaves draft, when they freeze as version 1".
  - Frozen rules: **Version 2 (current)** with the template and format and their versions, when it took effect, the
    reason ("The draft's rules, frozen as version 1" for the first), what it changed from the template ("Smallest
    squad: 18 → 11") and the content hash; then the rules in sections (the template view's `RulesetRules`, labels
    from the pinned template and sport definition), a changed rule marked "(changed)". **Earlier versions**, newest
    first: each with when and why, what the next version changed ("Largest squad: 30 → 31"), and its rules behind
    **Rules of version 1**.
  - **Amend rules** (`edition.rules.amend`, while registration is open or closed or the edition is in progress): a
    dialog with every rule the template lets a competition change, prefilled with the current version's values; the
    changes are listed as they are typed ("Version 3 changes: …"), and **Save version 3** stays disabled until one rule
    changes; the reason is required. It sends every rule that differs from the template (an amendment replaces the
    current version's changes whole) with `If-Match`; a refused rule's reason goes under it, a conflict offers Reload.
    Amend waits ("Reading the rules…") until the rules read has the version the edition is at, so an amendment never
    replaces one it hasn't seen.
    Disabled with the reason on a read-only tenant or an archived competition. Where no amendment is taken it says
    why (a draft: Edit edition; a draft frozen by its published structure: "once the edition starts"; cancelled).
- **Edit edition** (header, `edition.update`, any status but cancelled; `/editions/{editionId}/edit`): the New
  competition wizard with the edition's answers and no Sport step.
  - A draft whose rules aren't frozen changes everything: Basics (label and days), Format, Rules (with the preview),
    Entry (how teams enter, registration days) and Review. The rules are pinned to the versions previewed; when that
    moves the edition to a later template or format version, Review says so ("Rules: saving moves the edition from
    Football league version 1 to version 2, the latest published.").
  - Frozen rules leave Basics, Entry and Review: how teams enter is fixed ("Fixed: how teams enter changes only while
    the edition is a draft whose rules aren't frozen."), the rules are sent as the edition has them, and Review names
    the frozen version with a link to the Rules tab. No preview is asked.
  - **Save changes** replaces the edition (`PUT`) from the version the page opened on (`If-Match`) and opens the
    dashboard; a refusal goes under its field on the step that shows it; a conflict offers Reload, which reads the
    edition again and starts over.
- Screenshots `edition-edit-entry`, `edition-amend-rules-dialog`, `edition-rules` (the e2e edits Metro League 2027
  once registration is open, then amends one rule with "Board decision, 12 January").

#### As built (S09-T6e3, the edition's Structure tab)

- **Structure** tab (`?tab=structure`, for `stage.read`), between Rosters and Rules; the checklist's "Run the draw and
  publish" step links to it ("Go to structure"), and a stale draw reads "Drawn, but it no longer matches the edition:
  run it again".
  - The heading says where it is: **Not drawn** (what running the draw will do, by the format's `seeding`: at random
    with a kept seed, in the order given, or in registration order), **Drawn, not published** or **Published**. A
    stale draft says why ("The approved entrants changed since the draw.", "The rules' format or its settings changed
    since the draw.").
  - The current draw: when, how (the format's seeding in words, or "A manual order, overriding the format's draw" with
    its reason), the seed for a random draw, the format and version, the content hash. Then each stage (named from its
    code) with its rounds ("Round 1", a knockout round's places left) and pairings ("Kisaasi Kestrels FC v Nakawa
    Nomads FC", "…: a bye", "Winner of Semi finals, pairing 1"; an entrant removed after the draw "(withdrawn)").
    **Earlier draws** list the replaced ones with the same facts.
  - **Run the draw** (`stage.draw.run`; "Run the draw again" over a draft): a confirmation when the format draws at
    random or has no `seeding`; when it seeds or places by hand, a dialog with the order: the approved entrants as
    registered, each line with **Move up** and **Move down** (the buttons name the team; the focus stays on the line
    moved; each move is announced, "Bweyogerere Herons FC moved to 1 of 3."). A knockout's manual order is its bracket
    lines: the entrants on the standard seed lines in registration order and the byes beside the top seeds, so no pair
    starts as two byes ("The bracket has 4 lines: 3 entrants and 1 bye. Lines 1 and 2, 3 and 4, and so on meet in the
    first round; a pair can't be two byes."); each line moves, and a pair of two byes is refused before sending.
  - **Override the draw** (`stage.draw.override`, when the format seeds or draws at random): the same order and a
    required reason. A refused order goes under it; other refusals above.
  - **Publish** (`stage.publish`) names the draw read; a draft edition's dialog says its rules freeze as version 1. A
    stale draw can't be published (the disabled button's note says "Run the draw again first"); another draw since, or a
    stale one, closes the way
    ("Close this and read the structure again.") and reads the structure again. **Reopen** (`stage.reopen`) takes a
    reason. Disabled with the reason on a read-only tenant or an archived competition; a cancelled edition's structure
    "stays as it is"; with fewer approved entrants than the format takes, the draw says so. Each disabled button points
    to its own reasons. Each draw names its own format and version (a stale or earlier one may have read another).
- The sport-literal rule (S05 D6) also catches a sport or variant code as a word of JSX text; English sport words stay
  allowed (labels come from definitions).
- Screenshots `edition-draw-override-dialog`, `edition-structure`.

#### As built (S10-T6a1, the edition's Fixtures tab)

- **Fixtures** tab (`?tab=fixtures`, for `fixture.read`), between Structure and Rules.
  - **Rounds**: every round with its days and counts ("5 drafts, 2 in conflict"), its stage named when the edition has
    several, "(not of the published draw)" where that is so. Choosing one shows it below and keeps it in the
    address (`?round=`); without one, the first round with a draft is shown.
  - **A round**: its byes ("Bweyogerere Herons FC: a bye"), then its fixtures by day, those without a date last. Each has
    its sides ("Winner of Semi finals, pairing 1" while not known), its time by its own clocks (the time zone named when
    it isn't the organisation's), its venue or "Venue to be confirmed", "added by hand", its status (Draft, Published,
    Postponed, Cancelled; since S11-T2a also Delayed, Live, Interrupted, Suspended, Abandoned, Ended, Closed) and any side no longer in the edition.
  - **Conflicts** are read in words under the fixture, naming the other one: "Fix before publishing" (`REFUSE`) or "Check"
    (`WARN`). **Only fixtures with conflicts** (`?conflicts=true`) lists them all, by round.
  - **Generate fixtures** (`fixture.generate`): the dialog first says how many drafts of an earlier draw it deletes and how
    many of them were added by hand, and can't be confirmed until they are counted. Then the tab says what it did.
    Disabled with the reason on a read-only tenant, an archived competition, a cancelled edition or an unpublished draw.
- **Next actions** gains **Generate fixtures** and **Set dates** before Start, and **Publish fixtures** after it, for whoever
  reads fixtures; each links to the tab. They count the published draw's fixtures only, and the last two no cancelled one.
  A round holding only fixtures added by hand counts as generated: the rounds' counts don't tell them apart.
- Slot and code words are in `@msp/ui/lib/words`, for the public app too.
- Screenshots `edition-generate-fixtures-dialog`, `edition-fixtures`, `edition-fixtures-conflicts`.

#### As built (S10-T6a2, dates and venues)

- **Set dates and venues** (`fixture.schedule`), while the published draw has drafts: the stage when there are several, from
  and to which round, the first round's day, the days between rounds (7), the start times ("09:00, 11:30"), and the venue: the
  home team's own, the one each fixture has, or one for all. It starts at the first round with an undated draft, and with
  the edition's first day when that is the first round. It says the days it comes to and whether they leave the edition's.
  Drafts that have a date change only when ticked. Then the tab says how many it dated and left alone, and names the ones
  that got no venue, by round.
- **Set date and venue** on a draft: day, time and a venue found by name (`fixture.venue_candidates`); a box left empty is decided
  later. The time says whose clocks it is by. Saving says what the draft now has and how many conflicts.
- **Add a fixture** (`fixture.create`), when the published draw has a league stage: a round and two approved entrants. **Delete**
  (`fixture.discard`) is on drafts added by hand only.
- Drafts change from the version the dialog opened on. A read-only tenant, an archived competition or a cancelled edition
  disables every button, with the reason above the rounds.
- Screenshots `edition-set-dates-dialog`, `edition-fixtures-dated`, `edition-schedule-fixture-dialog`,
  `edition-add-fixture-dialog`.

#### As built (S10-T6b1, publish)

- **Publish fixtures** (`fixture.publish`), while the published draw has drafts: one round (the one shown, at first) or every
  draft. The dialog says how many it publishes and how many have no venue yet, and names the drafts it leaves out (a team no
  longer in the edition). It can't be confirmed while a chosen draft has no date (they are named) or is of an earlier draw.
- A refusal for conflicts lists them by fixture, in the tab's words. Those that only warn take a tick, "I've reviewed these
  conflicts: publish anyway"; choosing another round asks again. One that must be fixed has no tick, nor
  has a list with a fixture that changed meanwhile: publishing again lists them anew. A long list
  starts with 10 fixtures and 5 conflicts of each, and says how to show the rest.
- In a draft edition the button is disabled: "Fixtures can be published once registration opens." (or "once the edition starts").
- **Reopen** on the Structure tab, refused for published fixtures (`STAGE_STRUCTURE_IN_USE`), says so and links to the Fixtures tab.
- Screenshots `edition-publish-refused-dialog`, `edition-publish-review-dialog`, `edition-reopen-refused-dialog`.

#### As built (S10-T6b2, changes and history)

- On a published fixture: **Reschedule** (`fixture.reschedule`: day, time, venue), **Postpone** (`contest.postpone`) and **Cancel
  fixture** (`contest.cancel`). A postponed one can be rescheduled, which puts it back on, or cancelled. Each takes a reason,
  for the organisation only, and an optional note for the public, up to 200 characters.
- Reschedule reviews conflicts as Publish does: a tick for those that only warn. Changing the day, time or venue asks again.
- **Add a replacement** (`fixture.create`) on a cancelled fixture of the published draw, once every fixture of its pairing is
  cancelled: a draft between the same sides in the same round. An extra fixture has no pairing: add another instead.
- **History**, for whoever reads fixtures: its publication, each reschedule and change of status, newest first, with when,
  the reason and the public note. It doesn't say who (the owner's choice).
- Changes go from the version the dialog opened on, and are disabled as the drafts' are, with the reason above the rounds.
- Screenshots `edition-reschedule-dialog`, `edition-postpone-dialog`, `edition-fixtures-changed`, `edition-fixture-history-dialog`.

#### As built (S10-T6c1, the team's fixtures and the fixture rules)

- A team's page has **Fixtures** (`fixture.read` at the team, so its team manager's too): its published fixtures in every
  competition, by day, from the organisation's today on; **All fixtures** shows the earlier ones as well. Each has its time and
  planned end, venue, competition, round, a status other than waiting to start, what changed ("Moved from …", "Was to start
  on …") and the public note. A postponed fixture stays on its last day. Nothing is changed here, and drafts aren't shown.
- **Settings → Fixture rules** (`/t/{slug}/settings/fixture-rules`, `fixture_policy.read`; changed with `fixture_policy.update`):
  for two fixtures of one team, and for two at one venue, **Refuse** or **Warn, then allow**, and the minutes needed between them
  (0 to 10080, and 0 to 240). It works as Team rules does. A change doesn't touch fixtures already published.
- Screenshots `fixture-rules`, `team-fixtures`.

#### As built (S10-T6c2, quick match)

- **Quick match** is a button on the Competitions list and on a competition's page, for whoever holds all of its steps
  (`edition.quick_create`, `edition.team_candidates`, and the fixtures' read, generate, schedule and publish). It is disabled with the
  reason in a read-only organisation, and for a competition that isn't active.
- From the list it first asks for the competition: an active one found by name, or a new one's sport and name (`competition.create`).
  Then the rules (those that allow a single contest), the two teams, the day, the start time and the venue: the home team's own,
  to be confirmed, or another for whoever reads the venues. The edition's label can be left to the API.
- **Create and publish** makes the edition, then generates, dates and publishes its fixture, and opens the edition's Fixtures tab.
- When a step fails, the dialog says what exists and links to that Fixtures tab. A failure on the way (not a refusal) can be tried
  again from the same step. Conflicts are shown as in Publish fixtures: those that only warn take a tick; those the rules refuse
  leave the edition and its draft to finish on the tab. A label that is taken names the edition that has it.
- Screenshots `quick-match-competition-dialog`, `quick-match-dialog`.

#### As built (S09-T7b, slice demo)
- **e2e** `admin-competitions-demo`: the slice demo on two tenants of its own (Oxpecker Sports Association, Waxbill
  Schools Sports Circle). The owner creates a league in the wizard with two rules changed and invites a competition
  manager from Members & roles; he opens registration, enters five teams, approves the sixth that a team manager
  registered from her team's Competitions & Rosters, approves the six rosters (hers built in Add players, one number
  changed for the competition), closes registration, amends a rule with a reason, runs the draw and publishes. Another
  competition's page is "You can't open this page" to him; the other tenant's owner sees none of it.

#### As built (S10-T8b, slice demo)
- **e2e** `admin-fixtures-demo`: the slice demo on two tenants of its own (Cisticola Sports Association, Tinkerbird
  Schools Sports Circle), with the league drawn and started through the API. Its competition manager generates 30
  fixtures, dates them, moves one of the two in conflict to another ground, publishes round 1, then the rest, reschedules
  a round 2 fixture to the Sunday (its history keeps version 1) and postpones another. A team manager reads her team's
  ten fixtures. A fan reads the public site after round 1 and after the changes: no drafts, no reasons. The other
  organisation's site shows none of it. Its dates start two to three weeks after the day it runs, as the public pages
  start from today.

### Match day
- **Match board** — today/this week by status; filters by competition, venue, assigned to me.
- **Contest operations page** — score/status hero, readiness checklist (with override + reason), lineups (both
  sides), officials, timeline (with correct/reverse), controls (start, periods, interrupt/suspend/abandon, end),
  audit.
- **Scorer workspace** (below).

### Results
Pending approvals inbox · result review (proposed outcome from the engine, period breakdown, key events,
lineup/coverage notes, approve/reject with reason) · correction workflow (reopen with reason → edit draft →
submit → approve) · version history.

### Data and reports (later slices)
Import centre (template download, upload, mapping, validation, duplicate resolution, dry run, execute, report) ·
historical results entry · reports hub.

## Scorer workspace (tablet-first, also works on phones)

- **Sticky header:** both sides, big score, phase, clock (start/stop where the sport needs it), connection badge
  (`Online` · `Reconnecting` · `3 pending` · `Rejected — action needed`).
- **Pad from metadata:** ADDITIVE sports render the definition's `scorer_pad` groups as large buttons (≥ 48 px
  touch targets, generous spacing); cricket uses the delivery pad (runs 0–6, 4/6 toggles, wide/no-ball/bye/leg-bye,
  wicket with dismissal type and fielder, next ball).
- **Actor pickers:** the side's on-field players first (shirt number + name), then bench; one tap to pick;
  optional roles can be skipped.
- **Period controls:** next period offered from the engine (e.g. "Start extra time" when `REQUIRES_EXTRA_TIME`);
  ending a period or the match asks for confirmation.
- **Undo last** = reversal with reason "entered in error" (available for a short window); **Correct** opens the
  event and records a superseding event.
- **Taking over** another device's scorer lease asks for confirmation and is audited.
- **Outdoor use:** high-contrast theme option, works in portrait and landscape, keeps screen awake while live.
- Scorer UI is online-only in v1 but queues briefly during short disconnects and replays on reconnect using
  `client_event_id`; full offline mode comes with the Flutter scorer (ADR-0012).
