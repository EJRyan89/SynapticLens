using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace SynapticLens.Api.Tests.Common;

/// <summary>
/// The real API apphost, running as a child of the test process with its standard input held open.
/// </summary>
/// <remarks>
/// The test process stands in for Electron: it holds the API's stdin, reads the startup handshake from its stdout,
/// and can end the API's life by closing that stdin. Whatever happens, <see cref="DisposeAsync"/> kills the whole
/// process tree, because an API left running is the bug these tests exist to catch and a failing test must not
/// reproduce it.
/// </remarks>
internal sealed class SpawnedApi : IAsyncDisposable
{
    #region Non-Public Data Members

    // A cold start of an apphost the machine has not run yet is the slow case.
    private static readonly TimeSpan HandshakeBound = TimeSpan.FromSeconds(60);

    private const string TokenPrefix = "SYNAPTICLENS_TOKEN ";
    private const string ListeningPrefix = "SYNAPTICLENS_LISTENING ";

    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private readonly TaskCompletionSource _handshake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _token;
    private int _port;

    #endregion

    #region Non-Public Properties/Methods

    private SpawnedApi(Process process)
        => _process = process;

    // The apphost's file name is the platform's: the ProjectReference copies it beside the test assembly.
    private static string ApphostPath()
        => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "SynapticLens.Api.exe" : "SynapticLens.Api");

    private void OnLine(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_output)
        {
            _output.AppendLine(line);
        }

        if (line.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            _token = line[TokenPrefix.Length..];
        }
        else if (line.StartsWith(ListeningPrefix, StringComparison.Ordinal))
        {
            _port = int.Parse(line[ListeningPrefix.Length..], CultureInfo.InvariantCulture);
            _handshake.TrySetResult();
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Everything the process has written so far, for a failure message.
    /// </summary>
    public string Output
    {
        get
        {
            lock (_output)
            {
                return _output.ToString();
            }
        }
    }

    /// <summary>
    /// Starts the apphost and waits for both handshake lines.
    /// </summary>
    /// <returns>The running API.</returns>
    public static async Task<SpawnedApi> StartAsync()
    {
        ProcessStartInfo info = new(ApphostPath())
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        Process process = new() { StartInfo = info };
        SpawnedApi api = new(process);
        process.OutputDataReceived += (_, e) => api.OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => api.OnLine(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await api._handshake.Task.WaitAsync(HandshakeBound);
        }
        catch (TimeoutException)
        {
            await api.DisposeAsync();
            throw new TimeoutException($"The API printed no handshake within {HandshakeBound}. Output:\n{api.Output}");
        }

        return api;
    }

    /// <summary>
    /// A client for the running API that carries its token.
    /// </summary>
    /// <returns>A client the caller disposes.</returns>
    public HttpClient CreateClient()
    {
        HttpClient client = new()
        {
            BaseAddress = new Uri($"http://127.0.0.1:{_port}"),
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return client;
    }

    /// <summary>
    /// Ends the API's standard input, which is what a parent's death does to it.
    /// </summary>
    public void CloseStandardInput()
        => _process.StandardInput.Close();

    /// <summary>
    /// Waits for the process to exit by itself.
    /// </summary>
    /// <param name="bound">How long it may take.</param>
    /// <returns>The exit code.</returns>
    public async Task<int> WaitForExitAsync(TimeSpan bound)
    {
        try
        {
            await _process.WaitForExitAsync().WaitAsync(bound);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The API was still running {bound} after its stdin ended. Output:\n{Output}");
        }

        return _process.ExitCode;
    }

    /// <summary>
    /// Kills the process tree if it is still running.
    /// </summary>
    /// <returns>A task that completes once the process is gone.</returns>
    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync();
        }

        _process.Dispose();
    }

    #endregion
}
