using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of repointing a stream: the updated descriptor, any field-substitution warnings, and the rebuilt
/// schedule — null when the stream had not been scheduled, so there was nothing to rebuild.
/// </summary>
/// <remarks>
/// The schedule is returned rather than merely recomputed because a new source can be a poor fit for the timing
/// the stream already had — a single-message set under timestamp-delta replay has no gaps to derive — and the
/// caller has to be able to say so. This mirrors what <c>POST /api/streams/{id}/schedule</c> returns.
/// </remarks>
public sealed record StreamSourceChangedResponse(
    StreamDescriptor Descriptor,
    IReadOnlyList<SubstitutionWarning> SubstitutionWarnings,
    SendSchedule? Schedule);
