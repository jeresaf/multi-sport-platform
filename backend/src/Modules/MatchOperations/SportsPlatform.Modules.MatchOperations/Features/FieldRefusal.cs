using Microsoft.AspNetCore.Http.HttpResults;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.MatchOperations.Features;

/// <summary>An expected failure tied to a request field (as Registry's): the field goes in <c>errors</c>.</summary>
public sealed record FieldRefusal(Error Error, string? Field = null, string? Detail = null)
{
    /// <summary>Problem Details with the error's code, and the field in <c>errors</c> when there is one.</summary>
    public ProblemHttpResult ToProblem()
    {
        var problem = Error.ToProblem(Detail);
        if (Field is { } field)
        {
            problem.ProblemDetails.Extensions[ProblemFields.Errors] = new List<FieldError> { new(field, Error.Code) };
        }

        return problem;
    }
}
