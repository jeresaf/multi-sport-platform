using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.People.Consents;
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

        // At most one open profile per person and variant (athletes), and one open staff and official profile per
        // person (S06 D12).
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
        var officials = (await context.Set<OfficialProfile>().AsNoTracking()
                .Where(o => ids.Contains(o.PersonId) && o.Status != ProfileStatus.Archived)
                .SelectMany(
                    o => o.Capabilities.Where(c => c.Variant == variant),
                    (o, c) => new { o.PersonId, o.Status, c.Role, c.Grade, c.LicenceValidUntil })
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.PersonId);

        return [.. people.Select(id => new PersonRoleProfiles(
            id,
            athletes.TryGetValue(id, out var athlete) ? new AthleteProfileSummary(Map(athlete.Status), athlete.PrimaryPosition) : null,
            [.. staff[id].OrderBy(c => c.Role, StringComparer.Ordinal).Select(c => new StaffCapabilitySummary(c.Role, Map(c.Status)))],
            [.. officials[id].OrderBy(c => c.Role, StringComparer.Ordinal)
                .Select(c => new OfficialCapabilitySummary(c.Role, c.Grade, c.LicenceValidUntil, Map(c.Status)))]))];
    }

    public async Task<IReadOnlyList<PersonEligibilityFacts>> GetEligibilityFactsAsync(
        IReadOnlyCollection<Guid> personIds, DateOnly onDate, DateOnly ageReferenceDate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(personIds);
        if (personIds.Count == 0)
        {
            return [];
        }

        var ids = personIds.Distinct().ToArray();
        var people = await context.Set<Person>().AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Status, p.DateOfBirth })
            .ToListAsync(cancellationToken);
        var consents = (await context.Set<GuardianConsent>().AsNoTracking()
                .Where(c => ids.Contains(c.PersonId) && c.Status == ConsentStatus.Active && c.GivenOn <= onDate)
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.PersonId);
        return [.. people.Select(person => new PersonEligibilityFacts(
            person.Id,
            Map(person.Status),
            Age.StatusOn(person.DateOfBirth, onDate),
            Age.WholeYearsOn(person.DateOfBirth, ageReferenceDate),
            [.. GuardianConsent.ActiveScopes(consents[person.Id]).Select(Map)]))];
    }

    public async Task<PeopleSearchResult> SearchAsync(
        string text, PeopleSearchFilter filter, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        var people = context.Set<Person>().AsNoTracking();
        if (!filter.Past)
        {
            people = people.Where(p => p.Status != DomainStatus.Archived);
        }

        people = PeopleSearch.Matching(context, people, text.Trim());

        // The status of the profile the filter names: the open athlete profile for the variant (one at most, S06 D12),
        // or the open staff or official profile (one of each at most) holding the capability. Null without one.
        IQueryable<SearchRow> rows;
        if (filter.AthleteVariant is { } athleteVariant)
        {
            rows = people.Select(p => new SearchRow
            {
                Person = p,
                ProfileStatus = context.Set<AthleteProfile>()
                    .Where(a => a.PersonId == p.Id && a.Variant == athleteVariant && a.Status != ProfileStatus.Archived)
                    .Select(a => (ProfileStatus?)a.Status)
                    .FirstOrDefault(),
            });
        }
        else if (filter.StaffVariant is { } staffVariant)
        {
            var role = filter.StaffRole;
            rows = people.Select(p => new SearchRow
            {
                Person = p,
                ProfileStatus = context.Set<StaffProfile>()
                    .Where(s => s.PersonId == p.Id && s.Status != ProfileStatus.Archived
                        && s.Capabilities.Any(c => c.Variant == staffVariant && (role == null || c.Role == role)))
                    .Select(s => (ProfileStatus?)s.Status)
                    .FirstOrDefault(),
            });
        }
        else if (filter.OfficialVariant is { } officialVariant)
        {
            var role = filter.OfficialRole;
            rows = people.Select(p => new SearchRow
            {
                Person = p,
                ProfileStatus = context.Set<OfficialProfile>()
                    .Where(o => o.PersonId == p.Id && o.Status != ProfileStatus.Archived
                        && o.Capabilities.Any(c => c.Variant == officialVariant && (role == null || c.Role == role)))
                    .Select(o => (ProfileStatus?)o.Status)
                    .FirstOrDefault(),
            });
        }
        else
        {
            rows = people.Select(p => new SearchRow { Person = p, ProfileStatus = null });
        }

        if (!filter.Past
            && (filter.AthleteVariant is not null || filter.StaffVariant is not null || filter.OfficialVariant is not null))
        {
            rows = rows.Where(row => row.ProfileStatus != null);
        }

        var found = await rows
            .OrderBy(row => row.Person.LastNameKey).ThenBy(row => row.Person.FirstNameKey).ThenBy(row => row.Person.Id)
            .Take(limit + 1)
            .Select(row => new
            {
                row.Person.Id,
                row.Person.DisplayName,
                row.Person.Status,
                row.Person.DateOfBirth,
                row.ProfileStatus,
            })
            .ToListAsync(cancellationToken);
        var today = await tenantToday.GetAsync(cancellationToken);
        return new PeopleSearchResult(
            [.. found.Take(limit).Select(row => new PersonCandidate(
                row.Id,
                row.DisplayName,
                row.DateOfBirth?.Year,
                Age.StatusOn(row.DateOfBirth, today),
                Map(row.Status),
                row.ProfileStatus is { } status ? Map(status) : null))],
            HasMore: found.Count > limit);
    }

    /// <summary>A person and the status of the profile a search's filter names (S08 D15).</summary>
    private sealed class SearchRow
    {
        public required Person Person { get; init; }

        public ProfileStatus? ProfileStatus { get; init; }
    }

    private static RoleProfileStatus Map(ProfileStatus status) => status switch
    {
        ProfileStatus.Active => RoleProfileStatus.Active,
        ProfileStatus.Inactive => RoleProfileStatus.Inactive,
        ProfileStatus.Retired => RoleProfileStatus.Retired,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static PersonConsentScope Map(ConsentScope scope) => scope switch
    {
        ConsentScope.DataProcessing => PersonConsentScope.DataProcessing,
        ConsentScope.PublicProfile => PersonConsentScope.PublicProfile,
        ConsentScope.Photo => PersonConsentScope.Photo,
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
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
