using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Domain.Rosters;
using SportsPlatform.Modules.Competitions.Features;
using SportsPlatform.Modules.Competitions.Features.Competitions.CreateCompetition;
using SportsPlatform.Modules.Competitions.Features.Draws;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Editions.ChangeEditionStatus;
using SportsPlatform.Modules.Competitions.Features.Editions.CreateEdition;
using SportsPlatform.Modules.Competitions.Features.Registrations.DecideRegistration;
using SportsPlatform.Modules.Competitions.Features.Registrations.EnterTeam;
using SportsPlatform.Modules.Competitions.Features.Registrations.TeamDoor;
using SportsPlatform.Modules.Competitions.Features.Rosters;
using SportsPlatform.Modules.Competitions.Features.Rosters.Entries;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;

namespace SportsPlatform.Modules.Competitions.Seed.Demo;

/// <summary>
/// The demo tenants' competitions (S09 D23; docs/product/pilot-customer.md), from
/// <c>Seed/Demo/Data/demo-competitions.json</c>, through Competitions' own commands as the system, so each change is
/// audited and publishes its events as any caller's would. A competition is found by its slug and its edition by its
/// label; each step then looks at what it finds and runs only what is missing (owner, S09-T7 plan): the edition is
/// created, its registration opened, the listed teams entered directly or applied, submitted and approved through the
/// team's door, each entrant's draft roster given the team's current players, registration closed, the structure drawn
/// in the file's order and published. A run that stopped partway resumes where it stopped; a complete one changes
/// nothing. A refusal stops the run with its code; a tenant that isn't <c>ACTIVE</c> is skipped. After Team
/// Operations' memberships (40).
/// </summary>
public sealed class DemoCompetitionSeeder : ISeeder
{
    /// <summary>Bump when the seeder writes something different from the same data.</summary>
    private const int _version = 1;

    private const string _file = "demo-competitions.json";

    private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false) },
    };

    private readonly IReadOnlyList<DemoTenantCompetitions> _tenants;

    /// <summary>The embedded file (the module's registration).</summary>
    public DemoCompetitionSeeder()
        : this(Read(_file))
    {
    }

    private DemoCompetitionSeeder(byte[] data)
    {
        _tenants = JsonSerializer.Deserialize<DemoCompetitionsFile>(data, _options)?.Tenants
            ?? throw new InvalidOperationException($"Demo data file {_file} is empty.");
        var unknown = _tenants.SelectMany(t => t.Competitions)
            .FirstOrDefault(c => c.Edition.Structure is not (null or StructureStatus.Draft or StructureStatus.Published));
        if (unknown is not null)
        {
            throw new InvalidOperationException(
                $"Demo competition '{unknown.Name}' of {_file}: 'structure' is DRAFT (drawn) or PUBLISHED, or left out.");
        }
        Checksum = $"v{_version}:{Convert.ToHexStringLower(SHA256.HashData(data))}";
    }

    /// <summary>The seeder over another data file of the same shape (tests).</summary>
    public static DemoCompetitionSeeder FromData(byte[] data) => new(data);

    public string Key => "competition.demo.competitions";

    public SeedCategory Category => SeedCategory.Demo;

    /// <summary>After Team Operations' memberships (40): the rosters take the teams' players.</summary>
    public int Order => 50;

    public string Checksum { get; }

    public async Task<SeedOutcome> RunAsync(SeedContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var counts = new Counts();
        foreach (var demo in _tenants)
        {
            if (await ActiveTenantAsync(context, demo.Slug, cancellationToken) is not { } tenantId)
            {
                continue;
            }

            var teams = await context.QueryAsTenantAsync(tenantId, (services, ct) => TeamsAsync(services, demo, ct), cancellationToken);
            foreach (var competition in demo.Competitions)
            {
                await new Run(context, tenantId, competition, teams, counts).SeedAsync(cancellationToken);
            }
        }

        return new SeedOutcome(counts.Inserted, counts.Updated, Deactivated: 0);
    }

    /// <summary>The file's teams of the tenant by slug; a slug the tenant doesn't hold stops the run.</summary>
    private static async Task<IReadOnlyDictionary<string, Guid>> TeamsAsync(
        IServiceProvider services, DemoTenantCompetitions demo, CancellationToken cancellationToken)
    {
        string[] slugs =
        [
            .. demo.Competitions
                .SelectMany(c => c.Edition.Entered.Concat(c.Edition.Applied.Select(a => a.Team)))
                .Distinct(StringComparer.Ordinal),
        ];
        var found = (await services.GetRequiredService<ITeamDirectory>().FindBySlugsAsync(slugs, cancellationToken))
            .ToDictionary(t => t.Slug, t => t.Id, StringComparer.Ordinal);
        var missing = slugs.FirstOrDefault(slug => !found.ContainsKey(slug));
        return missing is null
            ? found
            : throw new InvalidOperationException(
                $"Demo team '{missing}' of {_file} isn't in tenant '{demo.Slug}': registry.demo.teams runs first, or fix the slug.");
    }

    /// <summary>
    /// The demo tenant's ID while it is <c>ACTIVE</c>; null otherwise (skipped until the seeder next runs, as the other
    /// demo seeders). A missing tenant stops the run: <c>tenancy.demo.tenants</c> runs first.
    /// </summary>
    private static async Task<Guid?> ActiveTenantAsync(SeedContext context, string slug, CancellationToken cancellationToken)
    {
        var found = await context.Services.GetRequiredService<ITenantDirectory>().GetBySlugAsync(slug, cancellationToken);
        if (found.IsFailure)
        {
            throw new InvalidOperationException(
                $"Demo tenant '{slug}' doesn't exist: tenancy.demo.tenants runs first and creates it ({found.Error.Code}).");
        }

        return found.Value.Status == TenantStatus.Active ? found.Value.Id : null;
    }

    private static byte[] Read(string file)
    {
        using var stream = typeof(DemoCompetitionSeeder).Assembly.GetManifestResourceStream(
            $"SportsPlatform.Modules.Competitions.Seed.Demo.Data.{file}")
            ?? throw new InvalidOperationException($"Demo data file {file} is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private sealed class Counts
    {
        public int Inserted { get; set; }

        public int Updated { get; set; }
    }

    /// <summary>One competition of the file: each step reads the state it starts from and runs only what is missing.</summary>
    private sealed class Run(
        SeedContext seed, Guid tenantId, DemoCompetition competition, IReadOnlyDictionary<string, Guid> teams, Counts counts)
    {
        private DemoEdition Demo => competition.Edition;

        public async Task SeedAsync(CancellationToken cancellationToken)
        {
            var competitionId = await CompetitionAsync(cancellationToken);
            var editionId = await EditionAsync(competitionId, cancellationToken);
            var edition = await ReadEditionAsync(editionId, cancellationToken);

            if (edition.Status == EditionStatus.Draft && Demo.Status != EditionStatus.Draft)
            {
                await ChangeAsync(
                    CompetitionsActions.EditionRegistrationOpen,
                    "opening registration",
                    services => services.GetRequiredService<ChangeEditionStatusHandler>()
                        .OpenRegistrationAsync(competitionId, editionId, null, IfMatch.None, cancellationToken),
                    cancellationToken);
            }

            var entrants = new List<Registration>();
            foreach (var slug in Demo.Entered)
            {
                entrants.Add(await EnteredAsync(competitionId, editionId, slug, cancellationToken));
            }

            foreach (var application in Demo.Applied)
            {
                await AppliedAsync(competitionId, editionId, application, cancellationToken);
            }

            if (Demo.Rosters)
            {
                foreach (var registration in entrants.Where(r => r.Status == RegistrationStatus.Approved))
                {
                    await RosterAsync(competitionId, editionId, registration.Id, cancellationToken);
                }
            }

            edition = await ReadEditionAsync(editionId, cancellationToken);
            if (edition.Status == EditionStatus.RegistrationOpen && Demo.Status == EditionStatus.RegistrationClosed)
            {
                await ChangeAsync(
                    CompetitionsActions.EditionRegistrationClose,
                    "closing registration",
                    services => services.GetRequiredService<ChangeEditionStatusHandler>()
                        .CloseRegistrationAsync(competitionId, editionId, null, IfMatch.None, cancellationToken),
                    cancellationToken);
            }

            if (Demo.Structure is { } structure)
            {
                // The file's approved entrants in its order: one withdrawn since is left out of the draw, as it would be.
                Guid?[] order = [.. entrants.Where(r => r.Status == RegistrationStatus.Approved).Select(r => (Guid?)r.Id)];
                await StructureAsync(competitionId, editionId, order, structure, cancellationToken);
            }
        }

        private async Task<Guid> CompetitionAsync(CancellationToken cancellationToken)
        {
            if (await QueryAsync((c, ct) => c.Set<Competition>().Where(x => x.Slug == competition.Slug).Select(x => (Guid?)x.Id)
                    .SingleOrDefaultAsync(ct), cancellationToken) is { } existing)
            {
                return existing;
            }

            var request = new CreateCompetitionRequest(competition.Variant, competition.Name);
            var id = await seed.RunCommandAsync(
                CompetitionsActions.CompetitionCreate,
                tenantId,
                async (services, ct) =>
                {
                    await ValidateAsync(services, request, ct);
                    var (created, refusal) = await services.GetRequiredService<CreateCompetitionHandler>().HandleAsync(request, ct);
                    ThrowIfRefused(refusal, "creating it");
                    return created!.Value;
                },
                cancellationToken);
            counts.Inserted++;

            var slug = await QueryAsync((c, ct) => c.Set<Competition>().Where(x => x.Id == id).Select(x => x.Slug).SingleAsync(ct), cancellationToken);
            return slug == competition.Slug
                ? id
                : throw new InvalidOperationException(
                    $"Demo competition '{competition.Name}' of {_file} was given the slug '{slug}', not '{competition.Slug}': fix the slug.");
        }

        private async Task<Guid> EditionAsync(Guid competitionId, CancellationToken cancellationToken)
        {
            if (await QueryAsync((c, ct) => c.Set<Edition>().Where(e => e.CompetitionId == competitionId && e.Label == Demo.Label)
                    .Select(e => (Guid?)e.Id).SingleOrDefaultAsync(ct), cancellationToken) is { } existing)
            {
                return existing;
            }

            var body = new CreateEditionBody(Demo.Label, Demo.StartDate, Demo.EndDate, Demo.EntryMode, Demo.Rules);
            var id = await seed.RunCommandAsync(
                CompetitionsActions.EditionCreate,
                tenantId,
                async (services, ct) =>
                {
                    await ValidateAsync(services, body, ct);
                    var (created, refusal) = await services.GetRequiredService<CreateEditionHandler>().HandleAsync(competitionId, body, ct);
                    ThrowIfRefused(refusal, $"creating edition {Demo.Label}");
                    return created!.Value;
                },
                cancellationToken);
            counts.Inserted++;
            return id;
        }

        /// <summary>
        /// The team's registration, entered directly when it has none. One in any status counts: a team withdrawn or
        /// rejected since is left as it is, not entered again.
        /// </summary>
        private async Task<Registration> EnteredAsync(Guid competitionId, Guid editionId, string slug, CancellationToken cancellationToken)
        {
            var teamId = teams[slug];
            if (await RegistrationAsync(editionId, teamId, cancellationToken) is { } existing)
            {
                return existing;
            }

            var request = new EnterTeamRequest(teamId);
            var id = await seed.RunCommandAsync(
                CompetitionsActions.RegistrationEnter,
                tenantId,
                async (services, ct) =>
                {
                    await ValidateAsync(services, request, ct);
                    var (entered, refusal) = await services.GetRequiredService<EnterTeamHandler>()
                        .HandleAsync(competitionId, editionId, request, ct);
                    ThrowIfRefused(refusal, $"entering {slug}");
                    return entered!.Value;
                },
                cancellationToken);
            counts.Inserted++;
            return await RegistrationAsync(editionId, teamId, cancellationToken)
                ?? throw new InvalidOperationException($"The entry of {slug} was saved, so it is found ({id}).");
        }

        /// <summary>
        /// The team's application: made, submitted, and approved when the file says so, each step once. One in another
        /// status (withdrawn, rejected, waitlisted) is left as it is.
        /// </summary>
        private async Task AppliedAsync(Guid competitionId, Guid editionId, DemoApplication application, CancellationToken cancellationToken)
        {
            var teamId = teams[application.Team];
            var registration = await RegistrationAsync(editionId, teamId, cancellationToken);
            if (registration is null)
            {
                var request = new ApplyForTeamRequest(editionId);
                await seed.RunCommandAsync(
                    CompetitionsActions.RegistrationCreate,
                    tenantId,
                    async (services, ct) =>
                    {
                        await ValidateAsync(services, request, ct);
                        var (_, refusal) = await services.GetRequiredService<TeamRegistrationHandler>().ApplyAsync(teamId, request, ct);
                        ThrowIfRefused(refusal, $"applying for {application.Team}");
                        return true;
                    },
                    cancellationToken);
                counts.Inserted++;
                registration = await RegistrationAsync(editionId, teamId, cancellationToken)
                    ?? throw new InvalidOperationException($"The application of {application.Team} was saved, so it is found.");
            }

            if (registration.Status == RegistrationStatus.Draft)
            {
                await ChangeAsync(
                    CompetitionsActions.RegistrationSubmit,
                    $"submitting {application.Team}",
                    async services =>
                    {
                        var (_, refusal) = await services.GetRequiredService<TeamRegistrationHandler>()
                            .SubmitAsync(teamId, registration.Id, null, IfMatch.None, cancellationToken);
                        return refusal;
                    },
                    cancellationToken);
                registration = (await RegistrationAsync(editionId, teamId, cancellationToken))!;
            }

            if (application.Approved && registration.Status == RegistrationStatus.Submitted)
            {
                await ChangeAsync(
                    CompetitionsActions.RegistrationApprove,
                    $"approving {application.Team}",
                    services => services.GetRequiredService<DecideRegistrationHandler>()
                        .ApproveAsync(competitionId, editionId, registration.Id, null, IfMatch.None, cancellationToken),
                    cancellationToken);
            }
        }

        /// <summary>The entrant's roster: each of the team's players on the roster's day who isn't on it yet, while it is a draft.</summary>
        private async Task RosterAsync(Guid competitionId, Guid editionId, Guid registrationId, CancellationToken cancellationToken)
        {
            var missing = await seed.QueryAsTenantAsync(
                tenantId,
                async (services, ct) =>
                {
                    var context = services.GetRequiredService<CompetitionsDbContext>();
                    var roster = await context.Set<Roster>().AsNoTracking().Include(r => r.Entries)
                        .SingleAsync(r => r.RegistrationId == registrationId, ct);
                    if (roster.Status != RosterStatus.Draft)
                    {
                        return (roster.Id, People: (IReadOnlyList<Guid>)[]);
                    }

                    var edition = await context.Set<Edition>().AsNoTracking().SingleAsync(e => e.Id == editionId, ct);
                    var today = await services.GetRequiredService<TenantToday>().GetAsync(ct);
                    var players = await services.GetRequiredService<ITeamMembers>()
                        .GetPlayersAsync(roster.TeamId, RosterChanges.DayOf(edition, today), ct);
                    // Every entry it ever had: a player removed since stays removed.
                    var listed = roster.Entries.Select(e => e.PersonId).ToHashSet();
                    return (roster.Id, People: (IReadOnlyList<Guid>)[.. players.Select(p => p.PersonId).Distinct().Where(p => !listed.Contains(p))]);
                },
                cancellationToken);

            foreach (var personId in missing.People)
            {
                var request = new AddRosterEntryRequest(personId);
                await seed.RunCommandAsync(
                    CompetitionsActions.RosterEntryAdd,
                    tenantId,
                    async (services, ct) =>
                    {
                        await ValidateAsync(services, request, ct);
                        var (_, refusal) = await services.GetRequiredService<RosterEntriesHandler>()
                            .AddAsync(new RosterRoute.OfCompetition(competitionId, editionId, missing.Id), request, ct);
                        ThrowIfRefused(refusal, "adding a team's player to its roster");
                        return true;
                    },
                    cancellationToken);
                counts.Inserted++;
            }
        }

        /// <summary>
        /// The structure: drawn in <paramref name="order"/> when not drawn, then published when the file says so. A draft
        /// draw is published as it is: one gone stale since (the entrants or rules changed) is refused, which stops the
        /// run until it is drawn again or the database is reset.
        /// </summary>
        private async Task StructureAsync(
            Guid competitionId, Guid editionId, IReadOnlyList<Guid?> order, StructureStatus target, CancellationToken cancellationToken)
        {
            var edition = await ReadEditionAsync(editionId, cancellationToken);
            if (edition.StructureStatus == StructureStatus.None)
            {
                await ChangeAsync(
                    CompetitionsActions.StageDrawRun,
                    "running the draw",
                    async services =>
                    {
                        await ValidateAsync(services, new RunDrawRequest(order), cancellationToken);
                        return await services.GetRequiredService<RunDrawHandler>()
                            .DrawAsync(competitionId, editionId, DrawKind.Run, order, null, cancellationToken);
                    },
                    cancellationToken);
                edition = await ReadEditionAsync(editionId, cancellationToken);
            }

            if (edition.StructureStatus == StructureStatus.Draft && target == StructureStatus.Published)
            {
                var request = new PublishStructureRequest(edition.CurrentDrawId);
                await ChangeAsync(
                    CompetitionsActions.StagePublish,
                    "publishing the structure",
                    services => services.GetRequiredService<PublishStructureHandler>()
                        .PublishAsync(competitionId, editionId, request, cancellationToken),
                    cancellationToken);
            }
        }

        private Task<Registration?> RegistrationAsync(Guid editionId, Guid teamId, CancellationToken cancellationToken) =>
            QueryAsync((c, ct) => c.Set<Registration>().AsNoTracking()
                .Where(r => r.EditionId == editionId && r.TeamId == teamId)
                .OrderByDescending(r => EF.Property<DateTimeOffset>(r, AuditColumns.CreatedAt)).ThenByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct), cancellationToken);

        private Task<Edition> ReadEditionAsync(Guid editionId, CancellationToken cancellationToken) =>
            QueryAsync((c, ct) => c.Set<Edition>().AsNoTracking().SingleAsync(e => e.Id == editionId, ct), cancellationToken);

        private Task<T> QueryAsync<T>(Func<CompetitionsDbContext, CancellationToken, Task<T>> query, CancellationToken cancellationToken) =>
            seed.QueryAsTenantAsync(tenantId, (services, ct) => query(services.GetRequiredService<CompetitionsDbContext>(), ct), cancellationToken);

        /// <summary>Runs one change as the system; a refusal stops the run.</summary>
        private async Task ChangeAsync(
            ActionDefinition action, string what, Func<IServiceProvider, Task<ProblemHttpResult?>> change, CancellationToken cancellationToken)
        {
            await seed.RunCommandAsync(
                action,
                tenantId,
                async (services, _) =>
                {
                    ThrowIfRefused(await change(services), what);
                    return true;
                },
                cancellationToken);
            counts.Updated++;
        }

        /// <summary>Validates the request as the endpoint would (handlers expect a validated request).</summary>
        private async Task ValidateAsync<T>(IServiceProvider services, T request, CancellationToken cancellationToken)
        {
            var validation = await services.GetRequiredService<IValidator<T>>().ValidateAsync(request, cancellationToken);
            if (!validation.IsValid)
            {
                var errors = string.Join(", ", validation.Errors.Select(e => $"{e.PropertyName} {e.ErrorCode}"));
                throw new InvalidOperationException(
                    $"Demo data of {competition.Name} in {_file} is invalid for {typeof(T).Name}: {errors}");
            }
        }

        /// <summary>Stops the run with the refusal's code and field errors (not its other members: they may name people).</summary>
        private void ThrowIfRefused(ProblemHttpResult? refusal, string what)
        {
            if (refusal is not null)
            {
                var extensions = refusal.ProblemDetails.Extensions;
                var code = extensions.TryGetValue(ProblemFields.Code, out var value) ? value : refusal.StatusCode;
                var errors = extensions.TryGetValue(ProblemFields.Errors, out var fields) ? $" {JsonSerializer.Serialize(fields)}" : string.Empty;
                throw new InvalidOperationException($"Seeding demo competition {competition.Name} failed {what}: {code}{errors}.");
            }
        }
    }
}

/// <summary>The shape of <c>demo-competitions.json</c>; <c>_comment</c> says what the file is.</summary>
internal sealed record DemoCompetitionsFile(
    [property: JsonPropertyName("_comment")] string Comment,
    IReadOnlyList<DemoTenantCompetitions> Tenants);

internal sealed record DemoTenantCompetitions(string Slug, IReadOnlyList<DemoCompetition> Competitions);

/// <summary>A competition: its slug (as proposed from the name), name, variant and its one edition.</summary>
internal sealed record DemoCompetition(string Slug, string Name, string Variant, DemoEdition Edition);

/// <summary>
/// An edition: its label, days, entry mode and rules as the create takes them; where it ends up (<c>status</c>, and the
/// structure <c>DRAFT</c> when drawn, <c>PUBLISHED</c> when also published, or none); the teams entered directly, in seeding order, and those that apply.
/// </summary>
internal sealed record DemoEdition(
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    EditionEntryMode EntryMode,
    EditionRulesBody Rules,
    EditionStatus Status,
    IReadOnlyList<string>? Entered = null,
    IReadOnlyList<DemoApplication>? Applied = null,
    bool Rosters = false,
    StructureStatus? Structure = null)
{
    public IReadOnlyList<string> Entered { get; init; } = Entered ?? [];

    public IReadOnlyList<DemoApplication> Applied { get; init; } = Applied ?? [];
}

/// <summary>A team that applies through its own door; approved when <see cref="Approved"/>.</summary>
internal sealed record DemoApplication(string Team, bool Approved = false);
