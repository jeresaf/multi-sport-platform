using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.Registry.Features.People.ListPeople;
using SportsPlatform.Modules.Registry.Infrastructure;

namespace SportsPlatform.Modules.Registry.Features.Teams;

/// <summary>
/// How the Teams directory's <c>q</c> matches a team (S07 D19, S07-T3c, S07-T3d), shared by the directory and
/// <see cref="TeamDirectory.SearchAsync"/> (S09 D16) so the two never drift apart: the name by prefix (of the name or of one
/// of its words), name-key prefix or trigram similarity, the short name by name-key prefix, a current alias (former names
/// included) and an external identifier's value exactly, ended ones included.
/// </summary>
internal static class TeamSearch
{
    public static IQueryable<Team> Matching(RegistryDbContext context, IQueryable<Team> teams, string search)
    {
        // The normalised text as typed ("ntinda swi") for prefixes; its sorted tokens to compare with name keys. Text
        // without a letter or a digit has no key and can only be an identifier's value.
        var prefix = Team.SortKeyOf(search);
        var key = Team.NameKeyOf(search);
        var identifiers = context.Set<ExternalIdentifier>()
            .Where(i => i.EntityType == ExternalIdentifierEntityType.Team && i.Value == search);
        if (prefix.Length == 0)
        {
            return teams.Where(t => identifiers.Any(i => i.EntityId == t.Id));
        }

        // Keys hold letters, digits and spaces only, so no pattern has a wildcard of its own. An alias has a name key
        // only (sorted tokens): a prefix of the key or of one of its words finds it. Nicknames, spellings and identifiers
        // are INTERNAL (D16): matching them is for this admin directory only; a public list must not reuse this to
        // probe them.
        var prefixPattern = prefix + "%";
        var wordPattern = "% " + prefix + "%";
        var keyPattern = key + "%";
        return teams.Where(t =>
            EF.Functions.Like(t.SortKey, prefixPattern)
            || EF.Functions.Like(t.SortKey, wordPattern)
            || EF.Functions.Like(t.NameKey, keyPattern)
            || EF.Functions.TrigramsSimilarity(t.NameKey, key) >= ListPeopleHandler.SearchSimilarity
            || (t.ShortNameKey != null && EF.Functions.Like(t.ShortNameKey, keyPattern))
            || t.Aliases.Any(a => a.RemovedAt == null
                && (EF.Functions.Like(a.NameKey, keyPattern)
                    || EF.Functions.Like(a.NameKey, prefixPattern)
                    || EF.Functions.Like(a.NameKey, wordPattern)
                    || EF.Functions.TrigramsSimilarity(a.NameKey, key) >= ListPeopleHandler.SearchSimilarity))
            || identifiers.Any(i => i.EntityId == t.Id));
    }
}
