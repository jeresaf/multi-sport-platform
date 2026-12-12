using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Registry;
using SportsPlatform.Modules.Competitions.Domain.Competitions;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Platform.Domain.Media;
using SportsPlatform.UnitTests.Platform.Media;
using static SportsPlatform.IntegrationTests.Competitions.CompetitionRequests;

namespace SportsPlatform.IntegrationTests.Competitions;

/// <summary>
/// A competition's logo over HTTP (S09 D20): the upload as a <c>PUBLIC</c> <c>COMPETITION_LOGO</c>, the signed URLs in the
/// read, replacing and removing (the old asset marked <c>REMOVED</c>), the archived guard, the audit, another tenant and
/// the roles.
/// </summary>
public sealed class CompetitionLogoTests(PostgresFixture fixture) : RegistryImageTest(fixture)
{
    [Fact]
    public async Task A_logo_is_shown_as_signed_URLs_and_replacing_it_removes_the_old_one()
    {
        var (kmsa, manager) = await TenantAsync("kmsa", IdentityRoles.CompetitionManager);
        var competition = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var before = await manager.ReadJsonAsync(CompetitionPath(competition.Id), Ct);
        before.GetProperty("logo").ValueKind.ShouldBe(JsonValueKind.Null);

        var set = await OkAsync(await manager.PutAsync(CompetitionLogoPath(competition.Id), Form(TestImages.TransparentPng(800, 400)), Ct));

        set.GetProperty("version").GetUInt32().ShouldNotBe(before.GetProperty("version").GetUInt32());
        await ShouldServeImageAsync(manager, set.GetProperty("logo"), 800, 400);
        var first = (await LogoAssetIdAsync(kmsa, competition.Id)).ShouldNotBeNull();
        (await AssetAsync(kmsa, first)).ShouldBe((MediaAssetStatus.Active, "COMPETITION_LOGO", "PUBLIC"));
        (await manager.ReadJsonAsync(CompetitionPath(competition.Id), Ct)).GetProperty("logo").ValueKind.ShouldBe(JsonValueKind.Object);

        await OkAsync(await manager.PutAsync(CompetitionLogoPath(competition.Id), Form(TestImages.Jpeg(256, 256), "image/jpeg"), Ct));

        var second = (await LogoAssetIdAsync(kmsa, competition.Id)).ShouldNotBeNull();
        second.ShouldNotBe(first);
        (await AssetAsync(kmsa, first)).Status.ShouldBe(MediaAssetStatus.Removed);
        (await AssetAsync(kmsa, second)).Status.ShouldBe(MediaAssetStatus.Active);

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "competition.logo.set").ToList();
        entries.ShouldAllBe(e => e.Outcome == AuditOutcome.Success && e.EntityType == "Competition" && e.EntityId == competition.Id);
        entries.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Removing_the_logo_works_while_archived_and_without_one_is_not_found()
    {
        var (kmsa, manager) = await TenantAsync("kmsa", IdentityRoles.CompetitionManager);
        var competition = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        await OkAsync(await manager.PutAsync(CompetitionLogoPath(competition.Id), Form(TestImages.Png(128, 128)), Ct));
        var asset = (await LogoAssetIdAsync(kmsa, competition.Id)).ShouldNotBeNull();
        await MoveCompetitionAsync(manager, competition.Id, "ARCHIVED", "Not run since the merger");

        var removed = await OkAsync(await manager.DeleteAsync(CompetitionLogoPath(competition.Id), Ct));

        removed.GetProperty("logo").ValueKind.ShouldBe(JsonValueKind.Null);
        (await LogoAssetIdAsync(kmsa, competition.Id)).ShouldBeNull();
        (await AssetAsync(kmsa, asset)).Status.ShouldBe(MediaAssetStatus.Removed);
        using var again = await manager.DeleteAsync(CompetitionLogoPath(competition.Id), Ct);
        await again.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_LOGO_NOT_FOUND");

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entries = (await AuditTestData.EntriesAsync(App.Services, Ct)).Where(e => e.ActionCode == "competition.logo.remove").ToList();
        entries.Select(e => (e.Outcome, e.ErrorCode)).ShouldBe(
            [(AuditOutcome.Success, null), (AuditOutcome.Failure, "COMPETITION_LOGO_NOT_FOUND")], ignoreOrder: true);
    }

    [Fact]
    public async Task An_archived_competition_takes_no_new_logo()
    {
        var (kmsa, manager) = await TenantAsync("kmsa", IdentityRoles.CompetitionManager);
        var competition = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League", status: CompetitionStatus.Archived);

        using var response = await manager.PutAsync(CompetitionLogoPath(competition.Id), Form(TestImages.Png(64, 64)), Ct);

        await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "COMPETITION_ARCHIVED");
        (await AssetCountAsync(kmsa)).ShouldBe(0);
    }

    [Fact]
    public async Task A_file_that_is_not_an_image_is_refused_on_the_file()
    {
        var (kmsa, manager) = await TenantAsync("kmsa", IdentityRoles.CompetitionManager);
        var competition = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"100\"></svg>"u8.ToArray();

        using var response = await manager.PutAsync(CompetitionLogoPath(competition.Id), Form(svg), Ct);

        var problem = await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "MEDIA_TYPE_NOT_ALLOWED");
        PeopleRequests.Fields(problem).ShouldBe([("file", "MEDIA_TYPE_NOT_ALLOWED")]);
        (await AssetCountAsync(kmsa)).ShouldBe(0);
    }

    // D20 as S07-T4b: at the STORAGE_GB limit a logo upload is refused before anything is stored; removing still works.
    [Fact]
    public async Task At_the_storage_limit_a_logo_upload_is_refused()
    {
        var (kmsa, owner) = await TenantAsync("kmsa", IdentityRoles.TenantOwner);
        var competition = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");
        var set = await OkAsync(await owner.PutAsync(CompetitionLogoPath(competition.Id), Form(TestImages.Png(256, 256)), Ct));
        var stored = await LogoAssetIdAsync(kmsa, competition.Id);
        await OverrideStorageAsync(kmsa, limit: 0);

        using var refused = await owner.PutAsync(CompetitionLogoPath(competition.Id), Form(TestImages.Png(256, 256)), Ct);

        var problem = await refused.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "ENTITLEMENT_QUOTA_EXCEEDED");
        problem.GetProperty("detail").GetString().ShouldBe("Your plan allows 0 GB of storage.");
        (await LogoAssetIdAsync(kmsa, competition.Id)).ShouldBe(stored);
        (await AssetCountAsync(kmsa)).ShouldBe(1);
        (await owner.ReadJsonAsync(CompetitionPath(competition.Id), Ct)).GetProperty("version").GetUInt32()
            .ShouldBe(set.GetProperty("version").GetUInt32());
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Single(e => e.ActionCode == "competition.logo.set" && e.Outcome != AuditOutcome.Success)
            .ErrorCode.ShouldBe("ENTITLEMENT_QUOTA_EXCEEDED");

        await OkAsync(await owner.DeleteAsync(CompetitionLogoPath(competition.Id), Ct));
    }

    [Fact]
    public async Task Another_tenants_competition_is_not_found()
    {
        var (_, manager) = await TenantAsync("kmsa", IdentityRoles.CompetitionManager);
        var (elssc, _) = await TenantAsync("elssc", IdentityRoles.CompetitionManager);
        var theirs = await SaveCompetitionAsync(App.Services, elssc, "Lakeshore Schools Cup");

        using (var set = await manager.PutAsync(CompetitionLogoPath(theirs.Id), Form(TestImages.Png(64, 64)), Ct))
        {
            await set.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
        }

        using var remove = await manager.DeleteAsync(CompetitionLogoPath(theirs.Id), Ct);
        await remove.ShouldBeProblemAsync(HttpStatusCode.NotFound, "COMPETITION_NOT_FOUND");
        (await AssetCountAsync(elssc)).ShouldBe(0);
    }

    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.CompetitionManager, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.ResultsOfficer, false)]
    [InlineData(IdentityRoles.DataEntry, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    [InlineData(IdentityRoles.Scorer, false)]
    public async Task Only_those_who_change_competitions_may_set_or_remove_a_logo(string role, bool allowed)
    {
        var (kmsa, client) = await TenantAsync("kmsa", role);
        var competition = await SaveCompetitionAsync(App.Services, kmsa, "Metro Football League");

        using var set = await client.PutAsync(CompetitionLogoPath(competition.Id), Form(TestImages.Png(64, 64)), Ct);
        using var remove = await client.DeleteAsync(CompetitionLogoPath(competition.Id), Ct);

        foreach (var response in new[] { set, remove })
        {
            if (allowed)
            {
                response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            }
            else
            {
                await response.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
            }
        }
    }

    private async Task<Guid?> LogoAssetIdAsync(Guid tenantId, Guid competitionId)
    {
        await using var scope = ScopeFor(App.Services, tenantId, out var context);
        return await context.Set<Competition>().Where(c => c.Id == competitionId).Select(c => c.LogoAssetId).SingleAsync(Ct);
    }
}
