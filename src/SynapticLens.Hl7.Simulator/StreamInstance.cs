using System.Text;
using SynapticLens.Core.Failures;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Core.Streaming;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Hl7.Simulator;

/// <summary>
/// One playback instance: a (substituted) message set + built schedule + transport, wrapping a Core
/// <see cref="IStreamRunnable"/> plus HL7 metadata. Forwards runnable events upward.
/// </summary>
public sealed class StreamInstance : IAsyncDisposable
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private readonly Hl7Validator _validator;

    private IStreamRunnable? _runnable;

    // The endpoint this stream is coming up on or running over — a listener in Server role, a dial in Client
    // role — and the token that ends whatever the start is waiting on, for as long as this instance is the
    // thing an operator stops. Both stay null on the out-of-process path, where the worker owns its socket and
    // stopping the worker ends it.
    private ITransportEndpoint? _endpoint;
    private CancellationTokenSource? _hold;

    // Serializes taking and giving up the two fields above. They are read, awaited on, and nulled across
    // several awaits, so two callers interleaving leave one of them reading what the other has already
    // cleared — and there are three callers, not two: a stop, a disposal, and a start superseding another.
    // A SemaphoreSlim rather than a Lock because the section awaits a dispose and a cancellation, which a
    // Lock cannot span.
    private readonly SemaphoreSlim _endpointGate = new(1, 1);

    // Guards the status and the failure that explains it. Every write of either is under it — SetStatus takes it
    // — and so is every decision that reads the status and then changes it, so a run finishing, failing or being
    // paused on another thread cannot land between the reading and the writing. The descriptor reads under it
    // too, so no snapshot pairs a new status with an old reason. Reentrant, which is what lets a section holding
    // it write through SetStatus.
    private readonly Lock _outcome = new();

    private volatile StreamStatus _status = StreamStatus.Idle;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Gives up the endpoint, if this instance is holding one.
    /// </summary>
    /// <remarks>
    /// Cancel before dispose: in Server role the token is what releases the handler holding each accepted
    /// channel open, so cancelling first lets those unwind through their own exit rather than being torn down
    /// from underneath. It is also what lets a start still waiting — on a bind in Server role, on a dial in
    /// Client role — see that a stop arrived, so the ordering is a correctness rule rather than only a tidy
    /// teardown. Idempotent, because a stop, a disposal and a start superseding another all come through here
    /// and any of them may be second.
    /// </remarks>
    /// <returns>
    /// Whether there was an endpoint to give up. This instance's only record that a start actually happened,
    /// which <see cref="StopAsync"/> needs and the status cannot supply.
    /// </returns>
    private async ValueTask<bool> ReleaseEndpointAsync()
    {
        await _endpointGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await ReleaseHeldAsync().ConfigureAwait(false);
        }
        finally
        {
            _endpointGate.Release();
        }
    }

    /// <summary>
    /// The release itself, with the gate already taken.
    /// </summary>
    /// <remarks>
    /// Split out because <see cref="HoldEndpointAsync"/> releases while holding the gate, and a semaphore is
    /// not reentrant: calling the public form from inside the section would deadlock against itself.
    /// </remarks>
    private async ValueTask<bool> ReleaseHeldAsync()
    {
        bool held = _endpoint is not null;
        if (_hold is not null)
        {
            await _hold.CancelAsync().ConfigureAwait(false);
            _hold.Dispose();
            _hold = null;
        }

        if (_endpoint is not null)
        {
            await _endpoint.DisposeAsync().ConfigureAwait(false);
            _endpoint = null;
        }

        // Nothing is bound any more, so the descriptor goes back to describing the configured connection alone.
        // BoundPort says it is null when the stream is not listening, and a stopped stream still reporting one
        // names a socket that no longer exists — to an operator about to dial it.
        BoundPort = null;
        return held;
    }

    /// <summary>
    /// What is wrong with the acknowledgement that came back, if anything.
    /// </summary>
    /// <remarks>
    /// Two questions, answered by two different things. Structure — does it carry the MSA an acknowledgement
    /// requires — is a property of the message alone, so <see cref="Hl7Validator"/> answers it. Correlation —
    /// does MSA-2 name the message just sent — needs both messages, which the validator's single-message
    /// contract cannot express, so <see cref="AckInspector"/> answers that.
    /// <para>
    /// Silence yields nothing: whether an unacknowledged send is a defect depends on the acknowledgement the
    /// sender asked for in MSH-15/16, and the feed already reports it as <c>NoAck</c>.
    /// </para>
    /// </remarks>
    private IReadOnlyList<ValidationResult> ReviewAck(SentNotification n)
    {
        if (!ValidateAcks || n.RawResponse is null || n.RawResponse.Length == 0)
        {
            return [];
        }

        string text = Encoding.UTF8.GetString(n.RawResponse).Trim('\r', '\n');
        ParsedMessage ack;
        try
        {
            ack = _parser.Parse(text, n.SourceIndex);
        }
        catch
        {
            // Unparseable. A stand-in rather than a finding of its own: the validator's missing-MSH rule is
            // already the way this application says "that is not a message", and inventing a second one would
            // give the same defect two names. The Receiver's inbound path builds the same stand-in.
            ack = new ParsedMessage(n.SourceIndex, text, new Dictionary<string, List<string[]>>(), string.Empty,
                DateTimeOffset.UtcNow, null, null, n.RawResponse.Length);
        }

        // The id this send actually carried: the one written into it when the stream issues fresh control ids,
        // otherwise the source's own. Comparing against the source's regardless would report every rewritten
        // send as answered about something else.
        string sent = n.SendIdentifier
            ?? (n.SourceIndex < Messages.Count ? Messages[n.SourceIndex].Field(Hl7Segments.Msh, 10) : string.Empty);
        return [.. _validator.Validate(ack), .. AckInspector.Correlate(ack, sent)];
    }

    /// <summary>
    /// One send as the feed describes it: the transport's facts, the acknowledgement's findings, and what the
    /// message was — read now, while <see cref="Messages"/> is still the set that was sent.
    /// </summary>
    private SentMessage Describe(SentNotification n)
    {
        // One lookup for everything read off the message, rather than one per field.
        ParsedMessage? message = n.SourceIndex < Messages.Count ? Messages[n.SourceIndex] : null;
        return new SentMessage(
            n,
            ReviewAck(n),
            MsgType: message?.MsgType ?? string.Empty,
            // The id the send actually carried when the stream issues fresh ones, since that is the id an ACK names.
            ControlId: n.SendIdentifier ?? message?.Field(Hl7Segments.Msh, 10) ?? string.Empty,
            // MSH-3..6 come from the message, not from the stream's connection settings, so they vary across a set.
            Sender: Routing(message, 3, 4),
            Receiver: Routing(message, 5, 6),
            // Read through the accessor rather than split here, because splitting components before repetitions
            // turns two identifiers into one wrong one.
            PatientId: message?.Component(Hl7Segments.Pid, 3, 1) ?? string.Empty,
            MessageTime: message is null ? null : MessageTimeOf(message));
    }

    /// <summary>
    /// Two MSH fields joined by a pipe, as the Receiver reports its own routing pair.
    /// </summary>
    /// <remarks>
    /// A pipe rather than two columns because an application and its facility are read together, and the shared
    /// feed column expects one string.
    /// </remarks>
    private static string Routing(ParsedMessage? message, int appPosition, int facilityPosition)
        => message is null
            ? string.Empty
            : $"{message.Field(Hl7Segments.Msh, appPosition)}|{message.Field(Hl7Segments.Msh, facilityPosition)}";

    /// <summary>
    /// The message's own MSH-7 instant, or null when it does not have one.
    /// </summary>
    /// <remarks>
    /// <see cref="ParsedMessage.StartTime"/> is not forwarded as-is: it carries
    /// <see cref="DateTimeOffset.MinValue"/> when MSH-7 was missing or unreadable, and a feed rendering that
    /// would show year 0001 as a timestamp. The Receiver's side makes the same distinction, for the same reason.
    /// </remarks>
    private static DateTimeOffset? MessageTimeOf(ParsedMessage message)
        => message.Segment(Hl7Segments.Msh) is null || message.StartTime == DateTimeOffset.MinValue
            ? null
            : message.StartTime;

    /// <summary>
    /// Records why this stream failed and raises <see cref="Errored"/>. The one way a failure is reported.
    /// </summary>
    /// <remarks>
    /// Four places report a failure — a dial, a bind, a peer connecting, and a run that faults — and they are
    /// separate code paths. Routing each through here, rather than each raising the event and setting
    /// <see cref="Failure"/> itself, is what keeps a new one from reporting a failure the listing never shows.
    /// The status is the caller's: a failed dial or bind has already stopped the stream, while a faulted run is
    /// an <see cref="StreamStatus.Error"/>, which it passes here rather than setting itself.
    /// <para>
    /// <b>The reason is recorded before the status, and together with it.</b> Setting <see cref="StreamStatus.Error"/>
    /// first left a window — the reason is read off the exception in between — in which a descriptor showed a
    /// faulted stream with no reason at all, and the renderer refreshes the listing on exactly this event. So the
    /// reason is worked out before anything changes, and the pair is written under the lock
    /// <see cref="Descriptor"/> reads under. The event is raised outside it: its subscribers are other objects'
    /// code, and none of it belongs inside this one's critical section.
    /// </para>
    /// </remarks>
    /// <param name="failure">What went wrong.</param>
    /// <param name="status">The status the failure leaves the stream in, or null to leave the status as it is.</param>
    internal void ReportFailure(Exception failure, StreamStatus? status = null)
    {
        FailureReason reason = FailureReason.Of(failure);
        lock (_outcome)
        {
            Failure = reason;
            if (status is { } settled)
            {
                SetStatus(settled);
            }
        }

        Errored?.Invoke(this, failure);
    }

    /// <summary>
    /// The one way <see cref="Status"/> is written, under the lock the failure is recorded under.
    /// </summary>
    /// <remarks>
    /// Request threads and the run's own callbacks all write the status, and a write outside that lock could land
    /// between another caller's test of the status and its change of it. A caller that tests before it writes
    /// takes the lock itself, around both; it is reentrant, so the write here still goes through.
    /// </remarks>
    private void SetStatus(StreamStatus status)
    {
        lock (_outcome)
        {
            _status = status;
        }
    }

    /// <summary>
    /// Forgets the last failure, because a new attempt is starting and the reason described the one before it.
    /// </summary>
    internal void ClearFailure()
    {
        lock (_outcome)
        {
            Failure = null;
        }
    }

    /// <summary>
    /// Refuses <paramref name="change"/> while this stream is live.
    /// </summary>
    /// <remarks>
    /// One refusal for every change that needs the stream stopped — the source, the connection and the schedule
    /// — because each describes the run, and changing one under a run leaves the descriptor naming something the
    /// run is not using. The status that blocked it travels as a parameter, so a renderer writes one sentence.
    /// </remarks>
    /// <param name="change">What was asked for, as the refusal's sentence says it.</param>
    /// <exception cref="InvalidStateRefusal">The stream is running, paused or listening.</exception>
    private void RefuseWhileLive(string change)
    {
        if (IsLive)
        {
            throw new InvalidStateRefusal(
                StreamRefusalKinds.StreamNotStopped,
                $"Stop the stream before changing its {change}; it is {Status}.",
                new Dictionary<string, string> { ["status"] = Status.ToString() });
        }
    }

    /// <summary>
    /// The refusal for a pause or a resume with no run under it to act on.
    /// </summary>
    /// <param name="action">What was asked for, as the refusal's sentence says it.</param>
    private InvalidStateRefusal NotRunning(string action)
        => new(
            StreamRefusalKinds.StreamNotRunning,
            $"The stream has no run to {action}; it is {Status}.",
            new Dictionary<string, string> { ["status"] = Status.ToString() });

    #endregion

    #region Public Interface

    public StreamInstance(string streamId, Guid workspaceId, string name, string templateId,
        IReadOnlyList<ParsedMessage> messages, IReadOnlyList<FieldSubstitution> substitutions,
        IReadOnlyList<SubstitutionWarning> substitutionWarnings, bool validateAcks = true,
        Hl7Standard? standard = null, bool freshControlIds = false)
    {
        ValidateAcks = validateAcks;
        FreshControlIds = freshControlIds;
        _validator = new Hl7Validator(standard);
        StreamId = streamId;
        WorkspaceId = workspaceId;
        Name = name;
        TemplateId = templateId;
        Messages = messages;
        Substitutions = substitutions;
        SubstitutionWarnings = substitutionWarnings;
    }

    public string StreamId { get; }
    public Guid WorkspaceId { get; }
    public string Name { get; }

    /// <summary>
    /// The conformance target this stream judges acknowledgements against, as it was <em>resolved</em>.
    /// </summary>
    /// <remarks>
    /// Exposed because the caller that created the stream may have named no target at all and been given the
    /// default: only the resolved value can say what the stream will actually apply, which is what lets the
    /// creating endpoint report the parts of it this build cannot honour.
    /// </remarks>
    public Hl7Standard Standard
        => _validator.Standard;

    // Settable only through SetSource, which is where the rules about when a repoint is safe live.
    public string TemplateId { get; private set; }
    public IReadOnlyList<ParsedMessage> Messages { get; private set; }
    public IReadOnlyList<FieldSubstitution> Substitutions { get; private set; }
    public IReadOnlyList<SubstitutionWarning> SubstitutionWarnings { get; private set; }

    /// <summary>
    /// Whether each acknowledgement received is checked, structurally and against the message it answers.
    /// </summary>
    /// <remarks>
    /// Per-stream rather than per-application, mirroring the Receiver's <c>ValidateOnReceive</c> — and for the
    /// same reason it is a switch at all: checking costs a parse and a validation pass per message, which is
    /// real at the rates that put a stream on the worker path in the first place. One workspace can hold a
    /// high-rate soak stream with this off and a conformance stream with it on.
    /// </remarks>
    public bool ValidateAcks { get; }

    /// <summary>
    /// Whether every send carries a new MSH-10 rather than the source's.
    /// </summary>
    /// <remarks>
    /// Off by default, so replay stays byte-for-byte what the source held. On, it is what lets a replay loop
    /// against a receiver that discards a control id it has already seen — which would otherwise keep the first
    /// send and quietly drop every one after it. Held here rather than in the schedule's options because it is
    /// a property of the stream and not of its timing, and every schedule rebuilt for this stream has to honour
    /// it: <see cref="StreamManager"/> reads it on each build.
    /// </remarks>
    public bool FreshControlIds { get; }

    /// <summary>
    /// <paramref name="message"/> as it went out under <paramref name="controlId"/> — the message unchanged when
    /// no id is given, or when it is the one the message already carries.
    /// </summary>
    /// <remarks>
    /// A stream issuing <see cref="FreshControlIds"/> stores each message once but sends it under a new MSH-10
    /// every time, and keeps no record of each send's bytes: the id is all that differs, and the feed reports it.
    /// So the message a send carried is rebuilt from the stored one and that id, through the same substitution
    /// every other field write uses.
    /// </remarks>
    /// <param name="message">The stored message.</param>
    /// <param name="controlId">The MSH-10 the send carried, as its feed row reports it.</param>
    public static ParsedMessage AsSent(ParsedMessage message, string? controlId)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrEmpty(controlId) || controlId == message.Field(Hl7Segments.Msh, 10))
        {
            return message;
        }

        // A substitutor per call rather than one shared: this is reached from concurrent requests, and it is
        // cheap next to the parse it performs.
        (IReadOnlyList<ParsedMessage> sent, _) = new FieldSubstitutor().Apply(
            [message], [new FieldSubstitution($"{Hl7Segments.Msh}.10", controlId)]);
        return sent[0];
    }

    public SendSchedule? Schedule { get; private set; }

    /// <summary>
    /// The replay options <see cref="Schedule"/> was built from, or null before one has been built.
    /// </summary>
    /// <remarks>
    /// Kept so the schedule can be rebuilt without the caller restating how — which is what lets the source be
    /// changed from a picker rather than from a second copy of the timing form.
    /// </remarks>
    public ReplayOptions? Replay { get; private set; }

    // Settable only through SetTransport, which refuses while the stream is live.
    public TransportOptions? Transport { get; private set; }

    /// <summary>
    /// The port this stream is listening on while it waits for a peer, or null when it is not listening.
    /// </summary>
    /// <remarks>
    /// Only a Server-role stream binds anything. It matters most when <see cref="TransportOptions.Port"/> is
    /// configured as 0: the operating system picks the port, and the peer cannot dial in without being told
    /// which — so this is published as soon as the socket binds rather than when the stream starts sending.
    /// </remarks>
    public int? BoundPort { get; internal set; }
    // Derived rather than stored: it is one field of the options the schedule was built from, and keeping a
    // second copy is how the two come to disagree.
    public int LoopCount
        => Replay?.LoopCount ?? 0;

    /// <summary>
    /// Where this stream stands.
    /// </summary>
    /// <remarks>
    /// Written only through <see cref="SetStatus"/>.
    /// </remarks>
    public StreamStatus Status
        => _status;

    /// <summary>
    /// Whether this stream is running, paused or listening — started, and not yet stopped, finished or failed.
    /// </summary>
    /// <remarks>
    /// The one definition the transition table reads: a start of a live stream is a no-op, and a change to its
    /// source, connection or schedule is refused. A Client-role stream still dialling reads as the status before
    /// its start, so this cannot see it; the instance already holds the endpoint it is dialling, so a stop
    /// releases it.
    /// </remarks>
    public bool IsLive
        => Status is StreamStatus.Running or StreamStatus.Paused or StreamStatus.Listening;

    public int LoopNumber { get; private set; }

    /// <summary>
    /// Why this stream last failed, or null when it has not failed since it was last started or stopped — named
    /// where this application wrote the sentence, so a renderer can say it in the reader's language.
    /// </summary>
    /// <remarks>
    /// Held here rather than only raised, because an event is gone the moment it fires: a listing refreshed
    /// after <see cref="Errored"/> — which is what the renderer does — had nothing to show. It matters most for a
    /// failed dial, which leaves the stream <see cref="StreamStatus.Stopped"/> rather than
    /// <see cref="StreamStatus.Error"/>, so the status alone reads as though the operator had stopped it. The
    /// Receiver holds the same fact on <c>ReceiverEndpoint.Failure</c>, and the two directions keep it alike.
    /// <para>
    /// Set only through <see cref="ReportFailure"/>, so no place a failure is reported can forget to record it.
    /// </para>
    /// </remarks>
    public FailureReason? Failure { get; private set; }

    /// <summary>
    /// The newest sends, oldest first, each recorded before <see cref="MessageSent"/> announces it.
    /// </summary>
    /// <remarks>
    /// The event is pushed to the renderer once and not replayed, so a feed that was not connected when it fired
    /// reads this instead. The Receiver keeps the same record on <c>ReceiverEndpoint.RecentReceived</c>.
    /// </remarks>
    public RecentItems<SentMessage> RecentSends { get; } = new();

    public event Action<StreamInstance, SentMessage>? MessageSent;
    public event Action<StreamInstance>? Completed;
    public event Action<StreamInstance, Exception>? Errored;

    /// <summary>
    /// Gives this stream the schedule it will replay, and the options it was built from.
    /// </summary>
    /// <remarks>
    /// <b>Refused while the stream is live</b>, because it moves the status: a live stream given a schedule would
    /// read <see cref="StreamStatus.Scheduled"/> while its run went on sending the old one, and a start would then
    /// begin a second run beside it.
    /// </remarks>
    /// <exception cref="InvalidStateRefusal">The stream is running, paused or listening.</exception>
    public void SetSchedule(SendSchedule schedule, ReplayOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_outcome)
        {
            RefuseWhileLive("schedule");
            Schedule = schedule;
            Replay = options;
            SetStatus(schedule.HasBlockingWarnings ? StreamStatus.Error : StreamStatus.Scheduled);
        }
    }

    /// <summary>
    /// Points this stream at a different source: new messages, and the substitutions they were produced with.
    /// </summary>
    /// <remarks>
    /// <b>Refused while the stream is live</b>, and that is a correctness rule rather than caution.
    /// <see cref="ReviewAck"/> correlates each acknowledgement against <c>Messages[SourceIndex]</c>, so
    /// exchanging the set mid-run would check acknowledgements against messages that were never sent — reporting
    /// conformance failures that are artefacts of the edit, with nothing failing to say so. The caller stops the
    /// stream first, exactly as it must to change the connection.
    /// <para>
    /// The schedule is deliberately <em>not</em> cleared here. It is precomputed from the messages, so it is now
    /// stale — but rebuilding it needs the schedule builder, which lives a layer up in
    /// <see cref="StreamManager"/>. That caller rebuilds immediately; this stays the state change alone.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidStateRefusal">The stream is running, paused or listening.</exception>
    public void SetSource(string templateId, IReadOnlyList<ParsedMessage> messages,
        IReadOnlyList<FieldSubstitution> substitutions, IReadOnlyList<SubstitutionWarning> substitutionWarnings)
    {
        RefuseWhileLive("source");
        TemplateId = templateId;
        Messages = messages;
        Substitutions = substitutions;
        SubstitutionWarnings = substitutionWarnings;
    }

    /// <summary>
    /// Replaces the connection this stream sends over from its next start.
    /// </summary>
    /// <remarks>
    /// <b>Refused while the stream is live</b>, for the reason <see cref="SetSource"/> is: the run goes on over the
    /// endpoint it opened, so the descriptor would report a connection nothing is using. The Receiver's
    /// <c>ReceiverEndpoint.Reconfigure</c> refuses the same change in the same states, because the change is not
    /// direction-specific.
    /// </remarks>
    /// <param name="transport">The connection to use from the next start.</param>
    /// <exception cref="InvalidStateRefusal">The stream is running, paused or listening.</exception>
    public void SetTransport(TransportOptions transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        RefuseWhileLive("connection");
        Transport = transport;
    }

    /// <summary>
    /// Bound and waiting for a peer — a Server-role stream's state between start and the first connection.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="StartAsync"/> because there is no runnable yet: the channel to send over does
    /// not exist until something connects. Before this state existed the start had nowhere to stop, which is
    /// why it blocked.
    /// </remarks>
    public void MarkListening()
        => SetStatus(StreamStatus.Listening);

    /// <summary>
    /// Takes ownership of the socket this stream is coming up on — a listener binding or a dial in flight — so
    /// that stopping the stream releases it.
    /// </summary>
    /// <remarks>
    /// Called **before** the bind or the dial is awaited rather than after it succeeds, which is the whole
    /// point: a stop landing inside that await would otherwise find an instance holding nothing, release
    /// nothing, and leave a socket with no reference to it. Ownership therefore starts when the resources do,
    /// and <see cref="StopAsync"/> is what closes them however the start turns out.
    /// <para>
    /// **Whatever was already held is released first**, for the reason <see cref="StartAsync"/> stops a
    /// runnable it supersedes: an endpoint this instance stops pointing at is one nothing can ever close. Two
    /// starts reach here without a stop between them — a second start landing while the first is still
    /// dialling, which the status guard cannot see because a dialling stream is still
    /// <see cref="StreamStatus.Scheduled"/>, and a start on a stream that ran to
    /// <see cref="StreamStatus.Complete"/> and is still holding the socket it finished on. Releasing also
    /// cancels the superseded start, which then unwinds through its own quiet exit.
    /// </para>
    /// </remarks>
    /// <param name="endpoint">The endpoint being bound or dialled.</param>
    /// <param name="hold">
    /// The token that ends whatever the start is waiting on, and that holds a listener's accepted channels
    /// open for as long as the endpoint lives.
    /// </param>
    public async ValueTask HoldEndpointAsync(ITransportEndpoint endpoint, CancellationTokenSource hold)
    {
        await _endpointGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ReleaseHeldAsync().ConfigureAwait(false);
            _endpoint = endpoint;
            _hold = hold;
        }
        finally
        {
            _endpointGate.Release();
        }
    }

    /// <summary>
    /// Binds <paramref name="runnable"/> as this instance's run unit and starts it. Any previous runnable is
    /// stopped and released first: it stays subscribed to this instance's events, so leaving one running would
    /// orphan it — still emitting <see cref="MessageSent"/> with nothing left pointing at it to stop.
    /// </summary>
    /// <param name="runnable">The run unit to bind and start.</param>
    /// <param name="epoch">The instant the schedule's offsets are measured from.</param>
    /// <param name="initialStatus">
    /// What the stream is once the runnable is going. <see cref="StreamStatus.Running"/> for anything holding a
    /// channel already; <see cref="StreamStatus.Listening"/> for a Server-role worker, which has been handed the
    /// transport and is still binding out of process — saying Running there would claim a peer that has not
    /// arrived. The first send promotes it.
    /// </param>
    public async Task StartAsync(IStreamRunnable runnable, DateTimeOffset epoch, StreamStatus initialStatus = StreamStatus.Running)
    {
        if (_runnable is not null)
        {
            await _runnable.StopAsync().ConfigureAwait(false);
            await _runnable.DisposeAsync().ConfigureAwait(false);
        }

        runnable.Sent += n =>
        {
            // A worker that was waiting for a peer has plainly got one now.
            lock (_outcome)
            {
                if (Status is StreamStatus.Listening)
                {
                    SetStatus(StreamStatus.Running);
                }
            }

            // Kept before it is announced, so anything that heard of this send can also read it back: a view whose
            // connection was not yet up re-reads the record once it is, and a gap here would be a gap in its feed.
            SentMessage sent = Describe(n);
            RecentSends.Add(sent);
            MessageSent?.Invoke(this, sent);
        };
        runnable.Looped += n => LoopNumber = n;
        runnable.Completed += () => { SetStatus(StreamStatus.Complete); Completed?.Invoke(this); };
        runnable.Errored += ex => ReportFailure(ex, StreamStatus.Error);

        // Together, so a pause never finds the new status beside the old runnable.
        lock (_outcome)
        {
            _runnable = runnable;
            SetStatus(initialStatus);
        }

        await runnable.StartAsync(epoch).ConfigureAwait(false);
    }

    /// <summary>
    /// Holds a running stream's timeline. A no-op on a stream already paused.
    /// </summary>
    /// <remarks>
    /// Only <see cref="StreamStatus.Running"/> has a timeline to hold. Anything else is refused rather than marked
    /// paused: a stream that read <see cref="StreamStatus.Paused"/> with no run under it counted as live, so the
    /// next start answered as though it had started and sent nothing. <see cref="StreamStatus.Listening"/> is
    /// refused too — its schedule's clock starts when a peer connects, so there is nothing yet to hold.
    /// <para>
    /// <b>Decided, written and passed on under one lock</b>, because the run reports on its own thread: a run
    /// finishing between this reading Running and writing Paused would leave a finished stream reading Paused —
    /// live, so a start would be a no-op and only a stop could recover it. <b>The status is written before the
    /// runnable is told</b>, so whatever the run reports in answer is the later write and stands. The runnable's
    /// pause is a flag or a line to a worker; it waits on nothing, so holding the lock across it holds no one for
    /// long.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidStateRefusal">The stream is not running.</exception>
    public void Pause()
    {
        lock (_outcome)
        {
            if (Status is StreamStatus.Paused)
            {
                return;
            }

            if (Status is not StreamStatus.Running || _runnable is null)
            {
                throw NotRunning("pause");
            }

            SetStatus(StreamStatus.Paused);
            _runnable.Pause();
        }
    }

    /// <summary>
    /// Releases a paused stream's timeline. A no-op on a stream already running.
    /// </summary>
    /// <remarks>
    /// Ordered as <see cref="Pause"/> is, and for the same reason: a run that fails as it is resumed reports
    /// <see cref="StreamStatus.Error"/> after this has written Running, rather than before it.
    /// </remarks>
    /// <exception cref="InvalidStateRefusal">The stream is neither paused nor running.</exception>
    public void Resume()
    {
        lock (_outcome)
        {
            if (Status is StreamStatus.Running)
            {
                return;
            }

            if (Status is not StreamStatus.Paused || _runnable is null)
            {
                throw NotRunning("resume");
            }

            SetStatus(StreamStatus.Running);
            _runnable.Resume();
        }
    }

    public async Task StopAsync()
    {
        if (_runnable is not null)
        {
            await _runnable.StopAsync().ConfigureAwait(false);
        }

        bool released = await ReleaseEndpointAsync().ConfigureAwait(false);

        // The test and the write under one lock, so a run reporting Complete or Error between them is not
        // overwritten by a Stopped decided from the status before it.
        lock (_outcome)
        {
            // A stop acknowledges whatever failed, as it does for a receiver. The failed dial and bind stop the
            // stream before they report, so their reason is recorded after this and survives it.
            Failure = null;

            // Listening belongs in this set for the same reason Running does: it is a live state the operator can
            // stop. Leaving it out meant a Server-role stream that nobody had connected to went on reporting that
            // it was waiting for a peer after it had been stopped — and the release above is what makes saying
            // Stopped true rather than merely tidier.
            //
            // The second clause is for a stop that lands inside a *first* bind: it never reached Listening, so
            // the status is still whatever preceded the start, and testing the status alone reports a stopped
            // stream as Scheduled. Holding the socket is what says a start happened, rather than what the status
            // says — the same rule the Receiver states as "a start happened is what having an endpoint says".
            // Complete and Error are deliberately not in either clause: both are verdicts on a run that got
            // somewhere, and overwriting Complete would claim the operator cut short a stream that had delivered
            // every message.
            if (Status is StreamStatus.Running or StreamStatus.Paused or StreamStatus.Listening
                || (released && Status is StreamStatus.Idle or StreamStatus.Scheduled))
            {
                SetStatus(StreamStatus.Stopped);
            }
        }
    }

    public StreamDescriptor Descriptor
    {
        get
        {
            // Under the lock a failure is recorded under, so the status and its reason come from the same moment.
            lock (_outcome)
            {
                return new(
                    StreamId, WorkspaceId, Name, TemplateId, Messages.Count, Status, LoopNumber, Substitutions,
                    Transport, BoundPort, Failure);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_runnable is not null)
        {
            // Stop explicitly before releasing. Today's runnables stop inside DisposeAsync, but relying on
            // that would leave a future implementation free to strand a still-sending runner behind a
            // removed instance — the exact orphan this lifecycle guards against.
            await _runnable.StopAsync().ConfigureAwait(false);
            await _runnable.DisposeAsync().ConfigureAwait(false);
        }

        // A stream removed while still listening never reaches StopAsync, so the socket has to be given back
        // from here too.
        await ReleaseEndpointAsync().ConfigureAwait(false);

        // After the last release, never before: the release takes it.
        _endpointGate.Dispose();
    }

    #endregion
}
