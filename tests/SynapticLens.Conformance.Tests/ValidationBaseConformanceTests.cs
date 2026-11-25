using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// Core HL7 validation: MSH presence and required fields, encoding characters, data types, field length,
/// required segments, and the policies that are our own design rather than an external mandate.
/// </summary>
public class ValidationBaseConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    [Requirement(ConformanceRequirements.ValidationCleanMessageYieldsNothing)]
    public void AConformingMessageProducesNoResults()
        => Assert.Empty(Validate(CleanAdt));

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMshMissing)]
    public void AMessageWithNoMshYieldsErrorMshRequiredAndStopsThere()
    {
        IReadOnlyList<ValidationResult> results = Validate("PID|1||x");

        ValidationResult v = Assert.Single(results); // short-circuits: no other rules run
        Assert.Equal("MSH-Required", v.RuleName);
        Assert.Equal("MSH", v.Segment);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMshRequiredFields)]
    public void AMessageMissingARequiredMshFieldYieldsErrorMshRequiredNamingTheField()
    {
        // MSH-9 (message type) empty.
        IReadOnlyList<ValidationResult> results =
            Validate("MSH|^~\\&|App|Fac|R|RF|20240101120000|||MSG1|P|2.5\rPID|1||X");

        ValidationResult v = Assert.Single(results, r => r.RuleName == "MSH-Required");
        Assert.Equal(9, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMshRoutingOptionalInBase)]
    public void RoutingFieldsAreOptionalInBaseV251()
    {
        Hl7Validator baseValidator = new(new Hl7Standard(Hl7Version.V251, []));
        IReadOnlyList<ValidationResult> results = baseValidator.Validate(Parse(EmptyRoutingAdt));

        Assert.DoesNotContain(results, r => r.RuleName == "MSH-Required");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMshRoutingRequiredUnderIhe)]
    public void RoutingFieldsAreRequiredUnderIhe()
    {
        // The default validator targets v2.6 + IHE, so MSH-3..6 are R+ (required).
        int[] missing =
        [
            .. Validate(EmptyRoutingAdt)
                .Where(r => r.RuleName == "MSH-Required")
                .Select(r => r.FieldIndex!.Value)
                .OrderBy(i => i),
        ];

        Assert.Equal([3, 4, 5, 6], missing); // exactly the routing fields — MSH-8 (security) stays optional
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMsh7IsCompositeUnderV251)]
    public void Msh7CarriesADegreeOfPrecisionComponentUnderV251()
    {
        // v2.5 §2.A.77 types MSH-7 as TS = <Time (DTM)> ^ <Degree of Precision (ID)>, so the second component is
        // part of the data type, not a defect — only the first component is the timestamp.
        Hl7Validator v251 = new(new Hl7Standard(Hl7Version.V251, []));

        Assert.DoesNotContain(
            v251.Validate(new Hl7Parser().Parse(PrecisionQualifiedTimestampAdt)),
            r => r.RuleName == "TS-DataType");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMsh7IsPrimitiveUnderV26)]
    public void Msh7RejectsComponentsUnderV26()
    {
        // v2.6 §2.14.9.7 retypes MSH-7 as DTM, a primitive with no components — so the same value is malformed.
        Hl7Validator v26 = new(new Hl7Standard(Hl7Version.V26, []));

        ValidationResult v = Assert.Single(
            v26.Validate(new Hl7Parser().Parse(PrecisionQualifiedTimestampAdt)),
            r => r.RuleName == "TS-DataType");
        Assert.Equal(7, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationUnsupportedFieldsFollowTheVersion)]
    public void ProfileUnsupportedFieldsApplyOnlyWhereTheVersionDefinesTheField()
    {
        // PCD Table B.1-1 marks MSH-22..25 X, but those fields only exist from v2.6 — MSH ends at 21 in v2.5.1.
        // The same profile therefore constrains a different field set depending on the version it is applied over.
        // Fields 17-21 empty so "SendingOrg" lands on MSH-22 (sending responsible organization), the first of the
        // four fields v2.6 adds beyond v2.5.1's MSH-21.
        const string WithSendingOrg =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.6|||AL|NE||||||SendingOrg\rEVN|A28|20240101120000\rPID|1||X";
        AppliedProfile[] pcd = [new AppliedProfile(IheProfileCatalogue.PcdCommon)];

        ValidationResult v = Assert.Single(
            new Hl7Validator(new Hl7Standard(Hl7Version.V26, pcd)).Validate(new Hl7Parser().Parse(WithSendingOrg)),
            r => r.RuleName == "MSH-NotSupported");
        Assert.Equal(22, v.FieldIndex);

        // Under v2.5.1 the same position is not a field the standard defines, so the profile says nothing about it.
        Assert.DoesNotContain(
            new Hl7Validator(new Hl7Standard(Hl7Version.V251, pcd)).Validate(new Hl7Parser().Parse(WithSendingOrg)),
            r => r.RuleName == "MSH-NotSupported" && r.FieldIndex == 22);
    }

    /// <summary>
    /// A repetition separator in a field the version does not repeat is reported; in one it does, it is not.
    /// </summary>
    /// <remarks>
    /// The two silences are the substance, and both were forced by the publishers' own reference messages rather
    /// than reasoned about. `MSH-2` *is* the encoding characters, so the separator inside it is the declaration —
    /// that case alone was ten of the twelve findings a naive rule produced across the corpus. `QPD-3` carries a
    /// repetition in the PCIM query message while the table marks it non-repeating; Chapter 5 reserves sequence 3
    /// and above for user parameters governed by the Query Profile, and the table signals that by leaving the
    /// field's optionality blank.
    /// </remarks>
    [Theory]
    [InlineData("PID|1||X||Doe^Jane||19800101|F~M", "PID", 8, true)]      // administrative sex does not repeat
    [InlineData("PID|1||X~Y||Doe^Jane||19800101|F", "PID", 3, false)]     // the identifier list does
    [Requirement(ConformanceRequirements.ValidationFieldRepetition)]
    public void ARepetitionInAFieldTheVersionDoesNotRepeatYieldsWarningFieldRepetition(
        string pid, string segment, int position, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.6\rEVN|A28|20240101120000\r{pid}");

        ValidationResult[] reported =
        [
            .. results.Where(r =>
                r.RuleName == "Field-Repetition" && r.Segment == segment && r.FieldIndex == position),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Equal(Severity.Warning, v.Severity);
    }

    /// <summary>
    /// The fields that declare the delimiters are never reported for containing one.
    /// </summary>
    /// <remarks>
    /// MSH-2 is <c>^~\&amp;</c> in every conformant message ever written, so a rule without this exclusion
    /// reports every message it sees — which is exactly what it did against all eleven reference messages.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldRepetition)]
    public void TheDelimiterDeclaringFieldsAreNotReportedForContainingADelimiter()
        => Assert.DoesNotContain(
            Validate(CleanAdt),
            r => r.RuleName == "Field-Repetition" && r.Segment == "MSH" && r.FieldIndex <= 2);

    /// <summary>
    /// A field whose attribute table states no optionality is not judged on its repetition either.
    /// </summary>
    /// <remarks>
    /// `QPD-3` is the case the corpus produced: the PCIM query message repeats it, and the standard's own table
    /// leaves the field's usage blank because Chapter 5 hands its cardinality to the Query Profile. Where the
    /// table declines to constrain a field at all, reading its `RP/#` column as normative claims more than the
    /// table does.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldRepetition)]
    public void AFieldTheTableDoesNotConstrainIsNotJudgedOnItsRepetition()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||QBP^Q22|MSG1|P|2.6\r"
                    + "QPD|Q22^Find Candidates|Q1|@PID.3.1^EQ^A~@PID.3.2^EQ^B\rRCP|I"),
            r => r.RuleName == "Field-Repetition" && r.Segment == "QPD");

    /// <summary>
    /// Repeatability is read from the target's own edition, and the two genuinely disagree.
    /// </summary>
    /// <remarks>
    /// `PR1-11` (Surgeon) repeats in v2.5.1 and does not in v2.6 — one of eight fields where the editions differ,
    /// v2.6 having withdrawn it (`W`). Read from the standards rather than from the resource, so a lookup serving
    /// one edition's table for the other fails here.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, false)]
    [InlineData(Hl7Version.V26, true)]
    [Requirement(ConformanceRequirements.ValidationFieldRepetition)]
    public void RepeatabilityFollowsTheTargetsEdition(Hl7Version version, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.6\rEVN|A28|20240101120000\rPID|1||X\r"
                + "PR1|1||P1||||||||Smith^Ann~Jones^Bo");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-Repetition" && r.Segment == "PR1" && r.FieldIndex == 11));
    }

    /// <summary>
    /// A valued composite missing a component its edition marks required is reported; a complete one is not.
    /// </summary>
    /// <remarks>
    /// <c>CX.1</c> (ID Number) is required in both editions, so a <c>PID-3</c> naming an assigning authority for
    /// an identifier it never gives is a composite that looks populated and is not — the defect this rule exists
    /// for. Each repetition is judged on its own, since HL7 states component usage per value.
    /// </remarks>
    [Theory]
    [InlineData("^^^FAC^MR", true)]            // an identifier list with no identifier
    [InlineData("12345^^^FAC^MR", false)]      // the same field, complete
    [InlineData("12345^^^FAC^MR~^^^FAC2^MR", true)]  // the second repetition is the defective one
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void AValuedCompositeMissingARequiredComponentYieldsWarningComponentRequired(
        string pid3, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                + $"PID|1||{pid3}");

        ValidationResult[] reported =
        [
            .. results.Where(r =>
                r.RuleName == "Component-Required" && r.Segment == "PID" && r.FieldIndex == 3),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Contains("PID.3.1", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A message type naming no structure is reported, the component table being where that requirement lives.
    /// </summary>
    /// <remarks>
    /// <c>MSG.3</c> (Message Structure) is marked required in <em>both</em> editions' data type tables, which is
    /// the source for a question the structure-code rule had to leave open: it reports a third component that
    /// disagrees with the trigger event, and deliberately says nothing about one that is absent, because whether
    /// the standard demands it was unsourced. The component table is that source, so the absence is reported
    /// here — by the rule that reads the table stating it, rather than by widening a rule sourced elsewhere.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A28", true)]
    [InlineData("ADT^A28^ADT_A05", false)]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void AMessageTypeNamingNoStructureIsReportedForItsRequiredComponent(
        string msh9, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msh9}|MSG1|P|2.6\rEVN|A28|20240101120000\rPID|1||X");

        Assert.Equal(
            expectedReported,
            results.Any(r =>
                r.RuleName == "Component-Required"
                && r.Segment == "MSH"
                && r.FieldIndex == 9
                && r.Detail.Contains("MSH.9.3", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A field that is absent is not judged on the components it does not have.
    /// </summary>
    /// <remarks>
    /// Whether a field should have been there at all is the presence rules' subject, and reporting its parts
    /// here would name one defect once per required component the type happens to define.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void AnAbsentFieldIsNotJudgedOnItsComponents()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\r"
                    + "EVN|A28|20240101120000\rPID|1||"),
            r => r.RuleName == "Component-Required" && r.Segment == "PID" && r.FieldIndex == 3);

    /// <summary>
    /// A field carrying HL7's explicit null is not reported for the components that null does not fill.
    /// </summary>
    /// <remarks>
    /// <c>""</c> asks that a value be deleted, so the field has said something rather than omitted something —
    /// and reporting it here would describe the null as the one thing it is not, an omission.
    /// <para>
    /// <b>This has to be asserted through a type whose required component is not the first</b>, which is why it
    /// is <c>MSH-9</c> and not the <c>PID-3</c> the neighbouring cases use. A null occupies component 1, so on
    /// <c>CX</c> — whose only required component <em>is</em> the first — the rule stays silent whether the
    /// exclusion is there or not, and the test would pass against code that had never heard of explicit nulls.
    /// <c>MSG</c> requires all three, so components 2 and 3 are the ones that expose it. Found by planting.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void AFieldCarryingAnExplicitNullIsNotJudgedOnItsComponents()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||\"\"|MSG1|P|2.6\r"
                    + "EVN|A28|20240101120000\rPID|1||X"),
            r => r.RuleName == "Component-Required" && r.Segment == "MSH" && r.FieldIndex == 9);

    /// <summary>
    /// A field whose type is <c>varies</c> has no components to require, and is not reported for lacking them.
    /// </summary>
    /// <remarks>
    /// <c>OBX-5</c>'s shape is whatever <c>OBX-3</c> names, and neither edition publishes a component table for
    /// the placeholder — so this holds because the data says nothing, not because the rule carries a special
    /// case for it. Asserted anyway: the guarantee is what matters, and a later edition gaining such a table
    /// would turn this from a silence into a stream of findings against every observation.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void AFieldWhoseTypeVariesIsNotJudgedOnItsComponents()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                    + "OBX|1|CWE|150036^MDC_PRESS_BLD_ART_ABP^MDC||^^unlabelled"),
            r => r.RuleName == "Component-Required" && r.Segment == "OBX" && r.FieldIndex == 5);

    /// <summary>
    /// Which components are required is read from the target's own edition, and the two genuinely disagree.
    /// </summary>
    /// <remarks>
    /// <c>EVN-2</c> is the composite <c>TS</c> under v2.5.1, whose first component is required, and the
    /// primitive <c>DTM</c> under v2.6, which has no components at all — so one message earns a finding under
    /// one edition and nothing under the other. The same split <c>MSH-7</c> turns on, reached through a field
    /// no other rule already judges.
    /// <para>
    /// <b>The disagreement that keys this is the field's type, not the component's usage</b>, and that is worth
    /// stating because the obvious alternative does not exist. <c>TS.1</c> is the only required component the
    /// two editions differ on — required under v2.5.1, withdrawn under v2.6 — and it is unreachable: v2.6
    /// retyped every one of v2.5.1's 180 <c>TS</c> fields to <c>DTM</c>, leaving no field able to carry it.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, true)]
    [InlineData(Hl7Version.V26, false)]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void RequiredComponentsFollowTheTargetsEdition(Hl7Version version, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|^S\rPID|1||X");

        Assert.Equal(
            expectedReported,
            results.Any(r =>
                r.RuleName == "Component-Required" && r.Segment == "EVN" && r.FieldIndex == 2));
    }

    /// <summary>
    /// A field an applied profile governs is reported by the profile, and not a second time by this rule.
    /// </summary>
    /// <remarks>
    /// The profile walk descends into components already, so both rules firing would name one defect twice — and
    /// the profile's usage is the authoritative one for a message claiming it, so a profile relaxing a component
    /// HL7 marks required must win rather than be contradicted.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void AFieldAProfileGovernsIsNotReportedTwice()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Dec,
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                + "PID|1||^^^FAC^MR\rOBR|1\r"
                + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC");

        Assert.DoesNotContain(
            results,
            r => r.RuleName == "Component-Required" && r.Segment == "PID" && r.FieldIndex == 3);
    }

    /// <summary>
    /// A value that is not the number its field's type calls for is reported; a well-formed one is not.
    /// </summary>
    /// <remarks>
    /// <c>OBX-9</c> (Probability) is typed <c>NM</c>. Deliberately <em>not</em> <c>OBX-5</c>, which reads as the
    /// obvious place to test a numeric observation and cannot be: the table types it <c>varies</c>, because what
    /// it holds is whatever <c>OBX-2</c> declares — so no table-driven rule can see it at all.
    /// </remarks>
    [Theory]
    [InlineData("12O", true)]     // a letter O where a zero belongs, which is the realistic defect
    [InlineData("0.85", false)]
    [InlineData("-1.5", false)]
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void AValueThatIsNotItsDeclaredNumericTypeYieldsErrorFieldDataType(string obx9, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC|||{obx9}");

        ValidationResult[] reported =
        [
            .. results.Where(r =>
                r.RuleName == "Field-DataType" && r.Segment == "OBX" && r.FieldIndex == 9),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Equal(Severity.Error, v.Severity);
    }

    /// <summary>
    /// A date that is shaped correctly but names no real day is reported.
    /// </summary>
    /// <remarks>
    /// The case that decides how the date types are judged. <c>19850230</c> passes any pattern describing eight
    /// digits, so a shape-only check accepts a February that has no thirtieth. Judged through
    /// <c>Hl7Parser.ParseTs</c> instead, which is the same stronger claim <c>TS-DataType</c> has always made for
    /// <c>MSH-7</c>: the value has to name a real instant.
    /// </remarks>
    [Theory]
    [InlineData("19850230", true)]     // shaped like a date, but February has no 30th
    [InlineData("19851301", true)]     // nor is there a thirteenth month
    [InlineData("19850228", false)]
    [InlineData("1985", false)]        // partial precision is legitimate
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void ADateThatNamesNoRealDayIsReported(string pid7, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                + $"PID|1||X||Doe^Jane||{pid7}");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-DataType" && r.Segment == "PID" && r.FieldIndex == 7));
    }

    /// <summary>
    /// The form check reaches a component, not only a whole field.
    /// </summary>
    /// <remarks>
    /// <c>XPN.12</c> (Effective Date) is <c>DTM</c> under v2.6, so a malformed effective date inside
    /// <c>PID-5</c> is reported even though the field itself is the composite <c>XPN</c> and has no form of its
    /// own. Field scope and component scope are separate paths through the walk and only this covers the second.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void AMalformedComponentIsReportedThoughItsFieldIsComposite()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                + "PID|1||X||Doe^Jane^^^^^^^^^^not-a-date");

        ValidationResult v = Assert.Single(
            results,
            r => r.RuleName == "Field-DataType" && r.Segment == "PID" && r.FieldIndex == 5);
        Assert.Contains("PID.5.12", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// MSH-7 stays TS-DataType's alone, under both editions, which reach it by different paths.
    /// </summary>
    /// <remarks>
    /// The exclusion that is easy to half-do. Under v2.6 <c>MSH-7</c> is a bare <c>DTM</c> and the <em>field</em>
    /// path would judge it; under v2.5.1 it is the composite <c>TS</c>, so the <em>component</em> path reaches
    /// <c>MSH.7.1</c> instead. Excluding one and not the other looks correct against whichever edition you happen
    /// to test. The stronger claim is already made — and made as an Error — so a second finding would say the
    /// same thing twice.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void AMalformedMshTimestampIsReportedOnlyOnce(Hl7Version version)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            "MSH|^~\\&|App|Fac|R|RF|not-a-timestamp||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                + "PID|1||X");

        Assert.Contains(results, r => r.RuleName == "TS-DataType" && r.FieldIndex == 7);
        Assert.DoesNotContain(
            results, r => r.RuleName == "Field-DataType" && r.Segment == "MSH" && r.FieldIndex == 7);
    }

    /// <summary>
    /// A code its own table does not define is reported; a code the table states is not.
    /// </summary>
    /// <remarks>
    /// <c>MSH-15</c> (Accept Acknowledgment Type) is <c>ID</c> bound to HL7 Table 0155, whose four values are
    /// written here as literals rather than read back from the resource under test.
    /// </remarks>
    [Theory]
    [InlineData("AL", false)]
    [InlineData("NE", false)]
    [InlineData("ER", false)]
    [InlineData("SU", false)]
    [InlineData("ZZ", true)]
    [InlineData("al", true)]      // HL7 states its codes in one case, and a receiver switching on them sees two
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void AValueOutsideItsBoundTableYieldsErrorFieldCode(string msh15, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6|||{msh15}\r"
                + "EVN|A28|20240101120000\rPID|1||X");

        ValidationResult[] reported =
        [
            .. results.Where(r => r.RuleName == "Field-Code" && r.Segment == "MSH" && r.FieldIndex == 15),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Equal(Severity.Error, v.Severity);
        Assert.Contains("0155", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A code carried in a coded composite's identifier component is judged against the table bound to its field.
    /// </summary>
    /// <remarks>
    /// HL7 binds a table to the <em>field</em> while a <c>CWE</c> carries its code in component 1, so a rule
    /// reading only the field never reaches the value the table constrains. <c>ORC-29</c> (Order Type) is
    /// <c>CWE</c> bound to HL7 Table 0482, whose two values — inpatient and outpatient order — are written here
    /// as literals rather than read back from the resource under test.
    /// </remarks>
    [Theory]
    [InlineData("I", false)]
    [InlineData("O", false)]
    [InlineData("Q", true)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void ACodeInACompositeIdentifierIsJudgedAgainstItsFieldsTable(string code, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"ORC|NW||||||||||||||||||||||||||||{code}");

        ValidationResult[] reported =
        [
            .. results.Where(r => r.RuleName == "Field-Code" && r.Segment == "ORC" && r.FieldIndex == 29),
        ];
        Assert.Equal(expectedReported, reported.Length > 0);
        if (expectedReported)
        {
            Assert.Contains("0482", reported[0].Detail, StringComparison.Ordinal);
            Assert.Equal(Severity.Error, reported[0].Severity);
        }
    }

    /// <summary>
    /// A component the standard types <c>ID</c> is judged against the table bound to <em>it</em>.
    /// </summary>
    /// <remarks>
    /// The other way a code reaches component depth, and a different path from the coded composites: here the
    /// component carries its own binding rather than borrowing the field's. <c>MSH-11</c> is a <c>PT</c>, whose
    /// component 1 is <c>ID</c> against HL7 Table 0103 (Processing ID) and component 2 <c>ID</c> against Table
    /// 0207 (Processing Mode). Both tables' values are written here as literals rather than read back from the
    /// resource under test — 0103 states debugging, production and training; 0207 archive, initial load,
    /// restore and current.
    /// </remarks>
    [Theory]
    [InlineData("P", 11, false)]
    [InlineData("D", 11, false)]
    [InlineData("Z", 11, true)]
    [InlineData("P^A", 11, false)]
    [InlineData("P^T", 11, false)]
    [InlineData("P^Q", 11, true)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void AComponentTypedIdIsJudgedAgainstItsOwnTable(
        string processingId, int field, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|{processingId}|2.6\r"
                + "EVN|A28|20240101120000\rPID|1||X");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-Code" && r.Segment == "MSH" && r.FieldIndex == field));
    }

    /// <summary>
    /// A code naming a different coding system is outside the bound table's scope and is not judged against it.
    /// </summary>
    /// <remarks>
    /// v2.6 §2.A.14 states that when an HL7 table backs a coded composite, the name-of-coding-system component
    /// is written <c>HL7nnnn</c> for table <em>nnnn</em>. So component 3 says which vocabulary component 1 was
    /// drawn from: <c>HL70482</c> names this table and the code is judged, any other vocabulary means the table
    /// has nothing to say, and an absent component 3 leaves the field's own binding to speak. Judging a code
    /// drawn from another vocabulary would report conformant senders.
    /// </remarks>
    [Theory]
    [InlineData("", true)]
    [InlineData("HL70482", true)]
    [InlineData("99LOCAL", false)]
    [InlineData("LN", false)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void ACodeFromAnotherCodingSystemIsNotJudgedAgainstTheBoundTable(
        string codingSystem, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"ORC|NW||||||||||||||||||||||||||||Q^Quarterly^{codingSystem}");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-Code" && r.Segment == "ORC" && r.FieldIndex == 29));
    }

    /// <summary>
    /// A component the standard types <c>ID</c> is judged against its own bound table.
    /// </summary>
    /// <remarks>
    /// The other placement of the same requirement: <c>OBX-22</c> is <c>CNE</c> bound to Table 0725, and its
    /// third component is itself <c>ID</c> against Table 0396. This one asserts the identifier component of a
    /// <c>CNE</c>, whose values HL7 states as the two literals below.
    /// </remarks>
    [Theory]
    [InlineData("EVN", false)]
    [InlineData("INT", false)]
    [InlineData("ZZZ", true)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void ACodeInACneIdentifierIsJudgedAgainstItsFieldsTable(string code, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||9|||||||||||||||||{code}");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-Code" && r.Segment == "OBX" && r.FieldIndex == 22));
    }

    /// <summary>
    /// A universal ID type outside HL7 Table 0301 is reported; each local type the table reserves is not.
    /// </summary>
    /// <remarks>
    /// <c>MSH-3</c> is an <c>HD</c>, whose third component is <c>ID</c> against Table 0301. The table states its
    /// local types on one row, <c>L,M,N</c>, "reserved for locally defined coding schemes" — so each of the three
    /// is permitted and the row's own text is not. The values are written here as literals rather than read back
    /// from the resource under test.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, "ISO", false)]
    [InlineData(Hl7Version.V251, "M", false)]
    [InlineData(Hl7Version.V251, "ZZZ", true)]
    [InlineData(Hl7Version.V26, "ISO", false)]
    [InlineData(Hl7Version.V26, "L", false)]
    [InlineData(Hl7Version.V26, "N", false)]
    [InlineData(Hl7Version.V26, "L,M,N", true)]
    [InlineData(Hl7Version.V26, "ZZZ", true)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void AUniversalIdTypeIsJudgedAgainstTable0301(Hl7Version version, string idType, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            $"MSH|^~\\&|App^1.2.3^{idType}|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\r"
                + "EVN|A28|20240101120000\rPID|1||X");

        ValidationResult[] reported =
        [
            .. results.Where(r => r.RuleName == "Field-Code" && r.Segment == "MSH" && r.FieldIndex == 3),
        ];
        Assert.Equal(expectedReported, reported.Length > 0);
        if (expectedReported)
        {
            Assert.Contains("0301", reported[0].Detail, StringComparison.Ordinal);
            Assert.Equal(Severity.Error, reported[0].Severity);
        }
    }

    /// <summary>
    /// The observation-value walk judges form, never vocabulary.
    /// </summary>
    /// <remarks>
    /// <c>OBX-5</c> is taken apart by the same traversal as everything else, so it *could* judge a table-bound
    /// component — and must not. Under an applied profile a coded value belongs to
    /// <c>Profile-CodeNotInValueSet</c>, which holds the extended set; in base scope there is no value set, and
    /// the publishers' own reference messages name coding systems no HL7 table lists. <c>EUI-64</c> is one of
    /// them, written here because it appears in IHE's PCD-01 reference message rather than because it is
    /// convenient: a walk that judged vocabulary here would report the publisher's message.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxValueForm)]
    public void AnObservationValueIsNotJudgedOnItsVocabulary()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                    + "OBX|1|CWE|150036^MDC_PRESS_BLD_ART_ABP^MDC|1.0.0.1|A^Device^EUI-64"),
            r => r.RuleName == "Field-Code" && r.Segment == "OBX" && r.FieldIndex == 5);

    /// <summary>
    /// The delimiter exemption is MSH's alone, and covers only the two fields that declare them.
    /// </summary>
    /// <remarks>
    /// <c>MSH-1</c> and <c>MSH-2</c> carry the separators themselves — <c>MSH-2</c> is literally
    /// <c>^~\&amp;</c> — so a repetition character there is the declaration rather than a repetition. **The
    /// exemption is by segment *and* position, and both halves have to hold**: widened to either alone it would
    /// stop judging every field in position 1 or 2 of every segment, which is 120-odd fields silently unchecked
    /// for a rule whose findings are already sparse. <c>PID-1</c> is the witness — a non-repeating <c>SI</c> in
    /// the exempt position, in a segment that declares nothing — and the message text is pinned with it, since
    /// a finding nobody can read is barely a finding.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldRepetition)]
    public void TheDelimiterExemptionCoversMshsOwnTwoFieldsAndNoOthers()
    {
        ValidationResult v = Assert.Single(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\r"
                    + "PID|1~2||X\rOBR|1"),
            r => r.RuleName == "Field-Repetition");

        Assert.Equal("PID", v.Segment);
        Assert.Equal(1, v.FieldIndex);
        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Equal("PID.1 repeats, but HL7 2.6 does not define it as repeatable.", v.Detail);
    }

    /// <summary>
    /// A coded composite earns one finding for its identifier, not one per component it happens to carry.
    /// </summary>
    /// <remarks>
    /// The table binds the *field* while the code sits in component 1, so the walk carries the bound table down
    /// and judges it at that one position. **The count is the assertion**, not the presence: a guard widened to
    /// any component judges the identifier again at each one and reports the same wrong code six times over, and
    /// an "at least one finding" test cannot tell the two apart — which is exactly how this went unnoticed.
    /// <c>ORC-29</c> is <c>CWE</c> against Table 0482, and <c>Q</c> is outside it.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void ACodedCompositeIsJudgedOnceAtItsIdentifierComponent()
    {
        ValidationResult v = Assert.Single(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                    + "ORC|NW||||||||||||||||||||||||||||Q^Some order type"),
            r => r.RuleName == "Field-Code" && r.Segment == "ORC" && r.FieldIndex == 29);

        Assert.Contains("0482", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where v2.6's appendix and its chapter spell a segment group differently, the appendix governs.
    /// </summary>
    /// <remarks>
    /// Table 0391 (Segment group) is one of six where the two readings of the v2.6 standard disagree, and the
    /// only one where the disagreement is a *spelling* rather than a missing row: the appendix — the source of
    /// record for the import — prints <c>CLOCK_AND_STATS_WITH_NOTE</c> over three lines, while a chapter reading
    /// yields <c>CLOCK_AND_STATS_WITH_NOTES</c> and <c>CLOCK_AND_STATS_WITH_NOTES_ALT</c>, neither of which the
    /// appendix carries.
    /// <para>
    /// **The appendix is corroborated by a publisher other than HL7**, which is what settles it rather than the
    /// provenance file's own preference: NIST's <c>PCD-Valuesets.xml</c> export states Table 0391 independently
    /// and carries <c>CLOCK_AND_STATS_WITH_NOTE</c> and no plural, as does the PCIM <c>DEV-19</c> profile built
    /// from it. So the two chapter-only spellings are admitted by nothing any implementer publishes, and a
    /// sender using one is told so rather than quietly accepted.
    /// </para>
    /// <para>
    /// <c>CLOCK_AND_STATISTICS</c> is the control: a neighbouring value of the same table that the appendix does
    /// carry, so a rule that had simply stopped reading Table 0391 would fail this row rather than pass it.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("CLOCK_AND_STATS_WITH_NOTE", false)]
    [InlineData("CLOCK_AND_STATISTICS", false)]
    [InlineData("CLOCK_AND_STATS_WITH_NOTES", true)]
    [InlineData("CLOCK_AND_STATS_WITH_NOTES_ALT", true)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void ASegmentGroupIsJudgedAgainstTheAppendixSpelling(string group, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||QBP^Q22|MSG1|P|2.6\r"
                + "QPD|Q22^Find Candidates|Q1|@PID.3.1^EQ^A\r"
                + $"RCP|I||||||{group}");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-Code" && r.Segment == "RCP" && r.FieldIndex == 7));
    }

    /// <summary>
    /// A table whose codes are symbols judges them like any other codes.
    /// </summary>
    /// <remarks>
    /// <c>TQ2-7</c> (Cyclic Entry/Exit Indicator) is <c>ID</c> against HL7 Table 0505, which states exactly two
    /// codes and both are symbols: <c>#</c>, the last service request in a cyclic group, and <c>*</c>, the first.
    /// </remarks>
    [Theory]
    [InlineData("#", false)]
    [InlineData("*", false)]
    [InlineData("X", true)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void ASymbolCodeIsJudgedAgainstItsTable(string indicator, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"TQ2|1||||||{indicator}");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-Code" && r.Segment == "TQ2" && r.FieldIndex == 7));
    }

    /// <summary>
    /// Each edition is judged against its own table, with no fallback to the other.
    /// </summary>
    /// <remarks>
    /// <c>OBX-2</c> is <c>ID</c> bound to HL7 Table 0125, and the two editions genuinely disagree about it:
    /// v2.5.1 lists <c>TS</c> and v2.6 replaced it with <c>DTM</c>. So each value is conformant in one edition
    /// and reportable in the other, which is a claim a shared table could not satisfy in either direction.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, "TS", false)]
    [InlineData(Hl7Version.V251, "DTM", true)]
    [InlineData(Hl7Version.V26, "DTM", false)]
    [InlineData(Hl7Version.V26, "TS", true)]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void AVersionIsJudgedAgainstItsOwnTable(Hl7Version version, string valueType, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"OBX|1|{valueType}|150036^MDC_PRESS_BLD_ART_ABP^MDC||20240101120000");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-Code" && r.Segment == "OBX" && r.FieldIndex == 2));
    }

    /// <summary>
    /// Two ways of having nothing to say, each of which leaves the value unjudged rather than accepted.
    /// </summary>
    /// <remarks>
    /// <c>MSH-17</c> (Country Code) is <c>ID</c> bound to Table 0399, which the standard defers to ISO 3166
    /// rather than listing — so this build carries no values for it and absence stays "not claimed" rather than
    /// becoming "nothing is permitted". And HL7's explicit null asks for a deletion rather than naming a code.
    /// <para>
    /// The third silence — a field typed <c>IS</c>, drawing on a table the <em>site</em> defines — cannot be
    /// tested from a message, because no user-defined table is imported for such a field to resolve to. That
    /// invariant is pinned directly, by <c>Hl7DefinitionsTests.NoCarriedTableIsOneAUserDefinedFieldDrawsOn</c>.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(17, "ZZZ")]
    [InlineData(15, "\"\"")]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void AValueTheStandardDoesNotSpeakForIsNotReported(int position, string value)
    {
        string msh17 = position == 17 ? value : string.Empty;
        string msh15 = position == 15 ? value : "AL";
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6|||{msh15}|NE|{msh17}\r"
                + "EVN|A28|20240101120000\rPID|1||X");

        Assert.DoesNotContain(
            results, r => r.RuleName == "Field-Code" && r.Segment == "MSH" && r.FieldIndex == position);
    }

    /// <summary>
    /// A field an applied profile binds to a value set belongs to the profile, not to this rule.
    /// </summary>
    /// <remarks>
    /// Not a hypothetical: the PCD profiles extend Table 0125 with <c>PL</c>, and two of the publishers' own
    /// reference messages send an <c>OBX-2</c> of <c>PL</c>. Reporting them would be reporting a conformant
    /// message, and <c>Profile-CodeNotInValueSet</c> is the rule that holds the extended set.
    /// <para>
    /// The same message is validated against plain v2.6 as well, and that half is what makes this test worth
    /// having: a stand-down asserted only by its silence passes just as well when the rule cannot fire at all.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldCode)]
    public void AFieldAProfileBindsIsNotJudgedTwice()
    {
        const string Message =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                + "PID|1||X\rOBR|1\r"
                + "OBX|1|ZZ|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

        Assert.DoesNotContain(
            ValidateAs(Dec, Message),
            r => r.RuleName == "Field-Code" && r.Segment == "OBX" && r.FieldIndex == 2);
        Assert.Contains(
            ValidateAs(new Hl7Standard(Hl7Version.V26, []), Message),
            r => r.RuleName == "Field-Code" && r.Segment == "OBX" && r.FieldIndex == 2);
    }

    /// <summary>
    /// An element an applied profile types is judged by the profile, and not a second time here.
    /// </summary>
    /// <remarks>
    /// <c>Profile-DataType</c> asks exactly this question wherever a profile reaches, and the profile's own
    /// definition is the authoritative one for a message claiming it. Both firing would name one defect twice.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void AnElementAProfileTypesIsNotJudgedTwice()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Dec,
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                + "PID|1||X\rOBR|1\r"
                + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC|||12O");

        Assert.DoesNotContain(
            results, r => r.RuleName == "Field-DataType" && r.Segment == "OBX" && r.FieldIndex == 9);
    }

    /// <summary>
    /// A value carrying HL7's explicit null has no form to fail, and is not reported.
    /// </summary>
    /// <remarks>
    /// <c>""</c> asks that a value be deleted; judging it as a number would report the convention itself. The
    /// behaviour belongs to <c>Hl7PrimitiveTypes</c> and is asserted here because this rule now depends on it.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void AnExplicitNullIsNotJudgedAgainstItsType()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                    + "OBX|1|NM|150036^MDC^MDC||120|266016^MDC^MDC|||\"\""),
            r => r.RuleName == "Field-DataType" && r.Segment == "OBX" && r.FieldIndex == 9);

    /// <summary>
    /// Whether an element is judged at all follows the target's own edition.
    /// </summary>
    /// <remarks>
    /// <c>DG1-12</c> (Outlier Days) is <c>NM</c> under v2.5.1 and <b>withdrawn without a data type</b> under
    /// v2.6, so the same message earns an Error against one edition and silence against the other. A type the
    /// table does not state is not a type to judge against — the same "absence means not claimed" the length
    /// rule keeps.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, true)]
    [InlineData(Hl7Version.V26, false)]
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void WhetherAnElementIsJudgedFollowsTheTargetsEdition(Hl7Version version, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                + "PID|1||X\rDG1|1||D1|||||||||not-a-number");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-DataType" && r.Segment == "DG1" && r.FieldIndex == 12));
    }

    /// <summary>
    /// An observation value that is not the type its own OBX-2 declares is reported.
    /// </summary>
    /// <remarks>
    /// The field no table can answer for: HL7 types <c>OBX-5</c> as <c>varies</c> precisely because <c>OBX-2</c>
    /// is what says which type it carries, so the value type has to be read from the message rather than looked
    /// up. <c>12O</c> under an <c>NM</c> is the realistic defect — a letter O where a zero belongs.
    /// </remarks>
    [Theory]
    [InlineData("NM", "12O", true)]
    [InlineData("NM", "120", false)]
    [InlineData("DTM", "19850230", true)]    // shaped like a date, names no real day
    [InlineData("DTM", "20240101120000", false)]
    [InlineData("ST", "12O", false)]         // free text has no form to fail
    [InlineData("", "12O", false)]           // no value type stated, so nothing is claimed
    [InlineData("ZZZ", "12O", false)]        // a type this edition does not define is not second-guessed
    [Requirement(ConformanceRequirements.ValidationObxValueForm)]
    public void AnObservationValueIsJudgedAgainstItsOwnValueType(
        string obx2, string obx5, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"OBX|1|{obx2}|150036^MDC_PRESS_BLD_ART_ABP^MDC||{obx5}|266016^MDC_DIM_MMHG^MDC");

        ValidationResult[] reported =
        [
            .. results.Where(r => r.RuleName == "OBX-ValueForm" && r.Segment == "OBX" && r.FieldIndex == 5),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Equal(Severity.Error, v.Severity);
    }

    /// <summary>
    /// A composite value type is resolved to its components, and each is judged on its own.
    /// </summary>
    /// <remarks>
    /// <c>SN</c> (Structured Numeric) is the case that makes this worth doing: it is a normal observation value
    /// type — <c>&gt;^100</c>, <c>1^-^5</c> — and its numbers live in components 2 and 4, so a rule stopping at
    /// primitives would never look at them.
    /// <para>
    /// <b>Not <c>CWE</c>, though that is the second most common value type in the corpus.</b> All nine of its
    /// components are <c>ST</c> or <c>ID</c>, so nothing in a <c>CWE</c> is judged and a test written against one
    /// would pass with the composite path deleted. The corpus judges 21 values and every one of them is a
    /// primitive, so this path is not exercised by the reference messages at all — which is exactly why it needs
    /// a test that fails without it.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxValueForm)]
    public void ACompositeValueTypeIsResolvedToItsComponents()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + "OBX|1|SN|150036^MDC_PRESS_BLD_ART_ABP^MDC||^12O^-^20|266016^MDC_DIM_MMHG^MDC");

        ValidationResult v = Assert.Single(
            results, r => r.RuleName == "OBX-ValueForm" && r.Segment == "OBX" && r.FieldIndex == 5);
        Assert.Contains("OBX.5.2", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each repetition of an observation value is judged on its own.
    /// </summary>
    /// <remarks>
    /// <c>OBX-5</c> repeats, and HL7 states the type per value rather than per field, so a good value alongside
    /// a bad one must yield exactly one finding rather than none or two.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxValueForm)]
    public void EachObservationValueRepetitionIsJudgedOnItsOwn()
        => Assert.Single(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                    + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120~12O|266016^MDC_DIM_MMHG^MDC"),
            r => r.RuleName == "OBX-ValueForm" && r.Segment == "OBX" && r.FieldIndex == 5);

    /// <summary>
    /// Under a profile that defers OBX-5 to OBX-2, this rule still speaks — and it is the only one that does.
    /// </summary>
    /// <remarks>
    /// <b>The point of the rule, and the one place it departs from its neighbours.</b> Every imported IHE
    /// profile types <c>OBX-5</c> as <c>var</c>, a placeholder with no components. That is not a competing claim
    /// about the value, it is an explicit deferral to <c>OBX-2</c> — and <c>Profile-DataType</c> cannot fire on
    /// it, <c>var</c> being outside the judged allow-list by name. A rule standing down for a deferral would say
    /// nothing about exactly the traffic it exists for, since PCD messages are the ones carrying observations.
    /// <para>
    /// Both halves are asserted. Without the second, the test would pass on a build where the profile rule had
    /// quietly started reporting it, which is a different behaviour wearing the same green.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxValueForm)]
    public void AProfileDeferringToTheValueTypeDoesNotSilenceThisRule()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Dec,
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                + "PID|1||X\rOBR|1\r"
                + "OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||12O|266016^MDC_DIM_MMHG^MDC");

        Assert.Contains(
            results, r => r.RuleName == "OBX-ValueForm" && r.Segment == "OBX" && r.FieldIndex == 5);
        Assert.DoesNotContain(
            results, r => r.RuleName == "Profile-DataType" && r.Segment == "OBX" && r.FieldIndex == 5);
    }

    /// <summary>
    /// A profile that states a real data type for OBX-5 does silence this rule.
    /// </summary>
    /// <remarks>
    /// The other side of the deferral, and what keeps that reasoning honest rather than a blanket exemption.
    /// PCIM's <c>DEV-51</c> and <c>DEV-52</c> type one <c>OBX-5</c> placement as <c>CWE_PCD</c> — a real type,
    /// not a placeholder — so there the profile is genuinely speaking and <c>Profile-DataType</c> owns the
    /// value. The identical defect is reported against a bare v2.6 target and silent here, which is the whole
    /// distinction stated as one assertion pair.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxValueForm)]
    public void AProfileStatingARealTypeForObx5SilencesThisRule()
    {
        const string Message =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
            + "PID|1||X\rOBR|1\r"
            + "OBX|1|NM|68487^MDC_ATTR_EVT_COND^MDC||12O||||||F";

        Assert.Contains(
            ValidateAs(new Hl7Standard(Hl7Version.V26, []), Message),
            r => r.RuleName == "OBX-ValueForm" && r.Segment == "OBX" && r.FieldIndex == 5);
        Assert.DoesNotContain(
            ValidateAs(Pcim, Message),
            r => r.RuleName == "OBX-ValueForm" && r.Segment == "OBX" && r.FieldIndex == 5);
    }

    /// <summary>
    /// A required subcomponent left empty is reported, one level below the component.
    /// </summary>
    /// <remarks>
    /// <c>PID-5</c> is <c>XPN</c>, whose first component is the composite <c>FN</c>, whose own first
    /// subcomponent (Surname) is required. <c>XPN</c> itself requires nothing, so a finding here can only have
    /// come from the third level — which is what makes this fixture worth the indirection over a shallower one.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void ARequiredSubcomponentLeftEmptyIsReported()
    {
        ValidationResult v = Assert.Single(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                    + "PID|1||X||&Smith^Jane"),
            r => r.RuleName == "Component-Required" && r.Segment == "PID" && r.FieldIndex == 5);

        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Contains("PID.5.1.1", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A malformed subcomponent value is reported at the same depth.
    /// </summary>
    /// <remarks>
    /// <c>XPN.10</c> is <c>DR</c> (Date Range), whose two subcomponents are <c>DTM</c> — so the date lives a
    /// level below anything the component walk could see. The component itself is composite and therefore has
    /// no form of its own to fail, which is exactly why stopping at depth two left this unexamined.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void AMalformedSubcomponentValueIsReported()
    {
        ValidationResult v = Assert.Single(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                    + "PID|1||X||Doe^Jane^^^^^^^^not-a-date"),
            r => r.RuleName == "Field-DataType" && r.Segment == "PID" && r.FieldIndex == 5);

        Assert.Equal(Severity.Error, v.Severity);
        Assert.Contains("PID.5.10.1", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A separator inside a primitive-typed component does not make the walk invent a level below it.
    /// </summary>
    /// <remarks>
    /// <c>XPN.2</c> (Given Name) is <c>ST</c>. A message putting <c>&amp;</c> in it has written a character the
    /// type says nothing about — not a subcomponent — and a walk that split on the separator regardless would
    /// judge the halves against a table that does not exist. The guard is that a primitive resolves to no
    /// definitions, so the recursion returns before reading anything.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void APrimitiveComponentIsNotSplitIntoSubcomponents()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                    + "PID|1||X||Doe^Jane&Extra"),
            r => r.Detail.Contains("PID.5.2.", StringComparison.Ordinal));

    /// <summary>
    /// The field that declares the subcomponent separator is not reported for containing one.
    /// </summary>
    /// <remarks>
    /// <c>MSH-2</c> is literally <c>^~\&amp;</c>, so it holds every delimiter there is — and a change of walk
    /// depth is exactly the kind of change that reaches it by accident. It stays silent for the same reason it
    /// always has: the field is typed <c>ST</c>, so no walk into it ever starts. Asserted rather than assumed,
    /// because the reason is a data fact rather than a guard anyone would notice removing.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationComponentRequired)]
    public void TheDelimiterDeclaringFieldIsNotWalkedForSubcomponents()
        => Assert.DoesNotContain(
            Validate(CleanAdt),
            r => r.Segment == "MSH" && r.FieldIndex == 2);

    /// <summary>
    /// A required component of the type OBX-2 declares, left empty in OBX-5, is reported.
    /// </summary>
    /// <remarks>
    /// <c>NA</c> (Numeric Array) is the type waveforms carry their samples in, and its first value is required.
    /// The segment table types <c>OBX-5</c> as <c>varies</c>, so <c>Component-Required</c> cannot see this at
    /// all — the type has to be read from <c>OBX-2</c>, which is the whole reason for a second rule id.
    /// </remarks>
    [Theory]
    [InlineData("^1^2", true)]      // a numeric array whose first sample is missing
    [InlineData("0^1^2", false)]
    [Requirement(ConformanceRequirements.ValidationObxComponentRequired)]
    public void ARequiredComponentOfTheDeclaredValueTypeIsReported(string obx5, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                + $"OBX|1|NA|150036^MDC_PRESS_BLD_ART_ABP^MDC||{obx5}|266016^MDC_DIM_MMHG^MDC");

        ValidationResult[] reported =
        [
            .. results.Where(r =>
                r.RuleName == "OBX-ComponentRequired" && r.Segment == "OBX" && r.FieldIndex == 5),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Equal(Severity.Error, v.Severity);
        Assert.Contains("OBX.5.1", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A value type that requires nothing yields nothing, whatever the observation value omits.
    /// </summary>
    /// <remarks>
    /// <c>CWE</c> is the corpus's second most common value type and requires none of its nine components, so a
    /// fixture built to resemble the reference messages would pass against a rule that had never been written.
    /// Asserted for that reason rather than for the coverage.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxComponentRequired)]
    public void AValueTypeRequiringNothingYieldsNothing()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\rOBR|1\r"
                    + "OBX|1|CWE|150036^MDC_PRESS_BLD_ART_ABP^MDC||^^^^^only-the-fifth"),
            r => r.RuleName == "OBX-ComponentRequired");

    /// <summary>
    /// The deferral applies here too: a profile typing OBX-5 as a placeholder does not silence this rule.
    /// </summary>
    /// <remarks>
    /// Shares <c>OBX-ValueForm</c>'s stand-down exactly, and for the same reason — a profile's <c>var</c> defers
    /// to <c>OBX-2</c> rather than claiming anything, so standing down would leave the value unjudged by
    /// everything. Both halves asserted: the profile's own presence rule must stay silent, or this proves only
    /// that *something* reported.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxComponentRequired)]
    public void AProfileDeferringToTheValueTypeDoesNotSilenceTheComponentRule()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Dec,
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                + "PID|1||X\rOBR|1\r"
                + "OBX|1|NA|150036^MDC_PRESS_BLD_ART_ABP^MDC||^1^2|266016^MDC_DIM_MMHG^MDC");

        Assert.Contains(results, r => r.RuleName == "OBX-ComponentRequired" && r.FieldIndex == 5);
        Assert.DoesNotContain(
            results, r => r.RuleName == "Profile-FieldRequired" && r.Segment == "OBX" && r.FieldIndex == 5);
    }

    /// <summary>
    /// A profile stating a real type for OBX-5 silences this rule, as it does its form sibling.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxComponentRequired)]
    public void AProfileStatingARealTypeForObx5SilencesTheComponentRule()
    {
        const string Message =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
            + "PID|1||X\rOBR|1\rOBX|1|NA|68487^MDC_ATTR_EVT_COND^MDC||^1^2||||||F";

        Assert.Contains(
            ValidateAs(new Hl7Standard(Hl7Version.V26, []), Message),
            r => r.RuleName == "OBX-ComponentRequired" && r.FieldIndex == 5);
        Assert.DoesNotContain(
            ValidateAs(Pcim, Message),
            r => r.RuleName == "OBX-ComponentRequired" && r.FieldIndex == 5);
    }

    /// <summary>
    /// A time of day is judged against its own type, not against the parser the dates use.
    /// </summary>
    /// <remarks>
    /// <c>TQ1-4</c> (Explicit Time) is the one <c>TM</c>-typed element a message this build handles can carry —
    /// v2.6's other two are Materials Management, and the two <c>TM</c> components belong to <c>VH</c>, reachable
    /// only from <c>LDP-10</c>.
    /// <para>
    /// <c>1430</c> is the case that matters: <c>Hl7Parser.ParseTs</c>, which judges <c>DTM</c> and <c>DT</c>,
    /// reads it as the <em>year</em> 1430 and would accept it for entirely the wrong reason. <c>2430</c> is the
    /// other half — correctly shaped, and not a time.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("1430", false)]
    [InlineData("143045.5-0500", false)]
    [InlineData("2430", true)]     // no 24th hour
    [InlineData("1260", true)]     // no 60th minute
    [Requirement(ConformanceRequirements.ValidationFieldDataType)]
    public void ATimeIsJudgedAgainstItsOwnType(string explicitTime, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORM^O01|MSG1|P|2.6\rPID|1||X\rORC|NW\rOBR|1\r"
                + $"TQ1|1|1^once||{explicitTime}");

        Assert.Equal(
            expectedReported,
            results.Any(r => r.RuleName == "Field-DataType" && r.Segment == "TQ1" && r.FieldIndex == 4));
    }

    /// <summary>
    /// A field repeated past the bound its table states is reported; one at the bound is not.
    /// </summary>
    /// <remarks>
    /// <c>OBR-17</c> (Order Callback Phone Number) is <c>Y/2</c> — it repeats, at most twice. The bound went
    /// uncaptured until the importer learned HL7's <c>Y/n</c> spelling, which is why nothing read it before.
    /// <para>
    /// The trailing-separator case is the one that would otherwise go untested. Counting the empty repetition
    /// reports a field carrying exactly <c>max</c> values as carrying one too many, and every other fixture here
    /// passes whether that is guarded or not — found by planting, which is the only way it shows.
    /// </para>
    /// <para>
    /// <b>The reference corpus values no bounded field at all</b>, so this rule rests on these cases rather than
    /// on the publishers' messages agreeing with it.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("111^^PH~222^^PH", false)]            // exactly the bound
    [InlineData("111^^PH~222^^PH~333^^PH", true)]     // one too many
    [InlineData("111^^PH", false)]
    [InlineData("111^^PH~222^^PH~", false)]           // a trailing separator states nothing, so it is not a value
    [Requirement(ConformanceRequirements.ValidationFieldRepetitionCount)]
    public void AFieldRepeatedPastItsBoundIsReported(string obr17, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6\rPID|1||X\r"
                + $"OBR|1||||||||||||||||{obr17}");

        ValidationResult[] reported =
        [
            .. results.Where(r =>
                r.RuleName == "Field-RepetitionCount" && r.Segment == "OBR" && r.FieldIndex == 17),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Equal(Severity.Warning, v.Severity);
        Assert.Contains("at most 2", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A repeating field whose table states no bound is never reported for repeating often.
    /// </summary>
    /// <remarks>
    /// Only 35 of v2.6's 2,466 fields state one, so "no bound" is overwhelmingly the answer and must mean
    /// *repeats without a stated limit* rather than *repeats once*. <c>PID-3</c> is the ordinary case.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationFieldRepetitionCount)]
    public void ARepeatingFieldWithNoStatedBoundIsNotReported()
        => Assert.DoesNotContain(
            ValidateAs(
                new Hl7Standard(Hl7Version.V26, []),
                "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28^ADT_A05|MSG1|P|2.6\rEVN|A28|20240101120000\r"
                    + "PID|1||A^^^F^MR~B^^^F^MR~C^^^F^MR~D^^^F^MR~E^^^F^MR"),
            r => r.RuleName == "Field-RepetitionCount");

    /// <summary>
    /// A newly sourced trigger event has its structure code checked like the eleven before it.
    /// </summary>
    /// <remarks>
    /// A discharge is the everyday case that went unchecked until its structure was sourced: nothing objected
    /// to <c>ADT^A03^ADT_A01</c>, because a type absent from the map is not structure-checked at all. One case
    /// per shape rather than per entry — the six new events share the one code path, and the mappings
    /// themselves are pinned as literals in <c>MessageStructureLookupTests</c>.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A03^ADT_A01", true)]     // a discharge claiming the admit structure
    [InlineData("ADT^A03^ADT_A03", false)]
    [Requirement(ConformanceRequirements.ValidationMessageStructureCode)]
    public void ANewlySourcedTriggerEventHasItsStructureChecked(string msh9, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(Hl7Version.V26, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msh9}|MSG1|P|2.6\rEVN|A03|20240101120000\rPID|1||X");

        ValidationResult[] reported =
        [
            .. results.Where(r => r.RuleName == "MSH-MessageStructure" && r.FieldIndex == 9),
        ];
        if (!expectedReported)
        {
            Assert.Empty(reported);
            return;
        }

        ValidationResult v = Assert.Single(reported);
        Assert.Contains("ADT_A03", v.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// An id the version does not define, outside the reserved local range, is reported; one inside it is not.
    /// </summary>
    /// <remarks>
    /// A segment id is exactly three characters — the parser reads <c>line[..3]</c> — so a realistic misspelling
    /// is a wrong *three-letter* id, not an over-long one. <c>PIDD</c> would simply parse as <c>PID</c> and be
    /// perfectly valid, which is worth knowing before writing a fixture that proves nothing.
    /// <para>
    /// <c>IVC</c> is the case that proves the check reads the <em>target's</em> edition rather than any edition:
    /// v2.6 adds it with the eClaims chapter, and v2.5.1 has no such segment.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V26, "PIQ", true)]    // a misspelling — the case nothing reported before
    [InlineData(Hl7Version.V26, "ZPD", false)]   // §2.5.2 reserves Z for local use
    [InlineData(Hl7Version.V26, "NK1", false)]   // a standard segment the toolbox never names itself
    [InlineData(Hl7Version.V26, "IVC", false)]   // v2.6 defines it
    [InlineData(Hl7Version.V251, "IVC", true)]   // v2.5.1 does not
    [Requirement(ConformanceRequirements.ValidationSegmentIdIsKnownOrLocal)]
    public void AnUnknownSegmentIdOutsideTheLocalRangeYieldsWarningSegmentUnknown(
        Hl7Version version, string segmentId, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.6\rEVN|A28|20240101120000\rPID|1||X\r"
                + $"{segmentId}|1");

        ValidationResult[] unknown =
            [.. results.Where(r => r.RuleName == "Segment-Unknown" && r.Segment == segmentId)];
        if (!expectedReported)
        {
            Assert.Empty(unknown);
            return;
        }

        ValidationResult v = Assert.Single(unknown);
        Assert.Equal(Severity.Warning, v.Severity);
    }

    /// <summary>
    /// A segment an applied profile names is not reported, even where the base version does not define it.
    /// </summary>
    /// <remarks>
    /// This is not hypothetical tidiness. IHE's PCIM profiles place <c>PRT</c>, whose definition they import from
    /// an edition later than v2.6, and **both** of their published reference messages carry it — so without the
    /// stand-down this rule would report the publishers' own conformant messages. Asserted in both directions,
    /// because a stand-down that stopped working would otherwise just look like silence.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationSegmentIdIsKnownOrLocal)]
    public void ASegmentAnAppliedProfileNamesIsNotReportedThoughTheVersionLacksIt()
    {
        const string WithPrt =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
                + "PID|||X\rPRT|1\rOBR|1\rOBX|1|NM|150456^MDC_PULS_OXIM_SAT_O2^MDC|1.0.0.1|98";

        Assert.DoesNotContain(
            ValidateAs(new Hl7Standard(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdPcim)]), WithPrt),
            r => r.RuleName == "Segment-Unknown");

        // With no profile to name it, v2.6 genuinely does not define PRT, and saying so is the honest answer.
        Assert.Contains(
            ValidateAs(new Hl7Standard(Hl7Version.V26, []), WithPrt),
            r => r.RuleName == "Segment-Unknown" && r.Segment == "PRT");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationEncodingChars)]
    public void NonStandardEncodingCharactersAreAllowedButWarned()
    {
        IReadOnlyList<ValidationResult> results = Validate(
            "MSH|^~\\#|App|Fac|R|RF|20240101120000||ADT^A28|MSG1|P|2.5\rEVN|A28|20240101120000\rPID|1||X");

        ValidationResult v = Assert.Single(results, r => r.RuleName == "Encoding-Chars");
        Assert.Equal(Severity.Warning, v.Severity); // allowed, not rejected
        Assert.Equal(2, v.FieldIndex);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationTsDataType)]
    public void AnInvalidTimestampInMsh7YieldsErrorTsDataType()
    {
        IReadOnlyList<ValidationResult> results = Validate(
            "MSH|^~\\&|App|Fac|R|RF|NOTADATE||ADT^A28|MSG1|P|2.5\rEVN|A28|20240101120000\rPID|1||X");

        ValidationResult v = Assert.Single(results, r => r.RuleName == "TS-DataType");
        Assert.Equal(7, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);
    }

    /// <summary>
    /// A field longer than its own version's stated maximum yields a Warning naming that maximum.
    /// </summary>
    /// <remarks>
    /// The two editions disagree about MSH-10 — 20 characters in v2.5.1, 199 in v2.6 — and that disagreement is
    /// the assertion. A 21-character control id is over-length under one target and perfectly legal under the
    /// other, so a rule reading the wrong edition's table fails here in whichever direction it is wrong.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, 21, true)]
    [InlineData(Hl7Version.V26, 21, false)]  // v2.6 widened MSH-10 to 199; the old rule reported this
    [InlineData(Hl7Version.V26, 200, true)]
    [Requirement(ConformanceRequirements.ValidationFieldLength)]
    public void AFieldLongerThanItsVersionsMaximumYieldsWarningFieldLength(
        Hl7Version version, int controlIdLength, bool expectedReported)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            new Hl7Standard(version, []),
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A28|{new string('1', controlIdLength)}|P|2.5\r"
                + "EVN|A28|20240101120000\rPID|1||X");

        ValidationResult[] lengths = [.. results.Where(r => r.RuleName == "Field-Length" && r.FieldIndex == 10)];
        if (!expectedReported)
        {
            Assert.Empty(lengths);
            return;
        }

        ValidationResult v = Assert.Single(lengths);
        Assert.Equal(Severity.Warning, v.Severity);
    }

    [Theory] // the published required-segment matrix
    [InlineData("ADT^A01", "EVN|A01\rPID|1||X", "PV1")]
    [InlineData("ADT^A28", "PID|1||X\rPV1||N", "EVN")]
    // ADT_A05's PV1 is unbracketed in v2.5.1 §3.3.28 and §3.3.31: required even where no visit is described.
    [InlineData("ADT^A28", "EVN|A28\rPID|1||X", "PV1")]
    [InlineData("ADT^A31", "EVN|A31\rPID|1||X", "PV1")]
    [InlineData("ADT^A40", "EVN|A40\rPID|1||X", "MRG")]
    // v2.5.1 §3.3.2, §3.3.3, §3.3.11 and §3.3.13: transfer, discharge and the two cancellations all carry an
    // unbracketed PV1, and §3.3.47's identifier change an unbracketed MRG.
    [InlineData("ADT^A02", "EVN|A02\rPID|1||X", "PV1")]
    [InlineData("ADT^A03", "EVN|A03\rPID|1||X", "PV1")]
    [InlineData("ADT^A11", "EVN|A11\rPID|1||X", "PV1")]
    [InlineData("ADT^A13", "EVN|A13\rPID|1||X", "PV1")]
    [InlineData("ADT^A47", "EVN|A47\rPID|1||X", "MRG")]
    [InlineData("ORM^O01", "PID|1||X\rORC|1", "OBR")]
    [InlineData("ORU^R01", "PID|1||X\rOBR|1", "OBX")]
    [InlineData("MDM^T02", "PID|1||X\rTXA|1", "OBX")]
    [InlineData("QBP^Q22", "QPD|Q22", "RCP")]
    // The fully qualified form of the same type. The map is keyed CODE^EVENT, so a message naming its structure
    // — the more conformant message — went unchecked entirely until MSH-9 was read component-wise.
    [InlineData("ADT^A01^ADT_A01", "PID|1||X\rPV1|1|I", "EVN")]
    // An acknowledgement is the second instance, and the one our own AckBuilder emits: it answers with
    // ACK^<trigger>^ACK, whose CODE^EVENT is ACK^R01 and whose entry is keyed by the message code alone.
    [InlineData("ACK^R01^ACK", "", "MSA")]
    [Requirement(ConformanceRequirements.ValidationRequiredSegment)]
    public void AKnownTypeMissingAnExpectedSegmentYieldsErrorRequiredSegment(
        string msgType, string body, string missingSegment)
    {
        IReadOnlyList<ValidationResult> results =
            Validate($"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.5\r{body}");

        ValidationResult v = Assert.Single(
            results, r => r.RuleName == "Required-Segment" && r.Segment == missingSegment);
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Theory]
    [InlineData("ADT^A24")] // v2.5.1 §3.3.24 — "the first PID segment needs to be linked to the second PID segment"
    [InlineData("ADT^A37")] // §3.3.37 — the same two patients, unlinked
    [Requirement(ConformanceRequirements.ValidationRequiredSegment)]
    public void AMessageLinkingTwoPatientsNeedsTwoPatientSegments(string msgType)
    {
        // Presence is not enough where a structure names a segment twice: an A24 with one PID has a PID, and still
        // has nothing to link it to. One finding, and it says how many were wanted.
        string one = $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.5\rEVN||20240101120000\rPID|1||X";

        ValidationResult v = Assert.Single(Validate(one), r => r.RuleName == "Required-Segment");
        Assert.Equal("PID", v.Segment);
        Assert.Equal(Severity.Error, v.Severity);
        Assert.Contains("2 PID segments", v.Detail, StringComparison.Ordinal);

        Assert.DoesNotContain(Validate(one + "\rPID|2||Y"), r => r.RuleName == "Required-Segment");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationRequiredSegment)]
    public void AQualifiedTypeIsStillSegmentCheckedUnderNonStandardEncodingCharacters()
    {
        // The theory above reduces CODE^EVENT with the catalogue separator, which is right for every message that
        // uses the recommended encoding characters — so it passes whether or not the validator reads MSH-2. This
        // is the case that separates them: MSH-2 declares '#', so a literal '^' finds no components at all and
        // the message goes unchecked.
        IReadOnlyList<ValidationResult> results =
            Validate("MSH|#~\\&|App|Fac|R|RF|20240101120000||ADT#A01#ADT_A01|MSG1|P|2.5\rPID|1||X\rPV1|1|I");

        ValidationResult v = Assert.Single(
            results, r => r.RuleName == "Required-Segment" && r.Segment == "EVN");
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMessageStructureCode)]
    public void AStructureCodeContradictingTheTriggerEventYieldsErrorMshMessageStructure()
    {
        // A04 is carried by ADT_A01 (v2.5 §3.3.4), so ADT_A04 names a structure that does not exist. This is the
        // case a mechanical CODE_EVENT rule would call correct.
        IReadOnlyList<ValidationResult> results = Validate(
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A04^ADT_A04|MSG1|P|2.5\rEVN|A04|20240101120000\rPID|1||X\rPV1|1|I");

        ValidationResult v = Assert.Single(results, r => r.RuleName == "MSH-MessageStructure");
        Assert.Equal(Severity.Error, v.Severity);
        Assert.Equal("MSH", v.Segment);
        Assert.Equal(9, v.FieldIndex);
        Assert.Contains("ADT_A01", v.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ADT^A01^ADT_A01")]
    [InlineData("ADT^A04^ADT_A01")] // a different trigger event carried by the same structure
    [InlineData("adt^a04^adt_a01")] // the comparison is case-insensitive, as elsewhere in the validator
    [InlineData("ADT^A04")]         // absent: whether v2.5 requires it is unsourced, so it is not claimed
    [InlineData("ADT^A04^")]        // present but empty is the same non-claim
    // The five sourced from v2.5.1 once the full standard was available. A28 and A31 share ADT_A05, the same
    // many-to-one relationship A01/A04/A08 have with ADT_A01, and Q22/Q23 share QBP_Q21.
    [InlineData("ADT^A28^ADT_A05")] // §3.3.28
    [InlineData("ADT^A31^ADT_A05")] // §3.3.31
    [InlineData("ADT^A40^ADT_A39")] // §3.3.40
    [InlineData("QBP^Q22^QBP_Q21")] // §3.3.57 — Chapter 3, not Chapter 5, which is where this was first sought
    [InlineData("QBP^Q23^QBP_Q21")] // §3.3.58
    [Requirement(ConformanceRequirements.ValidationMessageStructureCode)]
    public void AStructureCodeAgreeingWithTheTriggerEventYieldsNothing(string msgType)
    {
        // The segment body is incidental to this rule and deliberately not varied per row — the assertion names
        // only MSH-MessageStructure, so a body that does not suit the type raises Required-Segment and is
        // ignored here rather than confusing what is being claimed.
        IReadOnlyList<ValidationResult> results = Validate(
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.5\rEVN|A04|20240101120000\rPID|1||X\rPV1|1|I");

        Assert.DoesNotContain(results, r => r.RuleName == "MSH-MessageStructure");
    }

    /// <summary>
    /// Each newly sourced entry rejects the spelling a map-less rule would have accepted.
    /// </summary>
    /// <remarks>
    /// The agreeing theory above cannot show this on its own: an entry typo'd into the map would make the
    /// agreeing row pass against the typo. These rows name the *mechanically derived* structure — the message
    /// code and trigger event glued with an underscore — which is exactly what a rule without a map produces,
    /// and which is wrong for every one of the five. <c>ADT^A28^ADT_A39</c> is the sharper case: `ADT_A39` is a
    /// real structure, just A40's rather than A28's, so it cannot be rejected merely for being unknown.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A28^ADT_A28", "ADT_A05")]
    [InlineData("ADT^A31^ADT_A31", "ADT_A05")]
    [InlineData("ADT^A40^ADT_A40", "ADT_A39")]
    [InlineData("QBP^Q22^QBP_Q22", "QBP_Q21")]
    [InlineData("QBP^Q23^QBP_Q23", "QBP_Q21")]
    [InlineData("ADT^A28^ADT_A39", "ADT_A05")] // a real structure, belonging to another trigger
    [Requirement(ConformanceRequirements.ValidationMessageStructureCode)]
    public void ANewlySourcedTypeRejectsAStructureCodeThatIsNotItsOwn(string msgType, string expected)
    {
        IReadOnlyList<ValidationResult> results = Validate(
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.5\rEVN|A28|20240101120000\rPID|1||X");

        ValidationResult v = Assert.Single(results, r => r.RuleName == "MSH-MessageStructure");
        Assert.Equal(Severity.Error, v.Severity);
        Assert.Equal(9, v.FieldIndex);
        // Naming the structure the message *should* have carried is what makes the finding actionable.
        Assert.Contains(expected, v.Detail, StringComparison.Ordinal);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationMessageStructureCode)]
    public void AnUnknownMessageTypeIsNotCheckedForItsStructureCode()
    {
        // Same policy the required-segment rule takes: a type we hold no structure for is not second-guessed.
        IReadOnlyList<ValidationResult> results =
            Validate("MSH|^~\\&|App|Fac|R|RF|20240101120000||XYZ^Z99^ANYTHING|MSG1|P|2.5\rPID|1||X");

        Assert.DoesNotContain(results, r => r.RuleName == "MSH-MessageStructure");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationEncodingChars)]
    public void TheStructureCodeIsReadWithTheMessagesOwnComponentSeparator()
    {
        // MSH-2 declares '#' as the component separator, so MSH-9's components are separated by '#'. Splitting on
        // a literal '^' would read the whole field as one component and find no structure code to check.
        IReadOnlyList<ValidationResult> results = Validate(
            "MSH|#~\\&|App|Fac|R|RF|20240101120000||ADT#A04#ADT_A04|MSG1|P|2.5\rEVN|A04|20240101120000\rPID|1||X\rPV1|1|I");

        ValidationResult v = Assert.Single(results, r => r.RuleName == "MSH-MessageStructure");
        Assert.Equal(Severity.Error, v.Severity);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationUnknownTypeNotSegmentChecked)]
    public void AnUnknownMessageTypeIsNotCheckedForRequiredSegments()
    {
        IReadOnlyList<ValidationResult> results =
            Validate("MSH|^~\\&|App|Fac|R|RF|20240101120000||XYZ^Z99|MSG1|P|2.5\rPID|1||X");

        Assert.DoesNotContain(results, r => r.RuleName == "Required-Segment");
    }

    #endregion
}
