using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Domain.Draws;
using SportsPlatform.Modules.Competitions.Features.Competitions;

namespace SportsPlatform.Modules.Competitions.Features.Draws;

/// <summary>
/// The structure's routes on the competition's door (S09 D13, D15, D18): <c>GET …/editions/{editionId}/structure</c>,
/// <c>POST …/structure/draw</c>, <c>POST …/structure/draw/override</c> and <c>GET …/editions/{editionId}/draws</c>.
/// </summary>
internal static class DrawsEndpoints
{
    private const string _formatCodes =
        "The generator's refusals carry Sports Configuration's codes: 422 FORMAT_PARTICIPANT_COUNT_INVALID on `entrants` " +
        "(the edition's entrants are outside the format's participants), FORMAT_ENTRANTS_INVALID on `order` (a knockout's " +
        "manual bracket lines that don't fit its entrants) and FORMAT_PARAMETER_INVALID on `rules.format.parameters` (a " +
        "parameter that can't apply to these entrants, such as a third-place contest with fewer than 4).";

    private static readonly Error[] _drawErrors =
    [
        CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived,
        CompetitionsErrors.EditionNotFound, CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.StageStructureStatusInvalid,
        CompetitionsErrors.StageDrawOrderInvalid, CompetitionsErrors.EditionConcurrencyConflict,
    ];

    public static void Map(IEndpointRouteBuilder editions)
    {
        editions.MapGet("/{editionId:guid}/structure", async Task<Results<Ok<StructureResponse>, ProblemHttpResult>> (
                    Guid competitionId, Guid editionId, StructureReader reader, CancellationToken cancellationToken) =>
                await reader.GetAsync(competitionId, editionId, cancellationToken) is { } structure
                    ? TypedResults.Ok(structure)
                    : CompetitionsErrors.EditionNotFound.ToProblem())
            .WithName("GetEditionStructure")
            .WithSummary("Get an edition's structure")
            .WithDescription(
                "The edition's structure: `status` (NONE until a draw runs, DRAFT, PUBLISHED), the current `draw` (its inputs, " +
                "seed and `outputHash`) and its `stages`, each with its rounds in playing order and their pairings; a side is an " +
                "entrant (`entrant`: the registration and its team named as on the edition's start), the winner or loser of an " +
                "earlier pairing (`pairing`: its code) or a bye. While DRAFT, `stale` says whether the draw still matches the " +
                "edition and `staleReasons` why not: ENTRANTS_CHANGED (the approved entrants aren't the ones drawn) or " +
                "RULES_CHANGED (the rules' template, format or format parameters aren't the ones the draw read). An edition of " +
                "another competition is EDITION_NOT_FOUND.")
            .RequireAction(CompetitionsActions.StageRead)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .ProducesErrors(CompetitionsErrors.EditionNotFound);

        editions.MapGet("/{editionId:guid}/draws", async Task<Results<Ok<DrawListResponse>, ProblemHttpResult>> (
                    Guid competitionId, Guid editionId, StructureReader reader, CancellationToken cancellationToken) =>
                await reader.ListAsync(competitionId, editionId, cancellationToken) is { } draws
                    ? TypedResults.Ok(draws)
                    : CompetitionsErrors.EditionNotFound.ToProblem())
            .WithName("ListEditionDraws")
            .WithSummary("List an edition's draws")
            .WithDescription(
                "Every draw of the edition, newest first, each with what the generator was given (the entrants as registration " +
                "IDs in order, a null for a bye; every parameter; the seed as a string; the format at its version), its " +
                "`outputHash` (re-running the same inputs gives it again), an override's reason, who drew it and when, and " +
                "`current` for the structure's draw. An edition of another competition is EDITION_NOT_FOUND.")
            .RequireAction(CompetitionsActions.StageRead)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .ProducesErrors(CompetitionsErrors.EditionNotFound);

        editions.MapPost("/{editionId:guid}/structure/draw", (
                    Guid competitionId, Guid editionId, RunDrawRequest request, RunDrawHandler handler, StructureReader reader,
                    CancellationToken cancellationToken) =>
                AnswerAsync(reader, competitionId, editionId, () =>
                    handler.DrawAsync(competitionId, editionId, DrawKind.Run, request.Order, null, cancellationToken), cancellationToken))
            .WithName("RunEditionDraw")
            .WithSummary("Run the draw")
            .WithDescription(
                "Draws the edition's structure from its approved entrants and the format of its current rules (the draft's while " +
                "the edition is DRAFT), stores the draw with everything it was given, and makes it the structure (DRAFT), " +
                "replacing an unpublished one (every draw stays in GET …/draws). The format's `seeding` decides the order: " +
                "RANDOM takes the entrants in registration order (the order the registrations were created) with a seed the server draws (shown in `draw.seed`), and an " +
                "`order` is refused; SEEDED and MANUAL need `order` (body `{ \"order\": [registrationId, …] }`), each entrant " +
                "exactly once, and a knockout's MANUAL order is its bracket lines with a null for each bye; a format without " +
                "`seeding` takes `order` or registration order. A wrong order is 422 STAGE_DRAW_ORDER_INVALID on `order`. " +
                _formatCodes + " A published structure is 409 STAGE_STRUCTURE_STATUS_INVALID (reopen it first); the competition " +
                "must not be archived (COMPETITION_ARCHIVED) and the edition not cancelled (409 EDITION_STATUS_INVALID). No " +
                "If-Match. Answers the structure as GET …/structure does.")
            .RequireAction(CompetitionsActions.StageDrawRun)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .ValidateRequest<RunDrawRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(_drawErrors);

        editions.MapPost("/{editionId:guid}/structure/draw/override", (
                    Guid competitionId, Guid editionId, OverrideDrawRequest request, RunDrawHandler handler, StructureReader reader,
                    CancellationToken cancellationToken) =>
                AnswerAsync(reader, competitionId, editionId, () =>
                    handler.DrawAsync(competitionId, editionId, DrawKind.Override, request.Order, request.Reason, cancellationToken),
                    cancellationToken))
            .WithName("OverrideEditionDraw")
            .WithSummary("Draw from a manual order")
            .WithDescription(
                "Draws the structure as POST …/structure/draw does, but from a manual order given by hand when the format would " +
                "seed or draw at random: the generator gets MANUAL seeding and `order` (required: each entrant exactly once, a " +
                "knockout's bracket lines with a null for each bye; else 422 STAGE_DRAW_ORDER_INVALID). A format whose seeding is " +
                "already MANUAL, or that has none, is 422 STAGE_DRAW_OVERRIDE_NOT_ALLOWED: run the draw instead. The reason " +
                "(body `{ \"order\": […], \"reason\": … }`) is required, at most 500 characters, and kept permanently in the draw " +
                "and the audit trail: don't include personal data. " + _formatCodes + " Refused as the draw is otherwise. Answers " +
                "the structure as GET …/structure does.")
            .RequireAction(CompetitionsActions.StageDrawOverride)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .ValidateRequest<OverrideDrawRequest>(CommonErrors.ReasonRequired)
            .ProducesErrors([.. _drawErrors, CompetitionsErrors.StageDrawOverrideNotAllowed, CommonErrors.ReasonRequired]);

        MapMoves(editions);
    }

    private static void MapMoves(IEndpointRouteBuilder editions)
    {
        Error[] moveErrors =
        [
            CommonErrors.InvalidRequest, CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionArchived,
            CompetitionsErrors.EditionNotFound, CompetitionsErrors.EditionStatusInvalid, CompetitionsErrors.StageStructureStatusInvalid,
        ];

        editions.MapPost("/{editionId:guid}/structure/publish", (
                    Guid competitionId, Guid editionId, PublishStructureRequest? request, PublishStructureHandler handler,
                    StructureReader reader, CancellationToken cancellationToken) =>
                AnswerAsync(reader, competitionId, editionId, () =>
                    handler.PublishAsync(competitionId, editionId, request, cancellationToken), cancellationToken))
            .WithName("PublishEditionStructure")
            .WithSummary("Publish the structure")
            .WithDescription(
                "DRAFT → PUBLISHED: the current draw's stages, rounds and pairings become the edition's structure, the one " +
                "fixtures are generated from. The draw must still match the edition: a change to the approved entrants or to " +
                "the rules' template, format or format parameters since the draw is 409 STAGE_DRAW_STALE with `staleReasons` " +
                "(run the draw again). Body optional: `{ \"drawId\": … }` from the last read, else 409 STAGE_DRAW_NOT_CURRENT " +
                "when another draw has replaced it. A structure that is NONE or already PUBLISHED is 409 " +
                "STAGE_STRUCTURE_STATUS_INVALID. An edition still in DRAFT (direct entry) has its rules frozen as version 1, as " +
                "leaving DRAFT does: from then on they change only by amendment. Once published, a change to the entrants " +
                "leaves the structure as it is (a removed entrant shows its registration's status). The competition must not " +
                "be archived (COMPETITION_ARCHIVED) and the edition not cancelled (409 EDITION_STATUS_INVALID). No If-Match. " +
                "Answers the structure as GET …/structure does.")
            .RequireAction(CompetitionsActions.StagePublish)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .ValidateRequest<PublishStructureRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors([.. moveErrors, CompetitionsErrors.StageDrawStale, CompetitionsErrors.StageDrawNotCurrent,
                CompetitionsErrors.EditionConcurrencyConflict])
            .ProducesProblem<StructureStaleProblem>(StatusCodes.Status409Conflict);

        editions.MapPost("/{editionId:guid}/structure/reopen", (
                    Guid competitionId, Guid editionId, ReopenStructureRequest request, PublishStructureHandler handler,
                    StructureReader reader, CancellationToken cancellationToken) =>
                AnswerAsync(reader, competitionId, editionId, () =>
                    handler.ReopenAsync(competitionId, editionId, request, cancellationToken), cancellationToken))
            .WithName("ReopenEditionStructure")
            .WithSummary("Reopen the structure")
            .WithDescription(
                "PUBLISHED → DRAFT, with a reason (body `{ \"reason\": … }`, required, at most 500 characters, kept " +
                "permanently in the structure's history and the audit trail: don't include personal data). The draw stays " +
                "current until the draw is run again; the rules stay frozen. A structure that isn't published is 409 " +
                "STAGE_STRUCTURE_STATUS_INVALID; one with a published fixture that isn't cancelled is 409 STAGE_STRUCTURE_IN_USE " +
                "(draft fixtures don't matter). The competition must not be archived (COMPETITION_ARCHIVED) and the edition " +
                "not cancelled (409 EDITION_STATUS_INVALID). No If-Match. Answers the structure as GET …/structure does.")
            .RequireAction(CompetitionsActions.StageReopen)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .ValidateRequest<ReopenStructureRequest>(CommonErrors.ReasonRequired)
            .ProducesErrors([.. moveErrors, CompetitionsErrors.StageStructureInUse, CommonErrors.ReasonRequired]);
    }

    private static async Task<Results<Ok<StructureResponse>, ProblemHttpResult>> AnswerAsync(
        StructureReader reader, Guid competitionId, Guid editionId, Func<Task<ProblemHttpResult?>> change,
        CancellationToken cancellationToken)
    {
        if (await change() is { } refusal)
        {
            return refusal;
        }

        return TypedResults.Ok((await reader.GetAsync(competitionId, editionId, cancellationToken))!);
    }
}
