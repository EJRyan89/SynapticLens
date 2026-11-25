using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Generator;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// The standard optional segments a message type can be generated with for a conformance target, how many of each
/// segment it can carry, and any part of that target this build could not honour.
/// </summary>
/// <remarks>
/// Served for the reason <see cref="GeneratableTypesResponse"/> is: a menu written in the renderer can offer what
/// the generator then refuses, and here the gap would be wide — which positions are on offer depends on the
/// published structure, on what the message already carries, and on which fields this build can fill.
/// <para>
/// Empty has two causes that look identical from the outside, which is why the warnings ride along: the target's
/// profiles publish no structure for the type, and they publish one that leaves nothing this build can add.
/// </para>
/// <para>
/// The instance counts travel on the same answer because they are one chain with the offer: both are keyed to the
/// target and the type, and a count applies to an optional segment only once it is ticked — so a caller holding
/// one without the other could offer a count for a segment it no longer shows.
/// </para>
/// </remarks>
/// <param name="Segments">The segment ids that can be asked for, alphabetically, possibly empty.</param>
/// <param name="Repeatable">
/// The segments — required ones, and optional ones from <paramref name="Segments"/> — a message can carry more than
/// one instance of, each with the most its position admits, alphabetically.
/// </param>
/// <param name="TargetWarnings">
/// Parts of the requested target this build could not honour, empty when it honoured all of them.
/// </param>
public sealed record OptionalSegmentsResponse(
    IReadOnlyCollection<string> Segments,
    IReadOnlyList<RepeatableSegment> Repeatable,
    IReadOnlyList<TargetWarning> TargetWarnings);
