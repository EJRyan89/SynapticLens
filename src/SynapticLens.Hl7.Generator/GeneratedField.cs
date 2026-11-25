using SynapticLens.Hl7.Core;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// A field the generator sets, and the values it takes across the generated set.
/// </summary>
/// <remarks>
/// The escape hatch from <see cref="GenerationSpec"/>'s typed properties, which reach only the handful of fields
/// the segment templates expose. Applied <em>after</em> a message is built, so a value can depart from what the
/// structure map produced — including into non-conformance, which is generated and reported rather than refused.
/// <para>
/// It cannot add a segment: a path naming one the message does not carry is reported in
/// <see cref="GenerationResult.Warnings"/>, as is a path that does not parse and a field carrying no values at
/// all. A locally defined segment is added through <see cref="GenerationSpec.LocalSegments"/>, and then reached
/// by a path like any other.
/// </para>
/// </remarks>
/// <param name="Path">An <see cref="Hl7Path"/> address — <c>SEG.field[[rep]][.component[.subcomponent]]</c>.</param>
/// <param name="Mode">Whether <paramref name="Values"/> apply uniformly or cycle across the set.</param>
/// <param name="Values">
/// The values themselves. Under <see cref="FieldValueMode.Uniform"/> only the first is used, and supplying more
/// is reported rather than ignored — the combination contradicts the mode it was given.
/// </param>
public sealed record GeneratedField(
    string Path,
    FieldValueMode Mode,
    IReadOnlyList<string> Values);
