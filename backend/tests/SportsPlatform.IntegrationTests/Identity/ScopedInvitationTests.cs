using System.Net;
using System.Net.Http.Json;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Identity.Features.Account.GetMe;
using SportsPlatform.Modules.Identity.Features.Invitations;
using SportsPlatform.Modules.Identity.Features.Invitations.AcceptInvitation;
using SportsPlatform.Modules.Identity.Features.Invitations.LookupInvitation;
using SportsPlatform.Modules.Registry.Domain.Teams;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;
using static SportsPlatform.IntegrationTests.Identity.InvitationRequests;
using static SportsPlatform.IntegrationTests.Identity.MemberRequests;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;

namespace SportsPlatform.IntegrationTests.Identity;

/// <summary>
/// Invitations with scoped roles (S08 D14, Q61): <c>roles: [{ code, scopeType, scopeId }]</c> beside the codes-only form;
/// a team or competition role may come alone; a team or competition (S09 D17) the tenant doesn't have, or has archived, is
/// <c>AUTH_SCOPE_NOT_FOUND</c>; accepting grants each role as invited.
/// </summary>
public sealed class ScopedInvitationTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _joanEmail = "joan.nansubuga@kmsa.example";
    private const string _mosesEmail = "moses.okello@kmsa.example";

    [Fact]
    public async Task A_team_manager_is_invited_at_their_team_alone_and_joins_holding_it_there()
    {
        var (kmsa, grace, owner) = await KmsaWithOwnerAsync();
        var kestrels = await SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");
        var comets = await SaveTeamAsync(App.Services, kmsa, "Kawempe Comets FC");

        using var response = await owner.PostAsJsonAsync(
            InvitationsPath,
            new
            {
                email = _joanEmail,
                roles = new object[]
                {
                    new { code = IdentityRoles.TeamManager, scopeType = "TEAM", scopeId = kestrels.Id },
                    new { code = IdentityRoles.TeamManager, scopeType = "TEAM", scopeId = comets.Id },
                    new { code = IdentityRoles.TeamManager, scopeType = "TEAM", scopeId = kestrels.Id },
                },
            },
            Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var invitation = await response.ReadInvitationAsync(Ct);
        IReadOnlyList<InvitationRoleResponse> invited =
        [
            new(IdentityRoles.TeamManager, AssignmentScope.Team, kestrels.Id),
            new(IdentityRoles.TeamManager, AssignmentScope.Team, comets.Id),
        ];
        invitation.RoleCodes.ShouldBe([IdentityRoles.TeamManager]);
        invitation.Roles.ShouldBe(invited);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct)).Single(e => e.ActionCode == "membership.invite");
        entry.Metadata.ShouldNotBeNull().ShouldContain(kestrels.Id.ToString());
        entry.Metadata.ShouldNotContain("@");
        var token = TokenOf(App.Emails.Sent[^1]);
        using var anonymous = App.CreateClient();
        using var lookup = await anonymous.LookupInvitationAsync(token, Ct);
        (await lookup.Content.ReadFromJsonAsync<LookupInvitationResponse>(Json, Ct)).ShouldNotBeNull().Roles.ShouldBe(
        [
            new(IdentityRoles.TeamManager, AssignmentScope.Team, kestrels.Id, "Kisaasi Kestrels FC Senior Men"),
            new(IdentityRoles.TeamManager, AssignmentScope.Team, comets.Id, "Kawempe Comets FC Senior Men"),
        ]);

        var password = TestPasswords.New();
        using var accept = await anonymous.AcceptInvitationAsync(token, password, Ct);
        accept.StatusCode.ShouldBe(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync(Ct));
        var accepted = (await accept.Content.ReadFromJsonAsync<AcceptInvitationResponse>(Json, Ct)).ShouldNotBeNull();
        var assignments = await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT role_code, scope_type, scope_id, granted_by FROM identity.role_assignments WHERE membership_id = @m",
            r => (r.GetString(0), r.GetString(1), r.GetGuid(2), r.GetGuid(3)),
            new Npgsql.NpgsqlParameter("m", accepted.MembershipId));
        assignments.ShouldBe(
            [(IdentityRoles.TeamManager, "TEAM", kestrels.Id, grace.UserId), (IdentityRoles.TeamManager, "TEAM", comets.Id, grace.UserId)],
            ignoreOrder: true);

        // `me` lists the tenant with each assignment and its scope (D14), so the shell finds the member's teams.
        using var session = App.CreateClient();
        (await session.LoginAsync(_joanEmail, password, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var me = (await session.GetFromJsonAsync<MeResponse>(AccountTestData.MePath, Json, Ct)).ShouldNotBeNull();
        me.Tenants.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            t => t.TenantId.ShouldBe(kmsa),
            t => t.Roles.ShouldBe([IdentityRoles.TeamManager]),
            t => t.Assignments.ShouldBe(
                [
                    new MeAssignmentResponse(IdentityRoles.TeamManager, AssignmentScope.Team, kestrels.Id),
                    new MeAssignmentResponse(IdentityRoles.TeamManager, AssignmentScope.Team, comets.Id),
                ],
                ignoreOrder: true));
    }

    [Fact]
    public async Task A_team_or_competition_the_tenant_doesnt_have_or_has_archived_is_not_found_on_that_roles_scope()
    {
        var (kmsa, _, owner) = await KmsaWithOwnerAsync();
        var elssc = await TenantTestData.SaveTenantAsync(App.Services, "elssc", TenantStatus.Active, Ct);
        var kestrels = await SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");
        var nomads = await SaveTeamAsync(App.Services, kmsa, "Nakawa Nomads FC", status: TeamStatus.Archived);
        var stMarys = await SaveTeamAsync(App.Services, elssc, "St. Mary's Kitende");
        var under17Cup = await SaveCompetitionAsync(App.Services, kmsa, "Metro Under-17 Cup", status: CompetitionStatus.Archived);
        var festival = await SaveCompetitionAsync(App.Services, elssc, "Inter-Schools Football Festival");

        Task<HttpResponseMessage> InviteAtAsync(string scopeType, Guid scopeId) => owner.PostAsJsonAsync(
            InvitationsPath,
            new
            {
                email = _joanEmail,
                roles = new object[]
                {
                    new { code = IdentityRoles.Viewer },
                    new { code = IdentityRoles.TeamManager, scopeType = "TEAM", scopeId = kestrels.Id },
                    // The role under test: at a team, or a competition manager at a competition (S09 D17).
                    new { code = scopeType == "TEAM" ? IdentityRoles.TeamManager : IdentityRoles.CompetitionManager, scopeType, scopeId },
                },
            },
            Ct);

        foreach (var (scopeType, scopeId) in new[]
                 {
                     ("TEAM", nomads.Id), ("TEAM", stMarys.Id), ("TEAM", Guid.CreateVersion7()),
                     ("COMPETITION", under17Cup.Id), ("COMPETITION", festival.Id), ("COMPETITION", Guid.CreateVersion7()),
                 })
        {
            using var refused = await InviteAtAsync(scopeType, scopeId);
            Fields(await refused.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "AUTH_SCOPE_NOT_FOUND"))
                .ShouldBe([("roles[2].scopeId", "AUTH_SCOPE_NOT_FOUND")], $"{scopeType} {scopeId}");
        }

        (await CountAsync("SELECT count(*) FROM identity.invitations")).ShouldBe(0);
        (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "membership.invite")
            .ShouldAllBe(e => e.Outcome == AuditOutcome.Failure);
    }

    // S09 D17: "She invites Moses Okello as Competition manager — Metro Football League" (the slice's demo).
    [Fact]
    public async Task A_competition_manager_is_invited_at_their_competition_alone_and_joins_holding_it_there()
    {
        var (kmsa, grace, owner) = await KmsaWithOwnerAsync();
        var metroFootballLeague = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");

        using var response = await owner.PostAsJsonAsync(
            InvitationsPath,
            new
            {
                email = _mosesEmail,
                roles = new object[] { new { code = IdentityRoles.CompetitionManager, scopeType = "COMPETITION", scopeId = metroFootballLeague.Id } },
            },
            Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        (await response.ReadInvitationAsync(Ct)).Roles.ShouldBe(
            [new(IdentityRoles.CompetitionManager, AssignmentScope.Competition, metroFootballLeague.Id)]);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var token = TokenOf(App.Emails.Sent[^1]);
        using var anonymous = App.CreateClient();
        using var lookup = await anonymous.LookupInvitationAsync(token, Ct);
        (await lookup.Content.ReadFromJsonAsync<LookupInvitationResponse>(Json, Ct)).ShouldNotBeNull().Roles.ShouldBe(
            [new(IdentityRoles.CompetitionManager, AssignmentScope.Competition, metroFootballLeague.Id, "Metro Football League")]);

        using var accept = await anonymous.AcceptInvitationAsync(token, TestPasswords.New(), Ct);
        accept.StatusCode.ShouldBe(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync(Ct));
        var accepted = (await accept.Content.ReadFromJsonAsync<AcceptInvitationResponse>(Json, Ct)).ShouldNotBeNull();
        (await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT role_code, scope_type, scope_id, granted_by FROM identity.role_assignments WHERE membership_id = @m",
            r => (r.GetString(0), r.GetString(1), r.GetGuid(2), r.GetGuid(3)),
            new Npgsql.NpgsqlParameter("m", accepted.MembershipId)))
            .ShouldBe([(IdentityRoles.CompetitionManager, "COMPETITION", metroFootballLeague.Id, grace.UserId)]);
    }

    [Fact]
    public async Task A_role_must_be_held_at_its_scope_and_one_form_of_roles_is_sent()
    {
        var (kmsa, _, owner) = await KmsaWithOwnerAsync();
        var kestrels = await SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");

        Task<HttpResponseMessage> InviteAsync(object body) => owner.PostAsJsonAsync(InvitationsPath, body, Ct);
        using var managerTenantWide = await InviteAsync(new { email = _joanEmail, roleCodes = new[] { IdentityRoles.TeamManager } });
        using var managerNoScope = await InviteAsync(new { email = _joanEmail, roles = new[] { new { code = IdentityRoles.TeamManager } } });
        using var registrarAtTeam = await InviteAsync(
            new
            {
                email = _joanEmail,
                roles = new object[]
                {
                    new { code = IdentityRoles.Viewer },
                    new { code = IdentityRoles.Registrar, scopeType = "TEAM", scopeId = kestrels.Id },
                },
            });
        using var both = await InviteAsync(
            new { email = _joanEmail, roleCodes = new[] { IdentityRoles.Viewer }, roles = new[] { new { code = IdentityRoles.Viewer } } });
        using var neither = await InviteAsync(new { email = _joanEmail });
        using var noRoles = await InviteAsync(new { email = _joanEmail, roles = Array.Empty<object>() });
        using var noTeam = await InviteAsync(new { email = _joanEmail, roles = new[] { new { code = IdentityRoles.TeamManager, scopeType = "TEAM" } } });
        using var noCode = await InviteAsync(new { email = _joanEmail, roles = new[] { new { scopeType = "TENANT" } } });
        using var tenantWithTeam = await InviteAsync(
            new { email = _joanEmail, roles = new[] { new { code = IdentityRoles.Viewer, scopeType = "TENANT", scopeId = kestrels.Id } } });
        using var noScopeWithTeam = await InviteAsync(new { email = _joanEmail, roles = new[] { new { code = IdentityRoles.Viewer, scopeId = kestrels.Id } } });
        using var unknownMember = await InviteAsync(new { email = _joanEmail, roles = new[] { new { code = IdentityRoles.Viewer, scope = "TENANT" } } });

        // The refused role is named, in either form (#153 review, owner).
        Fields(await managerTenantWide.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "AUTH_ROLE_NOT_ASSIGNABLE"))
            .ShouldBe([("roleCodes[0]", "AUTH_ROLE_NOT_ASSIGNABLE")]);
        Fields(await managerNoScope.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "AUTH_ROLE_NOT_ASSIGNABLE"))
            .ShouldBe([("roles[0].code", "AUTH_ROLE_NOT_ASSIGNABLE")]);
        Fields(await registrarAtTeam.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "AUTH_ROLE_NOT_ASSIGNABLE"))
            .ShouldBe([("roles[1].code", "AUTH_ROLE_NOT_ASSIGNABLE")]);
        Fields(await both.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("roleCodes", "VALIDATION_INVALID_REQUEST")]);
        Fields(await neither.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("roleCodes", "VALIDATION_INVALID_REQUEST")]);
        Fields(await noRoles.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("roles", "VALIDATION_INVALID_REQUEST")]);
        Fields(await noTeam.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("roles[0].scopeId", "VALIDATION_INVALID_REQUEST")]);
        Fields(await noCode.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("roles[0].code", "VALIDATION_INVALID_REQUEST")]);
        Fields(await tenantWithTeam.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("roles[0].scopeId", "VALIDATION_INVALID_REQUEST")]);
        Fields(await noScopeWithTeam.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("roles[0].scopeId", "VALIDATION_INVALID_REQUEST")]);
        await unknownMember.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");
        (await CountAsync("SELECT count(*) FROM identity.invitations")).ShouldBe(0);
    }

    // S08-T5d3: the invitee reads each team role with its team's current name and category, so two teams of one club
    // read apart; a tenant-wide role has no scope to name.
    [Fact]
    public async Task The_lookup_names_each_team_role_with_its_teams_name_and_category()
    {
        var (kmsa, _, owner) = await KmsaWithOwnerAsync();
        var senior = await SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");
        var youth = await SaveTeamAsync(
            App.Services, kmsa, "Kisaasi Kestrels FC", category: new TeamCategory(GenderCategory.Men, AgeGroup.U17, TeamLevel.Reserve));
        using var invited = await owner.PostAsJsonAsync(
            InvitationsPath,
            new
            {
                email = _joanEmail,
                roles = new object[]
                {
                    new { code = IdentityRoles.Viewer },
                    new { code = IdentityRoles.TeamManager, scopeType = "TEAM", scopeId = youth.Id },
                    new { code = IdentityRoles.TeamManager, scopeType = "TEAM", scopeId = senior.Id },
                },
            },
            Ct);
        invited.StatusCode.ShouldBe(HttpStatusCode.Created, await invited.Content.ReadAsStringAsync(Ct));
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        using var anonymous = App.CreateClient();

        using var lookup = await anonymous.LookupInvitationAsync(TokenOf(App.Emails.Sent[^1]), Ct);

        lookup.StatusCode.ShouldBe(HttpStatusCode.OK, await lookup.Content.ReadAsStringAsync(Ct));
        (await lookup.Content.ReadFromJsonAsync<LookupInvitationResponse>(Json, Ct)).ShouldNotBeNull().Roles.ShouldBe(
        [
            new(IdentityRoles.Viewer, AssignmentScope.Tenant, null, null),
            new(IdentityRoles.TeamManager, AssignmentScope.Team, youth.Id, "Kisaasi Kestrels FC Under-17 Boys · Reserve"),
            new(IdentityRoles.TeamManager, AssignmentScope.Team, senior.Id, "Kisaasi Kestrels FC Senior Men"),
        ]);
    }

    // Owner (S08-T3b plan): accepting grants each role as invited, at a team archived since as well, as an assignment
    // stays when its team is archived later (D14). The lookup still names the archived team (S08-T5d3).
    [Fact]
    public async Task A_team_archived_after_the_invitation_is_still_granted_on_acceptance()
    {
        var (kmsa, _, owner) = await KmsaWithOwnerAsync();
        var kestrels = await SaveTeamAsync(App.Services, kmsa, "Kisaasi Kestrels FC");
        using var invited = await owner.PostAsJsonAsync(
            InvitationsPath,
            new { email = _joanEmail, roles = new[] { new { code = IdentityRoles.TeamManager, scopeType = "TEAM", scopeId = kestrels.Id } } },
            Ct);
        invited.StatusCode.ShouldBe(HttpStatusCode.Created);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        await ExecuteAsync(
            DatabaseRoles.Migrator,
            $"SELECT set_config('app.tenant_id', '{kmsa}', false); UPDATE registry.teams SET status = 'ARCHIVED' WHERE id = '{kestrels.Id}'");
        using var anonymous = App.CreateClient();
        using var lookup = await anonymous.LookupInvitationAsync(TokenOf(App.Emails.Sent[^1]), Ct);
        (await lookup.Content.ReadFromJsonAsync<LookupInvitationResponse>(Json, Ct)).ShouldNotBeNull().Roles
            .ShouldHaveSingleItem().ScopeName.ShouldBe("Kisaasi Kestrels FC Senior Men");

        using var accept = await anonymous.AcceptInvitationAsync(TokenOf(App.Emails.Sent[^1]), TestPasswords.New(), Ct);

        accept.StatusCode.ShouldBe(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync(Ct));
        (await QueryAsync(
            DatabaseRoles.Platform,
            "SELECT scope_id FROM identity.role_assignments WHERE role_code = 'TEAM_MANAGER' AND revoked_at IS NULL",
            r => r.GetGuid(0))).ShouldBe([kestrels.Id]);
    }

    private async Task<(Guid Tenant, Member Owner, HttpClient Client)> KmsaWithOwnerAsync()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(App.Services, "kmsa", TenantStatus.Active, Ct);
        var grace = await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        return (kmsa, grace, App.ClientFor(grace.UserId, kmsa));
    }

    private async Task<long> CountAsync(string sql) =>
        (await QueryAsync(DatabaseRoles.Platform, sql, r => r.GetInt64(0))).Single();
}
