using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.Modules.Registry.Features.People;

namespace SportsPlatform.Modules.Registry.Seed.Demo;

/// <summary>How Registry's DEMO seeders (S07 D22) stop a run when a command refuses.</summary>
internal static class DemoRegistryData
{
    /// <summary>Stops the run when a command refused: its code, fields and, for a duplicate warning, the candidates.</summary>
    public static void ThrowIfRefused(ProblemHttpResult? refusal, string step)
    {
        if (refusal is not null)
        {
            // Registry data only (names of venues, organisations and teams), no personal data.
            var extensions = refusal.ProblemDetails.Extensions.Where(e => e.Key != "correlationId").ToDictionary();
            throw new InvalidOperationException($"Seeding {step} failed: {JsonSerializer.Serialize(extensions)}");
        }
    }

    /// <summary><see cref="ThrowIfRefused(ProblemHttpResult?, string)"/> for the handlers that answer a field refusal.</summary>
    public static void ThrowIfRefused(FieldRefusal? refusal, string step)
    {
        if (refusal is not null)
        {
            throw new InvalidOperationException($"Seeding {step} failed: {refusal.Error.Code} {refusal.Field}");
        }
    }
}
