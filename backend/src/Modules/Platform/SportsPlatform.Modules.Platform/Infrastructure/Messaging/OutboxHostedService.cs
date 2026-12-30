using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SportsPlatform.BuildingBlocks.Persistence.Messaging;

namespace SportsPlatform.Modules.Platform.Infrastructure.Messaging;

/// <summary>
/// Polls every module's outbox (docs/architecture/events-and-jobs.md), each on its own, so a consumer that is slow for one
/// module (an email the mail server doesn't take) holds up no other; off when <c>Outbox:Enabled</c> is false.
/// </summary>
internal sealed partial class OutboxHostedService(
    OutboxProcessor processor, IOptions<OutboxOptions> options, TimeProvider timeProvider, ILogger<OutboxHostedService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        await Task.WhenAll(processor.Modules.Select(module => PollAsync(module, stoppingToken)));
    }

    private async Task PollAsync(string module, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PollInterval, timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                // Drain: a full batch, or an aggregate's next message unblocked by this one, needn't wait a tick.
                while (await processor.ProcessModuleOnceAsync(module, stoppingToken) > 0)
                {
                }
            }
#pragma warning disable CA1031 // A database outage must not stop the host; the next tick tries again.
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogPollFailed(exception, module);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox poll of schema {Schema} failed; retrying on the next tick")]
    private partial void LogPollFailed(Exception exception, string schema);
}
