using SynapticLens.Core.Models;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Hl7.Simulator.Tests;

public class StreamManagerTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private (StreamManager mgr, string templateId) Seed()
    {
        StreamManager manager = new();
        IReadOnlyList<ParsedMessage> msgs = _parser.ParseFile(Adt);
        StreamTemplate t = manager.RegisterTemplate("adt.hl7", msgs, []);
        return (manager, t.TemplateId);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void InstancesPartitionByWorkspace()
    {
        (StreamManager manager, string tid) = Seed();
        Guid wsA = Guid.NewGuid();
        Guid wsB = Guid.NewGuid();
        manager.CreateInstance(wsA, tid, "a1", []);
        manager.CreateInstance(wsA, tid, "a2", []);
        manager.CreateInstance(wsB, tid, "b1", []);

        Assert.Equal(2, manager.ListByWorkspace(wsA).Count);
        Assert.Single(manager.ListByWorkspace(wsB));
    }

    [Fact]
    public void PerInstanceSubstitutionsAreIsolated()
    {
        (StreamManager manager, string tid) = Seed();
        Guid workspaceId = Guid.NewGuid();
        StreamInstance a = manager.CreateInstance(workspaceId, tid, "a", [new FieldSubstitution("PV1.3", "ROOM_A")]);
        StreamInstance b = manager.CreateInstance(workspaceId, tid, "b", [new FieldSubstitution("PV1.3", "ROOM_B")]);

        Assert.Equal("ROOM_A", a.Messages[0].Segment(Hl7Segments.Pv1)![3]);
        Assert.Equal("ROOM_B", b.Messages[0].Segment(Hl7Segments.Pv1)![3]);
    }

    [Fact]
    public void BuildScheduleSetsDescriptorScheduled()
    {
        (StreamManager manager, string tid) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), tid, "a", []);
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 10, LoopCount = 1 });

        Assert.Equal(StreamStatus.Scheduled, inst.Descriptor.Status);
    }

    [Fact]
    public void SetTransportIsReflectedInTheDescriptorSoTheEditFormCanPreFill()
    {
        (StreamManager manager, string tid) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), tid, "a", []);
        Assert.Null(inst.Descriptor.Transport); // no connection until the first connect

        manager.SetTransport(inst.StreamId, new TransportOptions { Role = TransportRole.Client, Host = "example", Port = 6000 });

        Assert.Equal(6000, inst.Descriptor.Transport!.Port);
        Assert.Equal("example", inst.Descriptor.Transport.Host);
    }

    #endregion
}
