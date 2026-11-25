using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of importing a source into the library: the new template id, name, message count, validation, and any
/// part of the target that could not be honoured.
/// </summary>
/// <param name="TemplateId">The registered source.</param>
/// <param name="Name">The source's library name.</param>
/// <param name="MessageCount">How many messages were read.</param>
/// <param name="ValidationResults">The verdict on the set, under the target it was imported against.</param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them. Also recorded
/// on the source itself, since these findings are kept as the library's error counts — see
/// <see cref="ImportEntry.TargetWarnings"/>.
/// </param>
public sealed record TemplateCreatedResponse(
    string TemplateId,
    string Name,
    int MessageCount,
    IReadOnlyList<ValidationResult> ValidationResults,
    IReadOnlyList<TargetWarning> TargetWarnings);
