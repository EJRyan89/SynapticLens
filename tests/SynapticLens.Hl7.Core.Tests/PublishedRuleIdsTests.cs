using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The validation rule identifiers are values consumers key off, so their exact strings cannot change silently.
/// </summary>
/// <remarks>
/// A unit test rather than a conformance one: these strings are <em>ours</em>. No standard names them, so pinning
/// them is a contract with the people reading our output, not evidence of HL7 conformance — which is the line
/// <c>RequirementSource</c> draws. The acknowledgement codes look like the same kind of test and are not: HL7
/// Tables 0008 and 0155 mandate those, so they stay in the conformance suite, sourced to the tables.
/// <para>
/// Expectations are literals, never the constants — asserting a constant against itself pins nothing. The base
/// rule ids are here; the profile, terminology and content-module ids are pinned where they are exercised, by
/// conformance tests that match on the literal rule name.
/// </para>
/// </remarks>
public class PublishedRuleIdsTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TheValidationRuleIdsAreTheirPublishedValues()
    {
        Assert.Equal("MSH-Required", ValidationRules.MshRequired);
        Assert.Equal("Encoding-Chars", ValidationRules.EncodingChars);
        Assert.Equal("TS-DataType", ValidationRules.TsDataType);
        Assert.Equal("Field-Length", ValidationRules.FieldLength);
        Assert.Equal("Required-Segment", ValidationRules.RequiredSegment);
        Assert.Equal("MSH-MessageStructure", ValidationRules.MshMessageStructure);
    }

    /// <summary>
    /// A target warning's kind is a wire string a consumer keys off, so renaming the member is a breaking change.
    /// </summary>
    /// <remarks>
    /// Enums serialize by name here, and the renderer composes the warning's sentence by looking up
    /// <c>targetWarnings.&lt;kind&gt;</c> in its catalogue — so a rename that reads as a pure refactor leaves the
    /// UI rendering a raw i18n key instead of a sentence, with every gate green. The literals below are the same
    /// strings <c>app/src/i18n/locales/en/validation.json</c> keys on, written out rather than derived from the
    /// enum, since an expectation read off the thing under test pins nothing.
    /// </remarks>
    [Fact]
    public void TheTargetWarningKindsAreTheirPublishedValues()
    {
        Assert.Equal("UnknownProfile", TargetWarningKind.UnknownProfile.ToString());
        Assert.Equal("UnknownContentModule", TargetWarningKind.UnknownContentModule.ToString());
        Assert.Equal("ModuleNotHostedByProfile", TargetWarningKind.ModuleNotHostedByProfile.ToString());
        Assert.Equal("ProfileNotDefinedOverVersion", TargetWarningKind.ProfileNotDefinedOverVersion.ToString());

        // A member added without a catalogue entry renders as its own key. Pinning the count is what makes the
        // four above an exhaustive list rather than a sample of a set that has quietly grown — and it did its
        // job when the fourth landed, failing before the catalogue had a sentence for it.
        Assert.Equal(4, Enum.GetValues<TargetWarningKind>().Length);
    }

    #endregion
}
