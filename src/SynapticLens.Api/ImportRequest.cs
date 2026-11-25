using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request to import a message set — from raw <c>Content</c> or an existing <c>FilePath</c>
/// (<c>Content</c> takes precedence). <c>Name</c> is an optional display label. <c>Standard</c> is the
/// conformance profile the source is validated against (the default profile when omitted).
/// </summary>
public sealed record ImportRequest(string? FilePath, string? Content, string? Name, Hl7Standard? Standard);
