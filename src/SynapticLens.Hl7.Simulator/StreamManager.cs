using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Core.Streaming;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Hl7.Simulator;

/// <summary>
/// Registry of templates + stream instances, partitioned by workspace. Creates instances (applying
/// field substitutions), builds schedules, and starts/stops them — delegating execution to a Core
/// <see cref="StreamCoordinator"/>. Transport/codec creation is injectable for testing.
/// </summary>
public sealed class StreamManager : IAsyncDisposable
{
    #region Non-Public Data Members

    // Binding is near-instant in practice; this only stops a transport that never reports from leaving the
    // stream waiting on a port it will never learn.
    private static readonly TimeSpan DefaultBindTimeout = TimeSpan.FromSeconds(30);

    private readonly TimeSpan _bindTimeout;
    private readonly FieldSubstitutor _substitutor = new();
    private readonly Hl7ScheduleBuilder _builder = new();
    private readonly StreamCoordinator _coordinator = new();
    private readonly ConcurrentDictionary<string, StreamTemplate> _templates = new();
    private readonly ConcurrentDictionary<string, StreamInstance> _instances = new();

    private readonly Func<TransportOptions, ITransportEndpoint> _transportFactory;
    private readonly Func<TransportOptions, IHl7Codec> _codecFactory;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The stream registered as <paramref name="streamId"/>.
    /// </summary>
    /// <remarks>
    /// Every lookup that must find its stream goes through here rather than the dictionary's indexer, whose
    /// <see cref="KeyNotFoundException"/> describes a key rather than a stream and is not a refusal a host can
    /// answer as one. The lookups that tolerate an unknown id — stop, pause, resume, remove — stay quiet instead.
    /// </remarks>
    /// <exception cref="NotFoundRefusal">No stream is registered under <paramref name="streamId"/>.</exception>
    private StreamInstance Instance(string streamId)
        => _instances.TryGetValue(streamId, out StreamInstance? found)
            ? found
            : throw new NotFoundRefusal(
                StreamRefusalKinds.UnknownStream,
                $"Unknown stream '{streamId}'.",
                new Dictionary<string, string> { ["id"] = streamId });

    /// <summary>
    /// The template registered as <paramref name="templateId"/>.
    /// </summary>
    /// <remarks>
    /// The template-side twin of <see cref="Instance"/>, and here for the same reason: the dictionary's own
    /// <see cref="KeyNotFoundException"/> describes a key rather than a template. Both callers resolve through
    /// it before mutating anything, so an unknown template leaves the stream on the source it had.
    /// </remarks>
    /// <exception cref="NotFoundRefusal">No template is registered under <paramref name="templateId"/>.</exception>
    private StreamTemplate Template(string templateId)
        => _templates.TryGetValue(templateId, out StreamTemplate? found)
            ? found
            : throw new NotFoundRefusal(
                StreamRefusalKinds.UnknownTemplate,
                $"Unknown template '{templateId}'.",
                new Dictionary<string, string> { ["id"] = templateId });

    /// <summary>
    /// What a start of <paramref name="inst"/> would send with, or the refusal saying why it could send nothing.
    /// </summary>
    /// <remarks>
    /// Its own step, apart from the start, because Start All asks it of every stream before starting any: a
    /// refusal found halfway through would leave the streams before it running and the ones after it never
    /// tried, answering a conflict for a request that had half happened. The stream is named, because a refusal
    /// answering Start All has to say which stream it is about.
    /// </remarks>
    /// <returns>The schedule and the connection a start would use, both present.</returns>
    /// <exception cref="InvalidStateRefusal">The stream has no schedule, a blocking timing warning, or no transport.</exception>
    private static (SendSchedule Schedule, TransportOptions Transport) Startable(StreamInstance inst)
    {
        Dictionary<string, string> named = new() { ["name"] = inst.Name };
        if (inst.Schedule is null)
        {
            throw new InvalidStateRefusal(
                StreamRefusalKinds.ScheduleRequired, $"Build a schedule for '{inst.Name}' before starting.", named);
        }

        if (inst.Schedule.HasBlockingWarnings)
        {
            throw new InvalidStateRefusal(
                StreamRefusalKinds.BlockingTimingWarnings,
                $"Resolve the blocking timing warnings on '{inst.Name}' before starting.", named);
        }

        if (inst.Transport is null)
        {
            throw new InvalidStateRefusal(
                StreamRefusalKinds.TransportRequired, $"Configure a connection for '{inst.Name}' before starting.", named);
        }

        return (inst.Schedule, inst.Transport);
    }

    private async Task StartInstanceAsync(StreamInstance inst, DateTimeOffset epoch)
    {
        // Starting a live stream is a no-op rather than a second run: what the start asks for already holds. It
        // keeps "Start All" from re-running streams that are already going, and makes a double-click on Start
        // harmless. (StreamInstance also stops a replaced runnable, but not spinning one up avoids opening a
        // redundant channel at all.) Listening counts as live — it is bound and waiting for a peer, so starting
        // again would bind twice.
        if (inst.IsLive)
        {
            return;
        }

        (SendSchedule schedule, TransportOptions transport) = Startable(inst);

        // Past the refusals, so this is an attempt: the last failure's reason described the attempt before it. A
        // refused start has attempted nothing, and leaves that reason standing.
        inst.ClearFailure();

        if (WorkerLauncher is { } launcher && _coordinator.ShouldUseWorker(schedule))
        {
            WorkerHost worker = new(inst.StreamId, launcher.FileName, launcher.Args, schedule, transport, inst.LoopCount);
            bool listens = transport.Role == TransportRole.Server;
            if (listens)
            {
                // The worker owns the socket out of process, so its event is the only way the port and the
                // bound-and-waiting state can reach here at all.
                worker.Listening += port =>
                {
                    inst.BoundPort = port;
                    StreamListening?.Invoke(inst);
                };
            }

            _coordinator.Add(worker);
            await inst.StartAsync(worker, epoch, listens ? StreamStatus.Listening : StreamStatus.Running).ConfigureAwait(false);
            return;
        }

        // A Client-role stream has its channel the moment it dials, so it runs straight away on the epoch it
        // was given — which is what lets Start All hold every client on one shared timeline.
        if (transport.Role == TransportRole.Client)
        {
            ITransportChannel? channel = await AcquireChannelAsync(inst, transport).ConfigureAwait(false);
            if (channel is null)
            {
                // A stop reached the dial, or a newer start superseded it. Either way there is no channel to
                // run over, and whichever ended it owns what the stream reports — the same division the bind
                // makes, where a cancelled start says nothing and StopAsync says Stopped.
                return;
            }

            await StartRunnerAsync(inst, transport, schedule, channel, epoch).ConfigureAwait(false);
            return;
        }

        await ListenThenRunAsync(inst, transport, schedule).ConfigureAwait(false);
    }

    /// <summary>
    /// Builds <paramref name="inst"/>'s schedule from its current messages and <paramref name="options"/>, and
    /// gives it to the stream.
    /// </summary>
    /// <remarks>
    /// The one place a stream's schedule is built, because two paths build one — scheduling it and repointing its
    /// source — and each has to carry the stream's own settings into the builder. Written twice, a setting added
    /// to one would be silently dropped the first time the other ran.
    /// </remarks>
    private SendSchedule Reschedule(StreamInstance inst, ReplayOptions options)
    {
        SendSchedule schedule = _builder.Build(inst.Messages, options, inst.FreshControlIds);
        inst.SetSchedule(schedule, options);
        return schedule;
    }

    /// <summary>
    /// Build the runner over an acquired channel, register it, and set it going.
    /// </summary>
    /// <remarks>
    /// Registered with the coordinator <em>before</em> it starts: a stop-all landing in between would otherwise
    /// find nothing to stop and leave a stream sending with no handle on it.
    /// </remarks>
    private async Task StartRunnerAsync(
        StreamInstance inst, TransportOptions transport, SendSchedule schedule, ITransportChannel channel, DateTimeOffset epoch)
    {
        IHl7Codec codec = _codecFactory(transport);
        CodecMessageChannel messageChannel = new(codec, channel);
        StreamRunner runner = new(inst.StreamId, schedule, messageChannel, inst.LoopCount);
        _coordinator.Add(runner);
        await inst.StartAsync(runner, epoch).ConfigureAwait(false);
    }

    /// <summary>
    /// Bind, report listening, and run once a peer attaches.
    /// </summary>
    /// <remarks>
    /// This returns as soon as the socket is listening, which is the whole point: awaiting the first accepted
    /// client would leave <c>POST /api/streams/{id}/start</c> unanswered until somebody dialled in — and the peer
    /// needs the port that request would still be holding. The Receiver returns on bind too; this is the
    /// Simulator side of that parity.
    /// <para>
    /// **The epoch is taken when the peer connects, not here.** A slot fires at <c>epoch + offset</c>, so
    /// carrying the start-time epoch across a wait of any length would make every slot inside that gap due at
    /// once — a burst instead of the trace as recorded.
    /// </para>
    /// </remarks>
    private async Task ListenThenRunAsync(StreamInstance inst, TransportOptions transport, SendSchedule schedule)
    {
        ITransportEndpoint endpoint = _transportFactory(transport);
        TaskCompletionSource<ITransportChannel> accepted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource holdCts = new();

        // Read once, here, rather than at each use. A stop releases the listener by cancelling this source and
        // then disposing it, and the `Token` getter throws once it is disposed — so reading it later leaves a
        // window in which a stop turns the start into an ObjectDisposedException instead of the quiet return
        // below. Registering on the captured token stays safe for the same reason it is safe to read: the
        // release always cancels before it disposes.
        CancellationToken hold = holdCts.Token;
        _ = endpoint.ListenAsync(async (ch, ct) =>
        {
            accepted.TrySetResult(ch);
            try
            {
                await Task.Delay(Timeout.Infinite, CancellationTokenSource.CreateLinkedTokenSource(ct, hold).Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
        }, hold);

        // Handed over before the bind is awaited, not after it succeeds. The instance is what an operator
        // stops, and a stop landing inside that await would otherwise find it holding nothing — leaving a bound
        // socket with no reference to it, and a stop that could only report a release it had not performed.
        await inst.HoldEndpointAsync(endpoint, holdCts).ConfigureAwait(false);
        try
        {
            inst.BoundPort = await endpoint.ListeningPort.WaitForBindAsync(_bindTimeout, hold).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A stop that lands before the bind does. It reaches here two ways — cancelling the hold token, and
            // disposing the endpoint, which cancels ListeningPort by contract — and neither is a fault: the
            // stream was asked to stop and it stopped. Returning quietly is what leaves StopAsync owning the
            // status; rethrowing would answer POST /api/streams/{id}/start with a 500 for a stream that did
            // exactly what the operator asked, while the Receiver answers the same action with a stopped
            // receiver.
            //
            // Passing the token in is the half that makes this reachable without the endpoint's help. Disposal
            // alone would end the wait for all three shipped transports, but that leaves the Simulator relying
            // on somebody else's contract to answer its own caller — and a transport that does not cancel on
            // disposal sits the stop out for the full bind timeout.
            //
            // Releasing from here would be worse than redundant. Every route to this catch runs through the
            // instance's own release — it is the only thing that cancels the hold token, and the only thing
            // that disposes the endpoint — so the stop that woke this is already tearing down, on its own
            // thread. Calling in behind it makes two callers race a teardown written to be idempotent for a
            // second caller rather than a concurrent one, and the loser reads a field the winner has just
            // nulled. Returning is the whole of what this path owes: it is the *fault* paths that have nobody
            // else cleaning up after them.
            return;
        }
        catch (Exception ex)
        {
            // Releasing is the instance's job now, and a start that never bound leaves a stream that is not
            // running — which is what stopping it says.
            await inst.StopAsync().ConfigureAwait(false);

            // A bind that failed is reported by the start itself; there is simply no port to announce. A bind
            // that outlasted its timeout lands here too, named as BindTimedOut, and should: neither a failed bind
            // nor one that outlasted the bind timeout is a cancellation, which is what keeps the filter above from swallowing
            // the failure this start exists to answer with. Reported through the instance, after the stop, so the
            // reason it records outlives that stop.
            inst.ReportFailure(ex);
            throw;
        }

        inst.MarkListening();
        StreamListening?.Invoke(inst);

        // Deliberately not awaited — awaiting it hangs the caller until a peer connects.
        _ = RunWhenPeerConnectsAsync(inst, transport, schedule, accepted.Task);
    }

    /// <summary>
    /// Wait for the peer off the caller's thread, then run.
    /// </summary>
    /// <remarks>
    /// Nothing awaits this, so it must not throw: past the start there is no caller left to receive an
    /// exception, and an unobserved one here would surface as a stream that silently sends nothing.
    /// <see cref="StreamErrored"/> is where a failure after the start is reported.
    /// </remarks>
    private async Task RunWhenPeerConnectsAsync(
        StreamInstance inst, TransportOptions transport, SendSchedule schedule, Task<ITransportChannel> accepted)
    {
        try
        {
            ITransportChannel channel = await accepted.ConfigureAwait(false);
            // Only now is there a peer to send to, so only now does the schedule's clock start.
            await StartRunnerAsync(
                inst, transport, schedule, channel,
                DateTimeOffset.UtcNow.AddMilliseconds(_coordinator.StartLeadMs)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            inst.ReportFailure(ex);
        }
    }

    /// <summary>
    /// Dial out to the configured remote. Client role only — the Server side is <see cref="ListenThenRunAsync"/>.
    /// </summary>
    /// <remarks>
    /// The dial is the wider of the two windows a stop has to reach, not the narrower one: a bind to a free
    /// port is near-instant, while <c>TcpTransport.OpenAsync</c> answers a refused connection only after five
    /// backoff delays. This is awaited inline by the start, so until the token reached it a stop could not
    /// shorten a dial and <c>POST /api/streams/{id}/start</c> sat out the whole retry sequence.
    /// </remarks>
    /// <returns>
    /// The channel dialled, or <see langword="null"/> when the dial was ended before it connected — by a stop,
    /// or by a newer start taking the instance over.
    /// </returns>
    private async Task<ITransportChannel?> AcquireChannelAsync(StreamInstance inst, TransportOptions transport)
    {
        ITransportEndpoint endpoint = _transportFactory(transport);
        CancellationTokenSource holdCts = new();

        // Read once, before anything can dispose the source — the rule the bind follows, for the same reason:
        // the release cancels and then disposes, and the Token getter throws once it is disposed.
        CancellationToken hold = holdCts.Token;

        // Handed over before the dial is awaited, not after it connects. A stop landing inside that await must
        // find an instance already holding what it has to release, or the dial carries on with nothing able to
        // reach it and the endpoint outlives every reference to it.
        await inst.HoldEndpointAsync(endpoint, holdCts).ConfigureAwait(false);
        try
        {
            return await endpoint.OpenAsync(hold).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A stop, or a newer start superseding this one. Both arrive by cancelling the hold token through
            // the instance's own release, so something is already tearing this down and releasing from here
            // would race a teardown written for a second caller rather than a concurrent one. Null rather than
            // a throw, because neither is a fault: the stream was asked to stop, or handed on.
            return null;
        }
        catch (Exception ex)
        {
            // A dial that could not connect — a refused port, a host that will not resolve, a TLS handshake
            // that failed. Releasing *is* this path's job, because nothing else is doing it. The failure is
            // then answered twice over: raised to the app, and rethrown so the start says why rather than
            // leaving a stream that quietly never ran.
            // Reported through the instance and after the stop, so the reason it records outlives that stop.
            await inst.StopAsync().ConfigureAwait(false);
            inst.ReportFailure(ex);
            throw;
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates the registry.
    /// </summary>
    /// <param name="transportFactory">Builds an endpoint for a connection. Defaults to a store-less factory.</param>
    /// <param name="codecFactory">Builds a codec for a connection. Defaults to <see cref="Hl7Codecs.For"/>.</param>
    /// <param name="bindTimeout">
    /// How long a Server-role start waits for its listener to report a port before calling the bind failed.
    /// Defaults to 30 seconds, which is a default rather than a law: it is long enough that no bind reaches it
    /// in practice, which is also what makes the branch behind it unreachable in a test that waits it out.
    /// </param>
    public StreamManager(
        Func<TransportOptions, ITransportEndpoint>? transportFactory = null,
        Func<TransportOptions, IHl7Codec>? codecFactory = null,
        TimeSpan? bindTimeout = null)
    {
        // No certificate store in the fallback, and that is the point of spelling it out: a caller that wants
        // TLS supplies a factory carrying one (the Api closes over the DI singleton). Reaching this path with an
        // encrypted transport fails, silently, for every user of the app.
        _transportFactory = transportFactory ?? (static transportOptions => TransportFactory.Create(transportOptions, certs: null));
        _codecFactory = codecFactory ?? Hl7Codecs.For;
        _bindTimeout = bindTimeout ?? DefaultBindTimeout;
    }

    /// <summary>
    /// Optional worker launcher (fileName + args); when set, high-frequency streams run out-of-process.
    /// </summary>
    public (string FileName, string[] Args)? WorkerLauncher { get; set; }

    public event Action<StreamInstance, SentMessage>? MessageSent;
    public event Action<StreamInstance>? StreamCompleted;
    public event Action<StreamInstance, Exception>? StreamErrored;

    /// <summary>
    /// Raised when a Server-role stream's socket is bound, before any peer has connected.
    /// </summary>
    /// <remarks>
    /// Its own event because there is no other moment to hang it on: starting such a stream does not return
    /// until a peer connects, so nothing else fires while the caller is waiting to be told where to connect.
    /// </remarks>
    public event Action<StreamInstance>? StreamListening;

    // --- Templates ---

    public StreamTemplate RegisterTemplate(string name, IReadOnlyList<ParsedMessage> messages, IReadOnlyList<ValidationResult> validation)
        => RegisterTemplate(Guid.NewGuid().ToString("N"), name, messages, validation);

    /// <summary>
    /// Register a template under a caller-supplied id (e.g. the shared source-library id).
    /// </summary>
    public StreamTemplate RegisterTemplate(string templateId, string name, IReadOnlyList<ParsedMessage> messages, IReadOnlyList<ValidationResult> validation)
    {
        StreamTemplate template = new(templateId, name, messages, validation);
        _templates[template.TemplateId] = template;
        return template;
    }

    // --- Instances ---

    /// <summary>
    /// Creates a stream from a registered template, applying <paramref name="substitutions"/>.
    /// </summary>
    /// <param name="workspaceId">The workspace the stream belongs to.</param>
    /// <param name="templateId">The registered template to replay.</param>
    /// <param name="name">Display name for the stream.</param>
    /// <param name="substitutions">Field substitutions applied once, now, rather than during replay.</param>
    /// <param name="validateAcks">Whether returned acknowledgements are checked. See <see cref="StreamInstance.ValidateAcks"/>.</param>
    /// <param name="standard">The conformance target acknowledgements are checked against. Null = the default.</param>
    /// <param name="freshControlIds">Whether every send carries a new MSH-10. See <see cref="StreamInstance.FreshControlIds"/>.</param>
    /// <exception cref="NotFoundRefusal">The template is not registered.</exception>
    public StreamInstance CreateInstance(Guid workspaceId, string templateId, string name,
        IReadOnlyList<FieldSubstitution> substitutions, bool validateAcks = true, Hl7Standard? standard = null,
        bool freshControlIds = false)
    {
        StreamTemplate template = Template(templateId);

        (IReadOnlyList<ParsedMessage> messages, IReadOnlyList<SubstitutionWarning> warnings) = _substitutor.Apply(template.Messages, substitutions);
        StreamInstance instance = new(Guid.NewGuid().ToString("N"), workspaceId, name, templateId, messages,
            substitutions, warnings, validateAcks, standard, freshControlIds);
        instance.MessageSent += (s, n) => MessageSent?.Invoke(s, n);
        instance.Completed += s => StreamCompleted?.Invoke(s);
        instance.Errored += (s, e) => StreamErrored?.Invoke(s, e);
        _instances[instance.StreamId] = instance;
        return instance;
    }

    public StreamInstance? Get(string streamId)
        => _instances.GetValueOrDefault(streamId);

    public IReadOnlyList<StreamInstance> ListByWorkspace(Guid workspaceId)
        => [.. _instances.Values.Where(i => i.WorkspaceId == workspaceId)];

    /// <exception cref="NotFoundRefusal">The stream is not registered.</exception>
    /// <exception cref="InvalidStateRefusal">The stream is running, paused or listening.</exception>
    public SendSchedule BuildSchedule(string streamId, ReplayOptions options)
    {
        StreamInstance inst = Instance(streamId);
        return Reschedule(inst, options);
    }

    /// <summary>
    /// Points an existing stream at a different registered template, re-applying <paramref name="substitutions"/>
    /// and rebuilding its schedule. Returns the rebuilt schedule, or null when the stream had none to rebuild.
    /// </summary>
    /// <remarks>
    /// The schedule is rebuilt from the options the stream was already scheduled with, so the caller changes the
    /// source without restating the timing — the alternative being a second copy of the timing form wherever a
    /// source can be picked. A source whose shape does not suit those options (one message under
    /// <c>TimestampDelta</c>, say) yields a schedule with blocking warnings, which
    /// <see cref="StreamInstance.SetSchedule"/> already turns into <see cref="StreamStatus.Error"/> — the state
    /// the stream would have reached had it been scheduled that way to begin with.
    /// </remarks>
    /// <exception cref="NotFoundRefusal">The stream or the template is not registered.</exception>
    /// <exception cref="InvalidStateRefusal">The stream is running, paused or listening.</exception>
    public SendSchedule? SetSource(string streamId, string templateId, IReadOnlyList<FieldSubstitution> substitutions)
    {
        StreamInstance inst = Instance(streamId);

        // Resolved before anything is mutated, so an unknown template leaves the stream on the source it had.
        StreamTemplate template = Template(templateId);

        (IReadOnlyList<ParsedMessage> messages, IReadOnlyList<SubstitutionWarning> warnings) =
            _substitutor.Apply(template.Messages, substitutions);
        inst.SetSource(templateId, messages, substitutions, warnings);

        if (inst.Replay is not { } options)
        {
            return null;
        }

        return Reschedule(inst, options);
    }

    /// <exception cref="NotFoundRefusal">The stream is not registered.</exception>
    /// <exception cref="InvalidStateRefusal">The stream is running, paused or listening.</exception>
    public void SetTransport(string streamId, TransportOptions transport)
        => Instance(streamId).SetTransport(transport);

    /// <exception cref="NotFoundRefusal">The stream is not registered.</exception>
    /// <exception cref="InvalidStateRefusal">The stream has no schedule, a blocking timing warning, or no transport.</exception>
    public async Task StartAsync(string streamId)
    {
        StreamInstance inst = Instance(streamId);
        await StartInstanceAsync(inst, DateTimeOffset.UtcNow.AddMilliseconds(_coordinator.StartLeadMs)).ConfigureAwait(false);
    }

    /// <summary>
    /// Start every stream in a workspace, Client-role ones against one shared epoch.
    /// </summary>
    /// <remarks>
    /// A Server-role stream cannot join that shared timeline, and must not pretend to: it has no channel until a
    /// peer attaches, so its schedule starts from that connection instead. Two such
    /// streams whose peers arrive a minute apart are a minute apart, by design — the alternative is replaying
    /// the elapsed gap as a burst the moment each one connects.
    /// <para>
    /// <b>Every stream that is not already live is checked before any starts</b>, so a stream that could send
    /// nothing refuses the whole request and leaves every stream as it was — the alternative being a conflict
    /// answered after the streams before it had started. Live streams are skipped, as a single start skips one.
    /// A start that fails once attempted — a dial nobody answers, a bind that fails — does not stop the rest: its
    /// reason is already on its own descriptor, every other stream is still started, and the first such failure
    /// is rethrown afterwards so the request answers as a single start would. The Receiver's Start All carries on
    /// past a failed bind the same way.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidStateRefusal">A stream that is not live has no schedule, a blocking timing warning, or no transport.</exception>
    public async Task StartAllAsync(Guid workspaceId)
    {
        StreamInstance[] pending = [.. ListByWorkspace(workspaceId).Where(i => !i.IsLive)];
        foreach (StreamInstance inst in pending)
        {
            _ = Startable(inst);
        }

        DateTimeOffset epoch = DateTimeOffset.UtcNow.AddMilliseconds(_coordinator.StartLeadMs);
        ExceptionDispatchInfo? first = null;
        foreach (StreamInstance inst in pending)
        {
            try
            {
                await StartInstanceAsync(inst, epoch).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                first ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        first?.Throw();
    }

    public Task StopAsync(string streamId)
        => _instances.TryGetValue(streamId, out StreamInstance? i) ? i.StopAsync() : Task.CompletedTask;

    public async Task StopAllAsync(Guid workspaceId)
    {
        foreach (StreamInstance inst in ListByWorkspace(workspaceId))
        {
            await inst.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Pauses a running stream. An unknown id is a no-op.
    /// </summary>
    /// <exception cref="InvalidStateRefusal">The stream is neither running nor paused.</exception>
    public void Pause(string streamId)
    {
        if (!_instances.TryGetValue(streamId, out StreamInstance? i))
        {
            return;
        }

        i.Pause();
    }

    /// <summary>
    /// Resumes a paused stream. An unknown id is a no-op.
    /// </summary>
    /// <exception cref="InvalidStateRefusal">The stream is neither paused nor running.</exception>
    public void Resume(string streamId)
    {
        if (!_instances.TryGetValue(streamId, out StreamInstance? i))
        {
            return;
        }

        i.Resume();
    }

    public async Task RemoveAsync(string streamId)
    {
        if (!_instances.TryRemove(streamId, out StreamInstance? i))
        {
            return;
        }

        // Deregister before disposing: once it's out of _instances nothing in the UI can reach this stream,
        // so its runner must not stay registered with the coordinator either.
        _coordinator.Remove(streamId);
        await i.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Removing a template removes its derived instances.
    /// </summary>
    public async Task RemoveTemplateAsync(string templateId)
    {
        _templates.TryRemove(templateId, out _);
        foreach (StreamInstance inst in _instances.Values.Where(i => i.TemplateId == templateId).ToList())
        {
            await RemoveAsync(inst.StreamId).ConfigureAwait(false);
        }
    }

    public async Task DisposeWorkspaceAsync(Guid workspaceId)
    {
        foreach (StreamInstance inst in ListByWorkspace(workspaceId))
        {
            await RemoveAsync(inst.StreamId).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (StreamInstance inst in _instances.Values)
        {
            await inst.DisposeAsync().ConfigureAwait(false);
        }
    }

    #endregion
}
