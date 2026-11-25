using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Core.Streaming;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Simulator.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// The Simulator's transition table, one theory per action across every status a stream can be in.
/// </summary>
/// <remarks>
/// <para>
/// The table is written down in <c>design.md</c>, and the Receiver's is pinned the same way by
/// <c>ReceiverTransitionTests</c>, so the two directions cannot drift apart without a red test. Each theory names
/// every status, not only the interesting ones: a row left out is a transition nobody decided.
/// </para>
/// <para>
/// The rule the table follows: an action whose end state already holds is a no-op, and one that needs a
/// different state is refused with a kind and the status that blocked it. Answering 204 having done nothing is
/// what neither may do.
/// </para>
/// </remarks>
public class StreamTransitionTests
{
    #region Non-Public Data Members

    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    private static readonly TransportOptions Dial =
        new() { Role = TransportRole.Client, Host = "127.0.0.1", Port = 1234 };

    private static readonly TransportOptions Elsewhere =
        new() { Role = TransportRole.Client, Host = "127.0.0.1", Port = 4321 };

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    // >= the 200ms worker threshold, so a start stays on the in-process StreamRunner path; no loop limit, so a
    // stream that is started stays running until the test stops it.
    private static ReplayOptions Replay()
        => new() { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 0 };

    /// <summary>
    /// A manager whose transport dials a stand-in that connects at once, and whose codec acknowledges everything.
    /// </summary>
    private static StreamManager NewManager()
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint.OpenAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<ITransportChannel>(new ScriptedChannel()));

        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SendResult(AckCode.AA, null)));

        return new StreamManager(_ => endpoint, _ => codec);
    }

    /// <summary>
    /// A stream put into <paramref name="status"/> the way it reaches it in use, with a stand-in run under it
    /// wherever the status has one, and a connection configured.
    /// </summary>
    private async Task<StreamInstance> InStatusAsync(StreamManager manager, StreamStatus status)
    {
        StreamTemplate template = manager.RegisterTemplate("adt.hl7", _parser.ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "a", []);
        manager.SetTransport(inst.StreamId, Dial);
        if (status is StreamStatus.Idle)
        {
            return inst;
        }

        manager.BuildSchedule(inst.StreamId, Replay());
        IStreamRunnable runnable = Substitute.For<IStreamRunnable>();
        switch (status)
        {
            case StreamStatus.Listening:
                await inst.StartAsync(runnable, DateTimeOffset.UtcNow, StreamStatus.Listening);
                break;
            case StreamStatus.Running:
                await inst.StartAsync(runnable, DateTimeOffset.UtcNow);
                break;
            case StreamStatus.Paused:
                await inst.StartAsync(runnable, DateTimeOffset.UtcNow);
                inst.Pause();
                break;
            case StreamStatus.Stopped:
                await inst.StartAsync(runnable, DateTimeOffset.UtcNow);
                await inst.StopAsync();
                break;
            case StreamStatus.Complete:
                await inst.StartAsync(runnable, DateTimeOffset.UtcNow);
                runnable.Completed += Raise.Event<Action>();
                break;
            case StreamStatus.Error:
                await inst.StartAsync(runnable, DateTimeOffset.UtcNow);
                runnable.Errored += Raise.Event<Action<Exception>>(new IOException("the run faulted"));
                break;
        }

        Assert.Equal(status, inst.Status);
        return inst;
    }

    private static void AssertRefused(InvalidStateRefusal refusal, string kind, StreamStatus status)
    {
        Assert.Equal(kind, refusal.Kind);
        Assert.Equal(status.ToString(), refusal.Parameters["status"]);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData(StreamStatus.Idle, false)]
    [InlineData(StreamStatus.Scheduled, false)]
    [InlineData(StreamStatus.Listening, true)]
    [InlineData(StreamStatus.Running, true)]
    [InlineData(StreamStatus.Paused, true)]
    [InlineData(StreamStatus.Stopped, false)]
    [InlineData(StreamStatus.Complete, false)]
    [InlineData(StreamStatus.Error, false)]
    public async Task ChangingTheConnectionIsRefusedOnlyWhileLive(StreamStatus from, bool refused)
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, from);

        if (refused)
        {
            AssertRefused(
                Assert.Throws<InvalidStateRefusal>(() => manager.SetTransport(inst.StreamId, Elsewhere)),
                "StreamNotStopped", from);
            // The run goes on over the connection it opened, and the descriptor goes on saying so.
            Assert.Equal(Dial, inst.Descriptor.Transport);
        }
        else
        {
            manager.SetTransport(inst.StreamId, Elsewhere);
            Assert.Equal(Elsewhere, inst.Descriptor.Transport);
        }

        Assert.Equal(from, inst.Status);
    }

    [Theory]
    [InlineData(StreamStatus.Idle, false)]
    [InlineData(StreamStatus.Scheduled, false)]
    [InlineData(StreamStatus.Listening, true)]
    [InlineData(StreamStatus.Running, true)]
    [InlineData(StreamStatus.Paused, true)]
    [InlineData(StreamStatus.Stopped, false)]
    [InlineData(StreamStatus.Complete, false)]
    [InlineData(StreamStatus.Error, false)]
    public async Task SchedulingIsRefusedOnlyWhileLive(StreamStatus from, bool refused)
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, from);

        if (refused)
        {
            AssertRefused(
                Assert.Throws<InvalidStateRefusal>(() => manager.BuildSchedule(inst.StreamId, Replay())),
                "StreamNotStopped", from);
            Assert.Equal(from, inst.Status);
        }
        else
        {
            manager.BuildSchedule(inst.StreamId, Replay());
            Assert.Equal(StreamStatus.Scheduled, inst.Status);
        }
    }

    [Theory]
    [InlineData(StreamStatus.Idle, false)]
    [InlineData(StreamStatus.Scheduled, false)]
    [InlineData(StreamStatus.Listening, true)]
    [InlineData(StreamStatus.Running, true)]
    [InlineData(StreamStatus.Paused, true)]
    [InlineData(StreamStatus.Stopped, false)]
    [InlineData(StreamStatus.Complete, false)]
    [InlineData(StreamStatus.Error, false)]
    public async Task ChangingTheSourceIsRefusedOnlyWhileLive(StreamStatus from, bool refused)
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, from);
        StreamTemplate other = manager.RegisterTemplate("other.hl7", _parser.ParseFile(Adt), []);

        if (refused)
        {
            AssertRefused(
                Assert.Throws<InvalidStateRefusal>(() => manager.SetSource(inst.StreamId, other.TemplateId, [])),
                "StreamNotStopped", from);
            Assert.NotEqual(other.TemplateId, inst.TemplateId);
        }
        else
        {
            manager.SetSource(inst.StreamId, other.TemplateId, []);
            Assert.Equal(other.TemplateId, inst.TemplateId);
        }
    }

    [Theory]
    [InlineData(StreamStatus.Idle, null)]
    [InlineData(StreamStatus.Scheduled, null)]
    [InlineData(StreamStatus.Listening, null)]
    [InlineData(StreamStatus.Running, StreamStatus.Paused)]
    [InlineData(StreamStatus.Paused, StreamStatus.Paused)]
    [InlineData(StreamStatus.Stopped, null)]
    [InlineData(StreamStatus.Complete, null)]
    [InlineData(StreamStatus.Error, null)]
    public async Task PausingHoldsARunningStreamAndRefusesOneWithNoRun(StreamStatus from, StreamStatus? to)
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, from);

        if (to is { } settled)
        {
            manager.Pause(inst.StreamId);
            Assert.Equal(settled, inst.Status);
        }
        else
        {
            // Marking it Paused instead would make it read as live, and the next start answer 204 sending nothing.
            AssertRefused(
                Assert.Throws<InvalidStateRefusal>(() => manager.Pause(inst.StreamId)), "StreamNotRunning", from);
            Assert.Equal(from, inst.Status);
        }
    }

    [Theory]
    [InlineData(StreamStatus.Idle, null)]
    [InlineData(StreamStatus.Scheduled, null)]
    [InlineData(StreamStatus.Listening, null)]
    [InlineData(StreamStatus.Running, StreamStatus.Running)]
    [InlineData(StreamStatus.Paused, StreamStatus.Running)]
    [InlineData(StreamStatus.Stopped, null)]
    [InlineData(StreamStatus.Complete, null)]
    [InlineData(StreamStatus.Error, null)]
    public async Task ResumingReleasesAPausedStreamAndRefusesOneWithNoRun(StreamStatus from, StreamStatus? to)
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, from);

        if (to is { } settled)
        {
            manager.Resume(inst.StreamId);
            Assert.Equal(settled, inst.Status);
        }
        else
        {
            AssertRefused(
                Assert.Throws<InvalidStateRefusal>(() => manager.Resume(inst.StreamId)), "StreamNotRunning", from);
            Assert.Equal(from, inst.Status);
        }
    }

    [Theory]
    [InlineData(StreamStatus.Scheduled, StreamStatus.Running)]
    [InlineData(StreamStatus.Listening, StreamStatus.Listening)]
    [InlineData(StreamStatus.Running, StreamStatus.Running)]
    [InlineData(StreamStatus.Paused, StreamStatus.Paused)]
    [InlineData(StreamStatus.Stopped, StreamStatus.Running)]
    [InlineData(StreamStatus.Complete, StreamStatus.Running)]
    [InlineData(StreamStatus.Error, StreamStatus.Running)]
    public async Task StartingRunsAStreamAtRestAndLeavesALiveOneAlone(StreamStatus from, StreamStatus to)
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, from);

        await manager.StartAsync(inst.StreamId);

        Assert.Equal(to, inst.Status);
    }

    [Fact]
    public async Task StartingAStreamWithNothingToSendIsRefusedAndNamesIt()
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, StreamStatus.Idle);

        InvalidStateRefusal refusal = await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAsync(inst.StreamId));

        Assert.Equal("ScheduleRequired", refusal.Kind);
        Assert.Equal("a", refusal.Parameters["name"]);
        Assert.Equal(StreamStatus.Idle, inst.Status);
    }

    [Theory]
    [InlineData(StreamStatus.Idle, StreamStatus.Idle)]
    [InlineData(StreamStatus.Scheduled, StreamStatus.Scheduled)]
    [InlineData(StreamStatus.Listening, StreamStatus.Stopped)]
    [InlineData(StreamStatus.Running, StreamStatus.Stopped)]
    [InlineData(StreamStatus.Paused, StreamStatus.Stopped)]
    [InlineData(StreamStatus.Stopped, StreamStatus.Stopped)]
    [InlineData(StreamStatus.Complete, StreamStatus.Complete)]
    [InlineData(StreamStatus.Error, StreamStatus.Error)]
    public async Task StoppingSettlesALiveStreamAndLeavesOneAtRestAlone(StreamStatus from, StreamStatus to)
    {
        await using StreamManager manager = NewManager();
        StreamInstance inst = await InStatusAsync(manager, from);

        await manager.StopAsync(inst.StreamId);

        Assert.Equal(to, inst.Status);
    }

    [Fact]
    public async Task StartAllChecksEveryStreamBeforeStartingAny()
    {
        await using StreamManager manager = NewManager();
        StreamTemplate template = manager.RegisterTemplate("adt.hl7", _parser.ParseFile(Adt), []);
        Guid workspace = Guid.NewGuid();

        StreamInstance ready = manager.CreateInstance(workspace, template.TemplateId, "ready", []);
        manager.SetTransport(ready.StreamId, Dial);
        manager.BuildSchedule(ready.StreamId, Replay());
        StreamInstance unscheduled = manager.CreateInstance(workspace, template.TemplateId, "unscheduled", []);
        manager.SetTransport(unscheduled.StreamId, Dial);

        InvalidStateRefusal refusal = await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAllAsync(workspace));

        Assert.Equal("ScheduleRequired", refusal.Kind);
        // Start All answers for several streams, so the refusal has to say which one it is about.
        Assert.Equal("unscheduled", refusal.Parameters["name"]);
        // Refused before anything started: a stream that was ready is left as it was, not half the request.
        Assert.Equal(StreamStatus.Scheduled, ready.Status);
    }

    [Fact]
    public async Task StartAllCarriesOnPastAFailedDialAndThenSaysWhy()
    {
        ITransportEndpoint refuses = Substitute.For<ITransportEndpoint>();
        refuses.Role.Returns(TransportRole.Client);
        refuses.OpenAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ITransportChannel>(new IOException("connection refused")));

        ITransportEndpoint answers = Substitute.For<ITransportEndpoint>();
        answers.Role.Returns(TransportRole.Client);
        answers.OpenAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<ITransportChannel>(new ScriptedChannel()));

        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SendResult(AckCode.AA, null)));

        await using StreamManager manager = new(t => t.Port == Dial.Port ? refuses : answers, _ => codec);
        StreamTemplate template = manager.RegisterTemplate("adt.hl7", _parser.ParseFile(Adt), []);
        Guid workspace = Guid.NewGuid();

        StreamInstance unanswered = manager.CreateInstance(workspace, template.TemplateId, "unanswered", []);
        manager.SetTransport(unanswered.StreamId, Dial);
        manager.BuildSchedule(unanswered.StreamId, Replay());
        StreamInstance answered = manager.CreateInstance(workspace, template.TemplateId, "answered", []);
        manager.SetTransport(answered.StreamId, Elsewhere);
        manager.BuildSchedule(answered.StreamId, Replay());

        IOException failure = await Assert.ThrowsAsync<IOException>(() => manager.StartAllAsync(workspace));

        Assert.Equal("connection refused", failure.Message);
        Assert.Equal(StreamStatus.Running, answered.Status);
        // The failed one says why on its own row, as a single start's failure does.
        Assert.Equal(StreamStatus.Stopped, unanswered.Status);
        Assert.NotNull(unanswered.Failure);
    }

    [Fact]
    public async Task PausingOrResumingAnUnknownStreamIsANoOp()
    {
        await using StreamManager manager = NewManager();

        manager.Pause("nope");
        manager.Resume("nope");
        await manager.StopAsync("nope");
    }

    #endregion
}
