using System.Text.Json;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Editions.CreateSingleContestEdition;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.UnitTests.Competitions;

/// <summary>The single-contest edition (S10 D20): the label it gets when none is sent, and a template that doesn't allow it.</summary>
public sealed class SingleContestTests
{
    private static readonly DateOnly _day = new(2027, 2, 6);

    [Theory]
    [InlineData("Ntinda Swifts", "Kisaasi Kestrels", "Ntinda Swifts – Kisaasi Kestrels 2027-02-06")]
    [InlineData("Swifts", "Kansanga Harriers Football Club Reserves", "Swifts – Kansanga Harriers Football Clu 2027-02-06")]
    [InlineData("Kansanga Harriers Football Club Reserves", "Swifts", "Kansanga Harriers Football Clu – Swifts 2027-02-06")]
    [InlineData("Kansanga Harriers Football Club", "Kireka Kingfishers Football Club", "Kansanga Harriers – Kireka Kingfishers 2027-02-06")]
    public void The_label_cuts_the_names_to_fit_and_never_the_day(string home, string away, string label)
    {
        SingleContestLabel.Of(home, away, _day).ShouldBe(label);
        label.Length.ShouldBeLessThanOrEqualTo(EditionDetails.LabelMaxLength);
    }

    [Fact]
    public void A_character_stored_as_two_is_never_cut_in_half()
    {
        var label = SingleContestLabel.Of(string.Concat(Enumerable.Repeat("⚽🏉", 20)), "Swifts", _day);

        label.EnumerateRunes().ShouldNotContain(System.Text.Rune.ReplacementChar);
        label.ShouldEndWith(" – Swifts 2027-02-06");
        label.Length.ShouldBeLessThanOrEqualTo(EditionDetails.LabelMaxLength);
    }

    // Every seeded template allows a single contest, so the refusal is tested on the resolver's answer.
    [Fact]
    public async Task A_template_without_the_format_is_refused_on_the_one_field_sent()
    {
        var refused = RulesetResolution.Failure(
            [new RulesetProblem("format.code", new Error("RULESET_INCOMPATIBLE_FORMAT", "Not allowed.", ErrorKind.Unprocessable), "the template doesn't allow it")]);
        var resolver = new EditionRulesResolver(new OneTemplate(), new Answering(refused));

        var (rules, refusal) = await resolver.ResolveAsync(
            "FOOTBALL_ASSOCIATION",
            new EditionRulesBody(new EditionTemplateBody("FOOTBALL_CUP"), new EditionFormatBody("SINGLE_CONTEST")),
            TestContext.Current.CancellationToken,
            CreateSingleContestEditionHandler.TemplateField);

        rules.ShouldBeNull();
        var problem = JsonSerializer.SerializeToElement(refusal.ShouldNotBeNull().ProblemDetails, JsonSerializerOptions.Web);
        problem.GetProperty("code").GetString().ShouldBe("RULESET_INCOMPATIBLE_FORMAT");
        problem.GetProperty("detail").GetString().ShouldBe("the template doesn't allow it.");
        problem.GetProperty("errors").EnumerateArray().ShouldHaveSingleItem().GetProperty("field").GetString().ShouldBe("template.code");
    }

    private sealed class Answering(RulesetResolution answer) : IRulesetJsonResolver
    {
        public Task<RulesetResolution> ResolveAsync(RulesetJsonRequest request, CancellationToken cancellationToken) => Task.FromResult(answer);
    }

    private sealed class OneTemplate : IRulesetTemplates
    {
        public IReadOnlyList<TiebreakerDefinition> Tiebreakers => [];

        public Task<IReadOnlyList<RulesetTemplate>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<RulesetTemplate?> GetAsync(string code, int? version, CancellationToken cancellationToken) =>
            Task.FromResult<RulesetTemplate?>(new RulesetTemplate(
                1, code, 2, "Cup", new RulesetSportReference("FOOTBALL_ASSOCIATION", 1), ["KNOCKOUT"],
                new Dictionary<string, ParameterDefinition>(), null!));
    }
}
