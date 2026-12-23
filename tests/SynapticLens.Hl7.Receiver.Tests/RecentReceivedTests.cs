using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// The record a receiver keeps of what it received, which a feed that was not connected reads back.
/// </summary>
/// <remarks>
/// The live event is pushed once and not replayed, so a message that arrived before the renderer's connection came
/// up exists for that feed only here. The stream keeps the same record of its sends, pinned in the Simulator's
/// <c>RecentSendsTests</c>.
/// </remarks>
public class RecentReceivedTests
{
    #region Non-Public Data Members

    private const string Oru =
        "MSH|^~\\&|App|Fac|R|RF|20240102030405||ORU^R01|MSGA1B2|P|2.5\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72";

    #endregion

    #region Test Methods

    /// <summary>
    /// By the time a message is announced it is already in the record, so nothing a listener heard of is missing
    /// from what a late reader is given — the order the renderer's re-read relies on to leave no gap.
    /// </summary>
    [Fact]
    public async Task AMessageIsRecordedBeforeItIsAnnounced()
    {
        List<InMemoryTransport> endpoints = [];
        await using ReceiverManager manager = new(_ =>
        {
            InMemoryTransport listener = InMemoryTransport.Listener();
            endpoints.Add(listener);
            return listener;
        });

        TaskCompletionSource<(ReceivedNotification Announced, IReadOnlyList<ReceivedNotification> Recorded)> heard =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.MessageReceived += (endpoint, n) => heard.TrySetResult((n, endpoint.RecentReceived.Snapshot()));

        await manager.StartAsync(Guid.NewGuid(), new ReceiverOptions
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = 0,
                Framing = Framing.Mllp,
            },
        });

        ITransportChannel ch = await endpoints[0].ConnectAsync();
        await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru));

        (ReceivedNotification announced, IReadOnlyList<ReceivedNotification> recorded) =
            await heard.Task.WaitAsync(TimeSpan.FromSeconds(30));
        ReceivedNotification only = Assert.Single(recorded);
        Assert.Same(announced, only);
        Assert.Equal("MSGA1B2", only.ControlId);
    }

    #endregion
}
