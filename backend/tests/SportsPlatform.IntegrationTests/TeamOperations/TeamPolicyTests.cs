using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.IntegrationTests.Api;
using SportsPlatform.IntegrationTests.Audit;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.Tenancy;
using SportsPlatform.Modules.Identity.Domain.Roles;
using SportsPlatform.Modules.Registry.Domain.People;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.TeamPolicies;
using SportsPlatform.Modules.TeamOperations.Infrastructure;
using SportsPlatform.Modules.Tenancy.Contracts.Tenants;
using static SportsPlatform.IntegrationTests.Identity.MembershipTestData;
using static SportsPlatform.IntegrationTests.Registry.PeopleRequests;
using static SportsPlatform.IntegrationTests.Registry.RegistryTestData;
using static SportsPlatform.IntegrationTests.Registry.TeamRequests;
using static SportsPlatform.IntegrationTests.TeamOperations.MembershipRequests;

namespace SportsPlatform.IntegrationTests.TeamOperations;

/// <summary>
/// The tenant's team rules (S08-T1b-2; D6, D7, D11): the defaults at version 0, the first change creating the row, the
/// version, the roles, and what <c>ANY</c> and <c>WARN</c> change for a create. The test clock starts on 2026-10-17
/// (Kampala).
/// </summary>
public sealed class TeamPolicyTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    [Fact]
    public async Task A_tenant_without_rules_reads_the_defaults_at_version_0_and_the_first_change_creates_them()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.TenantAdmin);

        using var defaults = await kmsa.Client.GetAsync(TeamPolicyPath, Ct);
        var before = await defaults.Content.ReadFromJsonAsync<JsonElement>(Ct);
        using var stale = await kmsa.Client.PutAsJsonAsync(
            TeamPolicyPath, new { membershipConcurrency = "ANY", shirtNumberClash = "WARN", version = 5 }, Ct);
        var changed = await PutAsync(kmsa.Client, new { membershipConcurrency = "ANY", shirtNumberClash = "WARN", version = 0 });
        using var read = await kmsa.Client.GetAsync(TeamPolicyPath, Ct);
        var after = await read.Content.ReadFromJsonAsync<JsonElement>(Ct);

        defaults.StatusCode.ShouldBe(HttpStatusCode.OK);
        defaults.Headers.ETag!.Tag.ShouldBe("\"0\"");
        Rules(before).ShouldBe(("ONE_PER_VARIANT", "REFUSE", 0u));
        await stale.ShouldBeProblemAsync(HttpStatusCode.Conflict, "TEAM_POLICY_CONCURRENCY_CONFLICT");
        Rules(changed).Item1.ShouldBe("ANY");
        changed.GetProperty("version").GetUInt32().ShouldNotBe(0u);
        Rules(after).ShouldBe(Rules(changed));
        read.Headers.ETag!.Tag.ShouldBe($"\"{changed.GetProperty("version").GetUInt32()}\"");

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        var entry = (await AuditTestData.EntriesAsync(App.Services, Ct))
            .Single(e => e.ActionCode == "team_policy.update" && e.Outcome == AuditOutcome.Success);
        entry.EntityType.ShouldBe("TeamPolicy");
        var metadata = JsonDocument.Parse(entry.Metadata!).RootElement;
        (metadata.GetProperty("previousMembershipConcurrency").GetString(), metadata.GetProperty("membershipConcurrency").GetString(),
                metadata.GetProperty("previousShirtNumberClash").GetString(), metadata.GetProperty("shirtNumberClash").GetString())
            .ShouldBe(("ONE_PER_VARIANT", "ANY", "REFUSE", "WARN"));
    }

    [Fact]
    public async Task A_change_needs_the_current_version_and_both_rules()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.TenantOwner);
        var first = await PutAsync(kmsa.Client, new { membershipConcurrency = "ANY", shirtNumberClash = "REFUSE" });
        var version = first.GetProperty("version").GetUInt32();

        var second = await PutAsync(kmsa.Client, new { membershipConcurrency = "ONE_PER_VARIANT", shirtNumberClash = "WARN", version });
        using var lost = await kmsa.Client.PutAsJsonAsync(
            TeamPolicyPath, new { membershipConcurrency = "ANY", shirtNumberClash = "WARN", version }, Ct);
        using var defaultsAgain = await kmsa.Client.PutAsJsonAsync(
            TeamPolicyPath, new { membershipConcurrency = "ANY", shirtNumberClash = "WARN", version = 0 }, Ct);
        using var ifMatch = new HttpRequestMessage(HttpMethod.Put, TeamPolicyPath)
        {
            Content = JsonContent.Create(new { membershipConcurrency = "ANY", shirtNumberClash = "WARN" }),
        };
        ifMatch.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        using var staleIfMatch = await kmsa.Client.SendAsync(ifMatch, Ct);
        using var missing = await kmsa.Client.PutAsJsonAsync(TeamPolicyPath, new { membershipConcurrency = "ANY" }, Ct);
        using var unknown = await kmsa.Client.PutAsJsonAsync(
            TeamPolicyPath, new { membershipConcurrency = "SOMETIMES", shirtNumberClash = "WARN" }, Ct);

        Rules(second).ShouldBe(("ONE_PER_VARIANT", "WARN", second.GetProperty("version").GetUInt32()));
        await lost.ShouldBeProblemAsync(HttpStatusCode.Conflict, "TEAM_POLICY_CONCURRENCY_CONFLICT");
        await defaultsAgain.ShouldBeProblemAsync(HttpStatusCode.Conflict, "TEAM_POLICY_CONCURRENCY_CONFLICT");
        await staleIfMatch.ShouldBeProblemAsync(HttpStatusCode.Conflict, "TEAM_POLICY_CONCURRENCY_CONFLICT");
        Fields(await missing.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST"))
            .ShouldBe([("shirtNumberClash", "VALIDATION_INVALID_REQUEST")]);
        await unknown.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_MALFORMED_REQUEST");
    }

    // Two first changes both read the defaults: the unique index refuses the second (D12: never a 500). Deterministic
    // (review #150 R2): another first change is saved but not committed, so the request reads no row, then waits on the
    // index until the other commits.
    [Fact]
    public async Task A_first_change_that_meets_another_first_change_on_the_index_is_a_conflict()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.TenantAdmin);
        HttpResponseMessage response;
        await using (var scope = App.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().Set(kmsa.TenantId);
            var other = scope.ServiceProvider.GetRequiredService<TeamOperationsDbContext>();
            await using var uncommitted = await other.Database.BeginTransactionAsync(Ct);
            other.Add(TeamPolicy.Create(MembershipConcurrency.OnePerVariant, ShirtNumberClash.Warn));
            await other.SaveChangesAsync(Ct);

            var put = kmsa.Client.PutAsJsonAsync(TeamPolicyPath, new { membershipConcurrency = "ANY", shirtNumberClash = "REFUSE", version = 0 }, Ct);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (await WaitingOnTransactionsAsync(other) < 1)
            {
                put.IsCompleted.ShouldBeFalse("The change finished without meeting the other first change on the index.");
                DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The change never waited on the other first change.");
                await Task.Delay(TimeSpan.FromMilliseconds(20), Ct);
            }

            await uncommitted.CommitAsync(Ct);
            response = await put;
        }

        using (response)
        {
            await response.ShouldBeProblemAsync(HttpStatusCode.Conflict, "TEAM_POLICY_CONCURRENCY_CONFLICT");
        }

        using var read = await kmsa.Client.GetAsync(TeamPolicyPath, Ct);
        var rules = Rules(await read.Content.ReadFromJsonAsync<JsonElement>(Ct));
        (rules.Item1, rules.Item2).ShouldBe(("ONE_PER_VARIANT", "WARN"));
    }

    private static Task<int> WaitingOnTransactionsAsync(TeamOperationsDbContext context) =>
        context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'transactionid' AND NOT granted")
            .SingleAsync(TestContext.Current.CancellationToken);

    // D11, D13: every role holding the team read reads the rules; the owner and the admin change them.
    [Theory]
    [InlineData(IdentityRoles.TenantOwner, true)]
    [InlineData(IdentityRoles.TenantAdmin, true)]
    [InlineData(IdentityRoles.Registrar, false)]
    [InlineData(IdentityRoles.CompetitionManager, false)]
    [InlineData(IdentityRoles.Viewer, false)]
    public async Task Every_team_reader_reads_the_rules_and_the_owner_and_admin_change_them(string role, bool changes)
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", role);

        using var read = await kmsa.Client.GetAsync(TeamPolicyPath, Ct);
        using var change = await kmsa.Client.PutAsJsonAsync(
            TeamPolicyPath, new { membershipConcurrency = "ANY", shirtNumberClash = "WARN", version = 0 }, Ct);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        if (changes)
        {
            change.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
        else
        {
            await change.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "AUTH_FORBIDDEN");
        }
    }

    [Fact]
    public async Task A_read_only_tenant_reads_its_rules_but_changes_none()
    {
        App.Authorization.UseIdentityRoles();
        var kmsa = await TenantTestData.SaveTenantAsync(
            App.Services, "kmsa", TenantStatus.Active, publicEnabled: false, withDomain: true, withSubscription: false, Ct);
        await TenantTestData.SavePeriodAsync(App.Services, kmsa, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), Ct, cancelReason: "Pilot paused");
        var member = await CreateMemberAsync(App.Services, kmsa, "grace.nakato@kmsa.example", Ct, TenantWide(IdentityRoles.TenantOwner));
        var owner = App.ClientFor(member.UserId, kmsa);

        using var read = await owner.GetAsync(TeamPolicyPath, Ct);
        using var change = await owner.PutAsJsonAsync(TeamPolicyPath, new { membershipConcurrency = "ANY", shirtNumberClash = "WARN" }, Ct);

        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        await change.ShouldBeProblemAsync(HttpStatusCode.Forbidden, "TENANT_READ_ONLY");
    }

    // D6 under ANY: only the same-team rule applies; endCurrent has nothing to end (both acceptance items of T1).
    [Fact]
    public async Task Under_ANY_a_person_plays_for_two_teams_in_one_sport_but_never_twice_for_one()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await kmsa.UsePolicyAsync(App.Services, "ANY", "REFUSE");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var atSwifts = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id });

        var atHarriers = await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = john.Id, startDate = "2026-10-01" });
        using var twice = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = john.Id, isLoan = true }, Ct);
        using var endCurrent = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(harriers.Id),
            new { personId = john.Id, isLoan = true, endCurrent = new { membershipId = atSwifts.GetProperty("id").GetGuid(), endReason = "RELEASED" } },
            Ct);

        (atSwifts.GetProperty("status").GetString(), atHarriers.GetProperty("status").GetString()).ShouldBe(("ACTIVE", "ACTIVE"));
        await twice.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_EXISTS");
        await endCurrent.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_EXISTS");
        (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).ShouldAllBe(m => m.EndDate == null);
    }

    [Fact]
    public async Task Under_ANY_endCurrent_with_nothing_in_the_way_is_refused()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await kmsa.UsePolicyAsync(App.Services, "ANY", "REFUSE");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var atSwifts = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, startDate = "2026-01-10" });

        using var move = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(harriers.Id),
            new { personId = john.Id, endCurrent = new { membershipId = atSwifts.GetProperty("id").GetGuid(), endReason = "TRANSFERRED_OUT" } },
            Ct);

        Fields(await move.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_END_CURRENT_INVALID"))
            .ShouldBe([("endCurrent.membershipId", "PLAYER_MEMBERSHIP_END_CURRENT_INVALID")]);
    }

    // D7 under WARN: a taken number needs shirtNumberReviewed; a free one doesn't.
    [Fact]
    public async Task Under_WARN_a_taken_number_needs_review_and_is_then_shared()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await kmsa.UsePolicyAsync(App.Services, "ONE_PER_VARIANT", "WARN");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var peter = await SavePlayerAsync(App.Services, kmsa.TenantId, new PersonBiodata("Peter", "Ochieng", MiddleName: "Okot"));
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        var holder = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9" });

        using var unreviewed = await kmsa.Client.PostAsJsonAsync(MembershipsPath(swifts.Id), new { personId = peter.Id, shirtNumber = "9" }, Ct);
        var shared = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = peter.Id, shirtNumber = "9", shirtNumberReviewed = true });
        var free = await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id, shirtNumber = "15", shirtNumberReviewed = true });
        using var reviewedWithoutNumber = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(swifts.Id), new { personId = denis.Id, shirtNumberReviewed = true }, Ct);

        var problem = await unreviewed.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED");
        Fields(problem).ShouldBe([("shirtNumber", "PLAYER_MEMBERSHIP_SHIRT_NUMBER_REVIEW_REQUIRED")]);
        (problem.GetProperty("heldBy").GetProperty("membershipId").GetGuid(), problem.GetProperty("heldBy").GetProperty("displayName").GetString())
            .ShouldBe((holder.GetProperty("id").GetGuid(), "John Ssekandi"));
        shared.GetProperty("shirtNumber").GetString().ShouldBe("9");
        free.GetProperty("shirtNumber").GetString().ShouldBe("15");
        await reviewedWithoutNumber.ShouldBeProblemAsync(HttpStatusCode.BadRequest, "VALIDATION_INVALID_REQUEST");
    }

    // D7 under REFUSE (the default): shirtNumberReviewed changes nothing.
    [Fact]
    public async Task Under_REFUSE_a_review_doesnt_free_a_taken_number()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9" });

        using var reviewed = await kmsa.Client.PostAsJsonAsync(
            MembershipsPath(swifts.Id), new { personId = denis.Id, shirtNumber = "9", shirtNumberReviewed = true }, Ct);

        var problem = await reviewed.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_SHIRT_NUMBER_TAKEN");
        problem.GetProperty("heldBy").GetProperty("displayName").GetString().ShouldBe("John Ssekandi");
    }

    // D11: a stricter rule applies to later requests only; memberships recorded before stay.
    [Fact]
    public async Task A_stricter_rule_keeps_the_memberships_recorded_before_it()
    {
        await using var kmsa = await MembershipTenant.CreateAsync(App, "kmsa", IdentityRoles.Registrar);
        await kmsa.UsePolicyAsync(App.Services, "ANY", "WARN");
        var swifts = await SaveTeamAsync(App.Services, kmsa.TenantId, "Ntinda Swifts FC");
        var harriers = await SaveTeamAsync(App.Services, kmsa.TenantId, "Kansanga Harriers FC");
        var john = await SavePlayerAsync(App.Services, kmsa.TenantId, JohnSsekandi);
        var denis = await SavePlayerAsync(App.Services, kmsa.TenantId, DenisOpoka);
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = john.Id, shirtNumber = "9" });
        await AddPlayerAsync(kmsa.Client, harriers.Id, new { personId = john.Id });
        await AddPlayerAsync(kmsa.Client, swifts.Id, new { personId = denis.Id, shirtNumber = "9", shirtNumberReviewed = true });

        await kmsa.UsePolicyAsync(App.Services, "ONE_PER_VARIANT", "REFUSE");
        using var list = await kmsa.Client.GetAsync(MembershipsPath(swifts.Id), Ct);
        using var elsewhere = await kmsa.Client.PostAsJsonAsync(MembershipsPath(harriers.Id), new { personId = denis.Id }, Ct);

        (await list.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("items").GetArrayLength().ShouldBe(2);
        (await StoredMembershipsAsync(App.Services, kmsa.TenantId)).Count.ShouldBe(3);
        await elsewhere.ShouldBeProblemAsync(HttpStatusCode.Conflict, "PLAYER_MEMBERSHIP_CONFLICT");
    }

    private static (string?, string?, uint) Rules(JsonElement policy) =>
        (policy.GetProperty("membershipConcurrency").GetString(), policy.GetProperty("shirtNumberClash").GetString(),
            policy.GetProperty("version").GetUInt32());

    private static async Task<JsonElement> PutAsync(HttpClient client, object body)
    {
        using var response = await client.PutAsJsonAsync(TeamPolicyPath, body, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        response.Headers.ETag.ShouldNotBeNull();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
