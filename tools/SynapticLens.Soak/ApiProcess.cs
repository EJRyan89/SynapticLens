using System.Diagnostics;
using System.Text.RegularExpressions;

namespace SynapticLens.Soak;

/// <summary>
/// The Api, launched the way the Electron shell launches it: started from its build output, its token and port
/// read from the stdout handshake, its stdin a pipe the harness holds, and its whole process tree — workers
/// included — killed on dispose.
/// </summary>
/// <remarks>
/// Both output streams are drained for the life of the process. The handshake arrives on stdout and the Api keeps
/// logging after it; a pipe nobody reads fills, and the next write blocks the Api mid-run, which a soak would then
/// report as the Api stalling under load.
/// <para>
/// Standard input is redirected and never written to, and the harness's end stays open until disposal. The Api
/// stops when its stdin ends, so an inherited one would stop it straight after the handshake whenever the soak ran
/// from a non-interactive shell, whose stdin has already ended. Holding the pipe also means a harness that dies by
/// any road takes its Api with it, as a dead Electron shell does: the operating system closes the harness's end.
/// </para>
/// </remarks>
internal sealed partial class ApiProcess : IAsyncDisposable
{
    #region Non-Public Data Members

    private readonly TaskCompletionSource<string> _token = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<int> _port = new(TaskCreationOptions.RunContinuationsAsynchronously);

    #endregion

    #region Non-Public Properties/Methods

    [GeneratedRegex(@"^SYNAPTICLENS_TOKEN (\S+)")]
    private static partial Regex TokenLine();

    [GeneratedRegex(@"^SYNAPTICLENS_LISTENING (\d+)")]
    private static partial Regex PortLine();

    private ApiProcess(Process process)
    {
        Process = process;
        Process.OutputDataReceived += (_, e) => OnLine(e.Data);
        Process.ErrorDataReceived += (_, _) => { };
        Process.Exited += (_, _) =>
        {
            _token.TrySetException(new InvalidOperationException("The Api exited before its handshake."));
            _port.TrySetException(new InvalidOperationException("The Api exited before its handshake."));
        };
    }

    private void OnLine(string? line)
    {
        if (line is null)
        {
            return;
        }

        if (TokenLine().Match(line) is { Success: true } token)
        {
            _token.TrySetResult(token.Groups[1].Value);
        }
        else if (PortLine().Match(line) is { Success: true } port)
        {
            _port.TrySetResult(int.Parse(port.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// The Api's apphost in the most recently built configuration, found by walking up to the solution.
    /// </summary>
    private static string LocateApi()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SynapticLens.slnx")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            throw new InvalidOperationException("Could not find the repository root; pass --api.");
        }

        string exe = OperatingSystem.IsWindows() ? "SynapticLens.Api.exe" : "SynapticLens.Api";
        return new[] { "Release", "Debug" }
            .Select(c => Path.Combine(dir.FullName, "src", "SynapticLens.Api", "bin", c, "net10.0", exe))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("No built Api found; run dotnet build SynapticLens.slnx, or pass --api.");
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The Api's own process, for sampling its memory.
    /// </summary>
    public Process Process { get; }

    public DateTime StartedAt { get; private set; }

    public string Token { get; private set; } = string.Empty;

    public int Port { get; private set; }

    /// <summary>
    /// Starts the Api and waits for both halves of its handshake.
    /// </summary>
    public static async Task<ApiProcess> StartAsync(string? path, CancellationToken ct)
    {
        string api = path ?? LocateApi();
        ProcessStartInfo info = new(api)
        {
            WorkingDirectory = Path.GetDirectoryName(api),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        ApiProcess started = new(new Process { StartInfo = info, EnableRaisingEvents = true });
        started.Process.Start();
        started.StartedAt = started.Process.StartTime;
        started.Process.BeginOutputReadLine();
        started.Process.BeginErrorReadLine();

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        started.Token = await started._token.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        started.Port = await started._port.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        return started;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Disposing the process is what closes the harness's end of the Api's stdin, so it stays open until here.
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        try
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit(10_000);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone between the check and the kill.
        }

        Process.Dispose();
        return ValueTask.CompletedTask;
    }

    #endregion
}
