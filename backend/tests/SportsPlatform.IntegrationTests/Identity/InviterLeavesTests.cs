using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Invitations;
using SportsPlatform.Modules.Identity.Domain.PlatformRoles;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.InvitationRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;

namespace SportsPlatform.IntegrationTests.Identity;

/// <summary>
/// Q20 (owner, S03-T5): suspending or removing a member revokes the pending, unexpired invitations they sent in the
/// tenant, in the same save, so the invitees' links stop working. Revoking a role does so for those with roles they can no
/// longer give (owner, 2026-12-30). Other invitations are untouched.
/// </summary>
public sealed class InviterLeavesTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _brianEmail = "brian.ssemakula@kmsa.example";
    private const string _estherEmail = "esther.nabirye@kmsa.example";
    private const string _ruthEmail = "ruth.akello@kmsa.example";

    [Theory]
    [InlineData("suspend")]
    [InlineData("remove")]
    public async Task An_inviter_who_leaves_takes_their_pending_invitations_with_them(string transition)
    {
        var (kmsa, grace, daniel) = await KmsaWithOwnerAndAdminAsync();
        using var owner = App.ClientFor(grace.UserId, kmsa);
        using var admin = App.ClientFor(daniel.UserId, kmsa);
        var danielsInvitation = await admin.InvitedAsync(_brianEmail, Ct, IdentityRoles.Registrar);
        await owner.InvitedAsync(_estherEmail, Ct, IdentityRoles.Viewer);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var brianToken = TokenOf(App.Emails.Sent.Last(email => email.To == _brianEmail));
        var estherToken = TokenOf(App.Emails.Sent.Last(email => email.To == _estherEmail));

        using var changed = transition == "suspend"
            ? await owner.SuspendAsync(daniel.MembershipId, Ct)
            : await owner.RemoveAsync(daniel.MembershipId, Ct);

        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var anonymous = App.CreateClient();
        await (await anonymous.LookupInvitationAsync(brianToken, Ct)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "AUTH_INVITATION_TOKEN_INVALID");
        await (await anonymous.AcceptInvitationAsync(brianToken, TestPasswords.New(), Ct))
            .ShouldBeProblemAsync(HttpStatusCode.NotFound, "AUTH_INVITATION_TOKEN_INVALID");
        (await anonymous.LookupInvitationAsync(estherToken, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK); // the owner's

        using var read = await owner.GetAsync(InvitationPath(danielsInvitation.InvitationId), Ct);
        (await read.ReadInvitationAsync(Ct)).ShouldSatisfyAllConditions(
            i => i.Status.ShouldBe(InvitationState.Revoked),
            i => i.RevokedAt.ShouldBe(App.Clock.GetUtcNow()));
        (await RevokedByAsync(danielsInvitation.InvitationId)).ShouldBe(grace.UserId);

        // One audit entry, the member change's, naming the revoked invitation (its ID, never the email).
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == $"membership.{transition}");
        entry.ShouldSatisfyAllConditions(
            e => e.Outcome.ShouldBe(AuditOutcome.Success),
            e => e.EntityId.ShouldBe(daniel.MembershipId),
            e => e.Metadata.ShouldNotBeNull().ShouldContain(danielsInvitation.InvitationId.ToString()),
            e => e.Metadata!.ShouldNotContain("@"));
        (await AuditTestData.EntriesAsync(App.Services, Ct)).ShouldNotContain(e => e.ActionCode == "invitation.revoke");
    }

    [Fact]
    public async Task Accepted_and_expired_invitations_stay_as_they_are_and_restoring_brings_none_back()
    {
        var (kmsa, grace, daniel) = await KmsaWithOwnerAndAdminAsync();
        using var owner = App.ClientFor(grace.UserId, kmsa);
        using var admin = App.ClientFor(daniel.UserId, kmsa);
        using var anonymous = App.CreateClient();

        // Ruth accepted; Brian's invitation expired; Esther's is pending.
        await admin.InvitedAsync(_ruthEmail, Ct, IdentityRoles.Viewer);
        var expired = await admin.InvitedAsync(_brianEmail, Ct, IdentityRoles.Registrar);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        using (var accepted = await anonymous.AcceptInvitationAsync(TokenOf(App.Emails.Sent.Last(e => e.To == _ruthEmail)), TestPasswords.New(), Ct))
        {
            accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        App.Clock.Advance(Invitation.Lifetime);
        var pending = await admin.InvitedAsync(_estherEmail, Ct, IdentityRoles.Viewer);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var estherToken = TokenOf(App.Emails.Sent.Last(e => e.To == _estherEmail));

        (await owner.SuspendAsync(daniel.MembershipId, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await owner.RestoreAsync(daniel.MembershipId, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await StatusesAsync()).ShouldBe(
        [
            (_brianEmail, "PENDING"), // expired: derived, final, still 410
            (_estherEmail, "REVOKED"),
            (_ruthEmail, "ACCEPTED"),
        ]);
        await (await anonymous.LookupInvitationAsync(estherToken, Ct)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "AUTH_INVITATION_TOKEN_INVALID");
        using var expiredRead = await owner.GetAsync(InvitationPath(expired.InvitationId), Ct);
        (await expiredRead.ReadInvitationAsync(Ct)).Status.ShouldBe(InvitationState.Expired);
        using var pendingRead = await owner.GetAsync(InvitationPath(pending.InvitationId), Ct);
        (await pendingRead.ReadInvitationAsync(Ct)).Status.ShouldBe(InvitationState.Revoked);
    }

    [Fact]
    public async Task A_refused_suspension_revokes_nothing()
    {
        var (kmsa, grace, daniel) = await KmsaWithOwnerAndAdminAsync();
        using var owner = App.ClientFor(grace.UserId, kmsa);
        using var admin = App.ClientFor(daniel.UserId, kmsa);
        await owner.InvitedAsync(_brianEmail, Ct, IdentityRoles.Registrar);

        // Only an owner suspends an owner: the admin is refused, and the owner's invitation stays pending.
        using var refused = await admin.SuspendAsync(grace.MembershipId, Ct);

        await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_OWNER_REQUIRED");
        (await StatusesAsync()).ShouldBe([(_brianEmail, "PENDING")]);
    }

    // Invitations are matched by the inviting user (#54 R1): a platform user who is also a member loses the owner
    // invitations they sent from the platform console when that membership is suspended.
    [Fact]
    public async Task A_platform_user_who_is_also_a_member_loses_the_owner_invitations_they_sent()
    {
        var (kmsa, grace, _) = await KmsaWithOwnerAndAdminAsync();
        var isaac = await AccountTestData.CreateUserAsync(
            App.Services, "isaac.mugisha@msp.example", TestPasswords.New(), Ct, platformRole: PlatformRoles.Admin);
        var isaacsMembership = await JoinAsync(App.Services, kmsa, isaac, Ct, TenantWide(IdentityRoles.Viewer));
        using var platform = App.CreateClient().AsUser(isaac);
        using var owner = App.ClientFor(grace.UserId, kmsa);
        using (var invited = await platform.PostAsJsonAsync(OwnerInvitationsPath(kmsa), new { email = _brianEmail }, Ct))
        {
            invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        (await owner.SuspendAsync(isaacsMembership, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await StatusesAsync()).ShouldBe([(_brianEmail, "REVOKED")]);
    }

    // An owner or admin who loses the role can't regain it through an invitation to their own second address.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, false)]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, false)]
    public async Task A_revoked_role_takes_the_invitations_its_holder_can_no_longer_send(string role, bool staysAdmin)
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var grace = await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        var daniel = await CreateMemberAsync(
            App.Services, kmsa, "daniel.kato@kmsa.example", Ct, TenantWide(role), TenantWide(staysAdmin ? IdentityRoles.TenantAdmin : IdentityRoles.Viewer));
        using var owner = App.ClientFor(grace.UserId, kmsa);
        using var inviter = App.ClientFor(daniel.UserId, kmsa);
        var regain = await inviter.InvitedAsync(_brianEmail, Ct, role);
        var other = await inviter.InvitedAsync(_ruthEmail, Ct, IdentityRoles.Viewer);
        await owner.InvitedAsync(_estherEmail, Ct, IdentityRoles.TenantOwner);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var token = TokenOf(App.Emails.Sent.Last(email => email.To == _brianEmail));

        await RevokeRoleAsync(owner, daniel, role);

        using var anonymous = App.CreateClient();
        await (await anonymous.AcceptInvitationAsync(token, TestPasswords.New(), Ct))
            .ShouldBeProblemAsync(HttpStatusCode.NotFound, "AUTH_INVITATION_TOKEN_INVALID");
        (await StatusesAsync()).ShouldBe([(_brianEmail, "REVOKED"), (_estherEmail, "PENDING"), (_ruthEmail, staysAdmin ? "PENDING" : "REVOKED")]);
        (await RevokedByAsync(regain.InvitationId)).ShouldBe(grace.UserId);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var metadata = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "role.revoke").Metadata.ShouldNotBeNull();
        metadata.ShouldContain(regain.InvitationId.ToString());
        metadata.Contains(other.InvitationId.ToString(), StringComparison.Ordinal).ShouldBe(!staysAdmin);
        metadata.ShouldNotContain("@");
    }

    [Fact]
    public async Task Revoking_a_role_that_sends_no_invitations_revokes_none()
    {
        var (kmsa, grace, _) = await KmsaWithOwnerAndAdminAsync();
        var joan = await CreateMemberAsync(
            App.Services, kmsa, "joan.namuli@kmsa.example", Ct, TenantWide(IdentityRoles.TenantAdmin), TenantWide(IdentityRoles.Viewer));
        var isaac = await AccountTestData.CreateUserAsync(
            App.Services, "isaac.mugisha@msp.example", TestPasswords.New(), Ct, platformRole: PlatformRoles.Admin);
        var isaacsMembership = await JoinAsync(App.Services, kmsa, isaac, Ct, TenantWide(IdentityRoles.Viewer));
        using var owner = App.ClientFor(grace.UserId, kmsa);
        using var admin = App.ClientFor(joan.UserId, kmsa);
        using var platform = App.CreateClient().AsUser(isaac);
        await admin.InvitedAsync(_ruthEmail, Ct, IdentityRoles.TenantAdmin);
        using (var invited = await platform.PostAsJsonAsync(OwnerInvitationsPath(kmsa), new { email = _brianEmail }, Ct))
        {
            invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        await RevokeRoleAsync(owner, joan, IdentityRoles.Viewer);
        await RevokeRoleAsync(owner, new Member(isaac, isaacsMembership, kmsa), IdentityRoles.Viewer);

        (await StatusesAsync()).ShouldBe([(_brianEmail, "PENDING"), (_ruthEmail, "PENDING")]);
        using var anonymous = App.CreateClient();
        foreach (var email in new[] { _brianEmail, _ruthEmail })
        {
            using var accepted = await anonymous.AcceptInvitationAsync(TokenOf(App.Emails.Sent.Last(e => e.To == email)), TestPasswords.New(), Ct);
            accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    // Sent at the same instant as the change, it can commit after it and stay pending: its link doesn't work all the same.
    [Theory]
    [InlineData("UPDATE identity.role_assignments SET revoked_at = now(), revoked_by = granted_by WHERE membership_id = '{0}'")]
    [InlineData("UPDATE identity.tenant_memberships SET status = 'SUSPENDED' WHERE id = '{0}'")]
    public async Task A_pending_invitation_whose_inviter_may_no_longer_invite_does_not_work(string change)
    {
        var (kmsa, _, daniel) = await KmsaWithOwnerAndAdminAsync();
        using var admin = App.ClientFor(daniel.UserId, kmsa);
        await admin.InvitedAsync(_brianEmail, Ct, IdentityRoles.TenantAdmin);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var token = TokenOf(App.Emails.Sent.Last(email => email.To == _brianEmail));
        await ExecuteAsync(DatabaseRoles.Platform, string.Format(CultureInfo.InvariantCulture, change, daniel.MembershipId));

        using var anonymous = App.CreateClient();

        await (await anonymous.LookupInvitationAsync(token, Ct)).ShouldBeProblemAsync(HttpStatusCode.NotFound, "AUTH_INVITATION_TOKEN_INVALID");
        await (await anonymous.AcceptInvitationAsync(token, TestPasswords.New(), Ct))
            .ShouldBeProblemAsync(HttpStatusCode.NotFound, "AUTH_INVITATION_TOKEN_INVALID");
        (await StatusesAsync()).ShouldBe([(_brianEmail, "PENDING")]);
    }

    private static async Task RevokeRoleAsync(HttpClient owner, Member member, string role)
    {
        using var read = await owner.GetAsync(MemberRequests.MemberPath(member.MembershipId), Ct);
        var assignment = (await read.ReadMemberAsync(Ct)).Roles.Single(r => r.RoleCode == role).AssignmentId;
        using var revoked = await owner.RevokeAsync(member.MembershipId, assignment, Ct);
        revoked.StatusCode.ShouldBe(HttpStatusCode.OK, await revoked.Content.ReadAsStringAsync(Ct));
    }

    private async Task<(Guid Tenant, Member Owner, Member Admin)> KmsaWithOwnerAndAdminAsync()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var grace = await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        var daniel = await CreateMemberAsync(App.Services, kmsa, "daniel.kato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantAdmin));
        return (kmsa, grace, daniel);
    }

    private async Task<List<(string Email, string Status)>> StatusesAsync() =>
        await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT email, status FROM identity.invitations ORDER BY email",
            r => (r.GetString(0), r.GetString(1)));

    private async Task<Guid> RevokedByAsync(Guid invitationId) =>
        (await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT revoked_by FROM identity.invitations WHERE id = @id",
            r => r.GetGuid(0),
            new Npgsql.NpgsqlParameter("id", invitationId))).Single();
}
