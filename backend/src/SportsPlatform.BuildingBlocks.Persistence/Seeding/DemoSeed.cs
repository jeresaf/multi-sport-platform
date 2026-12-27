using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Api;

namespace SportsPlatform.BuildingBlocks.Persistence.Seeding;

/// <summary>
/// What the modules' DEMO seeders share: their embedded data files, the checksum, validating a request as its endpoint
/// does, and the message that stops a run when a command refuses.
/// </summary>
public static class DemoSeed
{
    private static readonly JsonSerializerOptions _options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false) },
    };

    /// <summary><c>Seed/Demo/Data/&lt;file&gt;</c> of <typeparamref name="TSeeder"/>'s module, embedded as its csproj names it.</summary>
    public static byte[] Read<TSeeder>(string file)
    {
        var assembly = typeof(TSeeder).Assembly;
        using var stream = assembly.GetManifestResourceStream($"{assembly.GetName().Name}.Seed.Demo.Data.{file}")
            ?? throw new InvalidOperationException($"Demo data file {file} is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>
    /// The data as <typeparamref name="T"/>: an unknown or missing member fails, so a malformed file fails every run when
    /// it is read as the seeder is built.
    /// </summary>
    public static T Parse<T>(byte[] data, string file) =>
        JsonSerializer.Deserialize<T>(data, _options) ?? throw new InvalidOperationException($"Demo data file {file} is empty.");

    /// <summary>The seeder's checksum: its version and the data's hash, so a change to either runs it again.</summary>
    public static string Checksum(int version, byte[] data) => $"v{version}:{Convert.ToHexStringLower(SHA256.HashData(data))}";

    /// <summary>
    /// Validates the request as the endpoint would (handlers expect a validated request). The message has property names
    /// and codes only: a message may repeat a value, e.g. a guardian's contact (PRIVATE).
    /// </summary>
    public static async Task ValidateAsync<T>(IServiceProvider services, T request, string what, CancellationToken cancellationToken)
    {
        var validation = await services.GetRequiredService<IValidator<T>>().ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            var errors = string.Join(", ", validation.Errors.Select(e => $"{e.PropertyName} {e.ErrorCode}"));
            throw new InvalidOperationException($"Demo data of {what} is invalid for {typeof(T).Name}: {errors}");
        }
    }

    /// <summary>
    /// Stops the run when a command refused, with the refusal's code and field errors (not its other members, such as
    /// <c>current</c> or <c>heldBy</c>: they may name people).
    /// </summary>
    public static void ThrowIfRefused(ProblemHttpResult? refusal, string what)
    {
        if (refusal is not null)
        {
            var extensions = refusal.ProblemDetails.Extensions;
            var code = extensions.TryGetValue(ProblemFields.Code, out var value) ? value : refusal.StatusCode;
            var errors = extensions.TryGetValue(ProblemFields.Errors, out var fields) ? $" {JsonSerializer.Serialize(fields)}" : string.Empty;
            throw new InvalidOperationException($"Seeding {what} failed: {code}{errors}.");
        }
    }
}
