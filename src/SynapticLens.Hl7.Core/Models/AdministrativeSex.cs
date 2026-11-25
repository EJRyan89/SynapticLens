namespace SynapticLens.Hl7.Core.Models;

/// <summary>
/// A patient's administrative sex, as HL7 User-defined Table 0001 enumerates it (PID-8).
/// </summary>
/// <remarks>
/// An enum rather than a string because a caller choosing from it cannot express a code the table does not
/// list — which is what lets a generated PID-8 satisfy the validator by construction rather than by the caller
/// having typed carefully. Anything outside the table is still reachable, through the field-substitution path,
/// where departing from the standard is the explicit intent.
/// <para>
/// Members are named rather than spelled as their codes (CA1707 forbids a one-letter <c>A</c> as much as
/// readability does): the wire codes live in <see cref="AdministrativeSexCodes"/>, the same split
/// <see cref="Hl7Version"/> and <see cref="Hl7Standard.VersionWireValue"/> already use.
/// </para>
/// </remarks>
public enum AdministrativeSex
{
    /// <summary>
    /// Female — Table 0001 <c>F</c>.
    /// </summary>
    Female,

    /// <summary>
    /// Male — Table 0001 <c>M</c>.
    /// </summary>
    Male,

    /// <summary>
    /// Other — Table 0001 <c>O</c>.
    /// </summary>
    Other,

    /// <summary>
    /// Unknown — Table 0001 <c>U</c>.
    /// </summary>
    Unknown,

    /// <summary>
    /// Ambiguous — Table 0001 <c>A</c>.
    /// </summary>
    Ambiguous,

    /// <summary>
    /// Not applicable — Table 0001 <c>N</c>.
    /// </summary>
    NotApplicable,
}

/// <summary>
/// The wire codes HL7 Table 0001 gives each <see cref="AdministrativeSex"/>.
/// </summary>
public static class AdministrativeSexCodes
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The Table 0001 code for <paramref name="sex"/>, e.g. <c>"F"</c>.
    /// </summary>
    /// <remarks>
    /// Throws rather than falling back on an empty string, for the reason
    /// <see cref="Hl7Standard.VersionWireValue"/> does: a member added to the enum and forgotten here would
    /// otherwise generate a PID-8 that is silently unvalued, which reads as "not stated" rather than as a bug.
    /// </remarks>
    /// <param name="sex">The administrative sex to encode.</param>
    /// <returns>The Table 0001 code.</returns>
    /// <exception cref="NotSupportedException">The member has no code mapped.</exception>
    public static string WireValue(this AdministrativeSex sex)
        => sex switch
        {
            AdministrativeSex.Female => "F",
            AdministrativeSex.Male => "M",
            AdministrativeSex.Other => "O",
            AdministrativeSex.Unknown => "U",
            AdministrativeSex.Ambiguous => "A",
            AdministrativeSex.NotApplicable => "N",
            _ => throw new NotSupportedException($"No HL7 Table 0001 code for administrative sex {sex}."),
        };

    #endregion
}
