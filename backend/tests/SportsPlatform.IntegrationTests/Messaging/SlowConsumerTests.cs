using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;
using SportsPlatform.IntegrationTests.Identity;
using SportsPlatform.IntegrationTests.Infrastructure;
using SportsPlatform.IntegrationTests.MatchOperations;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.Platform.Contracts.Email;
using static SportsPlatform.IntegrationTests.Competitions.EditionRequests;

namespace SportsPlatform.IntegrationTests.Messaging;

/// <summary>A mail server that hangs holds up neither the other modules' events nor, for long, its own module's batch.</summary>
public sealed class SlowConsumerTests(PostgresFixture fixture) : FixturesTest(fixture)
{
    [Fact]
    public async Task A_cancelled_edition_reaches_its_fixtures_while_the_mail_server_hangs()
    {
        var setup = await PublishedAsync(entrants: 2);
        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        await ForgetPasswordsAsync("daniel.kato@kmsa.example");
        await CancelEditionAsync(setup.Owner, setup.League, setup.Edition, "Not held this year");
        var mail = new HangingSender();
        await using var app = App.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            Use(services, mail);
            services.PostConfigure<OutboxOptions>(options => options.Enabled = true);
        }));
        _ = app.Services;

        try
        {
            await UntilAsync(() => Task.FromResult(mail.Reached.Task.IsCompleted));
            await UntilAsync(async () => (await ContestsAsync(setup.Tenant)).All(c => c.Status == ContestStatus.Cancelled));
        }
        finally
        {
            mail.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task A_batch_that_takes_too_long_leaves_the_rest_for_the_next_one()
    {
        await ForgetPasswordsAsync("daniel.kato@kmsa.example", "grace.nakato@kmsa.example", "sarah.namuli@kmsa.example");
        var mail = new SlowSender(() => App.Clock.Advance(TimeSpan.FromSeconds(6)));
        await using var app = App.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => Use(services, mail)));
        var processor = app.Services.GetRequiredService<OutboxProcessor>();

        // The batch holds the requests' audit entries too. Two emails take 12 of the 10 seconds it has.
        await processor.ProcessModuleOnceAsync("identity", Ct);
        mail.Sent.ShouldBe(2);
        await processor.ProcessModuleOnceAsync("identity", Ct);
        mail.Sent.ShouldBe(3);
    }

    private static void Use(IServiceCollection services, IEmailSender sender)
    {
        services.RemoveAll<IEmailSender>();
        services.AddSingleton(sender);
    }

    private async Task ForgetPasswordsAsync(params string[] emails)
    {
        foreach (var email in emails)
        {
            await AccountTestData.CreateUserAsync(App.Services, email, TestPasswords.New(), Ct);
        }

        await AccountTestData.DeliverOutboxAsync(App.Services, Ct);
        using var anonymous = App.CreateClient();
        foreach (var email in emails)
        {
            using var response = await anonymous.ForgotPasswordAsync(email, Ct);
            response.EnsureSuccessStatusCode();
        }
    }

    // The hosted service's timers run on the test's clock.
    private async Task UntilAsync(Func<Task<bool>> condition)
    {
        for (var i = 0; !await condition(); i++)
        {
            i.ShouldBeLessThan(200, "It didn't happen within 20 seconds.");
            App.Clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(100, Ct);
        }
    }

    private sealed class HangingSender : IEmailSender
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Reached.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class SlowSender(Action wait) : IEmailSender
    {
        public int Sent { get; private set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            wait();
            Sent++;
            return Task.CompletedTask;
        }
    }
}
