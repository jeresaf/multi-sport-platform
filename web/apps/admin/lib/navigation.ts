// The shell's navigation (admin-app.md): every entry names the action its screen needs, and the shell shows only the
// entries the user's capabilities allow. Entries whose screens come later open a "not available yet" page. A tenant
// workspace's entries are grouped (My teams, My competitions, Competitions, Registry, Sports configuration, Settings); a
// group with no entry the user may open isn't shown. My teams lists the teams the user holds a role at (S08 D20), My
// competitions the competitions (S09 D24): each opens the record's page, which shows what the capabilities there allow.
import {
  Activity,
  BookOpen,
  Building2,
  CalendarCog,
  ClipboardList,
  CreditCard,
  Landmark,
  LayoutDashboard,
  ListChecks,
  MapPin,
  Medal,
  Network,
  Package,
  ScrollText,
  Settings,
  Shield,
  Trophy,
  UserRound,
  Users,
  type LucideIcon,
} from "lucide-react";
import { platformPath, tenantPath } from "./workspace";

export type NavItem = {
  label: string;
  href: string;
  icon: LucideIcon;
  /** The action the screen needs; none for the workspace's overview. */
  action?: string;
  /** The heading the entry is listed under; none for the overview and the platform console's entries. */
  group?: string;
};

const myTeams = "My teams";
const myCompetitions = "My competitions";
const competitions = "Competitions";
const registry = "Registry";
const sportsConfiguration = "Sports configuration";
const settings = "Settings";

/** A team the user holds a role at, named as the team's read answers (or a placeholder until then). */
export type MyTeam = { id: string; name: string };
/** A competition the user holds a role at (S09 D24), named as its read answers (or a placeholder until then). */
export type MyCompetition = { id: string; name: string };

export function tenantNavigation(
  slug: string,
  teams: readonly MyTeam[] = [],
  competitionsHeld: readonly MyCompetition[] = [],
): NavItem[] {
  const root = tenantPath(slug);
  return [
    { label: "Overview", href: root, icon: LayoutDashboard },
    ...teams.map((team) => ({ label: team.name, href: `${root}/teams/${team.id}`, icon: Shield, group: myTeams })),
    ...competitionsHeld.map((competition) => ({
      label: competition.name,
      href: `${root}/competitions/${competition.id}`,
      icon: Medal,
      group: myCompetitions,
    })),
    {
      label: "Competitions",
      href: `${root}/competitions`,
      icon: Medal,
      action: "competition.read",
      group: competitions,
    },
    { label: "People", href: `${root}/people`, icon: UserRound, action: "person.read", group: registry },
    {
      label: "Organisations",
      href: `${root}/organisations`,
      icon: Landmark,
      action: "organisation.read",
      group: registry,
    },
    { label: "Teams", href: `${root}/teams`, icon: Shield, action: "team.read", group: registry },
    { label: "Venues", href: `${root}/venues`, icon: MapPin, action: "venue.read", group: registry },
    { label: "Sports", href: `${root}/sports`, icon: Trophy, action: "sport.read", group: sportsConfiguration },
    { label: "Formats", href: `${root}/formats`, icon: Network, action: "format.read", group: sportsConfiguration },
    {
      label: "Rules templates",
      href: `${root}/rules-templates`,
      icon: BookOpen,
      action: "ruleset.read",
      group: sportsConfiguration,
    },
    {
      label: "Organisation",
      href: `${root}/settings/organisation`,
      icon: Settings,
      action: "tenant.settings.read",
      group: settings,
    },
    { label: "Members & roles", href: `${root}/settings/members`, icon: Users, action: "membership.read", group: settings },
    {
      label: "Enabled sports",
      href: `${root}/settings/sports`,
      icon: ListChecks,
      action: "tenant.sport.read",
      group: settings,
    },
    {
      label: "Team rules",
      href: `${root}/settings/team-rules`,
      icon: ClipboardList,
      action: "team_policy.read",
      group: settings,
    },
    {
      label: "Fixture rules",
      href: `${root}/settings/fixture-rules`,
      icon: CalendarCog,
      action: "fixture_policy.read",
      group: settings,
    },
    {
      label: "Subscription",
      href: `${root}/settings/subscription`,
      icon: CreditCard,
      action: "tenant.subscription.read",
      group: settings,
    },
  ];
}

export function platformNavigation(): NavItem[] {
  return [
    { label: "Overview", href: platformPath, icon: LayoutDashboard },
    { label: "Tenants", href: `${platformPath}/tenants`, icon: Building2, action: "tenant.read" },
    { label: "Plans", href: `${platformPath}/plans`, icon: Package, action: "plan.read" },
    { label: "Sports", href: `${platformPath}/sports`, icon: Trophy, action: "platform.sport.read" },
    { label: "Formats", href: `${platformPath}/formats`, icon: Network, action: "platform.sport.read" },
    { label: "Rules templates", href: `${platformPath}/rules-templates`, icon: BookOpen, action: "platform.sport.read" },
    { label: "Diagnostics", href: `${platformPath}/diagnostics`, icon: Activity, action: "platform.outbox.read" },
    { label: "Audit", href: `${platformPath}/audit`, icon: ScrollText, action: "platform.audit.read" },
  ];
}

export function isAllowed(item: NavItem, actions: readonly string[]): boolean {
  return item.action === undefined || actions.includes(item.action);
}

export function visibleNavigation(items: readonly NavItem[], actions: readonly string[]): NavItem[] {
  return items.filter((item) => isAllowed(item, actions));
}

/**
 * The entry a path belongs to: itself or a page below it, the most specific one when several match (a team of My
 * teams rather than Teams); a workspace's overview matches only its own path.
 */
export function currentItem(items: readonly NavItem[], pathname: string): NavItem | undefined {
  const [overview, ...sections] = items;
  const matching = sections.filter((item) => pathname === item.href || pathname.startsWith(`${item.href}/`));
  return matching.reduce<NavItem | undefined>((best, item) => (!best || item.href.length > best.href.length ? item : best), undefined) ??
    (overview && pathname === overview.href ? overview : undefined);
}

export type NavSection = { group: string | undefined; items: NavItem[] };

/** Consecutive entries of one group, in order: what the navigation lists under each heading. */
export function navigationSections(items: readonly NavItem[]): NavSection[] {
  const sections: NavSection[] = [];
  for (const item of items) {
    const last = sections.at(-1);
    if (last && last.group === item.group) {
      last.items.push(item);
    } else {
      sections.push({ group: item.group, items: [item] });
    }
  }
  return sections;
}
