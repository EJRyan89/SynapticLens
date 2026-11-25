namespace SynapticLens.Hl7.Core.Models;

/// <summary>
/// Metadata for one IHE conformance profile SynapticLens knows about. Per-profile detail that only becomes
/// meaningful once a profile's constraints are sourced (its HL7 transactions, the content modules it permits) is
/// added alongside those constraints rather than invented up front.
/// </summary>
/// <param name="Id">Stable catalogue id, carried on the wire by <see cref="AppliedProfile.ProfileId"/>.</param>
/// <param name="Domain">The IHE domain the profile belongs to.</param>
/// <param name="DisplayName">
/// Human-readable name, for reading the catalogue in source and in a failing assertion.
/// <para>
/// Deliberately <em>not</em> what any UI renders, and not carried by
/// <c>GET /api/hl7/profiles</c>. The frontend names a profile from its own <c>validation</c> catalogue, keyed by
/// <paramref name="Id"/>, because English composed on the server is English that can never be read in another
/// language — the same rule <c>TargetWarning</c> follows in carrying a kind rather than a sentence.
/// </para>
/// </param>
/// <param name="TfRevision">
/// The Technical Framework revision this build's constraints were sourced from, or null when the source carries
/// no revision we have pinned. Technical Frameworks are revised, so a profile without a revision is an incomplete
/// claim — recording it here is what lets a later revision be recognised as a change rather than a surprise.
/// <para>
/// That has happened once, which is the field working rather than failing. The PCD Technical Framework was
/// superseded by <b>IHE Devices (DEV) TF-2 Rev 10.0</b> (Final Text 2024-11-04) — Patient Care Devices is now a
/// Program of the IHE Devices domain. The PCD entries below read <c>DEV TF-2 Rev 10.0</c> because every
/// constraint behind them has been re-read against it, one at a time, and all hold unchanged but one: MSH-16,
/// which Rev 10.0 leaves unpinned in [PCD-04] and which was a live defect until CP-150 was read. **The string
/// moved only at the end of that**, never per change proposal — asserting a revision the constraints had not
/// been read from is the precise overclaim this field exists to prevent, and the discipline is worth more than
/// the currency.
/// </para>
/// <para>
/// <c>pcd-ipec</c> is the exception and deliberately reads a profile revision rather than a framework one: its
/// constraints come from the imported NIST artefact, not from the Technical Framework at all.
/// </para>
/// </param>
/// <param name="Requires">
/// Profiles this one is defined on top of, whose constraints therefore also apply. IHE integration profiles build
/// on their domain's common layer — DEC's MSH usage *is* the PCD common usage — so applying a profile without its
/// foundation would validate less than the profile claims.
/// </param>
/// <param name="MessageTypes">
/// The fully qualified MSH-9 values the profile's own transactions carry, or null for a layer that constrains no
/// transaction of its own (the ITI and PCD common layers apply to whatever message they are layered under).
/// <para>
/// This is the profile's <em>transaction identity</em>, and it is read from both directions: the validator pins
/// MSH-9 to this set, and the generator offers exactly the types in it. Stating it once is what stops the tool
/// offering a message its own validator would reject — which it did, for ten of eleven types under DEC and all
/// eleven under ACM, until this moved out of <c>Hl7Validator</c>.
/// </para>
/// </param>
/// <param name="Transactions">
/// The IHE transactions the profile defines — <c>PCD-01</c>, <c>DEV-51</c> — or null for a layer that defines
/// none. Null exactly when <paramref name="MessageTypes"/> is null, since the two are one fact under two
/// identities: the number an integrator quotes, and the MSH-9 it travels as.
/// <para>
/// Recorded as data rather than left inside <paramref name="DisplayName"/>, where it sat until the target picker
/// needed to show it. A transaction number is a canonical identifier, so it belongs on the same side of the line
/// as MSH-9 — in the catalogue, read by whoever renders it — rather than inside a translatable sentence, where a
/// translator would have been free to change it and the frontend's own i18n scope rule says it must not be.
/// </para>
/// </param>
/// <param name="DefinedOverVersion">
/// The HL7 version the profile's transactions are defined over, or null where no source in this build states one.
/// A profile cannot be honestly targeted over a different version, and nothing else catches that: the validator
/// has no profile/version coherence rule, so a DEC-shaped message generated for v2.5.1 validates perfectly clean
/// while being an incoherent conformance claim.
/// </param>
/// <param name="MessageProfileIdentifier">
/// The MSH-21 value a message claiming this profile carries, or null for a layer that pins none. Read by the
/// generator, which must populate MSH-21 wherever the profile marks it required — ACM does.
/// <para>
/// Each value's universal id and id type come from that profile's own embedded MSH-21 constraint, so this states
/// nothing the resource beside it does not. Components the constraint leaves alone are populated only where a
/// published reference message supplies them.
/// </para>
/// </param>
public sealed record IheProfileInfo(
    string Id,
    IheDomain Domain,
    string DisplayName,
    string? TfRevision = null,
    IReadOnlyList<string>? Requires = null,
    IReadOnlyList<string>? MessageTypes = null,
    IReadOnlyList<string>? Transactions = null,
    Hl7Version? DefinedOverVersion = null,
    string? MessageProfileIdentifier = null);

/// <summary>
/// The IHE conformance profiles SynapticLens implements. A profile is listed here only once its constraints are
/// actually sourced and conformance-tested, so selecting a profile can never be a claim the code doesn't back —
/// the same "known set" discipline the conformance suite applies to requirement authorities.
/// </summary>
/// <remarks>
/// A profile is added with the change that sources its constraints, pins its revision and adds its enforcing
/// conformance tests. What the catalogue holds is listed in <c>docs/reference/supported-standards.md</c>, which is
/// generated from <see cref="Known"/> and drift-gated, so it is not restated here. Content modules are catalogued
/// separately, in <see cref="IheContentModuleCatalogue"/>, because they are reusable across profiles rather than
/// owned by one.
/// </remarks>
public static class IheProfileCatalogue
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// IHE ITI TF-2x Appendix C common message constraints — the cross-cutting layer over base HL7 that raises
    /// the MSH routing fields to required.
    /// </summary>
    public const string ItiCommon = "iti-common";

    /// <summary>
    /// IHE ITI PDQ (Patient Demographics Query) — the transaction [ITI-21], a <c>QBP^Q22</c> asking a Patient
    /// Demographics Supplier which patients match a set of demographics, answered by an <c>RSP^K22</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything checked comes from the conformance profiles IHE publishes for the transaction: the message
    /// structure, and the field and component usage of every segment it places. No rule here is hand-sourced, so
    /// selecting PDQ claims what those profiles state and nothing more.
    /// </para>
    /// <para>
    /// <b>The profiles carry no constraints and no value set library</b>, unlike the NIST PCD exports, so nothing
    /// under this profile reports <c>Profile-ConstraintViolated</c> or <c>Profile-CodeNotInValueSet</c>. A coded
    /// field the profile names an HL7 table for is judged by the imported code tables, as any field is.
    /// </para>
    /// <para>
    /// <b>The acknowledgement is one of the transaction's message types</b>, and listing it is load-bearing
    /// rather than tidy: a Simulator validates the acknowledgement it reads back against the stream's own target,
    /// and a profile's MSH-9 pin admits exactly the types listed here. The PCD side is admitted by its ACK
    /// profile's own MSH-9 constraint instead — a mechanism this format cannot use, having no constraints.
    /// </para>
    /// </remarks>
    public const string ItiPdq = "iti-pdq";

    /// <summary>
    /// IHE ITI PIX (Patient Identifier Cross-referencing) — the feed [ITI-8] (<c>ADT^A01</c>, <c>A04</c>,
    /// <c>A08</c>, <c>A40</c>), the query [ITI-9] (<c>QBP^Q23</c> answered by <c>RSP^K23</c>) and the update
    /// notification [ITI-10] (<c>ADT^A31</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sourced exactly as <see cref="ItiPdq"/> is, from IHE's own published profiles, and subject to the same two
    /// limits: no constraints and no value sets, and the acknowledgements listed as message types because the
    /// MSH-9 pin is what admits them.
    /// </para>
    /// <para>
    /// <b>[ITI-8]'s <c>ADT^A05</c> is admitted as <c>ADT_A01</c>, which is not the structure v2.5.1 names.</b>
    /// ITI TF-2 §3.8 states MSH-9.3 is optional and, if present, "shall have the value of ADT_A01 for all message
    /// types, as defined in HL7 v2.3.1 Table 0354" — the edition [ITI-8] is defined over, where A05 was still
    /// carried by <c>ADT_A01</c>. The published profile says the same. So <c>ADT^A05^ADT_A05</c>, v2.5.1's own
    /// spelling, is reported under this target: the transaction fixes the older structure on purpose, and a
    /// target also applying PAM [ITI-31], which requires <c>ADT_A05</c>, cannot be satisfied by a qualified A05
    /// at all — which joint judgement reports rather than hides.
    /// </para>
    /// <para>
    /// <b>One acknowledgement profile covers the feed's five triggers.</b> IHE publishes an <c>ACK_ALL</c>
    /// alongside the per-trigger exports, declaring <c>EventType="ALL"</c> over the same MSH/MSA/ERR structure,
    /// so it is stored once under the wildcard event rather than five times — the publisher's own generalisation
    /// rather than ours.
    /// </para>
    /// </remarks>
    public const string ItiPix = "iti-pix";

    /// <summary>
    /// IHE ITI PAM (Patient Administration Management) [ITI-30] Patient Identity Management — creating, updating,
    /// merging, re-identifying, linking and unlinking a patient, from a Patient Demographics Source to a Consumer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sourced exactly as <see cref="ItiPix"/> is, from IHE's own published profiles, with the same two limits:
    /// no constraints and no value sets, and the acknowledgements listed as message types because the MSH-9 pin
    /// is what admits them. Every profile requires all three components of MSH-9, as ITI TF-2 §3.30.5.1 does.
    /// </para>
    /// <para>
    /// <b>One catalogue entry per PAM transaction, not one for the profile.</b> [ITI-30] and [ITI-31] are served by
    /// different actor pairs, carry different profile revisions, and both publish <c>ADT^A40^ADT_A39</c> and an
    /// acknowledgement for every trigger — two profiles for one message under one id, told apart by nothing,
    /// which <c>IheMessageProfiles</c> refuses to load.
    /// </para>
    /// <para>
    /// <b>A message type shared with another applied profile is judged against each of them.</b> None of the ITI
    /// profiles publishes an MSH-21 constraint, so no message can say which it follows, and a target applying this
    /// alongside <see cref="ItiPix"/> or <see cref="ItiPamEncounter"/> claims both; see
    /// <c>Hl7Validator.ApplicableProfiles</c>.
    /// </para>
    /// </remarks>
    public const string ItiPamIdentity = "iti-pam-identity";

    /// <summary>
    /// IHE ITI PAM [ITI-31] Patient Encounter Management — admissions, registrations, transfers, discharges, leaves
    /// of absence and their cancellations, from a Patient Encounter Source to a Consumer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sourced as <see cref="ItiPamIdentity"/> is. Every trigger event the transaction defines across its options
    /// is catalogued, from the basic subset to Advanced Encounter Management, because the MSH-9 pin admits exactly
    /// what is listed: a target naming this transaction must not reject an option's message as foreign.
    /// </para>
    /// <para>
    /// <b><c>ADT^Z99^ADT_A01</c> is IHE's, not HL7's.</b> It is the Historic Movement Management option's update,
    /// defined at ITI TF-2 §3.31 and absent from HL7 Table 0003, which is why MSH-9.2 is never judged against that
    /// table. <b>The transaction's <c>ADT^Z40^ADT_A39</c> is not a message type</b>: its static definition says
    /// MSH-9 "is valued ADT^A40^ADT_A39", so it is a second use of the merge and is listed once, as that.
    /// </para>
    /// <para>
    /// 27 of the profiles behind this entry carry no licence in their header, only an unfilled template; they are
    /// treated as Apache-2.0 on the basis <c>docs/reference/licence-basis.md</c> states, and each provenance
    /// file says which case it is.
    /// </para>
    /// </remarks>
    public const string ItiPamEncounter = "iti-pam-encounter";

    /// <summary>
    /// IHE DEV TF-2 Appendix B.1 common MSH usage — the layer shared by every PCD transaction, which tightens the
    /// MSH segment differently from the ITI layer: MSH-15/16 become required, the routing fields MSH-4..6 are only
    /// "required if known", and several fields are not supported at all.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the PCD <em>common</em> layer, not a named device profile: every PCD profile below lists it in
    /// <see cref="IheProfileInfo.Requires"/>, so applying any of them applies this too. It states no message types
    /// of its own and so admits or refuses none.
    /// </para>
    /// <para>
    /// The rules Appendix B states for every PCD transaction are keyed on this layer rather than on any one
    /// profile: the MSH usage above, and the observation rules of App B.8 — OBX-4 as a containment path unique
    /// within its order, device-related observations coded from the MDC nomenclature, and every MDC-coded field
    /// naming a real term with the units, values and body sites the nomenclature lists for it. Keying them on DEC
    /// instead would leave IPEC's and ACM's observations unexamined by rules the framework writes for all three.
    /// </para>
    /// </remarks>
    public const string PcdCommon = "pcd-common";

    /// <summary>
    /// IHE PCD DEC (Device Enterprise Communication) — the transaction [PCD-01] "Communicate PCD Data", an
    /// <c>ORU^R01</c> flowing from a Device Observation Reporter to a Device Observation Consumer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Checked from three sources. The <em>imported conformance profile</em> for PCD-01 supplies the message
    /// structure, the field usage of every segment it places, the value set bindings and its constraints — all but
    /// <c>OBX_3_MDC_Check</c>, a plugin rather than a data constraint, which the provenance file records as
    /// skipped. The <em>transaction rules</em> DEV TF-2 states in prose supply the message type in MSH-9, the
    /// acknowledgement values in MSH-15/16 (App B.1), and the segments the transaction does not support
    /// (§3.1.4.1.1), which report only where no imported profile covers the message. And the
    /// <see cref="PcdCommon"/> layer this requires supplies the App B.8 observation rules and the MDC terminology.
    /// </para>
    /// <para>
    /// The waveform content module is enabled within DEC rather than implied by it; see
    /// <see cref="IheContentModuleCatalogue"/>.
    /// </para>
    /// </remarks>
    public const string PcdDec = "pcd-dec";

    /// <summary>
    /// IHE PCD ACM (Alert Communication Management) — the transactions [PCD-04] "Report Alert"
    /// (<c>ORU^R40</c>) and [PCD-05] "Report Alert Status" (<c>ORA^R41</c>), carrying alerts from an Alert
    /// Reporter through an Alert Manager and the delivery status back again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// [PCD-04] Report Alert is checked against its <em>imported conformance profile</em> — structure, field usage,
    /// value set bindings and constraints — and by the prose rules App B states for it: the acknowledgement values
    /// B.1 names the transaction in, and the final result status B.8.6 requires. [PCD-05] Report Alert Status has
    /// no published profile to import, so it is checked by its message type, its acknowledgement values and the
    /// <see cref="PcdCommon"/> layer alone. Both carry the common layer's observation rules.
    /// </para>
    /// <para>
    /// [PCD-06] is deliberately absent: it is WCTP rather than HL7, so it is out of scope for a v2 toolbox.
    /// </para>
    /// </remarks>
    public const string PcdAcm = "pcd-acm";

    /// <summary>
    /// IHE PCD IPEC (Infusion Pump Event Communication) — the transaction [PCD-10] "Communicate Infusion Pump
    /// Event Data", an <c>ORU^R42</c> carrying pump programming and delivery events from a pump to a consumer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Unlike DEC and ACM, what this checks comes almost entirely from the <em>imported conformance profile</em>
    /// rather than from hand-sourced prose: the published profile supplies the full message structure, the field
    /// usage of every segment it references, the value set bindings, and the MSH constraints — including the
    /// message type in MSH-9, the acknowledgement values in MSH-15/16, and the profile identifier in MSH-21.
    /// There are no additional transaction rules written by hand here, so selecting IPEC claims exactly what the
    /// publisher's profile states and nothing more.
    /// </para>
    /// <para>
    /// The observation rules of App B.8 and the MDC terminology come from the <see cref="PcdCommon"/> layer this
    /// requires, as they do for DEC. IPEC's own supplement has not been read for this build, so any rule it states
    /// beyond the profile is absent rather than assumed.
    /// </para>
    /// </remarks>
    public const string PcdIpec = "pcd-ipec";

    /// <summary>
    /// IHE PCD IDCO (Implantable Device Cardiac Observation) — the transaction [PCD-09] "Communicate IDC
    /// Observation", an <c>ORU^R01</c> carrying an implanted cardiac device's interrogation session.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Like IPEC, everything checked comes from the <em>imported conformance profile</em> rather than from
    /// hand-sourced prose: the structure, the field usage of its 21 segments, the value set bindings, and the
    /// MSH constraints — MSH-9's three components, the acknowledgement values <c>AL</c>/<c>NE</c>, and the
    /// profile identifier in MSH-21.
    /// </para>
    /// <para>
    /// <b>IDCO publishes the same MSH-9 as DEC</b> — both are <c>ORU^R01^ORU_R01</c> — which is what made the
    /// profile identifier load-bearing rather than descriptive. A target may apply both, and the message's own
    /// MSH-21 is then what decides which profile governs it; see <c>Hl7Validator.ApplicableProfiles</c>. Nothing
    /// else distinguishes them at the message level, so a build that ignored MSH-21 would answer for whichever
    /// profile happened to be listed first.
    /// </para>
    /// </remarks>
    public const string PcdIdco = "pcd-idco";

    /// <summary>
    /// IHE PCD PIV (Point-of-care Infusion Verification) — the transaction [PCD-03] "Communicate Infusion Order",
    /// an <c>RGV^O15</c> carrying a verified infusion order to a pump and an <c>RRG^O16</c> answering it.
    /// </summary>
    /// <remarks>
    /// One transaction with two messages rather than two transactions: both profiles name themselves
    /// <c>PCD-03</c>, and the response is the request's acknowledgement at the application level.
    /// <para>
    /// The two carry <em>different</em> profile identifiers — the request's MSH-21 constraint admits
    /// <c>…1.6.4.3</c> or <c>…1.6.1.3.1</c>, the response's pins <c>…1.6.1.3.2</c>. The entry records the
    /// request's, because <see cref="IheProfileInfo.MessageProfileIdentifier"/> is single-valued and read only by
    /// the generator, and the request is the one message of the two it synthesizes: the response answers an
    /// order, so it is not a message to invent. Were <c>RRG^O16</c> ever made generatable, this field would have
    /// to become per message type first.
    /// </para>
    /// </remarks>
    public const string PcdPiv = "pcd-piv";

    /// <summary>
    /// IHE PCD MEMDMC (Medical Equipment Management — Device Management Communication) — the transaction
    /// [PCD-15], an <c>ORU^R44</c> reporting a device's own management state rather than a patient's readings.
    /// </summary>
    /// <remarks>
    /// Checked entirely from the imported profile, as IPEC, IDCO and PIV are. Its structure is small — seven
    /// segments — because the message reports on the equipment itself: identity, software, power state and
    /// location, with no patient in it at all.
    /// </remarks>
    public const string PcdMemdmc = "pcd-memdmc";

    /// <summary>
    /// IHE PCD MEMLS (Medical Equipment Management — Location Services) — the transaction [PCD-16], an
    /// <c>ORU^R45</c> reporting where a tracked device is.
    /// </summary>
    /// <remarks>
    /// The sibling of <see cref="PcdMemdmc"/> and the same shape: seven segments reporting on equipment rather
    /// than a patient, here its location, coordinates and the reference point they are measured from.
    /// </remarks>
    public const string PcdMemls = "pcd-memls";

    /// <summary>
    /// IHE PCD PCIM (Patient Care Device Infrastructure Management) — the subscription transaction [DEV-19]
    /// (<c>QSB^Z66</c> to subscribe, <c>QSX^J66</c> to cancel) and the two patient-device association reports
    /// [DEV-51] and [DEV-52], both <c>ORU^R01</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The only profile publishing <em>two conformance profiles for one message type</em>: [DEV-51] reports an
    /// association from a device to the association manager, [DEV-52] from the manager onward to a consumer,
    /// and both are <c>ORU^R01^ORU_R01</c>. They are told apart by the profile identifier each pins in
    /// MSH-21 — <c>…1.6.1.51.1</c> against <c>…1.6.1.52.1</c> — which is why
    /// <see cref="Hl7Standard"/> resolution had to move to MSH-21 before this profile could be added at all.
    /// </para>
    /// <para>
    /// No <see cref="IheProfileInfo.MessageProfileIdentifier"/>: four transactions here carry three different
    /// identifiers, the field is single-valued and read only by the generator, and none of PCIM's transactions is
    /// synthesisable — its observation group requires two PRT beside every OBX, which nothing here generates.
    /// </para>
    /// </remarks>
    public const string PcdPcim = "pcd-pcim";

    /// <summary>
    /// Every implemented profile.
    /// </summary>
    public static IReadOnlyList<IheProfileInfo> Known { get; } =
    [
        // The two common layers carry no MessageTypes of their own: they constrain the MSH of whatever message
        // they are layered under, so they rule no message type in or out.
        new(ItiCommon, IheDomain.IheIti, "IHE ITI common constraints"),

        // [ITI-21] Patient Demographics Query, its response, and the acknowledgement IHE publishes beside them.
        //
        // DefinedOverVersion is V251 against the artefacts' own HL7Version="2.5". v2.5.1 is v2.5 plus errata, and
        // the structure entry a QBP^Q22 is judged against was itself sourced from v2.5.1 Chapter 3 (§3.3.57), so
        // V251 names the edition whose tables this build actually holds. There is no V25 member to record
        // instead, deliberately: a member serving v2.5.1's tables under a v2.5 name is the confusion Hl7Version
        // exists to prevent.
        //
        // TfRevision carries the profile's own MetaData rather than a Technical Framework revision — these are
        // published as test content, and Version="2.4" Status="DRAFT" is the artefact's word about itself, kept
        // rather than flattened, as WCM's Trial Implementation is.
        new(ItiPdq, IheDomain.IheIti, "IHE ITI PDQ — Patient Demographics Query [ITI-21]",
            "IHE profile 2.4 (DRAFT)",
            [ItiCommon], ["QBP^Q22^QBP_Q21", "RSP^K22^RSP_K21", "ACK^J01^ACK"], ["ITI-21"], Hl7Version.V251),

        // [ITI-8] Patient Identity Feed, [ITI-9] PIX Query and [ITI-10] PIX Update Notification, sourced exactly
        // as PDQ's are. ADT^A05 carries ADT_A01 and the remarks on ItiPix say why.
        //
        // An acknowledgement is listed for every ADT trigger admitted here, including [ITI-10]'s A31, which
        // publishes no ACK export of its own: IHE's ACK_ALL declares EventType="ALL" over the feed's
        // acknowledgement structure, so generalising it across the triggers is the publisher's step rather than
        // ours. Without these the MSH-9 pin would report every acknowledgement a Simulator reads back.
        new(ItiPix, IheDomain.IheIti,
            "IHE ITI PIX — Patient Identifier Cross-referencing [ITI-8, ITI-9, ITI-10]",
            "IHE profile 2.3 (DRAFT)",
            [ItiCommon],
            [
                // The feed and its acknowledgements are listed in **both** spellings, and that is read from the
                // profiles rather than chosen: [ITI-8]'s ADT profiles and its ACK_ALL mark MSH-9.3 usage "O", so
                // a message naming only the code and trigger is conformant to them and a pin admitting the
                // qualified form alone would reject it. The query, the response and [ITI-10]'s notification mark
                // MSH-9.3 "R", so for those the qualified form is the only conformant one — which is why this
                // list looks uneven and must stay that way.
                "ADT^A01^ADT_A01", "ADT^A01", "ADT^A04^ADT_A01", "ADT^A04", "ADT^A05^ADT_A01", "ADT^A05",
                "ADT^A08^ADT_A01", "ADT^A08", "ADT^A40^ADT_A39", "ADT^A40",
                "ADT^A31^ADT_A05", "QBP^Q23^QBP_Q21", "RSP^K23^RSP_K23",
                "ACK^A01^ACK", "ACK^A01", "ACK^A04^ACK", "ACK^A04", "ACK^A05^ACK", "ACK^A05",
                "ACK^A08^ACK", "ACK^A08", "ACK^A40^ACK", "ACK^A40", "ACK^A31^ACK", "ACK^A31",
            ],
            ["ITI-8", "ITI-9", "ITI-10"], Hl7Version.V251),

        // [ITI-30] and [ITI-31], one entry each for the reasons on ItiPamIdentity, sourced as PIX's are. The two
        // revisions differ because the artefacts do: every [ITI-30] message profile states Version="2.3.1" and
        // every [ITI-31] one Version="8.0", each transaction's shared acknowledgement profile "2.3" — all DRAFT and
        // all HL7Version="2.5", so V251 for PDQ's reason. The revision recorded is the messages'.
        //
        // Only the qualified MSH-9 is listed, and that is read rather than chosen: every one of these profiles,
        // acknowledgements included, marks MSH-9.3 "R", where PIX's feed marks it "O". Each structure below is the
        // one the profile declares, and each agrees with the transaction's own static definitions in ITI TF-2
        // Rev 20.2 §3.30.6 and §3.31.7. (Each transaction's page carries the revision it last changed in, and both
        // read 20.0; the volume they were read in is 20.2, which is what every ITI citation here names.)
        new(ItiPamIdentity, IheDomain.IheIti,
            "IHE ITI PAM — Patient Identity Management [ITI-30]",
            "IHE profile 2.3.1 (DRAFT)",
            [ItiCommon],
            [
                "ADT^A28^ADT_A05", "ADT^A31^ADT_A05", "ADT^A47^ADT_A30", "ADT^A40^ADT_A39",
                "ADT^A24^ADT_A24", "ADT^A37^ADT_A37",
                "ACK^A28^ACK", "ACK^A31^ACK", "ACK^A47^ACK", "ACK^A40^ACK", "ACK^A24^ACK", "ACK^A37^ACK",
            ],
            ["ITI-30"], Hl7Version.V251),
        new(ItiPamEncounter, IheDomain.IheIti,
            "IHE ITI PAM — Patient Encounter Management [ITI-31]",
            "IHE profile 8.0 (DRAFT)",
            [ItiCommon],
            [
                "ADT^A01^ADT_A01", "ADT^A02^ADT_A02", "ADT^A03^ADT_A03", "ADT^A04^ADT_A01", "ADT^A05^ADT_A05",
                "ADT^A06^ADT_A06", "ADT^A07^ADT_A06", "ADT^A08^ADT_A01", "ADT^A09^ADT_A09", "ADT^A10^ADT_A09",
                "ADT^A11^ADT_A09", "ADT^A12^ADT_A12", "ADT^A13^ADT_A01", "ADT^A14^ADT_A05", "ADT^A15^ADT_A15",
                "ADT^A16^ADT_A16", "ADT^A21^ADT_A21", "ADT^A22^ADT_A21", "ADT^A25^ADT_A21", "ADT^A26^ADT_A21",
                "ADT^A27^ADT_A21", "ADT^A32^ADT_A21", "ADT^A33^ADT_A21", "ADT^A38^ADT_A38", "ADT^A40^ADT_A39",
                "ADT^A44^ADT_A43", "ADT^A52^ADT_A52", "ADT^A53^ADT_A52", "ADT^A54^ADT_A54", "ADT^A55^ADT_A52",
                "ADT^Z99^ADT_A01",
                "ACK^A01^ACK", "ACK^A02^ACK", "ACK^A03^ACK", "ACK^A04^ACK", "ACK^A05^ACK", "ACK^A06^ACK",
                "ACK^A07^ACK", "ACK^A08^ACK", "ACK^A09^ACK", "ACK^A10^ACK", "ACK^A11^ACK", "ACK^A12^ACK",
                "ACK^A13^ACK", "ACK^A14^ACK", "ACK^A15^ACK", "ACK^A16^ACK", "ACK^A21^ACK", "ACK^A22^ACK",
                "ACK^A25^ACK", "ACK^A26^ACK", "ACK^A27^ACK", "ACK^A32^ACK", "ACK^A33^ACK", "ACK^A38^ACK",
                "ACK^A40^ACK", "ACK^A44^ACK", "ACK^A52^ACK", "ACK^A53^ACK", "ACK^A54^ACK", "ACK^A55^ACK",
                "ACK^Z99^ACK",
            ],
            ["ITI-31"], Hl7Version.V251),
        new(PcdCommon, IheDomain.IhePcd, "IHE PCD common constraints", "DEV TF-2 Rev 10.0"),

        // PCD-01's message type, and the v2.6 it is defined over, are both stated at DEV TF-2 §3.1.4.1.1. The
        // MSH-21 universal id is the first of the two its embedded profile's MSH-21 constraint permits; the
        // entity id and namespace come from the profile publisher's own reference message.
        new(PcdDec, IheDomain.IhePcd, "IHE PCD DEC — Communicate PCD Data [PCD-01]", "DEV TF-2 Rev 10.0",
            [PcdCommon], ["ORU^R01^ORU_R01"], ["PCD-01"], Hl7Version.V26,
            "IHE_PCD_001^IHE PCD^1.3.6.1.4.1.19376.1.6.4.1^ISO"),

        // [PCD-04] Report Alert and [PCD-05] Report Alert Status, from the static definitions at §3.4.4.1.2 and
        // §3.5.4.1.4.
        //
        // DefinedOverVersion is v2.6, and each transaction states it in its own *HL7 Conformance Statement*
        // section rather than in the static definition beside it — §3.4.4.1.1 for [PCD-04], "The conformance
        // statement for this interaction described below is adapted from HL7 2.6", and §3.5.4.1.3 for [PCD-05],
        // "adapted from HL7 2.6 with the addition of the PRT segment from 2.7". That PRT borrowing is not a
        // different version: DEC says the same of itself at §3.1.4.1.1 ("differs from the basic HL7 version 2.6
        // by allowing for the appearance of PRT segments, a segment new in HL7 version 2.7") and is catalogued
        // as V26 on that reading. §3.5.4.1.3 also mentions HL7 2.8, but only as the release whose ORA_R1
        // template it conforms to — a statement about the message template, not about the transaction's version.
        //
        // It was null until this was read, which left ACM offerable over *any* version — and nothing else
        // catches that, because the validator has no profile/version coherence rule and such a message validates
        // perfectly clean.
        //
        // MSH-21 carries only what the ACM profile's own constraint pins — universal id and 'ISO'. The entity id
        // and namespace are optional in EI_PCD_MSH and there is no ACM reference message here to copy them from,
        // so they are left empty rather than invented by analogy with DEC's.
        new(PcdAcm, IheDomain.IhePcd, "IHE PCD ACM — Alert Communication [PCD-04, PCD-05]", "DEV TF-2 Rev 10.0",
            [PcdCommon], ["ORU^R40^ORU_R40", "ORA^R41^ORA_R41"], ["PCD-04", "PCD-05"], Hl7Version.V26,
            "^^1.3.6.1.4.1.19376.1.6.4.4^ISO"),

        // [PCD-10] Communicate Infusion Pump Event Data. The revision is the imported profile's own MetaData
        // ("PCD Revision 10.0 2025"), which is newer than the TF revision DEC and ACM cite — each rule keeps its
        // own citation rather than being re-attributed, so the two coexist deliberately.
        //
        // DefinedOverVersion is V26 on a *weaker* source than DEC's: the profile XML states no HL7 version
        // ("No Version Info", Version="null"), so the evidence is the publisher's own reference message for this
        // transaction declaring MSH-12 = 2.6. That is an artefact rather than a Technical Framework section, and
        // it is recorded as such here so nobody mistakes it for TF-grade sourcing. It is set rather than left
        // null because a null makes the profile offerable over any version, which nothing else catches — the
        // very hole TODO records against ACM.
        //
        // MSH-21 is taken whole from that reference message. Not assembled from the constraint's first permitted
        // OID plus a namespace copied from DEC: IPEC's OID branch is …1.6.1.10.1 against DEC's …1.6.4.1, and its
        // namespace is "IHEPCD" without the space DEC uses, so reasoning by analogy would have invented a value
        // no published artefact contains. The profile's MSH-21 constraint admits it (…1.6.4.10 or …1.6.1.10.1).
        new(PcdIpec, IheDomain.IhePcd, "IHE PCD IPEC — Infusion Pump Event Communication [PCD-10]",
            "PCD Revision 10.0 2025",
            [PcdCommon], ["ORU^R42^ORU_R01"], ["PCD-10"], Hl7Version.V26,
            "IHE_PCD_010^IHEPCD^1.3.6.1.4.1.19376.1.6.1.10.1^ISO"),

        // [PCD-09] Communicate IDC Observation. Revision and version sourced exactly as IPEC's are: the imported
        // profile's own MetaData for the first, and the publisher's reference message declaring MSH-12 = 2.6 for
        // the second, since the profile XML states no HL7 version.
        //
        // MSH-21 is taken whole from that reference message. The profile's own MSH-21 constraint admits two
        // OIDs — …1.6.4.9 and …1.6.1.9.1 — and the reference message uses the second, the same shape IPEC's
        // constraint has. This value is what the validator matches a message against when DEC and IDCO are both
        // applied, so it is the profile's identity rather than a label.
        new(PcdIdco, IheDomain.IhePcd, "IHE PCD IDCO — Implantable Device Cardiac Observation [PCD-09]",
            "PCD Revision 10.0 2025",
            [PcdCommon], ["ORU^R01^ORU_R01"], ["PCD-09"], Hl7Version.V26,
            "IHE_PCD_009^IHE PCD^1.3.6.1.4.1.19376.1.6.1.9.1^ISO"),

        // [PCD-03] Communicate Infusion Order, both directions. Revision from the imported profiles' MetaData;
        // version from the publisher's reference messages declaring MSH-12 = 2.6, as IPEC's and IDCO's are.
        //
        // MSH-21 is the request's, taken whole from the publisher's RGV^O15 reference message, whose OID is the
        // second of the two that message's profile constraint admits — see the remarks on PcdPiv for why the
        // response's is not recorded.
        new(PcdPiv, IheDomain.IhePcd, "IHE PCD PIV — Point-of-care Infusion Verification [PCD-03]",
            "PCD Revision 10.0 2025",
            [PcdCommon], ["RGV^O15^RGV_O15", "RRG^O16^RRG_O16"], ["PCD-03"], Hl7Version.V26,
            "IHE_PCD_O15^IHE PCD^1.3.6.1.4.1.19376.1.6.1.3.1^ISO"),

        // [PCD-15] and [PCD-16], the two equipment-management transactions. Revision from the imported profiles'
        // MetaData, version from each publisher reference message declaring MSH-12 = 2.6.
        //
        // MSH-21 is taken whole from those reference messages, and each profile's constraint admits two OIDs —
        // …1.6.4.15 or …1.6.1.15.1, and …1.6.4.16 or …1.6.1.16.1 — with the reference message using the second,
        // the same shape IPEC's and IDCO's have. Neither transaction is in the structure map, so both are
        // validate-only and the identifier is recorded for completeness rather than read by the generator.
        new(PcdMemdmc, IheDomain.IhePcd,
            "IHE PCD MEMDMC — Device Management Communication [PCD-15]", "PCD Revision 10.0 2025",
            [PcdCommon], ["ORU^R44^ORU_R44"], ["PCD-15"], Hl7Version.V26,
            "IHE_PCD_015^IHE PCD^1.3.6.1.4.1.19376.1.6.1.15.1^ISO"),

        new(PcdMemls, IheDomain.IhePcd,
            "IHE PCD MEMLS — Location Services [PCD-16]", "PCD Revision 10.0 2025",
            [PcdCommon], ["ORU^R45^ORU_R45"], ["PCD-16"], Hl7Version.V26,
            "IHE_PCD_016^IHE PCD^1.3.6.1.4.1.19376.1.6.1.16.1^ISO"),

        // [DEV-19], [DEV-51] and [DEV-52]. Three MSH-9 values for four transactions, because the two
        // association reports share ORU^R01^ORU_R01 and are separated by MSH-21 instead — see the remarks on
        // PcdPcim, and IheMessageProfiles.FindAll for how both are embedded under one profile id.
        new(PcdPcim, IheDomain.IhePcd,
            "IHE PCD PCIM — Patient Care Device Infrastructure Management [DEV-19, DEV-51, DEV-52]",
            "PCD Revision 10.0 2025",
            [PcdCommon], ["QSB^Z66^QSB_Q16", "QSX^J66^QSX_J01", "ORU^R01^ORU_R01"],
            ["DEV-19", "DEV-51", "DEV-52"], Hl7Version.V26),
    ];

    /// <summary>
    /// <paramref name="profileId"/> plus everything it is built on, transitively. Applying DEC has to bring the
    /// PCD common layer with it, or the profile would check less than its name claims.
    /// </summary>
    public static IEnumerable<string> WithRequired(string profileId)
    {
        yield return profileId;
        foreach (string required in Find(profileId)?.Requires ?? [])
        {
            foreach (string transitive in WithRequired(required))
            {
                yield return transitive;
            }
        }
    }

    /// <summary>
    /// The catalogue entry for an id, or null when this build does not implement it.
    /// </summary>
    public static IheProfileInfo? Find(string profileId)
        => Known.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.Ordinal));

    /// <summary>
    /// Whether the id names a profile this build actually implements.
    /// </summary>
    public static bool IsKnown(string profileId)
        => Find(profileId) is not null;

    #endregion
}
