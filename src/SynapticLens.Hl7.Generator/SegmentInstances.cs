using SynapticLens.Hl7.Core;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// How many instances of one segment each generated message carries.
/// </summary>
/// <remarks>
/// The within-message axis, stated apart from <see cref="FieldValueMode"/>, which is the across-messages one: a
/// cycled field gives each <em>message</em> a different value, while this gives one message several segments. Kept
/// apart because the two are easy to mistake for each other — three vital signs asked for by cycling come out as
/// three one-observation messages — and each instance is then valued through <see cref="GenerationSpec.Fields"/>
/// by its own <see cref="Hl7Path"/>, <c>OBX[2].5</c>.
/// </remarks>
/// <param name="Segment">
/// The segment id — one the message carries once: a required segment, an <c>optionalSegments</c> entry, or a
/// <c>localSegments</c> entry.
/// </param>
/// <param name="Count">
/// The total number of instances, at least one. How many a position admits is the conformance target's to say, and
/// <c>POST /api/generate/optional-segments</c> serves it.
/// </param>
public sealed record SegmentInstances(string Segment, int Count);
