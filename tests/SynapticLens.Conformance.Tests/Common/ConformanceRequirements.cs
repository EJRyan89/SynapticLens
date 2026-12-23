namespace SynapticLens.Conformance.Tests.Common;

/// <summary>
/// The catalogue of requirements SynapticLens claims — the source of truth for what is claimed, with the
/// enforcing tests referencing these ids and each claim tracing to a named authority.
/// </summary>
/// <remarks>
/// Adding a requirement here without an enforcing test **fails the build**
/// (<c>TraceabilityTests.EveryRequirementHasAtLeastOneEnforcingTest</c>), and so does adding one without a
/// well-formed source. A claim is only as good as the test that would fail without it and the standard it can
/// point to. The generated matrix in <c>docs/reference/</c> is produced from this list.
/// </remarks>
public static class ConformanceRequirements
{
    #region Non-Public Data Members

    // Public mirror of HL7 v2.5 Chapter 2, used for the sections that live there (delimiters, MSH, MSA, ack).
    private const string Hl7V25Ch2 = "https://www.hl7.eu/HL7v2x/v25/std25/ch02.html";
    private const string Hl7V25Ch2A = "https://www.hl7.eu/HL7v2x/v25/std25/ch02A.html";

    // No Chapter 3 mirror any more: the structure-code requirement cited one while its map was sourced from the
    // mirror, and moving that requirement to v2.5.1 left the constant unused — which the build reported. The
    // mirror's Chapter 3 is the truncated text that made five entries unsourceable in the first place, so
    // pointing a reader at it for a claim now read elsewhere would be worse than offering no URL.
    private const string Hl7V26Ch2 = "https://www.hl7.eu/HL7v2x/v26/std26/ch02.html";
    private const string Hl7V26Ch2A = "https://www.hl7.eu/HL7v2x/v26/std26/ch02A.html";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    // §2 — Parsing
    public const string ParseSplitsOnSegmentTerminator = "PARSE-SplitsOnSegmentTerminator";
    public const string ParseDerivesMsgTypeAndControlId = "PARSE-DerivesMsgTypeAndControlId";
    public const string ParseTsAcceptsSupportedPrecisions = "PARSE-TsAcceptsSupportedPrecisions";
    public const string ParseTsHonoursTimezoneOffset = "PARSE-TsHonoursTimezoneOffset";
    public const string ParseTsRejectsMalformed = "PARSE-TsRejectsMalformed";
    public const string ParseDetectsEncodingCharacters = "PARSE-DetectsEncodingCharacters";
    public const string ParseRepetitionsContainComponents = "PARSE-RepetitionsContainComponents";
    public const string ParseRoundTripIsByteIdentical = "PARSE-RoundTripIsByteIdentical";
    public const string ParseAnswersAnyInput = "PARSE-AnswersAnyInput";
    public const string ParseFileSplitsAtSegmentBoundaries = "PARSE-FileSplitsAtSegmentBoundaries";
    public const string ParseFieldSeparatorIsPrintablePunctuation = "PARSE-FieldSeparatorIsPrintablePunctuation";
    public const string ParseTsOffsetIsBounded = "PARSE-TsOffsetIsBounded";
    public const string ParsePathIndexesAreBounded = "PARSE-PathIndexesAreBounded";

    // §3 — Validation
    public const string ValidationMshMissing = "VAL-MshMissing";
    public const string ValidationMshRequiredFields = "VAL-MshRequiredFields";
    public const string ValidationMshRoutingOptionalInBase = "VAL-MshRoutingOptionalInBase";
    public const string ValidationMshRoutingRequiredUnderIhe = "VAL-MshRoutingRequiredUnderIhe";
    public const string ValidationMsh7IsCompositeUnderV251 = "VAL-Msh7IsCompositeUnderV251";
    public const string ValidationMsh7IsPrimitiveUnderV26 = "VAL-Msh7IsPrimitiveUnderV26";
    public const string ValidationUnsupportedFieldsFollowTheVersion = "VAL-UnsupportedFieldsFollowTheVersion";
    public const string ValidationProfilePositionalUsage = "VAL-ProfilePositionalUsage";
    public const string ValidationProfileValueSet = "VAL-ProfileValueSet";
    public const string ValidationProfileComponentValueSet = "VAL-ProfileComponentValueSet";
    public const string ValidationProfileSegmentNotSupported = "VAL-ProfileSegmentNotSupported";
    public const string ValidationProfileSegmentRequired = "VAL-ProfileSegmentRequired";
    public const string ValidationProfileSegmentOrder = "VAL-ProfileSegmentOrder";
    public const string ValidationProfileFieldUsage = "VAL-ProfileFieldUsage";
    public const string ValidationProfileComponentUsage = "VAL-ProfileComponentUsage";
    public const string ValidationProfileConstraint = "VAL-ProfileConstraint";
    public const string ValidationProfileConditionalUsage = "VAL-ProfileConditionalUsage";
    public const string ValidationProfileDataType = "VAL-ProfileDataType";
    public const string ValidationProfileDataTypeAcceptsReferenceMessages = "VAL-ProfileDataTypeAcceptsReferenceMessages";
    public const string ValidationAcmMessageTypes = "VAL-AcmMessageTypes";
    public const string ValidationIpecMessageType = "VAL-IpecMessageType";
    public const string ValidationIpecAcknowledgementValues = "VAL-IpecAcknowledgementValues";
    public const string ValidationIdcoProfileIsApplied = "VAL-IdcoProfileIsApplied";
    public const string ValidationIdcoMessageType = "VAL-IdcoMessageType";
    public const string ValidationPcimProfilesAreApplied = "VAL-PcimProfilesAreApplied";
    public const string ValidationPcimAssociationProfilesCoexist = "VAL-PcimAssociationProfilesCoexist";
    public const string ValidationMemProfilesAreApplied = "VAL-MemProfilesAreApplied";
    public const string ValidationMemMessageTypes = "VAL-MemMessageTypes";
    public const string ValidationPivProfileIsApplied = "VAL-PivProfileIsApplied";
    public const string ValidationPivMessageTypes = "VAL-PivMessageTypes";

    public const string ValidationItiPdqMessageTypes = "VAL-ItiPdqMessageTypes";

    public const string ValidationItiPdqProfileUsage = "VAL-ItiPdqProfileUsage";

    public const string ValidationItiPixMessageTypes = "VAL-ItiPixMessageTypes";

    public const string ValidationItiPixProfileUsage = "VAL-ItiPixProfileUsage";

    public const string ValidationItiPamIdentityMessageTypes = "VAL-ItiPamIdentityMessageTypes";

    public const string ValidationItiPamEncounterMessageTypes = "VAL-ItiPamEncounterMessageTypes";

    public const string ValidationItiPamProfileUsage = "VAL-ItiPamProfileUsage";

    public const string ValidationProfilesWithoutIdentifierApplyJointly = "VAL-ProfilesWithoutIdentifierApplyJointly";
    public const string ValidationProfileIdentifiedByMsh21 = "VAL-ProfileIdentifiedByMsh21";
    public const string ValidationTargetClaimedByMsh21 = "VAL-TargetClaimedByMsh21";
    public const string ValidationAcmAlertResultStatus = "VAL-AcmAlertResultStatus";
    public const string ValidationAcmApplicationAcknowledgement = "VAL-AcmApplicationAcknowledgement";
    public const string ValidationWcmAppliesWithinItsHostProfiles = "VAL-WcmAppliesWithinItsHostProfiles";
    public const string ValidationWcmSubIdRequired = "VAL-WcmSubIdRequired";
    public const string ValidationWcmObservationIdRequired = "VAL-WcmObservationIdRequired";
    public const string ValidationWcmAttributeValueType = "VAL-WcmAttributeValueType";
    public const string ValidationWcmWaveformTiming = "VAL-WcmWaveformTiming";
    public const string ValidationWcmAcceptsThePublishedExamples = "VAL-WcmAcceptsThePublishedExamples";
    public const string ValidationMdcCodeIsKnown = "VAL-MdcCodeIsKnown";
    public const string ValidationMdcCodeMatchesReferenceId = "VAL-MdcCodeMatchesReferenceId";
    public const string ValidationMdcUnitsSuitTheMetric = "VAL-MdcUnitsSuitTheMetric";
    public const string ValidationMdcUcumUnitAgrees = "VAL-MdcUcumUnitAgrees";
    public const string ValidationMdcValueIsEnumerated = "VAL-MdcValueIsEnumerated";
    public const string ValidationMdcTermIsCurrent = "VAL-MdcTermIsCurrent";
    public const string ValidationObxSubIdFormat = "VAL-ObxSubIdFormat";
    public const string ValidationObxSubIdUniquePerOrder = "VAL-ObxSubIdUniquePerOrder";
    public const string ValidationObxDeviceCodeIsMdc = "VAL-ObxDeviceCodeIsMdc";
    public const string ValidationMdcBodySiteIsListed = "VAL-MdcBodySiteIsListed";
    public const string ValidationDecMessageType = "VAL-DecMessageType";
    public const string ValidationDecAcknowledgementValues = "VAL-DecAcknowledgementValues";
    public const string ValidationDecUnsupportedSegments = "VAL-DecUnsupportedSegments";
    public const string ValidationDecAppliesThePcdCommonLayer = "VAL-DecAppliesThePcdCommonLayer";
    public const string ValidationPcdMshRequiredFields = "VAL-PcdMshRequiredFields";
    public const string ValidationPcdRoutingNotRequired = "VAL-PcdRoutingNotRequired";
    public const string ValidationPcdUnsupportedFields = "VAL-PcdUnsupportedFields";
    public const string ValidationEncodingChars = "VAL-EncodingChars";
    public const string ValidationTsDataType = "VAL-TsDataType";
    public const string ValidationFieldLength = "VAL-FieldLength";
    public const string ValidationFieldRepetition = "VAL-FieldRepetition";
    public const string ValidationFieldRepetitionCount = "VAL-FieldRepetitionCount";
    public const string ValidationComponentRequired = "VAL-ComponentRequired";
    public const string ValidationFieldDataType = "VAL-FieldDataType";
    public const string ValidationFieldCode = "VAL-FieldCode";
    public const string ValidationObxValueForm = "VAL-ObxValueForm";
    public const string ValidationObxComponentRequired = "VAL-ObxComponentRequired";
    public const string ValidationRequiredSegment = "VAL-RequiredSegment";
    public const string ValidationSegmentIdIsKnownOrLocal = "VAL-SegmentIdIsKnownOrLocal";
    public const string ValidationMessageStructureCode = "VAL-MessageStructureCode";
    public const string ValidationUnknownTypeNotSegmentChecked = "VAL-UnknownTypeNotSegmentChecked";
    public const string ValidationCleanMessageYieldsNothing = "VAL-CleanMessageYieldsNothing";
    // (Our own rule id strings are pinned by Hl7.Core.Tests.PublishedRuleIdsTests — a contract with our readers,
    // not an HL7 mandate. The acknowledgement codes below are the opposite case and stay here.)

    // §4 — ACK semantics
    public const string AckParsesOriginalModeCodes = "ACK-ParsesOriginalModeCodes";
    public const string AckParsesEnhancedModeAliases = "ACK-ParsesEnhancedModeAliases";
    public const string AckUnparseableIsNoAck = "ACK-UnparseableIsNoAck";
    public const string AckRequiresMsa = "ACK-RequiresMsa";
    public const string AckCorrelatesToTheMessageSent = "ACK-CorrelatesToTheMessageSent";
    public const string AckBuildEchoesControlId = "ACK-BuildEchoesControlId";
    public const string AckBuildSwapsRouting = "ACK-BuildSwapsRouting";
    public const string AckBuildReflectsValidationOutcome = "ACK-BuildReflectsValidationOutcome";
    public const string AckBuildUsesTheRequestedAcknowledgementClass = "ACK-BuildUsesTheRequestedAcknowledgementClass";
    public const string AckSuppressedWhenNoneRequested = "ACK-SuppressedWhenNoneRequested";
    public const string AckCodesArePublished = "ACK-CodesArePublished";
    public const string AckConditionCodesArePublished = "ACK-ConditionCodesArePublished";

    // §5 — Transport framing
    public const string FramingMllpWrapsAndExtracts = "FRAME-MllpWrapsAndExtracts";
    public const string FramingMllpBuffersPartialReads = "FRAME-MllpBuffersPartialReads";
    public const string FramingMllpSeparatesBackToBackMessages = "FRAME-MllpSeparatesBackToBackMessages";
    public const string FramingMllpResyncsOnStartBlock = "FRAME-MllpResyncsOnStartBlock";
    public const string FramingMllpBoundsFrameSize = "FRAME-MllpBoundsFrameSize";
    public const string FramingRawSendsUnframed = "FRAME-RawSendsUnframed";
    public const string FramingTcpPeerCloseFailsTheSend = "FRAME-TcpPeerCloseFailsTheSend";
    public const string FramingDatagramIsOneMessagePerPacket = "FRAME-DatagramIsOneMessagePerPacket";
    public const string FramingHttpPostsAndReadsBody = "FRAME-HttpPostsAndReadsBody";
    public const string FramingHttpReadsWholeBodyUpToBound = "FRAME-HttpReadsWholeBodyUpToBound";

    // §6 — Timing fidelity: no requirements. Replay timing — reproducing recorded gaps, scaling them,
    // capping an outlier, refusing a schedule that cannot honour the request — is this application's promise
    // about what replay means, not an external mandate. Asserted in Hl7.Simulator.Tests and Core.Tests.

    // §7 — Analysis: no requirements. Reporting over a captured set — grouping, gap statistics, what counts as a
    // compliant device — is this application's own behaviour, not an external mandate, so those guarantees are
    // asserted in SynapticLens.Hl7.Analyzer.Tests. See RequirementSource for the rule that decides.

    // §8 — Generation. Most of what the generator promises is this application's own design and is asserted in
    // SynapticLens.Hl7.Generator.Tests; what is here is what a published transaction states a message must carry.
    public const string GenerationPdqQueryNamesItsQuery = "GEN-PdqQueryNamesItsQuery";
    public const string GenerationPixQueryNamesItsQuery = "GEN-PixQueryNamesItsQuery";
    public const string GenerationInstancesNumberedBySetId = "GEN-InstancesNumberedBySetId";
    public const string GenerationObservationsDistinctSubIds = "GEN-ObservationsDistinctSubIds";
    public const string GenerationPumpEventIsItsTransaction = "GEN-PumpEventIsItsTransaction";
    public const string GenerationInfusionOrderIsItsTransaction = "GEN-InfusionOrderIsItsTransaction";
    public const string GenerationIdcResultNamesIdco = "GEN-IdcResultNamesIdco";

    /// <summary>
    /// Every requirement SynapticLens claims. Order is the order they appear in the generated matrix.
    /// </summary>
    public static IReadOnlyList<ConformanceRequirement> All { get; } =
    [
        new(ParseSplitsOnSegmentTerminator, "§2.1",
            "A message is split into segments on the carriage-return terminator, and a file of concatenated messages is split into one message per MSH.",
            RequirementSource.Hl7V25("§2.5.4 — message delimiters; the segment terminator is always a carriage return (0x0D)", Hl7V25Ch2)),
        new(ParseDerivesMsgTypeAndControlId, "§2.4",
            "Message type (MSH-9) and control id (MSH-10) are derived from the parsed message and exposed to callers.",
            RequirementSource.Hl7V25("§2.15.9.9 MSH-9 Message Type; §2.15.9.10 MSH-10 Message Control ID", Hl7V25Ch2)),
        new(ParseTsAcceptsSupportedPrecisions, "§2.3",
            "A timestamp is accepted at year, month, day, minute, second and fractional-second precision.",
            RequirementSource.Hl7V25("Ch 2A — TS data type, degree of precision (year through fractional second)")),
        new(ParseTsHonoursTimezoneOffset, "§2.3",
            "A timestamp carrying a timezone offset is interpreted at that offset rather than local time.",
            RequirementSource.Hl7V25("Ch 2A — TS data type, +/-ZZZZ timezone offset component")),
        new(ParseTsRejectsMalformed, "§2.3",
            "A malformed timestamp is reported as unparseable rather than silently coerced to a wrong instant.",
            RequirementSource.Hl7V25("Ch 2A — TS data type; a value outside the defined format is not a valid TS")),
        new(ParseDetectsEncodingCharacters, "§2.2",
            "Field, component, repetition, escape and subcomponent separators are taken from the message's own MSH-1/MSH-2 rather than assumed.",
            RequirementSource.Hl7V25("§2.5.4 — encoding characters are read from MSH-1/MSH-2, not assumed", Hl7V25Ch2)),
        new(ParseRepetitionsContainComponents, "§2.2",
            "The repetition separator delimits repetitions of a whole field, and component addressing applies within one repetition — so reading or writing a component never merges the repetitions beside it, nor discards them.",
            RequirementSource.Hl7V25("§2.5.4 — message delimiters; the repetition separator separates repetitions of a field", Hl7V25Ch2)),
        new(ParseRoundTripIsByteIdentical, "§2.2",
            "A message that is parsed and then re-encoded is byte-identical to what was read, including segment order, repeated segments and the delimiters the message itself declared.",
            RequirementSource.Hl7V25("§2.5 — encoding rules; a message is the segments in order, delimited by the characters MSH-1/MSH-2 declare", Hl7V25Ch2)),
        new(ParseAnswersAnyInput, "§2.2",
            "Any text is parsed without an exception: what cannot be read is reported as absent — an empty field, an unparseable timestamp — so one unreadable message never costs the messages beside it.",
            RequirementSource.InternalDesign),
        new(ParseFileSplitsAtSegmentBoundaries, "§2.1",
            "A file is split into messages only where an MSH begins a segment; a value ending in \"MSH\" followed by a field separator does not start a message.",
            RequirementSource.Hl7V25("§2.5.4 — message delimiters; a segment begins after the carriage-return terminator", Hl7V25Ch2)),
        new(ParseFieldSeparatorIsPrintablePunctuation, "§2.2",
            "MSH-1 is taken as the field separator only when it is printable ASCII punctuation; a letter, digit, space, control character or non-ASCII character reads as the default delimiters instead.",
            RequirementSource.InternalDesign),
        new(ParseTsOffsetIsBounded, "§2.3",
            "A timezone offset is a sign and exactly four ASCII digits, within ±14:00 and with minutes under sixty; any other suffix, or an offset that carries the instant outside the representable range, makes the timestamp unparseable.",
            RequirementSource.Hl7V25("Ch 2A — TS data type, +/-ZZZZ timezone offset component")),
        new(ParsePathIndexesAreBounded, "§2.4",
            "Every index a field path names — segment occurrence, field, repetition, component, subcomponent — is from 1 to 999; a path naming any other does not parse.",
            RequirementSource.InternalDesign),

        new(ValidationMshMissing, "§3",
            "A message with no MSH segment yields an Error identified as MSH-Required, and no further rules run for it.",
            RequirementSource.Hl7V25("§2.5.1 / §2.15.9 — MSH is the mandatory first segment of every message", Hl7V25Ch2)),
        new(ValidationMshRequiredFields, "§3",
            "A message missing any of MSH-1, 2, 7, 9, 10, 11 or 12 yields one Error per missing field, identified as MSH-Required.",
            RequirementSource.Ihe("Table C.2.2-1 — MSH usage: R for MSH-1, 2, 7, 9, 10, 11, 12")),
        new(ValidationMshRoutingOptionalInBase, "§3",
            "With IHE constraints off (base HL7 v2.5), routing fields MSH-3 to MSH-6 and security field MSH-8 are optional and are not reported as missing.",
            RequirementSource.Hl7V25("§2.15.9 — in base v2.5 the sending/receiving application and facility fields are optional", Hl7V25Ch2)),
        new(ValidationMshRoutingRequiredUnderIhe, "§3",
            "With IHE constraints applied, routing fields MSH-3 to MSH-6 are required — a missing one yields an Error identified as MSH-Required — while security field MSH-8 stays optional.",
            RequirementSource.Ihe("Table C.2.2-1 — MSH-3, 4, 5, 6 are R+ (IHE requires fields the base standard lists as optional); MSH-8 is O")),
        new(ValidationProfilePositionalUsage, "§3",
            "Where a message can be matched in full against the structure a conformance profile publishes, each segment is checked against the definition governing the group it appears in, so one segment name may be unsupported in one group and permitted in another. Where the message cannot be matched in full, only the claims that hold regardless of position are checked, and none are invented for the parts that could not be placed.",
            RequirementSource.Nist("PCD Revision 10.0 2025 profile for [PCD-01] — the message structure, whose groups carry their own segment definitions and usage")),
        new(ValidationProfileValueSet, "§3",
            "When a published conformance profile binds a field to a value set and marks that binding required, a code outside the set yields an Error identified as Profile-CodeNotInValueSet, naming the set. Where the field repeats, each repetition is judged on its own and each offending one is reported, so a conformant message carrying several members of the set is not reported for the value it never states. Bindings the profile marks merely suggested, and those its value set library lists as not to be validated, are not enforced.",
            RequirementSource.Nist("NIST DEV/PCD test tool value set bindings for [PCD-01], PCD Revision 10.0 2025 — segment-scoped bindings with BindingStrength=\"R\", whose targets are written 18[*] (every occurrence), excluding the library's NoValidation set")),
        new(ValidationProfileComponentValueSet, "§3",
            "Where a published conformance profile binds a value set to a component of a field's data type rather than to the field, the component — or its first subcomponent, as the binding states — is checked against that set, and a code outside it yields an Error identified as Profile-CodeNotInValueSet naming the component. A value set that states a code standing for a range rather than a literal is not enforced, because a message using a code from that range is conformant and would otherwise be reported.",
            RequirementSource.Nist("NIST DEV/PCD test tool value set bindings for [PCD-01], PCD Revision 10.0 2025 — the Datatype scope's bindings with BindingStrength=\"R\", e.g. EI.4 to HL70301_PCD; HL7 Table 0396's \"99zzz\" denotes the user-defined range rather than a literal code")),
        new(ValidationProfileSegmentNotSupported, "§3",
            "When a published conformance profile covers the message being validated, a segment that profile marks unsupported at every position it could appear must not be present; one that is yields an Error identified as Profile-SegmentNotSupported.",
            RequirementSource.Nist("NIST DEV/PCD test tool conformance profile for [PCD-01], PCD Revision 10.0 2025 — segments with Usage=\"X\"")),
        new(ValidationProfileSegmentRequired, "§3",
            "When a published conformance profile covers the message being validated, a segment that profile requires at a position whose enclosing groups are themselves all required must be present; a missing one yields an Error identified as Profile-SegmentRequired.",
            RequirementSource.Nist("NIST DEV/PCD test tool conformance profile for [PCD-01], PCD Revision 10.0 2025 — segments with Usage=\"R\" under groups with Min>=1")),
        new(ValidationProfileSegmentOrder, "§3",
            "When a published conformance profile covers the message being validated, each segment must appear where that profile's structure places it; one that appears where the structure cannot accept it — while the profile does name that segment somewhere — yields an Error identified as Profile-SegmentOrder, naming the segment. Where the profile does not name the segment at all, or marks it unsupported everywhere it appears, the message is not judged on order: those are reported by Profile-StructureUnresolved, Profile-LocalSegment and Profile-SegmentNotSupported respectively, so one defect is reported once.",
            RequirementSource.Nist("NIST DEV/PCD test tool conformance profiles for PCD Revision 10.0 2025 — the MessageStructure element of each, whose segment and group positions are stated in the order a conformant message carries them")),
        new(ValidationProfileFieldUsage, "§3",
            "When a published conformance profile covers the message being validated, a field that profile requires must be valued and a field it marks unsupported must not be, for segments the profile maps to a single definition; a breach yields an Error identified as Profile-FieldRequired or Profile-FieldNotSupported.",
            RequirementSource.Nist("NIST DEV/PCD test tool conformance profile for [PCD-01], PCD Revision 10.0 2025 — segment field definitions with Usage=\"R\" and Usage=\"X\"")),
        new(ValidationProfileComponentUsage, "§3",
            "When a published conformance profile covers the message being validated, a component that the profile's definition of the field's data type requires must be valued, and one it marks unsupported must not be; a breach yields an Error identified as Profile-FieldRequired or Profile-FieldNotSupported, naming the component. A field that is absent altogether is reported once, as a field, and its components are not then listed.",
            RequirementSource.Nist("NIST DEV/PCD test tool conformance profile for [PCD-01], PCD Revision 10.0 2025 — datatype component definitions with Usage=\"R\" and Usage=\"X\", e.g. MSG_PCD components 1-3")),
        new(ValidationProfileConstraint, "§3",
            "When a published conformance profile states a constraint on a segment or on a data type, a message breaching it yields an Error identified as Profile-ConstraintViolated, quoting the profile's own description of the constraint. A path the constraint names but the message does not value is judged by the constraint's own not-present behaviour, so presence remains the usage rules' concern and a single defect is reported once.",
            RequirementSource.Nist("NIST DEV/PCD test tool constraints for PCD Revision 10.0 2025 — Constraint/Assertion elements over PlainText, StringList, Format, AND, OR and NOT")),
        new(ValidationProfileConditionalUsage, "§3",
            "When a published conformance profile makes a field's or component's usage conditional on a predicate over the message's own content, the predicate is evaluated and the resulting usage is enforced as though the profile had stated it outright.",
            RequirementSource.Nist("NIST DEV/PCD test tool constraints for PCD Revision 10.0 2025 — Predicate elements with TrueUsage/FalseUsage, e.g. OBX-2 is required unless OBX-11 is 'X'")),
        new(ValidationProfileDataType, "§3",
            "When a published conformance profile states that an element is a number or a sequence id, a value that does not have that form yields an Error identified as Profile-DataType, at field, component or subcomponent scope. A sequence id longer than the standard allows is not this rule's concern, and an element carrying HL7's explicit null is not reported.",
            RequirementSource.Hl7V26("§2.A.41 NM (numeric) — a value optionally preceded by a sign, containing digits and at most one decimal point; §2.A.68 SI (sequence id) — a non-negative integer in the form of an NM field", Hl7V26Ch2A)),
        new(ValidationProfileDataTypeAcceptsReferenceMessages, "§3",
            "Every reference message the profile publishers ship satisfies the numeric and sequence id forms, so a rule that reports them as an Error reports no conformant message the publishers themselves wrote.",
            // The severity rests on this. The publisher's artefacts encode a format constraint for the date
            // types and none for the numeric ones, so this build reports something their tooling does not — and
            // the only evidence that it is safe to do so is their own messages passing it.
            RequirementSource.Nist("The thirteen reference messages published with the DEV/PCD test tool's conformance profiles, PCD Revision 10.0 2025")),
        new(ValidationAcmMessageTypes, "§3",
            "With the IHE PCD alert communication profile applied, the message type MSH-9 must name one of the two transactions the profile defines — reporting an alert, or reporting the status of an alert — and any other message type yields an Error identified as MSH-FieldValue.",
            RequirementSource.Dev("§3.4.4.1.2 Report Alert (ORU^R40^ORU_R40) and §3.5.4.1.4 Report Alert Status (ORA^R41^ORA_R41) static definitions")),
        new(ValidationIpecMessageType, "§3",
            "With the IHE PCD infusion pump event communication profile applied, the message type MSH-9 must name the transaction the profile defines — communicating infusion pump event data — and any other message type yields an Error identified as MSH-FieldValue.",
            RequirementSource.Nist("NIST DEV/PCD conformance profile \"PCD-10 ORU^R42^ORU_R01\" for PCD Revision 10.0 2025 — MSH constraints MSH_PCD10-9.1, -9.2 and -9.3 pinning ORU, R42 and ORU_R01")),
        new(ValidationIpecAcknowledgementValues, "§3",
            "With the IHE PCD infusion pump event communication profile applied, a message of the transaction the profile defines must value the accept acknowledgement type MSH-15 as AL and the application acknowledgement type MSH-16 as NE; any other value yields an Error identified as Profile-ConstraintViolated. These values are the published profile's own statement, since the framework text naming the acknowledgement values per transaction does not name this one.",
            RequirementSource.Nist("NIST DEV/PCD conformance profile \"PCD-10 ORU^R42^ORU_R01\" for PCD Revision 10.0 2025 — MSH constraints MSH_PCD10-15 (\"MSH-15 (Accept Acknowledgment Type) shall contain the value 'AL'\") and MSH_PCD10-16 (\"MSH-16 (Application Acknowledgment Type) shall contain the value 'NE'\"); DEV TF-2 Rev 10.0 Appendix B.1 names [PCD-01], [PCD-04] and [PCD-05] only")),
        new(ValidationIdcoProfileIsApplied, "§3",
            "With the IHE PCD implantable device cardiac observation profile applied, a message is checked against the published [PCD-09] profile: its structure, the field usage of the segments it references, its value set bindings, and its MSH constraints. The publisher's own reference message satisfies all of them.",
            RequirementSource.Nist("NIST DEV/PCD conformance profile \"PCD-09 ORU^R01^ORU_R01\" for PCD Revision 10.0 2025, with the reference message published beside it")),
        new(ValidationIdcoMessageType, "§3",
            "With the IHE PCD implantable device cardiac observation profile applied, the message type MSH-9 must name the transaction the profile defines — communicating an implanted cardiac device observation — and any other message type yields an Error identified as MSH-FieldValue.",
            RequirementSource.Nist("NIST DEV/PCD conformance profile \"PCD-09 ORU^R01^ORU_R01\" for PCD Revision 10.0 2025 — MSH constraints MSH_PCD09-9.1, -9.2 and -9.3 pinning ORU, R01 and ORU_R01")),
        new(ValidationPcimProfilesAreApplied, "§3",
            "With the IHE PCD infrastructure management profile applied, a message is checked against the published profile for its transaction: the structure, the field usage of the segments it references, the value set bindings, and the MSH constraints. The publisher's subscription reference messages satisfy all of them, and its association reports differ only where the nomenclature does not enumerate the event they carry.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles \"DEV-19 QSB^Z66^QSB_Q16\", \"DEV-19 QSX^J66^QSX_J01\", \"DEV-51 ORU^R01^ORU_R01\" and \"DEV-52 ORU^R01^ORU_R01\" for PCD Revision 10.0 2025, with the reference messages published beside them")),
        new(ValidationPcimAssociationProfilesCoexist, "§3",
            "Where one conformance profile publishes two separate profiles for a single message type, both are applied and the one governing a message is chosen by the profile identifier that message carries in MSH-21. A message identifying neither is still checked, against one of them, and is told which was assumed.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles \"DEV-51 ORU^R01^ORU_R01\" and \"DEV-52 ORU^R01^ORU_R01\" for PCD Revision 10.0 2025 — MSH-21 constraints pinning the universal ids 1.3.6.1.4.1.19376.1.6.1.51.1 and 1.3.6.1.4.1.19376.1.6.1.52.1 respectively")),
        new(ValidationMemProfilesAreApplied, "§3",
            "With an IHE PCD medical equipment management profile applied, a message is checked against the published profile for that transaction: the structure, the field usage of the segments it references, the value set bindings, and the MSH constraints. Each publisher reference message satisfies all of them, differing only where the message itself misspells a nomenclature term id.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles \"PCD-15 ORU^R44^ORU_R44\" and \"PCD-16 ORU^R45^ORU_R45\" for PCD Revision 10.0 2025, with the reference messages published beside them")),
        new(ValidationMemMessageTypes, "§3",
            "With an IHE PCD medical equipment management profile applied, the message type MSH-9 must name the transaction that profile defines — reporting a device's management state, or reporting its location — and any other message type yields an Error identified as MSH-FieldValue. The two are distinguished by trigger event, so neither profile accepts the other's transaction.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles for PCD Revision 10.0 2025 — MSH constraints MSH_PCD15-9.1/-9.2/-9.3 and the corresponding PCD-16 constraints, pinning the message code, trigger event and structure of each")),
        new(ValidationPivProfileIsApplied, "§3",
            "With the IHE PCD point-of-care infusion verification profile applied, a message is checked against the published profile for its direction: the structure, the field usage of the segments it references, the value set bindings, and the MSH constraints. Both of the publisher's reference messages — the infusion order and its response — satisfy all of them.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles \"PCD-03 RGV_O15^RGV_O15\" and \"PCD-03 RRG_O16^RRG_O16\" for PCD Revision 10.0 2025, with the reference messages published beside them")),
        new(ValidationItiPdqMessageTypes, "§3",
            "With the IHE ITI PDQ profile applied, the message type MSH-9 must name one of the transaction's messages — the demographics query, the response to it, or the acknowledgement published beside them — and any other message type yields an Error identified as MSH-FieldValue. Those profiles require all three components of MSH-9, so a message naming only its code and trigger event is reported as well.",
            RequirementSource.IheGazelle("PDC/ITI-21 QBP_Q22, PDS/ITI-21 RSP_K22 and PDS/ITI-21 ACK_J01 — the HL7v2xStaticDef identities, with MSH-9 components 1 to 3 all Usage=\"R\"")),
        new(ValidationItiPdqProfileUsage, "§3",
            "With the IHE ITI PDQ profile applied, what the published profile states about a segment's fields is enforced down to component level: a demographics query whose QPD-3 names a field without giving a value to match it yields an Error identified as Profile-FieldRequired.",
            RequirementSource.IheGazelle("PDC/ITI-21 QBP_Q22 — QPD-3 Usage=\"R\" over a QIP whose components 1 and 2 are both Usage=\"R\"")),
        new(ValidationItiPixMessageTypes, "§3",
            "With the IHE ITI PIX profile applied, the message type MSH-9 must name a message of one of its three transactions — a patient identity feed, the identifier query or its response, or the update notification — or an acknowledgement of one, and any other message type yields an Error identified as MSH-FieldValue. The feed's profiles leave MSH-9.3 optional, so a feed message naming only its code and trigger event is accepted; the query, the response and the notification require it. The feed's pre-admission names the admission's message structure, as HL7 v2.3.1 assigned it, so a pre-admission naming the structure v2.5.1 assigns it instead is reported.",
            RequirementSource.IheGazelle("PAT_IDENTITY_SRC/ITI-8, PAT_IDENTITY_CONSUMER/ITI-9, PAT_IDENTITY_X_REF_MGR/ITI-9 and ITI-10 — the HL7v2xStaticDef identities, with MSH-9.3 Usage=\"O\" in the feed and its acknowledgement and Usage=\"R\" in the rest, and PAT_IDENTITY_SRC/ITI-8 ADT_A05 declaring MsgStructID=\"ADT_A01\"")),
        new(ValidationItiPamIdentityMessageTypes, "§3",
            "With the IHE ITI PAM patient identity management transaction applied, the message type MSH-9 must name one of its triggers — creating or updating a patient, merging two, changing an identifier, or linking and unlinking — or an acknowledgement of one, and any other message type yields an Error identified as MSH-FieldValue. Every one of its profiles requires all three components of MSH-9, so a message naming only its code and trigger event is reported as well.",
            RequirementSource.IheIti("Rev 20.2 [ITI-30] Patient Identity Management — §3.30.5.1 \"All three components are required\", and the static definitions of §3.30.6", "ITI-30.html")),
        new(ValidationItiPamEncounterMessageTypes, "§3",
            "With the IHE ITI PAM patient encounter management transaction applied, the message type MSH-9 must name one of the triggers any of its options defines — admission through discharge, pending events, leaves of absence, temporary transfers, the historic movement update ADT^Z99 and the demographics merge — or an acknowledgement of one, and any other message type yields an Error identified as MSH-FieldValue. Every one of its profiles requires all three components of MSH-9.",
            RequirementSource.IheIti("Rev 20.2 [ITI-31] Patient Encounter Management — the message static definitions of §3.31.7, with ADT^Z40^ADT_A39 valued in MSH-9 as ADT^A40^ADT_A39", "ITI-31.html")),
        new(ValidationItiPamProfileUsage, "§3",
            "With an IHE ITI PAM transaction applied, what its published profile states about a message's segments and fields is enforced down to component level: a valued event type code EVN-1 yields an Error identified as Profile-FieldNotSupported, a patient identifier without its assigning authority yields an Error identified as Profile-FieldRequired, and a merge carrying a PV1 segment yields an Error identified as Profile-SegmentNotSupported.",
            RequirementSource.IheGazelle("PDS/ITI-30 ADT_A28 — EVN-1 Usage=\"X\", PID-3 components 1 and 4 Usage=\"R\"; PDS/ITI-30 ADT_A40 — PV1 Usage=\"X\"")),
        new(ValidationProfilesWithoutIdentifierApplyJointly, "§3",
            "Where several applied profiles publish the same message type and none of them publishes a constraint on the message profile identifier in MSH-21, no message can identify which it follows, so the message is judged against every one of them. A defect more than one of them states is reported once; each finding names the profiles that stated it; and no Profile-Ambiguous warning is raised, because there was no choice to make.",
            RequirementSource.IheGazelle("PAT_IDENTITY_X_REF_MGR/ITI-10 ADT_A31 and PDS/ITI-30 ADT_A31 — both ADT^A31^ADT_A05, neither carrying an MSH-21 constraint; PV1-3 Usage=\"X\" in the first only, EVN-1 Usage=\"X\" in the second only, PID-5 Usage=\"R\" in both")),
        new(ValidationItiPixProfileUsage, "§3",
            "With the IHE ITI PIX profile applied, a field the published profile marks not supported must not be valued and a required component must be: an update notification valuing the assigned location PV1-3 yields an Error identified as Profile-FieldNotSupported, and an identifier query whose QPD-3 carries a patient identifier without its assigning authority yields an Error identified as Profile-FieldRequired.",
            RequirementSource.IheGazelle("PAT_IDENTITY_X_REF_MGR/ITI-10 ADT_A31 — PV1-3 Usage=\"X\"; PAT_IDENTITY_CONSUMER/ITI-9 QBP_Q23 — QPD-3 components 1 and 4 Usage=\"R\"")),
        new(ValidationPivMessageTypes, "§3",
            "With the IHE PCD point-of-care infusion verification profile applied, the message type MSH-9 must name one of the two directions of the transaction the profile defines — communicating an infusion order, or responding to one — and any other message type yields an Error identified as MSH-FieldValue.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles for PCD Revision 10.0 2025 — MSH constraints MSH_PCD03-RGV-9.1/-9.2/-9.3 and MSH_PCD03-RRG-9.1/-9.2/-9.3, pinning the message code, trigger event and structure of each direction")),
        new(ValidationProfileIdentifiedByMsh21, "§3",
            "Where several applied profiles publish the same message type, the profile governing a message is the one whose published constraint on the message profile identifier in MSH-21 the message satisfies, rather than whichever profile the target happens to list first. A message is therefore judged against the profile it identifies itself as following.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles \"PCD-01 ORU^R01^ORU_R01\" and \"PCD-09 ORU^R01^ORU_R01\" for PCD Revision 10.0 2025 — constraints MSH_PCD01-21 and MSH_PCD09-21, each pinning the universal ids its transaction may carry in MSH-21")),
        new(ValidationTargetClaimedByMsh21, "§3",
            "The conformance target a message set claims is read from the same published MSH-21 constraints: the profiles whose constraint at least one message satisfies, over the HL7 version those profiles are defined over. A set in which no message identifies a catalogued profile claims no target, and neither does one whose claimed profiles are defined over different versions — the claim is offered only where the messages make it, never guessed.",
            RequirementSource.Nist("NIST DEV/PCD conformance profiles for PCD Revision 10.0 2025 — the MSH-21 constraints of each transaction, e.g. MSH_PCD01-21 for [PCD-01] and the IPEC constraint admitting 1.3.6.1.4.1.19376.1.6.1.10.1 for [PCD-10]")),
        new(ValidationAcmAlertResultStatus, "§3",
            "With the IHE PCD alert communication profile applied, an observation in a report-alert message must carry a final result status, because such a report is final by definition and is superseded by further reports rather than revised; another value yields an Error identified as OBX-AlertResultStatus. The rows that only place the reporting device in the containment tree are exempt, since they carry no result. Report-alert-status messages are not constrained this way.",
            RequirementSource.Dev("Appendix B.8.6 — OBX-11 in Report Alert [PCD-04]: \"the only possible value is 'F' indicating final\"")),
        new(ValidationAcmApplicationAcknowledgement, "§3",
            "With the IHE PCD alert communication profile applied, the application acknowledgement type MSH-16 is not pinned in a report-alert message, because it is how the alert recipient states whether it will accept alert-status reports in return; any code from the acknowledgement-conditions table is accepted there, and only a code outside that table yields an Error. The accept acknowledgement type MSH-15 is still pinned, and a report-alert-status message still requires the application acknowledgement type to be never.",
            RequirementSource.Dev(
                "Appendix B.1, MSH-16 — \"For [PCD-01] and [PCD-05] transactions this field shall be valued as NE\", "
                + "with [PCD-04] absent from that list by design: \"The ACM AR Actor should use MSH-16 in [PCD-04] to "
                + "indicate whether or not the AR Actor is prepared to receive [PCD-05] transactions\". Corroborated by "
                + "the NIST DEV/PCD conformance profile \"PCD-04 ORU^R40^ORU_R40\" for PCD Revision 10.0 2025, which "
                + "pins MSH-15 to AL and leaves MSH-16 carrying its HL70155 value-set binding alone")),
        new(ValidationWcmAppliesWithinItsHostProfiles, "§3",
            "A content module tightens the rules of the profiles it is published as an option for, so enabling the waveform module alongside a profile it does not apply within changes nothing about how a message is checked.",
            RequirementSource.Wcm("Waveform Content Module Rev 1.3 (Trial Implementation) — \"an option which can be used in conjunction with the PCD-01 and PCD-04 transactions\"; the module names its host transactions, so it constrains those and no others")),
        new(ValidationWcmSubIdRequired, "§3",
            "With the IHE PCD waveform content module enabled, every observation inside a waveform observation group must carry a sub-identifier, so each waveform observation can be placed in the device containment tree; a missing one yields an Error. Where a published conformance profile requires the sub-identifier at that position itself, it is the narrower claim and reports the defect as Profile-FieldRequired while the module's own rule stands down; where none does — a structure the profile cannot place, or a message type it does not cover — the module reports WCM-SubIdRequired. Outside such a group the sub-identifier stays optional.",
            RequirementSource.Wcm("Waveform Content Module Rev 1.3 (Trial Implementation) — \"OBX-4 Observation Sub-ID (ST), required\"; the group is identified by the waveform service id in OBR-4")),
        new(ValidationWcmObservationIdRequired, "§3",
            "With the IHE PCD waveform content module enabled, every observation inside a waveform observation group must identify what it is observing; a missing observation identifier yields an Error, reported as Profile-FieldRequired where a published conformance profile already requires it at that position and as WCM-ObservationIdRequired where none does.",
            RequirementSource.Wcm("Waveform Content Module Rev 1.3 (Trial Implementation) — \"OBX-3 Observation Identifier (CWE), required\"")),
        new(ValidationWcmAttributeValueType, "§3",
            "With the IHE PCD waveform content module enabled, an observation inside a waveform group that carries one of the module's waveform attributes must state the value type the supplement gives for that attribute — a sampling period or rate as a number, a data or scale range as a numeric range, a colour or grid as a numeric array, a filter label as a string — and any other value type yields an Error identified as WCM-AttributeValueType. The attribute is recognised by its nomenclature reference identifier rather than its numeric code, because the supplement writes the same attribute both ways. Which facet position an attribute occupies is deliberately not checked.",
            RequirementSource.Wcm("Waveform Content Module Rev 1.3 (Trial Implementation) §X.Y.4 — the per-attribute OBX segment tables, each stating its own \"Value Type\"; §X.Y.4.5 states the sample measurement resolution shall be carried \"as a value of type 'NM' in OBX-5\"")),
        new(ValidationWcmWaveformTiming, "§3",
            "With the IHE PCD waveform content module enabled, a waveform observation must offer a consumer some way to place its samples in time: a start time on the observation together with a sampling period or rate stated for its order, a start time on the order together with that same period or rate, or a start and end time on the order from which the rate follows given the number of samples. A waveform observation satisfying none of the three yields a Warning identified as WCM-WaveformTimingUnresolved, naming the observation it is about. It is a Warning rather than an Error because the supplement places its obligations on the reporting and consuming actors and never states one on the message itself.",
            RequirementSource.Wcm("Waveform Content Module Rev 1.3 (Trial Implementation) §X.Y.4.2, Table X.Y.4.2-1 \"Waveform Start and End Time and Sampling Period or Rate Options\" — three numbered options, of which the third \"does not require any additional attributes to define waveform timing\"; a reporter \"may use any option\" and a consumer \"shall use the first matching option\"")),
        new(ValidationWcmAcceptsThePublishedExamples, "§3",
            "The waveform observations the supplement itself publishes as examples are reported only for the one code its author mistyped, and for nothing about their attribute value types.",
            // The severity rests on this: nothing else here is a WCM message written by anyone but us. The
            // single divergence is the publisher's own error, in the same way MEMDMC's and MEMLS's reference
            // messages each diverge on a stray space typed into a term id.
            RequirementSource.Wcm("Waveform Content Module Rev 1.3 (Trial Implementation) — the worked examples in §X.Y.4.5 and Appendix A")),
        new(ValidationMdcCodeIsKnown, "§3",
            "With the IHE PCD common constraints applied, a coded field that declares itself to use the device nomenclature must give a code that nomenclature actually defines; an unrecognised code yields an Error identified as MDC-UnknownCode. Fields coded from another system are not examined, because the framework permits them.",
            RequirementSource.Dev("Appendix B.8 — implementations \"shall use the terms defined in the current version of the Harmonized Rosetta Terminology\"")),
        new(ValidationMdcCodeMatchesReferenceId, "§3",
            "With the IHE PCD common constraints applied, the numeric code and the reference identifier in a device-nomenclature coded field must name the same term; a reference identifier the nomenclature does not publish for that code yields an Error identified as MDC-CodeNameMismatch. Where the nomenclature publishes several names for one code, each of them names the term and all are accepted.",
            RequirementSource.Dev("Appendix A.1 — a term's code and its Reference ID are two representations of one term, worked through for the SpO2 monitor: term code 4104 gives context-free code 69640 \"with a Reference ID of MDC_DEV_ANALY_SAT_O2\", whose MDS variant is \"69641^MDC_DEV_ANALY_SAT_O2_MDS^MDC\" in OBX-3. A mismatched pair therefore identifies no single term")),
        new(ValidationMdcUnitsSuitTheMetric, "§3",
            "Where the device nomenclature lists the units for a metric, an observation whose units and observation identifier are both nomenclature-coded should use one of the listed units; anything else yields a Warning identified as MDC-UnitNotListedForMetric. It is a Warning rather than an Error because the framework requires nomenclature terms but does not require this pairing, and it is silent for the terms whose units the nomenclature does not state.",
            RequirementSource.InternalDesign),
        new(ValidationMdcUcumUnitAgrees, "§3",
            "Where an observation states its units both in the device nomenclature and as a UCUM alternate coding in the same field, the UCUM spelling should be one the nomenclature publishes for that unit; anything else yields a Warning identified as MDC-UcumUnitMismatch. It is a Warning rather than an Error because the framework requires neither the alternate coding nor UCUM in particular — but where a message states the unit twice, the two statements are about one unit and only one of them can be right. It is silent where no alternate coding is given, where the alternate names some other system, and for the units the nomenclature publishes no UCUM spelling for.",
            // Ours, like the three pairings above: the IHE profiles require nomenclature terms and their
            // reference messages state units this way throughout, but no clause makes the agreement a rule.
            RequirementSource.InternalDesign),
        new(ValidationMdcValueIsEnumerated, "§3",
            "Where the device nomenclature enumerates the values a term admits, an observation whose observation identifier and observation value are both nomenclature-coded should carry one of the enumerated values; anything else yields a Warning identified as MDC-ValueNotListedForMetric. Each repetition of the observation value is judged separately. It is a Warning rather than an Error on the same reasoning as the units pairing — the framework requires nomenclature terms but does not require this pairing — and it is silent for the terms the nomenclature does not enumerate.",
            RequirementSource.InternalDesign),
        new(ValidationMdcBodySiteIsListed, "§3",
            "Where the device nomenclature lists the body sites a metric is measured at, an observation whose observation identifier and observation site (OBX-20) are both nomenclature-coded should name one of the listed sites; anything else yields a Warning identified as MDC-BodySiteNotListedForMetric. Each repetition of the site is judged separately. It is a Warning rather than an Error on the same reasoning as the units and enumerated-value pairings — the framework requires nomenclature terms but does not require this pairing — and it is silent for the terms the nomenclature lists no sites for, which is all but 158 of them. The field is OBX-20 because the imported PCD conformance profiles state it: every transaction's OBX definition names position 20 'Observation Site' as a CWE.",
            // The pairing is ours, as with its two siblings; only the field it reads is the publisher's, and that
            // is cited in the text rather than by source, because the requirement is not the profile's.
            RequirementSource.InternalDesign),
        new(ValidationMdcTermIsCurrent, "§3",
            "With the IHE PCD common constraints applied, a device-nomenclature term the nomenclature no longer lists as current — deprecated, withdrawn or rejected alike — yields a Warning identified as MDC-TermStatus, naming the status the nomenclature itself publishes for that term rather than paraphrasing it. It is a Warning rather than an Error because devices already in the field keep emitting terms whose status has since moved on, and because whether a code exists in the nomenclature at all is the separate concern of MDC-UnknownCode. A term that is merely provisional yields nothing, being on its way into the nomenclature rather than out of it.",
            RequirementSource.InternalDesign),
        new(ValidationObxSubIdFormat, "§3",
            "With the IHE PCD common constraints applied, an observation sub-identifier OBX-4 that is present must be a dotted sequence of four to six nonnegative integers, naming the medical device system, virtual medical device, channel and metric, optionally followed by a facet and subfacet; anything else yields an Error identified as OBX-SubIdFormat.",
            RequirementSource.Dev("Appendix B.8.3 — \"<MDS>.<VMD>.<Channel>.<Metric> [.FACET [.SUBFACET]]\", \"simple dotted decimal numeric identifiers where each number is a nonnegative integer\"")),
        new(ValidationObxSubIdUniquePerOrder, "§3",
            "With the IHE PCD common constraints applied, observations grouped under one observation request must each carry a distinct sub-identifier OBX-4, so that every observation maps unambiguously onto the device containment tree; a repeat within the same group yields an Error identified as OBX-SubIdDuplicate, while the same value under a different observation request is allowed.",
            RequirementSource.Dev("Appendix B.8.3 — \"each OBX in a set grouped within the scope of an OBR segment must have a distinct value of OBX-4\"")),
        new(ValidationObxDeviceCodeIsMdc, "§3",
            "With the IHE PCD common constraints applied, an observation whose sub-identifier marks it as describing a device rather than a measurement — its metric position being zero — must identify that device with a term from the device nomenclature in OBX-3; another coding system there yields an Error identified as OBX-DeviceCode. Observations carrying measurements are not constrained this way, because the framework allows them to fall back to other coding systems.",
            RequirementSource.Dev("Appendix B.8.3 — a device-related OBX \"gives OBX-3 the MDC code for the kind of MDS, VMD, or channel that it is\"; \"Receiving systems shall recognize from such trailing zeros in OBX-4 that the segment is device-related\"")),
        new(ValidationDecMessageType, "§3",
            "With the IHE PCD DEC profile applied, the message type MSH-9 must state all three of its components — message code, trigger event and message structure — naming the observation result message the transaction is defined on; a message giving fewer components yields an Error identified as MSH-FieldValue.",
            RequirementSource.Dev("Appendix B.1, MSH-9 — \"For [PCD-01], this field must contain ORU^R01^ORU_R01\"; §3.1.4.1.1")),
        new(ValidationDecAcknowledgementValues, "§3",
            "With the IHE PCD DEC profile applied, the accept acknowledgement type MSH-15 must be valued AL and the application acknowledgement type MSH-16 must be valued NE; any other value yields an Error. Where a published conformance profile covers the message it states these same values itself, so the finding is identified as Profile-ConstraintViolated and the framework-sourced rule stands down; where no profile covers it, the framework-sourced rule reports MSH-FieldValue.",
            RequirementSource.Dev(
                "Appendix B.1 — MSH-15: \"In [PCD-01], [PCD-04], and [PCD-05] transactions, this field shall be "
                + "valued as AL\"; MSH-16: \"For [PCD-01] and [PCD-05] transactions this field shall be valued as "
                + "NE\". The two lists differ, and [PCD-01] is in both, which is what this DEC requirement rests on")),
        new(ValidationDecUnsupportedSegments, "§3",
            "With the IHE PCD DEC profile applied, the software segment SFT and the additional demographics segment PD1 are not supported, so a message carrying either yields an Error naming that segment — whether that is established by the published conformance profile or, where none covers the message, by the framework text.",
            RequirementSource.Dev("§3.1.4.1.1 static definition — SFT and PD1 are marked X (not supported) with cardinality [0..0]")),
        new(ValidationDecAppliesThePcdCommonLayer, "§3",
            "The IHE PCD DEC profile is defined over the PCD common segment usage, so applying DEC alone also enforces those common constraints rather than only the transaction-specific ones.",
            RequirementSource.Dev("Appendix B \"Common Segment Descriptions\", referenced by the [PCD-01] static definition in §3.1.4.1.1")),
        new(ValidationMsh7IsCompositeUnderV251, "§3",
            "Under HL7 v2.5.1 the message timestamp MSH-7 is a composite whose second component states the degree of precision, so a timestamp carrying that component is accepted and only its first component is read as the time.",
            RequirementSource.Hl7V25("§2.A.77 — TS data type: <Time (DTM)> ^ <Degree of Precision (ID)>", Hl7V25Ch2A)),
        new(ValidationMsh7IsPrimitiveUnderV26, "§3",
            "Under HL7 v2.6 the message timestamp MSH-7 is a plain date/time with no components, so a timestamp carrying a component separator yields an Error identified as TS-DataType.",
            RequirementSource.Hl7V26("§2.14.9.7 — MSH-7 Date/Time of Message is typed DTM, which has no components", Hl7V26Ch2)),
        new(ValidationUnsupportedFieldsFollowTheVersion, "§3",
            "Fields a profile declares unsupported are only checked when the selected HL7 version actually defines them, so the PCD constraints on MSH-22 to MSH-25 apply under v2.6 — where MSH runs to 25 fields — and not under v2.5, where MSH ends at 21.",
            RequirementSource.Hl7V26("§2.14.9 — MSH in v2.6 defines fields 22 to 25 (sending/receiving responsible organization and network address); v2.5 §2.15.9 ends at MSH-21", Hl7V26Ch2)),
        new(ValidationPcdMshRequiredFields, "§3",
            "With the IHE PCD common constraints applied, acknowledgement fields MSH-15 and MSH-16 are required — a missing one yields an Error identified as MSH-Required — in addition to the fields the base standard already requires.",
            RequirementSource.Dev("Appendix B.1, Table B.1-1 — MSH usage: R for MSH-1, 2, 3, 7, 9, 10, 11, 12, 15, 16")),
        new(ValidationPcdRoutingNotRequired, "§3",
            "With the IHE PCD common constraints applied, routing fields MSH-4 to MSH-6 are required only if known, so a message that omits them is not reported as missing — unlike under the IHE ITI common constraints, which require them.",
            RequirementSource.Dev("Appendix B.1, Table B.1-1 — MSH-4, 5, 6 are RE (required if known); only MSH-3 is R")),
        new(ValidationPcdUnsupportedFields, "§3",
            "With the IHE PCD common constraints applied, fields the framework does not support — security MSH-8, continuation pointer MSH-14 and alternate character set handling MSH-20 — must not be valued, and a populated one yields an Error identified as MSH-NotSupported.",
            RequirementSource.Dev("Appendix B.1, Table B.1-1 — MSH-8, 14, 20 are X (not supported)")),
        new(ValidationEncodingChars, "§3",
            "A message whose encoding characters (MSH-2) are not the standard ^~\\& is allowed but flagged as a Warning identified as Encoding-Chars.",
            // The characters are HL7's; only the decision to warn rather than reject is ours, and a requirement
            // about an external fact is sourced to it whatever severity we attach.
            RequirementSource.Hl7V25("§2.5.4 — the encoding characters, whose recommended values are ^~\\&", Hl7V25Ch2)),
        new(ValidationTsDataType, "§3",
            "A message whose MSH-7 is present but not a valid timestamp yields an Error identified as TS-DataType.",
            RequirementSource.Hl7V25("§2.15.9.7 MSH-7 (Date/Time of Message) must be a valid TS (Ch 2A)", Hl7V25Ch2)),
        new(ValidationFieldLength, "§3",
            "A field longer than the maximum its segment's attribute table states for the target's HL7 version yields a Warning identified as Field-Length, naming the field and the maximum. A field whose table states no maximum, and a segment the version does not define, are not reported.",
            // Not a URL-bearing citation: the maxima are the whole attribute-table set, imported per edition
            // rather than quoted per field. The edition matters — MSH-10 is 20 characters in v2.5.1 and 199 in
            // v2.6 — which is why the requirement is stated against "the target's version" rather than a number.
            RequirementSource.Hl7V251(
                "Ch 2-17 — the LEN column of every segment attribute table, e.g. §2.15.9.10 MSH-10 (ST) 20")),
        new(ValidationRequiredSegment, "§3",
            "A message of a known type missing an expected segment, or carrying fewer of one than its structure names, yields one Error per such segment, identified as Required-Segment and naming the segment.",
            RequirementSource.Hl7V25("Ch 3-9 — required segments per message structure (e.g. ADT^A01 -> EVN, PID, PV1); a hand-picked subset")),
        new(ValidationFieldRepetition, "§3",
            "A field carrying a repetition separator where the target's HL7 version does not mark it repeatable yields a Warning identified as Field-Repetition, naming the field. The delimiter-declaring fields MSH-1 and MSH-2 are excluded, as is any field whose attribute table states no optionality.",
            RequirementSource.Hl7V26(
                "Ch 2-17 — the RP/# column of every segment attribute table; §2.5.4 for the delimiters MSH-1 and MSH-2 declare",
                Hl7V26Ch2)),
        new(ValidationFieldRepetitionCount, "§3",
            "A field repeated more times than the maximum its segment's attribute table states for the target's HL7 version yields a Warning identified as Field-RepetitionCount, naming the field and the maximum. A repeating field whose table states no bound is not reported.",
            RequirementSource.Hl7V26(
                "Ch 2-17 — the RP/# column of every segment attribute table, in its bounded form: `Y/n` means the field repeats at most n times, e.g. §2.14.6.17 OBR-17 (Order Callback Phone Number) Y/2",
                Hl7V26Ch2)),
        new(ValidationComponentRequired, "§3",
            "A valued field whose data type the target's HL7 version defines with a required component, where that component is empty or absent, yields a Warning identified as Component-Required, naming the component. An absent field, a field valued with HL7's explicit null, a type of varies, and a field an applied profile governs are not reported.",
            // The Ch 2A component tables, imported per edition rather than quoted per type — the same shape the
            // length and repetition requirements take, and for the same reason. The edition matters here too:
            // TS.1 is required under v2.5.1 and withdrawn under v2.6.
            RequirementSource.Hl7V26(
                "§2.A — the OPT column of every data type's component table, e.g. §2.A.14 CX.1 (ID Number) R and §2.A.36 MSG.3 (Message Structure) R",
                Hl7V26Ch2A)),
        new(ValidationFieldDataType, "§3",
            "A value that does not have the form of the data type the target's HL7 version states for it yields an Error identified as Field-DataType, naming the element. NM and SI are judged for their lexical form, DTM and DT for naming a real instant. TM, the table-coded and free-text types, and varies are not judged; MSH-7 is judged by TS-DataType instead, and an element an applied profile types is judged by Profile-DataType.",
            // The DT column of the same imported tables the length, repetition and component requirements read,
            // plus Ch 2A for the forms themselves. The edition matters here as everywhere: DG1-12 is NM under
            // v2.5.1 and withdrawn without a type under v2.6.
            RequirementSource.Hl7V26(
                "§2.A.41 NM (numeric); §2.A.68 SI (sequence id); §2.A.22 DTM (date/time) and §2.A.21 DT (date) — a value naming a real instant to the precision it states",
                Hl7V26Ch2A)),
        new(ValidationFieldCode, "§3",
            "A value in a field the target's HL7 version types ID, drawn from an HL7-defined table that version states values for, which is not one of those values, yields an Error identified as Field-Code, naming the field and the table. An IS-typed field, a table the standard leaves to the site or that this build does not carry, an absent value, HL7's explicit null, and a field an applied profile binds are not reported.",
            // ID and IS are the standard's own marker for which kind of table a field draws on, which is what
            // decides the scope; the values themselves come from the code tables the same import reads.
            RequirementSource.Hl7V26(
                "§2.A.34 ID (coded value for HL7-defined tables) against §2.A.36 IS (coded value for user-defined tables); e.g. §2.14.9.15 MSH-15 (Accept Acknowledgment Type) drawing on HL7 Table 0155 (AL, ER, NE, SU)",
                Hl7V26Ch2A)),
        new(ValidationObxValueForm, "§3",
            "An OBX-5 observation value that does not have the form of the data type named in its own OBX-2 yields an Error identified as OBX-ValueForm, naming the element. A composite value type is resolved to its components and each is judged. A free-text value type, an absent OBX-2, and a value type the target's HL7 version does not define are not judged. Unlike the other base rules this one still applies under an applied profile, because the profiles type OBX-5 as a placeholder deferring to OBX-2; it stands down only where a profile states a real data type for the field.",
            // OBX-2 is the field HL7 makes responsible for saying what OBX-5 is, which is why the segment
            // definition types OBX-5 as 'varies' and no attribute table can answer for it.
            RequirementSource.Hl7V26(
                "§7.4.2.2 OBX-2 (Value Type) names the data type of OBX-5, whose own entry is typed 'varies' for that reason; §2.A for the forms of the types it can name",
                Hl7V26Ch2A)),
        new(ValidationObxComponentRequired, "§3",
            "An OBX-5 observation value that leaves empty a component the data type named in its own OBX-2 marks required yields an Error identified as OBX-ComponentRequired, naming the component. Like OBX-ValueForm and unlike Component-Required, it still applies under an applied profile, because the profiles type OBX-5 as a placeholder deferring to OBX-2; it stands down only where a profile states a real data type for the field.",
            // The same Ch 2A component tables Component-Required reads, reached through OBX-2 because the
            // segment table types OBX-5 as varies and so states nothing about its parts.
            RequirementSource.Hl7V26(
                "§7.4.2.2 OBX-2 (Value Type) names the data type of OBX-5; §2.A for the OPT column of that type's component table, e.g. §2.A.40 NA.1 (Value1) R",
                Hl7V26Ch2A)),
        new(ValidationSegmentIdIsKnownOrLocal, "§3",
            "A segment whose id the target's HL7 version does not define, and which is outside the Z range reserved for locally defined segments, yields a Warning identified as Segment-Unknown. A segment an applied profile names is not reported, even where the base version does not define it.",
            RequirementSource.Hl7V26(
                "§2.5.2 — all segment ID codes beginning with the letter Z are reserved for locally defined segments, and no such codes will be defined within the HL7 Standard",
                Hl7V26Ch2)),
        new(ValidationMessageStructureCode, "§3",
            "A message whose MSH-9 carries a message structure component (MSH-9.3) that is not the structure its message code and trigger event are carried by yields an Error identified as MSH-MessageStructure. A structure component that is absent disagrees with nothing and is not checked here; that it is required at all is VAL-ComponentRequired's claim, from the MSG component table.",
            // Stated per trigger event by the chapter that owns it rather than by one table, which is why the map
            // is sourced entry by entry. A04 is the entry that proves it is not mechanically CODE_EVENT, and
            // A28/A31 and Q22/Q23 each show the same many-to-one shape from the other direction.
            //
            // Cited to v2.5.1 for all eleven rather than six to v2.5 and five to v2.5.1: a RequirementSource
            // names one authority, and splitting would put one rule in two rows of the traceability matrix,
            // differing only by which edition happened to be readable. The six older entries were re-verified in
            // v2.5.1 at unchanged section numbers before the citation moved. No URL — the public mirror the
            // other HL7 citations use covers v2.5's Chapter 2 alone.
            RequirementSource.Hl7V251(
                "§3.3.1 ADT^A01^ADT_A01, §3.3.4 ADT^A04^ADT_A01, §3.3.8 ADT^A08^ADT_A01, §3.3.28 ADT^A28^ADT_A05, §3.3.31 ADT^A31^ADT_A05, §3.3.40 ADT^A40^ADT_A39, §3.3.57 QBP^Q22^QBP_Q21, §3.3.58 QBP^Q23^QBP_Q21, §4.4.1 ORM^O01^ORM_O01, §7.3.1 ORU^R01^ORU_R01, §9.5.2 MDM^T02^MDM_T02")),
        new(ValidationUnknownTypeNotSegmentChecked, "§3",
            "A message whose type is not a known type is not checked for required segments, so unsupported types do not produce false failures.",
            RequirementSource.InternalDesign),
        new(ValidationCleanMessageYieldsNothing, "§3",
            "A conforming message produces no validation results.",
            RequirementSource.InternalDesign),
        new(AckParsesOriginalModeCodes, "§4.1",
            "An acknowledgement carrying original-mode AA, AE or AR is read as accept, error or reject respectively.",
            RequirementSource.Ihe("§C.2.3 — original acknowledgement mode: AA / AE / AR")),
        new(AckParsesEnhancedModeAliases, "§4.1",
            "An acknowledgement carrying enhanced-mode CA, CE or CR is read as the same outcome as AA, AE or AR.",
            RequirementSource.Ihe("§C.2.3 — enhanced acknowledgement mode: CA / CE / CR")),
        new(AckUnparseableIsNoAck, "§4.1",
            "An absent or unreadable acknowledgement is reported as no-acknowledgement rather than as success.",
            RequirementSource.InternalDesign),
        new(AckRequiresMsa, "§4.1",
            "An acknowledgement carries an MSA segment; one without it is reported as failing validation.",
            RequirementSource.Hl7V25("§2.13.1 — the ACK message structure is MSH, [SFT], MSA, [ERR]", Hl7V25Ch2)),
        new(AckCorrelatesToTheMessageSent, "§4.1",
            "An acknowledgement whose MSA-2 does not name the control id of the message just sent is reported, so a sender learns when it has been answered about something else.",
            RequirementSource.Hl7V25("§2.15.8 — MSA-2 (Message Control ID) identifies the message being acknowledged", Hl7V25Ch2)),
        new(AckBuildEchoesControlId, "§4.2",
            "A generated acknowledgement echoes the inbound message's control id (MSH-10) in MSA-2, so the sender can correlate it.",
            RequirementSource.Hl7V25("§2.15.8 — MSA-2 (Message Control ID) echoes the MSH-10 being acknowledged", Hl7V25Ch2)),
        new(AckBuildSwapsRouting, "§4.2",
            "A generated acknowledgement swaps the routing fields, so it is addressed back to whoever sent the message.",
            RequirementSource.Hl7V25("§2.9 — a response is addressed to the original sender (sending/receiving fields reversed)", Hl7V25Ch2)),
        new(AckBuildReflectsValidationOutcome, "§4.2",
            "A generated acknowledgement reports accept for a clean message and error for one that fails validation.",
            RequirementSource.Hl7V25("§2.9.2 — application acknowledgement reflects the processing outcome", Hl7V25Ch2)),
        new(AckBuildUsesTheRequestedAcknowledgementClass, "§4.2",
            "A generated acknowledgement answers in the class the sender asked for: a message requesting an accept acknowledgement is answered with a commit code, while one that requests none keeps the original-mode application code. It names the trigger event it answers in its own message type, and declines acknowledgement of itself.",
            RequirementSource.Nist("PCD Revision 10.0 2025 ACK^R01^ACK profile and its reference message, which pairs an ORU valued MSH-15 AL with an acknowledgement valued MSA-1 CA and MSH-15/16 NE")),
        new(AckSuppressedWhenNoneRequested, "§4.2",
            "The receiver stays silent only when the sender requested no acknowledgement of any kind — an accept type (MSH-15) of NE together with an application type (MSH-16) of NE or absent. A request for either an accept or an application acknowledgement is still answered, and original mode (no MSH-15) is answered as before.",
            RequirementSource.Hl7V26("§2.14.9.15 MSH-15 Accept & §2.14.9.16 MSH-16 Application Acknowledgment Type (HL7 Table 0155); §2.9.3 — an accept-acknowledgement type of NE returns no accept acknowledgement, and original mode is equivalent to the enhanced NE/AL pair, so silence is correct only when neither an accept nor an application acknowledgement was requested", Hl7V26Ch2)),
        new(AckCodesArePublished, "§4",
            "The acknowledgement wire codes are the values HL7 mandates; their exact strings cannot change silently.",
            // Tagged InternalDesign while its own text said "the values HL7 mandates" — the misrepresentation
            // RequirementSource exists to prevent, running the other way.
            RequirementSource.Hl7V25("§2.15.8 MSA-1 Acknowledgment Code — Table 0008", Hl7V25Ch2)),
        new(AckConditionCodesArePublished, "§4",
            "The acknowledgement-condition wire values (HL7 Table 0155: AL / NE / ER / SU) are the values HL7 mandates; their exact strings cannot change silently.",
            // Likewise: the description named the table it traces to while the source said we invented it.
            RequirementSource.Hl7V25("§2.15.9.15-16 MSH-15/16 — Table 0155 Accept/Application Acknowledgment Conditions", Hl7V25Ch2)),

        new(FramingMllpWrapsAndExtracts, "§5.1",
            "Over MLLP a message is wrapped in the start/end block markers on send, and those markers are stripped on receive.",
            RequirementSource.Mllp("§2 — message framing: start-block 0x0B, payload, then end-block 0x1C and carriage return 0x0D")),
        new(FramingMllpBuffersPartialReads, "§5.1",
            "Over MLLP a message split across multiple TCP reads is reassembled into one message rather than truncated.",
            RequirementSource.Mllp("§2 — the block is delimited by a start-block byte and an end-block/carriage-return pair; a reader accumulates until the end block")),
        new(FramingMllpSeparatesBackToBackMessages, "§5.1",
            "Over MLLP two messages arriving in a single TCP read are recovered as two separate messages, so a busy sender loses nothing.",
            RequirementSource.Mllp("§2 — each message is one independently delimited start-block/end-block frame")),
        new(FramingMllpResyncsOnStartBlock, "§5.1",
            "Over MLLP a start block arriving inside an open frame discards the unfinished frame and begins a new one, so a message cut off mid-write is never delivered glued to the next.",
            RequirementSource.InternalDesign),
        new(FramingMllpBoundsFrameSize, "§5.1",
            "Over MLLP a frame whose payload exceeds 16 MiB without an end block ends the connection rather than being buffered without limit, and bytes outside a frame are discarded as they arrive.",
            RequirementSource.InternalDesign),
        new(FramingRawSendsUnframed, "§5.2",
            "Over the raw TCP codec a message is sent with no framing markers added.",
            RequirementSource.InternalDesign),
        new(FramingTcpPeerCloseFailsTheSend, "§5.1",
            "Over a TCP codec, MLLP or raw, a peer that closes the connection before its acknowledgement arrives fails the send by name (PeerClosed) rather than reading as no acknowledgement, so the stream sending it goes to Error.",
            RequirementSource.InternalDesign),
        new(FramingDatagramIsOneMessagePerPacket, "§5.3",
            "Over UDP each datagram carries exactly one whole message.",
            RequirementSource.InternalDesign),
        new(FramingHttpPostsAndReadsBody, "§5.4",
            "Over HTTP a message is sent as the request body and the acknowledgement is read from the response body.",
            RequirementSource.InternalDesign),
        new(FramingHttpReadsWholeBodyUpToBound, "§5.4",
            "Over HTTP a request body or response body is read whole however many reads it spans, up to the same 16 MiB bound MLLP holds, and a body past that bound is refused rather than truncated.",
            RequirementSource.InternalDesign),
        new(GenerationPdqQueryNamesItsQuery, "§8.2",
            "A generated PDQ query (QBP^Q22) names the query \"IHE PDQ Query\" in QPD-1 and populates no other component of it, and states its search in QPD-3 as parameter expressions, each a PID or PD1 field path and a value, never naming PID-3.1 without PID-3.4.",
            RequirementSource.IheIti("Rev 20.2 §3.21.4.1.2.2 QPD Segment — QPD-1 Message Query Name; §3.21.4.1.2.3 Populating QPD-3 Demographics Fields", "ITI-21.html")),
        new(GenerationPixQueryNamesItsQuery, "§8.2",
            "A generated PIX query (QBP^Q23) names the query \"IHE PIX Query\" in QPD-1 and carries a single patient identifier in QPD-3, with its assigning authority (QPD-3.4) valued by namespace id or by universal id and type.",
            RequirementSource.IheIti("Rev 20.2 §3.9.4.1.2.2 QPD Segment — QPD-1 Message Query Name; QPD-3 Person Identifier and its assigning authority", "ITI-9.html")),
        new(GenerationInstancesNumberedBySetId, "§8.2",
            "Where a generated message carries several instances of a segment that has a set id, the instances number themselves 1, 2, 3 … in document order in that set id.",
            RequirementSource.Hl7V26("Ch 2A §2.A.72 SI — sequence ID: \"a non-negative integer in the form of a NM field\", used for the sequence number of a segment's occurrence within the message")),
        new(GenerationObservationsDistinctSubIds, "§8.2",
            "Where a generated PCD device report carries several observations under one order, each OBX carries a distinct OBX-4 containment path.",
            RequirementSource.Dev("Appendix B.8.3 — \"each OBX in a set grouped within the scope of an OBR segment must have a distinct value of OBX-4\"")),
        new(GenerationPumpEventIsItsTransaction, "§8.2",
            "A generated IPEC infusion pump event names the ORU R42 trigger and the observation-result structure it reuses in MSH-9, and states AL and NE as its accept and application acknowledgement types.",
            RequirementSource.Nist("PCD Revision 10.0 2025 profile for [PCD-10] — MSH_PCD10 constraints: MSH-9.1 'ORU', MSH-9.2 'R42', MSH-9.3 'ORU_R01', MSH-15 'AL', MSH-16 'NE'")),
        new(GenerationInfusionOrderIsItsTransaction, "§8.2",
            "A generated PIV infusion order names the RGV O15 trigger and structure in MSH-9, and asks for application acknowledgement, AL, in MSH-16.",
            RequirementSource.Nist("PCD Revision 10.0 2025 profile for [PCD-03] RGV^O15 — MSH_PCD3-RGV constraints: MSH-9.1 'RGV', MSH-9.2 'O15', MSH-9.3 'RGV_O15', MSH-15 'AL', MSH-16 'AL'")),
        new(GenerationIdcResultNamesIdco, "§8.2",
            "A generated IDCO observation result names IDCO's own profile in MSH-21 rather than DEC's, which publishes the same message type.",
            RequirementSource.Nist("PCD Revision 10.0 2025 profile for [PCD-09] — MSH_PCD09-21 admits the universal id 1.3.6.1.4.1.19376.1.6.4.9 or 1.3.6.1.4.1.19376.1.6.1.9.1, of type ISO")),

    ];

    #endregion
}
