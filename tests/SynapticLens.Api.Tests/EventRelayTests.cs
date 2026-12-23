using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using SynapticLens.Api.Hubs;
using SynapticLens.Api.Realtime;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.Hl7.Simulator;
using SynapticLens.TestSupport;

namespace SynapticLens.Api.Tests;

public class EventRelayTests
{
    #region Non-Public Data Members

    // MSH-10 is MSGA1B2 and MSH-7 is 20240102030405; both are read back off the pushed payload as literals.
    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240102030405||ADT^A01|MSGA1B2|P|2.5\rEVN|A01|20240102030405\rPID|1||PAT100~PAT200^^^HOSP\rPV1|1|I|W\r";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A codec that acknowledges at once, so the send completes without anything on the far end.
    /// </summary>
    private static IHl7Codec Acking()
    {
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new SendResult(AckCode.AA, null)));
        return codec;
    }

    /// <summary>
    /// Replays <see cref="Adt"/> once and returns the first batch the relay pushes, serialized.
    /// </summary>
    /// <remarks>
    /// Serialized with the hub's own options rather than reflected over: JSON is the shape
    /// the renderer actually receives — so callers assert the wire names the frontend reads by.
    /// </remarks>
    private static async Task<string> FirstSentBatchJsonAsync(bool freshControlIds = false)
    {
        IHubContext<ToolboxHub> hub = Substitute.For<IHubContext<ToolboxHub>>();
        // The batch payload itself, not just the fact that one arrived — the fields are the subject here.
        TaskCompletionSource<object> pushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Clients.All
            .SendCoreAsync("MessagesSent", Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                object?[]? args = call.Arg<object?[]>();
                if (args is [object batch, ..])
                {
                    pushed.TrySetResult(batch);
                }

                return Task.CompletedTask;
            });

        await using ReceiverManager receiver = new();
        await using StreamManager simulator = new(
            _ => InMemoryTransport.Dialler(Substitute.For<ITransportChannel>()),
            _ => Acking());
        using EventRelay relay = new(hub, simulator, receiver, new ImportRegistry());

        StreamTemplate template = simulator.RegisterTemplate("t", new Hl7Parser().ParseFile(Adt), []);
        StreamInstance inst = simulator.CreateInstance(
            Guid.NewGuid(), template.TemplateId, "s", [], freshControlIds: freshControlIds);
        simulator.BuildSchedule(inst.StreamId, new ReplayOptions
        {
            Mode = TimingMode.FixedRate,
            FixedRateHz = 1,
            LoopCount = 1
        });
        simulator.SetTransport(inst.StreamId, new TransportOptions { Protocol = Protocol.Tcp, Framing = Framing.Mllp });

        await simulator.StartAsync(inst.StreamId).WaitAsync(TimeSpan.FromSeconds(10));

        // The relay batches on a ~100ms timer, so the push arrives a beat after the send.
        object batch = await pushed.Task.WaitAsync(TimeSpan.FromSeconds(30));

        return JsonSerializer.Serialize(batch, WireJson.Options());
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A sent feed item carries the message's own control id and timestamp.
    /// </summary>
    /// <remarks>
    /// A feed row is exactly what this batch item carries, so a column that has no field here cannot exist —
    /// which is why the HL7 columns were a backend change before they were a UI one. Asserted on the pushed
    /// payload rather than through the renderer, because between the two sits SignalR: a field renamed here and
    /// not there fails no compiler.
    /// <para>
    /// The expectations are literals lifted from the fixture, not values re-read through the parser, so an
    /// extraction reading the wrong field position fails rather than agreeing with itself.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task SentFeedItemsCarryTheControlIdAndMessageTime()
    {
        string json = await FirstSentBatchJsonAsync();

        Assert.Contains("\"controlId\":\"MSGA1B2\"", json, StringComparison.Ordinal);
        Assert.Contains("2024-01-02T03:04:05", json, StringComparison.Ordinal);
        // Routing too: MSH-3/4 and MSH-5/6 pipe-joined, read off the message rather than the stream’s
        // connection settings — which is why they can differ per message in one set.
        Assert.Contains("\"sender\":\"App|Fac\"", json, StringComparison.Ordinal);
        Assert.Contains("\"receiver\":\"R|RF\"", json, StringComparison.Ordinal);
        // Component 1 of PID-3 first repetition - not PAT100~PAT200, which a component-first read gives.
        Assert.Contains("\"patientId\":\"PAT100\"", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// With fresh control ids, a sent feed item carries the id that send actually carried, not the source's.
    /// </summary>
    /// <remarks>
    /// The column exists to relate a row to the acknowledgement that answered it, which names the id sent. Showing
    /// the source's instead would put an id beside every row that no acknowledgement ever mentions.
    /// </remarks>
    [Fact]
    public async Task ASentFeedItemCarriesTheControlIdItsSendCarried()
    {
        string json = await FirstSentBatchJsonAsync(freshControlIds: true);

        Assert.DoesNotContain("MSGA1B2", json, StringComparison.Ordinal);
        Assert.Matches("\"controlId\":\"[0-9A-Z]{6}-1\"", json);
    }

    [Fact]
    public async Task ReceiverStatusChangeIsPushedToTheHub()
    {
        // The relay broadcasts via Clients.All.SendAsync(method, payload); the SignalR extension routes
        // that to IClientProxy.SendCoreAsync. Complete a TCS when the expected method is pushed (thread-safe,
        // so no polling of the substitute's call list while the relay pushes from a background thread).
        IHubContext<ToolboxHub> hub = Substitute.For<IHubContext<ToolboxHub>>();
        TaskCompletionSource pushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Clients.All
            .SendCoreAsync("ReceiverStatus", Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                pushed.TrySetResult();
                return Task.CompletedTask;
            });

        await using ReceiverManager receiver = new();
        await using StreamManager simulator = new();
        using EventRelay relay = new(hub, simulator, receiver, new ImportRegistry());

        await receiver.StartAsync(Guid.NewGuid(), new ReceiverOptions
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = 0 // assigned by the OS at bind; this test never dials in, so it need not know which
            }
        });

        // WaitAsync throws on timeout — which fails the test, meaning no ReceiverStatus push arrived.
        await pushed.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    /// <summary>
    /// A change to the source library is pushed to every client, carrying no workspace.
    /// </summary>
    /// <remarks>
    /// The one hub event that is not per workspace, because the library is not: every open tab's Sources list is
    /// a copy of the same registry, and a copy nobody tells goes stale the moment another tab adds a source. The
    /// payload is asserted to have no <c>workspaceId</c>, since one would make the renderer's per-tab filter drop
    /// it in every tab but one.
    /// </remarks>
    [Fact]
    public async Task ALibraryChangeIsPushedToEveryClientWithNoWorkspace()
    {
        IHubContext<ToolboxHub> hub = Substitute.For<IHubContext<ToolboxHub>>();
        TaskCompletionSource<object> pushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Clients.All
            .SendCoreAsync("SourcesChanged", Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (call.Arg<object?[]>() is [object payload, ..])
                {
                    pushed.TrySetResult(payload);
                }

                return Task.CompletedTask;
            });

        await using ReceiverManager receiver = new();
        await using StreamManager simulator = new();
        ImportRegistry sources = new();
        using EventRelay relay = new(hub, simulator, receiver, sources);

        sources.Add("generated", [], [], new Hl7Standard(Hl7Version.V26, []));

        string json = JsonSerializer.Serialize(await pushed.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.DoesNotContain("workspaceId", json, StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
