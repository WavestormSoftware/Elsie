using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Elsie.Bench.Load;

public static class LoadRunner
{
    public static async Task<CaseResult> RunCaseAsync(BenchCase c, LoadOptions options, CancellationToken ct = default)
    {
        Validate(options);
        var runs = new List<RunMetrics>(options.Runs);
        for (var r = 0; r < options.Runs; r++)
        {
            runs.Add(await RunSingleAsync(c, options, ct).ConfigureAwait(false));
        }

        return Aggregate(c.Name, runs);
    }

    /// <summary>Run one warmup + measurement pass (one connection set, one server process).</summary>
    public static Task<RunMetrics> RunSingleAsync(BenchCase c, LoadOptions options, CancellationToken ct = default)
    {
        Validate(options);
        return RunOnceAsync(c, options, ct);
    }

    /// <summary>Combine runs into the median case result and verification flag.</summary>
    public static CaseResult Aggregate(string caseName, IReadOnlyList<RunMetrics> runs)
    {
        if (runs.Count == 0)
        {
            throw new ArgumentException("At least one run is required.", nameof(runs));
        }

        var median = new RunMetrics(
            (long)Math.Round(Median(runs.Select(x => (double)x.Requests))),
            (long)Math.Round(Median(runs.Select(x => (double)x.Errors))),
            Median(runs.Select(x => x.ElapsedSeconds)),
            Median(runs.Select(x => x.Rps)),
            Median(runs.Select(x => x.P50Ms)),
            Median(runs.Select(x => x.P75Ms)),
            Median(runs.Select(x => x.P90Ms)),
            Median(runs.Select(x => x.P99Ms)),
            runs.Select(x => x.FirstError).FirstOrDefault(x => x is not null));

        var verified = runs.All(x => x.Errors == 0 && x.Requests > 0);
        return new CaseResult(caseName, runs.ToList(), median, verified);
    }

    private static void Validate(LoadOptions options)
    {
        if (options.Connections < 1) throw new ArgumentOutOfRangeException(nameof(options), "Connections must be >= 1.");
        if (options.Runs < 1) throw new ArgumentOutOfRangeException(nameof(options), "Runs must be >= 1.");
        if (options.WarmupSeconds < 0) throw new ArgumentOutOfRangeException(nameof(options), "WarmupSeconds must be >= 0.");
        if (options.DurationSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(options), "DurationSeconds must be > 0.");
    }

    private static async Task<RunMetrics> RunOnceAsync(BenchCase c, LoadOptions options, CancellationToken ct)
    {
        var connections = new HttpConnection[options.Connections];
        try
        {
            for (var i = 0; i < connections.Length; i++)
            {
                connections[i] = await HttpConnection.ConnectAsync(options.Host, options.Port, ct).ConfigureAwait(false);
            }

            var request = BuildRequest(c, options.Host, options.Port);

            if (options.WarmupSeconds > 0)
            {
                _ = await RunPhaseAsync(connections, request, c, options, TimeSpan.FromSeconds(options.WarmupSeconds), collect: false, ct)
                    .ConfigureAwait(false);
            }

            return await RunPhaseAsync(connections, request, c, options, TimeSpan.FromSeconds(options.DurationSeconds), collect: true, ct)
                .ConfigureAwait(false);
        }
        finally
        {
            foreach (var conn in connections)
            {
                if (conn is not null)
                {
                    await conn.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task<RunMetrics> RunPhaseAsync(
        HttpConnection[] connections,
        byte[] request,
        BenchCase c,
        LoadOptions options,
        TimeSpan duration,
        bool collect,
        CancellationToken ct)
    {
        // Connections are already established. The warmup phase exercised them before this timer starts.
        var start = Stopwatch.GetTimestamp();
        var end = start + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = phaseCts.Token;

        long totalRequests = 0;
        long totalErrors = 0;
        string? firstError = null;
        var errorLock = new object();
        var sampleLists = new List<long>?[connections.Length];

        var tasks = new Task[connections.Length];
        for (var i = 0; i < connections.Length; i++)
        {
            var index = i;
            tasks[i] = Task.Run(async () =>
            {
                var conn = connections[index];
                List<long>? samples = collect ? new List<long>(64 * 1024) : null;
                var localRequests = 0L;
                var localErrors = 0L;
                try
                {
                    while (Stopwatch.GetTimestamp() < end)
                    {
                        var reqStart = Stopwatch.GetTimestamp();
                        ResponseCheck check;
                        try
                        {
                            if (conn.Closed)
                            {
                                await conn.ReconnectAsync(options.Host, options.Port, token).ConfigureAwait(false);
                            }

                            check = await conn.SendAndValidateAsync(request, c, token).ConfigureAwait(false);
                        }
                        catch (ConnectionClosedException)
                        {
                            await conn.ReconnectAsync(options.Host, options.Port, token).ConfigureAwait(false);
                            check = await conn.SendAndValidateAsync(request, c, token).ConfigureAwait(false);
                        }

                        var elapsed = Stopwatch.GetTimestamp() - reqStart;
                        localRequests++;
                        if (check.Valid)
                        {
                            samples?.Add(elapsed);
                        }
                        else
                        {
                            localErrors++;
                            if (firstError is null)
                            {
                                lock (errorLock)
                                {
                                    firstError ??= check.Error ?? "Response validation failed.";
                                }
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // Deadline cancellation after the phase ends.
                }
                catch (Exception ex) when (ex is SocketException or IOException or ConnectionClosedException or ObjectDisposedException)
                {
                    localErrors++;
                    if (firstError is null)
                    {
                        lock (errorLock)
                        {
                            firstError ??= ex.GetType().Name + ": " + ex.Message;
                        }
                    }
                }

                Interlocked.Add(ref totalRequests, localRequests);
                Interlocked.Add(ref totalErrors, localErrors);
                if (collect)
                {
                    sampleLists[index] = samples;
                }
            }, CancellationToken.None);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        var elapsedSeconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        if (elapsedSeconds <= 0)
        {
            elapsedSeconds = double.Epsilon;
        }

        var validRequests = Math.Max(0, totalRequests - totalErrors);
        var rps = validRequests / elapsedSeconds;
        var allSamples = new List<long>();
        if (collect)
        {
            foreach (var list in sampleLists)
            {
                if (list is not null)
                {
                    allSamples.AddRange(list);
                }
            }
        }

        var percentiles = ComputePercentiles(allSamples);
        return new RunMetrics(
            totalRequests,
            totalErrors,
            elapsedSeconds,
            rps,
            percentiles.P50,
            percentiles.P75,
            percentiles.P90,
            percentiles.P99,
            firstError);
    }

    private static byte[] BuildRequest(BenchCase c, string host, int port)
    {
        var sb = new StringBuilder(256);
        sb.Append(c.Method).Append(' ').Append(c.Path).Append(" HTTP/1.1\r\n");
        sb.Append("Host: ").Append(host).Append(':').Append(port.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        sb.Append("Connection: keep-alive\r\n");
        sb.Append("Accept: */*\r\n");
        sb.Append("Accept-Encoding: identity\r\n");
        sb.Append("User-Agent: elsie-bench-load/1.0\r\n");
        if (c.RequestBody is not null)
        {
            var bodyBytes = Encoding.UTF8.GetBytes(c.RequestBody);
            sb.Append("Content-Type: ").Append(c.RequestContentType ?? "application/json").Append("\r\n");
            sb.Append("Content-Length: ").Append(bodyBytes.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("\r\n");
            var head = Encoding.ASCII.GetBytes(sb.ToString());
            var bytes = new byte[head.Length + bodyBytes.Length];
            head.CopyTo(bytes, 0);
            bodyBytes.CopyTo(bytes, head.Length);
            return bytes;
        }

        sb.Append("\r\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static (double P50, double P75, double P90, double P99) ComputePercentiles(List<long> samples)
    {
        if (samples.Count == 0)
        {
            return (0, 0, 0, 0);
        }

        samples.Sort();
        return (
            ToMs(Percentile(samples, 50)),
            ToMs(Percentile(samples, 75)),
            ToMs(Percentile(samples, 90)),
            ToMs(Percentile(samples, 99)));
    }

    private static long Percentile(List<long> sorted, double percentile)
    {
        var rank = (int)Math.Ceiling(percentile / 100.0 * sorted.Count) - 1;
        if (rank < 0)
        {
            rank = 0;
        }

        if (rank >= sorted.Count)
        {
            rank = sorted.Count - 1;
        }

        return sorted[rank];
    }

    private static double ToMs(long ticks) =>
        ticks * 1000.0 / Stopwatch.Frequency;

    private static double Median(IEnumerable<double> values)
    {
        var list = values.ToList();
        if (list.Count == 0)
        {
            return 0;
        }

        list.Sort();
        var mid = list.Count / 2;
        return list.Count % 2 == 1 ? list[mid] : (list[mid - 1] + list[mid]) / 2.0;
    }

    /// <summary>One raw request used to compare byte-for-byte bodies across framework apps.</summary>
    public static async Task<ProbeResult> ProbeAsync(string host, int port, BenchCase c, CancellationToken ct = default)
    {
        using var http = new System.Net.Http.HttpClient(new System.Net.Http.SocketsHttpHandler
        {
            UseCookies = false,
            AutomaticDecompression = System.Net.DecompressionMethods.None
        })
        {
            BaseAddress = new Uri($"http://{host}:{port}/"),
            Timeout = TimeSpan.FromSeconds(10)
        };

        using var request = new System.Net.Http.HttpRequestMessage(
            new System.Net.Http.HttpMethod(c.Method),
            c.Path.TrimStart('/'));
        if (c.RequestBody is not null)
        {
            request.Content = new System.Net.Http.StringContent(
                c.RequestBody,
                Encoding.UTF8,
                c.RequestContentType ?? "application/json");
        }

        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var text = Encoding.UTF8.GetString(bytes);
        string? headerValue = null;
        if (response.Headers.TryGetValues("X-Benchmark", out var headerValues))
        {
            headerValue = headerValues.FirstOrDefault();
        }

        string? cookie = null;
        if (response.Headers.TryGetValues("Set-Cookie", out var cookieValues))
        {
            cookie = cookieValues.FirstOrDefault();
        }

        return new ProbeResult(
            c.Name,
            (int)response.StatusCode,
            text,
            response.Content.Headers.ContentType?.ToString(),
            headerValue,
            cookie,
            bytes.AsSpan().SequenceEqual(c.ExpectedBody));
    }
}
