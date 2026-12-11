using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Features.People.ListPeople;
using SportsPlatform.Modules.Registry.Infrastructure;

namespace SportsPlatform.Modules.Registry.Features.People;

/// <summary>
/// How a text finds people (S06 D22), shared by the People directory's <c>q</c> and <c>IPeopleDirectory.SearchAsync</c>
/// (S08 D15): a name or an alias (not a removed one) by prefix or trigram similarity, and an external identifier's value
/// exactly.
/// </summary>
internal static class PeopleSearch
{
    public static IQueryable<Person> Matching(RegistryDbContext context, IQueryable<Person> people, string search)
    {
        // One part as typed ("ssek") for prefixes; the sorted tokens ("john ssekandi" for "Ssekandi John") to compare
        // with name keys. Text without a letter or a digit has no key and can only be an identifier's value.
        var prefix = NameNormaliser.Normalise(search);
        var key = NameNormaliser.NameKey(search);
        var identifiers = context.Set<ExternalIdentifier>()
            .Where(i => i.EntityType == ExternalIdentifierEntityType.Person && i.Value == search);
        if (prefix.Length == 0)
        {
            return people.Where(p => identifiers.Any(i => i.EntityId == p.Id));
        }

        // Keys hold letters, digits and spaces only, so neither pattern has a wildcard of its own.
        var prefixPattern = prefix + "%";
        var keyPattern = key + "%";
        return people.Where(p =>
            EF.Functions.Like(p.LastNameKey, prefixPattern)
            || EF.Functions.Like(p.FirstNameKey, prefixPattern)
            || EF.Functions.Like(p.NameKey, keyPattern)
            || EF.Functions.TrigramsSimilarity(p.NameKey, key) >= ListPeopleHandler.SearchSimilarity
            || p.Aliases.Any(a => a.RemovedAt == null
                && (EF.Functions.Like(a.NameKey, prefixPattern)
                    || EF.Functions.TrigramsSimilarity(a.NameKey, key) >= ListPeopleHandler.SearchSimilarity))
            || identifiers.Any(i => i.EntityId == p.Id));
    }
}
