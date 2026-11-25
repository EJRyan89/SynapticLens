using System.Diagnostics;
using System.Text;
using SynapticLens.Core.Net;

namespace SynapticLens.Core.Timing;

public enum ExecutorState
{
    Idle,
    Running,
    Paused,
    Stopped,
    Complete
}

/// <summary>
/// One message sent, and what came back — metadata only, with the full content fetched on demand.
/// </summary>
/// <param name="SourceIndex">Index of the message in its source set.</param>
/// <param name="LoopNumber">Which replay loop this send belongs to.</param>
/// <param name="SentAtUtc">When the send happened.</param>
/// <param name="ByteLength">Size of the payload sent.</param>
/// <param name="Ack">The acknowledgement outcome, as parsed by the codec.</param>
/// <param name="RawResponse">
/// The acknowledgement's bytes, or null when nothing came back.
///
/// Carried through Core as opaque bytes: Core is protocol-agnostic and must never learn HL7, so it
/// transports the response without inspecting it and whoever understands the protocol validates it. Before
/// this the bytes stopped at <see cref="SendResult"/> and only the parsed code reached
/// the caller — enough to say *whether* a message was acknowledged, not whether the acknowledgement was any
/// good.
/// </param>
/// <param name="SendIdentifier">
/// The identifier this send carried in its slot's <see cref="SendSlot.IdentifierSpan"/>, or null when the slot
/// was sent verbatim. Reported rather than recomputed: it is the only record of what went out, and whatever
/// correlates a response with its request has to compare against the value sent, not the one frozen in the
/// schedule.
/// </param>
public sealed record SentNotification(
    int SourceIndex,
    int LoopNumber,
    DateTimeOffset SentAtUtc,
    int ByteLength,
    AckCode Ack,
    byte[]? RawResponse = null,
    string? SendIdentifier = null);

/// <summary>
/// Walks a <see cref="SendSchedule"/>, firing each slot's payload at its absolute time
/// (epoch + offset), drift-corrected via <see cref="Stopwatch"/>. Supports pause/resume (no skipped
/// slots — the timeline shifts by the paused duration), looping, and stop. Protocol-agnostic: sends
/// through an <see cref="IMessageChannel"/>.
/// </summary>
public sealed class ScheduleExecutor
{
    #region Non-Public Data Members

    private readonly SendSchedule _schedule;
    private readonly IMessageChannel _channel;
    private readonly int _loopCount; // 0 = infinite

    private readonly TimerResolution _timerResolution;
    private readonly TimeProvider _clock;

    // The state, the gate a pause holds the run on, and the paused time, as one reference that is only ever
    // replaced whole. Read without a lock — the run reads it on every turn of its wait loop — and changed only by
    // an exchange, so no reader can see a state paired with a gate from a different moment.
    private Phase _phase = new(ExecutorState.Idle, null, 0, 0);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Where the run stands: its state, the gate holding it while paused, and how long it has been paused.
    /// </summary>
    /// <remarks>
    /// <b>One reference rather than three fields, because the defect is the three disagreeing.</b> With the state
    /// and the gate held apart, a <see cref="Resume"/> landing between a pause's state write and its gate swap
    /// completes the gate being replaced, and the run goes on to wait on a fresh one nothing will ever complete
    /// while <see cref="State"/> reads Running. Replacing a whole phase by compare-exchange makes that pairing
    /// unrepresentable rather than unlikely: a paused phase's gate is completed by the resume that replaced it, so
    /// it is always the gate the run is waiting on.
    /// <para>
    /// <b>Compared by reference, never with <c>==</c>.</b> A record's <c>==</c> is value equality, and two running
    /// phases a sub-millisecond pause apart are equal by value — so testing an exchange's result with it reports a
    /// lost exchange as won, and the pause that lost is silently dropped.
    /// </para>
    /// </remarks>
    /// <param name="State">What <see cref="ScheduleExecutor.State"/> reports.</param>
    /// <param name="Hold">
    /// The gate holding the run, completed by the resume that ends this phase; null unless paused.
    /// </param>
    /// <param name="PausedAt">The clock's timestamp when this pause began; zero unless paused.</param>
    /// <param name="PausedMs">
    /// Every completed pause so far, in milliseconds — what the timeline is shifted by.
    /// </param>
    private sealed record Phase(ExecutorState State, TaskCompletionSource? Hold, long PausedAt, long PausedMs);

    /// <summary>
    /// The run's own state change — its start and its end.
    /// </summary>
    /// <remarks>
    /// An exchange rather than a compare-exchange, because the run is the one writer that is always right. A pause
    /// landing just before the end leaves a gate behind with nothing waiting on it: the only thing that would wait
    /// is the run, and the run is what is writing this.
    /// </remarks>
    private void Settle(ExecutorState state)
        => Interlocked.Exchange(ref _phase, new Phase(state, null, 0, 0));

    /// <summary>
    /// Waits out any pause, and answers the running phase that ended it.
    /// </summary>
    /// <remarks>
    /// A loop, because a run released from one pause can meet the next before it reads anything else.
    /// </remarks>
    private async Task<Phase> ReleasedAsync(CancellationToken ct)
    {
        while (true)
        {
            Phase phase = Volatile.Read(ref _phase);
            if (phase.Hold is not { } hold)
            {
                return phase;
            }

            await hold.Task.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Wait until epoch + targetOffset (+ accumulated pause time), drift-corrected. Honors the pause
    /// gate each iteration so a pause mid-wait holds the send and shifts the target by the paused time.
    /// </summary>
    private async Task WaitUntilAsync(DateTimeOffset epoch, long targetOffsetMs, CancellationToken ct)
    {
        while (true)
        {
            Phase running = await ReleasedAsync(ct).ConfigureAwait(false);
            DateTimeOffset target = epoch.AddMilliseconds(targetOffsetMs + running.PausedMs);
            double remaining = (target - DateTimeOffset.UtcNow).TotalMilliseconds;
            if (remaining <= 0)
            {
                return;
            }

            if (remaining > 16)
            {
                await Task.Delay((int)Math.Min(remaining - 8, 50), ct).ConfigureAwait(false); // chunked so pause stays responsive
            }
            else
            {
                Thread.SpinWait(200); // sub-16ms: tighten via spin to keep jitter low
            }
        }
    }

    /// <summary>
    /// The bytes a slot is sent as, and the identifier written into them — the frozen payload unchanged, and no
    /// identifier, when the slot has no span.
    /// </summary>
    private static (byte[] Payload, string? Identifier) Prepare(SendSlot slot, SendIdentifiers identifiers)
    {
        if (slot.IdentifierSpan is not { } span)
        {
            return (slot.Payload, null);
        }

        string identifier = identifiers.Next();
        byte[] payload = new byte[slot.Payload.Length - span.Length + identifier.Length];
        ReadOnlySpan<byte> source = slot.Payload;
        source[..span.Offset].CopyTo(payload);
        int written = span.Offset + Encoding.ASCII.GetBytes(identifier, payload.AsSpan(span.Offset));
        source[(span.Offset + span.Length)..].CopyTo(payload.AsSpan(written));
        return (payload, identifier);
    }

    #endregion

    #region Public Interface

    /// <param name="schedule">The frozen schedule to send.</param>
    /// <param name="channel">Where each slot is sent.</param>
    /// <param name="loopCount">How many cycles to run; zero runs until cancelled.</param>
    /// <param name="timerResolution">
    /// Held at millisecond resolution while the run lasts; the process's shared instance unless a test supplies
    /// its own.
    /// </param>
    /// <param name="clock">
    /// Times each pause, which is what the rest of the timeline is shifted by; the system clock unless a test
    /// supplies its own.
    /// </param>
    public ScheduleExecutor(
        SendSchedule schedule, IMessageChannel channel, int loopCount, TimerResolution? timerResolution = null,
        TimeProvider? clock = null)
    {
        _schedule = schedule;
        _channel = channel;
        _loopCount = loopCount;
        _timerResolution = timerResolution ?? TimerResolution.Shared;
        _clock = clock ?? TimeProvider.System;
    }

    public ExecutorState State
        => Volatile.Read(ref _phase).State;

    public event Action<SentNotification>? Sent;
    public event Action<int>? Looped;     // arg = completed loop number
    public event Action? Completed;
    public event Action<Exception>? Errored;

    public async Task RunAsync(DateTimeOffset epoch, CancellationToken ct)
    {
        if (_schedule.Slots.Count == 0) { Settle(ExecutorState.Complete); Completed?.Invoke(); return; }

        Settle(ExecutorState.Running);

        // For the whole run and no longer: the waits below are only as precise as the system timer.
        using IDisposable fineTimer = _timerResolution.Acquire();
        try
        {
            int loop = 0;
            // One per run, so a stream started again draws a new run id rather than repeating the last run's.
            SendIdentifiers identifiers = new();
            while (!ct.IsCancellationRequested && (_loopCount == 0 || loop < _loopCount))
            {
                long cycleBaseMs = loop * _schedule.CycleDurationMs;
                foreach (SendSlot slot in _schedule.Slots)
                {
                    await ReleasedAsync(ct).ConfigureAwait(false); // honor pause before each send
                    ct.ThrowIfCancellationRequested();

                    // Before the wait, never after it: writing the identifier is a copy of the payload, and done
                    // here it costs the idle time ahead of the slot rather than delaying the send it precedes.
                    (byte[] payload, string? identifier) = Prepare(slot, identifiers);

                    await WaitUntilAsync(epoch, cycleBaseMs + slot.OffsetMs, ct).ConfigureAwait(false);

                    SendResult result = await _channel.SendAsync(payload, ct).ConfigureAwait(false);
                    Sent?.Invoke(new SentNotification(
                        slot.SourceIndex, loop, DateTimeOffset.UtcNow, payload.Length, result.Code, result.RawResponse, identifier));
                }
                loop++;
                Looped?.Invoke(loop);
            }

            // The loop above ends two ways, and only one of them is finishing. A cancellation between a loop's
            // last send and the next test of the condition leaves through the condition itself rather than by
            // throwing out of an await, so without this the run would announce Complete — claiming every
            // message was sent — for a schedule the operator cut short. Worst for a continuous stream, whose
            // schedule has no end it could have reached.
            ct.ThrowIfCancellationRequested();

            Settle(ExecutorState.Complete);
            Completed?.Invoke();
        }
        catch (OperationCanceledException)
        {
            Settle(ExecutorState.Stopped);
        }
        catch (Exception ex)
        {
            Settle(ExecutorState.Stopped);
            Errored?.Invoke(ex);
        }
    }

    /// <summary>
    /// Holds a running run before its next send. A no-op unless the run is running.
    /// </summary>
    /// <remarks>
    /// Called from request threads while the run reads the phase, and possibly beside a <see cref="Resume"/>. The
    /// compare-exchange is what orders them: a pause publishes its state and its gate together or not at all, and
    /// one that loses to another change looks again rather than writing over it.
    /// </remarks>
    public void Pause()
    {
        while (true)
        {
            Phase current = Volatile.Read(ref _phase);
            if (current.State != ExecutorState.Running)
            {
                return;
            }

            Phase paused = new(
                ExecutorState.Paused,
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
                _clock.GetTimestamp(),
                current.PausedMs);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _phase, paused, current), current))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Releases a paused run, shifting the rest of its timeline by how long it was held. A no-op unless paused.
    /// </summary>
    /// <remarks>
    /// The gate completed is the one belonging to the phase this replaced, and only the resume that replaced it
    /// completes it. The new paused total is published in the same exchange, so a run released by it — or reading
    /// the phase without having waited at all — never measures its next slot against a total missing this pause.
    /// </remarks>
    public void Resume()
    {
        while (true)
        {
            Phase current = Volatile.Read(ref _phase);
            if (current.State != ExecutorState.Paused)
            {
                return;
            }

            long pausedMs = current.PausedMs + (long)_clock.GetElapsedTime(current.PausedAt).TotalMilliseconds;
            Phase running = new(ExecutorState.Running, null, 0, pausedMs);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _phase, running, current), current))
            {
                current.Hold!.TrySetResult();
                return;
            }
        }
    }

    #endregion
}
