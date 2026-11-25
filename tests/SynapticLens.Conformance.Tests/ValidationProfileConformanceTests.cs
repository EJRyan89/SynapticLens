using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// The conformance-profile machinery: positional usage, field and component usage, value set bindings at
/// both scopes, and the constraints and predicates imported from the published profiles.
/// </summary>
public class ValidationProfileConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Whether a <c>Field-Code</c> finding names a code the PCD profiles add to an HL7 table in a value set of
    /// their own — conformant under the profile, and outside the plain standard.
    /// </summary>
    /// <remarks>
    /// Two such codes reach the reference corpus: <c>PL</c> in <c>OBX-2</c>, which <c>HL70125_PCD</c> adds to
    /// Table 0125, and <c>EUI-64</c> as a universal ID type, which <c>HL70301_PCD</c> adds to Table 0301.
    /// </remarks>
    private static bool IsACodeAPcdProfileAddsToAnHl7Table(ValidationResult result)
        => (result.Segment == Hl7Segments.Obx
                && result.FieldIndex == 2
                && result.Detail.Contains("'PL'", StringComparison.Ordinal))
            || (result.Detail.Contains("'EUI-64'", StringComparison.Ordinal)
                && result.Detail.Contains("table 0301", StringComparison.Ordinal));

    #endregion

    #region Public Interface

    /// <summary>
    /// Every reference message the profile publisher ships, with the target that applies its own profile.
    /// </summary>
    /// <remarks>
    /// All thirteen, which is the whole population: ten catalogue entries publishing thirteen message profiles,
    /// and one reference message each. Held as C# consts with explicit <c>\r</c> rather than read from
    /// <c>standards/nist-pcd-profiles/*-Message.txt</c> — those files carry no CR at all, so a message read from
    /// one parses as a single segment and places against any structure whatsoever.
    /// </remarks>
    public static TheoryData<Hl7Standard, string> PublishedReferenceMessages()
        => new()
        {
            { Dec, NistReferenceOru },
            { Acm, NistReferenceAlert },
            { Ipec, NistReferenceInfusion },
            { Idco, NistReferenceIdco },
            { Piv, NistReferenceInfusionOrder },
            { Piv, NistReferenceInfusionOrderResponse },
            { Memdmc, NistReferenceDeviceManagement },
            { Memls, NistReferenceLocationServices },
            { Pcim, NistReferenceSubscribe },
            { Pcim, NistReferenceCancelSubscription },
            { Pcim, NistReferenceAssociationToManager },
            { Pcim, NistReferenceAssociationToConsumer },
            { PcdCommon, NistReferenceAcknowledgement },
        };

    #endregion

    #region Test Methods

    /// <summary>
    /// Every publisher reference message resolves against the structure of its own profile.
    /// </summary>
    /// <remarks>
    /// The calibration the whole positional machinery rests on, and it had been measured once by a probe that
    /// was then discarded. Kept here because the number it produced — thirteen of thirteen — is what says the
    /// matcher has no gap on real input, and it is that, rather than any argument, which lets an unplaced
    /// segment be reported as an Error.
    /// <para>
    /// Asserted two ways deliberately. The structural diagnostics not firing is the claim as an operator sees
    /// it; <c>TryPlaceSegments</c> succeeding is the claim at the seam, and it is the one that cannot be
    /// satisfied by a validator that simply stopped consulting the structure — every positional test in this
    /// class is of the form "a diagnostic now appears", and all of them would pass vacuously in that state.
    /// </para>
    /// <para>
    /// The seam half ranges over <em>every</em> profile the target could apply for that message type rather than
    /// the one MSH-21 selects, which avoids restating the selection rule here and asserts something slightly
    /// stronger: PCIM's [DEV-51] and [DEV-52] publish one message type between them, and each of their reference
    /// messages places against both structures. Selection is pinned by <c>ValidationPcimConformanceTests</c>.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(PublishedReferenceMessages))]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void EveryPublishedReferenceMessageIsPlacedAgainstItsOwnStructure(Hl7Standard target, string message)
    {
        Assert.DoesNotContain(
            ValidateAs(target, message),
            r => r.RuleName is "Profile-SegmentOrder" or "Profile-StructureUnresolved" or "Profile-LocalSegment");

        ParsedMessage parsed = new Hl7Parser().Parse(message);
        string[] segmentIds = [.. parsed.OrderedSegments.Select(s => s.Id)];
        IheMessageProfile[] candidates =
        [
            .. target.Profiles
                .SelectMany(p => IheProfileCatalogue.WithRequired(p.ProfileId))
                .Distinct(StringComparer.Ordinal)
                .SelectMany(id => IheMessageProfiles.FindAll(id, parsed.MsgType)),
        ];

        Assert.NotEmpty(candidates);
        Assert.All(candidates, profile =>
        {
            Assert.True(
                profile.TryPlaceSegments(segmentIds, out IReadOnlyList<IheSegmentPlacement> placements, out int at),
                $"{profile.ProfileId} could not place {(at >= 0 ? segmentIds[at] : "?")} at index {at}");
            Assert.Equal(segmentIds.Length, placements.Count);
        });
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void TheProfilePublishersOwnReferenceMessageSatisfiesEveryProfileDrivenRule()
        // Nothing derived from the conformance profile fires on the publisher's own message — no missing required
        // field, no unsupported field or segment. That agreement is the evidence the derivation is faithful.
        => Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru),
            r => r.RuleName.StartsWith("Profile-", StringComparison.Ordinal));

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileSegmentRequired)]
    public void TheProfileRequiresSegmentsWhoseEnclosingGroupsAreThemselvesRequired()
    {
        // OBR sits under groups the profile marks required, so its absence is a defect no matter which optional
        // groups a message includes. PID is also R, but inside an *optional* group, so it is deliberately not
        // checked — see IheMessageProfiles for why that distinction is drawn.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace("OBR|1|MDC^DEV_DEVICE_MR^XYZ^EUI-64|MDC^DEV_DEVICE_MR^XYZ^EUI-64|263875^MDC_DIM_KILO_G^MDC^kg^kg^UCUM|||20090123134941\r", "", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-SegmentRequired");

        Assert.Equal("OBR", v.Segment);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void AValueTheProfilesOwnConstraintForbidsIsReported()
    {
        // The reference message satisfies the constraint, so changing only the OID isolates it.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace(IhePcdOid, "1.2.3.4.5", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-ConstraintViolated");

        Assert.Equal("MSH", v.Segment);
        Assert.Equal(21, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);
    }

    /// <summary>
    /// A field the profile's own constraint pins to a literal is judged by that constraint alone, not by the value
    /// set the profile also binds it to.
    /// </summary>
    /// <remarks>
    /// DEC and IPEC both constrain MSH-15 to <c>AL</c> and MSH-16 to <c>NE</c>, and bind both to HL7 Table 0155 as
    /// well. Any value the constraint rejects is also outside that value set, so reading both would report one
    /// defect twice — the constraint is strictly the narrower claim, so the value set is what stands down.
    /// <para>
    /// IPEC is the row that matters on its own. DEC's acknowledgement fields are <em>also</em> pinned by hand
    /// (App B.1 names DEC's transaction, not IPEC's), so DEC alone would pass with the constraint half of the
    /// stand-down missing; IPEC has only its constraints.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(IheProfileCatalogue.PcdDec, "|||XX|NE|", 15)]
    [InlineData(IheProfileCatalogue.PcdDec, "|||AL|XX|", 16)]
    [InlineData(IheProfileCatalogue.PcdIpec, "|||XX|NE|", 15)]
    [InlineData(IheProfileCatalogue.PcdIpec, "|||AL|XX|", 16)]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void AFieldTheProfilesConstraintPinsIsNotAlsoJudgedByItsValueSet(
        string profileId, string acknowledgement, int field)
    {
        (Hl7Standard target, string reference) = profileId == IheProfileCatalogue.PcdIpec
            ? (Ipec, NistReferenceInfusion)
            : (Dec, NistReferenceOru);

        ValidationResult v = Assert.Single(
            ValidateAs(target, reference.Replace("|||AL|NE|", acknowledgement, StringComparison.Ordinal)),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == field);

        Assert.Equal("Profile-ConstraintViolated", v.RuleName);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void EitherOfTheAlternativesAConstraintOffersSatisfiesIt()
        // The constraint's OR arm: the profile admits two IHE OIDs and the reference message uses the first, so
        // the second must be equally acceptable. A conjunction mistakenly built where a disjunction was meant
        // fails exactly here.
        => Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru.Replace(IhePcdOid, IhePcdAlternateOid, StringComparison.Ordinal)),
            r => r.RuleName == "Profile-ConstraintViolated");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void EveryArmOfAConjoinedConstraintIsChecked()
    {
        // MSH-21 keeps a permitted OID but stops naming ISO as the id type. The profile requires both, joined by
        // AND — this is the arm an implementation that stops at the first satisfied operand would drop.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace($"^{IhePcdOid}^ISO", $"^{IhePcdOid}^L", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-ConstraintViolated");

        Assert.Equal(21, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void OneSatisfyingRepetitionIsEnoughWhereTheProfileAsksForAtLeastOne()
    {
        // A message may declare more than one profile identifier, and the constraint asks only that one of them
        // name an IHE OID — not that all of them do. Reading it as "every repetition" would reject this, which is
        // why the two readings are separated by a test rather than left to the reader of the import.
        string twoIdentifiers = NistReferenceOru.Replace(
            $"IHE_PCD_001^IHE PCD^{IhePcdOid}^ISO",
            $"LOCAL_001^Local^1.2.3.4.5^L~IHE_PCD_001^IHE PCD^{IhePcdOid}^ISO",
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            ValidateAs(Dec, twoIdentifiers),
            r => r.RuleName == "Profile-ConstraintViolated");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void AConstraintIsSilentWhereTheMessageDoesNotValueThePathItNames()
        // DecOru carries no MSH-21 at all. The profile requires the field, so its absence is a usage defect and is
        // reported as one; the constraint on its contents declares that an unvalued path passes, which is what
        // keeps the two from reporting the same omission twice.
        => Assert.DoesNotContain(
            ValidateAs(Dec, DecOru),
            r => r.RuleName == "Profile-ConstraintViolated" && r.FieldIndex == 21);

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void TheAcknowledgementProfileAnsweringEveryTriggerDoesNotPinTheTriggerEvent()
    {
        // One ACK structure answers every trigger, so the profile covering it is published with a wildcard event
        // and matches both ACK^R01 and ACK^R40. The constraints shipped alongside it are per-transaction and pin
        // the trigger event to R01 — importing those wholesale would report every ACM acknowledgement as
        // non-conformant. This is that regression, written as a test.
        const string AcmAck =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ACK^R40^ACK|MSG1|P|2.6|||NE|NE\rMSA|AA|MSG1";

        Assert.DoesNotContain(ValidateAs(PcdCommon, AcmAck), r => r.RuleName == "Profile-ConstraintViolated");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void AMalformedMessageTimestampIsReportedOnceThoughTheProfileAlsoStatesItsFormat()
    {
        // MSH-7 is typed DTM, whose profile constraint states the lexical shape, while our own rule judges whether
        // the value is a real instant. They are near neighbours rather than the same claim, so the stronger one
        // reports and the format constraint stands down — otherwise one defect draws two findings.
        IReadOnlyList<ValidationResult> results =
            ValidateAs(Dec, DecOru.Replace("20240101120000||ORU", "notadate||ORU", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(results, r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 7);
        Assert.Equal("TS-DataType", v.RuleName);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConstraint)]
    public void ADataTypeConstraintReachesEveryFieldOfThatTypeAndNotOnlyTheHeader()
    {
        // OBX-14 is typed DTM_PCD just as MSH-7 is, so a date-shaped-but-not-HL7 value there proves the datatype
        // layer resolves a field's type rather than special-casing the header.
        const string Timed =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
            + "PID|1||X\rOBR|1\r"
            + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC|||||F|||";

        Assert.DoesNotContain(
            ValidateAs(Dec, Timed + "20240101120000"),
            r => r.RuleName == "Profile-ConstraintViolated");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, Timed + "2024-01-01"),
            r => r.RuleName == "Profile-ConstraintViolated");
        Assert.Equal("OBX", v.Segment);
        Assert.Equal(14, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileConditionalUsage)]
    public void AConditionalUsageIsResolvedFromThePredicateThatGovernsIt()
    {
        // The profile marks OBX-2 conditional and states the condition: it is required unless the observation is
        // marked deleted. Both branches, since a predicate that always takes one of them is no predicate at all.
        const string Deleted =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
            + "PID|1||X\rOBR|1\rOBX|1||150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC|||||X";

        Assert.DoesNotContain(
            ValidateAs(Dec, Deleted),
            r => r.Segment == Hl7Segments.Obx && r.FieldIndex == 2);

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, Deleted.Replace("||||X", "||||F", StringComparison.Ordinal)),
            r => r.Segment == Hl7Segments.Obx && r.FieldIndex == 2);
        Assert.Equal("Profile-FieldRequired", v.RuleName);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileDataType)]
    public void AValueWithoutTheFormOfItsStatedTypeIsReported()
    {
        // MSH-13 is typed NM and OBX-1 SI, so one of each: the two forms this build judges, and neither carries
        // a published format constraint that would report the defect first.
        const string Oru =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|{0}||AL|NE\r"
            + "PID|1||X\rOBR|1\r"
            + "OBX|{1}|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

        Assert.DoesNotContain(
            ValidateAs(Dec, Oru.Replace("{0}", "7", StringComparison.Ordinal).Replace("{1}", "1", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-DataType");

        ValidationResult number = Assert.Single(
            ValidateAs(Dec, Oru.Replace("{0}", "7x", StringComparison.Ordinal).Replace("{1}", "1", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-DataType");
        Assert.Equal(Severity.Error, number.Severity);
        Assert.Equal("MSH", number.Segment);
        Assert.Equal(13, number.FieldIndex);
        Assert.Equal("MSH.13 is '7x', which is not a valid NM.", number.Detail);

        ValidationResult sequence = Assert.Single(
            ValidateAs(Dec, Oru.Replace("{0}", "7", StringComparison.Ordinal).Replace("{1}", "-1", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-DataType");
        Assert.Equal("OBX", sequence.Segment);
        Assert.Equal(1, sequence.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileDataType)]
    public void ATypeIsJudgedWhereverTheProfilesDefinitionsReach()
    {
        // OBR-27 is typed TQ, whose first component is a quantity whose own first component is the number. That
        // is a subcomponent — the deepest HL7 goes — so it is the case that says the rule follows the profile's
        // definitions down rather than reading fields.
        string obr = "OBR|1" + new string('|', 26) + "abc&mL";

        ValidationResult v = Assert.Single(
            ValidateAs(
                Dec,
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                    + $"PID|1||X\r{obr}\r"
                    + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC"),
            r => r.RuleName == "Profile-DataType");

        Assert.Equal("OBR", v.Segment);
        Assert.Equal(27, v.FieldIndex);
        Assert.Equal("OBR.27.1.1 is 'abc', which is not a valid NM.", v.Detail);
    }

    [Theory]
    [MemberData(nameof(PublishedReferenceMessages))]
    [Requirement(ConformanceRequirements.ValidationProfileDataTypeAcceptsReferenceMessages)]
    public void NoPublishedReferenceMessageBreachesAStatedPrimitiveType(Hl7Standard target, string message)
        // What the Error severity rests on. The publishers state a format constraint for their date types and
        // none for their numbers, so this build reports something the NIST tool does not — and thirteen
        // independently written messages passing is the evidence that reporting it is safe.
        => Assert.DoesNotContain(ValidateAs(target, message), r => r.RuleName == "Profile-DataType");

    /// <summary>
    /// No publisher reference message carries a code its own edition's table does not define.
    /// </summary>
    /// <remarks>
    /// The same evidence <see cref="NoPublishedReferenceMessageBreachesAStatedPrimitiveType"/> is, for the same
    /// reason: <c>Field-Code</c> is an Error over data extracted from the standard's chapters, and thirteen
    /// independently written conformant messages passing is what says the extraction is faithful enough to
    /// report on. It caught three parser defects before it was clean — a table truncated at a page break, one
    /// truncated at a worked example nested in its own comment column, and a wrapped column read as prose.
    /// <para>
    /// <b>Asserted against the plain standard as well, and that half is the one with teeth.</b> Under an applied
    /// profile every field the profile binds stands down, which silenced the truncated Table 0119 that was in
    /// this import until the corpus caught it — the publishers' <c>ORC-1</c> of <c>RE</c> — because PIV binds
    /// <c>ORC-1</c>. Against the base standard nothing stands down, so the findings must be exactly the codes
    /// the PCD profiles <em>add</em> to HL7's tables: two <c>OBX-2</c> values of <c>PL</c>, which Table 0125
    /// does not list and <c>HL70125_PCD</c> does, and the universal ID type <c>EUI-64</c> in the <c>HD</c> and
    /// <c>EI</c> placements, which Table 0301 does not list and <c>HL70301_PCD</c> does — that value set is
    /// HL7's thirteen codes plus <c>EUI64</c> and <c>EUI-64</c>, which is also the publishers' own reading of
    /// the table's <c>L,M,N</c> row as three codes.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(PublishedReferenceMessages))]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void NoPublishedReferenceMessageCarriesAnUndefinedCode(Hl7Standard target, string message)
    {
        Assert.DoesNotContain(ValidateAs(target, message), r => r.RuleName == "Field-Code");

        Assert.DoesNotContain(
            ValidateAs(new Hl7Standard(target.Version, []), message),
            r => r.RuleName == "Field-Code" && !IsACodeAPcdProfileAddsToAnHl7Table(r));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentUsage)]
    public void AComponentTheProfileRequiresMustBeValued()
    {
        // MSH-21 is typed EI_PCD_MSH, whose third and fourth components the profile marks required. Dropping the
        // id type leaves the field present, so this is a claim only the datatype layer can make.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace($"^{IhePcdOid}^ISO", $"^{IhePcdOid}^", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-FieldRequired" && r.Segment == Hl7Segments.Msh);

        Assert.Equal(21, v.FieldIndex);
        Assert.Contains("21.4", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentUsage)]
    public void AFieldThatIsAbsentAltogetherIsReportedOnceRatherThanOncePerComponent()
    {
        // DecOru omits MSH-21 entirely. The profile requires the field and requires two of its components; listing
        // the components as well would bury the one useful finding under consequences of it.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, DecOru),
            r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 21);

        Assert.Equal("Profile-FieldRequired", v.RuleName);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentValueSet)]
    public void AComponentBoundToAValueSetIsCheckedAgainstIt()
    {
        // MSH-11 is typed PT, whose first component the profile binds to the processing-id table — a component
        // a field-level rule cannot see, since the field as a whole is not a code. Chosen because nothing else
        // governs it: the identifier components carry their own constraints, which would supersede the binding
        // and so make a weaker test.
        Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace("|19|P|2.6|", "|19|Z|2.6|", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        Assert.Equal("MSH", v.Segment);
        Assert.Equal(11, v.FieldIndex);
        Assert.Contains("11.1", v.Detail, StringComparison.Ordinal);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentValueSet)]
    public void ASetTheLibraryWritesWithNoEnumeratedCodesDoesNotDisplaceItsNeighbour()
    {
        // PID-5.7 is bound to the name-type table, which the library happens to write immediately after a value
        // set that enumerates nothing and is therefore self-closing. Reading only the open/close form runs past
        // that tag and swallows this one, so the binding silently disappears — which is what makes an ordinary
        // name-type check the guard for how the library is parsed.
        Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace("Hon^Albert^^^^^L", "Hon^Albert^^^^^Q", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");
        Assert.Equal("PID", v.Segment);
        Assert.Equal(5, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentValueSet)]
    public void ABindingThatLocatesItsCodeInASubcomponentChecksThatSubcomponent()
    {
        // OBR-15 is typed SPS, whose second component carries the additive — and the binding puts the code in
        // that component's *first subcomponent*, not the component itself. Reading one level too high would let
        // the invalid case pass and the valid one fail, which is what makes this discriminating rather than
        // incidental.
        // Eight separators after OBR-7 put the value in OBR-15; nine would put it in OBR-16 and the test would
        // pass by finding nothing.
        static string withAdditive(string additive)
            => NistReferenceOru.Replace(
                "|20090123134941\rOBX|1",
                $"|20090123134941||||||||Blood^{additive}&Additive Free Text\rOBX|1",
                StringComparison.Ordinal);

        Assert.DoesNotContain(
            ValidateAs(Dec, withAdditive("EDTK")),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, withAdditive("NOTANADDITIVE")),
            r => r.RuleName == "Profile-CodeNotInValueSet");
        Assert.Equal("OBR", v.Segment);
        Assert.Equal(15, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentValueSet)]
    public void AValueSetStatingARangeRatherThanLiteralCodesIsNotEnforced()
        // The coding-system table lists '99zzz' — HL7's way of writing "any locally defined scheme" — so taking
        // it literally would report a message using 99ABC, which the framework expressly permits. This is the
        // false positive the gate exists to prevent, so it is a test rather than a property of the import.
        => Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru.Replace("151868^MDC_VOL_AWAY_TIDAL^MDC", "XYZ^Local metric^99ABC", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentValueSet)]
    public void AComponentPinnedByItsOwnDataTypesConstraintIsNotAlsoValueSetChecked()
        // Two artefacts govern EI.4, and they disagree rather than nest: the data type's own constraint admits
        // URN, the value set bound to the same component does not. Which one speaks is therefore a real decision
        // and not a formality — the constraint does, being the publisher's statement about *this* profile — so a
        // URN identifier type must come out clean. OBX-18 is typed EI_PCD, which carries both.
        => Assert.DoesNotContain(
            ValidateAs(Acm, NistReferenceAlert.Replace("0012210000000000^EUI-64", "0012210000000000^URN", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentValueSet)]
    public void AComponentPinnedByAConstraintOnTheSegmentIsNotAlsoValueSetChecked()
    {
        // MSH-21 is typed EI_PCD_MSH, which states no constraint of its own — the constraint pinning its fourth
        // component is stated on the *segment*. Same element, reached two different ways, and the case a
        // same-scope-only check misses. Two identifiers so the constraint is satisfied by the first, leaving the
        // second's URN as the only thing the binding could report.
        string twoIdentifiers = NistReferenceOru.Replace(
            $"IHE_PCD_001^IHE PCD^{IhePcdOid}^ISO",
            $"IHE_PCD_001^IHE PCD^{IhePcdOid}^ISO~LOCAL_001^Local^1.2.3.4.5^URN",
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            ValidateAs(Dec, twoIdentifiers),
            r => r.RuleName == "Profile-CodeNotInValueSet");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileComponentValueSet)]
    public void TheAcknowledgementProfilesTriggerEventIsCheckedByItsValueSet()
    {
        // The wildcard profile drops the constraint pinning MSH-9.2, since it answers every trigger — so the
        // value set bound to that component is the only thing checking it. Both directions: a real trigger is
        // accepted whichever it is, and a made-up one is caught.
        const string Ack =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ACK^R40^ACK|MSG1|P|2.6|||NE|NE\rMSA|AA|MSG1";

        Assert.DoesNotContain(ValidateAs(PcdCommon, Ack), r => r.RuleName == "Profile-CodeNotInValueSet");

        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, Ack.Replace("ACK^R40^ACK", "ACK^ZZZ^ACK", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");
        Assert.Equal("MSH", v.Segment);
        Assert.Equal(9, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void ABindingOnASegmentNameUsedInSeveralGroupsIsResolvedByPosition()
    {
        // OBX-11 in the observation group is bound to HL70085_PCD_OBX-11 {W,D,C,P,R,S,U,X,F}. That binding is
        // embedded but unreachable while OBX resolves to three definitions, so 'Z' produces nothing today.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, ObservationReport(
                "OBR|1|a|b|c|||20240101120000",
                "OBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98|262688^MDC_DIM_PERCENT^MDC|||||Z")),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        Assert.Equal("OBX", v.Segment);
        Assert.Equal(11, v.FieldIndex);
        Assert.Contains("HL70085_PCD_OBX-11", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void OneSegmentNameCanBeUnsupportedInOneGroupAndAllowedInAnother()
    {
        // NTE is X in the patient group, O after OBR. A rule keyed on the name alone cannot say this, so today
        // it says nothing at all about NTE — and the wrong answer here is to flag both or neither.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, ObservationReport("NTE|1||a note", "OBR|1|a|b|c|||20240101120000")),
            r => r.RuleName == "Profile-SegmentNotSupported");
        Assert.Equal("NTE", v.Segment);

        Assert.DoesNotContain(
            ValidateAs(Dec, ObservationReport("OBR|1|a|b|c|||20240101120000", "NTE|1||a note")),
            r => r.RuleName == "Profile-SegmentNotSupported");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void ASegmentUnsupportedWhereItSitsIsReportedOnceWithoutItsFields()
    {
        // The segment should not be here at all, so that is the one finding. Its fields are then judged against
        // nothing — listing what the definition would have required of them buries the useful finding under
        // consequences of it, which is why the positional walk moves on rather than descending.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, ObservationReport("NTE|1|L|a note|RE", "OBR|1|a|b|c|||20240101120000")),
            r => r.Segment == "NTE");

        Assert.Equal("Profile-SegmentNotSupported", v.RuleName);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void TheSameValueIsJudgedByTheValueSetBoundAtItsOwnPosition()
    {
        // OBX-2 binds to HL70125 in the patient group and the narrower HL70125_PCD in the observation group. 'CP'
        // is in the first and not the second, so one identical field is legitimate before OBR and a defect after
        // it — which no name-keyed rule can express, since it would have to pick one of the two sets.
        const string Obx = "OBX|1|CP|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98|262688^MDC_DIM_PERCENT^MDC|||||F";
        const string Obr = "OBR|1|a|b|c|||20240101120000";

        Assert.DoesNotContain(
            ValidateAs(Dec, ObservationReport(Obx, Obr)),
            r => r.RuleName == "Profile-CodeNotInValueSet" && r.FieldIndex == 2);

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, ObservationReport(Obr, Obx)),
            r => r.RuleName == "Profile-CodeNotInValueSet" && r.FieldIndex == 2);
        Assert.Contains("HL70125_PCD", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void TheProfilePublishersReferenceMessageIsPlacedAgainstTheStructure()
    {
        // Asserted directly rather than inferred from a clean validation: every positional test above is of the
        // form "a diagnostic now appears", and all of them would pass vacuously if the matcher silently never ran.
        IheMessageProfile profile = Assert.IsType<IheMessageProfile>(
            Assert.Single(IheMessageProfiles.FindAll(IheProfileCatalogue.PcdDec, "ORU^R01^ORU_R01")));

        Assert.True(profile.TryPlaceSegments(
            [.. new Hl7Parser().Parse(NistReferenceOru).OrderedSegments.Select(s => s.Id)],
            out IReadOnlyList<IheSegmentPlacement> placements,
            out _));

        // The three OBX lines follow OBR, so they are governed by the observation group's definition — not the
        // patient group's OBX, which is what a name-keyed lookup would have reached for.
        Assert.Equal(["MSH_PCD01", "PID_PCD", "PV1", "OBR_PCD", "OBX_PCD", "OBX_PCD", "OBX_PCD"],
            placements.Select(p => p.SegmentRef));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void AMessageThatCannotBePlacedStillReportsWhatHoldsRegardless()
    {
        // ZZZ belongs to no group, so the structure cannot be matched and the positional path stands down. The
        // claims that do not depend on position must survive that: MSH-21 is required wherever MSH sits.
        IReadOnlyList<ValidationResult> results = ValidateAs(Dec, ObservationReport(
            "ZZZ|1|unplaceable", "OBR|1|a|b|c|||20240101120000"));

        Assert.Contains(results, r => r.RuleName == "Profile-FieldRequired" && r.Segment == Hl7Segments.Msh);

        // And nothing is *claimed* about the segment that could not be placed: with no definition governing it,
        // any usage or value finding would be invented. The structural diagnostic below names it, which is a
        // different thing — it reports where resolution stopped rather than asserting the segment is wrong, and
        // a locally-defined Z-segment is exactly the case that distinction protects.
        Assert.DoesNotContain(
            results,
            r => r.Segment == "ZZZ" && r.RuleName != ValidationRules.ProfileLocalSegment);

        // The fallback is no longer silent: a message checked by name alone says so, so a report that is shorter
        // because less could be checked is not mistaken for a cleaner one. Reported as a *local* segment rather
        // than as an unresolved structure — HL7 reserves the Z prefix, so this message is conformant and the
        // finding is about how much could be checked, not about a defect.
        ValidationResult unresolved = Assert.Single(
            results, r => r.RuleName == ValidationRules.ProfileLocalSegment);
        Assert.Equal("ZZZ", unresolved.Segment);
        Assert.Equal(Severity.Warning, unresolved.Severity);
    }

    /// <summary>
    /// A segment the profile does place, appearing where its structure cannot accept it, is an Error.
    /// </summary>
    /// <remarks>
    /// The ordering claim, and the first one this build makes. <c>PATIENT</c> can only be opened by <c>PID</c>,
    /// so a <c>PV1</c> reaching that position before its own patient identification fits nowhere — and the
    /// profile does name <c>PV1</c>, in the <c>VISIT</c> group, which is what separates this from a segment the
    /// structure is silent about.
    /// <para>
    /// The transposition is asserted to have happened. A <c>Replace</c> whose pattern matches nothing leaves the
    /// message untouched, and this test would then be asserting that the reference message reports no defect —
    /// true, and nothing to do with ordering.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileSegmentOrder)]
    public void ASegmentTheStructureCannotAcceptHereIsReportedAsMisordered()
    {
        const string Patient =
            "PID|||HO2009001^^^NIST^PI||Hon^Albert^^^^^L|Adams^^^^^^L|19610101|M|||15 N Saguaro^^Tucson^AZ^85701^^M\r";
        const string Visit = "PV1||I|HO Surgery^OR^1|\r";

        Assert.DoesNotContain(ValidateAs(Dec, NistReferenceOru), r => r.RuleName == "Profile-SegmentOrder");

        string transposed = NistReferenceOru.Replace(Patient + Visit, Visit + Patient, StringComparison.Ordinal);
        Assert.NotEqual(NistReferenceOru, transposed);

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, transposed), r => r.RuleName == "Profile-SegmentOrder");
        Assert.Equal("PV1", v.Segment);
        Assert.Equal(Severity.Error, v.Severity);
    }

    /// <summary>
    /// Where a segment is unsupported everywhere the profile places it, that is the finding — not a second one
    /// about its order.
    /// </summary>
    /// <remarks>
    /// Both are true of such a message: <c>SFT</c> is marked <c>X</c> at its only position in [PCD-01], so it
    /// must not be present, and it consequently fits nowhere either. Reporting both would be one defect counted
    /// twice, which is the same discipline positional checking already follows in superseding the name-keyed
    /// pass rather than stacking on it. The stronger, more specific rule speaks.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileSegmentOrder)]
    public void AnUnsupportedSegmentIsNotAlsoReportedAsMisordered()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(Dec, NistReferenceOru + "\rSFT|Vendor");

        Assert.Contains(
            results, r => r.RuleName == "Profile-SegmentNotSupported" && r.Segment == Hl7Segments.Sft);
        Assert.DoesNotContain(results, r => r.RuleName == "Profile-SegmentOrder");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileValueSet)]
    public void ACodeOutsideItsBoundValueSetIsRejected()
    {
        // MSH-18 (character set) is bound to HL70211 at required strength. ASCII is a member; ZZZ is not.
        Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace("||ASCII|", "||ZZZ|", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");
        Assert.Equal(18, v.FieldIndex);
        Assert.Contains("HL70211", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A binding on a repeating field judges each repetition on its own, because that is what the published
    /// target says: NIST writes these as <c>18[*]</c>, every occurrence.
    /// </summary>
    /// <remarks>
    /// MSH-18 repeats in the standard and a message may legitimately declare more than one character set. Read
    /// as one value, <c>ASCII~8859/1</c> is a code no set contains, so a conformant message is reported — the
    /// false positive this pins, and the reason the repetition split comes before the value-set lookup rather
    /// than after it.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileValueSet)]
    public void EveryRepetitionOfABoundFieldIsJudgedOnItsOwn()
    {
        // Both members of HL70211, so nothing is outside the set however many repetitions carry it.
        Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru.Replace("||ASCII|", "||ASCII~8859/1|", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        // A defect in the *second* repetition is reported, and names that repetition rather than the raw field:
        // reading the field whole would report 'ASCII~ZZZ', which is not the code the message states anywhere.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace("||ASCII|", "||ASCII~ZZZ|", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        Assert.Equal("MSH", v.Segment);
        Assert.Equal(18, v.FieldIndex);
        Assert.Contains("'ZZZ'", v.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("ASCII", v.Detail, StringComparison.Ordinal);

        // Two bad repetitions are two findings, each naming its own code. A reader that judged only the first
        // repetition, or only the last, would satisfy everything above — this is what excludes both.
        string[] codes =
        [
            .. ValidateAs(Dec, NistReferenceOru.Replace("||ASCII|", "||ZZZ~YYY|", StringComparison.Ordinal))
                .Where(r => r.RuleName == "Profile-CodeNotInValueSet")
                .Select(r => r.Detail),
        ];

        Assert.Equal(2, codes.Length);
        Assert.Contains(codes, d => d.Contains("'ZZZ'", StringComparison.Ordinal));
        Assert.Contains(codes, d => d.Contains("'YYY'", StringComparison.Ordinal));
    }

    /// <summary>
    /// The same per-repetition reading where the binding locates its code in a component, which is the case the
    /// two splits can disagree about.
    /// </summary>
    /// <remarks>
    /// OBX-20 (observation site) repeats and is bound to HL70163 at component 1. Splitting components first
    /// makes component 1 of <c>LA~ZZ</c> the whole field, so the valid repetition is reported and the invalid
    /// one is never reached — both halves wrong from the one mis-ordered split.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileValueSet)]
    public void EveryRepetitionIsJudgedWhereTheBindingNamesAComponent()
    {
        // OBX-11 ends the reference's last OBX, so nine separators carry the value to OBX-20.
        static string withSites(string sites)
            => NistReferenceOru.Replace("|52082789.1.2.201|String||||||R", $"|52082789.1.2.201|String||||||R|||||||||{sites}", StringComparison.Ordinal);

        Assert.DoesNotContain(
            ValidateAs(Dec, withSites("LA^Left Arm^HL70163~RA^Right Arm^HL70163")),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, withSites("LA^Left Arm^HL70163~ZZ^Nowhere^HL70163")),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        Assert.Equal("OBX", v.Segment);
        Assert.Equal(20, v.FieldIndex);
        Assert.Contains("'ZZ'", v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileValueSet)]
    public void SuggestedBindingsAreNotEnforced()
        // MSH-3 and MSH-4 are bound to HL70361/HL70362, but only at *suggested* strength — the profile carries
        // 483 such bindings. Enforcing them would reject conformant messages, so nonsense here must pass.
        => Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru.Replace("|SendingApplication|SendingFacility|", "|NotAFacility^^|AlsoNot^^|", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-CodeNotInValueSet");

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileValueSet)]
    public void AFieldPinnedToALiteralIsReportedOnceNotTwice()
    {
        // MSH-16 is bound to HL70155 {SU,NE,ER,AL}, pinned to NE by the framework text for [PCD-01], and pinned to
        // NE again by the published profile's own constraints. 'ER' is a legitimate HL70155 code but not the
        // pinned value, so exactly one rule should speak — the narrowest, which is the profile's own claim.
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Dec, NistReferenceOru.Replace("|AL|NE|", "|AL|ER|", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(results, r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 16);
        Assert.Equal("Profile-ConstraintViolated", v.RuleName);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileValueSet)]
    public void ABindingThatLocatesItsCodeInAComponentChecksThatComponent()
    {
        // UAC-1 is bound to HL70615 {SAML, KERB} with the code in component 1, not the field. The field value as a
        // whole is never a member of the set, so checking the field rather than the component would reject the
        // valid case as well as the invalid one — which is what makes this a discriminating test.
        Assert.DoesNotContain(
            ValidateAs(Dec, NistReferenceOru + "\rUAC|SAML^Assertion^HL70615|"),
            r => r.RuleName == "Profile-CodeNotInValueSet");

        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru + "\rUAC|ZZ^Nowhere^HL70615|"),
            r => r.RuleName == "Profile-CodeNotInValueSet");
        Assert.Equal("UAC", v.Segment);
        Assert.Equal(1, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileSegmentNotSupported)]
    public void TheProfileForbidsSegmentsThePdfAloneWouldHaveCalledOptional()
    {
        // ORC is the case that justifies the whole increment: the framework PDF's bracket notation shows it as
        // "[ORC]" (optional), and only the profile's usage column reveals it is X — not supported.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace("OBR|1|MDC", "ORC|NW\rOBR|1|MDC", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-SegmentNotSupported");

        Assert.Equal("ORC", v.Segment);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void TheProfileRequiresTheMessageProfileIdentifier()
    {
        // MSH-21 was left unenforced because the framework contradicts itself — Table B.1-1 marks it O [0..1]
        // while the prose beside it says "For DEV TF, this field is required in non-ACK messages". Re-read
        // against DEV TF-2 Rev 10.0: still both, so this is the framework's standing state rather than a Rev 9.0
        // slip. The published profile settles it as R, and the reference message populates it — which is why the
        // machine-read source is the one enforced here.
        ValidationResult v = Assert.Single(
            ValidateAs(Dec, NistReferenceOru.Replace("|IHE_PCD_001^IHE PCD^1.3.6.1.4.1.19376.1.6.4.1^ISO", "|", StringComparison.Ordinal)),
            r => r.RuleName == "Profile-FieldRequired");

        Assert.Equal("MSH", v.Segment);
        Assert.Equal(21, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void AProfiledMessageReportsAnUnsupportedFieldExactlyOnce()
    {
        // MSH-8 is unsupported under both the hand-sourced PCD common layer and the profile. The profile stands
        // down the hand-sourced usage rules where it applies, so the defect is reported once rather than twice.
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Dec, NistReferenceOru.Replace("|20061215111017-0500||ORU", "|20061215111017-0500|SEC|ORU", StringComparison.Ordinal));

        ValidationResult v = Assert.Single(results, r => r.Segment == Hl7Segments.Msh && r.FieldIndex == 8);
        Assert.Equal("Profile-FieldNotSupported", v.RuleName);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void TheAlertProfilePublishersOwnReferenceMessageValidatesClean()
        => Assert.Empty(ValidateAs(Acm, NistReferenceAlert));

    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfilePositionalUsage)]
    public void TheAlertStructureIsPlacedByTheSameMatcher()
    {
        // A second, independently published structure — ALERT / ALERT_IDENTIFICATION / ALERT_OBSERVATION rather
        // than PATIENT_RESULT / ORDER_OBSERVATION — so this is the evidence the matcher generalises beyond the
        // one profile it was written against.
        IheMessageProfile profile = Assert.IsType<IheMessageProfile>(
            Assert.Single(IheMessageProfiles.FindAll(IheProfileCatalogue.PcdAcm, "ORU^R40^ORU_R40")));

        Assert.True(profile.TryPlaceSegments(
            [.. new Hl7Parser().Parse(NistReferenceAlert).OrderedSegments.Select(s => s.Id)],
            out IReadOnlyList<IheSegmentPlacement> placements,
            out _));

        Assert.Equal(
            ["MSH_PCD04", "PID_PCD", "PV1_PCD", "OBR_PCD", .. Enumerable.Repeat("OBX_PCD", 9)],
            placements.Select(p => p.SegmentRef));
    }

    #endregion
}
