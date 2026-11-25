namespace SynapticLens.Hl7.Core;

/// <summary>
/// Stable rule identifiers emitted as <see cref="Models.ValidationResult.RuleName"/> by
/// <see cref="Hl7Validator"/>. The values are a published contract the UI and downstream consumers key off,
/// so changing one is a breaking change; <c>ContractConstantsTests</c> pins each value and fails the build.
/// </summary>
public static class ValidationRules
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public const string MshRequired = "MSH-Required";
    public const string MshNotSupported = "MSH-NotSupported";
    public const string MshFieldValue = "MSH-FieldValue";

    /// <summary>
    /// MSH-9.3 names a message structure other than the one that carries this message code and trigger event.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="MshFieldValue"/>, which reports the whole of MSH-9 against the transactions an
    /// applied profile publishes. This one answers under a base target, where no profile states anything, and
    /// stands down wherever a profile pins the field so that one defect is reported once.
    /// </remarks>
    public const string MshMessageStructure = "MSH-MessageStructure";

    public const string SegmentNotSupported = "Segment-NotSupported";

    /// <summary>
    /// A segment id the target's HL7 version does not define, outside the range reserved for local use.
    /// </summary>
    /// <remarks>
    /// A <b>Warning</b>, and the severity follows the text rather than the consequence. §2.5.2 says segment ids
    /// beginning with <c>Z</c> "are reserved for locally defined segments" and that HL7 will define none itself
    /// — a reservation, not a requirement that every local segment use it. So an unrecognised id is reported as
    /// unrecognised; calling it an Error would assert a prohibition the standard does not contain.
    /// <para>
    /// <b>Version-keyed, and profile-aware.</b> The id is checked against the target edition's own segment index
    /// (<see cref="Hl7Definitions.IsStandardSegment"/>), so a segment v2.6 adds is correctly unknown under
    /// v2.5.1. An applied profile naming the segment stands the rule down, which is not a nicety: IHE's PCIM
    /// profiles carry <c>PRT</c>, imported from an edition later than v2.6, and both of their published
    /// reference messages would otherwise be reported.
    /// </para>
    /// <para>
    /// Distinct from <see cref="ProfileLocalSegment"/>, which asks whether a segment was <em>deliberately</em>
    /// local so that structure resolution standing down is expected. This asks whether the id is known at all.
    /// Two questions that look alike: a misspelt <c>PIDD</c> is unknown here and is <em>not</em> excused there.
    /// </para>
    /// </remarks>
    public const string SegmentUnknown = "Segment-Unknown";
    public const string ObxSubIdFormat = "OBX-SubIdFormat";
    public const string ObxSubIdDuplicate = "OBX-SubIdDuplicate";
    public const string ObxDeviceCode = "OBX-DeviceCode";
    public const string MdcUnknownCode = "MDC-UnknownCode";
    public const string MdcCodeNameMismatch = "MDC-CodeNameMismatch";
    public const string MdcTermStatus = "MDC-TermStatus";
    public const string MdcUnitNotListedForMetric = "MDC-UnitNotListedForMetric";
    public const string MdcUcumUnitMismatch = "MDC-UcumUnitMismatch";

    /// <summary>
    /// An observation value is not among those the nomenclature enumerates for its observation identifier.
    /// </summary>
    public const string MdcValueNotListedForMetric = "MDC-ValueNotListedForMetric";

    /// <summary>
    /// An observation site (OBX-20) is not among those the nomenclature lists for its observation identifier.
    /// </summary>
    public const string MdcBodySiteNotListedForMetric = "MDC-BodySiteNotListedForMetric";

    public const string ObxAlertResultStatus = "OBX-AlertResultStatus";
    public const string ProfileSegmentNotSupported = "Profile-SegmentNotSupported";
    public const string ProfileSegmentRequired = "Profile-SegmentRequired";
    public const string ProfileFieldRequired = "Profile-FieldRequired";
    public const string ProfileFieldNotSupported = "Profile-FieldNotSupported";
    public const string ProfileCodeNotInValueSet = "Profile-CodeNotInValueSet";
    public const string ProfileConstraintViolated = "Profile-ConstraintViolated";

    /// <summary>
    /// A value does not have the lexical form of the primitive data type the applied profile states for it.
    /// </summary>
    /// <remarks>
    /// An <b>Error</b>, and a verdict on the message: the profile states the element's type, and the value is not
    /// one. It applies at field, component and subcomponent scope, wherever the profile's own type definitions
    /// reach.
    /// <para>
    /// <b>Two types only</b> — <c>NM</c> and <c>SI</c>. Not a first instalment of a longer list, but what is
    /// left once the overlaps are removed: every embedded profile states a <c>format</c> constraint on its
    /// <c>DTM</c>, <c>DT</c> and <c>TM</c> definitions, so those are already reported as
    /// <see cref="ProfileConstraintViolated"/> and a second rule would report one defect twice; <c>ID</c> and
    /// <c>IS</c> are table-coded, which is <see cref="ProfileCodeNotInValueSet"/>'s claim; and the string types
    /// have no form to check. See <c>Hl7PrimitiveTypes</c> for the grammars.
    /// </para>
    /// <para>
    /// The publisher's artefacts encode the date formats and say nothing about numbers, so this reports what
    /// NIST's own tooling does not. The authority is HL7 v2.6 Chapter 2A rather than IHE, which is the same
    /// standing the OBX-4 uniqueness rule already has.
    /// </para>
    /// </remarks>
    public const string ProfileDataType = "Profile-DataType";

    /// <summary>
    /// A message could not be resolved against its profile's published structure, so only the checks that hold
    /// regardless of position were run.
    /// </summary>
    /// <remarks>
    /// A <b>Warning</b>, and about the analysis rather than the message, because three causes are
    /// indistinguishable here: the message does not fit the structure, the matcher does not cover its shape, or
    /// the structure needs backtracking the matcher deliberately does not do. A locally-defined Z-segment —
    /// perfectly legitimate — also lands here. Reporting it as an error would claim the first when it may be any
    /// of them; reporting nothing is what left a message the validator could barely check looking cleaner than
    /// one it checked fully.
    /// </remarks>
    public const string ProfileStructureUnresolved = "Profile-StructureUnresolved";

    /// <summary>
    /// A locally defined segment stopped the message being placed, so positional checking stood down.
    /// </summary>
    /// <remarks>
    /// Split out of <see cref="ProfileStructureUnresolved"/> for one reason: HL7 reserves segment ids beginning
    /// with <c>Z</c> for local use, so a message carrying one is conformant, and the undifferentiated rule
    /// reported it exactly as it reported a misordered message.
    /// <para>
    /// <b>Measured, not assumed.</b> A trailing Z-segment fails to place in every one of the eleven published
    /// reference messages tested, so the rule could never have become an Error without reporting every message
    /// that carries a local extension. Isolating this case is what leaves the rest promotable; see
    /// <c>design.md</c> for the measurement.
    /// </para>
    /// <para>
    /// Deliberately narrower than "a segment the structure does not mention". A standard segment the profile
    /// simply does not use — an <c>EVN</c> in an <c>ORU^R01</c> — is <em>not</em> excused: it is not locally
    /// defined, it is a segment that does not belong in this message, and it stays with
    /// <see cref="ProfileStructureUnresolved"/> where it can still be argued into an Error later. Both
    /// conditions are required, so a profile that does place a Z-segment still reports a misplaced one normally.
    /// </para>
    /// <para>
    /// Distinct from <see cref="SegmentNotSupported"/>, which is a segment the profile <em>does</em> name and
    /// marks not-supported. That is a violation; this is a limit on what could be checked.
    /// </para>
    /// </remarks>
    public const string ProfileLocalSegment = "Profile-LocalSegment";

    /// <summary>
    /// A segment the profile does place appeared where its published structure cannot accept it.
    /// </summary>
    /// <remarks>
    /// The ordering claim, and an <b>Error</b> — the first finding split out of
    /// <see cref="ProfileStructureUnresolved"/> that is a verdict on the message rather than a note about the
    /// analysis. The profile has positively stated where the segment may sit, and the message put it elsewhere.
    /// <para>
    /// <b>Sound but incomplete, and the promotion rests on the first half being measured.</b> Every message
    /// shape the thirteen embedded structures admit places — generated from those structures independently of
    /// the matcher, and asserted on every run by
    /// <c>ProfileStructureCoverageTests.TheMatcherPlacesWhatTheStructuresDescribeAndRejectsWhatTheyDoNot</c> —
    /// so a failure to place is not the matcher running out of shapes it covers. Backtracking is therefore not
    /// a prerequisite; it would only reduce what this rule <em>misses</em>. And it misses plenty: a
    /// misordering a repeating group can absorb reads as the next instance, so 87% of single transpositions are
    /// caught rather than all of them. Silence claims nothing; only firing does.
    /// </para>
    /// <para>
    /// Two neighbouring cases are deliberately <em>not</em> this rule, each because something else already says
    /// it better. A segment the structure never mentions is <see cref="ProfileStructureUnresolved"/> (or
    /// <see cref="ProfileLocalSegment"/> where it is locally defined): the profile is silent about it, and
    /// silence is weaker evidence than a stated position — an export that under-models a segment would otherwise
    /// be reported as a defect in the message. A segment the profile marks unsupported everywhere is
    /// <see cref="ProfileSegmentNotSupported"/> alone, since both are true of such a message and one defect is
    /// reported once.
    /// </para>
    /// </remarks>
    public const string ProfileSegmentOrder = "Profile-SegmentOrder";

    /// <summary>
    /// Several applied profiles publish this message's type and the message does not say which it follows, so
    /// one was assumed.
    /// </summary>
    /// <remarks>
    /// A <b>Warning</b>, and about the choice rather than the message, for the same reason
    /// <see cref="ProfileStructureUnresolved"/> is: the verdict that follows is a real verdict, just possibly
    /// against the wrong authority, and nothing else would say so. DEC and IDCO both publish
    /// <c>ORU^R01^ORU_R01</c> and a target may apply both — the profile identifier in MSH-21 is what normally
    /// decides, so this fires only when the message carries none, or carries one no applied profile admits.
    /// <para>
    /// Reported per message rather than as a warning on the target, because a target applying both profiles is
    /// perfectly serviceable: every message that identifies itself is judged correctly, and only the ones that
    /// do not are in doubt.
    /// </para>
    /// </remarks>
    public const string ProfileAmbiguous = "Profile-Ambiguous";
    /// <summary>
    /// An acknowledgement's MSA-2 names a different message than the one it is answering.
    /// </summary>
    /// <remarks>
    /// Raised by <see cref="AckInspector"/> rather than by <see cref="Hl7Validator"/>, because it is the one
    /// check here that needs *two* messages: the validator sees a message in isolation and cannot know what was
    /// sent. Published alongside the others because a rule id is part of the contract either way.
    /// </remarks>
    public const string AckControlIdMismatch = "ACK-ControlIdMismatch";
    public const string WcmSubIdRequired = "WCM-SubIdRequired";
    public const string WcmObservationIdRequired = "WCM-ObservationIdRequired";

    /// <summary>
    /// A waveform attribute observation carries a value type other than the one the supplement states for it.
    /// </summary>
    /// <remarks>
    /// An <b>Error</b>, and the first rule here about what a waveform observation <em>contains</em> rather than
    /// which of its fields are present. The supplement gives each attribute its own segment table naming the
    /// value type — a sample rate is <c>NM</c>, a data range <c>NR</c>, a colour <c>NA</c> — and a consumer that
    /// reads a range where a number is stated cannot interpret the waveform.
    /// <para>
    /// Matched on the attribute's MDC <em>reference id</em>, never its numeric code: the supplement's own
    /// examples write one attribute as <c>67945^MDC_ATTR_SA_MSMT_RES^MDC</c> and another as
    /// <c>^MDC_ATTR_SAMPLE_RATE^MDC</c>, so a code-keyed rule would silently cover half the set.
    /// </para>
    /// <para>
    /// <b>Position is deliberately not checked.</b> The supplement's containment hierarchy assigns each
    /// attribute a facet slot, and its own worked examples disagree with that table — one omits the sample count
    /// and shifts the rest up, another places the resolution attribute in the sampling slot. A positional rule
    /// would report the publisher's own messages, so only the value type is claimed here.
    /// </para>
    /// </remarks>
    public const string WcmAttributeValueType = "WCM-AttributeValueType";

    /// <summary>
    /// A waveform observation whose samples cannot be placed in time, because none of the supplement's three
    /// timing options resolves for it.
    /// </summary>
    /// <remarks>
    /// The options are start time from <c>OBX-14</c> plus a sampling period or rate; start time from
    /// <c>OBR-7</c> plus a sampling period or rate; or start <em>and</em> end time from <c>OBR-7</c> and
    /// <c>OBR-8</c>, where the rate follows from the number of samples and, in the supplement's words, "does not
    /// require any additional attributes to define waveform timing". A sampling attribute anywhere in the order's
    /// scope satisfies the first two, since the supplement lets one stand for every waveform segment under an
    /// <c>OBR</c>.
    /// <para>
    /// <b>A Warning, and the severity follows the text rather than the consequence.</b> Every obligation in that
    /// section is on an <em>actor</em> — a Device Observation Reporter "may use any option", a Consumer "must
    /// support all options" and "shall use the first matching option". No sentence puts a <c>shall</c> on the
    /// message, so an Error would be this build inventing one. What is true, and what the finding says, is that a
    /// consumer has nothing to time these samples with.
    /// </para>
    /// <para>
    /// Reported per waveform observation rather than per order, so each finding names the occurrence it is about.
    /// A waveform observation is recognised by content — value type <c>NA</c> carrying samples, under an
    /// observation identifier that is not one of the module's own attributes — never by its position in the
    /// containment hierarchy, whose numbering the supplement's own examples contradict.
    /// </para>
    /// </remarks>
    public const string WcmWaveformTimingUnresolved = "WCM-WaveformTimingUnresolved";
    public const string EncodingChars = "Encoding-Chars";
    public const string TsDataType = "TS-DataType";
    public const string FieldLength = "Field-Length";

    /// <summary>
    /// A field carrying a repetition separator where the target version's attribute table does not repeat it.
    /// </summary>
    /// <remarks>
    /// A <b>Warning</b>, matching <see cref="FieldLength"/>: the same attribute table, the same kind of claim,
    /// and the same reality that receivers commonly accept it. What it catches is a receiver being handed two
    /// values where the standard promises one.
    /// <para>
    /// <b>Two silences, both forced by the publishers' own messages.</b> <c>MSH-1</c> and <c>MSH-2</c> are
    /// excluded because they <em>declare</em> the delimiters — MSH-2 is literally <c>^~\&amp;</c>, so the
    /// separator inside it is the declaration rather than a repetition, and that alone accounted for ten of
    /// twelve naive findings across the reference corpus. And a field whose table states <b>no optionality</b>
    /// is skipped: where the table declines to say whether a field is required, optional or conditional, it is
    /// not constraining the field, so reading its <c>RP/#</c> column as normative claims more than the table
    /// does. <c>QPD-3</c>
    /// is that case — Chapter 5 reserves sequence 3 and above for user parameters whose cardinality the Query
    /// Profile governs, and the attribute table signals as much by leaving the column blank.
    /// </para>
    /// <para>
    /// <b>No profile stand-down, because none is expressible.</b> The imported IHE profiles carry usage but not
    /// cardinality, so a profile widening a field's repetition could not be honoured. Nothing in the corpus
    /// exercises it; stated here rather than implied.
    /// </para>
    /// </remarks>
    public const string FieldRepetition = "Field-Repetition";

    /// <summary>
    /// A field repeated more times than the bound its own edition's attribute table states for it.
    /// </summary>
    /// <remarks>
    /// <see cref="FieldRepetition"/>'s neighbour, reading the other half of the same <c>RP/#</c> column: that one
    /// asks whether a field may repeat at all, this one whether it may repeat this often. They cannot both fire,
    /// since a bounded field is by definition a repeating one.
    /// <para>
    /// A <b>Warning</b>, matching its neighbour and for the same reason — the same column, the same kind of
    /// claim, and the same reality that receivers cope.
    /// </para>
    /// <para>
    /// <b>Narrow, and the number is worth carrying.</b> 34 elements state a bound in v2.5.1 and 35 in v2.6, of
    /// which four sit in segments this build routinely handles: <c>OBR-17</c> and <c>ORC-14</c> (callback phone,
    /// at most two), <c>PID-38</c> and <c>ERR-6</c>. HL7 writes the bound as <c>Y/n</c>, so an importer that
    /// reads only a bare number captures none of them.
    /// </para>
    /// <para>
    /// <b>Not exercised by the reference corpus</b>, which values no bounded field at all — so this rests on its
    /// own conformance test rather than on the publishers' messages agreeing with it.
    /// </para>
    /// </remarks>
    public const string FieldRepetitionCount = "Field-RepetitionCount";

    /// <summary>
    /// A valued composite field leaving empty a component its own edition's data type table marks required.
    /// </summary>
    /// <remarks>
    /// A <b>Warning</b>, matching <see cref="FieldLength"/> and <see cref="FieldRepetition"/> — the same
    /// imported tables and the same kind of claim, read one level deeper. It reaches <b>183 of v2.6's 2,466
    /// fields</b>: 52 components across 35 of its 77 composite types are marked required, 53 under v2.5.1. What
    /// it catches is a composite that looks populated and is not — a <c>PID-3</c> of <c>^^^FAC^MR</c> naming an
    /// assigning authority for an identifier it never gives.
    /// <para>
    /// <b>The field must be valued.</b> An absent field is the presence rules' claim, and HL7's explicit null
    /// (<c>""</c>) states that a value is to be deleted rather than omitting one, so neither is this rule's
    /// business. Keeping that boundary is what stops one defect being reported twice.
    /// </para>
    /// <para>
    /// <b><c>varies</c> and the reserved positions need no exclusion, because the tables already state none.</b>
    /// Neither edition publishes a component table for <c>varies</c> — the type governing <c>OBX-5</c>, whose
    /// shape is whatever <c>OBX-3</c> names — and a reserved position carries no data type at all. Both
    /// therefore resolve to no components and the rule says nothing, which is the same answer an explicit check
    /// would give with a branch nothing could reach. Asserted rather than assumed: see the <c>OBX-5</c> case in
    /// the conformance suite.
    /// </para>
    /// <para>
    /// <b>A field an applied profile governs stands down.</b> The profile walk descends into components already
    /// and reports a missing required one as <see cref="ProfileFieldRequired"/>. Both firing would report one
    /// defect twice — and the profile's usage is the authoritative one for a message claiming it, so a profile
    /// relaxing a component HL7 marks required must win rather than be contradicted.
    /// </para>
    /// <para>
    /// <b>Components only, not subcomponents.</b> Thirteen required components are themselves composite, so the
    /// walk could recurse; that is a second claim and is not made here.
    /// </para>
    /// </remarks>
    public const string ComponentRequired = "Component-Required";

    /// <summary>
    /// A value that does not have the form of the data type its own edition states for it.
    /// </summary>
    /// <remarks>
    /// The fourth rule over the imported attribute tables, reading the <c>DT</c> column that sits between the
    /// two <see cref="FieldLength"/> and <see cref="FieldRepetition"/> read. It closes a gap that was narrow and
    /// real: <see cref="ProfileDataType"/> asks this question already, but only where a profile is applied, so
    /// against plain v2.6 nothing looked at any value's form except <c>MSH-7</c>.
    /// <para>
    /// <b>An Error, unlike its three table-reading neighbours, and the severity follows the kind of claim rather
    /// than the source of it.</b> Length, repetition and missing components are structural leniencies the world
    /// tolerates — receivers truncate, split and cope — which is why those are Warnings. A receiver handed
    /// <c>12O</c> where the standard promises a number does not cope; it fails. That puts this with the two
    /// existing value-form rules, <see cref="ProfileDataType"/> and <see cref="TsDataType"/>, both Errors. The
    /// evidence it is safe is that all thirteen publisher reference messages pass it.
    /// </para>
    /// <para>
    /// <b>Four types are judged</b> — <c>NM</c> and <c>SI</c> through
    /// <see cref="Hl7PrimitiveTypes.IsMalformed"/>, <c>DTM</c> and <c>DT</c> through
    /// <see cref="Hl7PrimitiveTypes.IsMalformedTimestamp"/>. <c>TM</c> is excluded there and says why.
    /// <c>ID</c> and <c>IS</c> are table-coded, so their values are <see cref="FieldCode"/>'s claim rather than
    /// a matter of form; <c>ST</c>, <c>TX</c> and <c>FT</c> are free text with no form to have; and
    /// <c>varies</c> states nothing, its real type coming from <c>OBX-2</c>, which <see cref="ObxValueForm"/>
    /// reads.
    /// </para>
    /// <para>
    /// <b>Two stand-downs.</b> <c>MSH-7</c> is judged by <see cref="TsDataType"/>, which makes the same claim
    /// and is reached by two different paths — a bare <c>DTM</c> field under v2.6, and component 1 of the
    /// composite <c>TS</c> under v2.5.1 — so both are excluded. And a field an applied profile states a data
    /// type for belongs to <see cref="ProfileDataType"/>, the profile's definition being the authoritative one
    /// for a message claiming it.
    /// </para>
    /// </remarks>
    public const string FieldDataType = "Field-DataType";

    /// <summary>
    /// A value an edition's own code table does not define, in a field that edition types <c>ID</c>.
    /// </summary>
    /// <remarks>
    /// The vocabulary claim <see cref="FieldDataType"/> leaves open, and the last of the attribute table's
    /// columns to be read. <see cref="ProfileCodeNotInValueSet"/> asks it already — but only where a profile is
    /// applied, and only for the bindings that profile happens to state, so against plain v2.6 a field bound to
    /// an HL7 table could carry anything at all.
    /// <para>
    /// <b>The scope is HL7's own type semantics, not a preference.</b> <c>ID</c> is the data type for values
    /// drawn from an <em>HL7-defined</em> table and <c>IS</c> for a <em>user-defined</em> one, whose values are
    /// site-specific and so cannot be enforced without reporting conformant messages. Only <c>ID</c> is judged.
    /// v2.6 types 206 fields that way and the import carries the table for 200 of them; v2.5.1, 176 of 202.
    /// </para>
    /// <para>
    /// <b>An Error</b>, matching <see cref="ProfileCodeNotInValueSet"/>, which makes the identical claim from a
    /// profile's value set rather than the standard's table. The evidence that is safe is the same evidence as
    /// for <see cref="FieldDataType"/>: every publisher reference message passes.
    /// </para>
    /// <para>
    /// <b>Silent wherever the standard has not spoken.</b> A table the import did not read is <em>not
    /// claimed</em> rather than empty — the importer refuses a table it cannot read cleanly rather than shipping
    /// a partial one, since a partial table reports codes the standard permits. A user-defined table is never
    /// imported at all. HL7's explicit null and an absent value say nothing to check, as everywhere. And a field
    /// an applied profile governs belongs to <see cref="ProfileCodeNotInValueSet"/>: the PCD profiles extend
    /// Table 0125 with <c>PL</c>, which two of the publishers' own <c>OBX-2</c> values use.
    /// </para>
    /// <para>
    /// <b>A code carried in a component is judged too, under this same id.</b> Three placements, one
    /// requirement: a field the edition types <c>ID</c>; a component typed <c>ID</c> in its own right
    /// (<c>CWE.3</c> against Table 0396); and the identifier component of a <c>CWE</c>/<c>CNE</c>, where the
    /// table binds the field but the code sits in component 1. Splitting these across rule ids would report one
    /// requirement under three names, the same way <see cref="FieldDataType"/> already spans both depths.
    /// </para>
    /// <para>
    /// <b>Component 3 decides whether the table is in scope, and the standard states how.</b> v2.6 §2.A.14
    /// defines the name-of-coding-system component as <c>HL7nnnn</c> for table <em>nnnn</em>, so component 1 is
    /// judged when component 3 is empty — the common case — or names this table, and stands down when it names
    /// any other vocabulary, whose codes the bound table cannot speak for. Component 4 is never judged: an
    /// alternate identifier is by definition from a different vocabulary, and component 6 names which.
    /// </para>
    /// <para>
    /// <b>Two silences that are decisions rather than gaps.</b> Table 0396 (Coding System) is read but never
    /// enforced — it ships <c>99zzz</c>, <c>L</c>, <c>HL7nnnn</c> and <c>ISOnnnn</c> for the systems it does not
    /// list, which is a table saying it is not exhaustive, and enforcing it reports the publishers' own
    /// <c>EUI-64</c> and <c>ISO639</c> along with every conformant PCD message read against the edition before
    /// <c>MDC</c> was added. And <c>MSH-9</c>'s components belong to <see cref="MshMessageStructure"/> and to
    /// the profiles that define trigger events, not here.
    /// </para>
    /// </remarks>
    public const string FieldCode = "Field-Code";

    /// <summary>
    /// An observation value that does not have the form its own <c>OBX-2</c> declares for it.
    /// </summary>
    /// <remarks>
    /// The one field the table-reading rules cannot reach. HL7 types <c>OBX-5</c> as <c>varies</c>, because what
    /// it holds is whatever <c>OBX-2</c> names — so <see cref="FieldDataType"/> is structurally blind to it, in
    /// the one field where clinical values actually live.
    /// <para>
    /// <b>This rule runs under an applied profile, which none of the other base rules do, and the reason is that
    /// the profiles defer rather than claim.</b> All nine imported IHE profiles type <c>OBX-5</c> as <c>var</c>,
    /// a placeholder with no components — so <see cref="ProfileDataType"/> cannot fire on it either, <c>var</c>
    /// being outside <see cref="Hl7PrimitiveTypes"/>'s allow-list by name. Standing down for a deferral would
    /// leave the rule silent on exactly the traffic it exists for, since PCD messages are the ones carrying
    /// observations. Where a profile states a <em>real</em> type — PCIM's <c>DEV-51</c> and <c>DEV-52</c> give
    /// one <c>OBX-5</c> placement <c>CWE_PCD</c> — the profile is speaking and this stands down.
    /// </para>
    /// <para>
    /// An <b>Error</b>, matching <see cref="FieldDataType"/>: the identical claim about the identical kind of
    /// value, differing only in where the type was read from. All thirteen publisher reference messages pass.
    /// </para>
    /// <para>
    /// <b>Silent where it cannot know.</b> A <c>OBX-2</c> naming free text has no form to check, and one naming
    /// a type the edition does not define is not second-guessed — whether <c>OBX-2</c> is a valid value type at
    /// all is HL7 Table 0125's question, and that table's contents are not imported.
    /// </para>
    /// </remarks>
    public const string ObxValueForm = "OBX-ValueForm";

    /// <summary>
    /// An observation value leaving empty a component the type its own <c>OBX-2</c> declares marks required.
    /// </summary>
    /// <remarks>
    /// <see cref="ComponentRequired"/>'s claim, reached the way <see cref="ObxValueForm"/> reaches form: through
    /// <c>OBX-2</c> rather than the segment table, which types <c>OBX-5</c> as <c>varies</c> and so cannot
    /// answer. Reach is an <c>OBX-2</c> naming <c>CNE</c>, <c>CX</c>, <c>ED</c>, <c>NA</c> or <c>CP</c> — narrow,
    /// but <c>NA</c> is the numeric array waveforms carry their samples in.
    /// <para>
    /// <b>A separate id from <see cref="ComponentRequired"/> because the two stand down differently</b>, which is
    /// the same reason <see cref="ObxValueForm"/> is separate from <see cref="FieldDataType"/>. Every imported
    /// profile types <c>OBX-5</c> as a placeholder deferring to <c>OBX-2</c>, so this rule speaks under a
    /// profile where <see cref="ComponentRequired"/> is silent. One id answering differently depending on which
    /// field it is looking at would be unreadable in a findings list.
    /// </para>
    /// <para>
    /// <b>An Error where <see cref="ComponentRequired"/> is a Warning, and the pair is worth explaining.</b> That
    /// one is a Warning because a missing component is a structural leniency real traffic tolerates. This one
    /// rides the <c>OBX-2</c> path, where the value is the observation itself and its type was declared by the
    /// message rather than assumed from a table — a sender that names <c>NA</c> and then omits the first sample
    /// has contradicted itself, which is the same class of defect as <see cref="ObxValueForm"/>'s and takes the
    /// same severity.
    /// </para>
    /// </remarks>
    public const string ObxComponentRequired = "OBX-ComponentRequired";
    public const string RequiredSegment = "Required-Segment";

    #endregion
}
