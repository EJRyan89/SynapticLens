namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The waveform attributes the validator knows are real nomenclature terms, not strings that match nothing.
/// </summary>
/// <remarks>
/// This rule's failure mode is silence. It is keyed by MDC reference id, so a mistyped key simply never matches
/// an observation and the attribute goes unchecked with every gate green — the same shape as the datatype
/// descent that read one level too shallow. Nothing else would catch it: the conformance tests exercise the
/// attributes they name, and a typo in one of the other twelve is invisible to them.
/// <para>
/// A unit test rather than a conformance one. Whether our map's keys are spelled correctly is a property of this
/// engine; that the supplement states these value types is the conformance claim, and it lives in
/// <c>ValidationWcmConformanceTests</c>.
/// </para>
/// </remarks>
public class WaveformAttributeTermsTests
{
    #region Non-Public Data Members

    // The reference ids Hl7Validator keys its waveform attribute rule on, written out rather than read from the
    // validator: an expectation taken from the thing under test pins nothing.
    private static readonly string[] WaveformAttributes =
    [
        "MDC_ATTR_TIME_PD_SAMP",
        "MDC_ATTR_SAMPLE_RATE",
        "MDC_ATTR_SAMPLE_COUNT",
        "MDC_ATTR_SA_MSMT_RES",
        "MDC_ATTR_WAV_ENCODING",
        "MDC_ATTR_SPD_SWEEP_DEFAULT",
        "MDC_ATTR_DATA_RANGE",
        "MDC_ATTR_SCALE_RANGE",
        "MDC_ATTR_SCALE_RANGE_SIZE",
        "MDC_ATTR_PHYS_RANGE",
        "MDC_ATTR_GRID_VIS",
        "MDC_ATTR_VIS_COLOR",
        "MDC_ATTR_FILTER_LABEL_STRING",
    ];

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryWaveformAttributeIsAPublishedNomenclatureTerm()
    {
        List<string> bad = [];
        foreach (string refId in WaveformAttributes)
        {
            MdcTerm? term = MdcTerminology.All.FirstOrDefault(
                t => t.RefIds.Contains(refId, StringComparer.Ordinal));

            if (term is null)
            {
                bad.Add($"{refId}: the nomenclature defines no such reference id");
            }
            else if (term.Status != MdcTermStatus.Published)
            {
                bad.Add($"{refId}: {term.Status}");
            }
        }

        Assert.True(
            bad.Count == 0,
            "Every waveform attribute the validator keys on must be a published term, or the rule silently "
                + $"checks nothing: {string.Join("; ", bad)}");
    }

    #endregion
}
