using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request to check an already-imported source against a conformance target. <c>Standard</c> is the target to
/// check against (the default profile when omitted) — not necessarily the one the source was imported under.
/// </summary>
public sealed record ValidateTemplateRequest(Hl7Standard? Standard);
