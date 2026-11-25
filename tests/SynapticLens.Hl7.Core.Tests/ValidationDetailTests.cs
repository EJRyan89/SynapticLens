using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Core.Tests.Common;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The human-readable <see cref="ValidationResult.Detail"/> text. The *rules* themselves — which ids fire, at
/// which severity, on which trigger — are conformance guarantees and live in
/// <c>SynapticLens.Conformance.Tests.ValidationConformanceTests</c>; these pin the operator-facing wording so a
/// reworded (or blanked) message is caught.
/// </summary>
public class ValidationDetailTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private readonly Hl7Validator _validator = new();

    // ACM with the waveform module, the target every PCD observation and WCM rule is observable under: ACM's
    // Report Alert Status transaction has no published profile, so nothing stands the module's rules down.
    private static readonly Hl7Standard AcmWithWaveforms = new(
        Hl7Version.V26,
        [new AppliedProfile(IheProfileCatalogue.PcdAcm, ContentModules: [IheContentModuleCatalogue.Wcm])]);

    private const string ReportAlert = "ORU^R40^ORU_R40";
    private const string ReportAlertStatus = "ORA^R41^ORA_R41";
    private const string WaveformOrder = "OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC";
    #endregion

    #region Non-Public Properties/Methods

    // An ACM message of the given type whose MSH already satisfies the PCD common layer.
    private static string AcmMessage(string msgType, params string[] segments)
        => $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6|||AL|NE\rPID|1||X\r"
            + string.Join('\r', segments);

    #endregion

    #region Public Interface

    /// <summary>
    /// One message per PCD observation or WCM rule, the rule it trips, and the exact text that finding carries.
    /// </summary>
    public static TheoryData<string, string, string> PcdObservationFindings()
        => new()
        {
            {
                AcmMessage(ReportAlert, "OBR|1", "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.1.1.1|98||||||P"),
                ValidationRules.ObxAlertResultStatus,
                "OBX.11 is 'P', but a report alert observation is final by definition and requires 'F'."
            },
            {
                AcmMessage(ReportAlertStatus, WaveformOrder, "OBX|1|NA|131329^MDC_ECG_ELEC_POTL_I^MDC||1"),
                ValidationRules.WcmSubIdRequired,
                "OBX.4 is required for observations in a waveform group."
            },
            {
                AcmMessage(ReportAlertStatus, WaveformOrder, "OBX|1|NA||1.7.4.13|1"),
                ValidationRules.WcmObservationIdRequired,
                "OBX.3 is required for observations in a waveform group."
            },
            {
                AcmMessage(ReportAlertStatus, "OBR|1", "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.1|98"),
                ValidationRules.ObxSubIdFormat,
                "OBX.4 '1.1' is not a containment path of 4 to 6 nonnegative integers."
            },
            {
                AcmMessage(ReportAlertStatus, "OBR|1",
                    "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.1.1.1|98",
                    "OBX|2|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.1.1.1|97"),
                ValidationRules.ObxSubIdDuplicate,
                "OBX.4 '1.1.1.1' repeats within one order, so the observation cannot be placed in the containment tree."
            },
            {
                AcmMessage(ReportAlertStatus, "OBR|1", "OBX|1|CWE|12345^Monitor^LN|1.0.0.0|x"),
                ValidationRules.ObxDeviceCode,
                "OBX.3 identifies a device but is coded 'LN' rather than 'MDC'."
            },
            {
                AcmMessage(ReportAlertStatus, WaveformOrder,
                    "OBX|1|NA|131329^MDC_ECG_ELEC_POTL_I^MDC|1.7.4.13|500^212^125"),
                ValidationRules.WcmWaveformTimingUnresolved,
                "No start time and sampling period or rate, and no start and end time on the order, so a consumer "
                    + "cannot place this waveform's samples in time."
            },
            {
                AcmMessage(ReportAlertStatus, WaveformOrder + "|||20240101120000|20240101120005",
                    "OBX|1|ST|67981^MDC_ATTR_TIME_PD_SAMP^MDC|1.7.4.13.1|8"),
                ValidationRules.WcmAttributeValueType,
                "OBX.2 is 'ST', but the waveform attribute MDC_ATTR_TIME_PD_SAMP is carried as 'NM'."
            },
        };

    #endregion

    #region Test Methods

    [Fact]
    public void RequiredSegmentDetailNamesTypeAndSegment()
    {
        ParsedMessage msg = _parser.Parse(Fixtures.InvalidAdt.Trim('\r'));
        ValidationResult v = Assert.Single(_validator.Validate(msg),
            r => r.RuleName == ValidationRules.RequiredSegment && r.Segment == Hl7Segments.Pv1);
        Assert.Equal("Message type ADT^A01 requires a PV1 segment.", v.Detail);
    }

    [Fact]
    public void BadTimestampDetailQuotesTheOffendingValue()
    {
        ParsedMessage msg = _parser.Parse(Fixtures.InvalidAdt.Trim('\r'));
        ValidationResult v = Assert.Single(_validator.Validate(msg),
            r => r.RuleName == ValidationRules.TsDataType);
        Assert.Equal("MSH.7 'NOTADATE' is not a valid HL7 datetime.", v.Detail);
    }

    [Fact]
    public void EncodingCharsDetailShowsActualAndRecommended()
    {
        ParsedMessage msg = _parser.Parse(
            "MSH|^~\\#|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.5\rEVN|A28|20240101120000\rPID|1||X");
        ValidationResult v = Assert.Single(_validator.Validate(msg),
            r => r.RuleName == ValidationRules.EncodingChars);
        Assert.Equal("MSH.2 encoding characters '^~\\#' differ from the recommended '^~\\&'.", v.Detail);
    }

    [Fact]
    public void OverlongControlIdDetailShowsTheLength()
    {
        // Validated as v2.5.1, whose table caps MSH-10 at 20. Under the default v2.6 target the same id is legal
        // — the maximum there is 199 — so the version is stated rather than left to the default, and the detail
        // quotes the limit that actually applied.
        ParsedMessage msg = _parser.Parse(
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|123456789012345678901|P|2.5\rEVN|A28|20240101120000\rPID|1||X");
        Hl7Validator validator = new(new Hl7Standard(Hl7Version.V251, []));

        ValidationResult v = Assert.Single(validator.Validate(msg),
            r => r.RuleName == ValidationRules.FieldLength);
        Assert.Equal("MSH.10 length 21 exceeds 20.", v.Detail);
    }

    [Fact]
    public void UnknownSegmentDetailNamesTheIdAndTheEdition()
    {
        ValidationResult v = Assert.Single(
            _validator.Validate(_parser.Parse(
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.6\rEVN|A28|20240101120000\rPID|1||X\rQQQ|1")),
            r => r.RuleName == ValidationRules.SegmentUnknown);
        Assert.Equal(
            "QQQ is not a segment HL7 2.6 defines, and is outside the 'Z' range reserved for locally defined segments.",
            v.Detail);
    }
    /// <summary>
    /// The profile's usage findings name the element and, for a segment, the profile whose position rejected it.
    /// </summary>
    [Theory]
    [InlineData(
        "PID|1||X\rNTE|1||a note\rOBR|1\rOBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98",
        ValidationRules.ProfileSegmentNotSupported,
        "Segment NTE is not supported at this position by the ORU^R01^ORU_R01 profile.")]
    [InlineData(
        "PID|1||X\rOBR|1\rOBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98",
        ValidationRules.ProfileFieldNotSupported,
        "PID.1 is not supported by the profile and must not be valued.")]
    [InlineData(
        "PID|1||X\rOBR|1\rOBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC||98",
        ValidationRules.ProfileFieldRequired,
        "OBX.4 is required by the profile but is missing or empty.")]
    public void ProfileUsageFindingDetailsNameTheElement(string segments, string rule, string detail)
        => Assert.Contains(
            new Hl7Validator(new Hl7Standard(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]))
                .Validate(new Hl7Parser().Parse(
                    "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r" + segments, 0)),
            r => r.RuleName == rule && r.Detail == detail);

    /// <summary>
    /// The PCD observation and WCM findings each say which element broke which rule, and quote the value where
    /// there is one to quote.
    /// </summary>
    [Theory]
    [MemberData(nameof(PcdObservationFindings))]
    public void PcdObservationFindingDetailsNameTheElementAndTheValue(string message, string rule, string detail)
        => Assert.Contains(
            new Hl7Validator(AcmWithWaveforms).Validate(new Hl7Parser().Parse(message, 0)),
            r => r.RuleName == rule && r.Detail == detail);

    #endregion
}
