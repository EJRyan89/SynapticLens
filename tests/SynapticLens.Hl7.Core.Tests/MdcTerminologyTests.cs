namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The embedded ISO/IEEE 11073 term set is generated data, so these check that it loaded and is internally sound
/// rather than restating its contents. Its truth comes from the RTMMS export it was converted from — see
/// src/SynapticLens.Hl7.Core/Resources/mdc-terms.provenance.md.
/// </summary>
public class MdcTerminologyTests
{
    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TheEmbeddedNomenclatureLoads()
        // A lower bound rather than an exact count, so a future RTMMS re-import does not need this edited — but
        // high enough that an empty or truncated resource fails instead of silently validating nothing.
        => Assert.True(MdcTerminology.Count > 40_000, $"only {MdcTerminology.Count} terms loaded");

    [Theory]
    [InlineData(150456, "MDC_PULS_OXIM_SAT_O2")]
    [InlineData(150036, "MDC_PRESS_BLD_ART_ABP")]
    [InlineData(266016, "MDC_DIM_MMHG")]
    public void KnownCodesResolveToTheirReferenceIds(int code, string refId)
    {
        MdcTerm term = Assert.IsType<MdcTerm>(MdcTerminology.Find(code));

        Assert.Contains(refId, term.RefIds);
        Assert.Equal(code, term.Code);
        Assert.Equal(MdcTermStatus.Published, term.Status);
    }

    [Theory]
    // Codes RTMMS publishes under more than one name; 6,703 of the term set's 48,287 are like this.
    [InlineData(68239, new[] { "MDC_ATTR_TIME_RES_BO", "MDC_TIME_RES_BO" })]
    [InlineData(67934, new[] { "MDC_ATTR_PT_NAME_BIRTH", "MDC_ATTR_PT_NAME_MAIDEN" })]
    public void ACodeKeepsEveryReferenceIdTheNomenclaturePublishesForIt(int code, string[] expected)
        => Assert.Equal(expected, MdcTerminology.Find(code)!.RefIds);

    /// <summary>
    /// A reference id is a name, never a name with an annotation welded to it.
    /// </summary>
    /// <remarks>
    /// RTMMS marks the preferred synonym by appending <c>(Preferred)</c> to the reference id cell itself, and the
    /// importer took the cell verbatim — so 28 terms carried a name no message can legally use, and the validator
    /// rejected the very spelling the nomenclature prefers. Found only when IHE's own PCD-10 reference message was
    /// validated, which is why the guard is written against the *shape* rather than that one annotation: a
    /// parenthesis has no place in a reference id, so any future annotation fails here rather than at a user.
    /// </remarks>
    [Fact]
    public void NoReferenceIdCarriesAParentheticalAnnotation()
    {
        string[] offenders =
        [
            .. MdcTerminology.All
                .SelectMany(t => t.RefIds)
                .Where(r => r.Contains('(', StringComparison.Ordinal)
                    || r.Contains(')', StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];

        Assert.True(
            offenders.Length == 0,
            $"{offenders.Length} reference ids carry an annotation: {string.Join(", ", offenders.Take(5))}");
    }

    /// <summary>
    /// The preferred spelling of a term whose cell carried the annotation resolves, and so does its synonym.
    /// </summary>
    /// <remarks>
    /// The concrete case behind the rule above. 157784 is published as MDC_FLOW_FLUID_PUMP (preferred) and
    /// MDC_RATE_INFUS; before the strip, the first resolved only as "MDC_FLOW_FLUID_PUMP(Preferred)".
    /// </remarks>
    [Fact]
    public void ThePreferredSynonymResolvesUnderItsPlainName()
        => Assert.Equal(
            ["MDC_FLOW_FLUID_PUMP", "MDC_RATE_INFUS"],
            MdcTerminology.Find(157784)!.RefIds);

    [Fact]
    public void AMetricCarriesTheUnitsTheNomenclatureListsForIt()
    {
        // MDC_PULS_OXIM_PULS_RATE permits three units; MDC_DIM_BEAT_PER_MIN (264864) is one of them.
        IReadOnlySet<int> units = Assert.IsType<MdcTerm>(MdcTerminology.Find(149530)).Units!;

        Assert.Equal([264672, 264864, 264896], units.Order());
    }

    [Fact]
    public void ATermTheNomenclatureStatesNoUnitsForCarriesNone()
    {
        // A containment object rather than a measurement, so having no unit of measure is meaningful rather than
        // missing: the absence reads as "the nomenclature states no units", which is what silences the unit rule.
        MdcTerm term = Assert.IsType<MdcTerm>(MdcTerminology.Find(65537));

        Assert.Equal("MDC_MOC_VMO", Assert.Single(term.RefIds));
        Assert.Null(term.Units);
    }

    [Fact]
    public void AMetricCarriesTheBodySitesTheNomenclatureListsForIt()
    {
        // MDC_PULS_OXIM_SAT_O2 is measured at 29 sites. Literals rather than a lookup, so this pins the shipped
        // data: 460041 is MDC_HEAD_AURIC_L, and 460800 (a gas measurement site) is deliberately not among them.
        IReadOnlySet<int> sites = Assert.IsType<MdcTerm>(MdcTerminology.Find(150456)).BodySites!;

        Assert.Equal(29, sites.Count);
        Assert.Contains(460041, sites);
        Assert.DoesNotContain(460800, sites);
    }

    [Fact]
    // The common case — all but 158 terms — and the absence is what silences the body-site rule. It must be null
    // rather than empty: an empty set would read as "no site is permitted" and reject every message.
    public void ATermTheNomenclatureStatesNoBodySitesForCarriesNone()
        => Assert.Null(Assert.IsType<MdcTerm>(MdcTerminology.Find(68492)).BodySites);

    [Fact]
    // Most non-empty body-site cells in the export contain only the literal 0. Importing that would give the term
    // a list of [0], which no real site is in, so every site it does carry would be reported.
    public void APlaceholderBodySiteIsNotImportedAsASite()
        => Assert.DoesNotContain(MdcTerminology.All, term => term.BodySites?.Contains(0) == true);

    [Fact]
    public void AMetricWhoseUnitReferenceIsAmbiguousCarriesNoUnitsAtAll()
    {
        // MDC_DIM_INR names more than one term, so resolving it by read order put another term's code into this
        // metric's unit list. An ambiguous reference is treated as unresolvable, and the importer's existing
        // omit-rather-than-partial rule then drops the list — no check beats a check against the wrong term.
        MdcTerm term = Assert.IsType<MdcTerm>(MdcTerminology.Find(8417912));

        Assert.Null(term.Units);
    }

    [Fact]
    public void AVentilatorSettingKeepsTheUnitsTheNomenclatureStatesForIt()
    {
        // MDC_VENT_PRESS_AWAY_SETTING is one of the 624 metrics whose units were lost to the importer's
        // cell-reader defect: it reads a pressure setting, and mmHg (266016) is among the units RTMMS lists.
        // Literals rather than lookups, so this pins the shipped data and not merely the parser.
        MdcTerm term = Assert.IsType<MdcTerm>(MdcTerminology.Find(16929188));

        Assert.Equal("MDC_VENT_PRESS_AWAY_SETTING", Assert.Single(term.RefIds));
        Assert.Contains(266016, term.Units!);
    }

    [Theory]
    [InlineData(149530)] // MDC_PULS_OXIM_PULS_RATE
    [InlineData(16929188)] // MDC_VENT_PRESS_AWAY_SETTING
    public void EveryUnitAMetricNamesResolvesToATermInTheSet(int metric)
    {
        // The guarantee the unit rule rests on: it compares an OBX-6 code against these entries, so a unit that
        // resolved to nothing would make the rule unenforceable for that metric.
        IReadOnlySet<int> units = Assert.IsType<MdcTerm>(MdcTerminology.Find(metric)).Units!;

        Assert.NotEmpty(units);
        Assert.All(units, unit => Assert.NotNull(MdcTerminology.Find(unit)));
    }

    [Fact]
    public void ATermTheNomenclatureEnumeratesCarriesTheValuesItAdmits()
    {
        // MDC_ATTR_ALERT_INDICATION admits none/visual/audio/haptic and nothing else. Literals, so this pins the
        // shipped data rather than restating whatever the importer produced.
        MdcTerm term = Assert.IsType<MdcTerm>(MdcTerminology.Find(68492));

        Assert.Equal([477443, 477444, 477445, 477446], term.EnumValues!.Order());
    }

    [Fact]
    public void ATermTheNomenclatureDoesNotEnumerateCarriesNoValues()
        // A measured quantity takes a number, not one of a fixed set, so the absence is meaningful: it is what
        // keeps the enumeration rule silent for all but the 351 terms RTMMS enumerates.
        => Assert.Null(Assert.IsType<MdcTerm>(MdcTerminology.Find(149530)).EnumValues);

    [Fact]
    public void EveryValueAnEnumeratedTermAdmitsIsItselfATermInTheSet()
    {
        // The guarantee the enumeration rule rests on: it compares an OBX-5 code against these entries, so a
        // value resolving to nothing would make the rule unreportable for that metric.
        IReadOnlySet<int> values = Assert.IsType<MdcTerm>(MdcTerminology.Find(68492)).EnumValues!;

        Assert.All(values, value => Assert.NotNull(MdcTerminology.Find(value)));
    }

    [Fact]
    public void AnUndefinedCodeIsNotFound()
        => Assert.Null(MdcTerminology.Find(9_999_999));

    [Theory]
    [InlineData(67073, MdcTermStatus.Deprecated)]
    [InlineData(147527, MdcTermStatus.Retired)] // withdrawn
    [InlineData(158005, MdcTermStatus.Retired)] // rejected
    public void LifecycleStatusesAreClassified(int code, MdcTermStatus expected)
        => Assert.Equal(expected, MdcTerminology.Find(code)!.Status);

    /// <summary>
    /// The classification groups, and the raw status survives beside it.
    /// </summary>
    /// <remarks>
    /// `Retired` deliberately covers two states the nomenclature keeps apart — removed, and never accepted — so
    /// a finding that reports the grouped value cannot describe either honestly. These two codes classify the
    /// same and read differently, which is exactly the case that made the old paraphrase wrong.
    /// </remarks>
    [Theory]
    [InlineData(147527, "Withdrawn")]
    [InlineData(158005, "Rejected")]
    [InlineData(67073, "Deprecated")]
    public void TheNomenclaturesOwnStatusWordIsKept(int code, string expected)
        => Assert.Equal(expected, MdcTerminology.Find(code)!.RawStatus);

    /// <summary>
    /// A unit carries the nomenclature's UCUM spelling — and not the neighbouring unit's.
    /// </summary>
    /// <remarks>
    /// Asserted by membership rather than as the whole list, because the whole list is longer than it looks:
    /// RTMMS publishes <c>mL</c>, <c>ml</c>, <c>mL{liquid}</c> and more for this one unit, and pinning the exact
    /// set here would turn every future export into a failed assertion about a spelling nobody objected to.
    /// <para>
    /// The absence of <c>L</c> is pinned deliberately. It is the distinction <c>MDC-UcumUnitMismatch</c> exists
    /// to catch, and that rule's fixture depends on it — so it is stated here, where a future export adding
    /// <c>L</c> to the millilitre would fail loudly, rather than left implicit in a test that would merely go
    /// quiet.
    /// </para>
    /// </remarks>
    [Fact]
    public void AUnitCarriesTheNomenclaturesUcumSpelling()
    {
        IReadOnlySet<string> spellings = MdcTerminology.Find(263762)!.Ucum!;

        Assert.Contains("mL", spellings);
        Assert.DoesNotContain("L", spellings);
    }

    /// <summary>
    /// Where the nomenclature publishes several spellings for one unit, all of them arrive.
    /// </summary>
    /// <remarks>
    /// The importer reads these from a space-separated run inside one cell, written twice over, so this pins
    /// both halves of that: nothing is lost to the de-duplication, and nothing is truncated to the first. A
    /// check that took only one would report the other three real spellings as wrong.
    /// </remarks>
    [Theory]
    [InlineData("{beat}/min")]
    [InlineData("{beats}/min")]
    [InlineData("1/min")]
    [InlineData("/min")]
    public void AUnitWithSeveralSpellingsKeepsThemAll(string spelling)
        => Assert.Contains(spelling, MdcTerminology.Find(264864)!.Ucum!);

    [Fact]
    public void AUnitTheNomenclatureGivesNoUcumSpellingForCarriesNone()
        => Assert.Null(MdcTerminology.Find(262880)!.Ucum);

    /// <summary>
    /// RTMMS's "no UCUM spelling" placeholder never reaches the term set.
    /// </summary>
    /// <remarks>
    /// It is a lozenge, and it appears on 49 units beside their real spellings — so admitting it would give
    /// those units a spelling that every conformant message contradicts. Ranged over the whole set rather than
    /// spot-checked, because the placeholder's whole risk is that it is easy to miss in one term.
    /// </remarks>
    [Fact]
    public void ThePlaceholderSpellingIsNeverImported()
        => Assert.DoesNotContain(
            MdcTerminology.All,
            t => t.Ucum is not null && t.Ucum.Contains("◊"));

    #endregion
}
