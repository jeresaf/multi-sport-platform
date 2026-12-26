using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Editions;

/// <summary>
/// Resolves an edition's rules (S09 D5) through Sports Configuration's <see cref="IRulesetJsonResolver"/>, the preview's
/// own path, so one request gives the preview's snapshot and hash. The template must exist
/// (<c>EDITION_TEMPLATE_NOT_FOUND</c> on <c>rules.template.code</c>, or on <c>rules.template.version</c> when only that
/// version is missing) and be for the competition's variant (<c>EDITION_TEMPLATE_VARIANT_MISMATCH</c>); every resolver
/// problem is answered on its field under <c>rules.</c> (<c>rules.overrides.lineup.bench_max</c>). The versions the
/// resolver used are pinned. An amendment (D7) is resolved against the edition's pinned template and format with its
/// stored parameters; its problems are answered under <c>overrides.</c>, its body's field. A caller that sends only the
/// template (S10 D20) has every problem answered on that one field.
/// </summary>
public sealed class EditionRulesResolver(IRulesetTemplates templates, IRulesetJsonResolver resolver)
{
    private const string _prefix = "rules.";

    public async Task<(EditionRules? Rules, ProblemHttpResult? Refusal)> ResolveAsync(
        string variant, EditionRulesBody body, CancellationToken cancellationToken, string? onlyField = null)
    {
        ArgumentNullException.ThrowIfNull(body);
        var requested = body.Template ?? throw new InvalidOperationException("Validate the body first.");
        var format = body.Format ?? throw new InvalidOperationException("Validate the body first.");
        var code = requested.Code!;

        var template = await templates.GetAsync(code, requested.Version, cancellationToken);
        if (template is null)
        {
            var onlyTheVersion = requested.Version is not null && await templates.GetAsync(code, null, cancellationToken) is not null;
            return (null, new FieldRefusal(
                CompetitionsErrors.EditionTemplateNotFound,
                onlyField ?? (onlyTheVersion ? "rules.template.version" : "rules.template.code")).ToProblem());
        }

        if (!string.Equals(template.Sport.Variant, variant, StringComparison.Ordinal))
        {
            return (null, new FieldRefusal(CompetitionsErrors.EditionTemplateVariantMismatch, onlyField ?? "rules.template.code").ToProblem());
        }

        var resolution = await resolver.ResolveAsync(
            new RulesetJsonRequest(template.Code, template.Version, format.Code!, format.Version, format.Parameters, body.Overrides),
            cancellationToken);
        if (resolution.Snapshot is not { } snapshot)
        {
            return (null, onlyField is null
                ? ToProblem(resolution.Problems, _prefix)
                : new FieldRefusal(resolution.Problems[0].Error, onlyField, resolution.Problems[0].Message + ".").ToProblem());
        }

        return (new EditionRules(
            snapshot.Template.Code,
            snapshot.Template.Version,
            snapshot.Format.Code,
            snapshot.Format.Version,
            JsonSerializer.Serialize(format.Parameters ?? new Dictionary<string, JsonElement>()),
            JsonSerializer.Serialize(body.Overrides ?? new Dictionary<string, JsonElement>()),
            snapshot.CanonicalJson,
            snapshot.Hash), null);
    }

    /// <summary>
    /// The edition's rules with <paramref name="overrides"/> in place of its current ones (S09 D7): the template, format
    /// and their versions as pinned, and the stored parameters, kept as stored text so only the overrides can differ.
    /// </summary>
    public async Task<(EditionRules? Rules, ProblemHttpResult? Refusal)> ResolveAmendmentAsync(
        Edition edition, IReadOnlyDictionary<string, JsonElement>? overrides, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var parameters = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(edition.RulesParametersJson)
            ?? throw new InvalidOperationException("An edition's stored parameters are a JSON object.");
        var resolution = await resolver.ResolveAsync(
            new RulesetJsonRequest(
                edition.RulesTemplateCode, edition.RulesTemplateVersion, edition.RulesFormatCode, edition.RulesFormatVersion,
                parameters, overrides),
            cancellationToken);
        if (resolution.Snapshot is not { } snapshot)
        {
            return (null, ToProblem(resolution.Problems, string.Empty));
        }

        return (edition.Rules with
        {
            OverridesJson = JsonSerializer.Serialize(overrides ?? new Dictionary<string, JsonElement>()),
            CanonicalJson = snapshot.CanonicalJson,
            Hash = snapshot.Hash,
        }, null);
    }

    // Ordered by field, one per field (RulesetResolution): the first one's code, every field in errors, as the preview.
    private static ProblemHttpResult ToProblem(IReadOnlyList<RulesetProblem> problems, string prefix)
    {
        var problem = problems[0].Error.ToProblem(string.Join(" ", problems.Select(p => $"{prefix}{p.Field}: {p.Message}.")));
        problem.ProblemDetails.Extensions[ProblemFields.Errors] = problems
            .Select(p => new FieldError(prefix + p.Field, p.Error.Code))
            .ToList();
        return problem;
    }
}
