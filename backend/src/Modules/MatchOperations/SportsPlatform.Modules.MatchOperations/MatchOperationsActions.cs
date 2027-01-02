using SportsPlatform.BuildingBlocks.Actions;

namespace SportsPlatform.Modules.MatchOperations;

/// <summary>
/// The Match Operations module's actions; exported to docs/generated/actions.md by the CLI. The fixture actions are
/// scopable by <c>COMPETITION</c> as well as the tenant, the policy's by the tenant alone (S10 D18). Match day's are scopable
/// by <c>CONTEST</c> too (S11 D19).
/// </summary>
public static class MatchOperationsActions
{
    private static readonly AssignmentScope[] _competitionScopes = [AssignmentScope.Tenant, AssignmentScope.Competition];
    private static readonly AssignmentScope[] _contestScopes = [AssignmentScope.Tenant, AssignmentScope.Competition, AssignmentScope.Contest];

    // A team manager reads, saves and submits their own team's lineup through the team's door (S11 D9).
    private static readonly AssignmentScope[] _lineupScopes = [.. _contestScopes, AssignmentScope.Team];

    public static readonly ActionDefinition ContestRead = new(
        "contest.read",
        "View the match board, and a published fixture on its own: its sides, schedule, venue, status, rules version, history and officials.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S11",
        scopableBy: _contestScopes,
        availableWhenReadOnly: true);

    public static readonly ActionDefinition ContestOfficialAssign = new(
        "contest.official.assign",
        "Assign an official to a published fixture that isn't over or off, in one of the sport's official roles.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["contest.read"]);

    // The answers a manager of one competition can't get from person.read, which is tenant-wide.
    public static readonly ActionDefinition ContestOfficialCandidates = new(
        "contest.official.candidates",
        "Search the people who hold an official role, with their grade, licence day, clashes and ties to a published fixture's teams.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S11",
        scopableBy: _contestScopes);

    public static readonly ActionDefinition ContestOfficialRemove = new(
        "contest.official.remove",
        "Remove an official from a published fixture that isn't over or off, with a reason; the assignment is kept.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestReadinessOverride = new(
        "contest.readiness.override",
        "Let a published fixture start without a readiness check that fails, with a reason: its lineups, officials or venue.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["contest.read"]);

    // The moves after the start name no entitlement, and those a match needs to finish stay available while read-only (S11 D18):
    // a match that was started is never stuck. The system abandons a cancelled edition's contests too (D15).
    public static readonly ActionDefinition ContestAbandon = new(
        "contest.abandon",
        "Abandon a fixture that is being played, or was interrupted or suspended, with a reason: it isn't played on.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        availableWhenReadOnly: true,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestDelay = new(
        "contest.delay",
        "Delay a published fixture that hasn't started, with a reason: it starts later than planned.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestEnd = new(
        "contest.end",
        "End a fixture that is being played.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S11",
        scopableBy: _contestScopes,
        availableWhenReadOnly: true,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestInterrupt = new(
        "contest.interrupt",
        "Interrupt a fixture that is being played, with a reason: play is expected to go on.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        availableWhenReadOnly: true,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestReopen = new(
        "contest.reopen",
        "Take a fixture back to being played after its end, with a reason, for example when it was ended by mistake.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestResume = new(
        "contest.resume",
        "Resume a fixture that was interrupted or suspended.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S11",
        scopableBy: _contestScopes,
        availableWhenReadOnly: true,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestSuspend = new(
        "contest.suspend",
        "Suspend an interrupted fixture, with a reason: it isn't known when play goes on.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        availableWhenReadOnly: true,
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition ContestStart = new(
        "contest.start",
        "Start a published fixture that is ready: its approved lineups are locked, and its rules version and coverage fixed.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S11",
        scopableBy: _contestScopes,
        entitlement: "LIVE_SCORING",
        grantedWith: ["contest.read"]);

    public static readonly ActionDefinition LineupApprove = new(
        "lineup.approve",
        "Approve a side's submitted lineup for a published fixture that hasn't started, checked again.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["lineup.read"]);

    // For a competition's manager, a scorer and a team's manager: whom their lineups can name, without a read of the team or its people.
    public static readonly ActionDefinition LineupCandidates = new(
        "lineup.candidates",
        "List the roster's players, with number, position and eligibility, and the team's staff a side of a published fixture can pick.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S11",
        scopableBy: _lineupScopes);

    public static readonly ActionDefinition LineupRead = new(
        "lineup.read",
        "View both sides' lineups for a published fixture: starters, bench, captain and staff; at a team, its own, and the other side's once play has begun, if it was approved.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S11",
        scopableBy: _lineupScopes,
        availableWhenReadOnly: true);

    public static readonly ActionDefinition LineupLateChange = new(
        "lineup.late_change",
        "Change a side's approved lineup before the start, with a reason; every revision is kept.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["lineup.candidates", "lineup.read"]);

    public static readonly ActionDefinition LineupReturn = new(
        "lineup.return",
        "Return a side's submitted or approved lineup to draft before the start, with a reason.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S11",
        scopableBy: _contestScopes,
        grantedWith: ["lineup.read"]);

    public static readonly ActionDefinition LineupSubmit = new(
        "lineup.submit",
        "Submit a side's draft lineup for a published fixture that hasn't started; approved at once when the rules ask for no approval.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S11",
        scopableBy: _lineupScopes,
        grantedWith: ["lineup.read"]);

    public static readonly ActionDefinition LineupUpdate = new(
        "lineup.update",
        "Save a side's draft lineup for a published fixture that hasn't started.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S11",
        scopableBy: _lineupScopes,
        grantedWith: ["lineup.candidates", "lineup.read"]);

    // Scopable by TEAM as well: a team manager reads their team's fixtures through the team's door (S10-T5c).
    public static readonly ActionDefinition FixtureRead = new(
        "fixture.read",
        "View an edition's fixtures: each contest's place in the structure, sides, schedule, venue, publication and status, and the " +
        "rounds with their counts, days and byes; or a team's published fixtures.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S10",
        scopableBy: [AssignmentScope.Tenant, AssignmentScope.Competition, AssignmentScope.Team],
        availableWhenReadOnly: true);

    public static readonly ActionDefinition FixtureGenerate = new(
        "fixture.generate",
        "Create a draft fixture for each pairing of an edition's published structure that has none yet; drafts of an earlier draw are deleted first.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read"]);

    public static readonly ActionDefinition FixtureCreate = new(
        "fixture.create",
        "Add a draft fixture by hand: an extra one between two entrants in a round of a league stage, or a replacement for a cancelled one.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read"]);

    public static readonly ActionDefinition FixtureDiscard = new(
        "fixture.discard",
        "Delete a draft fixture that was added by hand.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read"]);

    public static readonly ActionDefinition FixturePublish = new(
        "fixture.publish",
        "Publish an edition's draft fixtures: from then on they are never deleted and change only by a reschedule, a postponement or a cancellation.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read"]);

    public static readonly ActionDefinition ContestPostpone = new(
        "contest.postpone",
        "Postpone a published fixture that hasn't started or is delayed, with a reason: it has no date until it is rescheduled.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read"]);

    public static readonly ActionDefinition ContestCancel = new(
        "contest.cancel",
        "Cancel a published fixture that hasn't started, or is delayed or postponed, with a reason; it can't be undone, only replaced.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read"]);

    /// <summary>The new venue is picked from the candidates, as a draft's is.</summary>
    public static readonly ActionDefinition FixtureReschedule = new(
        "fixture.reschedule",
        "Move a published fixture to another time or venue, or put a postponed one back on, with a reason; its earlier schedules are kept.",
        ActionScope.Tenant,
        AuditRequirement.RequiredWithReason,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read", "fixture.venue_candidates"]);

    public static readonly ActionDefinition FixturePolicyRead = new(
        "fixture_policy.read",
        "View the tenant's fixture rules: whether two fixtures of one team, or at one venue, that are too close together are refused or allowed once confirmed, and how close that is.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S10",
        scopableBy: [AssignmentScope.Tenant],
        availableWhenReadOnly: true);

    public static readonly ActionDefinition FixturePolicyUpdate = new(
        "fixture_policy.update",
        "Change the tenant's fixture rules; fixtures already published stay.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: [AssignmentScope.Tenant],
        grantedWith: ["fixture_policy.read"]);

    /// <summary>The changed fixture is answered as <c>fixture.read</c> does, and its venue picked from the candidates.</summary>
    public static readonly ActionDefinition FixtureSchedule = new(
        "fixture.schedule",
        "Set or clear a draft fixture's date, time and venue, or set those of many rounds' drafts at once.",
        ActionScope.Tenant,
        AuditRequirement.Required,
        since: "S10",
        scopableBy: _competitionScopes,
        grantedWith: ["fixture.read", "fixture.venue_candidates"]);

    public static readonly ActionDefinition FixtureVenueCandidates = new(
        "fixture.venue_candidates",
        "Search the organisation's venues a fixture could be played at.",
        ActionScope.Tenant,
        AuditRequirement.None,
        since: "S10",
        scopableBy: _competitionScopes);
}
