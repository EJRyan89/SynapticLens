using System.IO.Abstractions;
using System.Text;
using SynapticLens.Core.Failures;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Core.Streaming;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.Hl7.Receiver.Sinks;

namespace SynapticLens.Hl7.Receiver;

/// <summary>
/// One receiver: a Core <see cref="ITransportEndpoint"/> (any protocol/role) + a codec. De-frames inbound
/// messages, parses, optionally validates, ACKs, and routes to sinks. Holds a capture buffer for analysis.
/// </summary>
public sealed class ReceiverEndpoint : IAsyncDisposable
{
    #region Non-Public Data Members

    private ReceiverOptions _options; // transport is replaceable while stopped (see Reconfigure)
    private readonly Func<TransportOptions, ITransportEndpoint> _transportFactory;
    private readonly Func<TransportOptions, IHl7Codec> _codecFactory;
    private readonly Hl7Parser _parser = new();
    private readonly Hl7Validator _validator;

    // Long enough that a slow machine is never mistaken for a stuck one — binding is near-instant in practice,
    // so this only stops a transport that never reports from holding the caller (and the API request) forever.
    private static readonly TimeSpan DefaultBindTimeout = TimeSpan.FromSeconds(30);

    private readonly TimeSpan _bindTimeout;

    private readonly List<ISink> _sinks = [];
    private readonly FileSink? _capture;

    // The run a start published: the endpoint it opened and the token source that ends it. Only the published run
    // may report, so a run a stop has taken — or a newer start has superseded — falls silent the moment it is.
    private Run? _run;

    // Whether a start owns this receiver: set by the start that publishes a run, before it builds the endpoint,
    // and given up when that run fails or when the stop that took it has finished letting it go. A start finding
    // it set does nothing. Separate from the run because there are two moments a run alone cannot describe: a
    // failed run is still held, so its endpoint can be given back, yet no longer stops a start; and a stopped run
    // is no longer held, so it cannot report, yet its port is not free until the stop has finished.
    private bool _started;

    // Orders every writer of Status, and the publication of a run, against each other. A start and the stop that
    // interrupts it run on different threads — an API request each — and both have something to say about the
    // same field; without this, whichever landed second won, so the same user action reported differently run to
    // run. Two starts are the same problem with the endpoint as the field: both passing a test of it before
    // either assigns it leaves the first endpoint overwritten and never disposed. The descriptor reads under it
    // too, because a status and the failure beside it are written as one pair here and a reader outside the lock
    // could take the new status with the old failure.
    private readonly Lock _lifetime = new();

    private int _messageCount;
    private int? _boundPort;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// One start's run: the endpoint it opened, the source that ends it, and that source's token.
    /// </summary>
    /// <param name="Endpoint">The endpoint this run listens or dials on.</param>
    /// <param name="Ending">Cancelled, then disposed, when the run is let go.</param>
    /// <param name="Token">
    /// <paramref name="Ending"/>'s token, read once when the run is made: letting the run go disposes the source,
    /// and the <c>Token</c> getter throws after that, so a start still unwinding would otherwise trade its quiet
    /// return for an <see cref="ObjectDisposedException"/>.
    /// </param>
    private sealed record Run(ITransportEndpoint Endpoint, CancellationTokenSource Ending, CancellationToken Token);

    /// <summary>
    /// Publishes a new run, unless a start already owns this receiver.
    /// </summary>
    /// <remarks>
    /// The transports' own <c>TryPublish</c> one layer up: the test and the assignment under one lock, with a flag
    /// that makes the loser do nothing rather than overwrite the winner. <b>The flag is set before the factory
    /// runs</b>, and that order matters as much as the lock does — it is what a start reaching here while the
    /// endpoint is still being built finds, where a test of the endpoint alone would find nothing yet.
    /// <para>
    /// The endpoint is built inside the lock rather than built first and handed in, because a start that loses
    /// should open nothing: the factory constructs, and binds nothing until the run listens or dials.
    /// </para>
    /// </remarks>
    /// <param name="transport">The connection the run opens.</param>
    /// <param name="ct">The caller's token, which the run's own is linked to.</param>
    /// <param name="failed">The failed run this one replaces, for the caller to let go, or null.</param>
    /// <returns>The run published, or null when a start already owns this receiver.</returns>
    private Run? TryPublish(TransportOptions transport, CancellationToken ct, out Run? failed)
    {
        lock (_lifetime)
        {
            failed = null;
            if (_started)
            {
                return null;
            }

            _started = true;
            ITransportEndpoint endpoint;
            try
            {
                endpoint = _transportFactory(transport);
            }
            catch
            {
                // A connection that cannot be built has started nothing, and must not leave the receiver
                // claimed by a start that is no longer coming.
                _started = false;
                throw;
            }

            CancellationTokenSource ending = CancellationTokenSource.CreateLinkedTokenSource(ct);
            failed = _run;
            _run = new Run(endpoint, ending, ending.Token);
            _boundPort = null; // nothing of the new run is bound yet, so the descriptor reverts to what is configured
            return _run;
        }
    }

    /// <summary>
    /// Lets a run go: cancels it, so anything still waiting unwinds, then gives back its endpoint.
    /// </summary>
    /// <remarks>
    /// Called on a run already unpublished, so nothing else can be letting go of the same one.
    /// </remarks>
    private static async Task EndAsync(Run run)
    {
        await run.Ending.CancelAsync().ConfigureAwait(false);
        await run.Endpoint.DisposeAsync().ConfigureAwait(false);
        run.Ending.Dispose();
    }

    private async Task RunListenAsync(Run run, IHl7Codec codec)
    {
        try
        {
            await run.Endpoint
                .ListenAsync((ch, c) => codec.ReceiveLoopAsync(ch, HandleAsync, c), run.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SetUnlessStopped(run, ReceiverStatus.Error, FailureReason.Of(ex));
        }
    }

    /// <summary>
    /// Dials, reports Connected, and receives until the run ends or the peer closes.
    /// </summary>
    /// <remarks>
    /// A codec's receive loop returns normally when the peer closes, so the return is the event: a dial has one
    /// connection, and with it gone the receiver is not connected. It settles to Error named
    /// <see cref="TransportFailureKinds.PeerClosed"/> rather than Stopped, because Stopped says the operator stopped
    /// it, and because a Client-role stream whose peer goes away fails the same way. Error is also what gives up
    /// the start's claim, so a start dials again rather than finding the receiver still owned. A loop that returns
    /// because a stop ended the run declines in <see cref="SetUnlessStopped"/>, as every report from a stopped run
    /// does.
    /// </remarks>
    private async Task RunClientAsync(Run run, IHl7Codec codec)
    {
        try
        {
            string remote;
            await using (ITransportChannel ch = await run.Endpoint.OpenAsync(run.Token).ConfigureAwait(false))
            {
                SetUnlessStopped(run, ReceiverStatus.Connected, null);
                await codec.ReceiveLoopAsync(ch, HandleAsync, run.Token).ConfigureAwait(false);
                remote = ch.RemoteDescription;
            }

            // A loop ended by the run's own cancellation is not the peer's doing, however it returned.
            if (!run.Token.IsCancellationRequested)
            {
                SetUnlessStopped(run, ReceiverStatus.Error, FailureReason.Of(TransportFailures.PeerClosed(remote)));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SetUnlessStopped(run, ReceiverStatus.Error, FailureReason.Of(ex));
        }
    }

    private async Task<byte[]?> HandleAsync(byte[] messageBytes, CancellationToken ct)
    {
        int index = Interlocked.Increment(ref _messageCount) - 1;
        string text = Encoding.UTF8.GetString(messageBytes).Trim('\r', '\n');
        ParsedMessage parsed;
        AckCode ackCode = AckCode.AA;
        try
        {
            parsed = _parser.Parse(text, index);
            if (_options.ValidateOnReceive && _validator.Validate(parsed).Any(v => v.Severity == Severity.Error))
            {
                ackCode = AckCode.AE;
            }
        }
        catch
        {
            // Unparseable: reject. Build a minimal stand-in so sinks/feed still record it.
            parsed = new ParsedMessage(index, text, new Dictionary<string, List<string[]>>(), string.Empty,
                DateTimeOffset.UtcNow, null, null, messageBytes.Length);
            ackCode = AckCode.AR;
        }

        // A failing sink must not break the connection. This is the codec’s onMessage handler, so an
        // exception here propagates into the receive loop and drops the peer — and with rotation a full disk
        // or a locked capture file is an ordinary event rather than a remote one. The receiver goes on
        // receiving, parsing, validating and acknowledging; only the capture is lost, and the state below
        // says so. A failing sink latches and throws once, so this reports once per failure rather than once
        // per message.
        foreach (ISink sink in _sinks)
        {
            try
            {
                await sink.OnMessageAsync(parsed, messageBytes, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReportSinkFailure(FailureReason.Of(ex), ct);
            }
        }

        // Honour the sender's acknowledgement request: stay silent only when it asked for none of any kind
        // (MSH-15 accept type NE with MSH-16 application type NE or absent). Suppression skips the wire ACK
        // only — the message is still parsed, validated, recorded and shown.
        bool acknowledge = AckBuilder.ShouldAcknowledge(parsed);

        string sender = $"{parsed.Field(Hl7Segments.Msh, 3)}|{parsed.Field(Hl7Segments.Msh, 4)}";
        string receiver = $"{parsed.Field(Hl7Segments.Msh, 5)}|{parsed.Field(Hl7Segments.Msh, 6)}";
        ReceivedNotification received = new(
            index, parsed.MsgType, sender, DateTimeOffset.UtcNow, messageBytes.Length,
            Ack: acknowledge ? ackCode : AckCode.NoAck,
            Receiver: receiver,
            PatientId: parsed.Component(Hl7Segments.Pid, 3, 1),
            ControlId: parsed.Field(Hl7Segments.Msh, 10),
            MessageTime: MessageTimeOf(parsed));
        // Kept before it is announced, so anything that heard of this message can also read it back: a view whose
        // connection was not yet up re-reads the record once it is, and a gap here would be a gap in its feed.
        RecentReceived.Add(received);
        MessageReceived?.Invoke(received);

        return acknowledge ? AckBuilder.Build(parsed, ackCode) : null;
    }

    /// <summary>
    /// The message's own MSH-7 instant, or null when it does not have one.
    /// </summary>
    /// <remarks>
    /// <see cref="ParsedMessage.StartTime"/> cannot be forwarded as-is. An unparseable message gets a stand-in
    /// built above whose <c>StartTime</c> is <em>now</em>, so passing it through would report the moment of
    /// receipt as the timestamp the sender wrote — a value that looks entirely plausible and is invented. A
    /// parsed message with a missing or unreadable MSH-7 separately carries the
    /// <see cref="DateTimeOffset.MinValue"/> sentinel. Both are "no timestamp", and the feed says so rather
    /// than showing a number.
    /// </remarks>
    private static DateTimeOffset? MessageTimeOf(ParsedMessage message)
        => message.Segment(Hl7Segments.Msh) is null || message.StartTime == DateTimeOffset.MinValue
            ? null
            : message.StartTime;

    /// <summary>
    /// Records why a sink failed, under the same lock as every other write of <see cref="Failure"/>.
    /// </summary>
    /// <remarks>
    /// The status is left alone — the receiver is still receiving, and only its capture has stopped — so this is
    /// <see cref="SetUnlessStopped"/> without the status half, and declines the same way once the run that
    /// received the message has been stopped. <see cref="StatusChanged"/> is raised either way, after the lock,
    /// because the capture state on the descriptor has changed whether or not the reason was written.
    /// </remarks>
    private void ReportSinkFailure(FailureReason failure, CancellationToken runToken)
    {
        lock (_lifetime)
        {
            if (!runToken.IsCancellationRequested)
            {
                Failure = failure;
            }
        }

        StatusChanged?.Invoke();
    }

    /// <summary>
    /// Reports something about <paramref name="run"/>, unless it is no longer the published run — in which case a
    /// stop or a newer start is the newer fact and this one is stale.
    /// </summary>
    /// <remarks>
    /// <see cref="StopAsync"/> unpublishes the run before it writes, and this checks inside the same lock, so the
    /// two possible interleavings both end on <see cref="ReceiverStatus.Stopped"/>: either this wrote first and
    /// the stop overwrote it, or the stop took the run first and this declines. Ordering them by which thread
    /// happened to be later is the defect.
    /// <para>
    /// The run itself rather than its token, because a run can be let go without a stop: a start from
    /// <see cref="ReceiverStatus.Error"/> supersedes the failed run, and a loop from it unwinding late would
    /// otherwise report the old run's failure over the new run's state.
    /// </para>
    /// <para>
    /// A failure gives up the start's claim, which is what lets the next start replace the failed run rather than
    /// find the receiver still owned. <see cref="StatusChanged"/> is raised outside the lock. Its one subscriber
    /// reads the descriptor when it runs rather than being handed a status, so a notification that arrives out of
    /// order still publishes the field's settled value — and holding a lock across a subscriber's code would put
    /// a stranger inside this object's critical section.
    /// </para>
    /// </remarks>
    private void SetUnlessStopped(Run run, ReceiverStatus status, FailureReason? failure)
    {
        lock (_lifetime)
        {
            if (!ReferenceEquals(_run, run))
            {
                return;
            }

            Status = status;
            Failure = failure;
            if (status is ReceiverStatus.Error)
            {
                _started = false;
            }
        }

        StatusChanged?.Invoke();
    }

    #endregion

    #region Public Interface

    /// <param name="receiverId">Identifies this receiver.</param>
    /// <param name="workspaceId">The workspace it belongs to.</param>
    /// <param name="options">Transport, validation and sink configuration.</param>
    /// <param name="transportFactory">Injectable for tests; defaults to the real transport factory.</param>
    /// <param name="codecFactory">Injectable for tests; defaults to picking a codec from the transport.</param>
    /// <param name="fileSystem">
    /// Where a capture file is written. Injectable so rotation can be exercised without a disk; defaults to
    /// the real one.
    /// </param>
    /// <param name="bindTimeout">
    /// How long a Server-role start waits for its listener to report a port before calling the bind failed.
    /// Defaults to 30 seconds, which is a default rather than a law: it is long enough that no bind reaches it
    /// in practice, which is also what makes the branch behind it unreachable in a test that waits it out.
    /// </param>
    public ReceiverEndpoint(string receiverId, Guid workspaceId, ReceiverOptions options,
        Func<TransportOptions, ITransportEndpoint>? transportFactory = null,
        Func<TransportOptions, IHl7Codec>? codecFactory = null,
        IFileSystem? fileSystem = null,
        TimeSpan? bindTimeout = null)
    {
        _bindTimeout = bindTimeout ?? DefaultBindTimeout;
        ReceiverId = receiverId;
        WorkspaceId = workspaceId;
        _options = options;
        _validator = new Hl7Validator(options.Standard);
        // No certificate store in the fallback — see the matching note in StreamManager. A caller that wants TLS
        // supplies a factory carrying one; the Api closes over the DI singleton for both.
        _transportFactory = transportFactory ?? (static transportOptions => TransportFactory.Create(transportOptions, certs: null));
        _codecFactory = codecFactory ?? Hl7Codecs.For;

        // The capture buffer is unconditional, and suppressing the live feed cannot be done by leaving it out:
        // POST /api/receivers/{id}/promote reads this buffer to push a capture into the source library, so a
        // receiver without it has nothing to promote. If a high-volume capture should ever want a file without
        // flooding the feed, stop raising MessageReceived (or stop relaying it in EventRelay) instead — that
        // leaves capture and promotion intact.
        Capture = new CaptureBufferSink(options.CaptureCapacity);
        _sinks.Add(Capture);
        if (!string.IsNullOrWhiteSpace(options.Sinks.FilePath))
        {
            // The sink opens and rolls its own files now, so it is handed a file system rather than a stream.
            _capture = new FileSink(
                fileSystem ?? new FileSystem(),
                options.Sinks.FilePath,
                options.Sinks.FileFormat,
                options.Sinks.Rotation);
            _sinks.Add(_capture);
        }
    }

    public string ReceiverId { get; }
    public Guid WorkspaceId { get; }
    public CaptureBufferSink Capture { get; }
    public ReceiverStatus Status { get; private set; } = ReceiverStatus.Idle;

    /// <summary>
    /// Whether this receiver is listening or connected — started, and not yet stopped or failed.
    /// </summary>
    /// <remarks>
    /// The definition the transition table reads, as <c>StreamInstance.IsLive</c> is the Simulator's: a change to
    /// a live receiver's connection is refused. A Client-role receiver still dialling reads as the status before
    /// its start, so this cannot see it — the same gap the Simulator's has.
    /// </remarks>
    public bool IsLive
        => Status is ReceiverStatus.Listening or ReceiverStatus.Connected;

    /// <summary>
    /// Why this receiver last failed, or null when it has not failed since it was last started or stopped —
    /// named where this application wrote the sentence. A stream holds the same fact on
    /// <c>StreamInstance.Failure</c>, and the two directions keep it alike.
    /// </summary>
    public FailureReason? Failure { get; private set; }

    /// <summary>
    /// Whether this receiver is capturing to disk, and whether that capture has stopped.
    /// </summary>
    /// <remarks>
    /// Published because <see cref="WhenCaptureFull.StopCapturing"/> is otherwise invisible: a receiver whose
    /// capture filled up goes on receiving perfectly, so nothing else about it would look wrong.
    /// </remarks>
    /// <remarks>
    /// Named apart from <see cref="Capture"/>, which is the in-memory buffer feeding analysis and promotion —
    /// a different destination with a different lifetime.
    /// </remarks>
    public CaptureState FileCapture
        => _capture?.State ?? CaptureState.Off;
    public int MessagesReceived
        => _messageCount;
    public int ActiveConnections
        => _run?.Endpoint.ActiveConnections ?? 0;

    /// <summary>
    /// The newest messages received, oldest first, each recorded before <see cref="MessageReceived"/> announces it.
    /// </summary>
    /// <remarks>
    /// The event is pushed to the renderer once and not replayed, so a feed that was not connected when it fired
    /// reads this instead. Apart from <see cref="Capture"/>, which holds the parsed messages for promotion and
    /// analysis but not what the feed shows of each — the acknowledgement sent, the wire time, the size. A stream
    /// keeps the same record on <c>StreamInstance.RecentSends</c>.
    /// </remarks>
    public RecentItems<ReceivedNotification> RecentReceived { get; } = new();

    public event Action<ReceivedNotification>? MessageReceived;
    public event Action? StatusChanged;

    /// <summary>
    /// Starts the receiver. In Server role this returns once the socket is actually bound, so the descriptor it
    /// leaves behind describes a listener that exists — including the port the OS assigned when
    /// <see cref="TransportOptions.Port"/> was 0, and including a bind that failed.
    /// </summary>
    /// <remarks>
    /// Starts from <see cref="ReceiverStatus.Idle"/>, <see cref="ReceiverStatus.Stopped"/> and
    /// <see cref="ReceiverStatus.Error"/>, as a stream starts from its own error. A start of a receiver that is
    /// live, still coming up, or still being stopped is a no-op: what it asks for already holds, or is the stop's
    /// to settle. That includes a second start landing while the first is still building its endpoint or waiting
    /// for its bind, which is what a double click on Start is.
    /// </remarks>
    /// <param name="ct">Cancels the run, and the wait for the bind.</param>
    /// <returns>A task completing when the receiver is listening, dialling out, or has failed to bind.</returns>
    public async Task StartAsync(CancellationToken ct = default)
    {
        TransportOptions transport = _options.Transport;
        if (TryPublish(transport, ct, out Run? failed) is not { } run)
        {
            return;
        }

        // A failed run still holds the endpoint that failed, and starting again means letting go of it — which
        // is what a stop would have done, without saying Stopped in between. Before the new run opens anything,
        // so a fixed port is given back before it is asked for again.
        if (failed is not null)
        {
            await EndAsync(failed).ConfigureAwait(false);
        }

        IHl7Codec codec = _codecFactory(transport);
        if (transport.Role != TransportRole.Server)
        {
            // A client binds nothing, so there is no port to learn and nothing to wait for — and its
            // ListeningPort never completes, so waiting here would hang forever.
            _ = RunClientAsync(run, codec);
            return;
        }

        _ = RunListenAsync(run, codec);
        int port;
        try
        {
            port = await run.Endpoint.ListeningPort.WaitForBindAsync(_bindTimeout, run.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A stop that lands before the bind does. It reaches here two ways — cancelling this token, and
            // disposing the endpoint, which cancels ListeningPort by contract — and neither is a fault: the
            // receiver was asked to stop and it stopped. Saying nothing is what leaves StopAsync owning the
            // status; reporting Error here would race it, and win about half the time.
            return;
        }
        catch (Exception ex)
        {
            // A bind that could not succeed, or one that outlasted the bind timeout. The listen loop reports this
            // too, but reaching it from here is what lets the *start* answer with the failure rather than with
            // a Listening state that was never true.
            SetUnlessStopped(run, ReceiverStatus.Error, FailureReason.Of(ex));
            return;
        }

        // The port and the status move together, under the lock, because a stop arriving between them would
        // otherwise leave the descriptor reporting a port that nothing is bound to.
        lock (_lifetime)
        {
            if (!ReferenceEquals(_run, run))
            {
                return;
            }

            _boundPort = port;
            Status = ReceiverStatus.Listening;
            Failure = null;
        }

        StatusChanged?.Invoke();
    }

    public async Task StopAsync()
    {
        // Unpublished before anything else, so from here the run cannot report: every guarded write checks that
        // it is still the published run, inside the same lock this takes.
        //
        // Anything that was started settles to Stopped. A receiver that never started stays Idle — and "was
        // started" is what holding a run says, rather than what the status says: a stop landing inside a *first*
        // start finds the status still Idle, which is precisely the case that must not be left reporting the
        // start's error.
        Run? run;
        lock (_lifetime)
        {
            run = _run;
            _run = null;
        }

        if (run is null)
        {
            return;
        }

        // Cancelled first, so a start still waiting on the bind or the dial unwinds quietly.
        await EndAsync(run).ConfigureAwait(false);

        lock (_lifetime)
        {
            // A start that landed while this was letting go owns the status now, and its run is published. Only a
            // receiver whose run had failed admits one, since a live run's claim is held until the line below.
            if (_run is not null)
            {
                return;
            }

            _started = false;
            _boundPort = null; // nothing is bound any more, so the descriptor reverts to what is configured
            Status = ReceiverStatus.Stopped;
            Failure = null;
        }

        StatusChanged?.Invoke();
    }

    /// <summary>
    /// Replaces the connection this receiver binds on its next start.
    /// </summary>
    /// <remarks>
    /// <b>Refused while the receiver is live</b>: the run goes on over the socket it opened, so the descriptor
    /// would report a connection nothing is using. The Simulator's <c>StreamInstance.SetTransport</c> refuses the
    /// same change in the same states. A receiver in <see cref="ReceiverStatus.Error"/> takes it, because changing
    /// the connection is how a bad port or host is put right.
    /// </remarks>
    /// <param name="transport">The connection to use from the next start.</param>
    /// <exception cref="InvalidStateRefusal">The receiver is listening or connected.</exception>
    public void Reconfigure(TransportOptions transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (IsLive)
        {
            throw new InvalidStateRefusal(
                ReceiverRefusalKinds.ReceiverNotStopped,
                $"Stop the receiver before changing its connection; it is {Status}.",
                new Dictionary<string, string> { ["status"] = Status.ToString() });
        }

        _options = _options with { Transport = transport };
        StatusChanged?.Invoke(); // the descriptor's transport changed even though the status did not
    }

    public ReceiverDescriptor Descriptor
    {
        get
        {
            lock (_lifetime)
            {
                return new(
                    ReceiverId, WorkspaceId, _options.Transport.Protocol, _options.Transport.Role,
                    _boundPort ?? _options.Transport.Port,
                    Status, ActiveConnections, MessagesReceived, _options.Transport, Failure, FileCapture,
                    Capture.Dropped);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        foreach (ISink sink in _sinks)
        {
            await sink.DisposeAsync().ConfigureAwait(false);
        }
    }

    #endregion
}
