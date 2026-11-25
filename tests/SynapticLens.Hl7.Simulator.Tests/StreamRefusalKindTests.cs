using SynapticLens.Core.Models;
using SynapticLens.Core.Refusals;
using SynapticLens.Hl7.Core;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// Each stream refusal carries the kind that names it, and the parameters a sentence about it needs.
/// </summary>
/// <remarks>
/// The sibling suites prove these paths refuse and assert their sentences. What is pinned here is the machine-
/// readable half: the kind, which is how a renderer tells two refusals apart without reading English, and the
/// parameters, which are how it names the stream or the state in a sentence of its own. A constant copied to the
/// wrong path reads correctly at the throw site and passes the vocabulary test, so it can only be caught here.
/// <para>
/// The expectations are literals rather than the constants the throw sites use, for the reason
/// <c>docs/guidelines/code-review.md</c> gives: an expectation written as the constant agrees with the
/// production code whatever that constant's value becomes.
/// </para>
/// </remarks>
public class StreamRefusalKindTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private StreamManager Seeded(out string templateId)
    {
        StreamManager manager = new();
        templateId = manager.RegisterTemplate("single.hl7", _parser.ParseFile(Adt), []).TemplateId;
        return manager;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AnUnknownStreamIsNamedAndCarriesTheIdItLookedFor()
    {
        StreamManager manager = new();

        NotFoundRefusal ex = await Assert.ThrowsAsync<NotFoundRefusal>(() => manager.StartAsync("nope"));

        Assert.Equal("UnknownStream", ex.Kind);
        Assert.Equal("nope", ex.Parameters["id"]);
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task AnUnknownTemplateIsNamedAndCarriesTheIdItLookedFor()
    {
        StreamManager manager = new();

        NotFoundRefusal ex = Assert.Throws<NotFoundRefusal>(
            () => manager.CreateInstance(Guid.NewGuid(), "no-such-template", "s", []));

        Assert.Equal("UnknownTemplate", ex.Kind);
        Assert.Equal("no-such-template", ex.Parameters["id"]);
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task AStreamWithNoScheduleIsNamedAndCarriesItsName()
    {
        StreamManager manager = Seeded(out string templateId);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), templateId, "s", []);

        InvalidStateRefusal ex = await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAsync(inst.StreamId));

        Assert.Equal("ScheduleRequired", ex.Kind);
        // The stream's name and nothing else: the same refusal answers Start All, which has to say which stream
        // it is about, and a renderer's sentence interpolates exactly this.
        Assert.Equal(new Dictionary<string, string> { ["name"] = "s" }, ex.Parameters);
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task AStreamWithNoTransportIsNamed()
    {
        StreamManager manager = Seeded(out string templateId);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), templateId, "s", []);
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1 });

        InvalidStateRefusal ex = await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAsync(inst.StreamId));

        Assert.Equal("TransportRequired", ex.Kind);
        await manager.DisposeAsync();
    }

    [Fact]
    public async Task ABlockingTimingWarningIsNamedSeparatelyFromAMissingSchedule()
    {
        StreamManager manager = Seeded(out string templateId);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), templateId, "s", []);
        // One message replayed by timestamp delta has no second timestamp to take a delta from.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.TimestampDelta });
        manager.SetTransport(inst.StreamId, new TransportOptions());

        InvalidStateRefusal ex = await Assert.ThrowsAsync<InvalidStateRefusal>(() => manager.StartAsync(inst.StreamId));

        Assert.Equal("BlockingTimingWarnings", ex.Kind);
        await manager.DisposeAsync();
    }

    #endregion
}
