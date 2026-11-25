using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Optional body for promoting a receiver capture into the shared source library. <c>Standard</c> is the
/// conformance profile the promoted messages are validated against (the default profile when omitted).
/// </summary>
public sealed record PromoteRequest(Hl7Standard? Standard);
