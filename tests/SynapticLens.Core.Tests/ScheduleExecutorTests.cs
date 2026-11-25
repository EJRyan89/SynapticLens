using System.Text;
using NSubstitute;
using NSubstitute.Extensions;
using SynapticLens.Core.Net;
using SynapticLens.Core.Tests.Common;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Tests;

/// <summary>
/// <see cref="ScheduleExecutor"/>'s observable contract.
/// </summary>
/// <remarks>
/// These assert what the executor controls — that a slot is never sent <em>early</em>, and that pausing stops
/// the run — and deliberately do not assert that a slot arrives on time. Lateness is the scheduler's to decide:
/// on a machine with twice as many busy threads as cores, a nominal 100ms gap arrives ten times late.
/// An upper bound would therefore be reporting how loaded the machine is, which is neither this type's
/// behaviour nor stable enough to gate a build on. The lower bound is the half that is actually a contract, and
/// it still fails an executor that ignored its offsets and fired everything at once.
/// </remarks>
public class ScheduleExecutorTests
{
    #region Non-Public Data Members

    // The wait may return a hair early on a coarse timer, which is a property of the clock rather than a defect.
    private const double TimerResolutionMs = 16d;

    // A deadlock guard, not a timing: every wait it bounds is released by the test itself, so it is only ever
    // reached by a run that something has stranded.
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

    #endregion

    #region Non-Public Properties/Methods

    private static SendSchedule Schedule(long cycleMs, params long[] offsets)
    {
        List<SendSlot> slots = [.. offsets.Select((o, i) => new SendSlot(i, o, [(byte)i]))];
        return new SendSchedule(slots, cycleMs, 0, offsets.Length > 0 ? offsets[^1] : 0, 0, []);
    }

    /// <summary>
    /// The system clock, except that the first read after <c>Arm</c> runs the armed action before answering.
    /// </summary>
    /// <remarks>
    /// A pause reads the clock to note when it began, and a resume to measure how long it lasted — each between
    /// looking at where the run stands and publishing where it stands next. That is the one point inside either
    /// where a caller on another thread can land, so running the other caller from inside the read reproduces
    /// that interleaving exactly, every time, with no second thread to schedule. It works because the executor
    /// takes no lock: a reentrant one would let the action straight through, and an exclusive one would leave
    /// nothing to land between.
    /// </remarks>
    private static (TimeProvider Clock, Action<Action> Arm) InterleavingClock()
    {
        Action? armed = null;
        TimeProvider clock = Substitute.ForPartsOf<TimeProvider>();
        clock.Configure().GetTimestamp().Returns(_ =>
        {
            Interlocked.Exchange(ref armed, null)?.Invoke();
            return TimeProvider.System.GetTimestamp();
        });
        return (clock, action => armed = action);
    }

    /// <summary>
    /// A two-slot run paused from inside its first send, so it is provably held before the second — with
    /// <paramref name="insidePause"/>, if given, landing inside that pause.
    /// </summary>
    private static async Task<PausedRun> PausedAfterTheFirstSendAsync(Action<ScheduleExecutor>? insidePause = null)
    {
        (TimeProvider clock, Action<Action> arm) = InterleavingClock();
        ScheduleExecutor? executor = null;
        TaskCompletionSource paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel(
            onSend: count =>
            {
                if (count == 1)
                {
                    if (insidePause is not null)
                    {
                        arm(() => insidePause(executor!));
                    }

                    executor!.Pause();
                    paused.TrySetResult();
                }
            });

        ScheduleExecutor exec = new(Schedule(1, 0, 0), ch, loopCount: 1, clock: clock);
        executor = exec;
        Task run = exec.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        await paused.Task.WaitAsync(Guard);
        return new PausedRun(exec, run, sends, arm);
    }

    /// <summary>
    /// A run held by a pause, and the means to land a caller inside whatever pause or resume comes next.
    /// </summary>
    private sealed record PausedRun(ScheduleExecutor Executor, Task Run, List<byte[]> Sends, Action<Action> Arm);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task FiresAllSlotsInOrder()
    {
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel();
        ScheduleExecutor exec = new(Schedule(100, 0, 10, 20), ch, loopCount: 1);

        await exec.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(ExecutorState.Complete, exec.State);
        Assert.Equal(new byte[] { 0, 1, 2 }, sends.Select(b => b[0]));
    }

    [Fact]
    public async Task NoSlotFiresBeforeItsOffset()
    {
        (IMessageChannel ch, _, List<DateTimeOffset> times) = Substitutes.RecordingChannel();
        ScheduleExecutor exec = new(Schedule(200, 0, 100), ch, loopCount: 1);

        DateTimeOffset epoch = DateTimeOffset.UtcNow;
        await exec.RunAsync(epoch, CancellationToken.None);

        Assert.Equal(2, times.Count);
        Assert.InRange((times[0] - epoch).TotalMilliseconds, -TimerResolutionMs, double.MaxValue);
        Assert.InRange((times[1] - epoch).TotalMilliseconds, 100d - TimerResolutionMs, double.MaxValue);
    }

    [Fact]
    public async Task LoopsIncrementLoopNumber()
    {
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel();
        ScheduleExecutor exec = new(Schedule(20, 0, 5), ch, loopCount: 3);
        List<int> loops = [];
        exec.Looped += loops.Add;

        await exec.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(6, sends.Count);    // 2 slots × 3 loops
        Assert.Equal(new[] { 1, 2, 3 }, loops);
    }

    [Fact]
    public async Task PauseThenResumeSendsNoSkippedSlots()
    {
        // Paused from inside the first send, so the executor is provably between slot 1 and slot 2 — sleeping
        // until "about there" instead is what made this fail under load: the sleep overran the whole schedule,
        // the run finished, and there was nothing left to pause. The test then waits on the latch the pause
        // sets, not on a fixed sleep, so a first send that stalls only delays the assertions.
        const long SecondSlotMs = 150;
        ScheduleExecutor? executor = null;
        TaskCompletionSource paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel(
            onSend: count =>
            {
                if (count == 1)
                {
                    executor!.Pause();
                    paused.TrySetResult();
                }
            });

        ScheduleExecutor exec = new(Schedule(1000, 0, SecondSlotMs, 300), ch, loopCount: 1);
        executor = exec;

        DateTimeOffset epoch = DateTimeOffset.UtcNow;
        Task run = exec.RunAsync(epoch, CancellationToken.None);
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // The one wait left is for the clock, not for the executor: a send that did not happen is only shown by
        // the moment it was due passing without it. Measured from the epoch, so it is zero when the machine was
        // already slow enough to be past it.
        TimeSpan untilSecondSlotDue = epoch.AddMilliseconds(SecondSlotMs + TimerResolutionMs) - DateTimeOffset.UtcNow;
        if (untilSecondSlotDue > TimeSpan.Zero)
        {
            await Task.Delay(untilSecondSlotDue);
        }

        Assert.Equal(ExecutorState.Paused, exec.State);
        Assert.Single(sends); // slot 2 fell due while paused and did not go

        exec.Resume();
        await run;

        Assert.Equal(3, sends.Count); // none skipped
    }

    /// <summary>
    /// A resume landing inside a pause leaves the run paused, and held by the gate that pause published.
    /// </summary>
    /// <remarks>
    /// The defect: with the state and the gate written separately, a resume landing between them completed the
    /// gate being replaced, and the run then waited on a fresh one that nothing would complete — while
    /// <see cref="ScheduleExecutor.State"/> read Running, so no resume could ever reach it. A resume arriving
    /// before the pause has published has nothing to resume, so the pause holds; what is pinned is that the state
    /// says so, and that the resume which follows releases the run.
    /// </remarks>
    [Fact]
    public async Task AResumeLandingInsideAPauseLeavesItHeldAndResumable()
    {
        PausedRun paused = await PausedAfterTheFirstSendAsync(insidePause: e => e.Resume());

        Assert.Equal(ExecutorState.Paused, paused.Executor.State);
        Assert.Single(paused.Sends);

        paused.Executor.Resume();
        await paused.Run.WaitAsync(Guard);

        Assert.Equal(ExecutorState.Complete, paused.Executor.State);
        Assert.Equal(2, paused.Sends.Count);
    }

    /// <summary>
    /// A whole pause and resume landing inside a pause do not stop that pause from taking effect.
    /// </summary>
    /// <remarks>
    /// The pause that loses its exchange to the other two must look again rather than give up or write over them —
    /// the run is running when it looks, so it pauses it.
    /// </remarks>
    [Fact]
    public async Task APauseAndResumeLandingInsideAPauseLeaveItHeldAndResumable()
    {
        PausedRun paused = await PausedAfterTheFirstSendAsync(insidePause: e =>
        {
            e.Pause();
            e.Resume();
        });

        Assert.Equal(ExecutorState.Paused, paused.Executor.State);
        Assert.Single(paused.Sends);

        paused.Executor.Resume();
        await paused.Run.WaitAsync(Guard);

        Assert.Equal(ExecutorState.Complete, paused.Executor.State);
        Assert.Equal(2, paused.Sends.Count);
    }

    /// <summary>
    /// A pause landing inside a resume does not leave the run held while it reads Running.
    /// </summary>
    /// <remarks>
    /// The other side of the same defect, and the shape it was reported in: a run that reads Running has to be
    /// running, since nothing will resume a run that already says it is. The pause arrives while the run is still
    /// paused, so it has nothing to do; the run then finishes with no further call, which is the assertion.
    /// </remarks>
    [Fact]
    public async Task APauseLandingInsideAResumeLeavesTheRunReleased()
    {
        PausedRun paused = await PausedAfterTheFirstSendAsync();

        paused.Arm(paused.Executor.Pause);
        paused.Executor.Resume();
        await paused.Run.WaitAsync(Guard);

        Assert.Equal(ExecutorState.Complete, paused.Executor.State);
        Assert.Equal(2, paused.Sends.Count);
    }

    /// <summary>
    /// Two resumes of one pause release the run once, and the loser stands down.
    /// </summary>
    [Fact]
    public async Task AResumeLandingInsideAResumeLeavesTheRunReleased()
    {
        PausedRun paused = await PausedAfterTheFirstSendAsync();

        paused.Arm(paused.Executor.Resume);
        paused.Executor.Resume();
        await paused.Run.WaitAsync(Guard);

        Assert.Equal(ExecutorState.Complete, paused.Executor.State);
        Assert.Equal(2, paused.Sends.Count);
    }

    /// <summary>
    /// A run the operator cancelled is Stopped, never Complete — including at the one boundary where the loop
    /// can end without an await throwing.
    /// </summary>
    /// <remarks>
    /// Every other cancellation leaves through an <c>await</c> inside the slot loop, which throws and settles
    /// the run as Stopped. The exception is the moment between a loop's last send and the next evaluation of the
    /// loop condition: there, the condition itself observes the token and ends the loop *normally*, falling into
    /// the completion path — so a stopped stream announced that it had finished its schedule.
    /// <para>
    /// The distinction is the whole point of having both states. Complete says every message was sent; Stopped
    /// says the operator cut it short. Reporting the first for the second is a claim about delivery that is not
    /// true, and it is worst for a **continuous** stream, whose schedule has no end to reach — which is why this
    /// runs with <c>loopCount: 0</c>.
    /// </para>
    /// <para>
    /// Cancelled from inside the <c>Looped</c> handler, which is raised synchronously in exactly that gap.
    /// Sleeping until "about there" cannot hit a window a few instructions wide.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ARunCancelledAtALoopBoundaryIsStoppedRatherThanComplete()
    {
        (IMessageChannel ch, _, _) = Substitutes.RecordingChannel();

        // Deliberately neither a `using` nor disposed by hand. Reaching the window at all means cancelling
        // synchronously from inside the handler, so the handler has to capture the source — and a source
        // disposed anywhere in this method then reads as a captured variable disposed in an outer scope, which
        // is a finding, and the suppression that would silence it is banned here. A source carrying no timer
        // and no linked registrations holds managed state alone, bounded by the test itself.
        CancellationTokenSource cts = new();
        ScheduleExecutor exec = new(Schedule(20, 0, 5), ch, loopCount: 0);
        exec.Looped += _ => cts.Cancel();
        bool announcedComplete = false;
        exec.Completed += () => announcedComplete = true;

        await exec.RunAsync(DateTimeOffset.UtcNow, cts.Token);

        Assert.Equal(ExecutorState.Stopped, exec.State);
        Assert.False(announcedComplete);
    }

    /// <summary>
    /// A slot carrying an identifier span is sent with a new identifier written over that span on every send —
    /// including every loop — and the notification names the identifier actually written.
    /// </summary>
    /// <remarks>
    /// The reported identifier is compared with the bytes the channel received, not with anything the executor
    /// computed, so a notification that described a different send than the one made cannot pass.
    /// </remarks>
    [Fact]
    public async Task ASpannedSlotIsSentWithANewIdentifierOnEverySend()
    {
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel();
        // "OLD" sits at offsets 5..7, between two literal separators that must survive untouched.
        byte[] payload = Encoding.ASCII.GetBytes("HEAD|OLD|TAIL");
        SendSchedule schedule = new([new SendSlot(0, 0, payload, new PayloadSpan(5, 3))], 5, 5, 5, 0, []);
        ScheduleExecutor exec = new(schedule, ch, loopCount: 3);
        List<SentNotification> notes = [];
        exec.Sent += notes.Add;

        await exec.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(3, sends.Count);
        List<string> sent = [.. sends.Select(Encoding.ASCII.GetString)];
        for (int i = 0; i < sent.Count; i++)
        {
            Assert.Equal($"HEAD|{notes[i].SendIdentifier}|TAIL", sent[i]);
            Assert.Equal(sends[i].Length, notes[i].ByteLength);
        }

        Assert.Equal(3, notes.Select(n => n.SendIdentifier).Distinct().Count());
        Assert.Equal([0, 1, 2], notes.Select(n => n.LoopNumber));
        // The source's value is gone from every send, not merely varied around.
        Assert.DoesNotContain(sent, s => s.Contains("OLD", StringComparison.Ordinal));
    }

    /// <summary>
    /// A zero-length span inserts the identifier rather than replacing anything, which is how a field that was
    /// empty or absent in the source is filled.
    /// </summary>
    [Fact]
    public async Task AZeroLengthSpanInsertsTheIdentifier()
    {
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel();
        byte[] payload = Encoding.ASCII.GetBytes("A||B");
        SendSchedule schedule = new([new SendSlot(0, 0, payload, new PayloadSpan(2, 0))], 5, 5, 5, 0, []);
        ScheduleExecutor exec = new(schedule, ch, loopCount: 1);
        SentNotification? note = null;
        exec.Sent += n => note = n;

        await exec.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal($"A|{note!.SendIdentifier}|B", Encoding.ASCII.GetString(Assert.Single(sends)));
    }

    /// <summary>
    /// A slot with no span is sent exactly as frozen, and the notification carries no identifier.
    /// </summary>
    /// <remarks>
    /// Verbatim is the default replay promise, so this is the half a regression would break silently: nothing
    /// but the bytes on the wire would show a replay that had started rewriting what it was given.
    /// </remarks>
    [Fact]
    public async Task ASlotWithNoSpanIsSentVerbatimWithNoIdentifier()
    {
        (IMessageChannel ch, List<byte[]> sends, _) = Substitutes.RecordingChannel();
        byte[] payload = Encoding.ASCII.GetBytes("HEAD|OLD|TAIL");
        SendSchedule schedule = new([new SendSlot(0, 0, payload)], 5, 5, 5, 0, []);
        ScheduleExecutor exec = new(schedule, ch, loopCount: 2);
        List<SentNotification> notes = [];
        exec.Sent += notes.Add;

        await exec.RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.All(sends, b => Assert.Equal("HEAD|OLD|TAIL", Encoding.ASCII.GetString(b)));
        Assert.All(notes, n => Assert.Null(n.SendIdentifier));
    }

    #endregion
}
