namespace SynapticLens.Hl7.Generator;

/// <summary>
/// A segment a message can carry more than one instance of, and how many its position admits.
/// </summary>
/// <param name="Segment">The segment id.</param>
/// <param name="MaxInstances">The most instances the position admits, or null where nothing bounds it.</param>
public sealed record RepeatableSegment(string Segment, int? MaxInstances);
