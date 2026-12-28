using SportsPlatform.Modules.Registry.Contracts.Venues;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>What can be wrong with a fixture's schedule (S10 D10), in the order a fixture lists them.</summary>
public enum FixtureConflictCode
{
    EntrantOverlap,
    VenueOverlap,
    VenueUnavailable,
    VenueVariantUnlisted,
    OutsideEdition,
    BeforeFeeder,
}

/// <summary>A conflict of a fixture, with the other contest where there is one.</summary>
public sealed record FixtureConflict(FixtureConflictCode Code, ConflictHandling Severity, Guid? OtherContestId = null);

/// <summary>
/// A contest as conflicts see it: its times (all null without a date), venue and teams, and the pairings whose winner or
/// loser it waits for.
/// </summary>
public sealed record FixtureToCheck(
    Guid ContestId,
    bool IsPublished,
    Guid DrawId,
    string? PairingCode,
    DateTimeOffset? StartsAt,
    DateTimeOffset? PlannedEndAt,
    DateOnly? LocalDate,
    Guid? VenueId,
    IReadOnlyCollection<Guid> TeamIds,
    IReadOnlyCollection<string> FeederCodes);

/// <summary>Finds fixtures' conflicts (S10 D10). Pure: the caller chooses which contests are compared.</summary>
public static class FixtureConflicts
{
    /// <summary>
    /// The conflicts of each of <paramref name="fixtures"/> that has any. All belong to one edition of
    /// <paramref name="variant"/> between <paramref name="editionStart"/> and <paramref name="editionEnd"/>.
    /// <paramref name="others"/> are the contests to compare them with, and may include them; the caller leaves out
    /// postponed, cancelled and abandoned ones. A venue missing from <paramref name="venues"/> isn't judged.
    /// </summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<FixtureConflict>> Find(
        IReadOnlyCollection<FixtureToCheck> fixtures,
        IReadOnlyCollection<FixtureToCheck> others,
        FixtureRules rules,
        string variant,
        DateOnly editionStart,
        DateOnly editionEnd,
        IReadOnlyDictionary<Guid, VenueSummary> venues)
    {
        ArgumentNullException.ThrowIfNull(fixtures);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(venues);
        var dated = others.Where(o => o.StartsAt is not null).OrderBy(o => o.StartsAt).ThenBy(o => o.ContestId).ToList();
        var byTeam = dated.SelectMany(o => o.TeamIds, (Other, TeamId) => (Other, TeamId)).ToLookup(x => x.TeamId, x => x.Other);
        var byVenue = dated.Where(o => o.VenueId is not null).ToLookup(o => o.VenueId!.Value);
        var byPairing = dated.Where(o => o.PairingCode is not null).ToLookup(o => (o.DrawId, o.PairingCode!));

        // Its slot's side reads better on a draft; a published one is checked again only when it is rescheduled, so the one that fills it is flagged.
        var waiting = dated.Where(o => o.IsPublished).SelectMany(o => o.FeederCodes, (Other, Code) => (Other, Code))
            .ToLookup(x => (x.Other.DrawId, x.Code), x => x.Other);

        var found = new Dictionary<Guid, IReadOnlyList<FixtureConflict>>();
        foreach (var fixture in fixtures)
        {
            var conflicts = Of(fixture).ToList();
            if (conflicts.Count > 0)
            {
                found[fixture.ContestId] = conflicts;
            }
        }

        return found;

        IEnumerable<FixtureConflict> Of(FixtureToCheck fixture)
        {
            // Two teams met by the same contest make one conflict.
            foreach (var other in fixture.TeamIds.SelectMany(team => byTeam[team]).DistinctBy(o => o.ContestId)
                .Where(o => TooClose(fixture, o, rules.EntrantGapMinutes)))
            {
                yield return new(FixtureConflictCode.EntrantOverlap, rules.EntrantConflict, other.ContestId);
            }

            if (fixture.VenueId is { } venueId)
            {
                foreach (var other in byVenue[venueId].Where(o => TooClose(fixture, o, rules.VenueBufferMinutes)))
                {
                    yield return new(FixtureConflictCode.VenueOverlap, rules.VenueConflict, other.ContestId);
                }

                if (venues.GetValueOrDefault(venueId) is { } venue)
                {
                    if (venue.Status != VenueStatus.Active)
                    {
                        yield return new(FixtureConflictCode.VenueUnavailable, ConflictHandling.Warn);
                    }

                    if (!venue.SupportedVariants.Contains(variant, StringComparer.Ordinal))
                    {
                        yield return new(FixtureConflictCode.VenueVariantUnlisted, ConflictHandling.Warn);
                    }
                }
            }

            if (fixture.LocalDate is { } day && (day < editionStart || day > editionEnd))
            {
                yield return new(FixtureConflictCode.OutsideEdition, ConflictHandling.Warn);
            }

            foreach (var feeder in fixture.FeederCodes.Distinct(StringComparer.Ordinal)
                .SelectMany(code => byPairing[(fixture.DrawId, code)])
                .Where(feeder => fixture.StartsAt < feeder.PlannedEndAt))
            {
                yield return new(FixtureConflictCode.BeforeFeeder, ConflictHandling.Warn, feeder.ContestId);
            }

            foreach (var fed in fixture.PairingCode is null
                ? []
                : waiting[(fixture.DrawId, fixture.PairingCode)].Distinct().Where(fed => fed.StartsAt < fixture.PlannedEndAt))
            {
                yield return new(FixtureConflictCode.BeforeFeeder, ConflictHandling.Warn, fed.ContestId);
            }
        }
    }

    /// <summary>Whether two contests overlap or are less than <paramref name="gapMinutes"/> apart; exactly the gap is enough.</summary>
    private static bool TooClose(FixtureToCheck fixture, FixtureToCheck other, int gapMinutes)
    {
        var gap = TimeSpan.FromMinutes(gapMinutes);
        return fixture.ContestId != other.ContestId
            && fixture.StartsAt - other.PlannedEndAt < gap
            && other.StartsAt - fixture.PlannedEndAt < gap;
    }
}
