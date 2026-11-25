using System.IO.Abstractions;
using System.Text.Json;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Streaming;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core.Codecs;

namespace SynapticLens.Hl7.Worker;

/// <summary>
/// Runs one high-frequency stream out-of-process: builds the transport + codec from the start command,
/// executes the schedule, and emits JSON events to stdout. Honors pause/resume control lines on stdin;
/// exits cleanly on stdin EOF.
/// </summary>
public sealed class WorkerEngine
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly TextWriter _out;
    private readonly Lock _writeLock = new();
    private readonly Func<TransportOptions, ITransportEndpoint> _transportFactory;
    private readonly Func<TransportOptions, IHl7Codec> _codecFactory;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The endpoint a worker process builds for itself, certificates included.
    /// </summary>
    /// <remarks>
    /// The worker is a separate process with no container, so it builds the certificate source itself. Without
    /// it a TLS stream dispatched out-of-process would resolve no certificate while the same stream run
    /// in-process resolved one — the sub-threshold dispatch in StreamCoordinator would decide whether TLS worked.
    /// <para>
    /// It must make the *same* per-OS choice the Api made, for the same reason: a worker reading the Windows
    /// store on Linux would resolve nothing, and only for streams that happened to fall below the dispatch
    /// threshold. The directory arrives through the environment, which this process inherits from the Api that
    /// spawned it.
    /// </para>
    /// </remarks>
    private static ITransportEndpoint CreateEndpoint(TransportOptions transport)
        => TransportFactory.Create(
            transport,
            CertificateSources.For(
                new FileSystem(),
                CertificateSources.ResolveDirectory(Environment.GetEnvironmentVariable(CertificateSources.DirectoryVariable)),
                isWindows: OperatingSystem.IsWindows()));

    private async Task PumpControlAsync(TextReader input, ScheduleExecutor executor, CancellationTokenSource cts)
    {
        try
        {
            string? line;
            while ((line = await input.ReadLineAsync(cts.Token).ConfigureAwait(false)) is not null)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                WorkerControl? control;
                try
                {
                    control = JsonSerializer.Deserialize<WorkerControl>(line, Json);
                }
                catch
                {
                    continue;
                }
                switch (control?.Cmd)
                {
                    case "pause": executor.Pause(); break;
                    case "resume": executor.Resume(); break;
                    case "stop": cts.Cancel(); break;
                    default: break; // an unrecognised command is ignored rather than stopping the run
                }
            }
            cts.Cancel(); // stdin EOF -> stop cleanly
        }
        catch (OperationCanceledException) { }
    }

    private void Emit(WorkerEvent workerEvent)
    {
        string line = JsonSerializer.Serialize(workerEvent, Json);
        lock (_writeLock)
        {
            _out.WriteLine(line);
            _out.Flush();
        }
    }

    /// <summary>
    /// Open the egress channel, announcing the bound port first when listening.
    /// </summary>
    /// <remarks>
    /// This still waits for a peer, and that is correct here — the worker is not answering an HTTP request, so
    /// nothing is kept hanging by it. What was wrong was staying silent meanwhile: the host had no way to know
    /// the worker had bound, so a Server-role stream dispatched out of process reported Running with no peer
    /// attached and never announced a port. The <c>listening</c> event closes that, matching what the
    /// in-process path reports.
    /// </remarks>
    private async Task<ITransportChannel> AcquireChannelAsync(ITransportEndpoint endpoint, TransportOptions transport, CancellationToken ct)
    {
        if (transport.Role == TransportRole.Client)
        {
            return await endpoint.OpenAsync(ct).ConfigureAwait(false);
        }

        TaskCompletionSource<ITransportChannel> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = endpoint.ListenAsync(async (ch, c) =>
        {
            tcs.TrySetResult(ch);
            try
            {
                await Task.Delay(Timeout.Infinite, c).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }, ct);

        int boundPort = await endpoint.ListeningPort.WaitAsync(ct).ConfigureAwait(false);
        Emit(new WorkerEvent("listening", BoundPort: boundPort));

        return await tcs.Task.ConfigureAwait(false);
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates an engine writing its events to <paramref name="output"/>.
    /// </summary>
    /// <param name="output">Where the event lines go — stdout, in the worker process.</param>
    /// <param name="transportFactory">
    /// Builds the endpoint for the start command's connection. Defaults to the worker's own, certificates
    /// included; a test supplies an in-memory one, as it does for <c>StreamManager</c>.
    /// </param>
    /// <param name="codecFactory">Builds the codec for that connection. Defaults to <see cref="Hl7Codecs.For"/>.</param>
    public WorkerEngine(
        TextWriter output,
        Func<TransportOptions, ITransportEndpoint>? transportFactory = null,
        Func<TransportOptions, IHl7Codec>? codecFactory = null)
    {
        _out = output;
        _transportFactory = transportFactory ?? CreateEndpoint;
        _codecFactory = codecFactory ?? Hl7Codecs.For;
    }

    public async Task RunAsync(WorkerStartCommand command, TextReader controlInput, CancellationToken ct = default)
    {
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ITransportEndpoint endpoint = _transportFactory(command.Transport);

        try
        {
            ITransportChannel channel = await AcquireChannelAsync(endpoint, command.Transport, cts.Token).ConfigureAwait(false);
            IHl7Codec codec = _codecFactory(command.Transport);
            CodecMessageChannel messageChannel = new(codec, channel);

            ScheduleExecutor executor = new(command.Schedule, messageChannel, command.LoopCount);
            executor.Sent += n => Emit(new WorkerEvent(
                "sent", n.SourceIndex, n.LoopNumber, n.SentAtUtc, n.ByteLength, n.Ack.ToString(),
                // Base64 rather than raw text: an acknowledgement is arbitrary bytes and this is one JSON line
                // on stdout, so anything else risks a newline or a non-UTF8 byte truncating the event.
                n.RawResponse is null ? null : Convert.ToBase64String(n.RawResponse),
                SendIdentifier: n.SendIdentifier));
            executor.Looped += loop => Emit(new WorkerEvent("looped", LoopNumber: loop));
            executor.Completed += () => Emit(new WorkerEvent("complete"));
            executor.Errored += ex => Emit(new WorkerEvent("error", Detail: ex.Message));

            Task runTask = executor.RunAsync(command.Epoch, cts.Token);
            _ = PumpControlAsync(controlInput, executor, cts);
            await runTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Emit(new WorkerEvent("error", Detail: ex.Message));
        }
        finally
        {
            await endpoint.DisposeAsync().ConfigureAwait(false);
        }
    }

    #endregion
}
