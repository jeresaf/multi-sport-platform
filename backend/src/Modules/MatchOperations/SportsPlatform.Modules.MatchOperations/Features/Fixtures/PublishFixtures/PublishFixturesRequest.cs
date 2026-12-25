using System.Text.Json.Serialization;
using FluentValidation;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublishFixtures;

/// <summary>
/// Which drafts to publish (S10 D12): those of <c>contestIds</c>, or of a stage and some rounds; every draft when nothing is
/// named. <c>conflictsReviewed</c> confirms the conflicts that only warn.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublishFixturesRequest(
    Guid? StageId = null, IReadOnlyList<Guid>? RoundIds = null, IReadOnlyList<Guid>? ContestIds = null, bool? ConflictsReviewed = null)
{
    public const int MaxRoundIds = 500;
    public const int MaxContestIds = 2_000;
}

/// <summary>Messages name the field and what it accepts, never echo what was sent.</summary>
public sealed class PublishFixturesRequestValidator : AbstractValidator<PublishFixturesRequest>
{
    public PublishFixturesRequestValidator()
    {
        RuleFor(request => request.RoundIds)
            .Must(ids => ids is null or { Count: >= 1 and <= PublishFixturesRequest.MaxRoundIds })
            .WithMessage($"'roundIds', when sent, has 1–{PublishFixturesRequest.MaxRoundIds} rounds.");
        RuleFor(request => request.ContestIds)
            .Must(ids => ids is null or { Count: >= 1 and <= PublishFixturesRequest.MaxContestIds })
            .WithMessage($"'contestIds', when sent, has 1–{PublishFixturesRequest.MaxContestIds} fixtures.")
            .Must((request, ids) => ids is null || (request.StageId is null && request.RoundIds is null))
            .WithMessage("'contestIds' can't be sent with 'stageId' or 'roundIds'.");
    }
}
