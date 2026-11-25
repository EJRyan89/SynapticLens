using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// What a generation run produced: the message set, and anything it could not do.
/// </summary>
/// <remarks>
/// <see cref="Warnings"/> is why this is a record rather than a bare message list. A substitution naming a
/// segment the structure did not produce, or a path that does not parse, is skipped — and a skipped
/// substitution that says nothing looks exactly like one that worked. Returning the two together makes every
/// caller decide what to do with them instead of letting the seam quietly drop them.
/// </remarks>
/// <param name="Messages">The synthesized set, with any substitutions already applied.</param>
/// <param name="Warnings">Substitutions that could not be applied, empty when all of them were.</param>
public sealed record GenerationResult(
    IReadOnlyList<ParsedMessage> Messages,
    IReadOnlyList<SubstitutionWarning> Warnings);
