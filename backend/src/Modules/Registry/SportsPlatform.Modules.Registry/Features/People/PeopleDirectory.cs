using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Profiles;
using SportsPlatform.Modules.Registry.Infrastructure;
using DomainStatus = SportsPlatform.Modules.Registry.Domain.People.PersonStatus;
using PersonStatus = SportsPlatform.Modules.Registry.Contracts.People.PersonStatus;

namespace SportsPlatform.Modules.Registry.Features.People;

/// <summary><see cref="IPeopleDirectory"/> over the scope's tenant (query filter and RLS).</summary>
public sealed class PeopleDirectory(RegistryDbContext context, TenantToday tenantToday) : IPeopleDirectory
{
    public async Task<IReadOnlyList<PersonSummary>> GetSummariesAsync(
        IReadOnlyCollection<Guid> personIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personIds);
        if (personIds.Count == 0)
        {
            return [];
        }

        var ids = personIds.Distinct().ToArray();
        var rows = await context.Set<Person>().AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.DisplayName, p.Status, p.DateOfBirth })
            .ToListAsync(cancellationToken);
        var today = await tenantToday.GetAsync(cancellationToken);
        return [.. rows.Select(row => new PersonSummary(row.Id, row.DisplayName, Map(row.Status), Age.StatusOn(row.DateOfBirth, today)))];
    }

    public async Task<IReadOnlyList<PersonRoleProfiles>> GetRoleProfilesAsync(
        IReadOnlyCollection<Guid> personIds, string variant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(variant);
        if (personIds.Count == 0)
        {
            return [];
        }

        var ids = personIds.Distinct().ToArray();
        var people = await context.Set<Person>().AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);

        // At most one open profile per person and variant (athletes), and one open staff profile per person (S06 D12).
        var athletes = (await context.Set<AthleteProfile>().AsNoTracking()
                .Where(a => ids.Contains(a.PersonId) && a.Variant == variant && a.Status != ProfileStatus.Archived)
                .Select(a => new { a.PersonId, a.Status, a.PrimaryPosition })
                .ToListAsync(cancellationToken))
            .ToDictionary(a => a.PersonId);
        var staff = (await context.Set<StaffProfile>().AsNoTracking()
                .Where(s => ids.Contains(s.PersonId) && s.Status != ProfileStatus.Archived)
                .SelectMany(s => s.Capabilities.Where(c => c.Variant == variant), (s, c) => new { s.PersonId, s.Status, c.Role })
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.PersonId);

        return [.. people.Select(id => new PersonRoleProfiles(
            id,
            athletes.TryGetValue(id, out var athlete) ? new AthleteProfileSummary(Map(athlete.Status), athlete.PrimaryPosition) : null,
            [.. staff[id].OrderBy(c => c.Role, StringComparer.Ordinal).Select(c => new StaffCapabilitySummary(c.Role, Map(c.Status)))]))];
    }

    public async Task<IReadOnlyList<PersonCandidate>> SearchAsync(
        string text, PeopleSearchFilter filter, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        var people = context.Set<Person>().AsNoTracking().Where(p => p.Status != DomainStatus.Archived);
        if (filter.AthleteVariant is { } athleteVariant)
        {
            people = people.Where(p => context.Set<AthleteProfile>().Any(a =>
                a.PersonId == p.Id && a.Variant == athleteVariant && a.Status != ProfileStatus.Archived));
        }

        if (filter.StaffVariant is { } staffVariant)
        {
            var role = filter.StaffRole;
            people = people.Where(p => context.Set<StaffProfile>().Any(s =>
                s.PersonId == p.Id && s.Status != ProfileStatus.Archived
                && s.Capabilities.Any(c => c.Variant == staffVariant && (role == null || c.Role == role))));
        }

        var rows = await PeopleSearch.Matching(context, people, text.Trim())
            .OrderBy(p => p.LastNameKey).ThenBy(p => p.FirstNameKey).ThenBy(p => p.Id)
            .Take(limit)
            .Select(p => new { p.Id, p.DisplayName, p.Status, p.DateOfBirth })
            .ToListAsync(cancellationToken);
        var today = await tenantToday.GetAsync(cancellationToken);
        return [.. rows.Select(row => new PersonCandidate(
            row.Id, row.DisplayName, row.DateOfBirth?.Year, Age.StatusOn(row.DateOfBirth, today), Map(row.Status)))];
    }

    private static RoleProfileStatus Map(ProfileStatus status) => status switch
    {
        ProfileStatus.Active => RoleProfileStatus.Active,
        ProfileStatus.Inactive => RoleProfileStatus.Inactive,
        ProfileStatus.Retired => RoleProfileStatus.Retired,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static PersonStatus Map(DomainStatus status) => status switch
    {
        DomainStatus.Active => PersonStatus.Active,
        DomainStatus.Inactive => PersonStatus.Inactive,
        DomainStatus.Deceased => PersonStatus.Deceased,
        DomainStatus.Archived => PersonStatus.Archived,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}
