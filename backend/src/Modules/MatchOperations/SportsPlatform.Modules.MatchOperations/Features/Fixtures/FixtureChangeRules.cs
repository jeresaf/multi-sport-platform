using FluentValidation;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures;

/// <summary>What every change to a published fixture says about itself (S10 D13, D14): why, and what fans may read.</summary>
internal static class FixtureChangeRules
{
    /// <summary>1–500 characters after trimming (<c>VALIDATION_REASON_REQUIRED</c> on the field otherwise).</summary>
    public static IRuleBuilderOptions<T, string?> ChangeReason<T>(this IRuleBuilder<T, string?> rule) => rule
        .Must(reason => reason?.Trim() is { Length: >= 1 and <= ContestScheduleVersion.ReasonMaxLength })
        .WithMessage($"'reason' must have 1–{ContestScheduleVersion.ReasonMaxLength} characters.")
        .WithErrorCode(CommonErrors.ReasonRequired.Code);

    /// <summary>Nothing, or up to 200 characters after trimming.</summary>
    public static IRuleBuilderOptions<T, string?> ChangeNote<T>(this IRuleBuilder<T, string?> rule) => rule
        .Must(note => note is null || note.Trim().Length <= ContestScheduleVersion.PublicNoteMaxLength)
        .WithMessage($"'publicNote' must be at most {ContestScheduleVersion.PublicNoteMaxLength} characters.");
}
