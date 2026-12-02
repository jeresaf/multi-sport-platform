using System.Text.Json.Serialization;
using FluentValidation;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.UpdateTeamPolicy;

/// <summary>
/// The team rules, replaced whole (S08 D11). <c>version</c>, when sent, must be the rules' current one (0 for the
/// defaults), or <c>If-Match</c>.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateTeamPolicyRequest(
    MembershipConcurrency? MembershipConcurrency, ShirtNumberClash? ShirtNumberClash, uint? Version = null);

/// <summary>Both rules are required.</summary>
public sealed class UpdateTeamPolicyRequestValidator : AbstractValidator<UpdateTeamPolicyRequest>
{
    public UpdateTeamPolicyRequestValidator()
    {
        RuleFor(request => request.MembershipConcurrency).NotNull().WithMessage("'membershipConcurrency' is required.");
        RuleFor(request => request.ShirtNumberClash).NotNull().WithMessage("'shirtNumberClash' is required.");
    }
}
