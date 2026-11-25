using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of checking an existing source against a conformance target: the source's id, how many messages were
/// checked, every finding, and any part of the target that could not be honoured.
/// </summary>
/// <remarks>
/// Deliberately not <see cref="TemplateSummary"/>: that carries error and warning <i>counts</i>, which is all the
/// library list needs, and is exactly why the findings themselves had nowhere to be read. This is the shape that
/// gives them one.
/// </remarks>
/// <param name="TemplateId">The source that was checked.</param>
/// <param name="MessageCount">How many messages the verdict covers.</param>
/// <param name="ValidationResults">Every finding, each naming the message it is about.</param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them. Request-level
/// rather than a finding, because it belongs to no message in the set.
/// </param>
public sealed record TemplateValidatedResponse(
    string TemplateId,
    int MessageCount,
    IReadOnlyList<ValidationResult> ValidationResults,
    IReadOnlyList<TargetWarning> TargetWarnings);
