using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Streaming;

/// <summary>
/// Control command written to a worker's stdin after the start command.
/// </summary>
public sealed record WorkerControl(string Cmd); // "pause" | "resume" | "stop"

/// <summary>
/// Out-of-process run unit: spawns a worker subprocess, writes the start command to its stdin, and
/// relays the worker's stdout JSON events as <see cref="IStreamRunnable"/> events. Protocol-agnostic —
/// the worker builds the HL7 codec from the supplied <see cref="TransportOptions"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every run ends in exactly one outcome.</b> A <c>complete</c> line, an <c>error</c> line, a stop, or the
/// worker going away without saying which — a runtime that is missing, a kill, an out-of-memory exit, a throw
/// outside the worker's own catch. The last is the one nothing else reports, so the host watches the process
/// itself and raises <see cref="Errored"/> for an exit that no outcome preceded, with what the worker wrote to
/// stderr as the reason. One latch decides which outcome won, so a stopped worker's clean exit is not taken for
/// a crash and a crash after <c>complete</c> is not reported twice.
/// </para>
/// <para>
/// <b>Both output streams are read for the whole life of the process.</b> A redirected pipe nobody reads fills,
/// and the worker's next write to it blocks — a chatty worker would stop sending with nothing to say why.
/// </para>
/// </remarks>
public sealed class WorkerHost : IStreamRunnable
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// How much of the worker's stderr is kept for the failure reason: its end, where a crash says why.
    /// </summary>
    private const int StderrTailChars = 4096;

    /// <summary>
    /// How long, once the worker has exited, its pipes are given to reach end of stream. They close with the
    /// process unless something it started still holds them, and that must not hold the report back.
    /// </summary>
    private static readonly TimeSpan DrainGrace = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long disposing waits for the exit to have been dealt with before releasing the process.
    /// </summary>
    private static readonly TimeSpan SupervisionGrace = TimeSpan.FromSeconds(5);

    private readonly string _fileName;
    private readonly IReadOnlyList<string> _args;
    private readonly SendSchedule _schedule;
    private readonly TransportOptions _transport;
    private readonly int _loopCount;
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Process? _proc;
    private Task? _supervision;
    private volatile ExecutorState _state = ExecutorState.Idle;

    /// <summary>
    /// 0 until the run has an outcome, then 1. Whoever moves it first reports; everyone after stays quiet.
    /// </summary>
    private int _settled;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Claims the run's one outcome.
    /// </summary>
    /// <returns>True for the first caller only.</returns>
    private bool TrySettle()
        => Interlocked.Exchange(ref _settled, 1) == 0;

    private void Fail(Exception failure)
    {
        if (TrySettle())
        {
            _state = ExecutorState.Stopped;
            Errored?.Invoke(failure);
        }
    }

    private async Task ReadStdoutAsync(Process proc)
    {
        try
        {
            string? line;
            while ((line = await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                WorkerEvent? workerEvent;
                try
                {
                    workerEvent = JsonSerializer.Deserialize<WorkerEvent>(line, Json);
                }
                catch
                {
                    continue;
                }
                if (workerEvent is null)
                {
                    continue;
                }

                switch (workerEvent.Type)
                {
                    case "listening":
                        Listening?.Invoke(workerEvent.BoundPort ?? 0);
                        break;
                    case "sent":
                        Sent?.Invoke(new SentNotification(
                            workerEvent.SourceIndex ?? 0, workerEvent.LoopNumber ?? 0,
                            workerEvent.SentAtUtc ?? DateTimeOffset.UtcNow, workerEvent.ByteLength ?? 0,
                            Enum.TryParse(workerEvent.Ack, out AckCode ack) ? ack : AckCode.NoAck,
                            workerEvent.RawResponseBase64 is null ? null : Convert.FromBase64String(workerEvent.RawResponseBase64),
                            workerEvent.SendIdentifier));
                        break;
                    case "looped":
                        Looped?.Invoke(workerEvent.LoopNumber ?? 0);
                        break;
                    case "complete":
                        if (TrySettle())
                        {
                            _state = ExecutorState.Complete;
                            Completed?.Invoke();
                        }
                        break;
                    case "error":
                        Fail(new InvalidOperationException(workerEvent.Detail ?? "worker error"));
                        break;
                    default:
                        break; // an event type this host does not know is ignored, not fatal
                }
            }
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>
    /// Reads stderr to its end, keeping only the last <see cref="StderrTailChars"/> characters of whole lines.
    /// </summary>
    private static async Task<string> DrainStderrAsync(Process proc)
    {
        Queue<string> tail = new();
        int length = 0;
        try
        {
            string? line;
            while ((line = await proc.StandardError.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                tail.Enqueue(line);
                length += line.Length + 1;
                while (length > StderrTailChars && tail.Count > 1)
                {
                    length -= tail.Dequeue().Length + 1;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The pipe went with the process; what was read before it went is still the tail.
        }

        return string.Join(Environment.NewLine, tail).Trim();
    }

    /// <summary>
    /// Waits for the worker to exit and its pipes to finish, then reports the exit as a failure unless the run
    /// already had an outcome.
    /// </summary>
    /// <remarks>
    /// Nothing awaits this but disposal, so it must not throw. The exit is learnt from <see cref="Process.Exited"/>;
    /// stdout is awaited after it so a <c>complete</c> line the worker wrote just before exiting is read before the
    /// exit is judged, and the wait is bounded so a pipe something else still holds open cannot stall the report.
    /// </remarks>
    private async Task SuperviseAsync(Process proc, Task stdout, Task<string> stderr)
    {
        await _exited.Task.ConfigureAwait(false);
        try
        {
            await Task.WhenAll(stdout, stderr).WaitAsync(DrainGrace).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A pipe still held open by something the worker started; judge the exit on what has arrived.
        }

        if (Volatile.Read(ref _settled) != 0)
        {
            return;
        }

        string said = stderr.IsCompletedSuccessfully ? stderr.Result : string.Empty;
        int code = proc.ExitCode;
        Fail(new InvalidOperationException(said.Length == 0
            ? $"The worker exited with code {code} before finishing."
            : $"The worker exited with code {code} before finishing: {said}"));
    }

    private void WriteControl(string cmd)
    {
        if (_proc is null || _proc.HasExited)
        {
            return;
        }

        try
        {
            _proc.StandardInput.WriteLine(JsonSerializer.Serialize(new WorkerControl(cmd), Json));
            _proc.StandardInput.Flush();
        }
        catch
        {
            /* worker may have exited */
        }
    }

    #endregion

    #region Public Interface

    public WorkerHost(string id, string fileName, IReadOnlyList<string> args,
        SendSchedule schedule, TransportOptions transport, int loopCount)
    {
        Id = id;
        _fileName = fileName;
        _args = args;
        _schedule = schedule;
        _transport = transport;
        _loopCount = loopCount;
    }

    public string Id { get; }
    public ExecutorState State
        => _state;

    /// <summary>
    /// The worker bound a Server-role socket and is waiting for a peer, carrying the port it bound.
    /// </summary>
    /// <remarks>
    /// Not on <see cref="IStreamRunnable"/>: in process the *manager* owns the listening socket and the runner
    /// is only built once a channel exists, so an in-process runner could never raise this — and declaring an
    /// event it never raises would be dead surface the build rejects. Out of process the worker owns the socket,
    /// so it is the only thing that can report the bind.
    /// </remarks>
    public event Action<int>? Listening;

    public event Action<SentNotification>? Sent;
    public event Action<int>? Looped;
    public event Action? Completed;

    /// <summary>
    /// The run failed: the worker wrote an <c>error</c> line, its output could not be read, it could not be
    /// started, or it exited without reporting an outcome. Raised at most once, and never after a stop.
    /// </summary>
    public event Action<Exception>? Errored;

    /// <summary>
    /// Starts the worker and hands it the schedule. A worker that cannot be started is reported through
    /// <see cref="Errored"/> rather than thrown, the same road as one that dies later.
    /// </summary>
    public Task StartAsync(DateTimeOffset epoch, CancellationToken ct = default)
    {
        ProcessStartInfo psi = new()
        {
            FileName = _fileName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string a in _args)
        {
            psi.ArgumentList.Add(a);
        }

        Process proc = new() { StartInfo = psi, EnableRaisingEvents = true };
        proc.Exited += (_, _) => _exited.TrySetResult();
        try
        {
            proc.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            proc.Dispose();
            Fail(ex);
            return Task.CompletedTask;
        }

        _proc = proc;
        _state = ExecutorState.Running;

        Task stdout = ReadStdoutAsync(proc);
        Task<string> stderr = DrainStderrAsync(proc);
        _supervision = SuperviseAsync(proc, stdout, stderr);

        try
        {
            WorkerStartCommand command = new(_schedule, _transport, _loopCount, epoch);
            proc.StandardInput.WriteLine(JsonSerializer.Serialize(command, Json));
            proc.StandardInput.Flush();
        }
        catch (IOException)
        {
            // The worker exited before reading its start command. The supervision reports that exit, with what
            // the worker wrote to stderr — a better reason than the broken pipe this write ran into.
        }

        return Task.CompletedTask;
    }

    public void Pause()
        => WriteControl("pause");
    public void Resume()
        => WriteControl("resume");

    public async Task StopAsync()
    {
        if (_proc is null)
        {
            return;
        }

        // Claimed before stdin closes, so the clean exit that follows is a stop and not a crash.
        TrySettle();

        try
        {
            if (!_proc.HasExited)
            {
                _proc.StandardInput.Close(); // EOF → worker exits cleanly
                await _proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
        }
        catch
        {
            try
            {
                if (!_proc.HasExited)
                {
                    _proc.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                /* best effort */
            }
        }
        if (_state == ExecutorState.Running)
        {
            _state = ExecutorState.Stopped;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (_supervision is { } supervision)
        {
            try
            {
                await supervision.WaitAsync(SupervisionGrace).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // The process outlived its kill; release it anyway rather than hang the disposal.
            }
        }

        _proc?.Dispose();
    }

    #endregion
}
