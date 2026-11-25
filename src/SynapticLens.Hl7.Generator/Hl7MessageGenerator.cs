using System.Globalization;
using System.Text.RegularExpressions;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// Synthesizes HL7 v2 messages from a <see cref="GenerationSpec"/> — the write counterpart to the parser's read.
/// </summary>
/// <remarks>
/// The structure comes from <see cref="Hl7MessageStructures"/>, the same map the validator checks against, so
/// generated messages satisfy the validator by construction rather than by coincidence. Serialization is
/// delegated to <see cref="Hl7Encoder"/> (it already knows MSH's quirk: field 1 is the separator and field 2 the
/// encoding characters), and the encoded text is re-read with <see cref="Hl7Parser"/> so the result is
/// indistinguishable from an imported file.
/// </remarks>
public sealed partial class Hl7MessageGenerator
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private readonly Hl7Encoder _encoder = new();

    /// <summary>
    /// Shared with the Simulator from <c>Hl7.Core</c> — the repetition handling is worth having exactly once.
    /// </summary>
    private readonly FieldSubstitutor _substitutor = new();

    /// <summary>
    /// The component separator catalogue text is written with — the one <see cref="PcdTransactionContent"/> uses.
    /// </summary>
    private const char CatalogueComponent = '^';

    /// <summary>
    /// HL7 Table 0125, the value types OBX-2 names.
    /// </summary>
    private const string ValueTypeTable = "0125";

    /// <summary>
    /// The coded value type v2.6 names in Table 0125.
    /// </summary>
    private const string CodedWithExceptions = "CWE";

    /// <summary>
    /// The coded value type v2.5.1 names in its place.
    /// </summary>
    private const string CodedElement = "CE";

    /// <summary>
    /// OBX-11 for a synthesized measurement: a final result, which HL7 Table 0085 codes as F.
    /// </summary>
    private const string FinalResultStatus = "F";

    // HL7 Table 0200 — the legal name, which is the name type the PCD profiles' own reference messages carry.
    private const string LegalNameType = "L";

    // HL7 Table 0201 — a primary residence number, which is what PID-13 (phone number, home) is.
    private const string PrimaryResidenceNumber = "PRN";

    // HL7 Table 0202 — telephone, as against a fax, modem or cellular number.
    private const string TelephoneEquipment = "PH";

    /// <summary>
    /// The PID-7 (date/time of birth) format: a date alone, which every version's DTM and DT admit.
    /// </summary>
    private const string BirthDateFormat = "yyyyMMdd";

    /// <summary>
    /// What tells the second patient segment of a link apart from the first.
    /// </summary>
    /// <remarks>
    /// v2.5.1 §3.3.24: the two identifiers a link joins "identify the same patient", so the second PID keeps the
    /// name and changes only PID-3 — the same device <c>MRG</c>'s <c>PRIOR</c> uses for an identifier being
    /// replaced.
    /// </remarks>
    private const string LinkedIdentifierSuffix = "LINKED";

    /// <summary>
    /// The profile usage code for a field a conformant message must value.
    /// </summary>
    private const string RequiredFieldUsage = "R";

    /// <summary>
    /// The profile usage code for a field a conformant message must leave unvalued.
    /// </summary>
    private const string NotSupportedFieldUsage = "X";

    /// <summary>
    /// HL7's sequence-id data type (v2.6 §2.A.72) — a segment's set id where it carries one.
    /// </summary>
    private const string SetIdDatatype = "SI";

    /// <summary>
    /// A stamp for the trial instance built when deciding whether a position can be filled. Never emitted: the
    /// question is which fields come out valued, and no template leaves one empty only at some timestamps.
    /// </summary>
    private const string ProbeStamp = "20000101000000";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Whether a PCD profile is in force, which tightens several segments beyond the base standard. A targeted
    /// check for the handful of fields that differ; driving the generator from the conformance profile itself is
    /// not the general answer it looks like — a profile's required set is a conservative floor, weaker than the
    /// map this generator builds from, so reading it would emit less rather than more.
    /// </summary>
    private static bool PcdApplies(GenerationSpec spec)
        => spec.Standard.Applies(IheProfileCatalogue.PcdCommon);

    /// <summary>
    /// The applied profile that defines <paramref name="msgType"/>, or null when none does.
    /// </summary>
    /// <remarks>
    /// The seam for every rule that is really "what does the transaction being generated require" rather than
    /// "which profile is ticked". Naming DEC and <c>ORU^R01</c> at each caller would be correct and
    /// unextendable: ACM's Report Alert needs the identical treatment with different values.
    /// </remarks>
    private static IheProfileInfo? DefiningProfile(Hl7Standard standard, string msgType)
        => standard.Profiles
            .SelectMany(p => IheProfileCatalogue.WithRequired(p.ProfileId))
            .Distinct(StringComparer.Ordinal)
            .Select(IheProfileCatalogue.Find)
            .OfType<IheProfileInfo>()
            .FirstOrDefault(p => QualifiedTypeOf(p, msgType) is not null);

    /// <summary>
    /// <paramref name="profile"/>'s fully qualified form of <paramref name="msgType"/>, or null if it defines none.
    /// </summary>
    private static string? QualifiedTypeOf(IheProfileInfo profile, string msgType)
        => (profile.MessageTypes ?? []).FirstOrDefault(
            t => string.Equals(StructureKeyOf(t), msgType, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The <c>CODE^EVENT</c> prefix of a fully qualified <c>CODE^EVENT^STRUCTURE</c> message type.
    /// </summary>
    /// <remarks>
    /// Catalogue text, so the catalogue separator: these are a profile's published transactions, not wire bytes.
    /// Shared with <see cref="Hl7MessageStructures"/> rather than written twice — the two copies had to agree for
    /// the generator to offer exactly what the validator accepts, which is the one-map principle applied to the
    /// key as well as the value.
    /// </remarks>
    private static string StructureKeyOf(string qualifiedMessageType)
        => Hl7MessageStructures.KeyOf(qualifiedMessageType, EncodingChars.Default.Component);

    /// <summary>
    /// MSH-9, fully qualified with the message-structure component when an applied profile defines this type.
    /// </summary>
    /// <remarks>
    /// The PCD profiles pin MSH-9 to the qualified form (DEV TF-2 App B.1), so a message generated for one has to
    /// carry it — <c>ORU^R01^ORU_R01</c> for DEC's [PCD-01], <c>ORU^R40^ORU_R40</c> for ACM's [PCD-04]. A profile
    /// wins where one defines the type, because it states MSH-9 whole and may qualify a type differently from
    /// base HL7.
    /// <para>
    /// Otherwise the structure comes from <see cref="Hl7MessageStructures.MessageStructure"/>, the one sourced map
    /// both this and the validator read. A type the map does not cover generates unqualified rather than
    /// inventing a structure id, which is the same silence the validator keeps for it.
    /// </para>
    /// </remarks>
    private static string Msh9For(Hl7Standard standard, string msgType)
    {
        IheProfileInfo? profile = DefiningProfile(standard, msgType);
        if (profile is not null && QualifiedTypeOf(profile, msgType) is string qualified)
        {
            return qualified;
        }

        return Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, standard.Version, msgType) is string structure
            ? $"{msgType}{EncodingChars.Default.Component}{structure}"
            : msgType;
    }

    /// <summary>
    /// The literal the profiles publishing <paramref name="spec"/>'s type pin MSH-<paramref name="field"/> to, or
    /// null where none pins one.
    /// </summary>
    /// <remarks>
    /// Read from the imported profile's own constraint — the one the validator will judge the message by — rather
    /// than restated here, so the value has one home. Only a plain pin on the whole field counts: a constraint
    /// offering a choice, or reaching into a component, states no single value to emit.
    /// </remarks>
    private static string? PinnedMshValue(GenerationSpec spec, int field)
        => StructuresFor(spec.Standard, spec.MsgType)
            .SelectMany(profile => profile.Constraints.GetValueOrDefault(Hl7Segments.Msh) ?? [])
            .Select(constraint => constraint.Assertion)
            .Where(assertion => assertion is { Kind: IheAssertionKind.PlainText, Values.Count: 1 }
                && IheConstraintEvaluator.Targets(assertion).SequenceEqual([(field, null)]))
            .Select(assertion => assertion.Values!.Single())
            .FirstOrDefault();

    /// <summary>
    /// MSH as a field array: index 0 is the id, 1 the field separator, 2 the encoding characters, N is MSH-N.
    /// </summary>
    private static string[] BuildMsh(GenerationSpec spec, string stamp, string controlId)
    {
        List<string> msh =
        [
            Hl7Segments.Msh,
            EncodingChars.Default.Field.ToString(),
            EncodingChars.DefaultEncodingCharacters,
            spec.SendingApplication,   // MSH-3..6 — required under the IHE ITI layer (R+), so never left blank
            spec.SendingFacility,
            spec.ReceivingApplication,
            spec.ReceivingFacility,
            stamp,                     // MSH-7
            string.Empty,              // MSH-8 security — optional in base/ITI, and not supported under PCD
            Msh9For(spec.Standard, spec.MsgType), // MSH-9
            controlId,                 // MSH-10
            "P",                       // MSH-11 processing id
            spec.Standard.VersionWireValue, // MSH-12
        ];

        // IHE DEV TF-2 Rev 10.0 Table B.1-1 makes the acknowledgement fields R, so a message generated *for* that
        // profile has to carry them — otherwise the generator emits output that fails the profile it targets.
        // The values are the transaction's: its imported profile pins them where it states them — PIV's
        // [PCD-03] asks for application acknowledgement, AL, where the others say NE — and AL/NE, the values the
        // TF gives [PCD-01], [PCD-04] and [PCD-05], stand where no profile does.
        if (spec.Standard.Applies(IheProfileCatalogue.PcdCommon))
        {
            msh.Add(string.Empty);                          // MSH-13 sequence number
            msh.Add(string.Empty);                          // MSH-14 continuation pointer — X, so left unvalued
            msh.Add(PinnedMshValue(spec, 15) ?? "AL");      // MSH-15 accept acknowledgement type
            msh.Add(PinnedMshValue(spec, 16) ?? "NE");      // MSH-16 application acknowledgement type
        }

        // The published PCD conformance profiles require MSH-21, the message profile identifier — the field whose
        // usage the framework PDF stated inconsistently and which the profiles settle as required. The value is
        // the profile's own, from the catalogue, so a message claiming a profile names that profile rather than
        // whichever one this code was written for first.
        if (DefiningProfile(spec.Standard, spec.MsgType)?.MessageProfileIdentifier is string identifier)
        {
            while (msh.Count < 21)
            {
                msh.Add(string.Empty); // MSH-17..20 are not populated by the generator
            }

            msh.Add(identifier);
        }

        return [.. msh];
    }

    /// <summary>
    /// The value <paramref name="field"/> takes in the message at <paramref name="messageIndex"/>.
    /// </summary>
    private static string ValueFor(GeneratedField field, int messageIndex)
        => field.Mode == FieldValueMode.Cycle
            ? field.Values[messageIndex % field.Values.Count]
            : field.Values[0];

    /// <summary>
    /// Apply each field's value for its own message, and report the fields that could not be applied at all.
    /// </summary>
    /// <remarks>
    /// One message at a time, because a cycled field takes a different value in each — which is the point — while
    /// the shared <see cref="FieldSubstitutor"/> applies one list to everything it is handed. Passing a
    /// single-message list is how the two meet, and it duplicates no substitution logic to do it.
    /// <para>
    /// The two problems detected here are properties of the <em>request</em> rather than of any message, so they
    /// are reported once for the set instead of once per message. Their index is incidental and their wording
    /// says so; a path that misses a segment is genuinely per-message and is still reported that way, by the
    /// substitutor.
    /// </para>
    /// </remarks>
    private GenerationResult ApplyFields(
        IReadOnlyList<ParsedMessage> messages, IReadOnlyList<GeneratedField> fields)
    {
        if (fields.Count == 0)
        {
            return new GenerationResult(messages, []);
        }

        List<SubstitutionWarning> warnings = [];
        List<GeneratedField> usable = [];
        foreach (GeneratedField field in fields)
        {
            if (field.Values.Count == 0)
            {
                warnings.Add(new SubstitutionWarning(
                    0, field.Path, "This field lists no values, so nothing was set."));
                continue;
            }

            if (field.Mode == FieldValueMode.Uniform && field.Values.Count > 1)
            {
                warnings.Add(new SubstitutionWarning(
                    0,
                    field.Path,
                    $"This field applies uniformly but lists {field.Values.Count} values; the first is used. " +
                    "Set it to cycle to use them all."));
            }

            usable.Add(field);
        }

        List<ParsedMessage> applied = new(messages.Count);
        for (int i = 0; i < messages.Count; i++)
        {
            FieldSubstitution[] forThisMessage =
                [.. usable.Select(f => new FieldSubstitution(f.Path, ValueFor(f, i)))];

            (IReadOnlyList<ParsedMessage> one, IReadOnlyList<SubstitutionWarning> reported) =
                _substitutor.Apply([messages[i]], forThisMessage);

            applied.Add(one[0]);
            warnings.AddRange(reported);
        }

        return new GenerationResult(applied, warnings);
    }

    /// <summary>
    /// <paramref name="fields"/> with its trailing empty fields dropped.
    /// </summary>
    /// <remarks>
    /// Every segment that reaches past the fields it always values needs this, and for the same reason: the
    /// encoder joins whatever array it is handed, so a PID built out to 13 or a PV1 built out to 44 would
    /// append a run of separators to output that has not otherwise changed. Semantically identical, visibly
    /// different, and nobody asked for it.
    /// </remarks>
    private static string[] TrimTrailingEmpty(string[] fields)
    {
        int last = Array.FindLastIndex(fields, f => !string.IsNullOrEmpty(f));
        return fields[..(last + 1)];
    }

    /// <summary>
    /// A segment whose valued fields are far apart: each pair is a 1-based field position and its value.
    /// </summary>
    /// <remarks>
    /// PV1-44 is what makes this worth having — writing forty empty strings to reach it would bury the three
    /// fields that carry anything. Trailing empties are trimmed, so a segment whose highest-positioned field
    /// goes unvalued ends where its last valued field does.
    /// </remarks>
    private static string[] Sparse(string id, params (int Position, string Value)[] values)
    {
        string[] fields = new string[values.Max(v => v.Position) + 1];
        Array.Fill(fields, string.Empty);
        fields[0] = id;
        foreach ((int position, string value) in values)
        {
            fields[position] = value;
        }

        return TrimTrailingEmpty(fields);
    }

    /// <summary>
    /// <paramref name="parts"/> joined into one composite value, with trailing empty parts dropped.
    /// </summary>
    /// <remarks>
    /// Empty when every part is, so an unset composite is an unvalued field rather than a run of bare
    /// separators — which a profile marking the field <c>RE</c> would read as valued and then judge.
    /// </remarks>
    private static string Composite(char separator, params string[] parts)
    {
        int last = Array.FindLastIndex(parts, p => !string.IsNullOrEmpty(p));
        return last < 0 ? string.Empty : string.Join(separator, parts[..(last + 1)]);
    }

    /// <summary>
    /// PID-13 as an XTN, or empty when no number was given.
    /// </summary>
    /// <remarks>
    /// One shape rather than a profiled and an unprofiled one. The PCD profiles type PID-13 as <c>XTN_PCD</c>,
    /// which marks component 1 (the number as a whole) <em>not supported</em> and components 2 and 3 required,
    /// so the number goes in component 7 — the local number — with the use code and equipment type stated.
    /// That is equally legal under base HL7, where nothing is required at all, so the profiled form is simply
    /// the form: a second shape would exist only to be the one no test populated.
    /// <para>
    /// Component 7 is typed <c>NM</c>, so the number is expected to be digits. Nothing here normalises it — a
    /// value that is not a number is generated and reported, the same answer a field substitution gets.
    /// </para>
    /// </remarks>
    private static string BuildHomePhone(GenerationSpec spec, char c)
        => string.IsNullOrEmpty(spec.PatientPhone)
            ? string.Empty
            : Composite(
                c,
                string.Empty,             // XTN.1 telephone number — not supported under the PCD profiles
                PrimaryResidenceNumber,   // XTN.2 telecommunication use code
                TelephoneEquipment,       // XTN.3 telecommunication equipment type
                string.Empty,             // XTN.4 communication address (an email, not a number)
                string.Empty,             // XTN.5 country code
                string.Empty,             // XTN.6 area/city code
                spec.PatientPhone);       // XTN.7 local number

    /// <summary>
    /// A plausible, minimally-populated PID for the patient the spec names.
    /// </summary>
    /// <remarks>
    /// Its own method rather than a switch arm because it reaches furthest into the segment: the identity
    /// fields are always valued while the demographics below them are valued only when asked for, and the
    /// trailing empties are trimmed so a spec that names no demographics encodes exactly the PID it always did.
    /// <para>
    /// <paramref name="occurrence"/> is which PID of the message this is. A link carries two for one patient, so
    /// the second is numbered 2 in PID-1 and differs only in its identifier.
    /// </para>
    /// </remarks>
    private static string[] BuildPid(GenerationSpec spec, char c, int occurrence)
    {
        // PID-1 (set id) is left unvalued wherever a profile marks it not supported — the PCD profiles do, a
        // device report carrying one patient, and so does IHE PIX [ITI-10] in an update notification — and in the
        // person-only messages that notification's shape is shared with.
        // PID-5.7 (name type code) is *required* by the PCD profiles and by IHE's ITI profiles alike, and
        // optional under base HL7, so it is valued unconditionally rather than switched per target — one shape
        // conformant everywhere beats two that have to be kept in step. 'L' is the legal name, which is what
        // both publishers' own reference messages carry.
        string[] fields =
        [
            Hl7Segments.Pid,
            PcdApplies(spec) || !TriggerEventContent.CarriesDetail(spec.MsgType)
                ? string.Empty
                : (occurrence + 1).ToString(CultureInfo.InvariantCulture),
            string.Empty,                                   // PID-2 patient id — superseded by the PID-3 list
            PatientIdentifier(spec, c, occurrence),         // PID-3
            string.Empty,                                   // PID-4 alternate patient id
            $"{spec.PatientFamilyName}{c}{spec.PatientGivenName}{c}{c}{c}{c}{c}{LegalNameType}", // PID-5
            string.Empty,                                   // PID-6 mother's maiden name
            spec.PatientBirthDate?.ToString(BirthDateFormat, CultureInfo.InvariantCulture) ?? string.Empty,
            spec.PatientSex?.WireValue() ?? string.Empty,   // PID-8
            string.Empty,                                   // PID-9 patient alias
            string.Empty,                                   // PID-10 race
            Composite(                                      // PID-11 address, as an XAD
                c,
                spec.PatientStreet,
                string.Empty,                               // XAD.2 other designation
                spec.PatientCity,
                spec.PatientState,
                spec.PatientPostalCode),
            string.Empty,                                   // PID-12 county code
            BuildHomePhone(spec, c),                        // PID-13
        ];

        return TrimTrailingEmpty(fields);
    }

    /// <summary>
    /// A plausible visit for the trigger event the spec names.
    /// </summary>
    /// <remarks>
    /// The one segment whose content is a claim about the <em>trigger</em> rather than about the patient, so
    /// the values come from <see cref="TriggerEventContent"/> rather than from constants here: an admission
    /// and a registration disagree about both of them, and hard-coding either would make every ADT the same
    /// message under six names.
    /// </remarks>
    private static string[] BuildPv1(GenerationSpec spec, string stamp, char c)
        => Sparse(
            Hl7Segments.Pv1,
            (1, TriggerEventContent.CarriesDetail(spec.MsgType) ? "1" : string.Empty),
            (2, TriggerEventContent.PatientClass(spec.MsgType)),
            (3, TriggerEventContent.CarriesDetail(spec.MsgType) ? $"WARD{c}101{c}A" : string.Empty),
            (44, TriggerEventContent.CarriesAdmitTime(spec.MsgType) ? stamp : string.Empty),
            (45, TriggerEventContent.CarriesDischargeTime(spec.MsgType) ? stamp : string.Empty));

    /// <summary>
    /// The PCD profile whose transaction a message of <paramref name="spec"/>'s type is: the applied profile
    /// defining it, or else the first catalogued PCD profile that does — or null where none does.
    /// </summary>
    /// <remarks>
    /// The fallback keeps a target applying only the PCD common layer on the content it has always received:
    /// with no profile applied to say which transaction an <c>ORU^R01</c> is, it is DEC's, which the catalogue
    /// lists first; and an <c>ORU^R40</c> is still ACM's alert.
    /// </remarks>
    private static string? TransactionProfileId(GenerationSpec spec)
        => DefiningProfile(spec.Standard, spec.MsgType)?.Id
            ?? IheProfileCatalogue.Known
                .Where(p => p.Domain == IheDomain.IhePcd)
                .FirstOrDefault(p => QualifiedTypeOf(p, spec.MsgType) is not null)?.Id;

    /// <summary>
    /// The PCD transaction a message of <paramref name="spec"/>'s type reports.
    /// </summary>
    private static PcdTransaction TransactionOf(GenerationSpec spec)
        => PcdTransactionContent.For(TransactionProfileId(spec));

    /// <summary>
    /// <paramref name="value"/>, written with the catalogue's component separator, in the message's own.
    /// </summary>
    private static string InMessage(string value, char c)
        => value.Replace(CatalogueComponent, c);

    /// <summary>
    /// OBR-4, the Universal Service Identifier: what the order the observations report under is for.
    /// </summary>
    /// <remarks>
    /// Under PCD the service is the transaction's own (<see cref="PcdTransactionContent"/>) rather than a lab order
    /// borrowed from another domain. Outside PCD the generic order stays — nothing there claims to be MDC, which is
    /// what keeps those rules silent.
    /// </remarks>
    private static string UniversalServiceId(GenerationSpec spec, char c)
        => PcdApplies(spec) ? InMessage(TransactionOf(spec).ServiceId, c) : $"CBC{c}Complete Blood Count";

    /// <summary>
    /// OBX-2 as the target's own version writes <paramref name="valueType"/>.
    /// </summary>
    /// <remarks>
    /// The coded-with-exceptions type is the one that differs: v2.6's Table 0125 lists <c>CWE</c> and not
    /// <c>CE</c>, while v2.5.1's lists <c>CE</c> and not <c>CWE</c>, so a coded observation generated over v2.5.1 is
    /// written <c>CE</c>. The table itself decides, rather than a version check, so a version added later answers
    /// for itself.
    /// </remarks>
    private static string ValueTypeIn(Hl7Version version, string valueType)
    {
        Hl7CodeTable? valueTypes = Hl7Definitions.Default.CodeTable(version, ValueTypeTable);
        return valueTypes is not null
            && !valueTypes.Permits(valueType)
            && string.Equals(valueType, CodedWithExceptions, StringComparison.Ordinal)
            && valueTypes.Permits(CodedElement)
                ? CodedElement
                : valueType;
    }

    /// <summary>
    /// A PCD observation: the transaction's default, numbered by <paramref name="occurrence"/> and, where the
    /// transaction places observations in the device tree, given its own point in it.
    /// </summary>
    /// <remarks>
    /// The "flattened" containment path IHE PCD App B.8.1 sanctions — <c>&lt;MDS&gt;.0.0.&lt;metric&gt;</c> — is the
    /// right shape for a synthesized metric: one medical device system, no virtual device or channel level, and
    /// each observation its own metric, so a run of them stays distinct within the order as App B.8.3 requires.
    /// OBX-11 is F, a final result, which every PCD profile's own value set admits. Fields 7–10 are padded empty so
    /// the result status lands in position 11.
    /// </remarks>
    private static string[] BuildPcdObservation(GenerationSpec spec, char c, int occurrence)
    {
        PcdObservation observation = TransactionOf(spec).Observation;
        return
        [
            Hl7Segments.Obx, SetId(occurrence), ValueTypeIn(spec.Standard.Version, observation.ValueType),
            InMessage(observation.Identifier, c),
            observation.CarriesContainment ? $"1.0.0.{SetId(occurrence)}" : string.Empty,
            InMessage(observation.Value, c), InMessage(observation.Units, c),
            string.Empty, string.Empty, string.Empty, string.Empty, FinalResultStatus,
        ];
    }

    /// <summary>
    /// QPD, naming the query its IHE transaction defines and carrying that transaction's parameters.
    /// </summary>
    /// <remarks>
    /// QPD-1 is the Message Query Name, not the message type: HL7 Table 0471 states no values, and the name comes
    /// from the ITI transaction that profiles the query (<see cref="TriggerEventContent.QueryName"/>). A PDQ
    /// search is written in the form ITI-21's own example uses, a family name over <c>@PID.5.1.1</c>; a PIX query
    /// asks about the identifier PID-3 carries, whose assigning authority is the QPD-3.4 ITI-9 requires. QPD-2,
    /// the query tag, is ours to choose.
    /// </remarks>
    private static string[] BuildQpd(GenerationSpec spec, char c)
        =>
        [
            Hl7Segments.Qpd,
            TriggerEventContent.QueryName(spec.MsgType),
            "Q1",
            TriggerEventContent.QueryParametersFor(spec.MsgType) switch
            {
                QueryParameters.Demographics => $"@PID.5.1.1{c}{spec.PatientFamilyName}",
                QueryParameters.PersonIdentifier => PatientIdentifier(spec, c),
                _ => throw new NotSupportedException($"No QPD-3 form for '{spec.MsgType}'."),
            },
        ];

    /// <summary>
    /// The patient's identifier as a CX: the id, and the assigning authority that qualifies it.
    /// </summary>
    /// <remarks>
    /// One place for both readers — PID-3 and a PIX query's QPD-3 — so a generated query asks about exactly the
    /// patient the rest of the set describes. A later <paramref name="occurrence"/> is the same patient under the
    /// second identifier a link joins.
    /// </remarks>
    private static string PatientIdentifier(GenerationSpec spec, char c, int occurrence = 0)
        => $"{spec.PatientId}{(occurrence == 0 ? string.Empty : LinkedIdentifierSuffix)}{c}{c}{c}MRN";

    /// <summary>
    /// Refuses a <see cref="GenerationSpec.LocalSegments"/> entry that is not a segment local to the target.
    /// </summary>
    /// <remarks>
    /// Refused rather than generated and reported, which is the opposite of what a field value gets, because none
    /// of these is a departure from the target a caller might want to exercise: a standard id would be placed
    /// where the structure map cannot say it belongs, a duplicate is a second way of asking for what
    /// <see cref="GenerationSpec.Instances"/> already asks for, and a Z id the target's profile defines would be
    /// emitted bare where that profile expects its own content.
    /// </remarks>
    /// <exception cref="GenerationRefusedException">
    /// An entry is malformed, repeated, or defined by an applied profile.
    /// </exception>
    private static void RefuseUnusableLocalSegments(GenerationSpec spec)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string id in spec.LocalSegments)
        {
            if (!LocalSegmentId().IsMatch(id))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.LocalSegmentIdMalformed,
                    $"'{id}' is not a locally defined segment id: one is three characters, beginning with " +
                    $"'{Hl7Segments.LocalPrefix}' and followed by two upper-case letters or digits.");
            }

            if (!seen.Add(id))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.LocalSegmentListedTwice,
                    $"'{id}' is listed twice. List it once, and ask for more than one instance of it through " +
                    "Instances.");
            }

            string? definedBy = spec.Standard.Profiles
                .SelectMany(p => IheProfileCatalogue.WithRequired(p.ProfileId))
                .Distinct(StringComparer.Ordinal)
                .FirstOrDefault(profileId => IheMessageProfiles.FindAll(profileId, Msh9For(spec.Standard, spec.MsgType))
                    .Any(profile => profile.StructureSegments.Contains(id)));
            if (definedBy is not null)
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.LocalSegmentDefinedByProfile,
                    $"'{id}' is defined by the '{definedBy}' profile for {spec.MsgType}, so it is not a local " +
                    "segment under the selected conformance target.");
            }
        }
    }

    /// <summary>
    /// A locally defined segment id: three characters (HL7 v2.6 §2.5.2), the first of them the reserved
    /// <see cref="Hl7Segments.LocalPrefix"/>.
    /// </summary>
    [GeneratedRegex("^Z[A-Z0-9]{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex LocalSegmentId();

    /// <summary>
    /// Every published structure the target's profiles give <paramref name="msgType"/>, in catalogue order.
    /// </summary>
    /// <remarks>
    /// More than one is reachable: PCIM publishes [DEV-51] and [DEV-52] as the same <c>ORU^R01^ORU_R01</c>, and a
    /// message selects between them by the profile identifier it carries in MSH-21. Rather than mirror that
    /// resolution here, every caller below requires all of them to agree — whichever the validator then picks,
    /// the message is right for it.
    /// </remarks>
    private static IReadOnlyList<IheMessageProfile> StructuresFor(Hl7Standard standard, string msgType)
    {
        string qualified = Msh9For(standard, msgType);
        return
        [
            .. standard.Profiles
                .SelectMany(p => IheProfileCatalogue.WithRequired(p.ProfileId))
                .Distinct(StringComparer.Ordinal)
                .SelectMany(profileId => IheMessageProfiles.FindAll(profileId, qualified)),
        ];
    }

    /// <summary>
    /// The segments the generator emits of its own accord for <paramref name="msgType"/>: <c>MSH</c> and whatever
    /// the structure map requires.
    /// </summary>
    private static IReadOnlyList<string> AlreadyCarried(string msgType)
        => [Hl7Segments.Msh, .. Hl7MessageStructures.RequiredSegments(msgType) ?? []];

    /// <summary>
    /// The fields <paramref name="profile"/> requires at <paramref name="placement"/>.
    /// </summary>
    /// <remarks>
    /// Read by definition id rather than by segment name, which is the whole point of a placement: a name the
    /// profile maps to several definitions requires different things at each, and this asks about the one
    /// position on offer.
    /// </remarks>
    private static IEnumerable<IheFieldUsage> RequiredFieldsAt(
        IheMessageProfile profile, IheOptionalPlacement placement)
        => (profile.DefinitionFieldUsage.GetValueOrDefault(placement.SegmentRef) ?? [])
            .Where(f => string.Equals(f.Usage, RequiredFieldUsage, StringComparison.Ordinal));

    /// <summary>
    /// A plausible instance of an optional segment: its own template where one exists, and otherwise the bare id,
    /// carrying a set id where the position requires one.
    /// </summary>
    /// <remarks>
    /// The derived form is what makes the offer a rule rather than a list. HL7 v2.6 §2.A.72 defines <c>SI</c> as
    /// the sequence number of the segment within the message, so the occurrence's own number is the right value
    /// whatever segment it is — which covers most of what the profiles leave optional. Everything else in the
    /// segment is the caller's to state through <see cref="GenerationSpec.Fields"/>, as a local segment's content
    /// already is.
    /// </remarks>
    private static string[] BuildOptionalSegment(
        string id,
        GenerationSpec spec,
        string stamp,
        IheMessageProfile profile,
        IheOptionalPlacement placement,
        int occurrence)
    {
        if (TryBuildSegment(id, spec, stamp, occurrence) is string[] templated)
        {
            return templated;
        }

        return RequiredFieldsAt(profile, placement).Any(IsSetId) ? [id, SetId(occurrence)] : [id];
    }

    /// <summary>
    /// The set id of the occurrence numbered <paramref name="occurrence"/> from zero.
    /// </summary>
    /// <remarks>
    /// HL7 v2.6 §2.A.72: <c>SI</c> is the sequence number of the segment within the message, so the n-th instance
    /// of a segment carries n. One helper so every template that carries a set id numbers instances the same way.
    /// </remarks>
    private static string SetId(int occurrence)
        => (occurrence + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether a field is a segment's set id — position 1, typed <c>SI</c> (HL7 v2.6 §2.A.72).
    /// </summary>
    private static bool IsSetId(IheFieldUsage field)
        => field.Position == 1 && string.Equals(field.Datatype, SetIdDatatype, StringComparison.Ordinal);

    /// <summary>
    /// Whether the instance this build would emit at <paramref name="placement"/> says what the profile requires
    /// there, and nothing it forbids.
    /// </summary>
    /// <remarks>
    /// Asked of the segment it would emit rather than of a list of segments it knows about, because those are
    /// different questions and the gap between them ships broken messages. Both halves earned their place from a
    /// red test: IHE PAM requires OBX-11, which the <c>OBX</c> template does not value, and IHE PCD ACM marks
    /// PV1-1 unsupported, which the <c>PV1</c> template does value — so each profile declines the very template
    /// the other is happy with. A template written for a segment's required role is not automatically right for
    /// an optional one somewhere else.
    /// <para>
    /// A necessary condition rather than a sufficient one: a required <em>component</em>, a value set bound to a
    /// field this does fill, and a constraint stated on the definition are all beyond it. What covers those is
    /// <c>GenerationOptionalSegmentTests</c> validating every offer this makes, which is where a remaining gap
    /// shows up as a red test rather than as a bad message.
    /// </para>
    /// </remarks>
    private static bool CanFill(
        IheMessageProfile profile, IheOptionalPlacement placement, string id, GenerationSpec probe)
    {
        string[] built = BuildOptionalSegment(id, probe, ProbeStamp, profile, placement, occurrence: 0);
        bool Valued(IheFieldUsage f)
            => f.Position < built.Length && built[f.Position].Length > 0;

        return RequiredFieldsAt(profile, placement).All(Valued)
            && (profile.DefinitionFieldUsage.GetValueOrDefault(placement.SegmentRef) ?? [])
                .Where(f => string.Equals(f.Usage, NotSupportedFieldUsage, StringComparison.Ordinal))
                .All(f => !Valued(f));
    }

    /// <summary>
    /// Whether a message carrying <paramref name="required"/> and <paramref name="optional"/> both orders against
    /// <paramref name="profile"/>'s structure and then resolves back against it.
    /// </summary>
    /// <remarks>
    /// The second half is not redundant, and it is what a derivation cannot replace: a position can be perfectly
    /// well placed and still unreachable on its own, because the matcher enters an optional group only on the
    /// segment that opens it. IHE PAM's <c>IN2</c> sits inside <c>INSURANCE</c>, which opens on <c>IN1</c>, so a
    /// message carrying <c>IN2</c> and no <c>IN1</c> is not one the profile admits however it is ordered — where
    /// [PCD-01]'s <c>TQ1</c> is reachable, because the <c>OBR</c> opening its group is required anyway.
    /// <para>
    /// Asking the matcher rather than reasoning about leading segments is deliberate. The reasoning is
    /// <c>IheMessageProfile.LeadingNames</c>, it already exists, and a second copy of it here could disagree with
    /// the one the validator actually uses — which is the disagreement this whole feature exists to avoid.
    /// </para>
    /// </remarks>
    private static bool Resolves(
        IheMessageProfile profile, IReadOnlyList<string> required, IReadOnlyCollection<string> optional)
        => profile.TryOrderSegments(required, optional, out IReadOnlyList<string> ordered)
            && profile.TryPlaceSegments([Hl7Segments.Msh, .. ordered], out _, out _);

    /// <summary>
    /// Refuses a <see cref="GenerationSpec.OptionalSegments"/> entry that is not a position this build can fill.
    /// </summary>
    /// <remarks>
    /// Refused rather than emitted and reported, which is the answer a local segment's own unusable entries get
    /// and for the same reason: none of these is a departure from the target a caller might want to exercise.
    /// Each reason is named, because "not on offer" has five causes a caller would act on differently.
    /// </remarks>
    /// <exception cref="GenerationRefusedException">
    /// An entry is repeated, unplaceable, or one this build cannot fill.
    /// </exception>
    private static void RefuseUnusableOptionalSegments(
        GenerationSpec spec, IReadOnlyList<IheMessageProfile> structures)
    {
        if (spec.OptionalSegments.Count == 0)
        {
            return;
        }

        if (structures.Count == 0)
        {
            throw new GenerationRefusedException(
                GenerationRefusalKinds.NoStructureForOptionalSegment,
                $"The selected conformance target publishes no structure for {spec.MsgType}, so there is no "
                + "position a standard optional segment could be placed at. A locally defined segment needs no "
                + "position and is added through LocalSegments.");
        }

        IReadOnlyList<string> carried = AlreadyCarried(spec.MsgType);
        IReadOnlyCollection<string> offered = OptionalSegmentsFor(spec.Standard, spec.MsgType);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string id in spec.OptionalSegments)
        {
            if (!seen.Add(id))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.OptionalSegmentListedTwice,
                    $"'{id}' is listed twice. List it once, and ask for more than one instance of it through "
                    + "Instances.");
            }

            if (offered.Contains(id, StringComparer.Ordinal))
            {
                continue;
            }

            if (carried.Contains(id, StringComparer.Ordinal))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.OptionalSegmentAlreadyCarried,
                    $"A generated {spec.MsgType} already carries '{id}', so it is not a position to add.");
            }

            IheMessageProfile profile = structures[0];
            if (profile.NotSupportedSegments.Contains(id))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.OptionalSegmentNotSupported,
                    $"'{id}' is not supported by the {profile.MessageType} profile, which marks every position "
                    + "it places it at as unusable.");
            }

            if (!profile.StructureSegments.Contains(id))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.OptionalSegmentNotPlaced,
                    $"The {profile.MessageType} profile does not place '{id}' anywhere in the message. A segment "
                    + $"it does place is one of: {string.Join(", ", offered)}.");
            }

            if (!profile.OptionalPlacements.ContainsKey(id))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.OptionalSegmentPlacedSeveralWays,
                    $"The {profile.MessageType} profile places '{id}' at several positions, so naming it does "
                    + "not say which one is meant.");
            }

            throw new GenerationRefusedException(
                GenerationRefusalKinds.OptionalSegmentNotFillable,
                $"This build cannot fill every field the {profile.MessageType} profile requires of '{id}', so "
                + "generating it would emit a segment that profile rejects.");
        }
    }

    /// <summary>
    /// The tighter of two bounds, where null — no bound — gives way to any number.
    /// </summary>
    private static int? Tighter(int? a, int? b)
        => a is null ? b : b is null ? a : Math.Min(a.Value, b.Value);

    /// <summary>
    /// How many instances of <paramref name="id"/> a message carrying <paramref name="required"/> and
    /// <paramref name="optional"/> admits where it carries it — null where nothing bounds it.
    /// </summary>
    /// <remarks>
    /// Every structure publishing the type has to admit the count, for the reason every one of them has to agree on
    /// the optional offer: a message names one of them in MSH-21 and the validator reads that one. Where none
    /// publishes one, the base standard's repeating groups decide (<see cref="BaseStructureRepeats"/>). A structure
    /// that cannot order the message at all admits nothing more than one — the message is refused on that ground
    /// anyway, and this is not the place to say so.
    /// </remarks>
    private static int? CapacityOf(
        string msgType,
        IReadOnlyList<string> required,
        IReadOnlyCollection<string> optional,
        IReadOnlyList<IheMessageProfile> structures,
        string id)
    {
        if (structures.Count == 0)
        {
            return BaseStructureRepeats.MaxInstances(msgType, id);
        }

        // Unbounded until a structure says otherwise, which is what null means to Tighter.
        int? tightest = null;
        foreach (IheMessageProfile structure in structures)
        {
            if (!structure.TryReadInstanceCapacities(required, optional, out IReadOnlyDictionary<string, int?> read)
                || !read.TryGetValue(id, out int? bound))
            {
                return 1;
            }

            tightest = Tighter(tightest, bound);
        }

        return tightest;
    }

    /// <summary>
    /// The instance count each segment of <see cref="GenerationSpec.Instances"/> asks for, refusing any entry that
    /// is not a count this message can carry.
    /// </summary>
    /// <remarks>
    /// Refused rather than generated and reported, for the reason an unusable optional segment is: none of these is
    /// a departure from the target a caller might want to exercise. Each reason is named, because a caller acts on
    /// "tick it first" differently from "the profile allows three".
    /// </remarks>
    /// <exception cref="GenerationRefusedException">
    /// An entry is repeated, below one, names a segment the message does not carry once, or asks for more than
    /// its position admits.
    /// </exception>
    private static Dictionary<string, int> ResolveInstances(
        GenerationSpec spec, IReadOnlyList<string> required, IReadOnlyList<IheMessageProfile> structures)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (SegmentInstances entry in spec.Instances)
        {
            if (counts.ContainsKey(entry.Segment))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.InstancesListedTwice,
                    $"'{entry.Segment}' is given two instance counts, so neither can be the one meant.");
            }

            if (entry.Count < 1)
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.InstanceCountInvalid,
                    $"'{entry.Segment}' is given {entry.Count} instances; a segment the message carries has at least one.");
            }

            int carried = required.Count(id => string.Equals(id, entry.Segment, StringComparison.Ordinal));
            if (carried > 1)
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.InstancesOfUncarriedSegment,
                    $"A generated {spec.MsgType} already carries {carried} '{entry.Segment}' segments, as its "
                    + $"structure names them; reach the second as {entry.Segment}[2] rather than asking for more.");
            }

            bool local = spec.LocalSegments.Contains(entry.Segment, StringComparer.Ordinal);
            bool msh = string.Equals(entry.Segment, Hl7Segments.Msh, StringComparison.Ordinal);
            if (carried == 0 && !local && !msh && !spec.OptionalSegments.Contains(entry.Segment, StringComparer.Ordinal))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.InstancesOfUncarriedSegment,
                    $"A generated {spec.MsgType} does not carry '{entry.Segment}', so there is none to repeat. A "
                    + "standard optional segment is added through OptionalSegments and a local one through "
                    + "LocalSegments; a count then applies to it.");
            }

            // A local segment is the site's own, and HL7 bounds its repetition no more than it places it. MSH opens
            // the message and HL7 v2.6 §2.5.1 allows exactly one.
            int? capacity = local ? null
                : msh ? 1
                : CapacityOf(spec.MsgType, required, spec.OptionalSegments, structures, entry.Segment);
            if (entry.Count > (capacity ?? int.MaxValue))
            {
                throw new GenerationRefusedException(
                    GenerationRefusalKinds.InstancesNotAdmitted,
                    $"A {spec.MsgType} admits at most {capacity} '{entry.Segment}' where it carries it under the "
                    + $"selected conformance target, so {entry.Count} cannot be generated.");
            }

            counts[entry.Segment] = entry.Count;
        }

        return counts;
    }

    /// <summary>
    /// A plausible, minimally-populated instance of one required segment.
    /// </summary>
    /// <param name="id">The segment id.</param>
    /// <param name="spec">What to generate.</param>
    /// <param name="stamp">The message's timestamp.</param>
    /// <param name="occurrence">
    /// Which occurrence of <paramref name="id"/> this is, from zero — a structure may name a segment twice, as a
    /// link names two patients.
    /// </param>
    private static string[] BuildSegment(string id, GenerationSpec spec, string stamp, int occurrence)
        => TryBuildSegment(id, spec, stamp, occurrence)
            ?? throw new NotSupportedException(
                $"No generator template for segment '{id}'. Add one when extending Hl7MessageStructures.");

    /// <summary>
    /// The same instance, or null where this build has no template for <paramref name="id"/>.
    /// </summary>
    /// <remarks>
    /// The switch is the only statement of which segments have a template, so nothing can fall out of step with
    /// it. <see cref="BuildSegment"/> turns the absence into the exception a required segment needs, and
    /// <see cref="BuildOptionalSegment"/> turns it into the derived form an optional one can use instead —
    /// neither restates the list.
    /// </remarks>
    private static string[]? TryBuildSegment(string id, GenerationSpec spec, string stamp, int occurrence)
    {
        char c = EncodingChars.Default.Component;
        return id switch
        {
            // EVN-1 is left unvalued: HL7 v2.5 deprecated it in favour of MSH-9, which already names the trigger,
            // and IHE PAM marks it not supported; nothing requires it, so one shape is conformant everywhere.
            // EVN-6, when the event occurred, is valued with the same instant as EVN-2: PAM [ITI-31] requires it of
            // an admission and a registration, and elsewhere it is optional.
            Hl7Segments.Evn => [Hl7Segments.Evn, string.Empty, stamp, string.Empty, string.Empty, string.Empty, stamp],
            Hl7Segments.Pid => BuildPid(spec, c, occurrence),
            Hl7Segments.Pv1 => BuildPv1(spec, stamp, c),
            Hl7Segments.Mrg => [Hl7Segments.Mrg, $"{spec.PatientId}PRIOR{c}{c}{c}MRN"],
            Hl7Segments.Orc => [Hl7Segments.Orc, TriggerEventContent.OrderControl(spec.MsgType), $"{spec.PatientId}ORD"],

            // PIV's [PCD-03] give, with the fields its profile requires — the give sub-id counter, the give code,
            // the amount and its units — valued as the publisher's reference order values them: 500 mL of heparin,
            // the units the MDC term for millilitres with its UCUM spelling beside it. RXG-4 is a local drug code
            // in that message, and nothing here can check a drug code, so it is copied rather than chosen.
            Hl7Segments.Rxg =>
            [
                Hl7Segments.Rxg, SetId(occurrence), string.Empty, string.Empty, $"3333{c}Heparin", "500",
                string.Empty, $"263762{c}MDC_DIM_MILLI_L{c}MDC{c}mL{c}mL{c}UCUM",
            ],

            // RXR-1, the route, is the one field PIV requires of the segment: HL7 Table 0162's IV, the route the
            // reference order names. That message writes it "^IV^HL70162", the code in the text component; here it
            // is in the identifier component, where a CWE carries its code.
            Hl7Segments.Rxr => [Hl7Segments.Rxr, $"IV{c}Intravenous{c}HL70162"],
            // OBR-3 (filler order number) is required under the PCD profiles, which pair it with OBR-2 to identify
            // the reporting device — the profile publisher's reference message carries the same value in both.
            Hl7Segments.Obr =>
            [
                Hl7Segments.Obr, SetId(occurrence), $"{spec.PatientId}ORD",
                PcdApplies(spec) ? $"{spec.PatientId}ORD" : string.Empty,
                UniversalServiceId(spec, c),
            ],
            // Under the PCD profiles the observation is the transaction's, nomenclature-coded, so a generated message
            // exercises the MDC rules rather than routing around them. Outside PCD there is no such expectation,
            // so the plain local code stays — nothing there claims to be MDC, which is what keeps those rules
            // silent.
            Hl7Segments.Obx => PcdApplies(spec)
                ? BuildPcdObservation(spec, c, occurrence)
                : [Hl7Segments.Obx, SetId(occurrence), "NM", $"HR{c}Heart Rate", string.Empty, "72"],
            Hl7Segments.Txa => [Hl7Segments.Txa, SetId(occurrence), "CN", "TX"],
            Hl7Segments.Qpd => BuildQpd(spec, c),
            Hl7Segments.Rcp => [Hl7Segments.Rcp, "I"],
            _ => null,
        };
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The standard optional segments a <paramref name="msgType"/> generated for <paramref name="standard"/> can
    /// be asked to carry, in alphabetical order.
    /// </summary>
    /// <remarks>
    /// Served rather than mirrored by a caller, for the reason
    /// <see cref="Hl7MessageStructures.GeneratableTypesFor"/> is: a menu written somewhere else can offer what
    /// the generator then refuses. Empty where the target's profiles publish no structure for the type — the
    /// base standard import carries which structure a type is sent as, not the order of segments within it, so
    /// nothing there could say where a segment belongs.
    /// <para>
    /// A position is offered only when it is unambiguous and fillable. The structure must place the name exactly
    /// once, somewhere it does not require it; the message must not already carry it; and every field the profile
    /// requires at that position must be one this build values. That last is what keeps the offer honest as the
    /// embedded profiles change: nothing here is a list of segments someone chose.
    /// </para>
    /// <para>
    /// Where several profiles publish the same type, only what all of them place identically is offered, so the
    /// answer does not depend on which of them a message's MSH-21 selects.
    /// </para>
    /// </remarks>
    /// <param name="standard">The conformance target the message is generated for.</param>
    /// <param name="msgType">The message type, qualified or not.</param>
    public static IReadOnlyCollection<string> OptionalSegmentsFor(Hl7Standard standard, string msgType)
    {
        ArgumentNullException.ThrowIfNull(standard);
        ArgumentNullException.ThrowIfNull(msgType);

        IReadOnlyList<IheMessageProfile> structures = StructuresFor(standard, msgType);
        if (structures.Count == 0)
        {
            return [];
        }

        GenerationSpec probe = new() { MsgType = msgType, Standard = standard };
        IReadOnlyList<string> carried = AlreadyCarried(msgType);
        IReadOnlyList<string> required = Hl7MessageStructures.RequiredSegments(msgType) ?? [];

        return
        [
            .. structures[0].OptionalPlacements.Keys
                .Where(id => !carried.Contains(id, StringComparer.Ordinal))
                .Where(id => structures.All(p =>
                    p.OptionalPlacements.TryGetValue(id, out IheOptionalPlacement? placement)
                    && CanFill(p, placement, id, probe)
                    && Resolves(p, required, [id])))
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The segments a <paramref name="msgType"/> generated for <paramref name="standard"/> can carry more than one
    /// instance of, each with the most its position admits, in alphabetical order.
    /// </summary>
    /// <remarks>
    /// Served rather than mirrored, for the reason <see cref="OptionalSegmentsFor"/> is — the answer turns on the
    /// published structure, and a caller writing its own would be a second copy of the rule. Two kinds of segment
    /// are candidates: a required one the structure map names once, and one <see cref="OptionalSegmentsFor"/>
    /// offers; each is listed where its position admits more than one.
    /// <para>
    /// <strong>The bound is read at the position the segment lands on</strong>, from the node's own bound times its
    /// group's where the segment alone makes a whole instance of that group
    /// (<see cref="IheMessageProfile.TryReadInstanceCapacities"/>). Where no profile publishes the structure, the
    /// base standard's repeating groups decide (<see cref="BaseStructureRepeats"/>). A local segment is not listed:
    /// it is the caller's own id, and nothing bounds its repetition.
    /// </para>
    /// </remarks>
    /// <param name="standard">The conformance target the message is generated for.</param>
    /// <param name="msgType">The message type, qualified or not.</param>
    public static IReadOnlyList<RepeatableSegment> RepeatableSegmentsFor(Hl7Standard standard, string msgType)
    {
        ArgumentNullException.ThrowIfNull(standard);
        ArgumentNullException.ThrowIfNull(msgType);

        IReadOnlyList<string> required = Hl7MessageStructures.RequiredSegments(msgType) ?? [];
        IReadOnlyList<IheMessageProfile> structures = StructuresFor(standard, msgType);

        IEnumerable<(string Id, IReadOnlyCollection<string> Optional)> candidates =
        [
            .. required
                .Where(id => required.Count(r => string.Equals(r, id, StringComparison.Ordinal)) == 1)
                .Select(id => (id, (IReadOnlyCollection<string>)[])),
            .. OptionalSegmentsFor(standard, msgType).Select(id => (id, (IReadOnlyCollection<string>)[id])),
        ];

        return
        [
            .. candidates
                .Select(c => new RepeatableSegment(c.Id, CapacityOf(msgType, required, c.Optional, structures, c.Id)))
                .Where(r => r.MaxInstances is null or > 1)
                .OrderBy(r => r.Segment, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Synthesizes <see cref="GenerationSpec.Count"/> messages of the requested type.
    /// </summary>
    /// <remarks>
    /// <see cref="GenerationSpec.Fields"/> are applied last, to the parsed result, so they can reach any
    /// field the structure produced rather than only the ones a template exposes. That ordering is also what
    /// makes non-conformance possible: the set is conformant by construction and the caller's edits come after,
    /// reported through <see cref="GenerationResult.Warnings"/> and by the validator rather than refused.
    /// </remarks>
    /// <exception cref="GenerationRefusedException">
    /// The message type has no known structure, or the conformance target does not admit it.
    /// </exception>
    public GenerationResult Generate(GenerationSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        IReadOnlyList<string> required = Hl7MessageStructures.RequiredSegments(spec.MsgType)
            ?? throw new GenerationRefusedException(
                GenerationRefusalKinds.UnknownMessageType,
                $"'{spec.MsgType}' has no known structure, so it cannot be generated. Known types: " +
                $"{string.Join(", ", Hl7MessageStructures.GeneratableTypes)}.");

        // Checked here rather than left to the caller's menu, so the §8.2 guarantee holds for every route in.
        // A profile pins MSH-9 to its own transactions, so generating an ADT "for DEC" emits a message this
        // library's own validator rejects — refusing is the same answer an unknown type already gets.
        IReadOnlyCollection<string> admitted = Hl7MessageStructures.GeneratableTypesFor(spec.Standard);
        if (!admitted.Contains(spec.MsgType, StringComparer.OrdinalIgnoreCase))
        {
            throw new GenerationRefusedException(
                GenerationRefusalKinds.MessageTypeNotAdmitted,
                $"'{spec.MsgType}' cannot be generated for the selected conformance target. " +
                (admitted.Count == 0
                    ? "It admits no message type this build can synthesize."
                    : $"It admits: {string.Join(", ", admitted)}."));
        }

        RefuseUnusableLocalSegments(spec);

        // The published structure decides where an optional segment goes, and it is the only thing that can:
        // the required-segment map is a flat list, and a name can occupy several positions in a message.
        IReadOnlyList<IheMessageProfile> structures = StructuresFor(spec.Standard, spec.MsgType);
        RefuseUnusableOptionalSegments(spec, structures);
        Dictionary<string, int> counts = ResolveInstances(spec, required, structures);

        // A count on a required segment is a run of it where the one stood — which is already how a structure
        // naming a segment twice is written, so the ordering walk places it without being told anything new.
        IReadOnlyList<string> ordered =
        [
            .. required.SelectMany(id => Enumerable.Repeat(id, counts.GetValueOrDefault(id, 1))),
        ];
        if (structures.Count > 0 && (spec.OptionalSegments.Count > 0 || ordered.Count != required.Count))
        {
            // Each segment is offered only where it resolves on its own, which does not settle whether several
            // of them resolve together — so the whole message is put back through the matcher here. Every
            // publisher of this type has to agree, for the reason they have to agree on the offer: a message
            // names one of them in MSH-21 and the validator reads that one.
            IReadOnlyList<string> expanded = ordered;
            Dictionary<string, int> optional = spec.OptionalSegments.ToDictionary(
                id => id, id => counts.GetValueOrDefault(id, 1), StringComparer.Ordinal);
            if (!structures[0].TryOrderSegments(expanded, optional, out ordered)
                || structures.Any(p => !p.TryOrderSegments(expanded, optional, out IReadOnlyList<string> other)
                    || !other.SequenceEqual(ordered, StringComparer.Ordinal))
                || structures.Any(p => !p.TryPlaceSegments([Hl7Segments.Msh, .. ordered], out _, out _)))
            {
                throw spec.OptionalSegments.Count > 0
                    ? new GenerationRefusedException(
                        GenerationRefusalKinds.OptionalSegmentCombinationNotAdmitted,
                        $"A {spec.MsgType} carrying {string.Join(", ", spec.OptionalSegments)} is not a shape the "
                        + "profiles publishing it admit, so it cannot be generated. Each of those segments can be "
                        + "generated on its own.")
                    : new GenerationRefusedException(
                        GenerationRefusalKinds.InstancesNotAdmitted,
                        $"A {spec.MsgType} carrying these instance counts is not a shape the profiles publishing "
                        + "it admit, so it cannot be generated.");
            }
        }

        DateTimeOffset start = spec.StartAt ?? DateTimeOffset.UtcNow;
        string runId = Guid.NewGuid().ToString("N")[..10]; // + 4 digits stays inside MSH-10's 20-char maximum
        System.Text.StringBuilder file = new();

        for (int i = 0; i < spec.Count; i++)
        {
            DateTimeOffset ts = start.AddMilliseconds((double)i * spec.IntervalMs);
            string stamp = ts.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

            List<(string Id, string[] Fields)> segments = [(Hl7Segments.Msh, BuildMsh(spec, stamp, $"{runId}{i:D4}"))];
            HashSet<string> optional = new(spec.OptionalSegments, StringComparer.Ordinal);
            foreach (string id in ordered)
            {
                int occurrence = segments.Count(s => s.Id == id);
                segments.Add((
                    id,
                    optional.Contains(id)
                        ? BuildOptionalSegment(
                            id, spec, stamp, structures[0], structures[0].OptionalPlacements[id], occurrence)
                        : BuildSegment(id, spec, stamp, occurrence)));
            }

            // Bare ids: a local segment's content is the caller's to state, through Fields, applied below. A count
            // repeats one where it stands, so the listed order still decides where each run goes.
            segments.AddRange(spec.LocalSegments
                .SelectMany(id => Enumerable.Repeat(id, counts.GetValueOrDefault(id, 1)))
                .Select(id => (id, new[] { id })));

            Dictionary<string, List<string[]>> byId = [];
            foreach ((string id, string[] fields) in segments)
            {
                byId.TryAdd(id, []);
                byId[id].Add(fields);
            }

            // A draft purely to hand the segments to the encoder; the parsed result below is the real message.
            ParsedMessage draft = new(i, string.Empty, byId, spec.MsgType, ts, null, null, 0)
            {
                OrderedSegments = segments,
                Encoding = EncodingChars.Default,
            };
            file.Append(_encoder.Encode(draft));
        }

        return ApplyFields(_parser.ParseFile(file.ToString()), spec.Fields);
    }

    #endregion
}
