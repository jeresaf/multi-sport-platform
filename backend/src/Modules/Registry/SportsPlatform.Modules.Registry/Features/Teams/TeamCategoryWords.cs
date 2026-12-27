using SportsPlatform.Modules.Registry.Domain.Teams;

namespace SportsPlatform.Modules.Registry.Features.Teams;

/// <summary>
/// A team's category as people read it (S07 D7, Q53), for names Registry gives other modules (S08-T5d3): the age group,
/// then the gender, then the level unless it is the first team — "Senior Men", "Under-17 Boys", "Senior Women ·
/// Reserve". <c>Men</c> and <c>Women</c> read "Boys" and "Girls" in the age groups U6 to U17. The same words as the admin
/// web's <c>packages/ui/src/lib/team-category.ts</c>: change both together. Codes only: no sport word.
/// </summary>
public static class TeamCategoryWords
{
    /// <summary>The team's name and its category: "Kisaasi Kestrels FC Senior Men".</summary>
    public static string NameWithCategory(string name, GenderCategory gender, AgeGroup ageGroup, TeamLevel level) =>
        $"{name} {Category(gender, ageGroup, level)}";

    public static string Category(GenderCategory gender, AgeGroup ageGroup, TeamLevel level)
    {
        var category = $"{AgeGroupWords(ageGroup)} {GenderWords(gender, ageGroup)}";
        return level == TeamLevel.First ? category : $"{category} · {LevelWords(level)}";
    }

    private static string AgeGroupWords(AgeGroup ageGroup) => ageGroup switch
    {
        AgeGroup.Senior => "Senior",
        AgeGroup.Veterans => "Veterans",
        _ => $"Under-{ageGroup.ToString()[1..]}",
    };

    private static bool IsYouth(AgeGroup ageGroup) => ageGroup is >= AgeGroup.U6 and <= AgeGroup.U17;

    private static string GenderWords(GenderCategory gender, AgeGroup ageGroup) => gender switch
    {
        GenderCategory.Men => IsYouth(ageGroup) ? "Boys" : "Men",
        GenderCategory.Women => IsYouth(ageGroup) ? "Girls" : "Women",
        GenderCategory.Mixed => "Mixed",
        _ => throw new ArgumentOutOfRangeException(nameof(gender), gender, "Unknown gender category."),
    };

    private static string LevelWords(TeamLevel level) => level switch
    {
        TeamLevel.First => "First team",
        TeamLevel.Reserve => "Reserve",
        TeamLevel.Development => "Development",
        TeamLevel.Academy => "Academy",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown team level."),
    };
}
