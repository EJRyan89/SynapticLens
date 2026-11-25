using SynapticLens.Core.Models;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Sinks;

namespace SynapticLens.Hl7.Receiver.Models;

/// <summary>
/// Receiver configuration: transport + validation + sinks.
/// </summary>
public sealed record ReceiverOptions
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public required TransportOptions Transport { get; init; }
    public bool ValidateOnReceive { get; init; }
    public SinkConfig Sinks { get; init; } = new();

    /// <summary>
    /// The conformance target this receiver validates against (default: HL7 v2.6 + IHE).
    /// </summary>
    public Hl7Standard Standard { get; init; } = Hl7Standard.Default;

    /// <summary>
    /// The most received messages kept in memory for the live view and for promotion; past it the oldest go.
    /// The file capture in <see cref="Sinks"/> is unaffected and remains the complete record.
    /// </summary>
    public int CaptureCapacity { get; init; } = CaptureBufferSink.DefaultCapacity;

    #endregion
}
