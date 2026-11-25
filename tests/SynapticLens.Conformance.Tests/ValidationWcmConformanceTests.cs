using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// The Waveform Content Module: the fields a waveform observation group requires, and where its own rules speak.
/// </summary>
/// <remarks>
/// Most of these run against <b>ACM's [PCD-05]</b> rather than DEC's [PCD-01], and deliberately. Both profiles
/// host the module, but their published profiles require OBX-3 and OBX-4 in an observation group themselves, so
/// under a covered message type the module is the *wider* claim and stands down — correct, and it makes the
/// module's own rules unobservable there. NIST publishes no profile for [PCD-05], so an <c>ORA^R41</c> is where
/// the module's effect can still be seen and therefore tested.
/// </remarks>
public class ValidationWcmConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    private const int ObservationIdentifier = 3;

    /// <summary>
    /// A waveform order stating neither a start nor an end time, so nothing about it can time an observation.
    /// </summary>
    private const string UntimedWaveformOrder = "OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC";

    /// <summary>
    /// The same order with a start time in OBR-7 alone — option 2's half, needing a sampling attribute to finish.
    /// </summary>
    private const string StartedWaveformOrder = "OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC|||20240101120000";

    /// <summary>
    /// The same order with both a start and an end time, which is option 3 and needs no attributes at all.
    /// </summary>
    private const string TimedWaveformOrder =
        "OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC|||20240101120000|20240101120005";

    /// <summary>
    /// A waveform data observation: value type NA carrying samples, under an identifier that is not one of the
    /// module's own attributes. Nothing on it times the samples.
    /// </summary>
    private const string WaveformData =
        "OBX|1|NA|131329^MDC_ECG_ELEC_POTL_I^MDC|1.7.4.13|500^212^125|262656^MDC_DIM_DIMLESS^MDC";

    /// <summary>
    /// The same observation with its own start time in OBX-14, which is option 1's half.
    /// </summary>
    private const string WaveformDataWithOwnStartTime = WaveformData + "||||||||20240101120000";

    /// <summary>
    /// A sampling period stated as a facet of the observation above — the P/R half of options 1 and 2.
    /// </summary>
    private const string SamplingPeriod = "OBX|2|NM|67981^MDC_ATTR_TIME_PD_SAMP^MDC|1.7.4.13.1|8";

    /// <summary>
    /// The same half stated as a rate instead of a period — the other attribute the P/R column stands for.
    /// </summary>
    /// <remarks>
    /// The two are alternatives rather than a pair, so a rule reading only the period would satisfy every test
    /// written with <see cref="SamplingPeriod"/> and say nothing at all about a device that states its rate. Every
    /// waveform in the supplement's own Appendix A is timed this way, which is the shape that makes it worth a
    /// row of its own.
    /// </remarks>
    private const string SamplingRate =
        "OBX|2|NM|68320^MDC_ATTR_SAMPLE_RATE^MDC|1.7.4.13.1|50|264608^MDC_DIM_PER_SEC^MDC";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A continuous-waveform group whose data observation is followed by one attribute at the facet level.
    /// </summary>
    /// <remarks>
    /// The order carries a start and an end time, which is the third of the supplement's timing options and the
    /// one needing no attributes. Without it every message built here would also report
    /// <c>WCM-WaveformTimingUnresolved</c> — true of the fixture but nothing to do with what these tests are
    /// about, and a fixture that trips an unrelated rule is how a suite starts teaching people to ignore findings.
    /// </remarks>
    private static string WaveformAttribute(string attribute, string valueType)
        => AlertMessage(ReportAlertStatusType,
            TimedWaveformOrder,
            "OBX|1|NA|131329^MDC_ECG_ELEC_POTL_I^MDC|1.7.4.13|500^212^125|262656^MDC_DIM_DIMLESS^MDC",
            $"OBX|2|{valueType}|{attribute}|1.7.4.13.1|1");

    #endregion

    #region Public Interface

    /// <summary>
    /// The waveform observations the supplement publishes as worked examples, carried as the publisher wrote
    /// them.
    /// </summary>
    /// <remarks>
    /// Only the OBX rows are the publisher's; the message around them is ours, since the examples are printed as
    /// fragments. Two things are changed and both are recorded here rather than silently: the elided sample run
    /// (printed as an ellipsis) is shortened to three values, and the surrounding alert is what makes the module
    /// observable at all.
    /// <para>
    /// They are worth carrying because they are the only WCM messages in existence that this repository did not
    /// write. Every profile import so far has had its transcription corrected by exactly this kind of artefact.
    /// </para>
    /// </remarks>
    public static TheoryData<string, string, int> PublishedWaveformExamples()
        => new()
        {
            {
                // §X.Y.4.5, case 2 — MDC units with a child scale factor conveying the resolution. Every code
                // here is present and correct, which is what makes the other example's divergences legible.
                "scale factor as a child attribute",
                "OBX|1|NA|131329^MDC_ECG_ELEC_POTL_I^MDC|1.7.4.13|500^212^125^348^360|262656^MDC_DIM_DIMLESS^MDC\r"
                    + "OBX|2|NM|67945^MDC_ATTR_SA_MSMT_RES^MDC|1.7.4.13.1|2.44|266419^MDC_DIM_MICRO_VOLT^MDC",
                0
            },
            {
                // Appendix A — an arterial pressure waveform's sampling, resolution, encoding and data range.
                // Four coding divergences, all the author's and all in OBX-3: three attributes are written with
                // no numeric code at all while still declaring MDC as their coding system, where the supplement's
                // own tables give 68320, 67945 and 68322; and the data range's code is written '0' rather than
                // 68323. The reference ids are right in every case, which is the other half of why this rule
                // reads them rather than the codes.
                "arterial pressure waveform attributes",
                "OBX|24|NM|^MDC_ATTR_SAMPLE_RATE^MDC|1.1.2.9.1|50|264608^MDC_DIM_PER_SEC^MDC\r"
                    + "OBX|25|NM|^MDC_ATTR_SA_MSMT_RES^MDC|1.1.2.9.2|16|266016^MDC_DIM_MMHG^MDC\r"
                    + "OBX|26|NM|^MDC_ATTR_WAV_ENCODING^MDC|1.1.2.9.3|0\r"
                    + "OBX|27|NR|0^MDC_ATTR_DATA_RANGE^MDC|1.1.2.9.4|-8192^+8191",
                4
            },
        };

    #endregion

    #region Test Methods

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmAppliesWithinItsHostProfiles)]
    public void TheModuleIsInForceOnlyWithinTheProfilesItIsPublishedFor()
    {
        // The supplement names its host transactions, so ticking the module beside a profile it does not apply
        // within must change nothing. Asserted as a *pair* with the ACM case below it: "no findings" alone would
        // also pass for a module that had stopped working altogether, which is the failure this must not hide.
        Hl7Standard commonWithWaveforms = new(Hl7Version.V26, [
            new AppliedProfile(IheProfileCatalogue.PcdCommon, ContentModules: [IheContentModuleCatalogue.Wcm]),
        ]);

        Assert.DoesNotContain(
            ValidateAs(commonWithWaveforms, AlertMessage(ReportAlertStatusType, WaveformGroupWithoutSubId)),
            r => r.RuleName.StartsWith("WCM-", StringComparison.Ordinal));

        // The same message and the same module, on a profile that *does* host it.
        Assert.Contains(
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType, WaveformGroupWithoutSubId)),
            r => r.RuleName == "WCM-SubIdRequired");
    }

    [Theory]
    // Both fields the module tightens, and both already required by the definition governing an
    // observation-group OBX in the published profile — OBX_PCD marks OBX-3 and OBX-4 R.
    [InlineData(4, "OBX|1|NA|150456^MDC_PULS_OXIM_SAT_O2^MDC||98")]
    [InlineData(3, "OBX|1|NA||1.0.0.1|98")]
    [Requirement(ConformanceRequirements.ValidationWcmSubIdRequired)]
    public void AFieldThePublishedProfileAlreadyRequiresIsReportedOnce(int field, string observation)
    {
        // One defect, one finding. The module tightens what the base standard leaves optional, but where the
        // published profile requires the field at this position itself it is the narrower claim and speaks alone
        // — the same report-once rule the framework-sourced MSH pins already follow.
        IReadOnlyList<ValidationResult> results = ValidateAs(
            DecWithWaveforms, ObservationReport("OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC", observation));

        ValidationResult v = Assert.Single(results, r => r.Segment == Hl7Segments.Obx && r.FieldIndex == field);
        Assert.Equal("Profile-FieldRequired", v.RuleName);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmSubIdRequired)]
    public void TheModuleStillSpeaksWhereTheStructureCannotBeResolved()
    {
        // Standing down must be keyed on what the profile actually claimed *here*, not on whether a profile
        // covers the message: a locally-defined Z-segment the published structure cannot place drops it to
        // name-keyed checking, which states nothing positional, so the module is the only rule left. Placed
        // before the order rather than after the observation, because a trailing one is set aside and the rest of
        // the message is still placed — which would be a different test.
        IReadOnlyList<ValidationResult> results =
            ValidateAs(DecWithWaveforms, ObservationReport("ZZZ|1", WaveformGroupWithoutSubId));

        Assert.Contains(results, r => r.RuleName == "Profile-LocalSegment");
        Assert.Contains(results, r => r.RuleName == "WCM-SubIdRequired" && r.FieldIndex == 4);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmSubIdRequired)]
    public void WaveformObservationsRequireASubIdOnlyWhenTheModuleIsEnabled()
    {
        // The whole point of content modules: the same message, the same profile, and the verdict turns on
        // whether the module is enabled. Without it OBX-4 is conditional (PCD Table B.8-1); with it, required.
        // Also the reuse claim, tested rather than asserted — these rules fire inside ACM with no change to the
        // module: "WCM is an option which can be used in conjunction with the PCD-01 and PCD-04 transactions".
        Assert.DoesNotContain(
            ValidateAs(AcmWithoutWaveforms, AlertMessage(ReportAlertStatusType, WaveformGroupWithoutSubId)),
            r => r.RuleName == "WCM-SubIdRequired");

        ValidationResult v = Assert.Single(
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType, WaveformGroupWithoutSubId)),
            r => r.RuleName == "WCM-SubIdRequired");
        Assert.Equal("OBX", v.Segment);
        Assert.Equal(4, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Theory]
    [InlineData("69121^MDC_OBS_WAVE_CTS^MDC")] // continuous
    [InlineData("69122^MDC_OBS_WAVE_NONCTS^MDC")] // snapshots and snippets
    [Requirement(ConformanceRequirements.ValidationWcmSubIdRequired)]
    public void BothWaveformServiceIdsOpenAWaveformGroup(string serviceId)
        => Assert.Single(
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType,
                $"OBR|1|||{serviceId}", "OBX|1|NA|150456^MDC_PULS_OXIM_SAT_O2^MDC||98")),
            r => r.RuleName == "WCM-SubIdRequired");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmSubIdRequired)]
    public void ObservationsOutsideAWaveformGroupAreUnaffectedByTheModule()
        // The module constrains waveform groups, not every observation — an ordinary order is untouched even
        // with WCM enabled, which is what keeps "reusable content module" from meaning "global rule".
        => Assert.DoesNotContain(
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType,
                "OBR|1|||CBC^Complete Blood Count", "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC||98")),
            r => r.RuleName.StartsWith("WCM-", StringComparison.Ordinal));

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmObservationIdRequired)]
    public void WaveformObservationsMustIdentifyWhatTheyObserve()
    {
        ValidationResult v = Assert.Single(
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType,
                "OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC", "OBX|1|NA||1.0.0.1|98")),
            r => r.RuleName == "WCM-ObservationIdRequired");
        Assert.Equal(3, v.FieldIndex);
    }

    [Theory]
    // One row per attribute the supplement states a value type for, rather than one per *type*: four rows
    // covering the four families left nine of the thirteen carrying whatever the map happened to say, and a
    // single mis-transcribed row is invisible behind its neighbours sharing a type. The expectations are read
    // from the supplement's own sections — §X.Y.4.2 sampling, .3 count, .5 resolution, .6 encoding, .7 data
    // range, and the display attributes' own table — never from the map under test.
    [InlineData("67981^MDC_ATTR_TIME_PD_SAMP^MDC", "NM", "NR")]
    [InlineData("68320^MDC_ATTR_SAMPLE_RATE^MDC", "NM", "NR")]
    [InlineData("68321^MDC_ATTR_SAMPLE_COUNT^MDC", "NM", "NR")]
    [InlineData("67945^MDC_ATTR_SA_MSMT_RES^MDC", "NM", "NA")]
    [InlineData("68322^MDC_ATTR_WAV_ENCODING^MDC", "NM", "ST")]
    [InlineData("67967^MDC_ATTR_SPD_SWEEP_DEFAULT^MDC", "NM", "NR")]
    [InlineData("68323^MDC_ATTR_DATA_RANGE^MDC", "NR", "NM")]
    [InlineData("68326^MDC_ATTR_SCALE_RANGE^MDC", "NR", "NM")]
    [InlineData("68327^MDC_ATTR_SCALE_RANGE_SIZE^MDC", "NR", "ST")]
    [InlineData("68328^MDC_ATTR_PHYS_RANGE^MDC", "NR", "NA")]
    [InlineData("68324^MDC_ATTR_GRID_VIS^MDC", "NA", "NM")]
    [InlineData("68325^MDC_ATTR_VIS_COLOR^MDC", "NA", "ST")]
    [InlineData("68162^MDC_ATTR_FILTER_LABEL_STRING^MDC", "ST", "NA")]
    [Requirement(ConformanceRequirements.ValidationWcmAttributeValueType)]
    public void AWaveformAttributeIsCarriedAsTheTypeTheSupplementStates(
        string attribute, string stated, string wrong)
    {
        // Both branches. "The wrong type reports" alone would also pass for a rule that reported every
        // attribute, which is the failure that would make the module unusable rather than merely incomplete.
        Assert.DoesNotContain(
            ValidateAs(AcmWithWaveforms, WaveformAttribute(attribute, stated)),
            r => r.RuleName == "WCM-AttributeValueType");

        ValidationResult v = Assert.Single(
            ValidateAs(AcmWithWaveforms, WaveformAttribute(attribute, wrong)),
            r => r.RuleName == "WCM-AttributeValueType");

        Assert.Equal(Severity.Error, v.Severity);
        Assert.Equal("OBX", v.Segment);
        Assert.Equal(2, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmAttributeValueType)]
    public void TheAttributeIsRecognisedByItsReferenceIdRatherThanItsCode()
        // The supplement writes one attribute as "67945^MDC_ATTR_SA_MSMT_RES^MDC" and another as
        // "^MDC_ATTR_SAMPLE_RATE^MDC", so a rule reading the numeric code would cover half the set and say
        // nothing about the rest. An attribute with no code at all still has to be judged.
        => Assert.Single(
            ValidateAs(AcmWithWaveforms, WaveformAttribute("^MDC_ATTR_SAMPLE_RATE^MDC", "NR")),
            r => r.RuleName == "WCM-AttributeValueType");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmAttributeValueType)]
    public void TheAttributeRuleIsSilentWithoutTheModule()
        => Assert.DoesNotContain(
            ValidateAs(AcmWithoutWaveforms, WaveformAttribute("67981^MDC_ATTR_TIME_PD_SAMP^MDC", "NR")),
            r => r.RuleName == "WCM-AttributeValueType");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmAttributeValueType)]
    public void AnObservationNamingNoKnownAttributeIsLeftAlone()
        // The rule judges the attributes the supplement defines and nothing else. An ordinary measurement inside
        // a waveform group carries whatever value type its own observation calls for.
        => Assert.DoesNotContain(
            ValidateAs(AcmWithWaveforms, WaveformAttribute("150456^MDC_PULS_OXIM_SAT_O2^MDC", "ST")),
            r => r.RuleName == "WCM-AttributeValueType");

    [Theory]
    // One per option, so no single row of the supplement's table can be wrong without a failure here. The
    // combinations are not interchangeable: option 3 needs no attribute, and options 1 and 2 differ only in
    // which segment carries the start time. The facet is named rather than switched on, because the P/R column
    // stands for *either* attribute and a rule reading one of them satisfies every row that names the other.
    [InlineData("option 1 — start time on the observation, period as a facet",
        StartedWaveformOrder, true, SamplingPeriod)]
    [InlineData("option 2 — start time on the order, period as a facet",
        StartedWaveformOrder, false, SamplingPeriod)]
    [InlineData("option 2 — start time on the order, rate as a facet",
        StartedWaveformOrder, false, SamplingRate)]
    [InlineData("option 3 — start and end time on the order, rate implied", TimedWaveformOrder, false, null)]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void AnyOneOfTheSupplementsTimingOptionsPlacesTheSamplesInTime(
        string option, string order, bool ownStartTime, string? samplingAttribute)
    {
        string[] observations = samplingAttribute is null
            ? [ownStartTime ? WaveformDataWithOwnStartTime : WaveformData]
            : [ownStartTime ? WaveformDataWithOwnStartTime : WaveformData, samplingAttribute];

        IReadOnlyList<ValidationResult> results =
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType, [order, .. observations]));

        Assert.True(
            !results.Any(r => r.RuleName == "WCM-WaveformTimingUnresolved"),
            $"{option} should place the samples in time, so nothing should be reported about the timing.");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void AWaveformNoOptionCanTimeIsReported()
    {
        // No start time anywhere and no sampling attribute: a consumer has nothing to work from.
        ValidationResult v = Assert.Single(
            ValidateAs(AcmWithWaveforms,
                AlertMessage(ReportAlertStatusType, UntimedWaveformOrder, WaveformData)),
            r => r.RuleName == "WCM-WaveformTimingUnresolved");

        // A Warning, not an Error: the supplement's obligations are on the reporting and consuming actors, and it
        // never states one on the message.
        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Equal("OBX", v.Segment);
        Assert.Equal(1, v.SegmentOccurrence);
    }

    [Theory]
    // Each option with exactly one half missing, so a rule accepting *either* half alone would fail here. This is
    // what stops the check degenerating into "something about timing is present". Both sampling attributes are
    // named, because a facet standing in for the start time it does not supply would be the same defect twice.
    [InlineData("a start time on the observation but no period", UntimedWaveformOrder, true, null)]
    [InlineData("a period but no start time anywhere", UntimedWaveformOrder, false, SamplingPeriod)]
    [InlineData("a rate but no start time anywhere", UntimedWaveformOrder, false, SamplingRate)]
    // Option 3's half: a start time on the order and no end time. Option 3 needs *both*, and settles the order
    // only when it has both, so a start alone must leave the waveform to options 1 and 2 — here, with no period.
    [InlineData("a start time on the order but no end time and no period", StartedWaveformOrder, false, null)]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void HalfOfAnOptionDoesNotSatisfyIt(
        string missing, string order, bool ownStartTime, string? samplingAttribute)
    {
        string[] observations = samplingAttribute is null
            ? [ownStartTime ? WaveformDataWithOwnStartTime : WaveformData]
            : [ownStartTime ? WaveformDataWithOwnStartTime : WaveformData, samplingAttribute];

        int reported = ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType, [order, .. observations]))
            .Count(r => r.RuleName == "WCM-WaveformTimingUnresolved");

        Assert.True(reported == 1, $"A waveform with {missing} should still be reported, but {reported} were.");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void ASamplingAttributeAfterTheObservationStillTimesIt()
        // The supplement lets one sampling attribute stand for every waveform segment under an order, so it may
        // appear after the observation it qualifies. That is the whole reason the order's scope has to be gathered
        // before it is judged — a check made as the walk passed each row would report this conformant message.
        => Assert.DoesNotContain(
            ValidateAs(AcmWithWaveforms,
                AlertMessage(ReportAlertStatusType, StartedWaveformOrder, WaveformData, SamplingPeriod)),
            r => r.RuleName == "WCM-WaveformTimingUnresolved");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void TheLastOrderInAMessageIsJudgedToo()
    {
        // The scope is settled at each order boundary, and the final order has no boundary after it but the end of
        // the message. Forgetting that flush loses the last group's findings silently — and the last group is the
        // common case, since most messages carry one.
        IReadOnlyList<ValidationResult> results = ValidateAs(AcmWithWaveforms,
            AlertMessage(ReportAlertStatusType,
                TimedWaveformOrder, WaveformData,
                UntimedWaveformOrder, WaveformData));

        ValidationResult v = Assert.Single(results, r => r.RuleName == "WCM-WaveformTimingUnresolved");

        // The second order's observation, not the first: the timed order must not inherit the untimed one's
        // verdict, nor the reverse.
        Assert.Equal(2, v.SegmentOccurrence);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void AnEarlierOrderIsJudgedWhenTheNextOneBegins()
    {
        // The mirror of the test above: every order but the last is settled at the boundary the next OBR makes.
        // Skipping that boundary would not lose the order to silence — its waveforms would carry into the next
        // order's scope and be judged by *that* order's timing, which here would wrongly clear them.
        IReadOnlyList<ValidationResult> results = ValidateAs(AcmWithWaveforms,
            AlertMessage(ReportAlertStatusType,
                UntimedWaveformOrder, WaveformData,
                TimedWaveformOrder, WaveformData));

        ValidationResult v = Assert.Single(results, r => r.RuleName == "WCM-WaveformTimingUnresolved");
        Assert.Equal(1, v.SegmentOccurrence);
    }

    [Theory]
    // Each ends exactly one field before something a rule reads, which is where an off-by-one in a bounds check
    // reaches past the end: OBX-3 (the observation identifier), OBX-4 (the sub-id) and OBX-11 (the result status).
    [InlineData("OBX|1|NA")]
    [InlineData("OBX|1|NA|131329^MDC_ECG_ELEC_POTL_I^MDC")]
    [InlineData("OBX|1|NA|131329^MDC_ECG_ELEC_POTL_I^MDC|1.7.4.13|500|a|b|c|d|e")]
    [Requirement(ConformanceRequirements.ValidationWcmSubIdRequired)]
    public void AnObservationEndingBeforeTheFieldsTheRulesReadIsJudgedNotCrashedOn(string observation)
    {
        // Under a Report Alert with the module in force, inside a waveform group, the report alert, containment
        // and waveform rules all read fields this observation stops short of. Each read is bounds-checked, so the
        // message is judged — and an absent field reads as absent, not as a malformed value.
        IReadOnlyList<ValidationResult> results = ValidateAs(AcmWithWaveforms,
            AlertMessage("ORU^R40^ORU_R40", "OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC", observation));

        Assert.DoesNotContain(results, r => r.RuleName == "OBX-AlertResultStatus");
        Assert.DoesNotContain(results, r => r.RuleName == "OBX-SubIdFormat");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void TheTimingRuleIsSilentWithoutTheModule()
        => Assert.DoesNotContain(
            ValidateAs(AcmWithoutWaveforms,
                AlertMessage(ReportAlertStatusType, UntimedWaveformOrder, WaveformData)),
            r => r.RuleName == "WCM-WaveformTimingUnresolved");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationWcmWaveformTiming)]
    public void AnObservationThatIsNotWaveformDataIsNotTimed()
        // An attribute row is itself NA in two cases — a grid and a colour — and neither is a waveform. Nor is an
        // ordinary numeric measurement. Only samples need timing.
        => Assert.DoesNotContain(
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType,
                UntimedWaveformOrder,
                "OBX|1|NA|68324^MDC_ATTR_GRID_VIS^MDC|1.7.4.13.1|100^200",
                "OBX|2|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.7.4.14|98")),
            r => r.RuleName == "WCM-WaveformTimingUnresolved");

    [Theory]
    [MemberData(nameof(PublishedWaveformExamples))]
    [Requirement(ConformanceRequirements.ValidationWcmAcceptsThePublishedExamples)]
    public void ThePublishedExamplesDivergeOnlyOnCodesTheirAuthorMiswrote(
        string example, string observations, int expectedCodingDivergences)
    {
        IReadOnlyList<ValidationResult> results =
            ValidateAs(AcmWithWaveforms, AlertMessage(ReportAlertStatusType, TimedWaveformOrder, observations));

        string[] moduleFindings =
        [
            .. results.Where(r => r.RuleName.StartsWith("WCM-", StringComparison.Ordinal))
                .Select(r => $"{r.RuleName}: {r.Detail}"),
        ];

        Assert.True(
            moduleFindings.Length == 0,
            $"The '{example}' example is the publisher's own, so the module must not report it: "
                + string.Join("; ", moduleFindings));

        // Everything else it reports is a coding error the author made, and the *exact count* is pinned rather
        // than a family of details tolerated — so an upstream correction, or a new rule reaching these rows,
        // fails here instead of passing quietly.
        ValidationResult[] divergences =
        [
            .. results.Where(r => r.RuleName.StartsWith("MDC-", StringComparison.Ordinal)),
        ];

        Assert.Equal(expectedCodingDivergences, divergences.Length);

        // Every one of them is the same shape — an unresolvable code in the observation identifier — so anything
        // else appearing here is a different defect wearing the same rule family and must not pass as one.
        string[] offShape =
        [
            .. divergences
                .Where(r => r.RuleName != "MDC-UnknownCode"
                    || !string.Equals(r.Segment, Hl7Segments.Obx, StringComparison.Ordinal)
                    || r.FieldIndex != ObservationIdentifier)
                .Select(r => $"{r.RuleName} at {r.Segment}.{r.FieldIndex}"),
        ];

        Assert.True(
            offShape.Length == 0,
            $"The '{example}' example's divergences should all be unresolvable observation identifiers: "
                + string.Join("; ", offShape));
    }

    #endregion
}
