using System.Text.Json.Serialization;
using FluentValidation;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ChangeContestStatus;

/// <summary>
/// Why a published fixture is postponed or cancelled (S10 D14), or moved in another way that needs a reason (S11 D13): the reason is kept permanently and must not contain personal
/// data; <c>publicNote</c> is what fans may read.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChangeContestStatusRequest(string? Reason = null, string? PublicNote = null);

public sealed class ChangeContestStatusRequestValidator : AbstractValidator<ChangeContestStatusRequest>
{
    public ChangeContestStatusRequestValidator()
    {
        RuleFor(request => request.Reason).ChangeReason();
        RuleFor(request => request.PublicNote).ChangeNote();
    }
}
