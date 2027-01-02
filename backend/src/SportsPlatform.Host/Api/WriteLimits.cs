using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.BuildingBlocks.Tenancy;
using SportsPlatform.Host.Authorization;

namespace SportsPlatform.Host.Api;

/// <summary>Configuration section <c>WriteLimits</c>: how many state-changing requests one instance runs at the same time.</summary>
public sealed class WriteLimitOptions
{
    public const string SectionName = "WriteLimits";

    /// <summary>Of one tenant. Most of them queue on the same tenant lock anyway.</summary>
    public int PerTenant { get; set; } = 8;

    /// <summary>
    /// Of all tenants. Well under the App connection pool: each holds one connection, and the one a lock waits for needs a
    /// second to finish.
    /// </summary>
    public int Total { get; set; } = 32;

    /// <summary>How long a request waits for its turn before it is answered <c>PLATFORM_BUSY</c>.</summary>
    public TimeSpan MaxWait { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Makes state-changing requests wait for their turn before they take a database connection
/// (docs/architecture/data-conventions.md). A command holds its connection while it queues on its tenant's lock, and the
/// command that has the lock needs a second one to read another module: without this, one tenant's burst took every
/// connection, and nobody could finish. A signed-in user's requests outside a tenant (their account) run one at a time, so
/// passwords guessed in parallel can't outrun the lockout.
/// </summary>
public sealed class WriteLimits : IDisposable
{
    private const string _tenantPrefix = "tenant:";

    private readonly PartitionedRateLimiter<string> _owners;
    private readonly ConcurrencyLimiter _total;
    private readonly TimeSpan _maxWait;

    public WriteLimits(IOptions<WriteLimitOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var limits = options.Value;
        _owners = PartitionedRateLimiter.Create<string, string>(owner => RateLimitPartition.GetConcurrencyLimiter(
            owner, key => Limit(key.StartsWith(_tenantPrefix, StringComparison.Ordinal) ? limits.PerTenant : 1)));
        _total = new ConcurrencyLimiter(Limit(limits.Total));
        _maxWait = limits.MaxWait;
    }

    /// <summary>The endpoint filter: runs after the body is read, so a slow upload holds nobody's place.</summary>
    public static ValueTask<object?> FilterAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        return CsrfProtection.IsSafe(context.HttpContext.Request.Method)
            ? next(context)
            : context.HttpContext.RequestServices.GetRequiredService<WriteLimits>().RunAsync(context, next);
    }

    public void Dispose()
    {
        _owners.Dispose();
        _total.Dispose();
    }

    // Waiting costs only memory, and ends after MaxWait.
    private static ConcurrencyLimiterOptions Limit(int permits) =>
        new() { PermitLimit = permits, QueueLimit = 1000, QueueProcessingOrder = QueueProcessingOrder.OldestFirst };

    /// <summary>
    /// Whose turn a request takes: its tenant's, or outside one its user's; null for an anonymous request (sign-in and the
    /// like have their own rate limits).
    /// </summary>
    private static string? OwnerOf(HttpContext httpContext)
    {
        if (httpContext.RequestServices.GetRequiredService<ITenantContext>().TenantId is { } tenant)
        {
            return $"{_tenantPrefix}{tenant}";
        }

        var actor = httpContext.RequestServices.GetRequiredService<ICurrentActor>();
        return actor.Kind == ActorKind.User ? $"user:{actor.ActorId}" : null;
    }

    private async ValueTask<object?> RunAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        if (OwnerOf(httpContext) is not { } owner)
        {
            return await next(context);
        }

        // Real time, not the application's clock: how long a caller waits is no business time.
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(httpContext.RequestAborted);
        waiting.CancelAfter(_maxWait);

        // The owner's turn first, so a tenant's queue takes none of the others' places.
        using var own = await WaitAsync(_owners.AcquireAsync(owner, cancellationToken: waiting.Token), httpContext);
        using var any = own is null ? null : await WaitAsync(_total.AcquireAsync(cancellationToken: waiting.Token), httpContext);
        if (any is null)
        {
            httpContext.Response.Headers.RetryAfter = "5";
            return CommonErrors.Busy.ToProblem();
        }

        return await next(context);
    }

    /// <summary>The place, or null when it didn't come in time or too many wait already.</summary>
    private static async Task<RateLimitLease?> WaitAsync(ValueTask<RateLimitLease> place, HttpContext httpContext)
    {
        try
        {
            var lease = await place;
            if (lease.IsAcquired)
            {
                return lease;
            }

            lease.Dispose();
            return null;
        }
        catch (OperationCanceledException) when (!httpContext.RequestAborted.IsCancellationRequested)
        {
            return null;
        }
    }
}
