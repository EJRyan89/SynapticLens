using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request to point an existing stream at a different registered source, optionally applying field
/// <c>Substitutions</c> (null means none).
/// </summary>
/// <remarks>
/// Substitutions are restated rather than carried over, because they are expressed against the source's fields:
/// a path that resolved in the old set may not exist in the new one, and silently reusing it would report
/// warnings about a source the caller never chose.
/// </remarks>
/// <param name="TemplateId">The registered source to replay instead.</param>
/// <param name="Substitutions">Field substitutions applied once, now, never during replay.</param>
public sealed record ChangeStreamSourceRequest(string TemplateId, FieldSubstitution[]? Substitutions);
