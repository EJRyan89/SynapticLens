using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request for the standard optional segments a generated message can be asked to carry. <c>Standard</c> is the
/// conformance target (the default profile when omitted) and <c>MsgType</c> the type being generated; the answer
/// comes from the structure that target's profiles publish for it.
/// </summary>
public sealed record OptionalSegmentsRequest(Hl7Standard? Standard, string MsgType);
