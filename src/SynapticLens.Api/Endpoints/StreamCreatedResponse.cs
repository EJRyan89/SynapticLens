using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of creating a stream instance: the stream descriptor, any field-substitution warnings, and any part of
/// the conformance target this build could not honour.
/// </summary>
/// <param name="Descriptor">The created stream.</param>
/// <param name="SubstitutionWarnings">
/// Substitutions that could not be applied, empty when all were. A dropped substitution changes nothing and
/// otherwise says nothing, so these must reach the caller.
/// </param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them. Read from the
/// target the created instance <em>resolved</em>, since the request may name none and get the default.
/// </param>
public sealed record StreamCreatedResponse(
    StreamDescriptor Descriptor,
    IReadOnlyList<SubstitutionWarning> SubstitutionWarnings,
    IReadOnlyList<TargetWarning> TargetWarnings);
