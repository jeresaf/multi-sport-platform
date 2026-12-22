using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Domain.Editions;
using SportsPlatform.Modules.Competitions.Domain.Registrations;
using SportsPlatform.Modules.Competitions.Features.Editions;
using SportsPlatform.Modules.Competitions.Features.Registrations;
using SportsPlatform.Modules.Competitions.Features.Rosters.Lifecycle;
using SportsPlatform.Modules.Competitions.Infrastructure;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Parameters;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Features.Draws;

/// <summary>
/// <c>stage.draw.run</c>'s body (S09 D13): the entrants' order as registration IDs, required when the format seeds
/// (<c>SEEDED</c>) or places (<c>MANUAL</c>; a knockout's bracket lines, a null for each bye), refused when it draws at
/// random, optional for a format without a <c>seeding</c> parameter (registration order when left out).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RunDrawRequest(IReadOnlyList<Guid?>? Order = null);

/// <summary>
/// <c>stage.draw.override</c>'s body: the manual order (required) and why (<c>reason</c>, audit
/// <c>REQUIRED_WITH_REASON</c>: kept permanently, so no personal data).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OverrideDrawRequest(IReadOnlyList<Guid?>? Order, string? Reason);

/// <summary>At most <see cref="DrawOrderRules.MaxOrderLength"/> places in the order.</summary>
public sealed class RunDrawRequestValidator : AbstractValidator<RunDrawRequest>
{
    public RunDrawRequestValidator() => RuleFor(request => request.Order).OrderShape();
}

/// <summary>A reason of 1–500 characters after trimming, and an order of at most <see cref="DrawOrderRules.MaxOrderLength"/> places.</summary>
public sealed class OverrideDrawRequestValidator : AbstractValidator<OverrideDrawRequest>
{
    public OverrideDrawRequestValidator()
    {
        RuleFor(request => request.Reason).ReasonText("reason");
        RuleFor(request => request.Order).OrderShape();
    }
}

internal static class DrawOrderRules
{
    /// <summary>The longest order taken: the largest bracket a format may have (formats.md: the schema caps participants at 1024).</summary>
    public const int MaxOrderLength = 1024;

    public static void OrderShape<T>(this IRuleBuilderInitial<T, IReadOnlyList<Guid?>?> rule) =>
        rule.Must(order => order is null || order.Count <= MaxOrderLength)
            .WithMessage($"'order' must have at most {MaxOrderLength} places.")
            .WithErrorCode(CommonErrors.InvalidRequest.Code);
}

/// <summary>
/// <c>stage.draw.run</c> and <c>stage.draw.override</c> (S09 D13): under <c>competition.structure:&lt;tenantId&gt;</c>
/// (D22), the edition's approved entrants and the format of its current rules (the draft's while <c>DRAFT</c>) go to the
/// generator, the draw is stored with what it was given and what it answered, and it becomes the edition's structure
/// (<c>DRAFT</c>), replacing the current one. <c>RANDOM</c> takes the entrants in registration order with a seed the server
/// draws; <c>SEEDED</c> and <c>MANUAL</c> take the order given; an override gives the generator <c>MANUAL</c> seeding with
/// the order given by hand. Takes no version: the lock serialises draws, and a draw changes no row anyone sent.
/// </summary>
public sealed class RunDrawHandler(
    CompetitionsDbContext context,
    IRulesSnapshots snapshots,
    IFormatDefinitions formats,
    IFormatGenerators generators,
    ITenantContext tenantContext,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>The field a participant-count refusal names: the edition's entrants, which the request doesn't send.</summary>
    public const string EntrantsField = "entrants";

    public const string OrderField = "order";

    public async Task<ProblemHttpResult?> DrawAsync(
        Guid competitionId, Guid editionId, DrawKind kind, IReadOnlyList<Guid?>? order, string? reason, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new InvalidOperationException("A draw runs under the request's tenant.");
        var trimmed = reason?.Trim();

        // Described before anything can refuse, so a refused draw is audited.
        audit.Describe(EditionsEndpoints.EntityType, editionId, trimmed);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await LockStructureAsync(context, tenantId, cancellationToken);
        var (variant, competitionRefusal) = await RegistrationChanges.LockCompetitionAsync(context, competitionId, cancellationToken);
        if (variant is null)
        {
            return competitionRefusal;
        }

        // Locked for update: the draw changes the edition, and a registration change (which share-locks it) waits for it.
        var edition = await context.Set<Edition>()
            .FromSql($"SELECT *, xmin FROM competition.editions WHERE id = {editionId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (edition is null || edition.CompetitionId != competitionId)
        {
            return CompetitionsErrors.EditionNotFound.ToProblem();
        }

        if (edition.Status == EditionStatus.Cancelled)
        {
            return CompetitionsErrors.EditionStatusInvalid.ToProblem();
        }

        if (edition.StructureStatus == StructureStatus.Published)
        {
            return CompetitionsErrors.StageStructureStatusInvalid.ToProblem(
                "The structure is published: reopen it before drawing again.");
        }

        var entrants = await context.Set<Registration>()
            .FromSql($"SELECT *, xmin FROM competition.registrations WHERE edition_id = {editionId} AND status = 'APPROVED' FOR SHARE")
            .AsNoTracking()
            .OrderBy(r => EF.Property<DateTimeOffset>(r, AuditColumns.CreatedAt)).ThenBy(r => r.Id)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

        var rules = snapshots.Read(edition.RulesCanonicalJson);
        var format = await formats.GetAsync(rules.Format.Code, rules.Format.Version, cancellationToken)
            ?? throw new InvalidOperationException("An edition's format was resolved when its rules were, so it exists.");
        var planned = Plan(kind, rules.Format.Parameters, entrants, order);
        if (planned.Refusal is { } refusal)
        {
            return refusal.ToProblem();
        }

        var generated = generators.Generate(format, planned.Input!);
        if (generated.IsFailure)
        {
            return new FieldRefusal(generated.Error, FieldOf(generated.Error), generated.Error.Message).ToProblem();
        }

        var now = timeProvider.GetUtcNow();
        var draw = Draw.Record(
            editionId,
            kind,
            new DrawRules(rules.Template.Code, rules.Template.Version, rules.Format.Parameters),
            generated.Value,
            trimmed,
            actor.ActorId,
            now);
        var used = edition.UseDraw(draw, actor, now);
        if (used.IsFailure)
        {
            return used.Error.ToProblem();
        }

        context.Add(draw);
        audit.Describe(metadata: new
        {
            drawId = draw.Id,
            kind = draw.Kind,
            seeding = draw.Seeding,
            seed = draw.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture),
            outputHash = draw.OutputHash,
        });
        var saved = await context.SaveChangesResultAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error.ToProblem();
        }

        // The audit counts as recorded once saved: a client hanging up now must not roll the change back unaudited.
        await transaction.CommitAsync(CancellationToken.None);
        return null;
    }

    /// <summary>Holds <c>competition.structure:&lt;tenantId&gt;</c> until the transaction ends (D22): draw, publish, reopen.</summary>
    public static async Task LockStructureAsync(CompetitionsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"competition.structure:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }

    /// <summary>
    /// The generator's input for a draw of <paramref name="kind"/> (pure: the handler's rules, tested on their own), or the
    /// refusal. <paramref name="entrants"/> are the approved registrations in registration order.
    /// </summary>
    public static (FormatGenerationInput? Input, FieldRefusal? Refusal) Plan(
        DrawKind kind, IReadOnlyDictionary<string, ParameterValue> parameters, IReadOnlyList<Guid> entrants, IReadOnlyList<Guid?>? order)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(entrants);
        var seeding = parameters.TryGetValue(FormatParameters.Seeding, out var value) ? value.Choice : null;
        var given = new Dictionary<string, ParameterValue>(parameters, StringComparer.Ordinal);
        bool orderRequired;
        if (kind == DrawKind.Override)
        {
            if (seeding is null or Seedings.Manual)
            {
                return (null, new(CompetitionsErrors.StageDrawOverrideNotAllowed));
            }

            given[FormatParameters.Seeding] = ParameterValue.Of(Seedings.Manual);
            orderRequired = true;
        }
        else if (seeding == Seedings.Random)
        {
            if (order is not null)
            {
                return (null, new(CompetitionsErrors.StageDrawOrderInvalid, OrderField, "The format draws the order at random: send no order."));
            }

            return (new([.. entrants.Select(id => id.ToString())], given, NewSeed()), null);
        }
        else
        {
            orderRequired = seeding is not null;
        }

        if (order is null)
        {
            return orderRequired
                ? (null, new(CompetitionsErrors.StageDrawOrderInvalid, OrderField, "The draw needs the entrants' order."))
                : (new([.. entrants.Select(id => id.ToString())], given, 0), null);
        }

        var known = entrants.ToHashSet();
        var strangers = order.OfType<Guid>().Where(id => !known.Contains(id)).ToList();
        if (strangers.Count > 0)
        {
            var stranger = strangers[0];
            return (null, new(CompetitionsErrors.StageDrawOrderInvalid, OrderField,
                $"Registration {stranger} isn't one of the edition's entrants."));
        }

        var placed = order.OfType<Guid>().ToHashSet();
        if (placed.Count != order.Count(id => id is not null))
        {
            return (null, new(CompetitionsErrors.StageDrawOrderInvalid, OrderField, "An entrant is placed more than once."));
        }

        var missing = entrants.Count(id => !placed.Contains(id));
        if (missing > 0)
        {
            return (null, new(CompetitionsErrors.StageDrawOrderInvalid, OrderField,
                missing == 1 ? "1 entrant isn't placed." : $"{missing} entrants aren't placed."));
        }

        return (new([.. order.Select(id => id?.ToString())], given, 0), null);
    }

    /// <summary>A seed for a random draw: 64 bits from the operating system's generator, stored and shown.</summary>
    private static ulong NewSeed()
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        RandomNumberGenerator.Fill(bytes);
        return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
    }

    // Sports Configuration's codes, which Competitions can't reference: the count is the edition's entrants', the entrants'
    // shape the order's, and a parameter the rules'.
    private static string FieldOf(Error error) => error.Code switch
    {
        "FORMAT_PARTICIPANT_COUNT_INVALID" => EntrantsField,
        "FORMAT_ENTRANTS_INVALID" => OrderField,
        _ => "rules.format.parameters",
    };
}
