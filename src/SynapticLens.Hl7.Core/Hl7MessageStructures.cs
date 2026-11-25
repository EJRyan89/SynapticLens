using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Which segments a known message type must carry. Shared deliberately: the validator checks for these and the
/// generator emits them, so keeping one map means generated messages satisfy the validator by construction —
/// two copies would drift.
/// </summary>
/// <remarks>
/// This is <em>data</em>, not consts: unlike segment ids and message types (which the standard fixes), message
/// structure is version- and profile-specific, so this is expected to become a lookup on the active
/// <c>Hl7Standard</c> rather than one global table.
/// </remarks>
public static class Hl7MessageStructures
{
    #region Non-Public Data Members

    /// <summary>
    /// The component separator catalogue text is written with, as distinct from whatever MSH-2 declares.
    /// </summary>
    private const char CatalogueComponent = '^';

    // Minimal required-segment expectations per message type (event-level), enough to catch common gaps.
    private static readonly Dictionary<string, string[]> RequiredByType = new(StringComparer.OrdinalIgnoreCase)
    {
        // An acknowledgement is MSH, [SFT], MSA, [ERR] — MSA is the only required segment beyond MSH, and it is
        // the one that carries the outcome and the id being answered. Listed here rather than special-cased in
        // the validator so an ACK is checked by the same path as any other message.
        //
        // This applies wherever messages are validated, not only to the Simulator that motivated it: an
        // acknowledgement arriving at a Receiver is now checked for MSA too, which is the consistent behaviour.
        [Hl7MessageTypes.Ack] = [Hl7Segments.Msa],
        [Hl7MessageTypes.AdtA01] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA04] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA08] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        // Both carried by ADT_A05, whose PV1 is unbracketed — required — in v2.5.1 and v2.6 alike (§3.3.28,
        // §3.3.31). IHE agrees in each place it is asked: PIX [ITI-10] and PAM [ITI-30] both require it, PAM as a
        // pseudo-PV1 carrying only the patient class, because neither message describes a visit.
        [Hl7MessageTypes.AdtA28] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA31] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA40] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Mrg],

        // The rest of what IHE PAM's two transactions carry that a spec can describe on its own, each read from
        // its v2.5.1 abstract message syntax. Transfer (§3.3.2), discharge (§3.3.3) and the cancellations of an
        // admit (§3.3.11) and a discharge (§3.3.13) all carry an unbracketed PV1; the identifier change (§3.3.47)
        // an unbracketed MRG.
        [Hl7MessageTypes.AdtA02] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA03] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA11] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA13] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1],
        [Hl7MessageTypes.AdtA47] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Mrg],

        // **A segment listed twice is required twice.** Link (§3.3.24) and unlink (§3.3.37) name "Patient (1)
        // Identification" and "Patient (2) Identification", both unbracketed, and IHE PAM [ITI-30] requires
        // exactly two PATIENT groups. A presence check would pass an A24 with nothing to link its patient to.
        [Hl7MessageTypes.AdtA24] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pid],
        [Hl7MessageTypes.AdtA37] = [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pid],
        [Hl7MessageTypes.OrmO01] = [Hl7Segments.Pid, Hl7Segments.Orc, Hl7Segments.Obr],
        [Hl7MessageTypes.OruR01] = [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx],

        // ACM's [PCD-04] Report Alert, the same shape as an observation result because that is what it is: the
        // profile's ALERT group nests PATIENT → PID, ALERT_IDENTIFICATION → OBR and ALERT_OBSERVATION → OBX.
        //
        // Those groups are all marked *optional* by the published profile, so its position-independent required
        // set is MSH alone — which is why this entry is a deliberate choice about what makes an alert message
        // useful rather than a transcription of the profile. An alert carrying no observation is conformant and
        // worthless; the generator exists to produce something worth sending.
        [Hl7MessageTypes.OruR40] = [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx],
        // IPEC's [PCD-10] infusion pump event is an observation result under another trigger — its profile's
        // structure is ORU_R01, DEC's — and carries the patient, the order and the observations the same way,
        // as the publisher's reference message does.
        [Hl7MessageTypes.OruR42] = [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx],

        // PIV's [PCD-03] infusion order, read from its imported profile: ORDER → ORC and GIVE → RXG, RXR are
        // required under a chain of required groups. PID is a choice, as ORU^R40's are: the profile's PATIENT
        // group is optional, and an order for a pump that names no patient verifies nothing — the publisher's
        // own reference order carries one.
        [Hl7MessageTypes.RgvO15] = [Hl7Segments.Pid, Hl7Segments.Orc, Hl7Segments.Rxg, Hl7Segments.Rxr],
        [Hl7MessageTypes.MdmT02] = [Hl7Segments.Pid, Hl7Segments.Txa, Hl7Segments.Obx],
        [Hl7MessageTypes.QbpQ22] = [Hl7Segments.Qpd, Hl7Segments.Rcp],
        [Hl7MessageTypes.QbpQ23] = [Hl7Segments.Qpd, Hl7Segments.Rcp],
    };

    /// <summary>
    /// The message structure (MSH-9.3) that carries each <c>CODE^EVENT</c>, where it has been sourced.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Not derivable from the key.</strong> <c>ADT^A04</c> is carried by <c>ADT_A01</c>, so a rule
    /// spelling the key with an underscore would call the conformant message wrong and the wrong one right. That
    /// is the whole reason this is a map.
    /// </para>
    /// <para>
    /// <strong>Sourced per entry, and an entry that cannot be sourced is left out</strong> — the discipline the
    /// curated field dictionary states, for the same reason: an invented structure code is worse than no check,
    /// because it fails messages that conform. The rule governs the next type added rather than merely recording
    /// past ones: a type may be listed in <see cref="RequiredByType"/> and absent here, and it is then simply not
    /// structure-checked and generated unqualified.
    /// </para>
    /// <para>
    /// <strong>Every known type is covered today.</strong> Five resisted sourcing for a long time and are the
    /// reason the discipline above exists: <c>ADT^A28</c>, <c>ADT^A31</c>, <c>ADT^A40</c>, <c>QBP^Q22</c> and
    /// <c>QBP^Q23</c>. The free HTML mirror that supplied the first six truncates — its Chapter 3 stops short of
    /// §3.3.28 — and the queries were sought in Chapter 5, which only summarises them. They live in
    /// <em>Chapter 3</em>. Each entry below was read in two independent places, the chapter section and Table
    /// 0354, because that table is laid out <em>structure → the events it carries</em> and reading it the other
    /// way round yields confident nonsense.
    /// </para>
    /// <para>
    /// <strong>The citations name their edition.</strong> The first six were read in v2.5 and re-verified in
    /// v2.5.1 at unchanged section numbers; everything after them was read in v2.5.1, and the last six were
    /// checked against v2.6 as well and found identical. The conformance requirement cites v2.5.1 throughout, so
    /// the suite claims exactly one document.
    /// </para>
    /// <para>
    /// <strong>This map is wider than <see cref="RequiredByType"/>, deliberately.</strong> A structure entry
    /// widens MSH-9.3 checking alone: <see cref="KnownTypes"/> and <see cref="GeneratableTypes"/> both derive
    /// from the required-segment map, so a type here and not there is structure-checked without any claim about
    /// the segments it must carry and without the Generator offering it. That is what makes sourcing a trigger
    /// event cheap — the alternative would drag in a required-segment judgement and a synthesis path for every
    /// event added.
    /// </para>
    /// </remarks>
    private static readonly Dictionary<string, string> StructureByType = new(StringComparer.OrdinalIgnoreCase)
    {
        [Hl7MessageTypes.AdtA01] = "ADT_A01", // §3.3.1  — "ADT^A01^ADT_A01"
        [Hl7MessageTypes.AdtA04] = "ADT_A01", // §3.3.4  — "ADT^A04^ADT_A01"
        [Hl7MessageTypes.AdtA08] = "ADT_A01", // §3.3.8  — "ADT^A08^ADT_A01"
        [Hl7MessageTypes.OrmO01] = "ORM_O01", // §4.4.1  — "ORM^O01^ORM_O01"
        [Hl7MessageTypes.OruR01] = "ORU_R01", // §7.3.1  — "ORU^R01^ORU_R01"
        [Hl7MessageTypes.MdmT02] = "MDM_T02", // §9.5.2  — "MDM^T02^MDM_T02"

        // Sourced from v2.5.1 once the full standard was available. A28 and A31 share ADT_A05 and the two
        // queries share QBP_Q21 — the same many-to-one shape A01/A04/A08 have with ADT_A01, and the reason a
        // structure code cannot be derived from the trigger event that carries it.
        [Hl7MessageTypes.AdtA28] = "ADT_A05", // §3.3.28 — "ADT^A28^ADT_A05"
        [Hl7MessageTypes.AdtA31] = "ADT_A05", // §3.3.31 — "ADT^A31^ADT_A05"
        [Hl7MessageTypes.AdtA40] = "ADT_A39", // §3.3.40 — "ADT^A40^ADT_A39"
        [Hl7MessageTypes.QbpQ22] = "QBP_Q21", // §3.3.57 — "QBP^Q22^QBP_Q21"
        [Hl7MessageTypes.QbpQ23] = "QBP_Q21", // §3.3.58 — "QBP^Q23^QBP_Q21"

        // The rest of the everyday admit / transfer / discharge / cancel set, completing what the six above
        // start. Each was read in *two* places that agree: HL7 Table 0354 (Ch 2), which is laid out
        // structure → the events it carries, and the qualified form heading the trigger's own abstract message
        // syntax in Chapter 3. Both editions were checked and neither disagrees, so these carry v2.5.1
        // citations like their neighbours. Table 0354 also corroborates every entry already above.
        //
        // A13 is the entry that looks like a mistake and is not: cancelling a discharge returns the patient to
        // the admitted state, so it carries the *admit* structure — the same many-to-one shape A04 and A08
        // already have with ADT_A01, and the reason this is a map rather than a derivation.
        [Hl7MessageTypes.AdtA02] = "ADT_A02", // §3.3.2  — "ADT^A02^ADT_A02"
        [Hl7MessageTypes.AdtA03] = "ADT_A03", // §3.3.3  — "ADT^A03^ADT_A03"
        [Hl7MessageTypes.AdtA05] = "ADT_A05", // §3.3.5  — "ADT^A05^ADT_A05"
        [Hl7MessageTypes.AdtA11] = "ADT_A09", // §3.3.11 — "ADT^A11^ADT_A09"
        [Hl7MessageTypes.AdtA12] = "ADT_A12", // §3.3.12 — "ADT^A12^ADT_A12"
        [Hl7MessageTypes.AdtA13] = "ADT_A01", // §3.3.13 — "ADT^A13^ADT_A01"

        // IHE PAM [ITI-30]'s link, unlink and identifier change, read in v2.5.1 Chapter 3 alone. A47 is the
        // other many-to-one case: an identifier change carries ADT_A30, which it shares with the merges.
        [Hl7MessageTypes.AdtA24] = "ADT_A24", // §3.3.24 — "ADT^A24^ADT_A24"
        [Hl7MessageTypes.AdtA37] = "ADT_A37", // §3.3.37 — "ADT^A37^ADT_A37"
        [Hl7MessageTypes.AdtA47] = "ADT_A30", // §3.3.47 — "ADT^A47^ADT_A30"

        // Not base HL7: ORU^R40 is IHE PCD ACM's [PCD-04], and its qualified form is already carried by the
        // catalogue entry the validator pins MSH-9 to. Sourced from there rather than from an HL7 chapter, so
        // the two cannot disagree.
        [Hl7MessageTypes.OruR40] = "ORU_R40",

        // Not base HL7 either, and sourced the same way: IPEC's embedded profile pins MSH-9.3 to ORU_R01 — a
        // pump event reuses the observation structure — and PIV's pins RGV_O15.
        [Hl7MessageTypes.OruR42] = "ORU_R01",
        [Hl7MessageTypes.RgvO15] = "RGV_O15",

        // The general acknowledgement. AckBuilder emits ACK^<trigger>^ACK, and AcknowledgementStructureMatchesWhatWeEmit
        // pins that this entry and that construction stay the same fact rather than two copies of it.
        [Hl7MessageTypes.Ack] = "ACK",
    };

    #endregion

    #region Non-Public Properties/Methods

    // Types whose content is only meaningful relative to another message, so they are checkable but not
    // synthesisable. See GeneratableTypes for why the distinction exists.
    private static readonly HashSet<string> NotGeneratable =
        new([Hl7MessageTypes.Ack], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Entries above that were authored to satisfy particular profiles, and the profiles they were.
    /// </summary>
    /// <remarks>
    /// A message type does not identify a profile: DEC, IDCO and PCIM all publish <c>ORU^R01^ORU_R01</c>. The entry
    /// above names the segments — PID, OBR, OBX — and DEC's and IDCO's agree on those; what differs is what the
    /// order and the observation say, which the generator states per transaction
    /// (<c>PcdTransactionContent</c>), because no validator rule reads that choice. PCIM is not listed: its
    /// observation group requires two PRT beside every OBX, which is a different segment shape, not different
    /// content.
    /// <para>
    /// So a type listed here is offered only when the profile it was written for is applied. A type absent from
    /// this map is base HL7 and offered under any target, which is the common case and the right default: it
    /// keeps the ADT and query types available everywhere. The distinction is the same one
    /// <see cref="RequiredByType"/>'s comments already draw between transcribing a profile and choosing what is
    /// worth sending — an entry that embodies a choice belongs to whoever the choice was made for.
    /// </para>
    /// </remarks>
    private static readonly Dictionary<string, string[]> ModelledFor = new(StringComparer.OrdinalIgnoreCase)
    {
        [Hl7MessageTypes.OruR01] = [IheProfileCatalogue.PcdDec, IheProfileCatalogue.PcdIdco],
        [Hl7MessageTypes.OruR40] = [IheProfileCatalogue.PcdAcm],
    };

    /// <summary>
    /// The <c>CODE^EVENT</c> key this map is indexed by, from a profile's fully qualified <c>CODE^EVENT^STRUCTURE</c>.
    /// </summary>
    /// <remarks>
    /// The separator is a literal because these are catalogue values rather than parsed wire text — the same
    /// reason <see cref="Hl7MessageTypes"/> spells its constants out. A message's own encoding characters govern
    /// what is read off the wire, never what the catalogue says.
    /// </remarks>
    private static string StructureKeyOf(string qualifiedMessageType)
        => KeyOf(qualifiedMessageType, CatalogueComponent);

    /// <summary>
    /// The message code alone, for the one entry keyed by a code with no trigger event.
    /// </summary>
    /// <remarks>
    /// An acknowledgement is that entry: <see cref="Hl7MessageTypes.Ack"/> is <c>ACK</c>, while the message
    /// answering an <c>ORU^R01</c> carries <c>ACK^R01^ACK</c>. Without this fallback an acknowledgement built by
    /// <c>AckBuilder</c> resolves to <c>ACK^R01</c>, matches nothing, and goes unchecked — which is what it did.
    /// </remarks>
    private static string CodeOf(string key)
    {
        int separator = key.IndexOf(CatalogueComponent, StringComparison.Ordinal);
        return separator < 0 ? key : key[..separator];
    }

    /// <summary>
    /// The value <paramref name="map"/> holds for a message type, by <c>CODE^EVENT</c> and then by code alone.
    /// </summary>
    private static TValue? Lookup<TValue>(Dictionary<string, TValue> map, string msgType)
        where TValue : class
    {
        string key = StructureKeyOf(msgType);
        return map.GetValueOrDefault(key) ?? map.GetValueOrDefault(CodeOf(key));
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The message types with a known structure. A type outside this set is not structure-checked, so
    /// unsupported types never produce false failures.
    /// </summary>
    /// <remarks>
    /// Not the same as <see cref="GeneratableTypes"/>, though it was until an acknowledgement gained a structure:
    /// being *checkable* and being *synthesisable* are different properties, and conflating them meant teaching
    /// the validator about ACK silently told the generator to emit one.
    /// </remarks>
    public static IReadOnlyCollection<string> KnownTypes
        => RequiredByType.Keys;

    /// <summary>
    /// The message types that can be synthesised from nothing but a <c>GenerationSpec</c>.
    /// </summary>
    /// <remarks>
    /// Excludes any type whose content only means something *relative to another message*. An acknowledgement is
    /// the case today: MSA-1 reports an outcome and MSA-2 names the message being answered, so a generated ACK
    /// would either carry invented correlation or none at all — and it is not something a Simulator would replay
    /// in the first place. Validating one is still entirely sensible, which is exactly why the two sets differ.
    /// </remarks>
    public static IReadOnlyCollection<string> GeneratableTypes
        => [.. RequiredByType.Keys.Where(t => !NotGeneratable.Contains(t))];

    /// <summary>
    /// The types that can be synthesised for <paramref name="standard"/> specifically.
    /// </summary>
    /// <remarks>
    /// <see cref="GeneratableTypes"/> narrowed to what the applied profiles actually admit. A profile states its
    /// transactions in <see cref="IheProfileInfo.MessageTypes"/> and the validator pins MSH-9 to that same set, so
    /// offering the intersection means the Generator cannot propose a message the Validator would reject — the
    /// same one-map discipline <see cref="RequiredByType"/> already applies to segments.
    /// <para>
    /// Two outcomes are empty on purpose. A profile defined over another HL7 version offers nothing, because the
    /// target is incoherent even though every message it would produce validates clean — no other check catches
    /// that. A profile whose transactions have no known structure offers nothing either: ACM's <c>ORU^R40</c> and
    /// <c>ORA^R41</c> are absent from the map, so there is genuinely nothing to synthesize, and saying so beats
    /// offering eleven types that all fail.
    /// </para>
    /// </remarks>
    public static IReadOnlyCollection<string> GeneratableTypesFor(Hl7Standard standard)
    {
        ArgumentNullException.ThrowIfNull(standard);

        IheProfileInfo[] applied =
        [
            .. standard.Profiles
                .SelectMany(p => IheProfileCatalogue.WithRequired(p.ProfileId))
                .Distinct(StringComparer.Ordinal)
                .Select(IheProfileCatalogue.Find)
                .OfType<IheProfileInfo>(),
        ];

        if (applied.Any(p => p.DefinedOverVersion is not null && p.DefinedOverVersion != standard.Version))
        {
            return [];
        }

        HashSet<string> offered = new(GeneratableTypes, StringComparer.OrdinalIgnoreCase);
        foreach (IheProfileInfo profile in applied)
        {
            if (profile.MessageTypes is { Count: > 0 } types)
            {
                offered.IntersectWith(types.Select(StructureKeyOf));
            }
        }

        // An entry written for some profiles is withheld when a profile it was not written for also claims its
        // type. A target applying PCIM is not offered ORU^R01, because DEC's and IDCO's shape lacks the PRT
        // segments PCIM's observations require.
        //
        // Scoped to that conflict rather than to "the modelled profile must be applied", because most targets
        // apply no profile that claims these types at all — the base and common-layer targets among them — and
        // those are entitled to the generic shape the map holds.
        offered.RemoveWhere(t =>
            ModelledFor.TryGetValue(t, out string[]? modelledFor)
            && applied.Any(p =>
                p.MessageTypes?.Any(m => string.Equals(StructureKeyOf(m), t, StringComparison.OrdinalIgnoreCase))
                    == true
                && !modelledFor.Contains(p.Id, StringComparer.Ordinal)));

        return [.. offered.Order(StringComparer.Ordinal)];
    }


    /// <summary>
    /// The segments <paramref name="msgType"/> must carry beyond MSH, or null when the type has no known
    /// structure. Matching is case-insensitive.
    /// </summary>
    /// <remarks>
    /// Takes the whole message type and reduces it to <c>CODE^EVENT</c> itself, so a caller holding a fully
    /// qualified <c>CODE^EVENT^STRUCTURE</c> is answered rather than silently missed. The reduction uses the
    /// catalogue separator; a caller reading wire text under non-standard encoding characters passes a key it
    /// built with <see cref="KeyOf"/> and the message's own separator.
    /// </remarks>
    public static IReadOnlyList<string>? RequiredSegments(string msgType)
        => Lookup(RequiredByType, msgType);

    /// <summary>
    /// The message structure <paramref name="msgType"/> is carried by (its MSH-9.3), or null when unsourced.
    /// </summary>
    /// <remarks>
    /// <b>The hand-sourced map answers first, and the imported Table 0354 is the long tail beneath it.</b> Two
    /// entries live only here — <c>ORU^R40</c> comes from IHE ACM's catalogue rather than an HL7 chapter, and
    /// <c>ACK</c> is keyed by message code alone because the table's own Events cell for it reads "Varies",
    /// which the import refuses rather than guesses at. The import agrees with every hand-sourced entry it does
    /// cover, asserted rather than assumed.
    /// <para>
    /// <b>The order is currently unobservable, and is kept anyway.</b> Since the two agree wherever they
    /// overlap and only the map has those two entries, consulting the import first would answer identically —
    /// planting the reversal failed nothing. It stays this way for the day a re-import disagrees with an entry
    /// that carries a citation: the cited one should win, and finding that out through a changed verdict would
    /// be the wrong way to learn it.
    /// </para>
    /// <para>
    /// Null still means "not claimed", never "no structure": a type neither source carries is not
    /// structure-checked and is generated unqualified.
    /// </para>
    /// </remarks>
    /// <param name="tables">
    /// The HL7 tables to consult after the hand-sourced map. Without the edition's, the map answers alone.
    /// </param>
    /// <param name="version">The HL7 version whose Table 0354 to consult after the hand-sourced map.</param>
    /// <param name="msgType">The message type, fully qualified or as <c>CODE^EVENT</c>.</param>
    /// <returns>The structure code, or null where neither source states one.</returns>
    public static string? MessageStructure(Hl7Definitions tables, Hl7Version version, string msgType)
        => Lookup(StructureByType, msgType)
            ?? tables.MessageStructure(version, StructureKeyOf(msgType))
            ?? tables.MessageStructure(version, CodeOf(StructureKeyOf(msgType)));

    /// <summary>
    /// The canonical <c>CODE^EVENT</c> key of <paramref name="messageType"/>, whose components are separated by
    /// <paramref name="component"/>.
    /// </summary>
    /// <remarks>
    /// The separator is a parameter because the two callers read different things. Catalogue text — our own
    /// constants, a profile's <c>MessageTypes</c> — is always written with <c>^</c>. Wire text is separated by
    /// whatever MSH-2 declares, so reading it with a literal would mis-parse a message that declares its own
    /// encoding characters. The key returned is always catalogue-spelled, so it can index these maps either way.
    /// </remarks>
    public static string KeyOf(string messageType, char component)
    {
        string[] parts = messageType.Split(component);
        return parts.Length >= 2 ? $"{parts[0]}{CatalogueComponent}{parts[1]}" : messageType;
    }

    #endregion
}
