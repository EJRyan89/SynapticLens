using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of synthesizing a source into the library: the new template id, name, message count, validation, any
/// substitutions that could not be applied, and any part of the target that could not be honoured.
/// </summary>
/// <remarks>
/// Separate from <see cref="TemplateCreatedResponse"/>, which the import endpoint returns, rather than widening
/// that one: substitution warnings are meaningless for a file that was read rather than built. The validation
/// results are what make a non-conformant substitution visible — the generator reports such a set rather than
/// refusing it, so the verdict travelling with the set is the whole mechanism.
/// </remarks>
/// <param name="TemplateId">The registered source, addressable exactly like an import.</param>
/// <param name="Name">The source's library name, derived from the message type when none was given.</param>
/// <param name="MessageCount">How many messages were synthesized.</param>
/// <param name="ValidationResults">The verdict on the set, under the target it was generated for.</param>
/// <param name="SubstitutionWarnings">Field substitutions that could not be applied, empty when all were.</param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them. It matters
/// most here: an unresolvable profile id narrows nothing, so the offered types silently widen to everything.
/// </param>
public sealed record GeneratedSetResponse(
    string TemplateId,
    string Name,
    int MessageCount,
    IReadOnlyList<ValidationResult> ValidationResults,
    IReadOnlyList<SubstitutionWarning> SubstitutionWarnings,
    IReadOnlyList<TargetWarning> TargetWarnings);
