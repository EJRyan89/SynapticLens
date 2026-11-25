using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of starting a receiver: the receiver descriptor, and any part of the conformance target this build
/// could not honour.
/// </summary>
/// <remarks>
/// The endpoint returned the descriptor bare until every target-taking endpoint was made to answer for what it
/// could not apply. A wrapper rather than a field on <see cref="ReceiverDescriptor"/>: the shortfall belongs to
/// the request that started this receiver, not to the receiver, and the descriptor is also what the listing
/// endpoint returns — where a request-level fact would have no meaning.
/// </remarks>
/// <param name="Descriptor">The started receiver.</param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them.
/// </param>
public sealed record ReceiverStartedResponse(
    ReceiverDescriptor Descriptor,
    IReadOnlyList<TargetWarning> TargetWarnings);
