using System.ComponentModel;
using System.Diagnostics;

namespace Elsie.Cli;

internal sealed record ProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string?> Environment);

internal interface IRunningProcess : IDisposable
{
    int Id { get; }

    bool HasExited { get; }

    TextReader StandardOutput { get; }

    TextReader StandardError { get; }

    Task<int> WaitForExitAsync(CancellationToken cancellationToken);

    void KillTree();
}

internal interface IProcessRunner
{
    IRunningProcess Start(ProcessRequest request);
}

internal sealed class SystemProcessRunner : IProcessRunner
{
    public IRunningProcess Start(ProcessRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            WorkingDirectory = request.WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in request.Environment)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(key);
            }
            else
            {
                startInfo.Environment[key] = value;
            }
        }

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start '{request.FileName}'.");
        return new SystemRunningProcess(process);
    }

    private sealed class SystemRunningProcess : IRunningProcess
    {
        private readonly Process _process;

        public SystemRunningProcess(Process process)
        {
            _process = process;
        }

        public int Id => _process.Id;

        public bool HasExited => _process.HasExited;

        public TextReader StandardOutput => _process.StandardOutput;

        public TextReader StandardError => _process.StandardError;

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return _process.ExitCode;
        }

        public void KillTree()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (NotSupportedException)
            {
            }
            catch (Win32Exception)
            {
            }
        }

        public void Dispose() => _process.Dispose();
    }
}
