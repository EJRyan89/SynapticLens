using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// What is claimed about the visit a trigger event describes.
/// </summary>
/// <remarks>
/// Beside <see cref="TriggerEventContent"/> rather than nested inside it: a nested record's positional
/// properties would shadow the lookup methods of the same name on the enclosing class, which InspectCode
/// reports and which would leave two <c>PatientClass</c> members a reader has to tell apart by context.
/// </remarks>
/// <param name="PatientClass">PV1-2, an HL7 Table 0004 code.</param>
/// <param name="CarriesAdmitTime">
/// Whether PV1-44 (admit date/time) is valued. Separate from the class rather than implied by it, because the
/// two answer different questions: an outpatient encounter has a time, it simply is not an admission.
/// </param>
/// <param name="CarriesDetail">
/// Whether the message carries more than the patient's identity and class — PID-1 and PV1-1, the set ids, and
/// PV1-3, the assigned location. False for <c>ADT^A28</c> and <c>ADT^A31</c>, which describe a person rather than
/// a visit: IHE PAM [ITI-30] populates nothing in their PV1 but the class, and IHE PIX [ITI-10] marks all three
/// not supported in an update notification.
/// </param>
/// <param name="CarriesDischargeTime">
/// Whether PV1-45 (discharge date/time) is valued — only where the trigger itself records a discharge.
/// </param>
internal sealed record VisitContent(
    string PatientClass, bool CarriesAdmitTime, bool CarriesDetail = true, bool CarriesDischargeTime = false);

/// <summary>
/// The form a query's QPD-3 takes, as the transaction defining the query states it.
/// </summary>
internal enum QueryParameters
{
    /// <summary>
    /// Name/value parameter expressions over PID and PD1 — IHE PDQ.
    /// </summary>
    Demographics,

    /// <summary>
    /// A single patient identifier, qualified by its assigning authority — IHE PIX.
    /// </summary>
    PersonIdentifier,
}

/// <summary>
/// What is claimed about the query a trigger event carries.
/// </summary>
/// <param name="QueryName">QPD-1, the Message Query Name the transaction profiling the query defines.</param>
/// <param name="Parameters">The form QPD-3 takes.</param>
internal sealed record QueryContent(string QueryName, QueryParameters Parameters);

/// <summary>
/// What a trigger event implies about the content of the message that carries it.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Generator-only, and deliberately not in <c>Hl7.Core</c> beside
/// <see cref="Hl7MessageStructures"/>.</strong> That map is shared because the validator reads it too, and
/// sharing is what stops the generator emitting something the validator rejects. Nothing validates PV1-2 or QPD —
/// no rule mentions them and no embedded profile binds them — so putting this next to the structure map would
/// imply a claim this build does not make. A fact only one side reads belongs to that side.
/// </para>
/// <para>
/// <strong>One entry per trigger, each carrying its source.</strong> A trigger event with no visit entry falls
/// back to <see cref="Default"/> rather than being refused: an absent entry means "nothing specific is claimed",
/// which is the same silence <c>StructureByType</c> keeps for a type whose structure could not be sourced.
/// The triggers whose messages state a patient class of their own are entered below. <c>ADT^A40</c>,
/// <c>ADT^A47</c>, <c>ADT^A24</c> and <c>ADT^A37</c> carry no PV1 at all — IHE PAM marks it not supported in the
/// merge and the links, and neither structure requires one — so an entry for them would describe a segment their
/// message does not have.
/// <strong>A query entry has no such fallback</strong>: a query has no neutral name, so a trigger without one
/// is refused rather than given something that is not its query's name.
/// </para>
/// </remarks>
public static class TriggerEventContent
{
    #region Non-Public Data Members

    /// <summary>
    /// HL7 Table 0004 — an inpatient, admitted to the facility and assigned a bed.
    /// </summary>
    private const string Inpatient = "I";

    /// <summary>
    /// HL7 Table 0004 — an outpatient, seen without being assigned a bed.
    /// </summary>
    private const string Outpatient = "O";

    /// <summary>
    /// HL7 Table 0004 — not applicable: the message describes a person rather than a visit.
    /// </summary>
    private const string NotApplicable = "N";

    /// <summary>
    /// The default for a trigger this map says nothing about — an inpatient visit, with an admit time.
    /// </summary>
    /// <remarks>
    /// The value the generator emitted for every type before this map existed, kept as the fallback so an
    /// unentered trigger produces what it always produced rather than a second, quieter shape.
    /// </remarks>
    private static readonly VisitContent Default = new(Inpatient, CarriesAdmitTime: true);

    private static readonly Dictionary<string, VisitContent> VisitByTrigger =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // v2.5 §3.3.1 — an A01 is sent when a patient is admitted and assigned a bed. Both halves of that
            // sentence are used: the class is inpatient, and there is an admission for PV1-44 to time.
            [Hl7MessageTypes.AdtA01] = new(Inpatient, CarriesAdmitTime: true),

            // v2.5 §3.3.4 — an A04 is sent when a patient "has arrived or checked in as a one-time, or
            // recurring outpatient, and is not assigned to a bed". Hence outpatient; and hence *no* admit
            // time, which is the half that is easy to miss. Filling PV1-44 here because the field exists would
            // have the message contradict the trigger that names it — an admission time on a patient the
            // standard says was not admitted.
            [Hl7MessageTypes.AdtA04] = new(Outpatient, CarriesAdmitTime: false),

            // v2.5 §3.3.8 — an A08 updates a visit that already exists and says nothing about its class, so
            // this entry is the default written out rather than a sourced fact. It is listed anyway: an entry
            // that reads "we looked and the standard is silent" is worth more than an absence that cannot be
            // told apart from an oversight.
            [Hl7MessageTypes.AdtA08] = new(Inpatient, CarriesAdmitTime: true),

            // v2.5.1 §3.3.2 — a transfer moves a patient's assigned location, and "can be used with admitted and
            // non-admitted patients", so the class is the default written out. PV1-3 is the location moved to.
            [Hl7MessageTypes.AdtA02] = new(Inpatient, CarriesAdmitTime: true),

            // v2.5.1 §3.3.3 — a discharge "signals that the patient's status has changed to 'discharged' and that a
            // discharge date has been recorded", with the location before discharge in PV1-3. So it is the one
            // entry valuing PV1-45; the admission it ends keeps its time.
            [Hl7MessageTypes.AdtA03] = new(Inpatient, CarriesAdmitTime: true, CarriesDischargeTime: true),

            // v2.5.1 §3.3.11 and §3.3.13 — cancelling an admission, and cancelling a discharge, which returns the
            // patient to admitted with PV1-3 "the location of the patient after the cancellation". Both describe
            // the admitted visit, so both are the default written out, as A08's is.
            [Hl7MessageTypes.AdtA11] = new(Inpatient, CarriesAdmitTime: true),
            [Hl7MessageTypes.AdtA13] = new(Inpatient, CarriesAdmitTime: true),

            // A28 and A31 add and update a *person*, not a visit, and IHE PAM [ITI-30] says so in the PV1 their
            // ADT_A05 structure requires anyway: ITI TF-2 §3.30.5.4, "a pseudo-PV1, which is empty. The only field
            // populated is PV1-2 'Patient Class' values 'N' (Not Applicable)". So both carry the class N and
            // nothing else. IHE PIX [ITI-10] independently marks PID-1, PV1-1, PV1-3 and PV1-44 not supported in
            // an update notification, and its own published notification carries "PV1||N". Base HL7 leaves all
            // of these optional, which is what lets one template stay conformant under every target rather than
            // branching on the profile.
            [Hl7MessageTypes.AdtA28] = new(NotApplicable, CarriesAdmitTime: false, CarriesDetail: false),
            [Hl7MessageTypes.AdtA31] = new(NotApplicable, CarriesAdmitTime: false, CarriesDetail: false),
        };

    /// <summary>
    /// The query each query trigger carries, from the IHE ITI transaction that profiles it.
    /// </summary>
    /// <remarks>
    /// HL7 Table 0471 is user-defined and states no values, so a query's name belongs to whoever profiles the
    /// query. Both entries are from IHE ITI TF-2 Revision 20.2. Neither name is derivable from the trigger event,
    /// which is why each is an entry rather than a rule.
    /// </remarks>
    private static readonly Dictionary<string, QueryContent> QueryByTrigger =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // PDQ [ITI-21] §3.21.4.1.2.2 — "IHE PDQ Query" in QPD-1.1, with no other component populated;
            // §3.21.4.1.2.3 — the search is parameter expressions over PID and PD1.
            [Hl7MessageTypes.QbpQ22] = new("IHE PDQ Query", QueryParameters.Demographics),

            // PIX [ITI-9] §3.9.4.1.2.2 — "IHE PIX Query", with QPD-3 one patient identifier whose assigning
            // authority, QPD-3.4, is valued.
            [Hl7MessageTypes.QbpQ23] = new("IHE PIX Query", QueryParameters.PersonIdentifier),
        };

    /// <summary>
    /// HL7 Table 0119 — a new order.
    /// </summary>
    private const string NewOrder = "NW";

    /// <summary>
    /// ORC-1, the order control code (HL7 Table 0119), for the triggers that carry an order.
    /// </summary>
    /// <remarks>
    /// Per trigger because the code says what the message does to the order, and the two triggers here do
    /// different things to one. A trigger with no entry takes <see cref="NewOrder"/>.
    /// </remarks>
    private static readonly Dictionary<string, string> OrderControlByTrigger =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // An ORM^O01 places an order, so it is new.
            [Hl7MessageTypes.OrmO01] = NewOrder,

            // PIV [PCD-03] sends a verified order to the pump for it to program from — the order already exists —
            // and the publisher's reference RGV^O15 carries "RE", Table 0119's "observations/performed service to
            // follow".
            [Hl7MessageTypes.RgvO15] = "RE",
        };

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The entry for <paramref name="msgType"/>, or <see cref="Default"/> where the map has none.
    /// </summary>
    /// <remarks>
    /// Reduces the message type to its <c>CODE^EVENT</c> key first, so a caller holding the fully qualified
    /// <c>CODE^EVENT^STRUCTURE</c> form is answered rather than silently missed — the same trap
    /// <see cref="Hl7MessageStructures.RequiredSegments"/> guards against, and it is live here because the
    /// generator qualifies MSH-9 itself. The separator is the catalogue's, since the key being reduced is our
    /// own constant rather than text read off a wire.
    /// </remarks>
    private static VisitContent VisitFor(string msgType)
        => VisitByTrigger.GetValueOrDefault(
            Hl7MessageStructures.KeyOf(msgType, EncodingChars.Default.Component), Default);

    /// <summary>
    /// The query entry for <paramref name="msgType"/>, reduced to its key the way <see cref="VisitFor"/> is.
    /// </summary>
    /// <exception cref="NotSupportedException">The trigger carries no query this map names.</exception>
    private static QueryContent QueryFor(string msgType)
        => QueryByTrigger.GetValueOrDefault(Hl7MessageStructures.KeyOf(msgType, EncodingChars.Default.Component))
            ?? throw new NotSupportedException(
                $"'{msgType}' names no query this build has sourced. Add one to QueryByTrigger.");

    /// <summary>
    /// The form QPD-3 takes in a message of <paramref name="msgType"/>.
    /// </summary>
    /// <param name="msgType">The message type, qualified or not.</param>
    /// <returns>The parameter form the transaction profiling the query states.</returns>
    /// <exception cref="NotSupportedException">The trigger carries no query this map names.</exception>
    internal static QueryParameters QueryParametersFor(string msgType)
        => QueryFor(msgType).Parameters;

    #endregion

    #region Public Interface

    /// <summary>
    /// The PV1-2 patient class a message of <paramref name="msgType"/> should carry.
    /// </summary>
    /// <param name="msgType">The message type, qualified or not.</param>
    /// <returns>An HL7 Table 0004 code.</returns>
    public static string PatientClass(string msgType)
        => VisitFor(msgType).PatientClass;

    /// <summary>
    /// Whether a message of <paramref name="msgType"/> should value PV1-44, the admit date/time.
    /// </summary>
    /// <param name="msgType">The message type, qualified or not.</param>
    /// <returns>True where the trigger describes an admission.</returns>
    public static bool CarriesAdmitTime(string msgType)
        => VisitFor(msgType).CarriesAdmitTime;

    /// <summary>
    /// Whether a message of <paramref name="msgType"/> carries the set ids and the assigned location, or only
    /// the patient's identity and class.
    /// </summary>
    public static bool CarriesDetail(string msgType)
        => VisitFor(msgType).CarriesDetail;

    /// <summary>
    /// Whether a message of <paramref name="msgType"/> should value PV1-45, the discharge date/time.
    /// </summary>
    /// <param name="msgType">The message type, qualified or not.</param>
    /// <returns>True where the trigger records a discharge.</returns>
    public static bool CarriesDischargeTime(string msgType)
        => VisitFor(msgType).CarriesDischargeTime;

    /// <summary>
    /// QPD-1, the Message Query Name a message of <paramref name="msgType"/> carries.
    /// </summary>
    /// <param name="msgType">The message type, qualified or not.</param>
    /// <returns>The query name the IHE transaction profiling the query defines.</returns>
    /// <exception cref="NotSupportedException">The trigger carries no query this map names.</exception>
    public static string QueryName(string msgType)
        => QueryFor(msgType).QueryName;

    /// <summary>
    /// ORC-1 for a message of <paramref name="msgType"/>.
    /// </summary>
    /// <param name="msgType">The message type, qualified or not.</param>
    /// <returns>An HL7 Table 0119 code.</returns>
    public static string OrderControl(string msgType)
        => OrderControlByTrigger.GetValueOrDefault(
            Hl7MessageStructures.KeyOf(msgType, EncodingChars.Default.Component), NewOrder);

    #endregion
}
