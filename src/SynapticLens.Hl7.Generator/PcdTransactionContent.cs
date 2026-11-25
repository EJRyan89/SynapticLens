using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// The observation a synthesized PCD result carries by default.
/// </summary>
/// <remarks>
/// Components are written with the catalogue's <c>^</c> and swapped for the message's own separator when the
/// segment is built — the same convention the catalogue's qualified message types follow.
/// </remarks>
/// <param name="ValueType">OBX-2, an HL7 Table 0125 code.</param>
/// <param name="Identifier">OBX-3, the MDC term observed.</param>
/// <param name="Value">OBX-5.</param>
/// <param name="Units">OBX-6, or empty where the value has none.</param>
/// <param name="CarriesContainment">
/// Whether OBX-4 is a containment path. DEC, ACM and IPEC place every observation in the device tree (DEV TF-2
/// App B.8.1); IDCO's rows do not, and its profile leaves OBX-4 required-but-may-be-empty.
/// </param>
internal sealed record PcdObservation(
    string ValueType, string Identifier, string Value, string Units, bool CarriesContainment);

/// <summary>
/// What a PCD transaction's order and default observation say.
/// </summary>
/// <param name="ServiceId">OBR-4, the Universal Service Identifier.</param>
/// <param name="Observation">The observation the result carries when the caller states none.</param>
internal sealed record PcdTransaction(string ServiceId, PcdObservation Observation);

/// <summary>
/// The content each PCD transaction's generated result carries, keyed by the profile that defines it.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Keyed by profile, not by trigger</strong>, because the trigger does not decide it: DEC's [PCD-01] and
/// IDCO's [PCD-09] are both <c>ORU^R01^ORU_R01</c>, with the same segments, and say different things in them — a
/// monitored vital sign against an implanted device's interrogation. <see cref="TriggerEventContent"/> is the
/// right home for what a trigger implies; this is what a <em>transaction</em> implies.
/// </para>
/// <para>
/// <strong>Generator-only, for <see cref="TriggerEventContent"/>'s reason.</strong> No rule requires any particular
/// service or observation — the validator checks that the codes are MDC terms and the units belong to them, which
/// every entry below satisfies, but which term is a choice about what is worth sending.
/// </para>
/// <para>
/// <strong>Every value is sourced</strong>: DEV TF-2 for DEC's and ACM's orders, the MDC nomenclature for DEC's
/// pairing of term and unit, and each remaining transaction's publisher reference message under
/// <c>standards/nist-pcd-profiles/</c> for the rest.
/// </para>
/// </remarks>
internal static class PcdTransactionContent
{
    #region Non-Public Data Members

    /// <summary>
    /// A pulse rate of 72 per minute — MDC_PULS_OXIM_PULS_RATE measured in MDC_DIM_BEAT_PER_MIN, a pairing the
    /// nomenclature itself lists — placed in the device tree.
    /// </summary>
    private static readonly PcdObservation PulseRate = new(
        "NM", "149530^MDC_PULS_OXIM_PULS_RATE^MDC", "72", "264864^MDC_DIM_BEAT_PER_MIN^MDC", CarriesContainment: true);

    /// <summary>
    /// DEV TF-2 §B.7: the SNOMED CT standing order patient monitoring reports under, the one its Appendix E.1
    /// PCD-01 example carries.
    /// </summary>
    private const string MonitoringOfPatient = "182777000^monitoring of patient^SCT";

    private static readonly PcdTransaction Monitoring = new(MonitoringOfPatient, PulseRate);

    private static readonly Dictionary<string, PcdTransaction> ByProfile = new(StringComparer.Ordinal)
    {
        [IheProfileCatalogue.PcdDec] = Monitoring,

        // §B.7.1: a Report Alert's OBR-4 identifies the packaged content as an alarm, rather than naming a
        // standing order.
        [IheProfileCatalogue.PcdAcm] = Monitoring with { ServiceId = "196616^MDC_EVT_ALARM^MDC" },

        // An infusion pump event reports the event itself: the event-condition attribute naming the start of
        // delivery, as the publisher's [PCD-10] reference message reports it. Its order stays the §B.7 standing
        // order, which that section states for every PCD transaction.
        [IheProfileCatalogue.PcdIpec] = new(
            MonitoringOfPatient,
            new("CWE", "68487^MDC_ATTR_EVT_COND^MDC", "197288^MDC_EVT_PUMP_DELIV_START^MDC", string.Empty,
                CarriesContainment: true)),

        // An interrogation session and the implanted device it read, both as the publisher's [PCD-09] reference
        // message states them: OBR-4 a remote follow-up, and the first observation row the device's type. IDCO
        // types both fields CWE_PCD_ICDO, which requires the code and its coding system — the MDC IDC terms
        // (IEEE 11073-10103) supply both.
        [IheProfileCatalogue.PcdIdco] = new(
            "754051^MDC_IDC_ENUM_SESS_TYPE_Remote^MDC",
            new("CWE", "720897^MDC_IDC_DEV_TYPE^MDC", "CRT_D^Cardiac Resynchronization Therapy - Defibrillator",
                string.Empty, CarriesContainment: false)),
    };

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// What a result generated for <paramref name="profileId"/> carries — DEC's monitoring content where the
    /// profile states nothing of its own, which is what a PCD target defining no transaction has always received.
    /// </summary>
    /// <param name="profileId">The catalogue id of the profile defining the transaction, or null.</param>
    public static PcdTransaction For(string? profileId)
        => profileId is not null && ByProfile.TryGetValue(profileId, out PcdTransaction? transaction)
            ? transaction
            : Monitoring;

    #endregion
}
