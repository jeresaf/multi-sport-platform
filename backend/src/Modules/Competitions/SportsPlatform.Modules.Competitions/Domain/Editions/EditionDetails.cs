namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// What a create or an update sets on an edition besides its rules (S09 D3): a label ("2027"), the edition's first and
/// last days, and the registration days, which inform only (no job opens or closes anything, Q75). The use case checks
/// <see cref="InvalidDateField"/> before an edition takes them.
/// </summary>
public sealed record EditionDetails(
    string Label,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? RegistrationOpensOn,
    DateOnly? RegistrationClosesOn,
    EditionEntryMode EntryMode)
{
    public const int LabelMaxLength = 50;

    /// <summary>
    /// The first date that breaks the rules, by its request field, or null: the end on or after the start; each
    /// registration day on or before the edition's end (it may be before the start); the opening day on or before the
    /// closing day.
    /// </summary>
    public string? InvalidDateField()
    {
        if (EndDate < StartDate)
        {
            return "endDate";
        }

        if (RegistrationOpensOn > EndDate)
        {
            return "registrationOpensOn";
        }

        if (RegistrationClosesOn > EndDate || RegistrationClosesOn < RegistrationOpensOn)
        {
            return "registrationClosesOn";
        }

        return null;
    }
}
