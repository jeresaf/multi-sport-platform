using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.Registry.Features.Teams;

namespace SportsPlatform.UnitTests.Registry;

/// <summary>
/// A team's name with its category (S07 D7, S08-T5d3), as the web's <c>packages/ui/src/lib/team-category.ts</c> words it: age group,
/// gender ("Boys"/"Girls" from U6 to U17), then the level unless it is the first team.
/// </summary>
public sealed class TeamCategoryWordsTests
{
    [Theory]
    [InlineData(GenderCategory.Men, AgeGroup.Senior, TeamLevel.First, "Kisaasi Kestrels FC Senior Men")]
    [InlineData(GenderCategory.Women, AgeGroup.Senior, TeamLevel.Reserve, "Kisaasi Kestrels FC Senior Women · Reserve")]
    [InlineData(GenderCategory.Men, AgeGroup.U17, TeamLevel.First, "Kisaasi Kestrels FC Under-17 Boys")]
    [InlineData(GenderCategory.Women, AgeGroup.U6, TeamLevel.Academy, "Kisaasi Kestrels FC Under-6 Girls · Academy")]
    [InlineData(GenderCategory.Men, AgeGroup.U18, TeamLevel.Development, "Kisaasi Kestrels FC Under-18 Men · Development")]
    [InlineData(GenderCategory.Mixed, AgeGroup.U12, TeamLevel.First, "Kisaasi Kestrels FC Under-12 Mixed")]
    [InlineData(GenderCategory.Women, AgeGroup.Veterans, TeamLevel.First, "Kisaasi Kestrels FC Veterans Women")]
    public void A_teams_name_reads_with_its_category(GenderCategory gender, AgeGroup ageGroup, TeamLevel level, string expected) =>
        TeamCategoryWords.NameWithCategory("Kisaasi Kestrels FC", gender, ageGroup, level).ShouldBe(expected);
}
