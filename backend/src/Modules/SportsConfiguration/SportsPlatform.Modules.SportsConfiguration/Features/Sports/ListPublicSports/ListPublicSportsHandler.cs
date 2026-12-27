using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.Modules.SportsConfiguration.Features.Sports.ListPublicSports;

/// <summary>Every published variant's code and name at its latest version, by name, then code.</summary>
public sealed class ListPublicSportsHandler(ISportDefinitions definitions)
{
    public async Task<ListPublicSportsResponse> HandleAsync(CancellationToken cancellationToken)
    {
        var variants = await definitions.ListAsync(cancellationToken);
        return new ListPublicSportsResponse([.. variants.Select(variant => new PublicSportResponse(variant.Variant, variant.Name))]);
    }
}

public sealed record ListPublicSportsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PublicSportResponse> Items);

public sealed record PublicSportResponse(
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] string Name);
