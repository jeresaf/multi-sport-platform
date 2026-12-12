using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions.GetCompetition;
using SportsPlatform.Modules.Competitions.Features.Media;
using SportsPlatform.Modules.Platform.Contracts.Media;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.Logo;

/// <summary>
/// <c>PUT</c> and <c>DELETE /competitions/{competitionId}/logo</c> (S09 D20). Like every state-changing admin request the
/// form needs <c>X-CSRF: 1</c>, not ASP.NET Core's antiforgery.
/// </summary>
internal static class CompetitionLogoEndpoints
{
    private const string _versionNote =
        "Send `If-Match` from the last read to get 409 COMPETITION_CONCURRENCY_CONFLICT if the competition changed since. " +
        "Answers the competition as GET /competitions/{competitionId} does; its version moves.";

    public static void Map(IEndpointRouteBuilder competitions)
    {
        competitions
            .MapPut("/{competitionId:guid}/logo", async (
                Guid competitionId,
                IFormFile? file,
                SetCompetitionLogoHandler handler,
                GetCompetitionHandler read,
                HttpRequest httpRequest,
                HttpResponse response,
                CancellationToken cancellationToken) =>
            {
                if (CompetitionMedia.RefuseUnlessOneFile(file, httpRequest) is { } malformed)
                {
                    return (Results<Ok<CompetitionResponse>, ProblemHttpResult>)malformed.ToProblem();
                }

                return await CompetitionChanges.AnswerAsync(competitionId, read, httpRequest, response, async ifMatch =>
                {
                    await using var content = file!.OpenReadStream();
                    return await handler.HandleAsync(competitionId, content, ifMatch, cancellationToken);
                });
            })
            .WithName("SetCompetitionLogo")
            .WithSummary("Set a competition's logo")
            .WithDescription(
                CompetitionMedia.LogoUploadNote + "An archived competition takes no new logo (COMPETITION_ARCHIVED). " + _versionNote)
            .RequireAction(CompetitionsActions.CompetitionLogoSet)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .DisableAntiforgery()
            .WithMetadata(new StoresMediaMetadata(MediaPurpose.CompetitionLogo))
            .AcceptsIfMatch()
            .ReturnsETag()
            .ProducesErrors(
                CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionConcurrencyConflict,
                CompetitionsErrors.CompetitionArchived, CommonErrors.InvalidRequest);

        competitions
            .MapDelete("/{competitionId:guid}/logo", (
                    Guid competitionId,
                    RemoveCompetitionLogoHandler handler,
                    GetCompetitionHandler read,
                    HttpRequest httpRequest,
                    HttpResponse response,
                    CancellationToken cancellationToken) =>
                CompetitionChanges.AnswerAsync(competitionId, read, httpRequest, response,
                    ifMatch => handler.HandleAsync(competitionId, ifMatch, cancellationToken)))
            .WithName("RemoveCompetitionLogo")
            .WithSummary("Remove a competition's logo")
            .WithDescription(
                "Removes the competition's logo, whatever its status; a competition without one is COMPETITION_LOGO_NOT_FOUND. " +
                _versionNote)
            .RequireAction(CompetitionsActions.CompetitionLogoRemove)
            .ScopedBy(AssignmentScope.Competition, CompetitionsEndpoints.CompetitionIdRouteValue)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ProducesErrors(
                CompetitionsErrors.CompetitionNotFound, CompetitionsErrors.CompetitionConcurrencyConflict,
                CompetitionsErrors.CompetitionLogoNotFound);
    }
}
