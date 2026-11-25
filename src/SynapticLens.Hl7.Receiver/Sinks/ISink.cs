using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Receiver.Sinks;

/// <summary>
/// A destination for received messages.
/// </summary>
public interface ISink : IAsyncDisposable
{
    #region Public Interface

    /// <summary>
    /// Handles one received message — its <paramref name="parsed"/> form plus the original
    /// <paramref name="raw"/> bytes.
    /// </summary>
    /// <remarks>
    /// The receiver reports every exception thrown here, once each, and goes on receiving. So a sink whose failure
    /// will outlast the next message throws once and then stops trying, as <see cref="FileSink"/> does — one
    /// that threw per message would be reported per message.
    /// </remarks>
    Task OnMessageAsync(ParsedMessage parsed, byte[] raw, CancellationToken ct = default);

    #endregion
}
