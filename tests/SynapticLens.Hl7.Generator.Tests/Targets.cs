using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// Conformance targets these tests name explicitly.
/// </summary>
/// <remarks>
/// Tests written against the IHE ITI common layer over v2.6 name it here rather than relying on
/// <see cref="Hl7Standard.Default"/>, which is DEC: what such a test asserts is a fact about ITI, and it should
/// keep asserting it whatever the default becomes.
/// </remarks>
internal static class Targets
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// HL7 v2.6 with the IHE ITI common layer applied.
    /// </summary>
    public static Hl7Standard ItiCommonV26 { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]);

    #endregion
}
