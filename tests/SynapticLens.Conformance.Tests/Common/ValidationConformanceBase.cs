using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests.Common;

/// <summary>
/// The messages, standards and helpers the validation conformance classes are written against.
/// </summary>
/// <remarks>
/// Shared rather than per-area because most of them are used by more than one requirement area: the publisher's
/// reference messages, the standards under test, the builders. A base class keeps exactly one definition of
/// each, which matters most for the NIST reference messages — duplicating a publisher's artefact across files is
/// how the copies drift apart. <c>docs/reference/design.md</c> has the reasoning behind the split.
/// <para>
/// Inheritance rather than a static helper, so a test body names a fixture without qualifying it. The suite's own
/// meta-tests read methods with <c>DeclaredOnly</c>, so inherited members are never mistaken for tests or counted
/// twice.
/// </para>
/// </remarks>
public abstract class ValidationConformanceBase
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    // Pinned to ITI common over v2.6 rather than the default target: the rules the helpers below exercise were
    // written against that layer, and what they assert should not move when the default does.
    private readonly Hl7Validator _validator = new(ItiCommonV26);

    protected const string CleanAdt =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01^ADT_A01|MSG00001|P|2.5\r"
        + "EVN|A01|20240101120000\r"
        + "PID|1||12345^^^MRN||Doe^John\r"
        + "PV1|1|I|WARD^101^A";

    #endregion

    #region Non-Public Properties/Methods

    // MSH-3..6 (routing) and MSH-8 (security) all empty; everything else mandatory is present.
    protected const string EmptyRoutingAdt =
        "MSH|^~\\&|||||20240101120000||ADT^A28|MSG1|P|2.5\rEVN|A28|20240101120000\rPID|1||X";

    protected static Hl7Standard PcdCommon { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);

    // The reference acknowledgement published by NIST beside the PCD-01 message, and the thirteenth of the
    // publisher reference messages. It lived as a local const inside AckConformanceTests until the placement
    // guard needed the whole set in one place — which is what this class is for, and why a second copy was not
    // written: duplicating a publisher's artefact across files is how the copies drift apart.
    protected const string NistReferenceAcknowledgement =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20121205100748-0500||ACK^R01^ACK|NIST-121205100748317|P|2.6|||NE|NE\r"
        + "MSA|CA|6349029525714932151";

    /// <summary>
    /// An ORU carrying the given OBX lines, with an MSH that already satisfies the PCD common layer.
    /// </summary>
    protected static string ObservationReport(params string[] segments)
        => "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\rPID|1||X\r"
        + string.Join('\r', segments);

    // The reference PCD-01 message published with the NIST DEV/PCD test tool alongside the conformance profile.
    // Using it matters because it is an *independent* artefact: it was not written to satisfy these rules, so it
    // tests them against what the profile's own publisher considers a representative message.
    protected const string NistReferenceOru =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility|20061215111017-0500||ORU^R01^ORU_R01|19|P|2.6|||AL|NE||ASCII|EN^English^ISO639||IHE_PCD_001^IHE PCD^1.3.6.1.4.1.19376.1.6.4.1^ISO\r"
        + "PID|||HO2009001^^^NIST^PI||Hon^Albert^^^^^L|Adams^^^^^^L|19610101|M|||15 N Saguaro^^Tucson^AZ^85701^^M\r"
        + "PV1||I|HO Surgery^OR^1|\r"
        + "OBR|1|MDC^DEV_DEVICE_MR^XYZ^EUI-64|MDC^DEV_DEVICE_MR^XYZ^EUI-64|263875^MDC_DIM_KILO_G^MDC^kg^kg^UCUM|||20090123134941\r"
        + "OBX|1|NM|151868^MDC_VOL_AWAY_TIDAL^MDC|1.0.1.14128427.1|350|263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM|||||X|||20090123134941|||||20090123134941\r"
        + "OBX|2|NM|151880^MDC_VOL_MINUTE_AWAY^MDC|1.0.1.14128427.1|6|265216^MDC_DIM_L_PER_MIN^MDC^L/min^L/min^UCUM|||||X|||20090123134941|||||20090123134941\r"
        + "OBX|8|ST|184330^MDC_DRUG_NAME_TYPE^MDC|52082789.1.2.201|String||||||R";

    // The IHE OIDs the PCD-01 profile's MSH-21 constraint admits. Written out rather than read from the profile,
    // so the test pins what the published constraint says instead of restating whatever was imported.
    protected const string IhePcdOid = "1.3.6.1.4.1.19376.1.6.4.1";

    protected const string IhePcdAlternateOid = "1.3.6.1.4.1.19376.1.6.1.1.1";

    protected static Hl7Standard Acm { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdAcm)]);

    // The reference PCD-04 alert published with the NIST DEV/PCD test tool alongside its profile. As with
    // PCD-01's, its value is that the publisher wrote it: it owes nothing to the rules being tested.
    protected const string NistReferenceAlert =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20121128113727-0500||ORU^R40^ORU_R40|6348969944767397163|P|2.6|||AL|NE||ASCII|||"
        + "IHE_PCD_004^IHE PCD^1.3.6.1.4.1.19376.1.6.1.4.1^ISO\r"
        + "PID|||HO2009001^^^AA1^PI||Hon^Albert^^^^^L|Adams^^^^^^L|19610101000000-0600|M|||"
        + "15 N Saguaro^^Tucson^AZ^85701^^M\r"
        + "PV1||I|HO Surgery^OR^1\r"
        + "OBR|1|634896994476739716^PAT_DEVICE_BBRAUN^0012211839000001^EUI-64|"
        + "E0001_23_2^PAT_DEVICE_BBRAUN^0012211839000001^EUI-64|196616^MDC_EVT_ALARM^MDC|||20121128113727-0600\r"
        + "OBX|1||70049^MDC_DEV_PUMP_INFUS_LVP_MDS^MDC|1.0.0.0|||||||X|||||||I0001^^0012210000000000^EUI-64\r"
        + "OBX|2||70050^MDC_DEV_PUMP_INFUS_LVP_VMD^MDC|1.1.0.0|||||||X\r"
        + "OBX|3|CWE|196616^MDC_EVT_ALARM^MDC|1.1.0.0.1|197336^MDC_EVT_BATT_DEPL^MDC^^^^^^Battery Empty"
        + "||||||F|||20180118103906-0500\r"
        + "OBX|4|CWE|68480^MDC_ATTR_ALERT_SOURCE^MDC|1.1.0.0.2|70049^MDC_DEV_PUMP_INFUS_LVP_MDS^MDC"
        + "||||||F|||||||I0001^^0012210000000000^EUI-64\r"
        + "OBX|5|ST|68481^MDC_ATTR_EVENT_PHASE^MDC|1.1.0.0.3|start||||||F\r"
        + "OBX|6|ST|68482^MDC_ATTR_ALARM_STATE^MDC|1.1.0.0.4|active||||||F\r"
        + "OBX|7|ST|68483^MDC_ATTR_ALARM_INACTIVATION_STATE^MDC|1.1.0.0.5|enabled||||||F\r"
        + "OBX|8|ST|68484^MDC_ATTR_ALARM_PRIORITY^MDC|1.1.0.0.6|PN||||||F\r"
        + "OBX|9|ST|68485^MDC_ATTR_ALERT_TYPE^MDC|1.1.0.0.7|ST||||||F";

    /// <summary>
    /// An ACM message of the given type, with an MSH that already satisfies the PCD common layer.
    /// </summary>
    protected static string AlertMessage(string msgType, params string[] segments)
        => $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6|||AL|NE\rPID|1||X\r"
        + string.Join('\r', segments);

    protected static Hl7Standard Ipec { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdIpec)]);

    // The reference PCD-10 infusion-pump event published with the NIST DEV/PCD test tool alongside its profile.
    // Same value as the other two reference messages: the publisher wrote it, so it owes nothing to the rules
    // being tested. This one is richer than DEC's or ACM's — a four-level containment tree (MDS, VMD, delivery
    // info, infusate source) across 20 OBX rows — which is why it is worth carrying whole rather than trimmed.
    protected const string NistReferenceInfusion =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20121205155333-0500||ORU^R42^ORU_R01|6349031961347688231|P|2.6|||AL|NE||ASCII|||"
        + "IHE_PCD_010^IHEPCD^1.3.6.1.4.1.19376.1.6.1.10.1^ISO\r"
        + "PID|||HO2009001^^^AA1^PI||Hon^Albert^^^^^L|Adams^^^^^^L|19610101000000-0600|M\r"
        + "PV1||I|HOSurgery^OR^1\r"
        + "OBR|1|634903196134958823^DEVICE^0012211839000001^EUI-64|"
        + "634903196134958823^DEVICE^0012211839000001^EUI-64|Sodiumchloride0.9%^Sodiumchloride0.9%"
        + "|||20121205155333-0600\r"
        + "OBX|1||70049^MDC_DEV_PUMP_INFUS_LVP_MDS^MDC|1.0.0.0|||||||X|||||N0001||"
        + "E0001^^0012210000000000^EUI-64\r"
        + "OBX|2|ST|67880^MDC_ATTR_ID_MODEL^MDC|1.0.0.1|manufacturer=\"PumpVendor\" model=\"Pump Model\"||||||R\r"
        + "OBX|3|CWE|67972^MDC_ATTR_SYS_ID^MDC|1.0.0.2|E0001^0012210000000000^EUI-64||||||R\r"
        + "OBX|4|ST|67886^MDC_ATTR_ID_SOFT^MDC|1.0.0.3|47282||||||R\r"
        + "OBX|1||70050^MDC_DEV_PUMP_INFUS_LVP_VMD^MDC|1.1.0.0|||||||X|||||N0001||"
        + "E0001^^0012210000000000^EUI-64\r"
        + "OBX|6|CWE|68487^MDC_ATTR_EVT_COND^MDC|1.1.0.1|197288^MDC_EVT_PUMP_DELIV_START^MDC||||||R\r"
        + "OBX|7|ST|68488^MDC_ATTR_EVT_SOURCE^MDC|1.1.0.2|Primary||||||R\r"
        + "OBX|8||70067^MDC_DEV_PUMP_DELIVERY_INFO^MDC|1.1.1.0|||||||X\r"
        + "OBX|9|CWE|184519^MDC_PUMP_INFUSING_STATUS^MDC|1.1.1.1|^pump-status-infusing||||||R\r"
        + "OBX|10|NM|157784^MDC_FLOW_FLUID_PUMP^MDC|1.1.1.2|16.0000|"
        + "265266^MDC_DIM_MILLI_L_PER_HR^MDC^mL/h^mL/h^UCUM|||||R\r"
        + "OBX|11|NM|158080^MDC_VOL_FLUID_DELIV_PUMP_TOTAL^MDC|1.1.1.3|0|"
        + "263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM|||||R\r"
        + "OBX|12|CWE|158015^MDC_PUMP_ENABLED_SOURCES^MDC|1.1.1.4|^pump-source-info-primary||||||R\r"
        + "OBX|13|CWE|158016^MDC_PUMP_ACTIVE_SOURCES^MDC|1.1.1.5|^pump-source-info-primary||||||R\r"
        + "OBX|14||70071^MDC_DEV_PUMP_INFUSATE_SOURCE_PRIMARY_CHAN^MDC|1.1.2.0|||||||X\r"
        + "OBX|15|CWE|158005^MDC_PUMP_CURRENT_DELIVERY_STATUS^MDC|1.1.2.1|"
        + "^pump-delivery-status-delivering||||||R\r"
        + "OBX|16|CWE|158008^MDC_PUMP_PROGRAM_DELIVERY_MODE^MDC|1.1.2.2|"
        + "^pump-program-delivery-mode-continuous||||||R\r"
        + "OBX|17|CWE|158009^MDC_PUMP_PROGRAM_STATUS^MDC|1.1.2.3|^pump-program-status-active||||||R\r"
        + "OBX|18|ST|158012^MDC_PUMP_SOURCE_CHANNEL_LABEL^MDC|1.1.2.4|Primary||||||R\r"
        + "OBX|19|NM|157993^MDC_VOL_FLUID_DELIV_TOTAL^MDC|1.1.2.5|0|"
        + "263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM|||||R\r"
        + "OBX|20|ST|184516^MDC_PUMP_DRUG_LIBRARY_CARE_AREA^MDC|1.1.2.6|Acute Care Conti.||||||R\r"
        + "OBX|22|ST|184514^MDC_DRUG_NAME_LABEL^MDC|1.1.2.8|Sodiumchloride0.9%||||||R\r"
        + "OBX|23|NM|16935000^MDC_FLOW_FLUID_PUMP_SETTING^MDC|1.1.2.9|16.0000|"
        + "265266^MDC_DIM_MILLI_L_PER_HR^MDC^mL/h^mL/h^UCUM|||||R\r"
        + "OBX|24|NM|158100^MDC_VOL_FLUID_DELIV_LIMIT^MDC|1.1.2.10|1.000|"
        + "263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM|||||R";

    protected static Hl7Standard Idco { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdIdco)]);

    /// <summary>
    /// A target applying DEC and IDCO together, which both publish <c>ORU^R01^ORU_R01</c>.
    /// </summary>
    /// <remarks>
    /// The picker can build this, so the validator has to answer for it. Which of the two governs a message is
    /// decided by the profile identifier the message itself carries in MSH-21, not by the order the profiles
    /// happen to sit in — see <c>ProfileSelectionTests</c> for the unit-level statement of that.
    /// </remarks>
    protected static Hl7Standard DecAndIdco { get; } =
        new(Hl7Version.V26, [
            new AppliedProfile(IheProfileCatalogue.PcdDec),
            new AppliedProfile(IheProfileCatalogue.PcdIdco),
        ]);

    // The reference PCD-09 implantable-device observation published with the NIST DEV/PCD test tool alongside
    // its profile. Same standing as the other reference messages: the publisher wrote it, so it owes nothing to
    // the rules being tested. Transcribed verbatim, trailing empty fields included — they are what the artefact
    // says, and trimming them would quietly make it a different message.
    protected const string NistReferenceIdco =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20110929184447-0500||ORU^R01^ORU_R01|1|P|2.6|||AL|NE||UNICODE UTF-8|||"
        + "IHE_PCD_009^IHE PCD^1.3.6.1.4.1.19376.1.6.1.9.1^ISO\r"
        + "PID|||MODEL:E102/SERIAL:999004^^^BSX^U||BostonA^Carrie^^^^^L||19610401|U|||\r"
        + "OBR|1||123456|754051^MDC_IDC_ENUM_SESS_TYPE_Remote^MDC|||20111025100000|20111025100000"
        + "|||||||||||||||||F\r"
        + "NTE|1|P|Remote follow-up observation (a comment can go here concerning the OBR/interrogation section).\r"
        + "OBX|1|CWE|720897^MDC_IDC_DEV_TYPE^MDC||CRT_D^Cardiac Resynchronization Therapy - Defibrillator"
        + "||||||F|||||||\r"
        + "OBX|2|ST|720898^MDC_IDC_DEV_MODEL^MDC||N118||||||F|||||||\r"
        + "OBX|3|ST|720899^MDC_IDC_DEV_SERIAL^MDC||999001||||||F|||||||\r"
        + "OBX|4|CWE|720900^MDC_IDC_DEV_MFG^MDC||BSX^Boston Scientific||||||F|||||||\r"
        + "OBX|5|DTM|721025^MDC_IDC_SESS_DTM^MDC||20111025100000||||||F|||||||\r"
        + "OBX|6|CWE|721026^MDC_IDC_SESS_TYPE^MDC||Remote^Remote ||||||F|||||||\r"
        + "OBX|7|CWE|721280^MDC_IDC_MSMT_BATTERY_STATUS^MDC|1|BOS^Beginning of Service||||||F||||||| \r"
        + "OBX|8|NM|721344^MDC_IDC_MSMT_BATTERY_VOLTAGE^MDC|1|6.3|V|||||F|||||||\r"
        + "OBX|9|CWE|730752^MDC_IDC_SET_BRADY_MODE^MDC||DDD^DDD||||||F|||||||\r"
        + "OBX|10|NM|730880^MDC_IDC_SET_BRADY_LOWRATE^MDC||65|{beats}/min|||||F|||||||\r"
        + "OBX|11|NM|737520^MDC_IDC_STAT_BRADY_RA_PERCENT_PACED^MDC||0|%|||||F|||||||\r"
        + "OBX|12|NM|737536^MDC_IDC_STAT_BRADY_RV_PERCENT_PACED^MDC||00|%|||||F||||||| \r"
        + "OBX|13|RP|18750-0^Cardiac Electrophysiology Report^LN^MDC||"
        + "http://www.ihe.net/Technical_Framework/upload/IHE_PCD_TF_Supplement_IDCO_2009-08-10.pdf"
        + "||||||F|||20091025100000||||";

    protected static Hl7Standard Piv { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdPiv)]);

    // The reference [PCD-03] infusion order and its response, published with the NIST DEV/PCD test tool beside
    // their profiles. Both directions are carried because PIV is the first profile here whose two messages have
    // *different* profile identifiers, so one of them cannot stand in for the other.
    protected const string NistReferenceInfusionOrder =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20111209111017-0500||RGV^O15^RGV_O15|19|P|2.6|||AL|AL||ASCII|EN^English^ISO639||"
        + "IHE_PCD_O15^IHE PCD^1.3.6.1.4.1.19376.1.6.1.3.1^ISO\r"
        + "PID|||HO2009001^^^NIST^PI||Hon^Albert^^^^^L|Adams^^^^^^L|19610101|M|||"
        + "15 N Saguaro^^Tucson^AZ^85701^^M\r"
        + "ORC|RE|12345|||||||20111209111017||||||||||N0001\r"
        + "RXG|1|||3333^Heparin|500||263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM||||||||1250|"
        + "267840^MDC_DIM_X_INTL_UNIT_PER_HR^MDC^[iU]/h^[iU]/h^UCUM|25000|"
        + "267616^MDC_DIM_X_INTL_UNIT^MDC^[iU]^[iU]^UCUM|||||500|"
        + "263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM\r"
        + "RXR|^IV^HL70162||^IVP^HL70164|^IV^HL70165\r"
        + "OBX|1||69986^MDC_DEV_PUMP_INFUS_VMD^MDC||||||||X|||||||123^^A0001^EUI-64\r"
        + "OBX|2|NM|68063^MDC_ATTR_PT_WEIGHT^MDC||85.0|263875^MDC_DIM_KILO_G^MDC^kg^kg^UCUM";

    protected const string NistReferenceInfusionOrderResponse =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20111007170200-0500||RRG^O16^RRG_O16|NIST-111007170200236|P|2.6|||AL|NE|||||"
        + "IHE_PCD_O16^IHE PCD^1.3.6.1.4.1.19376.1.6.1.3.2^ISO\r"
        + "MSA|AA|19";

    protected static Hl7Standard Memdmc { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdMemdmc)]);

    protected static Hl7Standard Memls { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdMemls)]);

    // The reference [PCD-15] device-management report published with the NIST DEV/PCD test tool beside its
    // profile. Transcribed verbatim, including the space inside `MDC_ ATTR_POWER_STAT` — that is what the
    // artefact says, and correcting it here would be editing the publisher's message to suit our rules.
    protected const string NistReferenceDeviceManagement =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20150119221713-0000||ORU^R44^ORU_R44|1421727433|P|2.6|||AL|NE||UNICODE UTF-8|en^English^ISO639||"
        + "IHE_PCD_015^IHE PCD^1.3.6.1.4.1.19376.1.6.1.15.1^ISO\r"
        + "OBR|1|2000101^Medfusion 4000^001A010000000001^EUI-64|"
        + "2000101^Medfusion 4000^001A010000000001^EUI-64|69135^MDC_OBS_MEM^MDC|||20150119221713-0000\r"
        + "OBX|1||69985^MDC_DEV_PUMP_INFUS_MDS^MDC|1.0.0.0|||||||X\r"
        + "OBX|2|ST|67880^MDC_ATTR_ID_MODEL^MDC|1.0.0.1|manufacturer= Device Vendor model=Medfusion 4000"
        + "||20150119221713-0000||||F\r"
        + "OBX|3|CWE|67972^MDC_ATTR_SYS_ID^MDC|1.0.0.2|2000101^001A010000000001^EUI-64"
        + "||20150119221713-0000||||F\r"
        + "OBX|4|CWE|67925^MDC_ ATTR_POWER_STAT^MDC|1.0.0.3|^OFF||20150119221713-0000||||F|||||||"
        + "2000101^Medfusion 4000^001A010000000001^EUI-64\r"
        + "OBX|5|ST|68512^MDC_ATTR_LS_NAME^MDC|1.0.0.4|IV Pump 2012078||||||F|||20150127110822.229-0800\r"
        + "OBX|6|PL|68513^MDC_ATTR_LS_LOCATION^MDC|1.0.0.5|"
        + "^^^Fraser Health^^^North Building^Main Floor^Nurse Station||||||F|||20150127110822.229-0800||||"
        + "112213000174^GuardRFID^^L\r"
        + "OBX|7|NM|68525^MDC_ATTR_LS_COORD_X^MDC|1.0.0.6|406|263441^MDC_DIM_CENTI_M^MDC|||||F|||"
        + "20150127110822.229-0800||||112213000174^GuardRFID^^L\r"
        + "OBX|8|NM|68526^MDC_ATTR_LS_COORD_Y^MDC|1.0.0.7|917|263441^MDC_DIM_CENTI_M^MDC|||||F|||"
        + "20150127110822.229-0800||||112213000174^GuardRFID^^L\r"
        + "OBX|9|NM|68527^MDC_ATTR_LS_COORD_Z^MDC|1.0.0.8|0|263441^MDC_DIM_CENTI_M^MDC|||||F|||"
        + "20150127110822.229-0800||||112213000174^GuardRFID^^L";

    // The reference [PCD-16] location report, likewise verbatim — spaces inside `MDC_EVT_LS_ DEVICE ` and
    // trailing on several unit codes included.
    protected const string NistReferenceLocationServices =
        "MSH|^~\\&|SendingApplication|SendingFacility|ReceivingApplication|ReceivingFacility"
        + "|20140213165004.434-0800||ORU^R45^ORU_R45|132449|P|2.6|||AL|NE|||||"
        + "IHE_PCD_016^IHE PCD^1.3.6.1.4.1.19376.1.6.1.16.1^ISO\r"
        + "OBR|1||8^LSVendor^705AB6FFFEB5D14D^EUI-64|203776^MDC_EVT_LS_ DEVICE ^MDC|||"
        + "20140213165004.434-0800\r"
        + "OBX|1|PL|68513^MDC_ATTR_LS_LOCATION^MDC|1.0.0.0|"
        + "^^^Fraser Health^^^South BuildingS^Floor 1^Emergency Department||||||F|||"
        + "20140215181304.697-0500||||10006^THNAME^^~112212000001^TAGNO^^\r"
        + "OBX|2|ST|68512^MDC_ATTR_LS_NAME^MDC|1.0.0.1|IV Pump 2012078||||||F|||20150127110822.229-0800\r"
        + "OBX|3|NM|68525^MDC_ATTR_LS_COORD_X^MDC|1.0.0.2|5350|263441^MDC_DIM_CENTI_M^MDC|||||F|||"
        + "20140215181304.697-0500||||10006^THNAME^^~112212000001^TAGNO\r"
        + "OBX|4|NM|68526^MDC_ATTR_LS_COORD_Y^MDC|1.0.0.3|16430|263441^MDC_DIM_CENTI_M^MDC|||||F|||"
        + "20140215181304.697-0500||||10006^THNAME^^~112212000001^TAGNO\r"
        + "OBX|5|NM|68527^MDC_ATTR_LS_COORD_Z^MDC|1.0.0.4|0|263441^MDC_DIM_CENTI_M^MDC|||||F|||"
        + "20140215181304.697-0500||||10006^THNAME^^~112212000001^TAGNO\r"
        + "OBX|6|ST|68517^MDC_ATTR_LS_REF_NAME^MDC|1.0.0.5|Fraser ED||||||F\r"
        + "OBX|7|NM|68519^MDC_ATTR_LS_REF_GPS_LAT^MDC|1.0.0.6|26.0795|262880^MDC_DIM_ANG_DEG|||||F\r"
        + "OBX|8|NM|68520^MDC_ATTR_LS_REF_GPS_LON^MDC|1.0.0.7|80.2287|262880^MDC_DIM_ANG_DEG |||||F\r"
        + "OBX|9|NM|68521^MDC_ATTR_LS_REF_GPS_ALT^MDC|1.0.0.8||263424^MDC_DIM_X_M |||||F\r"
        + "OBX|10|NM|68535^MDC_ATTR_GPS_COORD_ACCY^MDC|1.0.0.9||262880^MDC_DIM_ANG_DEG |||||F\r"
        + "OBX|11|NM|68539^MDC_ATTR_GPS_ALT_ACCY^MDC|1.0.0.10||263424^MDC_DIM_X_M |||||F";

    protected static Hl7Standard Pcim { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdPcim)]);

    // PCIM's four reference messages, published with the NIST DEV/PCD test tool beside their profiles. The two
    // ORU^R01s are the point: same message type, different profile identifier in MSH-21, and only that tells
    // [DEV-51] (device to manager) from [DEV-52] (manager to consumer).
    protected const string NistReferenceSubscribe =
        "MSH|^~\\&|MonitorGateway||AssocMgr||20160726160000||QSB^Z66^QSB_Q16|12d1579|P|2.6|||AL|NE||8859/1|||"
        + "IHE_DEV_019^IHE PCD^1.3.6.1.4.1.19376.1.6.1.19.1^ISO\r"
        + "QPD|Q66^Device-Patient Subscription|Q0044|@PV1.3.1^EQ^MICU~@PV1.3.2^EQ^10\r"
        + "RCP|I||R^^HL70394||";

    protected const string NistReferenceCancelSubscription =
        "MSH|^~\\&|MonitorGateway||AssocMgr||20160726200000||QSX^J66^QSX_J01|12d1879|P|2.6|||AL|NE||8859/1|||"
        + "IHE_DEV_019^IHE PCD^1.3.6.1.4.1.19376.1.6.1.19.1^ISO\r"
        + "QID|Q0044|Q66^Device-Patient Subscription";

    protected const string NistReferenceAssociationToManager =
        "MSH|^~\\&|CritCare||AssocMgr||20160726123002||ORU^R01^ORU_R01|12d15a9|P|2.6|||AL|AL|USA||||"
        + "IHE_DEV_051^IHE PCD^1.3.6.1.4.1.19376.1.6.1.51.1^ISO\r"
        + "PID|||AB60001^^^A^PI||Spaniel^C^R^^^^L\r"
        + "PV1||E|3 WEST ICU^3001^1\r"
        + "OBR|||15404652|69136^MDC_OBS_ASSOCIATION_PATIENT_DEVICE^MDC|||20160726120000|20160726123000\r"
        + "OBX|1|CWE|68487^MDC_ATTR_EVT_COND^MDC||198332^MDC_EVT_ASSOCIATION_PATIENT_DEVICE^MDC||||||F\r"
        + "PRT|1|UC||EQUIP^EQUIP^HL70912|||||3 WEST ICU^3001^1|MON5588^^231A8456B1CB2366^EUI-64"
        + "|20160726120000\r"
        + "PRT|2|UC||AUT^AUT^HL70912|58793^Diesel^N||||3 WEST ICU^3001^1||20160726123000";

    protected const string NistReferenceAssociationToConsumer =
        "MSH|^~\\&|AssocMgr||AssocConsumer||20160726160000||ORU^R01^ORU_R01|12d1599|P|2.6|||AL|AL|USA||||"
        + "IHE_DEV_052^IHE PCD^1.3.6.1.4.1.19376.1.6.1.52.1^ISO\r"
        + "PID|||AB60001^^^A^PI||McMurphy^R^P^^^^L\r"
        + "PV1||E|3 WEST ICU^3001^1\r"
        + "OBR|||2543241^^020000FFFE000000^EUI-64|69136^MDC_OBS_ASSOCIATION_PATIENT_DEVICE^MDC"
        + "|||20160726160000|20160726160000\r"
        + "OBX|1|CWE|68487^MDC_ATTR_EVT_COND^MDC||198332^MDC_EVT_ASSOCIATION_PATIENT_DEVICE^MDC||||||F\r"
        + "PRT|1|UC||EQUIP^EQUIP^HL70912|||||3 WEST ICU^3001^1|MON5596^^231A8456B1CB2366^EUI-64"
        + "|20160726160000\r"
        + "PRT|2|UC||AUT^AUT^HL70912|58796^Ratched^N||||3 WEST ICU^3001^1||20160726160000\r"
        + "PRT|3|UC||RO^RO^HL70912|58796^Ratched^N||||3 WEST ICU^3001^1||20160726164500";

    protected static Hl7Standard DecWithWaveforms { get; } =
        new(Hl7Version.V26, [
            new AppliedProfile(IheProfileCatalogue.PcdDec, ContentModules: [IheContentModuleCatalogue.Wcm]),
        ]);

    protected static Hl7Standard DecWithoutWaveforms { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    // ACM hosts the waveform module too, and is where the module's own rules stay *observable*: NIST publishes
    // no profile for its [PCD-05] transaction, so nothing machine-read covers an ORA^R41 and the module is not
    // superseded there. Under a covered message type the published profile requires OBX-3/OBX-4 itself and the
    // module stands down, which is correct but makes the module's effect invisible — see
    // ValidationWcmConformanceTests.
    protected static Hl7Standard AcmWithWaveforms { get; } =
        new(Hl7Version.V26, [
            new AppliedProfile(IheProfileCatalogue.PcdAcm, ContentModules: [IheContentModuleCatalogue.Wcm]),
        ]);

    protected static Hl7Standard AcmWithoutWaveforms { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdAcm)]);

    // [PCD-05] Report Alert Status, which no published profile covers.
    protected const string ReportAlertStatusType = "ORA^R41^ORA_R41";

    // A continuous-waveform observation group (OBR-4 = MDC_OBS_WAVE_CTS) whose observation omits its sub-id.
    protected const string WaveformGroupWithoutSubId =
        "OBR|1|||69121^MDC_OBS_WAVE_CTS^MDC\rOBX|1|NA|150456^MDC_PULS_OXIM_SAT_O2^MDC||98";

    // MDC_ATTR_ALERT_INDICATION admits exactly four values — none, visual, audio, haptic — and nothing else.
    protected const string AlertIndication = "68492^MDC_ATTR_ALERT_INDICATION^MDC";

    protected const string Visual = "477444^MDC_ENUMGV_ATTR_ALERT_INDICATION__VISUAL^MDC";

    protected const string BeatsPerMinute = "264864^MDC_DIM_BEAT_PER_MIN^MDC"; // a real term; not one of the four

    // A PCD-01 that satisfies the PCD common layer: MSH-3 present, acknowledgement fields valued AL/NE, and the
    // ORU^R01 segments. Individual tests vary one thing from it so each rule is isolated.
    protected const string DecOru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X\rOBR|1\rOBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC||120|266016^MDC_DIM_MMHG^MDC";

    protected static Hl7Standard ItiCommonV26 { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]);

    protected static Hl7Standard Dec { get; } =
        new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

    protected static IReadOnlyList<ValidationResult> ValidateAs(Hl7Standard standard, string raw)
        => new Hl7Validator(standard).Validate(new Hl7Parser().Parse(raw));

    // MSH-7 carrying its TS degree-of-precision component ('S' = to the second). Legitimate under v2.5, where
    // MSH-7 is the composite TS; malformed under v2.6, where it is a bare DTM.
    protected const string PrecisionQualifiedTimestampAdt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000^S||ADT^A28|MSG1|P|2.5|||AL|NE\rEVN|A28|20240101120000\rPID|1||X";

    // MSH-3 present (R under PCD), MSH-4..6 empty (RE under PCD but R+ under ITI), MSH-8 empty, and the segment
    // stops at MSH-12 so the PCD acknowledgement fields MSH-15/16 are absent. One input, three different verdicts.
    protected const string PcdLeverAdt =
        "MSH|^~\\&|App||||20240101120000||ADT^A28|MSG1|P|2.5\rEVN|A28|20240101120000\rPID|1||X";

    protected static int[] MshRequiredFieldsFor(Hl7Standard standard, string raw)
        =>
        [
            .. new Hl7Validator(standard).Validate(new Hl7Parser().Parse(raw))
                .Where(r => r.RuleName == "MSH-Required")
                .Select(r => r.FieldIndex!.Value)
                .OrderBy(i => i),
        ];

    protected ParsedMessage Parse(string raw)
        => _parser.Parse(raw);

    protected IReadOnlyList<ValidationResult> Validate(string raw)
        => _validator.Validate(_parser.Parse(raw));

    #endregion

    #region Public Interface

    #endregion
}
