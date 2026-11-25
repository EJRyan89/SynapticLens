using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request for the message types that can be synthesized for a conformance target. <c>Standard</c> is the target
/// (the default profile when omitted); the answer narrows as profiles pin the message type.
/// </summary>
public sealed record GeneratableTypesRequest(Hl7Standard? Standard);
