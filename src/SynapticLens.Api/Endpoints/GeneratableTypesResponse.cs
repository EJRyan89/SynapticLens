using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// What the generator can synthesize for a conformance target, and any part of that target this build could not
/// honour.
/// </summary>
/// <remarks>
/// This endpoint returned a bare array until the version-coherence warning landed, and the array alone could not
/// answer the question its own emptiness raises. A profile applied over a version it is not defined over admits
/// nothing, so the list comes back empty — indistinguishable, to a caller, from a profile that simply has no
/// synthesisable transactions. The warning is the difference, and it cannot arrive any other way: with no type
/// offered there is nothing to generate, so the caller never reaches a response that carries one.
/// <para>
/// Both halves are computed from one resolved target, so the list and the explanation can never describe
/// different ones.
/// </para>
/// </remarks>
/// <param name="Types">The fully qualified message types synthesisable for the target, possibly empty.</param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them.
/// </param>
public sealed record GeneratableTypesResponse(
    IReadOnlyCollection<string> Types,
    IReadOnlyList<TargetWarning> TargetWarnings);
