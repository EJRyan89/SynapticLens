using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// MDC / Rosetta terminology: that a code is a real and current term, that its reference id and units match
/// the nomenclature, and that an enumerated value is one the metric admits.
/// </summary>
public class ValidationMdcConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// An SpO2 observation carrying <paramref name="site"/> in OBX-20, the field the PCD profiles name
    /// "Observation Site". The empty fields between OBX-6 and it are written out rather than counted, because an
    /// off-by-one here reads as the rule being silent rather than as a broken fixture.
    /// </summary>
    private static string ObxWithSite(string site)
        => "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98|262688^MDC_DIM_PERCENT^MDC"
        + "|||||||||||||" // OBX-7 .. OBX-19
        + $"|{site}";

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcBodySiteIsListed)]
    public void AnObservationSiteIsCheckedAgainstTheSitesTheMetricIsMeasuredAt()
    {
        // 460041 / MDC_HEAD_AURIC_L is one of the 29 sites the nomenclature pairs with pulse oximetry SpO2.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1", ObxWithSite("460041^MDC_HEAD_AURIC_L^MDC"))),
            r => r.RuleName == "MDC-BodySiteNotListedForMetric");

        // 460800 / MDC_GAS_MSMT_SITE_NOS is a real, published site term — for gas measurement, not oximetry.
        // A real term in the wrong place is the case worth catching; an unknown code is a different rule's job.
        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1", ObxWithSite("460800^MDC_GAS_MSMT_SITE_NOS^MDC"))),
            r => r.RuleName == "MDC-BodySiteNotListedForMetric");

        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Equal(20, v.FieldIndex);
        Assert.Equal("OBX", v.Segment);
        Assert.Contains("460800", v.Detail, StringComparison.Ordinal);
        Assert.Contains("MDC_HEAD_AURIC_L", v.Detail, StringComparison.Ordinal); // the listed sites are named
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcBodySiteIsListed)]
    public void EachRepetitionOfAnObservationSiteIsJudgedSeparately()
        // The same reasoning OBX-5 needed: a site the metric does not admit must not hide behind one it does.
        => Assert.Contains(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", ObxWithSite("460041^MDC_HEAD_AURIC_L^MDC~460800^MDC_GAS_MSMT_SITE_NOS^MDC"))),
            r => r.RuleName == "MDC-BodySiteNotListedForMetric"
                && r.Detail.Contains("460800", StringComparison.Ordinal));

    [Theory]
    // A metric the nomenclature lists no sites for: silence, not "any site is acceptable".
    [InlineData("68492^MDC_ATTR_ALERT_INDICATION^MDC", "460800^MDC_GAS_MSMT_SITE_NOS^MDC")]
    // OBX-20 coded from another system — nothing to compare against the nomenclature's set.
    [InlineData("150456^MDC_PULS_OXIM_SAT_O2^MDC", "RA^Right arm^HL70163")]
    // OBX-20 absent entirely, which is the common case: the field is required only if known.
    [InlineData("150456^MDC_PULS_OXIM_SAT_O2^MDC", "")]
    [Requirement(ConformanceRequirements.ValidationMdcBodySiteIsListed)]
    public void TheBodySiteIsNotCheckedWhereTheNomenclatureHasNothingToSay(string metric, string site)
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", $"OBX|1|NM|{metric}|1.0.0.1|98|||||||||||||||{site}")),
            r => r.RuleName == "MDC-BodySiteNotListedForMetric");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcCodeIsKnown)]
    public void AWaveformGroupsOwnServiceIdIsCheckedAgainstTheNomenclature()
        // The module's trigger is itself an MDC-coded field, so the terminology rules stack on top of it: a
        // mis-paired waveform service id is caught even though it is what opens the group.
        => Assert.Single(
            ValidateAs(DecWithWaveforms, ObservationReport(
                "OBR|1|||69121^MDC_OBS_WAVE_NONCTS^MDC", "OBX|1|NA|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98")),
            r => r.RuleName == "MDC-CodeNameMismatch");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcCodeIsKnown)]
    public void ADeviceNomenclatureCodeMustExistInTheNomenclature()
    {
        // 150456 / MDC_PULS_OXIM_SAT_O2 is a real, published term.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98")),
            r => r.RuleName.StartsWith("MDC-", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|9999999^MDC_NOT_A_REAL_TERM^MDC|1.0.0.1|98")),
            r => r.RuleName == "MDC-UnknownCode");
        Assert.Equal(Severity.Error, v.Severity);
        Assert.Equal("OBX.3 code 9999999 is not defined in the MDC nomenclature.", v.Detail);

        // A code that is not a number cannot name a term at all, and the finding says which way it failed.
        ValidationResult nonNumeric = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|SPO2^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98")),
            r => r.RuleName == "MDC-UnknownCode");
        Assert.Equal("OBX.3 'SPO2' is not a numeric MDC code.", nonNumeric.Detail);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcCodeMatchesReferenceId)]
    public void ADeviceNomenclatureCodeAndReferenceIdMustNameTheSameTerm()
    {
        // Both halves are real terms, but of *different* codes: 150456 is MDC_PULS_OXIM_SAT_O2 and
        // MDC_PRESS_BLD_ART_ABP is 150036. Each is individually plausible, which is exactly why the pairing needs
        // checking — this precise value was wrong in this suite's own fixtures until the nomenclature was loaded.
        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|150456^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|120")),
            r => r.RuleName == "MDC-CodeNameMismatch");
        Assert.Equal(Severity.Error, v.Severity);

        foreach (string correct in new[] { "150456^MDC_PULS_OXIM_SAT_O2", "150036^MDC_PRESS_BLD_ART_ABP" })
        {
            Assert.DoesNotContain(
                ValidateAs(PcdCommon, ObservationReport("OBR|1", $"OBX|1|NM|{correct}^MDC|1.0.0.1|120")),
                r => r.RuleName == "MDC-CodeNameMismatch");
        }
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUnitsSuitTheMetric)]
    public void AnObservationShouldUseAUnitTheNomenclatureListsForItsMetric()
    {
        // MDC_VOL_AWAY_TIDAL is a volume: the nomenclature lists millilitres (263762) and litres (263744) for it.
        // Kilograms (263875) is a real term, and a real unit — just not one for this metric.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263762^MDC_DIM_MILLI_L^MDC")),
            r => r.RuleName == "MDC-UnitNotListedForMetric");

        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263875^MDC_DIM_KILO_G^MDC")),
            r => r.RuleName == "MDC-UnitNotListedForMetric");

        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Equal(6, v.FieldIndex);
        Assert.Contains("MDC_DIM_MILLI_L", v.Detail, StringComparison.Ordinal);

        // The whole listing, so its order and separators are pinned: ascending by code, each named, which is what
        // lets a reader find the unit they meant.
        Assert.Equal(
            "OBX.6 unit 263875 is not among those the nomenclature lists for metric 151868 'MDC_VOL_AWAY_TIDAL': "
            + "263744 ('MDC_DIM_L' or 'MDC_DIM_X_L'), 263762 ('MDC_DIM_MILLI_L').",
            v.Detail);
    }

    /// <summary>
    /// The unit rule judges nothing unless <em>both</em> the metric and the unit are nomenclature-coded.
    /// </summary>
    /// <remarks>
    /// Nothing requires OBX-6 to be stated in MDC — the framework's preference cascade permits other schemes —
    /// so a unit coded in UCUM alone is not this rule's to judge, and reporting it would present a reference
    /// pairing as a constraint on a field that never claimed the vocabulary. The metric here is real and the
    /// unit is genuinely wrong for it, so the silence is the coding system's doing rather than the fixture's:
    /// the same pairing in MDC is reported by the test above.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUnitsSuitTheMetric)]
    public void AUnitCodedInAnotherSystemIsNotJudgedAgainstTheMetric()
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263875^MDC_DIM_KILO_G^UCUM")),
            r => r.RuleName == "MDC-UnitNotListedForMetric");

    /// <summary>
    /// A unit whose identifier is not a number is left to the code rules, not reported as unit zero.
    /// </summary>
    /// <remarks>
    /// The pairing needs two resolvable codes, and a field claiming MDC with an unparseable identifier has
    /// already earned a finding from the code rules — so this one has nothing to add. **The failure it guards
    /// against is specific and silent**: were the two parses required together rather than separately, an
    /// unparseable unit would fall through carrying the `int` default and be reported as "unit 0 is not among
    /// those the nomenclature lists", which names a code no message contains.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUnitsSuitTheMetric)]
    public void AUnitWhoseIdentifierIsNotANumberIsNotReportedAsUnitZero()
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|NOTACODE^MDC_DIM_KILO_G^MDC")),
            r => r.RuleName == "MDC-UnitNotListedForMetric");

    /// <summary>
    /// A message that states its units twice must agree with itself.
    /// </summary>
    /// <remarks>
    /// The good half is the publisher's own spelling — <c>263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM</c> is how the
    /// IHE PCD reference messages in this suite's own fixtures write it — so the silence being asserted is
    /// silence on a real conformant message rather than on one written to pass.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUcumUnitAgrees)]
    public void UnitsStatedInBothNomenclaturesShouldAgree()
    {
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM")),
            r => r.RuleName == "MDC-UcumUnitMismatch");

        // Millilitres in MDC, litres in UCUM. Both halves name real units; the message is simply not saying one
        // thing, and nothing else in the validator reads the second half at all.
        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263762^MDC_DIM_MILLI_L^MDC^L^L^UCUM")),
            r => r.RuleName == "MDC-UcumUnitMismatch");

        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Equal(6, v.FieldIndex);
        Assert.Equal("OBX", v.Segment);
        Assert.Contains("'L'", v.Detail, StringComparison.Ordinal);   // what the message said
        Assert.Contains("mL", v.Detail, StringComparison.Ordinal);    // what the nomenclature says
    }

    /// <summary>
    /// Where a unit has several published spellings, the finding lists them all, ordered and separated.
    /// </summary>
    /// <remarks>
    /// The test above states a unit the nomenclature spells exactly one way, so it says nothing about how a set
    /// is rendered — and a beat per minute is the case that matters, spelled four ways that are not
    /// interchangeable to the engine. A reader who has been told their spelling is wrong needs every accepted
    /// one, in a stable order: **ordinal, so a re-import cannot reorder the sentence**, which is why the whole
    /// string is pinned rather than a substring of it. `{beats}/min` sorts before `{beat}/min` because `s`
    /// precedes `}` — an order no alphabetical reading would produce, and the reason this is written out.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUcumUnitAgrees)]
    public void AUnitWithSeveralSpellingsListsThemAllInOrdinalOrder()
    {
        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|149530^MDC_PULS_OXIM_PULS_RATE^MDC|1.0.0.1|72|264864^MDC_DIM_BEAT_PER_MIN^MDC^bpm^bpm^UCUM")),
            r => r.RuleName == "MDC-UcumUnitMismatch");

        Assert.Equal(
            "OBX.6 states unit 264864 'MDC_DIM_BEAT_PER_MIN' as 'bpm' in UCUM, which is not how the "
            + "nomenclature spells it: /min, 1/min, {beats}/min, {beat}/min.",
            v.Detail);
    }

    /// <summary>
    /// The three silences the agreement check owes, each for its own reason.
    /// </summary>
    /// <remarks>
    /// A rule about a component most messages never populate is silent rather than failing, so "no findings"
    /// proves nothing on its own — the firing case above is what shows the traversal reaches OBX-6.4. These pin
    /// that it stops where it should: reporting any of them would make the common, conformant message noisier
    /// rather than safer.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUcumUnitAgrees)]
    public void TheUcumAgreementCheckIsSilentWhereTheMessageHasNotStatedOne()
    {
        // No alternate coding at all — the ordinary shape, and the one every other MDC test here uses.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263762^MDC_DIM_MILLI_L^MDC")),
            r => r.RuleName == "MDC-UcumUnitMismatch");

        // An alternate coding in some other system. Nothing requires UCUM, so a spelling from elsewhere is not
        // this rule's to judge — and judging it would report every local units table as wrong.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263762^MDC_DIM_MILLI_L^MDC^ML^ML^L")),
            r => r.RuleName == "MDC-UcumUnitMismatch");

        // A unit the nomenclature publishes no UCUM spelling for. 262880 / MDC_DIM_ANG_DEG is a real, published
        // unit term that RTMMS gives no UCUM equivalent; only 443 units carry one, so most cannot be judged and
        // must go unreported rather than be reported against an empty list. The spelling here is deliberately
        // absurd — if this ever starts firing, it is because the term gained a spelling, not because the message
        // became wrong.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|262880^MDC_DIM_ANG_DEG^MDC^furlong^furlong^UCUM")),
            r => r.RuleName == "MDC-UcumUnitMismatch");

        // **A UCUM coding system named with no spelling beside it states nothing**, so there is nothing to
        // disagree with — component 6 says UCUM while component 4 is empty. Judged anyway, the empty string is
        // not among the unit's published spellings and a conformant message is reported for a value it never
        // sent. The case is here because it was ungraded until the method became mutable at all.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|263762^MDC_DIM_MILLI_L^MDC^^mL^UCUM")),
            r => r.RuleName == "MDC-UcumUnitMismatch");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcValueIsEnumerated)]
    public void AnObservationShouldCarryAValueTheNomenclatureEnumeratesForItsMetric()
    {
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                $"OBX|1|CWE|{AlertIndication}|1.0.0.1|{Visual}")),
            r => r.RuleName == "MDC-ValueNotListedForMetric");

        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                $"OBX|1|CWE|{AlertIndication}|1.0.0.1|{BeatsPerMinute}")),
            r => r.RuleName == "MDC-ValueNotListedForMetric");

        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Equal(5, v.FieldIndex);
        Assert.Contains("MDC_ENUMGV_ATTR_ALERT_INDICATION__VISUAL", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcValueIsEnumerated)]
    public void EachRepetitionOfAnObservationValueIsJudgedSeparately()
    {
        // OBX-5 repeats, so a multi-valued enumerated observation must be checked per repetition rather than
        // whole — otherwise a bad value hides behind a good one. Only the second repetition is wrong here.
        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                $"OBX|1|CWE|{AlertIndication}|1.0.0.1|{Visual}~{BeatsPerMinute}")),
            r => r.RuleName == "MDC-ValueNotListedForMetric");

        Assert.Contains("264864", v.Detail, StringComparison.Ordinal);
    }

    [Theory]
    // A metric the nomenclature does not enumerate: silence, not "any value is acceptable".
    [InlineData("149530^MDC_PULS_OXIM_PULS_RATE^MDC", "264864^MDC_DIM_BEAT_PER_MIN^MDC")]
    // OBX-3 coded from another system — the framework's LOINC/SNOMED cascade must stay untouched.
    [InlineData("8867-4^Heart rate^LN", "477444^MDC_ENUMGV_ATTR_ALERT_INDICATION__VISUAL^MDC")]
    // OBX-5 coded from another system: nothing to compare against the nomenclature's set.
    [InlineData("68492^MDC_ATTR_ALERT_INDICATION^MDC", "8867-4^Heart rate^LN")]
    [Requirement(ConformanceRequirements.ValidationMdcValueIsEnumerated)]
    public void TheEnumerationIsNotCheckedWhereTheNomenclatureHasNothingToSay(string metric, string value)
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1", $"OBX|1|CWE|{metric}|1.0.0.1|{value}")),
            r => r.RuleName == "MDC-ValueNotListedForMetric");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcValueIsEnumerated)]
    public void ThePublishersOwnReferenceAlertCarriesNoEnumerationComplaint()
        // Its coded observations name terms the nomenclature does not enumerate, so a rule that complained about
        // the publisher's own message would be over-reaching — the failure mode this rule is shaped to avoid.
        => Assert.DoesNotContain(
            ValidateAs(Acm, NistReferenceAlert),
            r => r.RuleName == "MDC-ValueNotListedForMetric");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUnitsSuitTheMetric)]
    public void AMetricWhoseUnitsTheNomenclatureDoesNotStateIsNotChecked()
        // Silence where the nomenclature states nothing, rather than "no unit is acceptable". MDC_ECG_LEAD_II
        // names a lead, not a measured quantity, so RTMMS lists no units for it — as it does for 20,807 other
        // published terms. Kilograms is a real unit and plainly wrong here, and still must not be reported,
        // because the rule has no listed set to judge it against.
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1",
                "OBX|1|NM|131074^MDC_ECG_LEAD_II^MDC|1.0.0.1|98|263875^MDC_DIM_KILO_G^MDC")),
            r => r.RuleName == "MDC-UnitNotListedForMetric");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcUnitsSuitTheMetric)]
    public void UnitsAreNotCheckedWhenEitherHalfIsCodedFromAnotherSystem()
    {
        // The framework's coding cascade lets an observation use LOINC, so a LOINC metric with nomenclature units
        // — or the reverse — is not a pairing this nomenclature has any claim over.
        foreach (string obx in new[]
        {
            "OBX|1|NM|8867-4^Heart rate^LN|1.0.0.1|72|263875^MDC_DIM_KILO_G^MDC",
            "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.0.1|350|kg^kilograms^UCUM",
        })
        {
            Assert.DoesNotContain(
                ValidateAs(PcdCommon, ObservationReport("OBR|1", obx)),
                r => r.RuleName == "MDC-UnitNotListedForMetric");
        }
    }

    [Theory]
    // One code, several published names. The nomenclature deliberately carries synonyms and renamings for 6,703
    // of its 48,289 codes, so a rule that admits only one name rejects conformant messages. Both spellings below
    // are RTMMS's own for that code; neither is a defect.
    [InlineData("68239^MDC_TIME_RES_BO")]
    [InlineData("68239^MDC_ATTR_TIME_RES_BO")]
    [InlineData("67934^MDC_ATTR_PT_NAME_MAIDEN")]
    [InlineData("67934^MDC_ATTR_PT_NAME_BIRTH")]
    [Requirement(ConformanceRequirements.ValidationMdcCodeMatchesReferenceId)]
    public void AnyReferenceIdTheNomenclaturePublishesForACodeIsAccepted(string coded)
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport("OBR|1", $"OBX|1|NM|{coded}^MDC|1.0.0.1|120")),
            r => r.RuleName == "MDC-CodeNameMismatch");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcCodeMatchesReferenceId)]
    public void AMismatchNamesEveryReferenceIdTheCodeCouldHaveCarried()
    {
        // A code with two published names: the finding offers both, since either would have been correct.
        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1", "OBX|1|NM|68239^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|120")),
            r => r.RuleName == "MDC-CodeNameMismatch");

        Assert.Equal(
            "OBX.3 code 68239 is 'MDC_ATTR_TIME_RES_BO' or 'MDC_TIME_RES_BO', but the reference id says "
            + "'MDC_PULS_OXIM_SAT_O2'.",
            v.Detail);
    }

    /// <summary>
    /// A term's lifecycle status is advisory; whether the code exists at all is not.
    /// </summary>
    /// <remarks>
    /// The Error belongs to <c>MDC-UnknownCode</c> — a code the nomenclature does not define. Every state a
    /// *defined* term can be in warns instead, on the reasoning that already made deprecation a Warning: devices
    /// in the field keep emitting these, and IHE's own PCD-10 reference message emits four rejected codes, which
    /// is as direct as that evidence gets. Provisional is silent because it is a term on its way in, not out.
    /// </remarks>
    [Theory]
    // Real terms in each lifecycle state, taken from the nomenclature.
    [InlineData("150456^MDC_PULS_OXIM_SAT_O2", null)] // Published
    [InlineData("67073^MDC_PMSTORE_PERI_SIMP", Severity.Warning)] // Deprecated
    [InlineData("147527^MDC_ECG_ARTIFACT_ANNOT", Severity.Warning)] // Withdrawn
    [InlineData("158005^MDC_DEV_PUMP_CURRENT_DELIVERY_STATUS", Severity.Warning)] // Rejected
    [Requirement(ConformanceRequirements.ValidationMdcTermIsCurrent)]
    public void ATermThatIsNoLongerCurrentIsWarnedRatherThanRejected(string coded, Severity? expected)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            PcdCommon, ObservationReport("OBR|1", $"OBX|1|NM|{coded}^MDC|1.0.0.1|1"));

        ValidationResult? status = results.FirstOrDefault(r => r.RuleName == "MDC-TermStatus");
        Assert.Equal(expected, status?.Severity);
    }

    /// <summary>
    /// The finding quotes the nomenclature's own status word rather than paraphrasing it.
    /// </summary>
    /// <remarks>
    /// One paraphrase — "withdrawn from the nomenclature" for every non-current term — is wrong for a term that
    /// was <em>rejected</em>, never accepted rather than removed, and wrong again for the 86 marked
    /// <c>Withdrawn (Pending Ballot)</c>, where the withdrawal is proposed and this build can source nothing
    /// about what that means. Quoting RTMMS removes the judgement instead of improving it.
    /// </remarks>
    [Theory]
    [InlineData("158005^MDC_DEV_PUMP_CURRENT_DELIVERY_STATUS", "Rejected")]
    [InlineData("67073^MDC_PMSTORE_PERI_SIMP", "Deprecated")]
    [Requirement(ConformanceRequirements.ValidationMdcTermIsCurrent)]
    public void TheFindingNamesTheStatusTheNomenclaturePublishes(string coded, string status)
    {
        ValidationResult finding = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport("OBR|1", $"OBX|1|NM|{coded}^MDC|1.0.0.1|1")),
            r => r.RuleName == "MDC-TermStatus");

        Assert.Contains($"'{status}'", finding.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcCodeIsKnown)]
    public void CodesFromOtherCodingSystemsAreNotCheckedAgainstTheDeviceNomenclature()
        // The framework lets an observation fall back to LOINC, SNOMED CT or a local scheme, so a field that does
        // not claim MDC must not be measured against MDC — however implausible its code looks. This is the guard
        // against the over-broad rule the OBX work deliberately avoided.
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|9999999^Heart rate^LN|1.0.0.1|72")),
            r => r.RuleName.StartsWith("MDC-", StringComparison.Ordinal));

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcCodeMatchesReferenceId)]
    public void UnitsAreCheckedAgainstTheNomenclatureToo()
    {
        // OBX-6 is MDC-coded from the same table, so the same rule applies: 266016 is MDC_DIM_MMHG.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|120|266016^MDC_DIM_MMHG^MDC")),
            r => r.RuleName.StartsWith("MDC-", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|120|266016^MDC_DIM_MILLI_L^MDC")),
            r => r.RuleName == "MDC-CodeNameMismatch");
        Assert.Equal(6, v.FieldIndex);
    }

    #endregion
}
