using System.Text.Json;
using SportsPlatform.BuildingBlocks.Api;

namespace SportsPlatform.UnitTests.BuildingBlocks;

/// <summary>The characters no text sent to the API may have, found in any field of a request.</summary>
public sealed class RequestTextTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Kisaasi Kestrels FC")]
    [InlineData("Ssebaggala Ńdugwa – “Müller” 🏆 محمد")]
    [InlineData("First line\r\n\tsecond line")]
    public void Ordinary_text_is_allowed_and_kept(string text)
    {
        RequestText.IsAllowed(text).ShouldBeTrue();
        RequestText.Strip(text).ShouldBe(text);
    }

    [Theory]
    [InlineData("Metro\0Cup")]
    [InlineData("Metro\u000BCup")]
    [InlineData("Metro\u007FCup")]
    [InlineData("Metro\u0085Cup")]
    [InlineData("Metro\uFFFECup")]
    [InlineData("Metro\uFFFFCup")]
    [InlineData("Metro\uFDD0Cup")]
    [InlineData("Metro\U0001FFFECup")]
    public void Control_characters_and_noncharacters_are_refused(string text)
    {
        RequestText.IsAllowed(text).ShouldBeFalse();
        RequestText.Strip(text).ShouldBe("MetroCup");
    }

    [Fact]
    public void Half_of_a_surrogate_pair_is_refused()
    {
        // Built here: an attribute's text is stored as UTF-8, which has no half pairs.
        foreach (var half in new[] { '\uD83C', '\uDFC6' })
        {
            RequestText.IsAllowed($"Metro{half}Cup").ShouldBeFalse();
            RequestText.Strip($"Metro{half}Cup").ShouldBe("MetroCup");
            RequestText.IsAllowed($"Metro{half}").ShouldBeFalse();
        }
    }

    [Fact]
    public void The_fields_that_have_them_are_named_at_any_depth()
    {
        using var overrides = JsonDocument.Parse("""{"tiebreakers":["POINTS","GOALS\u0000"],"roster.min":11}""");
        var request = new CupRequest(
            "Metro\0Cup",
            "Kampala",
            [new("KMSA_REG_NO", "1"), new("KMSA_REG_NO", "2\0")],
            new Dictionary<string, JsonElement> { ["draw"] = overrides.RootElement.Clone() },
            ["fine", "\uFFFE"]);

        RequestText.RefusedFields(request).ShouldBe(
            ["Name", "Identifiers[1].Value", "Overrides.draw.tiebreakers[1]", "Tags[1]"]);
        RequestText.RefusedFields(request with { Name = "Metro Cup", Identifiers = null, Overrides = null, Tags = [] }).ShouldBeEmpty();
    }

    [Fact]
    public void A_name_that_has_them_is_answered_as_the_field_that_holds_it()
    {
        using var overrides = JsonDocument.Parse("""{"a\u0000":1}""");

        RequestText.RefusedFields(new CupRequest(
            "Metro Cup", null, null, new Dictionary<string, JsonElement> { ["draw"] = overrides.RootElement.Clone() }, null)).ShouldBe(["Overrides.draw"]);
    }

    private sealed record CupRequest(
        string? Name, string? City, IReadOnlyList<IdentifierRequest>? Identifiers, IReadOnlyDictionary<string, JsonElement>? Overrides, string[]? Tags);

    private sealed record IdentifierRequest(string? Authority, string? Value);
}
