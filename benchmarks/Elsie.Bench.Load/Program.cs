using System.Globalization;
using System.Text.Json;
using Elsie.Bench.Load;

var options = new LoadOptions();
string? output = null;
for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Missing value for {arg}");
    switch (arg)
    {
        case "--host": options.Host = Next(); break;
        case "--port": options.Port = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--connections": options.Connections = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--warmup": options.WarmupSeconds = double.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--duration": options.DurationSeconds = double.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--runs": options.Runs = int.Parse(Next(), CultureInfo.InvariantCulture); break;
        case "--case": options.Case = Next(); break;
        case "--output": output = Next(); break;
        case "--help":
        case "-h":
            Console.WriteLine("Usage: Elsie.Bench.Load --host 127.0.0.1 --port 5000 --case plaintext|all --connections 32 --warmup 2 --duration 5 --runs 3 [--output file.json]");
            return 0;
        default:
            Console.Error.WriteLine($"Unknown argument: {arg}");
            return 2;
    }
}

var cases = options.Case is null || options.Case.Equals("all", StringComparison.OrdinalIgnoreCase)
    ? BenchCases.All
    : new[] { BenchCases.Find(options.Case) ?? throw new ArgumentException($"Unknown case '{options.Case}'.") };

var results = new List<CaseResult>();
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

foreach (var benchCase in cases)
{
    var result = await LoadRunner.RunCaseAsync(benchCase, options, cts.Token);
    results.Add(result);
    Console.WriteLine(
        $"{benchCase.Name,-14} rps={result.Median.Rps,10:F0} p50={result.Median.P50Ms,7:F3}ms p99={result.Median.P99Ms,7:F3}ms errors={result.Median.Errors} verified={result.Verified}");
}

if (output is not null)
{
    await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new LoadReport(results), new JsonSerializerOptions { WriteIndented = true }));
}

return results.All(r => r.Verified) ? 0 : 1;
