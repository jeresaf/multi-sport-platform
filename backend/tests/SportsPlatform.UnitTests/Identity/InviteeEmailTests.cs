using SportsPlatform.Modules.Identity.Features.Invitations;
using SportsPlatform.Modules.Platform.Contracts.Email;
using SportsPlatform.Modules.Platform.Infrastructure.Email;

namespace SportsPlatform.UnitTests.Identity;

/// <summary>An invitation is only taken for an address its email can be sent to.</summary>
public sealed class InviteeEmailTests
{
    [Theory]
    [InlineData("brian.ssemakula@kmsa.example")]
    [InlineData("b.o'connor+league@mail.kmsa-sports.example")]
    [InlineData("grace_nakato-1@kmsa.example")]
    [InlineData("grace@localhost")]
    [InlineData("grâce@kmsa.example")]
    public void An_address_that_can_be_written_to_is_taken(string email)
    {
        InviteeEmailRules.IsMailbox(email).ShouldBeTrue();
        using var built = EmailMimeBuilder.Build(Message(email), _options);
        built.To.Mailboxes.ShouldHaveSingleItem().Address.ShouldBe(email);
    }

    [Theory]
    [InlineData("brian ssemakula@kmsa.example")]
    [InlineData("brian@kmsa example")]
    [InlineData("brian,joan@kmsa.example")]
    [InlineData("brian@kmsa.example,joan")]
    [InlineData("<brian@kmsa.example>")]
    [InlineData("brian@kmsa.example>")]
    [InlineData("Brian <brian@kmsa.example>")]
    [InlineData("brian@")]
    [InlineData("@kmsa.example")]
    [InlineData("brian.@kmsa.example")]
    [InlineData(".brian@kmsa.example")]
    [InlineData("brian..s@kmsa.example")]
    [InlineData("brian@kmsa..example")]
    [InlineData("brian@.example")]
    [InlineData("brian@kmsa.example.")]
    [InlineData("brian@-")]
    [InlineData("brian@joan@kmsa.example")]
    public void Anything_else_is_refused(string email) => InviteeEmailRules.IsMailbox(email).ShouldBeFalse();

    private static readonly EmailOptions _options = new() { From = "no-reply@sports.test", FromName = "SportsPlatform" };

    private static EmailMessage Message(string to) => new(to, null, "You're invited", "Join Kampala Metro Sports Association.");
}
