using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request to analyze the source set identified by <c>SourceId</c>. <c>Standard</c> is the conformance target
/// its compliance is measured against (the default profile when omitted) — the same shape
/// <see cref="ValidateTemplateRequest"/> takes, because they are two views of one question.
/// </summary>
public sealed record AnalyzeRequest(string SourceId, Hl7Standard? Standard);
