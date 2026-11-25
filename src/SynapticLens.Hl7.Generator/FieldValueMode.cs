namespace SynapticLens.Hl7.Generator;

/// <summary>
/// How a <see cref="GeneratedField"/>'s values are spread across the generated set.
/// </summary>
/// <remarks>
/// Stated rather than inferred from how many values were supplied. The obvious alternative — one value means
/// every message, several mean cycle — makes typing a second value silently change what the first one meant,
/// which is the class of quiet mode-switch this codebase treats as a defect rather than a convenience.
/// </remarks>
public enum FieldValueMode
{
    /// <summary>
    /// Every message gets the first value.
    /// </summary>
    Uniform,

    /// <summary>
    /// Message <c>i</c> gets value <c>i % count</c>, so the values repeat in turn across the set.
    /// </summary>
    Cycle,
}
