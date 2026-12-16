using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Elsie.Bench.Contract;
using Elsie.Bench.Load;

var root = Directory.GetCurrentDirectory();
var outputPath = Path.Combine("benchmarks", "results.json");
var frameworkFilter = "all";
var caseFilter = "all";
var loadOptions = new LoadOptions();
var probeOnly = false;

for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {arg}");
    switch (arg)
    {
        case "--root": root = Next(); break;
        case "--output": outputPath = Next(); break;
        case "--framework": frameworkFilter = Next(); break;
        case "--case": caseFilter = Next(); break;
        case "--connections": loadOptions.Connections = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--warmup": loadOptions.WarmupSeconds = double.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--duration": loadOptions.DurationSeconds = double.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--runs": loadOptions.Runs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--probe-only": probeOnly = true; break;
        case "--help":
        case "-h":
            Console.WriteLine("Usage: Elsie.Bench.Runner --root <repo> --framework all|Elsie|MinimalApi|Mvc|FastEndpoints|Carter|GenHttp --case all|plaintext|json|param|query|post-json|header-cookie|json-list --connections 32 --warmup 2 --duration 5 --runs 3 --output benchmarks/results.json [--probe-only]");
            return 0;
        default:
            Console.Error.WriteLine($"Unknown argument: {arg}");
            return 2;
    }
}

root = Path.GetFullPath(root);

var frameworks = new List<FrameworkSpec>
{
    new("Elsie", "Elsie", "benchmarks/Elsie.Bench.App.Elsie/bin/Release/net10.0/Elsie.Bench.App.Elsie.dll"),
    new("MinimalApi", "ASP.NET Core Minimal APIs", "benchmarks/Elsie.Bench.App.MinimalApi/bin/Release/net10.0/Elsie.Bench.App.MinimalApi.dll"),
    new("Mvc", "ASP.NET Core MVC", "benchmarks/Elsie.Bench.App.Mvc/bin/Release/net10.0/Elsie.Bench.App.Mvc.dll"),
    new("FastEndpoints", "FastEndpoints", "benchmarks/Elsie.Bench.App.FastEndpoints/bin/Release/net10.0/Elsie.Bench.App.FastEndpoints.dll"),
    new("Carter", "Carter", "benchmarks/Elsie.Bench.App.Carter/bin/Release/net10.0/Elsie.Bench.App.Carter.dll"),
    new("GenHttp", "GenHTTP", "benchmarks/Elsie.Bench.App.GenHttp/bin/Release/net10.0/Elsie.Bench.App.GenHttp.dll")
};

if (!frameworkFilter.Equals("all", StringComparison.OrdinalIgnoreCase))
{
    frameworks = frameworks.Where(f => f.Name.Equals(frameworkFilter, StringComparison.OrdinalIgnoreCase)).ToList();
    if (frameworks.Count == 0)
    {
        Console.Error.WriteLine($"Unknown framework '{frameworkFilter}'.");
        return 2;
    }
}

var cases = caseFilter.Equals("all", StringComparison.OrdinalIgnoreCase)
    ? BenchCases.All
    : new[] { BenchCases.Find(caseFilter) ?? throw new ArgumentException($"Unknown case '{caseFilter}'.") };

foreach (var framework in frameworks)
{
    var dll = Path.Combine(root, framework.DllPath);
    if (!File.Exists(dll))
    {
        Console.Error.WriteLine($"Missing app assembly: {dll}. Build the benchmark apps in Release first.");
        return 2;
    }
}

var environment = EnvironmentInfo.Collect(root);
var results = frameworks
    .Select(f => new FrameworkResult(f.Name, f.DisplayName, new List<CaseResult>()))
    .ToList();
var canonicalBodies = new Dictionary<string, string>(StringComparer.Ordinal);
var verificationFailures = new List<string>();
var port = 5190;

Console.WriteLine($"Environment: {environment.Machine}, {environment.CpuCount} logical CPU(s), {environment.Os}, .NET {environment.DotNetVersion} (runtime {environment.RuntimeCommit})");
Console.WriteLine($"Config: connections={loadOptions.Connections}, warmup={loadOptions.WarmupSeconds}s, duration={loadOptions.DurationSeconds}s, runs={loadOptions.Runs}");

for (var caseIndex = 0; caseIndex < cases.Length; caseIndex++)
{
    var benchCase = cases[caseIndex];
    var runCount = probeOnly ? 1 : loadOptions.Runs;
    var runsByFramework = frameworks.ToDictionary(f => f.Name, _ => new List<RunMetrics>(runCount));
    var shift = frameworks.Count == 0 ? 0 : Math.Max(1, frameworks.Count / Math.Max(1, runCount));

    // Interleave rounds across frameworks and rotate their positions each round so host-load
    // drift and position bias do not consistently favor one server.
    for (var round = 0; round < runCount; round++)
    {
        var startIndex = frameworks.Count == 0 ? 0 : (caseIndex + round * shift) % frameworks.Count;
        var orderedFrameworks = frameworks.Skip(startIndex).Concat(frameworks.Take(startIndex));
        foreach (var framework in orderedFrameworks)
        {
            var hostLoad = ReadHostLoad();
            Console.WriteLine($"== {framework.Name} / {benchCase.Name} (round {round + 1}/{runCount}, host load {FormatLoad(hostLoad)}) ==");
            port++;
            using var server = ServerProcess.Start(root, framework, port);
            try
            {
                await server.WaitReadyAsync(benchCase, port);
                var probe = await LoadRunner.ProbeAsync("127.0.0.1", port, benchCase);
                if (!ValidateProbe(framework.Name, benchCase, probe, canonicalBodies, verificationFailures))
                {
                    server.ThrowWithLogs("Response verification failed.");
                }

                if (!probeOnly)
                {
                    var options = new LoadOptions
                    {
                        Host = "127.0.0.1",
                        Port = port,
                        Connections = loadOptions.Connections,
                        WarmupSeconds = loadOptions.WarmupSeconds,
                        DurationSeconds = loadOptions.DurationSeconds,
                        Runs = 1,
                        Case = benchCase.Name
                    };
                    var run = await LoadRunner.RunSingleAsync(benchCase, options);
                    runsByFramework[framework.Name].Add(run with
                    {
                        HostLoad1 = hostLoad.Load1,
                        HostLoad5 = hostLoad.Load5,
                        HostLoad15 = hostLoad.Load15
                    });
                }
            }
            finally
            {
                server.Stop();
            }
        }
    }

    if (probeOnly)
    {
        continue;
    }

    foreach (var framework in frameworks)
    {
        var caseResult = LoadRunner.Aggregate(benchCase.Name, runsByFramework[framework.Name]);
        var frameworkResult = results.First(r => r.Name == framework.Name);
        frameworkResult.Cases.Add(caseResult);
        var median = caseResult.Median;
        Console.WriteLine(
            $"{framework.DisplayName,-26} {benchCase.Name,-14} rps={median.Rps,10:F0} p50={median.P50Ms,7:F3}ms p75={median.P75Ms,7:F3}ms p90={median.P90Ms,7:F3}ms p99={median.P99Ms,7:F3}ms errors={median.Errors} verified={caseResult.Verified}");
        if (!caseResult.Verified)
        {
            verificationFailures.Add($"{framework.Name}/{benchCase.Name}: load validation failed: {median.FirstError}");
        }
    }
}

var report = new BenchmarkReport(
    DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
    environment,
    new ConfigInfo(loadOptions.Connections, loadOptions.WarmupSeconds, loadOptions.DurationSeconds, loadOptions.Runs, "workstation concurrent (DOTNET_gcServer=0)", $"one server process at a time; server restarted between every measurement round and case; warmup then one measured run per round; {loadOptions.Runs} interleaved rounds across frameworks with rotating framework positions; median of {loadOptions.Runs} runs; host 1/5/15-minute load average captured before every run; Release builds; logging off; Elsie metrics/tracing/request-id/Vary-Accept disabled; response headers matched to the other apps"),
    results,
    new VerificationInfo(verificationFailures.Count == 0, canonicalBodies, verificationFailures));

var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
{
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
});
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
await File.WriteAllTextAsync(outputPath, json);
Console.WriteLine($"Wrote {outputPath}");

if (verificationFailures.Count > 0)
{
    Console.Error.WriteLine("Verification failures:");
    foreach (var failure in verificationFailures)
    {
        Console.Error.WriteLine("  " + failure);
    }

    return 1;
}

return 0;

static HostLoadSnapshot ReadHostLoad()
{
    try
    {
        if (File.Exists("/proc/loadavg"))
        {
            var parts = File.ReadAllText("/proc/loadavg").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 &&
                double.TryParse(parts[0], CultureInfo.InvariantCulture, out var l1) &&
                double.TryParse(parts[1], CultureInfo.InvariantCulture, out var l5) &&
                double.TryParse(parts[2], CultureInfo.InvariantCulture, out var l15))
            {
                return new HostLoadSnapshot(l1, l5, l15);
            }
        }
    }
    catch (IOException)
    {
    }

    return new HostLoadSnapshot(null, null, null);
}

static string FormatLoad(HostLoadSnapshot load) =>
    load.Load1 is { } l1 && load.Load5 is { } l5 && load.Load15 is { } l15
        ? FormattableString.Invariant($"{l1:F2}/{l5:F2}/{l15:F2}")
        : "n/a";

static bool ValidateProbe(
    string framework,
    BenchCase benchCase,
    ProbeResult probe,
    Dictionary<string, string> canonicalBodies,
    List<string> failures)
{
    var ok = true;
    if (!probe.ExpectedBodyMatches)
    {
        failures.Add($"{framework}/{benchCase.Name}: probe body mismatch: {probe.Body}");
        ok = false;
    }

    if (probe.Status != benchCase.ExpectedStatus)
    {
        failures.Add($"{framework}/{benchCase.Name}: probe status {probe.Status}, expected {benchCase.ExpectedStatus}");
        ok = false;
    }

    if (benchCase.CheckHeaderCookie)
    {
        if (!string.Equals(probe.HeaderValue, BenchData.HeaderValue, StringComparison.Ordinal))
        {
            failures.Add($"{framework}/{benchCase.Name}: probe X-Benchmark='{probe.HeaderValue}'");
            ok = false;
        }

        if (probe.Cookie is null ||
            !probe.Cookie.Contains("bench=1", StringComparison.OrdinalIgnoreCase) ||
            !probe.Cookie.Contains("path=/", StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"{framework}/{benchCase.Name}: probe Set-Cookie='{probe.Cookie}'");
            ok = false;
        }
    }

    if (!canonicalBodies.TryGetValue(benchCase.Name, out var canonical))
    {
        canonicalBodies[benchCase.Name] = probe.Body;
    }
    else if (!string.Equals(canonical, probe.Body, StringComparison.Ordinal))
    {
        failures.Add($"{framework}/{benchCase.Name}: body differs from canonical bytes.");
        ok = false;
    }

    return ok;
}

internal sealed record FrameworkSpec(string Name, string DisplayName, string DllPath);

internal sealed record HostLoadSnapshot(double? Load1, double? Load5, double? Load15);

internal sealed class ServerProcess : IDisposable
{
    private readonly Process _process;
    private readonly List<string> _logs = new();
    private readonly object _logLock = new();
    private bool _stopped;

    private ServerProcess(Process process)
    {
        _process = process;
        _process.OutputDataReceived += (_, e) => AddLog(e.Data);
        _process.ErrorDataReceived += (_, e) => AddLog(e.Data);
    }

    public static ServerProcess Start(string root, FrameworkSpec framework, int port)
    {
        var dll = Path.Combine(root, framework.DllPath);
        var startInfo = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = "\"" + dll + "\"",
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.Environment["BENCH_URL"] = $"http://127.0.0.1:{port}";
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["DOTNET_gcServer"] = "0";
        startInfo.Environment["DOTNET_gcConcurrent"] = "1";
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        startInfo.Environment["Logging__LogLevel__Default"] = "None";

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (!process.Start())
        {
            throw new InvalidOperationException($"Could not start {framework.Name}.");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return new ServerProcess(process);
    }

    private void AddLog(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        lock (_logLock)
        {
            _logs.Add(line);
            if (_logs.Count > 80)
            {
                _logs.RemoveAt(0);
            }
        }
    }

    public async Task WaitReadyAsync(BenchCase benchCase, int port)
    {
        var deadline = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < deadline)
        {
            if (_process.HasExited)
            {
                ThrowWithLogs("Server exited before it became ready.");
            }

            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(100);
            }
        }

        ThrowWithLogs("Server did not listen before the timeout.");
    }

    public void ThrowWithLogs(string message)
    {
        var sb = new StringBuilder(message);
        lock (_logLock)
        {
            if (_logs.Count > 0)
            {
                sb.AppendLine().AppendLine("Server output:");
                foreach (var line in _logs)
                {
                    sb.AppendLine("  " + line);
                }
            }
        }

        throw new InvalidOperationException(sb.ToString());
    }

    public void Stop()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                if (!_process.WaitForExit(5000))
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
        }
        catch
        {
            // best effort
        }
        finally
        {
            _process.Dispose();
        }
    }

    public void Dispose() => Stop();
}

internal static class EnvironmentInfo
{
    public static EnvInfo Collect(string root)
    {
        var os = RuntimeInformation.OSDescription;
        var machine = GetCommand("lscpu", "Model name") ?? Environment.MachineName;
        var cpuCount = Environment.ProcessorCount;
        var dotnetVersion = Environment.Version.ToString();
        var runtimeCommit = GetRuntimeCommit();
        var sdk = GetCommand("dotnet", "--version");
        var gitCommit = GetCommandIn(root, "git", "rev-parse --short HEAD");
        var gitCommitCount = GetCommandIn(root, "git", "rev-list --count HEAD");
        var memory = GetCommand("free", "-h") is { } _ ? GetMemory() : null;
        return new EnvInfo(
            machine,
            cpuCount,
            os,
            RuntimeInformation.OSArchitecture.ToString(),
            dotnetVersion,
            runtimeCommit,
            sdk,
            gitCommit,
            gitCommitCount,
            memory);
    }

    private static string? GetRuntimeCommit()
    {
        var commit = typeof(object).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
        if (!string.IsNullOrEmpty(commit))
        {
            var plus = commit.IndexOf('+');
            if (plus >= 0 && plus + 1 < commit.Length)
            {
                return commit[(plus + 1)..];
            }
        }

        return null;
    }

    private static string? GetMemory()
    {
        var mem = GetCommand("free", "-b");
        if (mem is null) return null;
        foreach (var line in mem.Split('\n'))
        {
            if (line.StartsWith("Mem:", StringComparison.Ordinal))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && long.TryParse(parts[1], out var bytes))
                {
                    return $"{bytes / (1024.0 * 1024.0 * 1024.0):F1} GiB";
                }
            }
        }

        return null;
    }

    private static string? GetCommand(string fileName, params string[] args)
    {
        var output = GetCommandIn(Directory.GetCurrentDirectory(), fileName, args);
        if (output is null) return null;
        if (args.Length == 0) return output;
        if (fileName == "lscpu")
        {
            foreach (var line in output.Split('\n'))
            {
                var idx = line.IndexOf(':');
                if (idx > 0 && line[..idx].Trim().Equals(args[0], StringComparison.OrdinalIgnoreCase))
                {
                    return line[(idx + 1)..].Trim();
                }
            }

            return null;
        }

        return output;
    }

    private static string? GetCommandIn(string cwd, string fileName, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                WorkingDirectory = cwd,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            return output.Trim();
        }
        catch
        {
            return null;
        }
    }
}

internal sealed record FrameworkResult(string Name, string DisplayName, List<CaseResult> Cases);

internal sealed record BenchmarkReport(
    string GeneratedAt,
    EnvInfo Environment,
    ConfigInfo Config,
    IReadOnlyList<FrameworkResult> Frameworks,
    VerificationInfo Verification);

internal sealed record ConfigInfo(
    int Connections,
    double WarmupSeconds,
    double DurationSeconds,
    int Runs,
    string GcMode,
    string Conditions);

internal sealed record VerificationInfo(
    bool Passed,
    Dictionary<string, string> CanonicalBodies,
    IReadOnlyList<string> Failures);

internal sealed record EnvInfo(
    string Machine,
    int CpuCount,
    string Os,
    string Architecture,
    string DotNetVersion,
    string? RuntimeCommit,
    string? SdkVersion,
    string? GitCommit,
    string? GitCommitCount,
    string? Memory);
