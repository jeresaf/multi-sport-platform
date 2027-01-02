using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.Modules.Identity.Infrastructure.Users;

namespace SportsPlatform.IntegrationTests.Identity;

/// <summary>Wrong passwords sent at the same time each count toward the lockout, like ones sent in turn.</summary>
public sealed class ParallelPasswordTests(PostgresFixture fixture) : DatabaseTest(fixture)
{
    private const string _email = "daniel.kato@kmsa.example";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Parallel_wrong_passwords_lock_the_account(bool change)
    {
        var password = TestPasswords.New();
        var id = await AccountTestData.CreateUserAsync(App.Services, _email, password, Ct);
        using var client = App.CreateClient();
        (await client.LoginAsync(_email, password, Ct)).EnsureSuccessStatusCode();

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            using var response = change
                ? await client.ChangePasswordAsync(TestPasswords.New(), TestPasswords.New(), Ct)
                : await client.LoginAsync(_email, TestPasswords.New(), Ct);
            return response.StatusCode;
        }));

        // No 409: it would tell a wrong password from a right one.
        answers.ShouldAllBe(status => status == (change ? HttpStatusCode.BadRequest : HttpStatusCode.Unauthorized));
        await using var scope = App.Services.CreateAsyncScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserManager<User>>().FindByIdAsync(id.ToString())).ShouldNotBeNull();
        user.LockoutEnd.ShouldNotBeNull();
    }
}
