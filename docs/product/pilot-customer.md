# Pilot customer persona — Kampala Metro Sports Association (fictional)

> **Everything here is fictional.** The association, its clubs, schools, venues, people and domain names were
> invented for demos, seed data, UX examples and acceptance tests. Any resemblance to real organisations or
> people is coincidental. Never use the names of real clubs, federations, leagues, venues or people in seeds or
> demos; if a name below turns out to belong to a real one, rename it here and in the seeds.

**Why this exists.** The owner has no customer yet (open question Q5, answered 2026-10-17). One consistent,
realistic customer keeps demos, seeds, acceptance scenarios and UX examples coherent, and it carries the owner's
sport order: **football → rugby → basketball → others**.

## At a glance

| | |
|---|---|
| Name | **Kampala Metro Sports Association (KMSA)** |
| What it is | A volunteer-run umbrella body for community and corporate club sport across greater Kampala (Kampala, Wakiso, Mukono) |
| Members | 34 clubs; about 2,400 registered players, about 600 of them under 18 |
| Tenant | slug `kmsa`; public site `kmsa.<platform-domain>`; later its own domain `www.kmsa.example` (PRO) |
| Settings | time zone `Africa/Kampala` · currency `UGX` · country `UG` · English |
| Plan | STANDARD (football, rugby and basketball = 3 sports) on the pilot offer: six months `COMPLIMENTARY`, then paid annually (docs/product/pricing-and-plans.md) |
| Upgrade trigger | Adds netball in 2028 (a 4th sport) and wants its own domain and sponsor campaigns → PRO |
| Tools today | WhatsApp groups, Excel fixture sheets, photos of paper score sheets, a Facebook page |

## People and their platform roles

| Person | Job at KMSA | Role (scope) |
|---|---|---|
| Grace Nakato | General Secretary; signs the contract | `TENANT_OWNER` (tenant) |
| Brian Ssemakula | Registrar: player and club registration | `REGISTRAR` (tenant) |
| Moses Okello | Football competitions chair | `COMPETITION_MANAGER` (each football competition) |
| Isaac Mugisha | Rugby convenor | `COMPETITION_MANAGER` (each rugby competition) |
| Sarah Achieng | Basketball convenor | `COMPETITION_MANAGER` (each basketball competition) |
| Esther Nabirye | Results and discipline officer | `RESULTS_OFFICER` (tenant) |
| Daniel Kato | Media and sponsorship volunteer | `TENANT_ADMIN` (tenant) until a narrower role exists |
| Ruth Atim | Volunteer scorer, university student, mid-range Android phone on prepaid data | `SCORER` (assigned contests) |
| Patrick Opio | Team manager, Ntinda Swifts FC Senior Men | `TEAM_MANAGER` (that team) |
| Joan Nansubuga | Team manager, Kisaasi Kestrels FC Senior Men | `TEAM_MANAGER` (that team) |

## What hurts today (jobs to be done)

1. Fixtures live in Excel and change over WhatsApp; clubs miss changes and turn up at the wrong ground.
2. Results arrive as photos of paper score sheets; the table is updated by hand and disputed (goal difference,
   forfeits, points deductions).
3. Fans and parents ask "what's the score?" in WhatsApp groups; there are no live updates.
4. Local sponsors want visible logos and numbers to justify their money.
5. Eligibility disputes: players registered with two clubs; over-age players in the under-17 cup.
6. Volunteers change every season, so scoring must be learnable in ten minutes on a phone.
7. Mobile data at grounds is patchy and costs money: pages must be light; offline scoring matters later.
8. Money is tight: KMSA pays once a year, after sponsor money arrives in February.

## Competitions (in the owner's sport order)

| Sport | Competition (2027) | Format | Builds on |
|---|---|---|---|
| Football | **Metro Football League** — Senior Men, 10 teams | Double round robin (18 rounds), Saturdays, February–November | M1 (S05–S14) |
| Football | Metro Women's League — 6 teams | Double round robin, March–July | M1 |
| Football | Metro Under-17 Cup — 8 boys' teams (all players minors; the under-17 girls play in their club's women's team, Q60) | Single elimination with extra time and penalties | M1 + minors' consent (S06, S09) |
| Rugby | **Metro Rugby League** (15s) — 6 teams | Single round robin, then semi-finals and final; try and losing bonus points | S15 |
| Rugby | **Metro Sevens** — 8 teams, one festival day | Two pools of four, then Cup and Plate knockouts; sudden-death extra time | S15 |
| Basketball | **Metro Basketball League** — 8 men's teams, 4 women's teams | Double round robin; best-of-3 semi-finals, best-of-5 final (men) | S16 |
| Others (2028) | Metro Netball League; Metro Corporate T20 Cup (cricket) | League; T20 league | Phase 9 (netball), S17 (cricket) |

## Seed set (DEMO data)

Seeds are created through application commands (AR-22), never raw inserts.

**Clubs (organisations) and their teams**

| Club | Teams |
|---|---|
| Ntinda Swifts SC (multi-sport) | Ntinda Swifts FC Senior Men, Women, Under-17; Ntinda Swifts RFC (15s and 7s) |
| Kisaasi Kestrels SC (multi-sport) | Kisaasi Kestrels FC Senior Men, Women, Under-17; Kisaasi Kestrels basketball (men, women) |
| Kololo Kudus Club (multi-sport) | Kololo Kudus RFC (15s and 7s); Kololo Kudus basketball (men, women) |
| Naguru Nightjars Club (multi-sport) | Naguru Nightjars RFC (15s and 7s); Naguru Nightjars basketball (men) |
| Football clubs | Bukoto Comets FC, Kansanga Harriers FC, Nakawa Nomads FC, Kireka Kingfishers FC, Bunga Breakers FC, Seeta Sparrows FC, Kyebando Ravens FC, Mutundwe Meteors FC (with women's and under-17 teams where the competitions above need them) |
| Rugby clubs | Ggaba Gulls RFC, Muyenga Mambas RFC, Mutungo Marlins RFC (plus Bukoto Comets 7s and Seeta Sparrows 7s for the sevens) |
| Basketball clubs | Bugolobi Bison, Muyenga Monarchs (men, women), Kansanga Kites, Lubaga Lynx (men, women), Kira Ibis |

**Venues** (all `Africa/Kampala`): Bukoto Community Stadium (football, 3,000 seats) · Kisaasi Recreation Ground
(football, rugby) · Ggaba Lakeside Rugby Ground (rugby) · Metro Indoor Arena, Naguru (basketball, netball) ·
Seeta Hill Sports Field (football, cricket).

**People:** realistic Ugandan names (mix of Luganda, Luo, Runyankole, Swahili and English names), birth dates
that make every under-17 player a minor, a few deliberate near-duplicates to exercise duplicate warnings, and
guardian consents for some — not all — minors.

**Sponsors (fictional businesses):** Nile Crest Insurance, Metro Fresh Dairy, Mengo Hardware Supplies — logos
are generated placeholders.

**Demo sign-in (S03 D18).** The DEMO seed (`identity.demo.invitations`) invites, never creates passwords for:
`grace.nakato@kmsa.example` (`TENANT_OWNER`), `daniel.kato@kmsa.example` (`TENANT_ADMIN`),
`brian.ssemakula@kmsa.example` (`REGISTRAR`), `esther.nabirye@kmsa.example` (`RESULTS_OFFICER`) and
`agnes.namutebi@elssc.example` (`TENANT_OWNER`). The addresses are invented (`.example` never delivers). To use one:
`docker compose up -d`, `seed --category DEMO`, run the API (its outbox sends the emails), open Mailpit
(http://localhost:8025), take the token from the invitation's link and accept it with a password of your choosing:
on the admin app's accept page once S03-T6 builds it, until then `POST /api/account/v1/invitations/accept` (Scalar).
Invitations expire after 7 days; the seeder sends a new one when the data changes or after `seed --reset`. An
accepted invitation is never sent again, even after that member is removed: run `seed --reset` to get them back. The other
people above get roles scoped to competitions, teams or contests, which arrive with those modules.

**Demo subscriptions (S04 D18).** The DEMO seed (`tenancy.demo.subscriptions`, through `subscription.assign` as the
system) gives KMSA a STANDARD period, `COMPLIMENTARY`, for six months from the seed date (the pilot offer), and ELSSC a
STANDARD period, `PAID`, for 45 days (the event pass), with the override `MAX_ACTIVE_EDITIONS = 1` until the
period's last day (through `entitlement.override`, reason "Event pass: one active edition, the Inter-Schools Football
Festival"). Days are in `Africa/Kampala`. A tenant that already has a period (or, for the override, any override) is
left alone, so once a demo period has ended (the tenant is read-only), run `seed --reset` to start again.

**Demo sports (S06 D23).** The DEMO seed (`tenancy.demo.sports`, through `tenant.sport.enable` as the system) enables
football (`FOOTBALL_ASSOCIATION`) for KMSA and ELSSC; a variant already enabled is skipped. The variants are listed
in `Seed/Demo/Data/demo-sports.json` (Tenancy), not in code.

**Demo people (S06 D23).** The DEMO seed (`registry.demo.people`, from `Seed/Demo/Data/demo-people.json` in Registry)
creates each person through the duplicate check and `person.create` as the system, then their profiles, consents and
evidence, photos and lifecycle through the Registry's commands. Birth dates are ages on the seed date, so minors stay
minors whenever the demo is seeded; a twin, or the second of a decided pair, gets the first one's date. A tenant that
isn't `ACTIVE` when the seed runs is skipped until the next `seed --reset` (or a change to the data). Photos and consent forms are generated placeholder images, never photos of anyone;
guardians' contacts are `example.com` addresses. Each person's club is noted in the file; the memberships are
`teamops.demo.memberships`' (below).

- **KMSA (40):** 26 players of the Metro Football League clubs and the Ntinda Swifts women, among them
  **John Ssekandi** (Ntinda Swifts, striker; the demo's likely match), **Mariam Nankya** (Kisaasi Kestrels women;
  the demo adds her twin Shamim), **Peter Ochieng** and **Peter Ochieng Okot** (decided "not the same person"), the
  twins **Babirye Lillian Namaganda** and **Nakato Irene Namaganda** (one birth date, decided "Twin sister,
  different first name"), and **Ivan Mukasa**, archived ("Left the association"). **Denis Opoka** is a goalkeeper,
  assistant coach and referee (licence until 2027-06-30). Staff Charles Mwesigwa (head coach) and Florence Akurut
  (physiotherapist); officials Richard Ekwaro (referee) and Winnie Nambooze (assistant referee). Ten under-17
  players, four with a guardian's consent; **Brenda Akello** (15) has none, so the demo records it. Ten photos.
- **ELSSC (10):** pupils of Lakeshore High School, Mabira Hills College, Riverside Secondary School and Sunrise
  Academy, all under 16 (the festival's age) with athlete profiles; seven with a guardian's consent (four with a scanned form), three
  photos.

No public profile is on. Officials' licence dates are fixed (Denis Opoka's 2027-06-30, as the slice demo says), so
they show as expired once that day has passed. A person is found again by name: a run only adds what a seeded person
lacks (a profile, a consent, its form, a photo, the archived status). A person renamed, archived or marked deceased by
hand can't be completed that way (the run stops or the duplicate check disagrees): run `seed --reset`.

**Demo venues, organisations and teams (S07 D22).** Three DEMO seeders (`registry.demo.venues`,
`registry.demo.organisations`, `registry.demo.teams`, from `demo-venues.json`, `demo-organisations.json` and
`demo-teams.json` beside `demo-people.json`) create them through `venue.create`, `organisation.create` and
`team.create` as the system, in that order, then the placeholder logos and badges, the rename and the archiving
through their own commands. The data expects no duplicate warning; a warning stops the run naming the record. A
record is found again by name (a team by variant, category and a current or former name), and a run only adds what it
lacks. Teams are football only until S15 and S16 publish rugby and basketball.

- **KMSA venues (5):** the five above, `Africa/Kampala`, no coordinates (the places are invented); football listed
  at Bukoto Community Stadium (stadium, 3,000 seats), Kisaasi Recreation Ground (800) and Seeta Hill Sports Field
  (Mukono, 500); Ggaba Lakeside Rugby Ground (1,200) and Metro Indoor Arena (Naguru, hardwood, 1,500) list no sport
  yet.
- **KMSA organisations (20 clubs, each with a placeholder logo):** the four multi-sport clubs, the eight football
  clubs, the three rugby clubs and the five basketball clubs of the table above, with cities and primary venues.
  Bunga Breakers FC has no primary venue.
- **KMSA teams (25: 24 that count, and an archived reserve team):** the 10 Metro Football League teams (Senior Men: Ntinda Swifts FC, Kisaasi Kestrels FC and
  the eight football clubs), 6 women's teams (Ntinda Swifts, Kisaasi Kestrels, Bukoto Comets, Kansanga Harriers,
  Nakawa Nomads, Kyebando Ravens) and 8 under-17 teams (Ntinda Swifts, Kisaasi Kestrels, Bukoto Comets, Kansanga
  Harriers, Nakawa Nomads, Kireka Kingfishers, Bunga Breakers, Seeta Sparrows), each under its club with the club's
  colours and ground. **Mutundwe Meteors FC** was "Mutundwe Weavers FC" from 2018-01-01 and is renamed from
  2026-01-01 (a former name with its dates; the dates are fixed, not relative to the seed date, so the rename needs a
  seed date after 2026-01-01). **Kireka Kingfishers FC** Senior Men Reserve is archived ("Folded into
  the first team"); 24 teams count toward `MAX_TEAMS`. Every Senior Men team but **Bunga Breakers FC** (named so since
  2020-01-01, no badge and no home venue: the slice demo adds them) has a placeholder badge.
- **ELSSC:** Lakeshore High School Playing Fields (Jinja); its four schools (`SCHOOL`: Lakeshore High School,
  Mabira Hills College, Riverside Secondary School, Sunrise Academy), each with a placeholder logo; an under-16 boys'
  and an under-16 girls' team for each (8).

Kiwatule Meadow Ground and Bunga Lakeside FC aren't seeded: the slice demo adds the venue and the new name.

**Demo memberships (S08 D21, Q60).** The DEMO seed (`teamops.demo.memberships`, from `Seed/Demo/Data/demo-memberships.json`
in Team Operations) adds players and staff through `player_membership.create` and `staff_assignment.create` as the
system, after the people and teams. Teams are named by slug, people by display name (exactly one match or the run stops
naming the person; a display name is the first and last name unless the people file gives one, as Peter Ochieng Okot's,
so a search for "Peter Ochieng" finds both Peters; a database seeded before S08-T6a keeps "Peter Okot" until `seed
--reset`, as a run doesn't rename a person it finds). Start dates are days before the seed
date; positions are the athlete profiles' primary positions. A person already in the team (open or ended), or holding the
role there, is skipped, so a second run adds nothing; a tenant that isn't `ACTIVE` is skipped.

- **KMSA (36 players, 2 staff):** every athlete in the team their club names: a club name alone is its Senior Men team,
  the under-17 boys play in their club's under-17 team and the under-17 girls in its women's team (Q60). **John
  Ssekandi** wears 9 for Ntinda Swifts FC Senior Men, where he is the only player, so the slice demo can add Peter Ochieng
  Okot with 15; every open member has a number unique in the team. **Charles Mwesigwa** is head coach of Ntinda Swifts FC
  Senior Men; **Denis Opoka** keeps goal (1) and is assistant coach for Kansanga Harriers FC Senior Men. **Ivan Mukasa**
  played for Nakawa Nomads FC Senior Men from about three years before the seed date until 200 days before it ("Released"),
  before he was archived. Left for the demo: Florence Akurut (physiotherapist), Peter Ochieng Okot's move from Bukoto
  Comets FC Senior Men, Shamim Nankya, and team managers (Joan Nansubuga is invited by the demo: an invitation needs the
  team's ID, which Identity's seeder can't look up).
- **ELSSC (10 players):** each pupil in their school's under-16 boys' or girls' team, by gender.

**Demo competitions (S09 D23).** The DEMO seed (`competition.demo.competitions`, from
`Seed/Demo/Data/demo-competitions.json` in Competitions) creates each competition and its 2027 edition through
Competitions' commands as the system, after the memberships. A competition is found by its slug and its edition by its
label; each step (open registration, enter or apply, fill the rosters, close registration, draw, publish) runs only
when its state is missing, so a run that stopped partway resumes and a second run changes nothing; a tenant that isn't
`ACTIVE` is skipped. Competition managers aren't seeded: the demo invites Moses Okello.

- **KMSA:** **Metro Football League** (`metro-football-league`, no governing organisation) 2027, 6 February – 27
  November 2027, `FOOTBALL_LEAGUE@2`, a double round robin drawn `SEEDED`, `roster.min` 11: the ten Senior Men teams
  entered directly, each with a draft roster of its seeded players (not submitted: the squads are smaller than 11),
  registration closed, the structure drawn in the file's order and published, so S10's demo starts from it. **Metro
  Under-17 Cup** (`metro-under-17-cup`) 2027, 13 March – 26 June 2027, `FOOTBALL_CUP@2` knockout, `max_age` 16 on 1
  January 2027, guardian consent `REQUIRED`: registration open, with Ntinda Swifts FC Under-17 approved and Kisaasi
  Kestrels FC and Bukoto Comets FC Under-17 submitted. **Metro Women's League** (`metro-women-s-league`) 2027, 6 March –
  31 July 2027, in `DRAFT`.
- **ELSSC:** **Inter-Schools Football Festival** (`inter-schools-football-festival`) 2027, 17–18 April 2027, knockout,
  `max_age` 15, direct entry, in `DRAFT` (its event pass allows one active edition).

**Demo fixtures (S10 D25).** The DEMO seed (`operations.demo.fixtures`, from `Seed/Demo/Data/demo-fixtures.json` in Match
Operations) gives Metro Football League 2027 its fixtures through Match Operations' commands as the system, after the
competitions. Each step runs only when its result is missing, so a run that stopped partway resumes, a second run changes
nothing and what a user changed after it stays.

- **KMSA:** 90 fixtures in 18 rounds, every Saturday from 6 February to 5 June 2027, at 09:00, 11:30, 14:00 or 16:30 at the
  home team's ground, without a conflict. Bunga Breakers FC has no home venue, so its nine home fixtures are at Seeta Hill
  Sports Field. Rounds 1–9 are published; 10–18 are dated drafts, which the public site doesn't show. In round 2, Bukoto
  Comets v Ntinda Swifts moved to Sunday 14 February at 14:00 (ground waterlogged) and Kyebando Ravens v Kansanga Harriers is
  postponed, both with a public note.

## Second tenant (isolation and multi-tenant demos)

**Eastern Lakes Schools Sports Council (ELSSC)** — slug `elssc`, fictional. Twelve secondary schools (for
example Lakeshore High School, Mabira Hills College, Riverside Secondary School, Sunrise Academy). Almost every
player is a minor. It buys an **event pass** for its two-day Inter-Schools Football Festival (under-16 boys and
girls, knockout). ELSSC proves that two tenants never see each other's data, brand or users, and it exercises
consent-first registration (tenant setting: guardian consent required before registration).

| Person | Job at ELSSC | Role (scope) |
|---|---|---|
| Agnes Namutebi | Council General Secretary; signs the event-pass contract | `TENANT_OWNER` (tenant) |

## Other tenants (tests only)

Tests that need more than two tenants (paging, status filters, a provisioning tenant) use these invented bodies,
named after trees and birds so they don't read as a real district, council or league: **Acacia Schools Netball
Circle** (`acacia-schools`), **Jacaranda Corporate Games** (`jacaranda-games`), **Mvule Youth Football League**
(`mvule-youth`), **Sunbird Junior Sports Club** (`sunbird-juniors`), **Acacia Road Runners** (`acacia-runners`),
**Weaver Bird Athletics Club** (`weaver-athletics`), **Kingfisher Masters Hockey Club** (`kingfisher-masters`),
**Hornbill Volleyball Club** (`hornbill-volleyball`), **Shoebill Community Sports Club** (`shoebill-sports`). Specs
that add members use one of their own rather than KMSA or ELSSC (S06-T7a): **Turaco Sports Club** (`turaco-sports`),
**Marabou Sports Club** (`marabou-sports`), **Papyrus Lakeside Sports Club** (`papyrus-lakeside`), **Pelican Football
Club** (`pelican-football`), **Mango Grove Sports Club** (`mango-grove`), **Heron Netball Club** (`heron-netball`),
**Fig Tree Schools Sports Circle** (`fig-tree-schools`), **Tamarind Junior Sports Club** (`tamarind-juniors`), **Ibis
Rugby Club** (`ibis-rugby`), **Lark Basketball Club** (`lark-basketball`), **Egret Hockey Club** (`egret-hockey`),
**Musizi Athletics Club** (`musizi-athletics`), **Cassia Community Games** (`cassia-games`), **Bee-eater Sports
Club** (`bee-eater-sports`), **Crane Netball Club** (`crane-netball`), **Hammerkop Sports Club**
(`hammerkop-sports`), **Wagtail Junior Sports Club** (`wagtail-juniors`), **Bulbul Sports Club**
(`bulbul-sports`), **Barbet Sports Club** (`barbet-sports`), **Hoopoe Sports Club** (`hoopoe-sports`) and **Firefinch Sports Club**
(`firefinch-sports`, the organisation screenshots, S07-T6b) and **Mousebird Sports Club** (`mousebird-sports`, the team
screenshots, S07-T6c-1, with the independent test team **Nsambya Nightingales**: a team without an organisation is
a test case, not demo data, D22); the S06 slice demo uses **Coucal Sports Club** (`coucal-sports`) and
**Francolin Schools Sports Circle** (`francolin-schools`), and the S07 slice demo **Shoebill Sports Association**
(`shoebill-association`) and **Sunbird Schools Sports Circle** (`sunbird-schools`), and the S08 slice demo **Mannikin
Sports Association** (`mannikin-association`) and **Whydah Schools Sports Circle** (`whydah-schools`); **Sandgrouse Sports
Association** (`sandgrouse-sports`) takes the competition screenshots (S09-T6a1), and the S09 slice demo **Oxpecker
Sports Association** (`oxpecker-association`) and **Waxbill Schools Sports Circle** (`waxbill-schools`); **Drongo Sports
Association** (`drongo-association`) has the public site's fixtures (S10-T7a2), and the S10 slice demo **Cisticola Sports
Association** (`cisticola-association`) and **Tinkerbird Schools Sports Circle** (`tinkerbird-schools`). They are never
seeded; e2e runs make each slug and name run-unique.

## Privacy notes for this persona

- Under-17 players: public profiles off by default; display name, team and age group only when consent allows;
  photos only with the `PHOTO` scope (ADR-0015).
- KMSA's tenant setting: guardian consent **required before registration** for the under-17 cup.
- Adult players accept a privacy notice at registration that says where data is stored (ADR-0016).

## How the persona is used

- **M1 acceptance (S14):** KMSA runs the Metro Football League with four entrants, from provisioning to a
  corrected, re-approved result and an updated public table.
- **Seeds:** S02 (tenants), S06 (people), S07 (clubs, teams, venues), S09 (competitions) use the names above.
- **UX examples and docs** use KMSA names, never "Team A" or lorem ipsum.
- **Entitlement demos:** a sport quota refusal says the limit, not a plan: "Your plan allows N sports." Only football
  is published in S05, so the S05 demo shows it through the override `MAX_ENABLED_SPORTS = 0` (S05 D18); a 4th sport
  on STANDARD (after cricket, S17) is refused the same way. ELSSC's event pass allows one active edition.
