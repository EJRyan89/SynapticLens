using System.Text.Json;
using SynapticLens.Core.Models;
using SynapticLens.Core.Streaming;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Tests;

/// <summary>
/// What survives the one JSON line a worker is started with.
/// </summary>
/// <remarks>
/// The host and the worker each serialize with web defaults, so that is what this round-trips through. A slot's
/// identifier span dropped on the way would leave a dispatched stream sending the source's bytes verbatim while
/// an in-process one rewrote them — the divergence between the two runnables that nothing else would report.
/// </remarks>
public class WorkerStartCommandTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ASlotsIdentifierSpanSurvivesTheStartCommand()
    {
        SendSchedule schedule = new(
            [new SendSlot(0, 0, [1, 2, 3], new PayloadSpan(1, 2)), new SendSlot(1, 10, [4])], 20, 10, 10, 0, []);
        WorkerStartCommand command = new(schedule, new TransportOptions(), 2, DateTimeOffset.UnixEpoch);

        WorkerStartCommand? back = JsonSerializer.Deserialize<WorkerStartCommand>(
            JsonSerializer.Serialize(command, Web), Web);

        Assert.NotNull(back);
        Assert.Equal(new PayloadSpan(1, 2), back.Schedule.Slots[0].IdentifierSpan);
        Assert.Null(back.Schedule.Slots[1].IdentifierSpan);
        Assert.Equal([1, 2, 3], back.Schedule.Slots[0].Payload);
    }

    #endregion
}
