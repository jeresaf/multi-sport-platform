using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence.Seeding;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Contracts.Teams;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships.CreatePlayerMembership;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.CreateStaffAssignment;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;

namespace SportsPlatform.Modules.TeamOperations.Seed.Demo;

/// <summary>
/// The demo tenants' player memberships and staff assignments (S08 D21, Q60; docs/product/pilot-customer.md), from
/// <c>Seed/Demo/Data/demo-memberships.json</c>. Teams are named by slug (<see cref="ITeamDirectory.FindBySlugsAsync"/>),
/// people by display name (<see cref="IPeopleDirectory.SearchAsync"/>: exactly one exact match, or the run stops naming
/// the person); dates are days before the tenant's date; a player's position is their athlete profile's primary
/// position. Each record is created through <c>player_membership.create</c> or <c>staff_assignment.create</c> as the
/// system, so it is audited and publishes <c>TeamMembershipChanged</c> as any other.
/// <para>
/// A person who already has a membership in the team (open or ended), or the role there, is skipped, so a second run
/// changes nothing; a refusal stops the run with its code. A tenant that isn't <c>ACTIVE</c> is skipped. After
/// Registry's people (20) and teams (32).
/// </para>
/// </summary>
public sealed class DemoMembershipSeeder : ISeeder
{
    /// <summary>Bump when the seeder writes something different from the same data.</summary>
    private const int _version = 1;

    private const string _file = "demo-memberships.json";

    /// <summary>More than any demo name matches, so an exact match is never cut off.</summary>
    private const int _searchLimit = 50;

    private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false) },
    };

    private readonly IReadOnlyList<DemoTenantMemberships> _tenants;

    /// <summary>The embedded file (the module's registration).</summary>
    public DemoMembershipSeeder()
        : this(Read(_file))
    {
    }

    private DemoMembershipSeeder(byte[] data)
    {
        _tenants = JsonSerializer.Deserialize<DemoMembershipsFile>(data, _options)?.Tenants
            ?? throw new InvalidOperationException($"Demo data file {_file} is empty.");
        Checksum = $"v{_version}:{Convert.ToHexStringLower(SHA256.HashData(data))}";
    }

    /// <summary>The seeder over another data file of the same shape (tests: a slug or a name the tenant doesn't hold).</summary>
    public static DemoMembershipSeeder FromData(byte[] data) => new(data);

    public string Key => "teamops.demo.memberships";

    public SeedCategory Category => SeedCategory.Demo;

    /// <summary>After Registry's teams (32).</summary>
    public int Order => 40;

    public string Checksum { get; }

    public async Task<SeedOutcome> RunAsync(SeedContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var inserted = 0;
        foreach (var demo in _tenants)
        {
            if (await ActiveTenantAsync(context, demo.Slug, cancellationToken) is not { } tenantId)
            {
                continue;
            }

            var plan = await context.QueryAsTenantAsync(tenantId, (services, ct) => PlanAsync(services, demo, ct), cancellationToken);
            foreach (var player in plan.Players)
            {
                var what = $"the demo membership of {player.Entry.Person} in {player.Entry.Team}";
                await context.RunCommandAsync(
                    TeamOperationsActions.PlayerMembershipCreate,
                    tenantId,
                    async (services, ct) =>
                    {
                        var request = new CreatePlayerMembershipRequest(
                            player.PersonId,
                            StartDate: plan.Today.AddDays(-player.Entry.StartDaysAgo),
                            EndDate: player.Entry.EndDaysAgo is { } endDaysAgo ? plan.Today.AddDays(-endDaysAgo) : null,
                            EndReason: player.Entry.EndReason,
                            Position: player.Position,
                            ShirtNumber: player.Entry.ShirtNumber);
                        await ValidateAsync(services, request, what, ct);
                        var (_, refusal) = await services.GetRequiredService<CreatePlayerMembershipHandler>()
                            .HandleAsync(player.TeamId, request, ct);
                        ThrowIfRefused(refusal, what);
                        return true;
                    },
                    cancellationToken);
                inserted++;
            }

            foreach (var staff in plan.Staff)
            {
                var what = $"the demo assignment of {staff.Entry.Person} as {staff.Entry.Role} in {staff.Entry.Team}";
                await context.RunCommandAsync(
                    TeamOperationsActions.StaffAssignmentCreate,
                    tenantId,
                    async (services, ct) =>
                    {
                        var request = new CreateStaffAssignmentRequest(
                            staff.PersonId, staff.Entry.Role, StartDate: plan.Today.AddDays(-staff.Entry.StartDaysAgo));
                        await ValidateAsync(services, request, what, ct);
                        var (_, refusal) = await services.GetRequiredService<CreateStaffAssignmentHandler>()
                            .HandleAsync(staff.TeamId, request, ct);
                        ThrowIfRefused(refusal, what);
                        return true;
                    },
                    cancellationToken);
                inserted++;
            }
        }

        return new SeedOutcome(inserted, Updated: 0, Deactivated: 0);
    }

    /// <summary>
    /// The tenant's date and the records still missing: every team and person resolved (or the run stops naming them),
    /// those already in the team (or holding the role there) left out, each player's position from their profile.
    /// </summary>
    private static async Task<TenantPlan> PlanAsync(IServiceProvider services, DemoTenantMemberships demo, CancellationToken cancellationToken)
    {
        var today = await services.GetRequiredService<TenantToday>().GetAsync(cancellationToken);
        var teams = await TeamsAsync(services, demo, cancellationToken);
        var people = services.GetRequiredService<IPeopleDirectory>();
        var context = services.GetRequiredService<TeamOperationsDbContext>();

        var players = new List<PlannedPlayer>();
        foreach (var entry in demo.Players)
        {
            var team = teams[entry.Team];
            var filter = PeopleSearchFilter.Athletes(team.Variant, past: entry.EndDaysAgo is not null);
            var personId = await PersonAsync(people, entry.Person, filter, demo.Slug, cancellationToken);
            var exists = await context.Set<PlayerMembership>().AsNoTracking()
                .AnyAsync(m => m.TeamId == team.Id && m.PersonId == personId, cancellationToken);
            if (!exists)
            {
                var profiles = await people.GetRoleProfilesAsync([personId], team.Variant, cancellationToken);
                var position = profiles.SingleOrDefault()?.Athlete?.PrimaryPosition;
                players.Add(new PlannedPlayer(entry, team.Id, personId, position));
            }
        }

        var staff = new List<PlannedStaff>();
        foreach (var entry in demo.Staff)
        {
            var team = teams[entry.Team];
            var personId = await PersonAsync(
                people, entry.Person, PeopleSearchFilter.Staff(team.Variant, entry.Role), demo.Slug, cancellationToken);
            var exists = await context.Set<StaffAssignment>().AsNoTracking()
                .AnyAsync(a => a.TeamId == team.Id && a.PersonId == personId && a.Role == entry.Role, cancellationToken);
            if (!exists)
            {
                staff.Add(new PlannedStaff(entry, team.Id, personId));
            }
        }

        return new TenantPlan(today, players, staff);
    }

    /// <summary>The file's teams by slug; a slug the tenant doesn't hold stops the run.</summary>
    private static async Task<IReadOnlyDictionary<string, TeamSummary>> TeamsAsync(
        IServiceProvider services, DemoTenantMemberships demo, CancellationToken cancellationToken)
    {
        string[] slugs = [.. demo.Players.Select(p => p.Team).Concat(demo.Staff.Select(s => s.Team)).Distinct(StringComparer.Ordinal)];
        var found = (await services.GetRequiredService<ITeamDirectory>().FindBySlugsAsync(slugs, cancellationToken))
            .ToDictionary(t => t.Slug, StringComparer.Ordinal);
        var missing = slugs.FirstOrDefault(slug => !found.ContainsKey(slug));
        return missing is null
            ? found
            : throw new InvalidOperationException(
                $"Demo team '{missing}' of {_file} isn't in tenant '{demo.Slug}': registry.demo.teams runs first, or fix the slug.");
    }

    /// <summary>The one person of the tenant whose display name is <paramref name="name"/> among the filter's; otherwise the run stops.</summary>
    private static async Task<Guid> PersonAsync(
        IPeopleDirectory people, string name, PeopleSearchFilter filter, string tenantSlug, CancellationToken cancellationToken)
    {
        var result = await people.SearchAsync(name, filter, _searchLimit, cancellationToken);
        var matches = result.Items.Where(c => string.Equals(c.DisplayName, name, StringComparison.Ordinal)).ToList();
        if (matches.Count == 1)
        {
            return matches[0].Id;
        }

        // Sorted by last and first name, so a cut-off answer may have left the exact match out (review #165 R3).
        var cutOff = result.HasMore && matches.Count == 0
            ? $" among the first {_searchLimit} the search answered (more matched: raise the seeder's search limit)"
            : string.Empty;
        throw new InvalidOperationException(
            $"Demo person '{name}' of {_file} matches {matches.Count} people with the profile it needs in tenant '{tenantSlug}'{cutOff} " +
            "(exactly one is expected): registry.demo.people runs first, or fix the name.");
    }

    /// <summary>
    /// The demo tenant's ID while it is <c>ACTIVE</c>; null otherwise (skipped until the seeder next runs, as Registry's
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

    /// <summary>Validates the request as the endpoint would (handlers expect a validated request).</summary>
    private static async Task ValidateAsync<T>(IServiceProvider services, T request, string what, CancellationToken cancellationToken)
    {
        var validation = await services.GetRequiredService<IValidator<T>>().ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            var errors = string.Join(", ", validation.Errors.Select(e => $"{e.PropertyName} {e.ErrorCode}"));
            throw new InvalidOperationException($"Demo data of {what} is invalid for {typeof(T).Name}: {errors}");
        }
    }

    /// <summary>
    /// Stops the run when a command refused, with the refusal's code and field errors (not its other members, such as
    /// <c>current</c> or <c>heldBy</c>: they may name people).
    /// </summary>
    private static void ThrowIfRefused(ProblemHttpResult? refusal, string what)
    {
        if (refusal is not null)
        {
            var extensions = refusal.ProblemDetails.Extensions;
            var code = extensions.TryGetValue(ProblemFields.Code, out var value) ? value : refusal.StatusCode;
            var errors = extensions.TryGetValue(ProblemFields.Errors, out var fields) ? $" {JsonSerializer.Serialize(fields)}" : string.Empty;
            throw new InvalidOperationException($"Seeding {what} failed: {code}{errors}.");
        }
    }

    private static byte[] Read(string file)
    {
        using var stream = typeof(DemoMembershipSeeder).Assembly.GetManifestResourceStream(
            $"SportsPlatform.Modules.TeamOperations.Seed.Demo.Data.{file}")
            ?? throw new InvalidOperationException($"Demo data file {file} is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private sealed record TenantPlan(DateOnly Today, IReadOnlyList<PlannedPlayer> Players, IReadOnlyList<PlannedStaff> Staff);

    private sealed record PlannedPlayer(DemoPlayer Entry, Guid TeamId, Guid PersonId, string? Position);

    private sealed record PlannedStaff(DemoStaff Entry, Guid TeamId, Guid PersonId);
}

/// <summary>The shape of <c>demo-memberships.json</c>; <c>_comment</c> says what the file is.</summary>
internal sealed record DemoMembershipsFile(
    [property: JsonPropertyName("_comment")] string Comment,
    IReadOnlyList<DemoTenantMemberships> Tenants);

internal sealed record DemoTenantMemberships(string Slug, IReadOnlyList<DemoPlayer> Players, IReadOnlyList<DemoStaff> Staff);

/// <summary>
/// A player membership: the team's slug, the person's display name, the first day in days before the tenant's date and
/// an optional shirt number; a past membership also has its last day and end reason.
/// </summary>
internal sealed record DemoPlayer(
    string Team,
    string Person,
    int StartDaysAgo,
    string? ShirtNumber = null,
    int? EndDaysAgo = null,
    MembershipEndReason? EndReason = null);

/// <summary>A staff assignment: the team's slug, the person's display name, the role (a definition code) and the first day.</summary>
internal sealed record DemoStaff(string Team, string Person, string Role, int StartDaysAgo);
