using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.Venues;
using SportsPlatform.Modules.Registry.Features.People.ListPeople;
using SportsPlatform.Modules.Registry.Infrastructure;

namespace SportsPlatform.Modules.Registry.Features.Venues;

/// <summary>
/// How the venue directory's <c>q</c> matches a venue (S07 D19), shared by the directory and
/// <see cref="VenueDirectory.SearchAsync"/> (S10 D3) so the two never drift apart: the name or a current alias by prefix
/// (of the name or of one of its words) or trigram similarity, and an external identifier's value exactly, ended ones
/// included.
/// </summary>
internal static class VenueSearch
{
    public static IQueryable<Venue> Matching(RegistryDbContext context, IQueryable<Venue> venues, string search)
    {
        // The normalised text as typed ("kiwatule mea") for prefixes; its sorted tokens to compare with name keys. Text
        // without a letter or a digit has no key and can only be an identifier's value.
        var prefix = Venue.SortKeyOf(search);
        var key = Venue.NameKeyOf(search);
        var identifiers = context.Set<ExternalIdentifier>()
            .Where(i => i.EntityType == ExternalIdentifierEntityType.Venue && i.Value == search);
        if (prefix.Length == 0)
        {
            return venues.Where(v => identifiers.Any(i => i.EntityId == v.Id));
        }

        // Keys hold letters, digits and spaces only, so no pattern has a wildcard of its own. An alias has a name key
        // only (sorted tokens): a prefix of the key or of one of its words finds it.
        var prefixPattern = prefix + "%";
        var wordPattern = "% " + prefix + "%";
        var keyPattern = key + "%";
        return venues.Where(v =>
            EF.Functions.Like(v.SortKey, prefixPattern)
            || EF.Functions.Like(v.SortKey, wordPattern)
            || EF.Functions.Like(v.NameKey, keyPattern)
            || EF.Functions.TrigramsSimilarity(v.NameKey, key) >= ListPeopleHandler.SearchSimilarity
            || v.Aliases.Any(a => a.RemovedAt == null
                && (EF.Functions.Like(a.NameKey, keyPattern)
                    || EF.Functions.Like(a.NameKey, prefixPattern)
                    || EF.Functions.Like(a.NameKey, wordPattern)
                    || EF.Functions.TrigramsSimilarity(a.NameKey, key) >= ListPeopleHandler.SearchSimilarity))
            || identifiers.Any(i => i.EntityId == v.Id));
    }
}
