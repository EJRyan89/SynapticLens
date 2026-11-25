namespace SynapticLens.Hl7.Receiver.Models;

/// <summary>
/// Where received messages are routed.
/// </summary>
public sealed record SinkConfig
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The capture file. Null or empty captures nothing to disk.
    /// </summary>
    /// <remarks>
    /// With <see cref="Rotation"/> in force this is the <em>first</em> file; the rest are named beside it.
    /// </remarks>
    public string? FilePath { get; init; }

    /// <summary>
    /// Whether each captured message is MLLP-framed or written newline-delimited.
    /// </summary>
    public FileFormat FileFormat { get; init; } = FileFormat.NewlineDelimited;

    /// <summary>
    /// How the capture is bounded. The default rotates nothing — one file, growing without limit.
    /// </summary>
    public CaptureRotation Rotation { get; init; } = new();

    #endregion
}
