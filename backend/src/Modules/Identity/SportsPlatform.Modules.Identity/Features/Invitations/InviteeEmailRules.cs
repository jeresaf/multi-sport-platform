using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using FluentValidation;
using SportsPlatform.Modules.Identity.Domain.Invitations;

namespace SportsPlatform.Modules.Identity.Features.Invitations;

public static partial class InviteeEmailRules
{
    // Identity's own user validator checks the email the same way, so an invitee's email can become a user's.
    private static readonly EmailAddressAttribute _email = new();

    // The attribute takes anything around one @: "Brian <brian@…>" and "brian,joan@…" were invited, and no email could be
    // sent to them. Characters that separate or quote addresses are refused, and the domain is dotted labels.
    [GeneratedRegex(@"^[^\s@<>(),;:\\""\[\].]+(\.[^\s@<>(),;:\\""\[\].]+)*@[\p{L}\p{N}]([\p{L}\p{N}-]*[\p{L}\p{N}])?(\.[\p{L}\p{N}]([\p{L}\p{N}-]*[\p{L}\p{N}])?)*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Mailbox();

    /// <summary>Whether <paramref name="email"/>, trimmed, is one address an email can be sent to.</summary>
    public static bool IsMailbox(string email) => _email.IsValid(email) && Mailbox().IsMatch(email);

    /// <summary>Required, at most 256 characters, an email address; the message never echoes it.</summary>
    public static IRuleBuilderOptions<T, string?> InviteeEmail<T>(this IRuleBuilderInitial<T, string?> rule) => rule
        .Cascade(CascadeMode.Stop)
        .Must(email => !string.IsNullOrWhiteSpace(email))
        .WithMessage("'email' is required.")
        .Must(email => email!.Trim().Length <= Invitation.EmailMaxLength)
        .WithMessage($"'email' must be at most {Invitation.EmailMaxLength} characters.")
        .Must(email => IsMailbox(email!.Trim()))
        .WithMessage("'email' must be an email address.");
}
