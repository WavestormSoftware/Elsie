namespace Elsie.RateLimiting;

/// <summary>
/// A named rate-limit policy: one store (fixed window, sliding window or token bucket) plus the
/// partition key selector. Configure with <see cref="FixedWindow"/>, <see cref="SlidingWindow"/>
/// or <see cref="TokenBucket"/>, then reference the policy from an endpoint with
/// <c>RequireRateLimiting("name")</c> / <c>RateLimit("name")</c>.
/// </summary>
public sealed class ElsieRateLimitingPolicy
{
    internal IRateLimitStore? Store { get; private set; }

    internal Func<ElsieContext, string> PartitionKey { get; private set; } = ElsieRateLimit.DefaultPartitionKey;

    /// <summary>Fixed window: at most <paramref name="permitLimit"/> requests per <paramref name="window"/>.</summary>
    public ElsieRateLimitingPolicy FixedWindow(
        int permitLimit,
        TimeSpan window,
        Func<ElsieContext, string>? partitionKey = null,
        TimeProvider? timeProvider = null,
        int maxPartitions = 10_000,
        IRateLimitStore? store = null)
    {
        Validate(permitLimit, window, maxPartitions);
        Store = store ?? new FixedWindowStore(permitLimit, window, timeProvider ?? TimeProvider.System, maxPartitions);
        PartitionKey = partitionKey ?? ElsieRateLimit.DefaultPartitionKey;
        return this;
    }

    /// <summary>Sliding window: at most <paramref name="permitLimit"/> requests in any trailing window.</summary>
    public ElsieRateLimitingPolicy SlidingWindow(
        int permitLimit,
        TimeSpan window,
        Func<ElsieContext, string>? partitionKey = null,
        TimeProvider? timeProvider = null,
        int maxPartitions = 10_000,
        IRateLimitStore? store = null)
    {
        Validate(permitLimit, window, maxPartitions);
        Store = store ?? new SlidingWindowStore(permitLimit, window, timeProvider ?? TimeProvider.System, maxPartitions);
        PartitionKey = partitionKey ?? ElsieRateLimit.DefaultPartitionKey;
        return this;
    }

    /// <summary>Token bucket: burst up to <paramref name="capacity"/>, refill at <paramref name="tokensPerSecond"/>.</summary>
    public ElsieRateLimitingPolicy TokenBucket(
        int capacity,
        double tokensPerSecond,
        Func<ElsieContext, string>? partitionKey = null,
        TimeProvider? timeProvider = null,
        int maxPartitions = 10_000,
        IRateLimitStore? store = null)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 1.");
        }

        if (tokensPerSecond <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tokensPerSecond), "Tokens per second must be positive.");
        }

        if (maxPartitions < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPartitions), "Max partitions must be at least 1.");
        }

        Store = store
            ?? new TokenBucketStore(capacity, tokensPerSecond, timeProvider ?? TimeProvider.System, maxPartitions);
        PartitionKey = partitionKey ?? ElsieRateLimit.DefaultPartitionKey;
        return this;
    }

    private static void Validate(int permitLimit, TimeSpan window, int maxPartitions)
    {
        if (permitLimit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(permitLimit), "Permit limit must be at least 1.");
        }

        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "Window must be positive.");
        }

        if (maxPartitions < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPartitions), "Max partitions must be at least 1.");
        }
    }
}

/// <summary>Named rate-limiting policies applied by <see cref="ElsieRateLimitingMiddleware"/>.</summary>
public sealed class ElsieRateLimitingOptions
{
    /// <summary>Gets or sets the default policy name.</summary>
    public const string DefaultPolicyName = "Default";

    private readonly Dictionary<string, ElsieRateLimitingPolicy> _policies = new(StringComparer.Ordinal);

    /// <summary>Policy name used when an endpoint says <c>RequireRateLimiting()</c> without a name.</summary>
    public string DefaultPolicy { get; set; } = DefaultPolicyName;

    /// <summary>Configure the policy applied to endpoints with no rate-limit metadata (<c>Default</c>).</summary>
    public ElsieRateLimitingOptions AddDefaultPolicy(Action<ElsieRateLimitingPolicy> configure) =>
        AddPolicy(DefaultPolicyName, configure);

    /// <summary>Add or replace a named policy.</summary>
    public ElsieRateLimitingOptions AddPolicy(string name, Action<ElsieRateLimitingPolicy> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);

        var policy = new ElsieRateLimitingPolicy();
        configure(policy);
        if (policy.Store is null)
        {
            throw new InvalidOperationException(
                $"Rate-limiting policy '{name}' has no limit configured. Call FixedWindow, SlidingWindow or TokenBucket.");
        }

        _policies[name] = policy;
        return this;
    }

    /// <summary>Tries to get policy.</summary>
    public bool TryGetPolicy(string name, out ElsieRateLimitingPolicy policy) =>
        _policies.TryGetValue(name, out policy!);
}
