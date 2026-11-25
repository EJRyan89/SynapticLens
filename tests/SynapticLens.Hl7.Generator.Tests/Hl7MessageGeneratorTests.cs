using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// The generator is the inverse of the validator: whatever the validator requires for a message type, the
/// generator emits. These pin that relationship rather than the generator's internals.
/// </summary>
public class Hl7MessageGeneratorTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A spec of <paramref name="msgType"/> for <paramref name="standard"/> with every demographic populated.
    /// </summary>
    /// <remarks>
    /// The values are ordinary ones a user would type, not ones chosen to slip past a rule: the point of the
    /// tests that build on this is that filling the form in the obvious way produces a conformant message.
    /// </remarks>
    private static GenerationSpec WithDemographics(string msgType, Hl7Standard standard)
        => new()
        {
            MsgType = msgType,
            Standard = standard,
            PatientBirthDate = new DateOnly(1980, 1, 1),
            PatientSex = AdministrativeSex.Female,
            PatientStreet = "12 Elm St",
            PatientCity = "Springfield",
            PatientState = "IL",
            PatientPostalCode = "62704",
            PatientPhone = "5551234",
        };

    #endregion

    #region Public Interface

    /// <summary>
    /// Every message type with a known structure — so adding one to the shared map automatically extends these
    /// guarantees to it, rather than the list silently going stale here.
    /// </summary>
    /// <remarks>
    /// <see cref="TheoryData{T}"/> rather than <c>IEnumerable&lt;object[]&gt;</c>: the untyped form makes the
    /// row shape a runtime concern, so a source and a test signature that disagree fail during the run instead
    /// of at compile time. Enforced by <c>xUnit1042</c>.
    /// </remarks>
    public static TheoryData<string> KnownTypes()
        => new([.. Hl7MessageStructures.GeneratableTypes]);

    #endregion

    #region Test Methods

    [Theory]
    [MemberData(nameof(KnownTypes))]
    public void AGeneratedMessageValidatesCleanAgainstTheStandardItWasGeneratedFor(string msgType)
    {
        // ITI common raises MSH-3..6 (routing) to R+ — so this only passes if the generator populates them.
        // That's the point: generated output must satisfy our own validator.
        IReadOnlyList<ParsedMessage> generated = _generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType }).Messages;

        ParsedMessage msg = Assert.Single(generated);
        Assert.Empty(new Hl7Validator(Targets.ItiCommonV26).Validate(msg));
    }

    [Theory]
    [MemberData(nameof(KnownTypes))]
    public void AGeneratedMessageValidatesCleanUnderThePcdCommonProfile(string msgType)
    {
        // Same invariant, different profile: PCD requires the acknowledgement fields MSH-15/16 and forbids the
        // fields it marks not-supported. Generating *for* a profile must not produce output that violates it.
        Hl7Standard pcd = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);
        IReadOnlyList<ParsedMessage> generated =
            _generator.Generate(new GenerationSpec { MsgType = msgType, Standard = pcd }).Messages;

        ParsedMessage msg = Assert.Single(generated);
        Assert.Empty(new Hl7Validator(pcd).Validate(msg));
    }

    [Fact]
    public void AGeneratedV26MessageDeclaresV26AndValidatesCleanWithOrWithoutPcd()
    {
        // Covers the wire value end to end: VersionWireValue feeds MSH-12, and its switch throws on a version it
        // does not know — so a version added to the enum but not to the switch fails here rather than in the app.
        Hl7Standard v26 = new(Hl7Version.V26, []);
        ParsedMessage plain = Assert.Single(
            _generator.Generate(new GenerationSpec { MsgType = "ADT^A01", Standard = v26 }).Messages);

        Assert.Equal("2.6", plain.Segment(Hl7Segments.Msh)![12]);
        Assert.Empty(new Hl7Validator(v26).Validate(plain));

        // And with the PCD layer over v2.6, where MSH-22..25 become real fields the profile forbids.
        Hl7Standard v26Pcd = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);
        ParsedMessage profiled = Assert.Single(
            _generator.Generate(new GenerationSpec { MsgType = "ADT^A01", Standard = v26Pcd }).Messages);

        Assert.Empty(new Hl7Validator(v26Pcd).Validate(profiled));
    }

    [Theory]
    [InlineData("ADT^A01", "ADT^A01^ADT_A01")]
    [InlineData("ADT^A04", "ADT^A04^ADT_A01")] // the structure is not the key with an underscore
    [InlineData("ORU^R01", "ORU^R01^ORU_R01")]
    // Sourced from v2.5.1, and each the same point again: neither is the key with an underscore, and both
    // share their structure with another trigger.
    [InlineData("ADT^A40", "ADT^A40^ADT_A39")]
    [InlineData("QBP^Q22", "QBP^Q22^QBP_Q21")]
    public void AGeneratedMessageNamesItsStructureWhereOneIsSourced(string msgType, string expectedMsh9)
    {
        Hl7Standard baseTarget = new(Hl7Version.V251, []);
        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { MsgType = msgType, Standard = baseTarget }).Messages);

        Assert.Equal(expectedMsh9, msg.Segment(Hl7Segments.Msh)![9]);
        // The loop that matters: what the generator emits is what the validator accepts, so a structure code it
        // invented would fail here rather than shipping.
        Assert.Empty(new Hl7Validator(baseTarget).Validate(msg));
    }

    [Fact]
    public void AGeneratedObservationResultValidatesCleanUnderDec()
    {
        // Deliberately not a theory over every known type: DEC defines exactly *one* message type (PCD-01 is an
        // ORU^R01), so generating an ADT "for DEC" is incoherent by construction rather than a gap to cover.
        Hl7Standard dec = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);
        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { MsgType = Hl7MessageTypes.OruR01, Standard = dec }).Messages);

        Assert.Equal("ORU^R01^ORU_R01", msg.Segment(Hl7Segments.Msh)![9]);
        // The observation is placed in the device containment tree, so the generated message exercises the
        // OBX-4 rules rather than sidestepping them by leaving the conditional field empty.
        Assert.Equal("1.0.0.1", msg.Segment(Hl7Segments.Obx)![4]);
        Assert.Empty(new Hl7Validator(dec).Validate(msg));
    }

    /// <summary>
    /// A generated Report Alert carries an actual alert, not just the segments conformance strictly demands.
    /// </summary>
    /// <remarks>
    /// Nothing else pins this. ACM's published profile marks every group inside its required <c>ALERT</c> group
    /// optional, so its position-independent required set is MSH alone — an alert with no patient, no order and
    /// no observation would pass the validator, the exhaustive offering oracle, and the hand-map-superset guard
    /// alike, while being worthless to send. The structure entry is a deliberate choice about usefulness, so it
    /// takes a test that asserts usefulness.
    /// </remarks>
    [Fact]
    public void AGeneratedReportAlertCarriesTheAlertItself()
    {
        Hl7Standard acm = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdAcm)]);

        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { MsgType = "ORU^R40", Standard = acm }).Messages);

        // The qualified form, which ACM pins MSH-9 to and which `isReportAlert` matches on — a bare ORU^R40
        // would be accepted by neither.
        Assert.Equal("ORU^R40^ORU_R40", msg.Segment(Hl7Segments.Msh)![9]);
        Assert.NotNull(msg.Segment(Hl7Segments.Pid));
        Assert.NotNull(msg.Segment(Hl7Segments.Obr));
        Assert.NotNull(msg.Segment(Hl7Segments.Obx));
        // ACM marks MSH-21 required, and its OID is its own rather than DEC's.
        Assert.Contains("1.3.6.1.4.1.19376.1.6.4.4", msg.Segment(Hl7Segments.Msh)![21], StringComparison.Ordinal);
        Assert.Empty(new Hl7Validator(acm).Validate(msg));
    }

    /// <summary>
    /// Under a device profile, the order names the service DEV TF-2 gives for its transaction.
    /// </summary>
    /// <remarks>
    /// OBR-4 is required by both imported profiles and bound to no value set, so no rule can tell a sourced service
    /// from a lab order borrowed from another domain — which is how a generated PCD-01 came to report a complete
    /// blood count. The values are written out rather than read from the generator. DEC's is the SNOMED CT term
    /// DEV TF-2 §B.7 lists for a standing monitoring order and its Appendix E.1 PCD-01 example carries; ACM's is
    /// the code §B.7.1 states a Report Alert identifies its content with. The validator reads an MDC-coded OBR-4
    /// against the nomenclature, so the clean verdict also holds ACM's code to a real term.
    /// </remarks>
    [Theory]
    [InlineData(IheProfileCatalogue.PcdDec, Hl7MessageTypes.OruR01, "182777000^monitoring of patient^SCT")]
    [InlineData(IheProfileCatalogue.PcdAcm, Hl7MessageTypes.OruR40, "196616^MDC_EVT_ALARM^MDC")]
    public void UnderADeviceProfileTheOrderNamesTheServiceTheFrameworkGivesForItsTransaction(
        string profileId, string msgType, string expected)
    {
        Hl7Standard standard = new(Hl7Version.V26, [new AppliedProfile(profileId)]);

        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { MsgType = msgType, Standard = standard }).Messages);

        Assert.Equal(expected, msg.Segment(Hl7Segments.Obr)![4]);
        Assert.Empty(new Hl7Validator(standard).Validate(msg));
    }

    /// <summary>
    /// Outside PCD the order keeps its generic service, so the device vocabulary does not leak into plain HL7.
    /// </summary>
    [Fact]
    public void OutsideADeviceProfileTheOrderKeepsItsGenericService()
    {
        Hl7Standard baseTarget = new(Hl7Version.V26, []);

        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { MsgType = Hl7MessageTypes.OruR01, Standard = baseTarget }).Messages);

        Assert.Equal("CBC^Complete Blood Count", msg.Segment(Hl7Segments.Obr)![4]);
    }

    [Fact]
    public void AGeneratedNonObservationMessageIsRejectedUnderDec()
    {
        // The other half of the same point: DEC constrains the message type, so a message it does not define must
        // fail rather than be quietly accepted or silently relabelled.
        //
        // The generator refuses rather than emitting a message for the validator to complain about: refusing is the
        // same answer an unknown type gets, and it holds for every route in rather than only for a caller that
        // checks first.
        Hl7Standard dec = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

        GenerationRefusedException thrown = Assert.Throws<GenerationRefusedException>(
            () => _generator.Generate(new GenerationSpec { MsgType = "ADT^A01", Standard = dec }));

        Assert.Contains("ORU^R01", thrown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(KnownTypes))]
    public void AGeneratedMessageCarriesEverySegmentTheValidatorRequiresForItsType(string msgType)
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType }).Messages);

        Assert.NotNull(msg.Segment(Hl7Segments.Msh));
        foreach (IGrouping<string, string> required in Hl7MessageStructures.RequiredSegments(msgType)!.GroupBy(s => s))
        {
            // Counted, not merely present: a structure naming a segment twice wants two of them.
            Assert.Equal(required.Count(), msg.Segments.GetValueOrDefault(required.Key)?.Count ?? 0);
        }
    }

    /// <summary>
    /// A link or unlink carries two patient segments for the one patient, told apart by identifier.
    /// </summary>
    /// <remarks>
    /// v2.5.1 §3.3.24: the A24 links "the first PID segment … to the second PID segment", and "both patient
    /// identifiers identify the same patient". So the two PIDs share the name and differ in PID-3 — identical
    /// segments would link a record to itself — and IHE PAM [ITI-30] requires exactly two. Literals, as elsewhere.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A24")]
    [InlineData("ADT^A37")]
    public void ALinkCarriesTheSamePatientUnderTwoIdentifiers(string msgType)
    {
        string[] pids =
        [
            .. Assert.Single(_generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType }).Messages)
                .Raw.Split('\r', StringSplitOptions.RemoveEmptyEntries)
                .Where(l => l.StartsWith(Hl7Segments.Pid, StringComparison.Ordinal)),
        ];

        Assert.Equal(["PID|1||MRN0001^^^MRN||Doe^Jane^^^^^L", "PID|2||MRN0001LINKED^^^MRN||Doe^Jane^^^^^L"], pids);
    }

    /// <summary>
    /// A discharge says when the patient was discharged.
    /// </summary>
    /// <remarks>
    /// v2.5.1 §3.3.3: an A03 "signals that the patient's status has changed to 'discharged' and that a discharge
    /// date has been recorded", which PV1-45 carries. The admission it ends keeps its time in PV1-44.
    /// </remarks>
    [Fact]
    public void ADischargeCarriesItsDischargeTime()
    {
        DateTimeOffset start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        ParsedMessage discharge = Assert.Single(_generator.Generate(
            new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "ADT^A03", StartAt = start }).Messages);

        Assert.Equal("20260101120000", discharge.Field(Hl7Segments.Pv1, 45));
        Assert.Empty(Assert.Single(_generator.Generate(
            new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "ADT^A01", StartAt = start }).Messages).Field(Hl7Segments.Pv1, 45));
    }

    [Fact]
    public void GeneratedMessagesAreDistinctAndSpacedSoTheSimulatorCanReplayThem()
    {
        IReadOnlyList<ParsedMessage> generated = _generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.OruR01,
            Count = 3,
            IntervalMs = 5000,
            StartAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero),
        }).Messages;

        Assert.Equal(3, generated.Count);

        // Distinct control ids (MSH-10) — an ACK correlates on this, so duplicates would be indistinguishable.
        string[] controlIds = [.. generated.Select(m => m.Segment(Hl7Segments.Msh)![10])];
        Assert.Equal(controlIds.Length, controlIds.Distinct(StringComparer.Ordinal).Count());

        // MSH-7 advances by the interval, so timestamp-delta replay has real gaps to reproduce.
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), generated[0].StartTime);
        Assert.Equal(TimeSpan.FromSeconds(5), generated[1].StartTime - generated[0].StartTime);
        Assert.Equal(TimeSpan.FromSeconds(5), generated[2].StartTime - generated[1].StartTime);
    }

    [Fact]
    public void GeneratedFieldsCarryTheSpecsValues()
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.AdtA01,
            SendingApplication = "SendApp",
            SendingFacility = "SendFac",
            ReceivingApplication = "RecvApp",
            ReceivingFacility = "RecvFac",
            PatientId = "MRN42",
            PatientFamilyName = "Bloggs",
            PatientGivenName = "Joe",
        }).Messages);

        string[] msh = msg.Segment(Hl7Segments.Msh)!;
        Assert.Equal("SendApp", msh[3]);
        Assert.Equal("SendFac", msh[4]);
        Assert.Equal("RecvApp", msh[5]);
        Assert.Equal("RecvFac", msh[6]);
        // The spec names the type; the message carries it fully qualified, because MSH-9 states the structure a
        // trigger event is carried by wherever we have sourced it. AGeneratedMessageNamesItsStructureWhereOneIsSourced
        // covers that on its own — asserted here as a prefix so this test stays about the spec's values.
        Assert.StartsWith("ADT^A01", msg.MsgType, StringComparison.Ordinal);
        Assert.Contains("MRN42", msg.Segment(Hl7Segments.Pid)![3], StringComparison.Ordinal);
        Assert.Contains("Bloggs", msg.Segment(Hl7Segments.Pid)![5], StringComparison.Ordinal);
    }

    [Fact]
    public void DemographicsLandInTheirPidFields()
    {
        ParsedMessage msg = Assert.Single(
            _generator.Generate(WithDemographics(Hl7MessageTypes.AdtA01, Targets.ItiCommonV26)).Messages);

        string[] pid = msg.Segment(Hl7Segments.Pid)!;
        // Independent literals, not the generator's own constants: these are what the composites must look like
        // on the wire, and a test reading the constant back would agree with any shape at all.
        Assert.Equal("19800101", pid[7]);
        Assert.Equal("F", pid[8]);
        Assert.Equal("12 Elm St^^Springfield^IL^62704", pid[11]);
        // The number sits in the local-number component, with the use code and equipment type stated and the
        // first component left alone — the shape the PCD profiles admit. See BuildHomePhone.
        Assert.Equal("^PRN^PH^^^^5551234", pid[13]);
    }

    /// <summary>
    /// The whole point of the typed demographics: filling them in the obvious way stays conformant.
    /// </summary>
    /// <remarks>
    /// The theories above generate from spec <em>defaults</em>, so every field no test populates is a field no
    /// test checks — which is how a phone number written into XTN.1 would have shipped. The PCD profiles mark
    /// that component not supported and its neighbours required, so the naive one-value form fails here with
    /// <c>Profile-FieldNotSupported</c> and two <c>Profile-FieldRequired</c>. Verified by planting it.
    /// </remarks>
    [Theory]
    [MemberData(nameof(KnownTypes))]
    public void AGeneratedMessageWithDemographicsValidatesCleanAgainstTheStandardItWasGeneratedFor(string msgType)
    {
        ParsedMessage plain = Assert.Single(
            _generator.Generate(WithDemographics(msgType, Targets.ItiCommonV26)).Messages);
        Assert.Empty(new Hl7Validator(Targets.ItiCommonV26).Validate(plain));

        Hl7Standard pcd = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);
        ParsedMessage profiled = Assert.Single(_generator.Generate(WithDemographics(msgType, pcd)).Messages);
        Assert.Empty(new Hl7Validator(pcd).Validate(profiled));
    }

    /// <summary>
    /// And under the two profiles that actually type PID-13 as <c>XTN_PCD</c> and PID-7 as <c>DTM</c>.
    /// </summary>
    /// <remarks>
    /// PcdCommon above constrains the acknowledgement fields but publishes no PID of its own, so it cannot
    /// report a malformed one. DEC and ACM are where the component usages and the date format live.
    /// </remarks>
    [Theory]
    [InlineData(IheProfileCatalogue.PcdDec, Hl7MessageTypes.OruR01)]
    [InlineData(IheProfileCatalogue.PcdAcm, Hl7MessageTypes.OruR40)]
    public void AGeneratedMessageWithDemographicsValidatesCleanUnderTheDeviceProfiles(
        string profileId, string msgType)
    {
        Hl7Standard standard = new(Hl7Version.V26, [new AppliedProfile(profileId)]);

        ParsedMessage msg = Assert.Single(_generator.Generate(WithDemographics(msgType, standard)).Messages);

        Assert.Equal("19800101", msg.Segment(Hl7Segments.Pid)![7]);
        Assert.Empty(new Hl7Validator(standard).Validate(msg));
    }

    /// <summary>
    /// A spec naming no demographics encodes exactly the PID it always did.
    /// </summary>
    /// <remarks>
    /// The demographics reach PID-13, and the encoder joins every element it is handed — so without trimming
    /// the trailing empties, adding these fields would append eight separators to every PID ever generated.
    /// Semantically identical, and a visible change to output nobody asked to change.
    /// </remarks>
    [Fact]
    public void DemographicsLeftUnsetLeaveThePidWhereItWas()
    {
        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.AdtA01 }).Messages);

        string pid = Assert.Single(
            msg.Raw.Split('\r', StringSplitOptions.RemoveEmptyEntries),
            line => line.StartsWith(Hl7Segments.Pid, StringComparison.Ordinal));
        Assert.Equal("PID|1||MRN0001^^^MRN||Doe^Jane^^^^^L", pid);
    }

    /// <summary>
    /// A message about a person rather than a visit carries the patient's identity and the pseudo-PV1, and nothing
    /// else.
    /// </summary>
    /// <remarks>
    /// Both <c>ADT^A28</c> and <c>ADT^A31</c> are carried by ADT_A05, which requires a PV1 in base HL7. IHE PAM
    /// [ITI-30] populates only PV1-2 there, with "N", and IHE PIX [ITI-10] marks PID-1, PV1-1, PV1-3 and PV1-44
    /// not supported in the update notification — base HL7 leaves all of it optional, so the short shape is
    /// conformant under every target, which is what lets one template serve them all. Literals rather than
    /// <c>TriggerEventContent</c>'s own values, which would agree with whatever the map became.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A28")]
    [InlineData("ADT^A31")]
    public void APersonMessageCarriesIdentityAndThePseudoVisitOnly(string msgType)
    {
        string[] lines = Assert
            .Single(_generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType }).Messages)
            .Raw.Split('\r', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(
            "PID|||MRN0001^^^MRN||Doe^Jane^^^^^L",
            Assert.Single(lines, l => l.StartsWith(Hl7Segments.Pid, StringComparison.Ordinal)));
        Assert.Equal(
            "PV1||N",
            Assert.Single(lines, l => l.StartsWith(Hl7Segments.Pv1, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The event segment names when the event was recorded and when it occurred, and leaves the trigger to MSH-9.
    /// </summary>
    /// <remarks>
    /// EVN-1 is deprecated by HL7 v2.5 and marked not supported by IHE PAM; EVN-6 is required by PAM [ITI-31] in an
    /// admission. Both are optional in base HL7, so the one shape below is conformant everywhere — for every
    /// generatable type carrying an EVN, which is why this ranges over all of them rather than the two PAM needs.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A01")]
    [InlineData("ADT^A04")]
    [InlineData("ADT^A08")]
    [InlineData("ADT^A28")]
    [InlineData("ADT^A31")]
    [InlineData("ADT^A40")]
    public void TheEventSegmentLeavesTheTriggerToTheMessageTypeAndSaysWhenItOccurred(string msgType)
    {
        DateTimeOffset start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        string evn = Assert.Single(
            Assert.Single(_generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType, StartAt = start }).Messages)
                .Raw.Split('\r', StringSplitOptions.RemoveEmptyEntries),
            l => l.StartsWith(Hl7Segments.Evn, StringComparison.Ordinal));

        Assert.Equal("EVN||20260101120000||||20260101120000", evn);
    }

    /// <summary>
    /// An admission and a registration disagree about what kind of visit they describe.
    /// </summary>
    /// <remarks>
    /// v2.5 §3.3.1 admits the patient and assigns a bed; §3.3.4 checks in an outpatient who "is not assigned to
    /// a bed". Literals rather than <c>TriggerEventContent</c>'s own constants, which would agree with whatever
    /// the map became.
    /// </remarks>
    [Theory]
    [InlineData(Hl7MessageTypes.AdtA01, "I")]
    [InlineData(Hl7MessageTypes.AdtA04, "O")]
    [InlineData(Hl7MessageTypes.AdtA08, "I")] // the standard is silent, so the default stands — and is pinned
    public void AnAdmissionAndARegistrationDisagreeAboutThePatientClass(string msgType, string expected)
    {
        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType }).Messages);

        Assert.Equal(expected, msg.Segment(Hl7Segments.Pv1)![2]);
    }

    /// <summary>
    /// And only the admission is timed, because only the admission happened.
    /// </summary>
    /// <remarks>
    /// The second half is the assertion that matters. Valuing PV1-44 wherever the field exists is the obvious
    /// implementation and it puts an admission time on the one trigger whose own definition says the patient
    /// was not admitted — a message contradicting the event that names it.
    /// </remarks>
    [Fact]
    public void AnAdmissionCarriesAnAdmitTimeAndARegistrationDoesNot()
    {
        DateTimeOffset start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        ParsedMessage admission = Assert.Single(_generator.Generate(
            new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.AdtA01, StartAt = start }).Messages);
        Assert.Equal("20260101120000", admission.Segment(Hl7Segments.Pv1)![44]);

        ParsedMessage registration = Assert.Single(_generator.Generate(
            new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.AdtA04, StartAt = start }).Messages);
        Assert.Empty(registration.Field(Hl7Segments.Pv1, 44));
    }

    /// <summary>
    /// A trigger event changes what the message says, not only what it calls itself.
    /// </summary>
    /// <remarks>
    /// The defect this guards against: an <c>ADT^A01</c> and an <c>ADT^A04</c> that are byte-identical apart from
    /// MSH-9, so that six ADT types are one message wearing six labels. Asserting on the PV1 specifically rather
    /// than on "the messages differ" — the latter passes on MSH-10 alone, which differs for every message ever
    /// generated.
    /// <para>
    /// Deliberately this pair rather than a theory over every pair of known types. <c>ADT^A28</c> and
    /// <c>ADT^A31</c> differ only in MSH-9 and nothing sourceable would change that, so an exhaustive version
    /// would be a standing demand to invent content.
    /// </para>
    /// </remarks>
    [Fact]
    public void ATriggerEventChangesWhatTheMessageSaysAndNotOnlyWhatItCallsItself()
    {
        DateTimeOffset start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        string Pv1Of(string msgType)
            => string.Join(
                '|',
                Assert.Single(_generator.Generate(
                    new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = msgType, StartAt = start }).Messages)
                    .Segment(Hl7Segments.Pv1)!);

        Assert.NotEqual(Pv1Of(Hl7MessageTypes.AdtA01), Pv1Of(Hl7MessageTypes.AdtA04));
    }

    /// <summary>
    /// A PV1 with no admit time ends at its last valued field rather than reeling out to 44.
    /// </summary>
    /// <remarks>
    /// The same guard <c>DemographicsLeftUnsetLeaveThePidWhereItWas</c> keeps over the PID: reaching a
    /// high-positioned field means allocating past every empty one before it, and the encoder joins the lot.
    /// </remarks>
    [Fact]
    public void ARegistrationsVisitSegmentStopsAtItsLastValuedField()
    {
        ParsedMessage msg = Assert.Single(
            _generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.AdtA04 }).Messages);

        string pv1 = Assert.Single(
            msg.Raw.Split('\r', StringSplitOptions.RemoveEmptyEntries),
            line => line.StartsWith(Hl7Segments.Pv1, StringComparison.Ordinal));
        Assert.Equal("PV1|1|O|WARD^101^A", pv1);
    }

    [Fact]
    public void AnUnknownMessageTypeIsRejectedRatherThanEmittingSomethingInvalid()
        => Assert.Throws<GenerationRefusedException>(
            () => _generator.Generate(new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "XYZ^Z99" }));

    #endregion
}
