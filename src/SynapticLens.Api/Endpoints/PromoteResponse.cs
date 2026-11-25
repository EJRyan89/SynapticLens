using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of promoting a receiver capture into the source library: the new source id, message count, and any part
/// of the target that could not be honoured.
/// </summary>
/// <param name="SourceId">The registered source, addressable exactly like an import.</param>
/// <param name="MessageCount">How many captured messages were promoted.</param>
/// <param name="Dropped">
/// How many earlier messages the capture had already let go to stay within its capacity, so were not promoted.
/// Zero unless the receiver ran past its capacity; the file capture, when configured, still holds them.
/// </param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them. A capture is
/// validated as it is promoted and those findings are kept as the library's error counts, so the shortfall is
/// recorded on the source too — see <see cref="ImportEntry.TargetWarnings"/>.
/// </param>
public sealed record PromoteResponse(
    string SourceId,
    int MessageCount,
    long Dropped,
    IReadOnlyList<TargetWarning> TargetWarnings);
