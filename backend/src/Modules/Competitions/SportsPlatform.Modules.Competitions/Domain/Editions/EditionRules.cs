namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// An edition's rules while it is <c>DRAFT</c> (S09 D5): what it asked the resolver, with the template and format versions
/// the resolver used (pinned, so a later template version never changes a draft), the format's parameters and the
/// overrides as sent (JSON objects, <c>{}</c> for none), and the snapshot the resolver answered: its RFC 8785
/// <see cref="CanonicalJson"/> and <see cref="Hash"/>, stored as text so the bytes stay as the resolver wrote them.
/// </summary>
public sealed record EditionRules(
    string TemplateCode,
    int TemplateVersion,
    string FormatCode,
    int FormatVersion,
    string ParametersJson,
    string OverridesJson,
    string CanonicalJson,
    string Hash)
{
    public const int CodeMaxLength = 100;
    public const int HashMaxLength = 71;
}
