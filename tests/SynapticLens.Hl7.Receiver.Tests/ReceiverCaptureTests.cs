using System.IO.Abstractions.TestingHelpers;
using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// What a receiver says about its capture, and what happens when the capture goes wrong.
/// </summary>
/// <remarks>
/// Over <c>MockFileSystem</c>, so a capture is exercised end to end through the receiver without a disk.
/// </remarks>
public class ReceiverCaptureTests
{
    #region Non-Public Data Members

    // Rooted per OS, as FileSinkRotationTests explains: MockFileSystem follows the host, so on Linux a Windows
    // literal is one odd filename in the current folder rather than a path — and a capture meant to fail because
    // its folder is a file would write happily there instead.
    private static readonly string CaptureFolder = OperatingSystem.IsWindows() ? @"C:\cap" : "/cap";

    private static readonly string CapturePath = Path.Combine(CaptureFolder, "capture.hl7");

    private const string Oru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|MSG1|P|2.5\rPID|1||X^^^MRN\rOBR|1";

    #endregion

    #region Non-Public Properties/Methods

    private static ReceiverOptions Capturing(string path, CaptureRotation? rotation = null)
        => new()
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = 0,
                Framing = Framing.Mllp,
            },
            Sinks = new SinkConfig
            {
                FilePath = path,
                FileFormat = FileFormat.NewlineDelimited,
                Rotation = rotation ?? new CaptureRotation(),
            },
        };

    /// <summary>
    /// A started, listening receiver plus the in-memory transport and file system behind it.
    /// </summary>
    private static async Task<(ReceiverManager Mgr, InMemoryTransport Listener, ReceiverDescriptor Desc)>
        StartAsync(MockFileSystem fs, ReceiverOptions options)
    {
        List<InMemoryTransport> endpoints = [];
        ReceiverManager manager = new(_ =>
        {
            InMemoryTransport listener = InMemoryTransport.Listener();
            endpoints.Add(listener);
            return listener;
        }, codecFactory: null, fileSystem: fs);

        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), options);
        return (manager, endpoints[0], desc);
    }

    private static async Task<IReadOnlyList<SendResult>> SendAsync(InMemoryTransport listener, int count)
    {
        ITransportChannel ch = await listener.ConnectAsync();
        List<SendResult> acks = [];
        for (int i = 0; i < count; i++)
        {
            acks.Add(await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru)));
        }

        return acks;
    }

    /// <summary>
    /// A file system where the capture's folder is a <em>file</em> — an ordinary operator typo, and one that
    /// fails every attempt to open the capture.
    /// </summary>
    private static MockFileSystem UnusableCaptureFolder()
    {
        MockFileSystem fs = new();
        fs.AddFile(CaptureFolder, new MockFileData("this is a file, not a folder"));
        return fs;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AReceiverWithNoCaptureFileReportsCaptureOff()
    {
        MockFileSystem fs = new();
        ReceiverOptions noCapture = Capturing(path: string.Empty);
        (ReceiverManager manager, _, ReceiverDescriptor desc) = await StartAsync(fs, noCapture);
        await using ReceiverManager owned = manager;

        Assert.Equal(CaptureState.Off, desc.Capture);
    }

    [Fact]
    public async Task ACapturingReceiverWritesTheMessageAndReportsThatItIsWriting()
    {
        MockFileSystem fs = new();
        (ReceiverManager manager, InMemoryTransport listener, ReceiverDescriptor started) =
            await StartAsync(fs, Capturing(CapturePath));
        await using ReceiverManager owned = manager;

        await SendAsync(listener, 1);
        await Wait.Until(() => fs.File.Exists(CapturePath));

        Assert.Equal(CaptureState.Writing, manager.Get(started.ReceiverId)!.Descriptor.Capture);
        Assert.Contains(Oru, fs.File.ReadAllText(CapturePath), StringComparison.Ordinal);
    }

    /// <summary>
    /// A capture that stops because it is full says so on the receiver, not only inside the sink.
    /// </summary>
    /// <remarks>
    /// The whole reason <see cref="CaptureState"/> is published. A receiver whose capture filled goes on
    /// receiving, parsing, acknowledging and showing messages — every other signal says it is healthy — so
    /// without this the operator finds out from an incomplete capture, later.
    /// </remarks>
    [Fact]
    public async Task AFullCaptureIsReportedOnTheReceiver()
    {
        MockFileSystem fs = new();
        (ReceiverManager manager, InMemoryTransport listener, ReceiverDescriptor started) = await StartAsync(
            fs,
            Capturing(CapturePath, new CaptureRotation
            {
                MaxFileBytes = 1,     // one message per file
                MaxFiles = 2,
                WhenFull = WhenCaptureFull.StopCapturing,
            }));
        await using ReceiverManager owned = manager;

        await SendAsync(listener, 4);

        await Wait.Until(() => manager.Get(started.ReceiverId)!.Descriptor.Capture == CaptureState.Full);

        // Still receiving: the capture stopping is not the receiver stopping.
        Assert.Equal(4, manager.Get(started.ReceiverId)!.Descriptor.MessagesReceived);
    }

    /// <summary>
    /// A capture that throws does not take the connection down with it.
    /// </summary>
    /// <remarks>
    /// <c>HandleAsync</c> is the codec's <c>onMessage</c> handler, so before this an <c>IOException</c> from a
    /// capture write propagated straight into the receive loop and dropped the peer. Rotation is what made that
    /// likely rather than remote — a full disk or a locked file is ordinary. Provoked here by pointing the
    /// capture at a path whose parent is a *file*, which is an ordinary operator typo, and asserted by sending
    /// a *second* message afterwards: reception surviving the first proves nothing if the channel died with it.
    /// </remarks>
    [Fact]
    public async Task ACaptureThatFailsDoesNotStopReception()
    {
        MockFileSystem fs = UnusableCaptureFolder();

        (ReceiverManager manager, InMemoryTransport listener, ReceiverDescriptor started) =
            await StartAsync(fs, Capturing(CapturePath));
        await using ReceiverManager owned = manager;

        await SendAsync(listener, 2);

        await Wait.Until(() => manager.Get(started.ReceiverId)!.Descriptor.MessagesReceived == 2);
        Assert.NotEqual(ReceiverStatus.Error, manager.Get(started.ReceiverId)!.Descriptor.Status);
    }

    /// <summary>
    /// A capture that fails says so once, latches, and leaves every message acknowledged.
    /// </summary>
    /// <remarks>
    /// The failure is a fact about the capture, not about each message. Reporting it per message turned a full
    /// disk or a locked file into one status push per message received — thousands a second at the rates a
    /// receiver is built for — and rewrote the receiver's reason from the receive loop on every one. So the count
    /// is asserted exactly, over enough messages that a per-message report could not pass by luck.
    /// </remarks>
    [Fact]
    public async Task ACaptureThatFailsIsReportedOnceAndLatchesFailed()
    {
        const int Messages = 25;
        MockFileSystem fs = UnusableCaptureFolder();

        (ReceiverManager manager, InMemoryTransport listener, ReceiverDescriptor started) =
            await StartAsync(fs, Capturing(CapturePath));
        await using ReceiverManager owned = manager;

        int statusChanges = 0;
        manager.StatusChanged += _ => Interlocked.Increment(ref statusChanges);

        IReadOnlyList<SendResult> acks = await SendAsync(listener, Messages);

        // Every send waited for its acknowledgement, and the report is raised before the ACK is returned, so
        // the count is settled by the time the last send comes back.
        Assert.All(acks, a => Assert.Equal(AckCode.AA, a.Code));
        Assert.Equal(1, Volatile.Read(ref statusChanges));

        ReceiverDescriptor desc = manager.Get(started.ReceiverId)!.Descriptor;
        Assert.Equal(CaptureState.Failed, desc.Capture);
        Assert.NotNull(desc.Failure);
        Assert.Equal(ReceiverStatus.Listening, desc.Status);
        Assert.Equal(Messages, desc.MessagesReceived);
    }

    #endregion
}
