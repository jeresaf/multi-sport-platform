using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.Modules.Competitions.Contracts.Competitions;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ChangeContestStatus;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.GenerateFixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublishFixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.RescheduleFixture;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleRounds;
using SportsPlatform.Modules.MatchOperations.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;

namespace SportsPlatform.Modules.MatchOperations.Seed.Demo;

/// <summary>
/// The demo tenants' fixtures (S10 D25; docs/product/pilot-customer.md), from <c>Seed/Demo/Data/demo-fixtures.json</c>,
/// through Match Operations' own commands as the system. Each step reads the state it starts from and runs only when its
/// result is missing: the edition's fixtures are generated when it has none; while nothing is published, the ones without
/// a date are dated, the home grounds set and the first rounds published; then a named fixture is rescheduled or
/// postponed while it stands as it was published. So a run that stopped partway resumes, a complete one changes nothing,
/// and what a user changed after it is left as it is. A refusal, or a name the tenant doesn't hold exactly once, stops the run; a tenant
/// that isn't <c>ACTIVE</c> is skipped. After Competitions' editions (50).
/// </summary>
public sealed class DemoFixtureSeeder : ISeeder
{
    /// <summary>Bump when the seeder writes something different from the same data.</summary>
    private const int _version = 1;

    private const string _file = "demo-fixtures.json";

    /// <summary>More than any demo venue's name matches, so an exact match is never cut off.</summary>
    private const int _searchLimit = 50;

    private readonly IReadOnlyList<DemoTenantFixtures> _tenants;

    /// <summary>The embedded file (the module's registration).</summary>
    public DemoFixtureSeeder()
        : this(DemoSeed.Read<DemoFixtureSeeder>(_file))
    {
    }

    private DemoFixtureSeeder(byte[] data)
    {
        _tenants = DemoSeed.Parse<DemoFixturesFile>(data, _file).Tenants;
        Checksum = DemoSeed.Checksum(_version, data);
    }

    /// <summary>The seeder over another data file of the same shape (tests).</summary>
    public static DemoFixtureSeeder FromData(byte[] data) => new(data);

    public string Key => "operations.demo.fixtures";

    public SeedCategory Category => SeedCategory.Demo;

    /// <summary>After Competitions' editions (50), whose published structure the fixtures come from.</summary>
    public int Order => 60;

    public string Checksum { get; }

    public async Task<SeedOutcome> RunAsync(SeedContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var tenants = context.Services.GetRequiredService<ITenantDirectory>();
        var counts = new Counts();
        foreach (var demo in _tenants)
        {
            if (await tenants.FindActiveDemoTenantAsync(demo.Slug, cancellationToken) is not { } tenantId)
            {
                continue;
            }

            foreach (var entry in demo.Editions)
            {
                var (edition, teams) = await context.QueryAsTenantAsync(
                    tenantId, (services, ct) => FindAsync(services, demo.Slug, entry, ct), cancellationToken);
                await new Run(context, tenantId, entry, edition, teams, counts).SeedAsync(cancellationToken);
            }
        }

        return new SeedOutcome(counts.Inserted, counts.Updated, Deactivated: 0);
    }

    /// <summary>The entry's edition and the teams it names, by slug; one the tenant doesn't hold stops the run.</summary>
    private static async Task<(EditionSummary Edition, IReadOnlyDictionary<string, Guid> Teams)> FindAsync(
        IServiceProvider services, string tenantSlug, DemoEditionFixtures entry, CancellationToken cancellationToken)
    {
        var edition = await services.GetRequiredService<ICompetitionDirectory>()
            .FindEditionAsync(entry.Competition, entry.Edition, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Demo edition '{entry.Competition}/{entry.Edition}' of {_file} isn't in tenant '{tenantSlug}': " +
                "competition.demo.competitions runs first, or fix the slugs.");

        string[] slugs =
        [
            .. entry.HomeGrounds.Select(g => g.Team)
                .Concat(entry.Rescheduled.SelectMany(f => new[] { f.Home, f.Away }))
                .Concat(entry.Postponed.SelectMany(f => new[] { f.Home, f.Away }))
                .Distinct(StringComparer.Ordinal),
        ];
        var teams = (await services.GetRequiredService<ITeamDirectory>().FindBySlugsAsync(slugs, cancellationToken))
            .ToDictionary(t => t.Slug, t => t.Id, StringComparer.Ordinal);
        var missing = slugs.FirstOrDefault(slug => !teams.ContainsKey(slug));
        return missing is null
            ? (edition, teams)
            : throw new InvalidOperationException(
                $"Demo team '{missing}' of {_file} isn't in tenant '{tenantSlug}': registry.demo.teams runs first, or fix the slug.");
    }

    private sealed class Counts
    {
        public int Inserted { get; set; }

        public int Updated { get; set; }
    }

    /// <summary>One edition of the file.</summary>
    private sealed class Run(
        SeedContext seed,
        Guid tenantId,
        DemoEditionFixtures entry,
        EditionSummary edition,
        IReadOnlyDictionary<string, Guid> teams,
        Counts counts)
    {
        private readonly Guid _competitionId = edition.Competition.Id;

        public async Task SeedAsync(CancellationToken cancellationToken)
        {
            var contests = await ContestsAsync(cancellationToken);
            if (contests.All(c => c.Publication == FixturePublication.Draft))
            {
                // Before anything is written, so a wrong name leaves nothing half done.
                var grounds = await GroundsAsync(cancellationToken);
                if (contests.Count == 0)
                {
                    await GenerateAsync(cancellationToken);
                    contests = await ContestsAsync(cancellationToken);
                }

                if (contests.Any(c => c.StartsAt is null))
                {
                    await DateAsync(contests, cancellationToken);
                    contests = await ContestsAsync(cancellationToken);
                }

                foreach (var (teamId, venueId) in grounds)
                {
                    foreach (var contest in contests.Where(c => TeamOf(c, ContestSide.Home) == teamId && c.VenueId != venueId))
                    {
                        await MoveToAsync(contest, venueId, cancellationToken);
                    }
                }

                await PublishAsync(contests, cancellationToken);
                contests = await ContestsAsync(cancellationToken);
            }

            foreach (var change in entry.Rescheduled)
            {
                if (AsPublished(contests, change.Round, change.Home, change.Away) is { } contest)
                {
                    await RescheduleAsync(contest, change, cancellationToken);
                }
            }

            foreach (var change in entry.Postponed)
            {
                if (AsPublished(contests, change.Round, change.Home, change.Away) is { } contest)
                {
                    await PostponeAsync(contest, change, cancellationToken);
                }
            }
        }

        private async Task GenerateAsync(CancellationToken cancellationToken) =>
            counts.Inserted += await seed.RunCommandAsync(
                MatchOperationsActions.FixtureGenerate,
                tenantId,
                async (services, ct) =>
                {
                    var generated = await services.GetRequiredService<GenerateFixturesHandler>().HandleAsync(_competitionId, edition.Id, ct);
                    DemoSeed.ThrowIfRefused(generated.IsSuccess ? null : generated.Error.ToProblem(), What("generating them"));
                    return generated.Value.Created;
                },
                cancellationToken);

        /// <summary>
        /// Every round of the edition's one stage, by the file's plan, each fixture at its home team's venue; those that
        /// have a date keep it.
        /// </summary>
        private async Task DateAsync(IReadOnlyList<Contest> contests, CancellationToken cancellationToken)
        {
            var request = new ScheduleRoundsRequest(
                contests.Select(c => c.StageId).Distinct().Single(),
                contests.Min(c => c.RoundNumber),
                contests.Max(c => c.RoundNumber),
                entry.Schedule.FirstDate,
                entry.Schedule.IntervalDays,
                entry.Schedule.KickOffs,
                VenueRule.Home);
            await ChangeAsync(
                MatchOperationsActions.FixtureSchedule,
                async (services, ct) =>
                {
                    await DemoSeed.ValidateAsync(services, request, What("dating them"), ct);
                    var (_, refusal) = await services.GetRequiredService<ScheduleRoundsHandler>()
                        .HandleAsync(_competitionId, edition.Id, request, ct);
                    DemoSeed.ThrowIfRefused(refusal?.ToProblem(), What("dating them"));
                },
                cancellationToken);
        }

        /// <summary>The draft at <paramref name="venueId"/>, on the day and at the time it has.</summary>
        private Task MoveToAsync(Contest contest, Guid venueId, CancellationToken cancellationToken)
        {
            var time = contest is { StartsAt: { } startsAt, TimeZone: { } timeZone }
                ? ContestSchedule.LocalTimeOf(startsAt, timeZone).ToString(ScheduleFixtureRequest.TimeFormat, CultureInfo.InvariantCulture)
                : null;
            var request = new ScheduleFixtureRequest(contest.LocalDate, time, venueId);
            return ChangeAsync(
                MatchOperationsActions.FixtureSchedule,
                async (services, ct) =>
                {
                    await DemoSeed.ValidateAsync(services, request, What("setting a home ground"), ct);
                    var refusal = await services.GetRequiredService<ScheduleFixtureHandler>()
                        .HandleAsync(_competitionId, edition.Id, contest.Id, request, IfMatch.None, ct);
                    DemoSeed.ThrowIfRefused(refusal?.ToProblem(), What("setting a home ground"));
                },
                cancellationToken);
        }

        /// <summary>The first rounds; any conflict, a warning too, stops the run: the file's plan has none.</summary>
        private Task PublishAsync(IReadOnlyList<Contest> contests, CancellationToken cancellationToken)
        {
            var rounds = contests.Where(c => c.RoundNumber <= entry.PublishedRounds).Select(c => c.RoundId).Distinct().ToList();
            var request = new PublishFixturesRequest(RoundIds: rounds);
            return ChangeAsync(
                MatchOperationsActions.FixturePublish,
                async (services, ct) =>
                {
                    await DemoSeed.ValidateAsync(services, request, What("publishing them"), ct);
                    var (_, refusal) = await services.GetRequiredService<PublishFixturesHandler>()
                        .HandleAsync(_competitionId, edition.Id, request, ct);
                    DemoSeed.ThrowIfRefused(refusal, What("publishing them"));
                },
                cancellationToken);
        }

        /// <summary>To another day or time, at the venue it has.</summary>
        private Task RescheduleAsync(Contest contest, DemoReschedule change, CancellationToken cancellationToken)
        {
            var what = What($"rescheduling {change.Home} v {change.Away}");
            var request = new RescheduleFixtureRequest(change.Date, change.Time, contest.VenueId, change.Reason, change.PublicNote);
            return ChangeAsync(
                MatchOperationsActions.FixtureReschedule,
                async (services, ct) =>
                {
                    await DemoSeed.ValidateAsync(services, request, what, ct);
                    DemoSeed.ThrowIfRefused(
                        await services.GetRequiredService<RescheduleFixtureHandler>()
                            .HandleAsync(_competitionId, edition.Id, contest.Id, request, IfMatch.None, ct),
                        what);
                },
                cancellationToken);
        }

        private Task PostponeAsync(Contest contest, DemoPostponement change, CancellationToken cancellationToken)
        {
            var what = What($"postponing {change.Home} v {change.Away}");
            var request = new ChangeContestStatusRequest(change.Reason, change.PublicNote);
            return ChangeAsync(
                MatchOperationsActions.ContestPostpone,
                async (services, ct) =>
                {
                    await DemoSeed.ValidateAsync(services, request, what, ct);
                    var postponed = await services.GetRequiredService<ChangeContestStatusHandler>()
                        .HandleAsync(_competitionId, edition.Id, contest.Id, ContestStatus.Postponed, request, IfMatch.None, ct);
                    DemoSeed.ThrowIfRefused(postponed.IsSuccess ? null : postponed.Error.ToProblem(), what);
                },
                cancellationToken);
        }

        /// <summary>
        /// The file's fixture while it stands as it was published; null once it was moved, postponed, cancelled or
        /// replaced. One the edition doesn't have stops the run.
        /// </summary>
        private Contest? AsPublished(IReadOnlyList<Contest> contests, int round, string home, string away)
        {
            var found = contests
                .Where(c => c.RoundNumber == round && TeamOf(c, ContestSide.Home) == teams[home] && TeamOf(c, ContestSide.Away) == teams[away])
                .ToList();
            return found switch
            {
                [] => throw new InvalidOperationException(
                    $"Demo fixture {home} v {away} of {_file} isn't in round {round} of {entry.Competition}/{entry.Edition}."),
                [{ Status: ContestStatus.NotStarted, ScheduleVersion: 1 } only] => only,
                _ => null,
            };
        }

        /// <summary>The file's home grounds: each venue's name matches exactly one open venue, or the run stops.</summary>
        private Task<IReadOnlyList<(Guid TeamId, Guid VenueId)>> GroundsAsync(CancellationToken cancellationToken) =>
            seed.QueryAsTenantAsync(
                tenantId,
                async (services, ct) =>
                {
                    var venues = services.GetRequiredService<IVenueDirectory>();
                    var grounds = new List<(Guid, Guid)>();
                    foreach (var ground in entry.HomeGrounds)
                    {
                        var matches = (await venues.SearchAsync(ground.Venue, edition.Competition.Variant, _searchLimit, ct)).Items
                            .Where(v => string.Equals(v.Name, ground.Venue, StringComparison.Ordinal))
                            .ToList();
                        grounds.Add(matches is [var venue]
                            ? (teams[ground.Team], venue.Id)
                            : throw new InvalidOperationException(
                                $"Demo venue '{ground.Venue}' of {_file} matches {matches.Count} open venues of the tenant (exactly one is " +
                                "expected): registry.demo.venues runs first, or fix the name."));
                    }

                    return (IReadOnlyList<(Guid, Guid)>)grounds;
                },
                cancellationToken);

        private Task<List<Contest>> ContestsAsync(CancellationToken cancellationToken) =>
            seed.QueryAsTenantAsync(
                tenantId,
                (services, ct) => services.GetRequiredService<MatchOperationsDbContext>().Set<Contest>().AsNoTracking()
                    .Include(c => c.Participants)
                    .Where(c => c.EditionId == edition.Id)
                    .OrderBy(c => c.RoundNumber).ThenBy(c => c.Sequence).ThenBy(c => c.Id)
                    .ToListAsync(ct),
                cancellationToken);

        private static Guid? TeamOf(Contest contest, ContestSide side) => contest.Participants.Single(p => p.Side == side).TeamId;

        private string What(string step) => $"the demo fixtures of {entry.Competition}/{entry.Edition}, {step},";

        /// <summary>Runs one change as the system.</summary>
        private async Task ChangeAsync(
            ActionDefinition action, Func<IServiceProvider, CancellationToken, Task> change, CancellationToken cancellationToken)
        {
            await seed.RunCommandAsync(
                action,
                tenantId,
                async (services, ct) =>
                {
                    await change(services, ct);
                    return true;
                },
                cancellationToken);
            counts.Updated++;
        }
    }
}

/// <summary>The shape of <c>demo-fixtures.json</c>; <c>_comment</c> says what the file is.</summary>
internal sealed record DemoFixturesFile(
    [property: JsonPropertyName("_comment")] string Comment,
    IReadOnlyList<DemoTenantFixtures> Tenants);

internal sealed record DemoTenantFixtures(string Slug, IReadOnlyList<DemoEditionFixtures> Editions);

/// <summary>
/// An edition by its competition's slug and its own: its rounds' days and kick-offs, the grounds of teams without a home
/// venue, how many rounds are published, and the published fixtures that changed since.
/// </summary>
internal sealed record DemoEditionFixtures(
    string Competition,
    string Edition,
    DemoRoundSchedule Schedule,
    int PublishedRounds,
    IReadOnlyList<DemoHomeGround> HomeGrounds,
    IReadOnlyList<DemoReschedule> Rescheduled,
    IReadOnlyList<DemoPostponement> Postponed);

/// <summary>Round 1 on <see cref="FirstDate"/>, each next one <see cref="IntervalDays"/> later; kick-offs as the bulk plan takes them.</summary>
internal sealed record DemoRoundSchedule(DateOnly FirstDate, int IntervalDays, IReadOnlyList<string> KickOffs);

/// <summary>A team's slug and the name of the venue its home fixtures are played at.</summary>
internal sealed record DemoHomeGround(string Team, string Venue);

/// <summary>A published fixture (its round and teams' slugs) moved to another day or time.</summary>
internal sealed record DemoReschedule(int Round, string Home, string Away, DateOnly Date, string Time, string Reason, string PublicNote);

internal sealed record DemoPostponement(int Round, string Home, string Away, string Reason, string PublicNote);
