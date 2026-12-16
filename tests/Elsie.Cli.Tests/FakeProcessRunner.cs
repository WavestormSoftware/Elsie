using System.Text;

namespace Elsie.Cli.Tests;

internal sealed class FakeProcessRunner : IProcessRunner
{
    public FakeProcessRunner(FakeRunningProcess process)
    {
        Process = process;
    }

    public FakeRunningProcess Process { get; }

    public List<ProcessRequest> Requests { get; } = [];

    public IRunningProcess Start(ProcessRequest request)
    {
        Requests.Add(request);
        return Process;
    }
}

internal sealed class FakeRunningProcess : IRunningProcess
{
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly string _stdout;
    private readonly string _stderr;

    public FakeRunningProcess(string stdout = "", string stderr = "", int exitCode = 0)
    {
        _stdout = stdout;
        _stderr = stderr;
        StandardOutput = new StringReader(stdout);
        StandardError = new StringReader(stderr);
        if (exitCode != int.MinValue)
        {
            Complete(exitCode);
        }
    }

    public int Id => 1234;

    public bool HasExited { get; private set; }

    public bool Killed { get; private set; }

    public int KillCount { get; private set; }

    public TextReader StandardOutput { get; }

    public TextReader StandardError { get; }

    public void Complete(int exitCode)
    {
        HasExited = true;
        _exit.TrySetResult(exitCode);
    }

    public Task<int> WaitForExitAsync(CancellationToken cancellationToken) =>
        _exit.Task.WaitAsync(cancellationToken);

    public void KillTree()
    {
        Killed = true;
        KillCount++;
        HasExited = true;
        _exit.TrySetResult(143);
    }

    public void Dispose()
    {
        StandardOutput.Dispose();
        StandardError.Dispose();
    }

    public static FakeRunningProcess Running(string stdout = "", string stderr = "")
    {
        var process = new FakeRunningProcess(stdout, stderr, exitCode: int.MinValue);
        return process;
    }
}
