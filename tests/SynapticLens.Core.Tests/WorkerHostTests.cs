using System.Text;
using SynapticLens.Core.Failures;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Streaming;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Tests;

public class WorkerHostTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static SendSchedule Emptyish()
        => new([new SendSlot(0, 0, [1])], 100, 0, 0, 0, []);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A Server-role worker's bind reaches the host, so an out-of-process stream can report the same
    /// bound-and-waiting state an in-process one does.
    /// </summary>
    /// <remarks>
    /// The worker owns the socket, so without this event the host had no way to learn either fact: a
    /// high-frequency Server-role stream was dispatched out of process, reported Running while the worker was
    /// still waiting for a peer, and never announced a port at all. `CLAUDE.md` says the two runnables relay
    /// identical events; this is the half that was missing.
    /// </remarks>
    [Fact]
    public async Task RelaysTheBoundPortWhenTheWorkerStartsListening()
    {
        string script = "Write-Output '{\"type\":\"listening\",\"boundPort\":51234}'; " +
                        "Write-Output '{\"type\":\"complete\"}'";

        WorkerHost host = new(
            id: "w-listen",
            fileName: "pwsh",
            args: ["-NoProfile", "-NonInteractive", "-Command", script],
            schedule: Emptyish(),
            transport: new TransportOptions { Role = TransportRole.Server },
            loopCount: 1);

        TaskCompletionSource<int> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Listening += port => listening.TrySetResult(port);

        await host.StartAsync(DateTimeOffset.UtcNow);

        Assert.Equal(51234, await listening.Task.WaitAsync(TimeSpan.FromSeconds(15)));

        await host.DisposeAsync();
    }

    /// <summary>
    /// The acknowledgement's bytes reach the host from an out-of-process worker, so a dispatched stream can be
    /// ACK-validated exactly as an in-process one is.
    /// </summary>
    /// <remarks>
    /// This is the half that fails silently. `ShouldUseWorker` dispatches purely on interval, so a high-frequency
    /// stream goes out of process without asking; if the raw response stopped at the worker boundary, ACK
    /// validation would simply not happen there and nothing would report it — the stream would look healthy.
    /// `CLAUDE.md` says both runnables relay identical events, and this pins that for the ACK bytes.
    /// </remarks>
    [Fact]
    public async Task RelaysTheAcknowledgementBytesFromASentEvent()
    {
        // "TVNBfEFB" is base64 for "MSA|AA" — an independent literal, not Convert.ToBase64String of the
        // expectation, so the test cannot agree with a broken encoder about what the bytes were.
        string script = "Write-Output '{\"type\":\"sent\",\"sourceIndex\":0,\"loopNumber\":0,\"byteLength\":3," +
                        "\"ack\":\"AA\",\"rawResponseBase64\":\"TVNBfEFB\"}'; " +
                        "Write-Output '{\"type\":\"complete\"}'";

        WorkerHost host = new(
            id: "w-ack",
            fileName: "pwsh",
            args: ["-NoProfile", "-NonInteractive", "-Command", script],
            schedule: Emptyish(),
            transport: new TransportOptions(),
            loopCount: 1);

        TaskCompletionSource<SentNotification> sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Sent += n => sent.TrySetResult(n);

        await host.StartAsync(DateTimeOffset.UtcNow);

        SentNotification notification = await sent.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("MSA|AA", Encoding.UTF8.GetString(notification.RawResponse!));

        await host.DisposeAsync();
    }

    /// <summary>
    /// The identifier a worker wrote into a send reaches the host, so a dispatched stream correlates its
    /// acknowledgements against the id it actually sent — exactly as an in-process one does.
    /// </summary>
    /// <remarks>
    /// Without it an out-of-process stream would fall back to the source's id and report every rewritten send
    /// as answered about something else, and only for streams fast enough to cross the dispatch threshold.
    /// </remarks>
    [Fact]
    public async Task RelaysTheSendIdentifierFromASentEvent()
    {
        string script = "Write-Output '{\"type\":\"sent\",\"sourceIndex\":0,\"loopNumber\":1,\"byteLength\":3," +
                        "\"ack\":\"AA\",\"sendIdentifier\":\"7K2QXA-2\"}'; " +
                        "Write-Output '{\"type\":\"complete\"}'";

        WorkerHost host = new(
            id: "w-id",
            fileName: "pwsh",
            args: ["-NoProfile", "-NonInteractive", "-Command", script],
            schedule: Emptyish(),
            transport: new TransportOptions(),
            loopCount: 1);

        TaskCompletionSource<SentNotification> sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Sent += n => sent.TrySetResult(n);

        await host.StartAsync(DateTimeOffset.UtcNow);

        SentNotification notification = await sent.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("7K2QXA-2", notification.SendIdentifier);

        await host.DisposeAsync();
    }

    [Fact]
    public async Task RelaysStdoutEventsAndExitsCleanly()
    {
        // Stub "worker": emit one 'sent' and one 'complete' event line, then exit (closing stdout).
        string script = "Write-Output '{\"type\":\"sent\",\"sourceIndex\":0,\"loopNumber\":0,\"byteLength\":3,\"ack\":\"AA\"}'; " +
                     "Write-Output '{\"type\":\"complete\"}'";

        WorkerHost host = new(
            id: "w1",
            fileName: "pwsh",
            args: ["-NoProfile", "-NonInteractive", "-Command", script],
            schedule: Emptyish(),
            transport: new TransportOptions(),
            loopCount: 1);

        List<SentNotification> sent = [];
        TaskCompletionSource completed = new();
        host.Sent += sent.Add;
        host.Completed += () => completed.TrySetResult();

        await host.StartAsync(DateTimeOffset.UtcNow);
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.Single(sent);
        Assert.Equal(0, sent[0].SourceIndex);
        Assert.Equal(AckCode.AA, sent[0].Ack);
        Assert.Equal(ExecutorState.Complete, host.State);

        await host.DisposeAsync();
    }

    /// <summary>
    /// A worker that exits before it reports an outcome is a failure, and what it wrote to stderr is the reason —
    /// so a dispatched stream ends in Error with the worker's own explanation rather than reading Running over a
    /// feed that has stopped.
    /// </summary>
    /// <remarks>
    /// The text is the operating system's or the runtime's, not this application's, so the reason carries no
    /// kind: the detail is the whole of it.
    /// </remarks>
    [Fact]
    public async Task AWorkerThatExitsBeforeFinishingIsReportedWithItsStderr()
    {
        string script = "[Console]::Error.WriteLine('worker ran out of road'); exit 3";

        WorkerHost host = new(
            id: "w-dies",
            fileName: "pwsh",
            args: ["-NoProfile", "-NonInteractive", "-Command", script],
            schedule: Emptyish(),
            transport: new TransportOptions(),
            loopCount: 1);

        TaskCompletionSource<Exception> errored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Errored += ex => errored.TrySetResult(ex);

        await host.StartAsync(DateTimeOffset.UtcNow);

        FailureReason reason = FailureReason.Of(await errored.Task.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Null(reason.Kind);
        Assert.Contains("worker ran out of road", reason.Detail, StringComparison.Ordinal);
        Assert.Contains("code 3", reason.Detail, StringComparison.Ordinal);
        Assert.Equal(ExecutorState.Stopped, host.State);

        await host.DisposeAsync();
    }

    /// <summary>
    /// A worker whose executable cannot be started reports that through <see cref="WorkerHost.Errored"/> like any
    /// other worker failure, rather than throwing out of a start whose stream has already been marked Running.
    /// </summary>
    [Fact]
    public async Task AWorkerThatCannotBeStartedIsReportedAsAFailure()
    {
        WorkerHost host = new(
            id: "w-missing",
            fileName: $"no-such-worker-{Guid.NewGuid():N}",
            args: [],
            schedule: Emptyish(),
            transport: new TransportOptions(),
            loopCount: 1);

        TaskCompletionSource<Exception> errored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Errored += ex => errored.TrySetResult(ex);

        await host.StartAsync(DateTimeOffset.UtcNow);

        FailureReason reason = FailureReason.Of(await errored.Task.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Null(reason.Kind);
        Assert.False(string.IsNullOrWhiteSpace(reason.Detail));
        Assert.Equal(ExecutorState.Stopped, host.State);

        await host.DisposeAsync();
    }

    /// <summary>
    /// A worker that writes far more to stderr than a pipe holds still runs to completion, because the host reads
    /// stderr for the whole life of the process.
    /// </summary>
    /// <remarks>
    /// A redirected stream nobody reads fills, and the worker's next write to it blocks — so an undrained stderr
    /// turns a chatty worker into one that silently stops sending.
    /// </remarks>
    [Fact]
    public async Task AWorkerThatFillsStderrStillCompletes()
    {
        string script = "[Console]::Error.Write('x' * 1048576); Write-Output '{\"type\":\"complete\"}'";

        WorkerHost host = new(
            id: "w-chatty",
            fileName: "pwsh",
            args: ["-NoProfile", "-NonInteractive", "-Command", script],
            schedule: Emptyish(),
            transport: new TransportOptions(),
            loopCount: 1);

        TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Completed += () => completed.TrySetResult();

        await host.StartAsync(DateTimeOffset.UtcNow);
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(ExecutorState.Complete, host.State);

        await host.DisposeAsync();
    }

    /// <summary>
    /// A worker that exits because it was asked to stop is not a failure, though it reports no outcome line.
    /// </summary>
    /// <remarks>
    /// Stopping closes the worker's stdin and it exits cleanly without writing <c>complete</c>; that exit has to
    /// be told apart from a crash, or every stopped stream would be reported as faulted.
    /// </remarks>
    [Fact]
    public async Task AWorkerThatExitsOnStopIsNotReportedAsAFailure()
    {
        string script = "Write-Output '{\"type\":\"listening\",\"boundPort\":1}'; $null = [Console]::In.ReadToEnd()";

        WorkerHost host = new(
            id: "w-stopped",
            fileName: "pwsh",
            args: ["-NoProfile", "-NonInteractive", "-Command", script],
            schedule: Emptyish(),
            transport: new TransportOptions(),
            loopCount: 1);

        TaskCompletionSource listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<Exception> errors = [];
        host.Listening += _ => listening.TrySetResult();
        host.Errored += errors.Add;

        await host.StartAsync(DateTimeOffset.UtcNow);
        await listening.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // Disposing waits for the host to have finished with the exit, so nothing can be reported after it.
        await host.DisposeAsync();

        Assert.Empty(errors);
        Assert.Equal(ExecutorState.Stopped, host.State);
    }

    #endregion
}
