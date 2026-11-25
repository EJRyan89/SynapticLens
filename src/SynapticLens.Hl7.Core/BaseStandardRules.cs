using System.Collections.Frozen;
using SynapticLens.Hl7.Core.Models;
using static SynapticLens.Hl7.Core.SegmentFields;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// The rules HL7's own edition tables state about a message: field lengths, segment ids, repetitions, the
/// component presence, data type form and table codes of every valued element, and the form of each observation
/// value against the type its own OBX-2 names.
/// </summary>
/// <remarks>
/// Every rule here reads the edition it is given, as an <see cref="Hl7Version"/> and never as an
/// <see cref="Hl7Standard"/>: the standard also carries which profiles apply, and whether a rule applies is
/// <see cref="Hl7Validator"/>'s to decide. The same goes for the stand-downs — a field a profile types, the
/// message timestamp, MSH-9's components, a segment a profile names — which arrive as predicates, so the
/// precedence between these rules and the profile's is decided in one place.
/// <para>
/// <strong>The tables arrive as an argument too, and an edition whose tables are absent claims nothing.</strong>
/// Every lookup then answers null, and each rule here already falls silent on null — a field with no definition
/// has no length, type or repetition to judge. The one exception asks <see cref="Hl7Definitions.HasEdition"/>
/// first: <see cref="ValidateSegmentIds"/> needs the edition's complete list, and with none it would report every
/// standard segment as unknown. The OBX-5 rule still judges a value whose OBX-2 names a primitive type, because
/// that form check needs no table; a composite type, whose components it cannot see, is left unjudged.
/// </para>
/// </remarks>
internal static class BaseStandardRules
{
    #region Non-Public Data Members
    // HL7's own OPT column, in the segment and data type attribute tables. The same letter the profiles use for
    // the same idea (IheMessageProfile.RequiredUsage), and deliberately not the same constant: they are two
    // vocabularies from two documents, and one changing is not the other changing.
    private const string RequiredOptionality = "R";

    // HL7's explicit null: two double quotes, asking that a value be deleted rather than omitting one. A field
    // carrying it has said something, so it is not an absence for a rule about missing parts to report.
    private const string ExplicitNull = "\"\"";

    // HL7's data type for a value drawn from a table the standard itself states. Its counterpart IS names a
    // user-defined table, whose values are the site's to choose and so are deliberately not judged.
    private const string CodedValueType = "ID";

    // The composite types that carry a code in a component rather than in the field: CWE (coded with
    // exceptions) and CNE (coded, no exceptions). Both lay their first six components out identically, which is
    // why one pair of positions serves them.
    private static readonly FrozenSet<string> CodedComposites =
        new[] { "CWE", "CNE" }.ToFrozenSet(StringComparer.Ordinal);

    // CWE.1 / CNE.1, the identifier — the component the field's table actually binds.
    private const int CodedIdentifierComponent = 1;

    // CWE.3 / CNE.3, the name of the coding system the identifier is drawn from.
    private const int CodingSystemComponent = 3;

    // How HL7 writes an HL7 table's number as a coding system name: v2.6 §2.A.14 defines it as HL7nnnn.
    private const string Hl7TablePrefix = "HL7";

    // Tables the standard keeps as an open registry rather than a closed vocabulary, and which are therefore
    // read but never enforced.
    //
    // **Table 0396 (Coding System) is the case, and it announces itself.** It names the coding systems HL7
    // knows about — LOINC, SNOMED, DICOM — and provides `99zzz`, `L`, `HL7nnnn` and `ISOnnnn` for the ones it
    // does not. A table that ships an escape hatch for "any local system" is not claiming to be exhaustive, and
    // enforcing it reports every sender using a system newer than the edition in hand. Not hypothetical, and
    // measured on three independent sources rather than argued: the publishers' own reference messages carry
    // `EUI-64` in OBX-5.3 and `ISO639` in MSH-19.3, and IEEE's `MDC` — which IHE PCD *mandates* for device
    // nomenclature — was only added to the table in v2.6, so every conformant PCD message read against v2.5.1
    // would be reported. The same judgement Table 0399 (Country Code) already gets by being deferred to ISO
    // 3166 and so never carried at all.
    //
    // The values stay in the resource, because that is what the standard says; only the enforcement stands
    // down. `Profile-CodeNotInValueSet` still speaks wherever a profile binds a real value set.
    private static readonly FrozenSet<string> OpenRegistryTables =
        new[] { "0396" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private const int ObxValueType = 2;

    // OBX-5, whose data type the segment table cannot state: HL7 types it "varies" because OBX-2 is what names
    // the type each value carries. Read together with ObxValueType above, never alone.
    private const int ObservationValue = 5;

    // What the walk over a field's own declared type reports: a malformed value, and a required part left
    // empty. The pair the four table-reading rules were built around.
    private static readonly PartRules BaseElementRules = new(
        ValidationRules.FieldDataType,
        (ValidationRules.ComponentRequired, Severity.Warning),
        true);

    // What the walk over the type OBX-2 declares reports. Both ids differ from the base pair because both stand
    // down differently — a profile typing OBX-5 as a placeholder has deferred to OBX-2, so these two speak where
    // Component-Required and Field-DataType are silent. See ProfileStatesObservationValueType.
    // Vocabulary is deliberately **not** judged on this walk. It is the one walk that still runs under an
    // applied profile, and under a profile a coded value belongs to Profile-CodeNotInValueSet, which holds the
    // extended set — the publishers' own OBX-5 names the coding system `EUI-64`, which no HL7 table lists.
    // This walk is about the *form* OBX-2 declares, and asking it about vocabulary reports conformant messages.
    private static readonly PartRules ObservationValueRules = new(
        ValidationRules.ObxValueForm,
        (ValidationRules.ObxComponentRequired, Severity.Error),
        false);

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Reports a field carrying a repetition separator where the target's version does not repeat it.
    /// </summary>
    /// <remarks>
    /// Mirrors <see cref="ValidateFieldLengths"/> — the neighbouring column of the same attribute table, read
    /// from the target's own edition. The two editions genuinely disagree about eight fields, <c>PR1-11</c>
    /// (Surgeon) among them, so the version is not a detail.
    /// <para>
    /// The two exclusions were both forced by the publishers' reference messages rather than anticipated. A
    /// naive rule reported twelve findings across the corpus: ten were <c>MSH-1</c>/<c>MSH-2</c>, which
    /// <em>declare</em> the delimiters — MSH-2 is literally <c>^~\&amp;</c> — and the twelfth was <c>QPD-3</c>,
    /// whose table leaves optionality blank because Chapter 5 hands its cardinality to the Query Profile. Where
    /// the table declines to constrain a field at all, its <c>RP/#</c> column is not a claim to enforce.
    /// </para>
    /// <para>
    /// See <see cref="ValidationRules.FieldRepetition"/> for the severity and for why no profile stand-down is
    /// possible.
    /// </para>
    /// </remarks>
    internal static void ValidateFieldRepetitions(ParsedMessage msg, Hl7Definitions tables, Hl7Version version, List<ValidationResult> results)
    {
        foreach ((string id, int occurrence, string[] fields, int position) in EveryField(msg))
        {
            // MSH-1 and MSH-2 carry the delimiters themselves, so a separator in them is the declaration.
            if (string.Equals(id, Hl7Segments.Msh, StringComparison.OrdinalIgnoreCase) && position <= 2)
            {
                continue;
            }

            // A blank optionality is the table declining to constrain the field at all, so its RP/# column
            // is not a claim to enforce — QPD-3, whose cardinality Chapter 5 hands to the Query Profile.
            //
            // **A pattern variable is tested alone and used inside that test's body**, rather than guarded by
            // an early `continue`. Both shapes read the same; only this one leaves the method mutable. A
            // pattern joined to its own use by `||` becomes `&&` under mutation, and an early `continue`
            // whose block a mutant empties leaves the variable unassigned at the next use — either way CS0165,
            // which Stryker cannot attribute to one mutant, so it rolls back *every* mutant in the method.
            if (tables.Field(version, id, position) is Hl7ElementDefinition field)
            {
                if (field.Optionality.Length == 0)
                {
                    continue;
                }

                // The two halves of the RP/# column, and they cannot both apply: a bounded field is a
                // repeating one, so the first branch only ever sees a field the table refuses to repeat.
                if (!field.Repeats)
                {
                    if (fields[position].Contains(msg.Encoding.Repetition))
                    {
                        results.Add(new ValidationResult(
                            msg.Index, Severity.Warning, ValidationRules.FieldRepetition, id, occurrence,
                            position,
                            $"{id}.{position} repeats, but HL7 {version.WireValue()} does not define it "
                            + "as repeatable."));
                    }
                }
                else if (field.MaxRepeats is int max)
                {
                    // Empty repetitions are not values: a trailing separator states nothing, and counting it
                    // would report a field that carries `max` values as carrying one too many.
                    int count = fields[position].Split(msg.Encoding.Repetition).Count(r => r.Length > 0);
                    if (count > max)
                    {
                        results.Add(new ValidationResult(
                            msg.Index, Severity.Warning, ValidationRules.FieldRepetitionCount, id, occurrence,
                            position,
                            $"{id}.{position} repeats {count} times, but HL7 {version.WireValue()} allows at "
                            + $"most {max}."));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Walks every valued field and component, judging what its own edition's tables state about each.
    /// </summary>
    /// <remarks>
    /// One traversal carrying two claims, because they need the same three lookups and splitting them would run
    /// the walk twice over every message: <see cref="ValidationRules.ComponentRequired"/>, which reads the
    /// Chapter 2A component tables, and <see cref="ValidationRules.FieldDataType"/>, which reads the <c>DT</c>
    /// column those tables sit beside. Together they are the third and fourth rules over the imported data,
    /// after <see cref="ValidateFieldLengths"/> and <see cref="ValidateFieldRepetitions"/>.
    /// <para>
    /// Two silences need no code, because the tables already state them: <c>varies</c> has no published
    /// component table in either edition, and a reserved position carries no data type at all — so both resolve
    /// to nothing to judge and fall out here. The ones that do need code — a field an applied profile types, and the
    /// message timestamp — are the validator's to decide, and arrive as <paramref name="fieldJudgedElsewhere"/>.
    /// </para>
    /// <para>
    /// See <see cref="ValidationRules.ComponentRequired"/> and <see cref="ValidationRules.FieldDataType"/> for
    /// the severities, the reach, and why an absent field and an explicit null are neither rule's subject.
    /// </para>
    /// </remarks>
    internal static void ValidateElementDefinitions(
        ParsedMessage msg, Hl7Definitions tables, Hl7Version version, Func<string, int, bool> fieldJudgedElsewhere,
        Func<string, int, bool> vocabularyJudgedElsewhere, List<ValidationResult> results)
    {
        foreach ((string id, int occurrence, string[] fields, int position) in EveryField(msg))
        {
            if (fields[position].Length == 0 || fieldJudgedElsewhere(id, position))
            {
                continue;
            }

            // The pattern variable is tested alone and read inside that test's body, for the reason stated in
            // ValidateFieldRepetitions. **Alone means alone**: joined to its own use by `&&`, the mutant that
            // makes it `||` is the same CS0165 as the guard clause was, and costs the method just as much.
            if (tables.Field(version, id, position) is Hl7ElementDefinition element)
            {
                string? datatype = element.DataType;
                if (datatype is null)
                {
                    continue;
                }

                foreach (string repetition in fields[position].Split(msg.Encoding.Repetition))
                {
                    string label = $"{id}.{position}";
                    ReportMalformedValue(
                        msg, ValidationRules.FieldDataType, id, occurrence, position, label, datatype,
                        repetition, results);
                    ReportUnknownCode(msg, tables, version, id, occurrence, position, label, element, repetition, results);
                    ValidateParts(
                        msg, tables, version, vocabularyJudgedElsewhere, BaseElementRules, id, occurrence, position, label, datatype, repetition,
                        msg.Encoding.Component, msg.Encoding.Subcomponent, element.Table, results);
                }
            }
        }
    }

    /// <summary>
    /// Reports one value that does not have the form of the data type stated for it.
    /// </summary>
    /// <remarks>
    /// Called at every depth the walk reaches, with <paramref name="label"/> already naming the element —
    /// <c>PID.5</c>, <c>PID.5.1</c>, <c>PID.5.1.2</c> — because the depth is the caller's business and a finding
    /// only ever carries a segment, occurrence and field position of its own.
    /// <para>
    /// Only a primitive can be malformed, so a composite type simply matches neither check and the call costs a
    /// dictionary miss — which is why this is not guarded by an "is it primitive" test that would have to be
    /// kept in step with the two allow-lists.
    /// </para>
    /// </remarks>
    private static void ReportMalformedValue(
        ParsedMessage msg, string ruleName, string segment, int occurrence, int position, string label,
        string datatype, string value, List<ValidationResult> results)
    {
        if (!Hl7PrimitiveTypes.IsMalformed(datatype, value)
            && !Hl7PrimitiveTypes.IsMalformedTimestamp(datatype, value)
            && !Hl7PrimitiveTypes.IsMalformedTime(datatype, value))
        {
            return;
        }

        results.Add(new ValidationResult(
            msg.Index, Severity.Error, ruleName, segment, occurrence, position,
            $"{label} is '{value}', which is not a valid {datatype}."));
    }

    /// <summary>
    /// Reports one value the edition's own code table does not define.
    /// </summary>
    /// <remarks>
    /// Only where the field's type is <c>ID</c>, which is HL7's own marker for "drawn from an HL7-defined
    /// table"; <c>IS</c> names a user-defined one, whose values are the site's to choose. Every other way of
    /// standing down is absence rather than a decision — a table the import did not read, an unstated value,
    /// HL7's explicit null — and each leaves the value unjudged rather than accepted. See
    /// <see cref="ValidationRules.FieldCode"/>.
    /// <para>
    /// The whole repetition is matched, not its first component: a separator inside a primitive field is not a
    /// reason to read past it and judge only part of what was sent.
    /// </para>
    /// </remarks>
    private static void ReportUnknownCode(
        ParsedMessage msg, Hl7Definitions tables, Hl7Version version, string segment, int occurrence, int position, string label,
        Hl7ElementDefinition element, string value, List<ValidationResult> results)
    {
        if (!string.Equals(element.DataType, CodedValueType, StringComparison.Ordinal))
        {
            return;
        }

        // The table pattern is tested alone and read inside its body, for the reason stated in
        // ValidateFieldRepetitions.
        if (element.Table is string table)
        {
            ReportValueOutsideTable(msg, tables, version, segment, occurrence, position, label, table, value, results);
        }
    }

    /// <summary>
    /// Whether a data type carries its code in a component rather than in the field itself.
    /// </summary>
    private static bool IsCodedComposite(string datatype)
        => CodedComposites.Contains(datatype);

    /// <summary>
    /// Reports the identifier component of a coded composite that the table bound to its field does not permit.
    /// </summary>
    /// <remarks>
    /// <b>Whether the table is even in scope is decided by component 3, and the standard says how.</b> v2.6
    /// §2.A.14 states that when an HL7 table backs a <c>CNE</c>, the name-of-coding-system component is written
    /// <c>HL7nnnn</c> for table <em>nnnn</em>. So a value naming a coding system is judged only when it names
    /// <em>this</em> table; a value naming any other vocabulary — LOINC, SNOMED, a local <c>99zzz</c> scheme —
    /// is a code from that vocabulary and the bound table has nothing to say about it. Judging it anyway would
    /// report conformant senders, which is the failure this whole area exists to avoid.
    /// <para>
    /// An <em>empty</em> component 3 is judged, and that is the common case: the field narrative names the table
    /// and a conformant sender may leave the coding system implicit. Standing down there would leave the rule
    /// silent on almost all real traffic.
    /// </para>
    /// <para>
    /// Component 4 — the alternate identifier — is deliberately not judged. It is paired with component 6, its
    /// own name-of-coding-system, and an alternate is by definition drawn from a <em>different</em> vocabulary,
    /// so the field's table does not bind it.
    /// </para>
    /// </remarks>
    private static void ReportCodedComponent(
        ParsedMessage msg, Hl7Definitions tables, Hl7Version version, string segment, int occurrence, int position, string label, string table,
        string[] parts, List<ValidationResult> results)
    {
        string codingSystem = parts.Length >= CodingSystemComponent
            ? parts[CodingSystemComponent - 1]
            : string.Empty;

        if (codingSystem.Length > 0
            && !string.Equals(codingSystem, $"{Hl7TablePrefix}{table}", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        ReportValueOutsideTable(
            msg, tables, version, segment, occurrence, position, label, table, parts[CodedIdentifierComponent - 1], results);
    }

    /// <summary>
    /// Reports one value that the HL7 table bound to it does not permit.
    /// </summary>
    /// <remarks>
    /// The half of <see cref="ReportUnknownCode"/> that does not care where the value came from, so the same
    /// claim can be made about a field, about a component whose own type is <c>ID</c>, and about the identifier
    /// component of a <c>CWE</c>/<c>CNE</c> — three placements of one requirement, reported under one rule id.
    /// <para>
    /// Membership is asked through <see cref="Hl7CodeTable.Permits"/> rather than of the set, because a few
    /// tables state a range instead of listing values. An unread table is <em>not claimed</em> and leaves the
    /// value unjudged, as everywhere here.
    /// </para>
    /// </remarks>
    private static void ReportValueOutsideTable(
        ParsedMessage msg, Hl7Definitions tables, Hl7Version version, string segment, int occurrence, int position, string label, string table,
        string value, List<ValidationResult> results)
    {
        if (value.Length == 0
            || string.Equals(value, ExplicitNull, StringComparison.Ordinal)
            || OpenRegistryTables.Contains(table)
            || tables.CodeTable(version, table) is not Hl7CodeTable permitted
            || permitted.Permits(value))
        {
            return;
        }

        results.Add(new ValidationResult(
            msg.Index, Severity.Error, ValidationRules.FieldCode, segment, occurrence, position,
            $"{label} is '{value}', which HL7 table {table} does not define."));
    }

    /// <summary>
    /// Reports an observation value that does not have the form its own <c>OBX-2</c> declares.
    /// </summary>
    /// <remarks>
    /// The field no attribute table can answer for: HL7 types <c>OBX-5</c> as <c>varies</c> precisely because
    /// <c>OBX-2</c> is what names the type it carries, so the type is read from the message rather than looked
    /// up. That is also why this sits beside the table rules rather than inside the profile-driven observation
    /// walk, which only runs when a profile is applied.
    /// <para>
    /// A composite value type is resolved through <see cref="Hl7Definitions.Component"/> and each component
    /// judged — <c>CWE</c> is the second most common value type in the publishers' own messages, so stopping at
    /// primitives would leave most observations unexamined.
    /// </para>
    /// <para>
    /// See <see cref="ValidationRules.ObxValueForm"/> for the severity and for why this alone among the base
    /// rules still speaks under an applied profile.
    /// </para>
    /// </remarks>
    internal static void ValidateObservationValues(ParsedMessage msg, Hl7Definitions tables, Hl7Version version, List<ValidationResult> results)
    {
        int occurrence = 0;
        foreach ((string id, string[] fields) in msg.OrderedSegments)
        {
            if (!string.Equals(id, Hl7Segments.Obx, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            occurrence++;
            string valueType = FieldAt(fields, ObxValueType);
            string value = FieldAt(fields, ObservationValue);
            if (valueType.Length == 0 || value.Length == 0)
            {
                continue;
            }

            foreach (string repetition in value.Split(msg.Encoding.Repetition))
            {
                ReportObservationValue(msg, tables, version, occurrence, valueType, repetition, results);
            }
        }
    }

    /// <summary>
    /// Reports one repetition of an observation value, resolving a composite value type to its components.
    /// </summary>
    /// <remarks>
    /// A value type naming a type the edition does not define resolves to no components and matches no primitive
    /// check, so it falls out silent — whether <c>OBX-2</c> is a valid value type at all is HL7 Table 0125's
    /// question, and that table's contents are not imported.
    /// <para>
    /// A composite value type is taken apart by <see cref="ValidateParts"/>, the same traversal the base rules
    /// use, so <c>OBX-5</c> reaches subcomponents on the same terms everything else does. Only the rule ids
    /// differ, which is what <see cref="PartRules"/> carries.
    /// </para>
    /// </remarks>
    private static void ReportObservationValue(
        ParsedMessage msg, Hl7Definitions tables, Hl7Version version, int occurrence, string valueType, string repetition, List<ValidationResult> results)
    {
        if (repetition.Length == 0)
        {
            return;
        }

        string label = $"{Hl7Segments.Obx}.{ObservationValue}";
        if (tables.Component(version, valueType, 1) is null)
        {
            ReportMalformedValue(
                msg, ValidationRules.ObxValueForm, Hl7Segments.Obx, occurrence, ObservationValue, label,
                valueType, repetition, results);
            return;
        }

        // Vocabulary is never judged on this walk (see ObservationValueRules), so nothing stands it down.
        ValidateParts(
            msg, tables, version, static (_, _) => false, ObservationValueRules, Hl7Segments.Obx, occurrence, ObservationValue, label, valueType,
            repetition, msg.Encoding.Component, msg.Encoding.Subcomponent, null, results);
    }

    /// <summary>
    /// Which rules one walk of a composite's parts reports its two kinds of finding under.
    /// </summary>
    /// <param name="Form">The rule id for a value that does not have the form its type states.</param>
    /// <param name="Presence">
    /// The rule id and severity for a required part left empty, or null where presence is not that walk's claim
    /// — which is how the same traversal serves a caller that only judges form.
    /// </param>
    /// <param name="JudgesVocabulary">
    /// Whether this walk asks what a table permits, as well as what form a value has. False for the OBX-5 walk;
    /// see <see cref="ObservationValueRules"/> for why.
    /// </param>
    private sealed record PartRules(
        string Form,
        (string Rule, Severity Severity)? Presence,
        bool JudgesVocabulary);

    /// <summary>
    /// Reports what the parts of one value get wrong — a required one left empty, or a malformed value.
    /// </summary>
    /// <remarks>
    /// Walks a composite's components and, one step further, each composite component's subcomponents. **One
    /// step, never a loop**: HL7's encoding defines a field separator, a component separator and a subcomponent
    /// separator and stops, so passing a null <paramref name="childSeparator"/> on the recursive call is where
    /// the standard ends rather than a depth chosen here. In v2.6, 85 components are themselves composite — 12
    /// with a required part below and 20 with a judged one.
    /// <para>
    /// <paramref name="rules"/> is what lets the same walk serve two different pairs of claims: the base rules
    /// reading a field's declared type, and the <c>OBX-5</c> rules reading the type <c>OBX-2</c> names. They
    /// differ in rule id, in severity, and in whether presence is asked at all — not in how a composite is
    /// taken apart, which is why that part is written once.
    /// </para>
    /// <para>
    /// <b>Walking until the table stops answering relies on part positions being contiguous</b>, which they are
    /// in both imported editions — checked, not assumed. An edition numbering a type <c>1, 2, 4</c> would make
    /// this stop at the gap and miss everything past it. There is no guard for that because there is nothing to
    /// guard against yet, and one written against no case is a guess about what the case would be.
    /// </para>
    /// </remarks>
    private static void ValidateParts(
        ParsedMessage msg, Hl7Definitions tables, Hl7Version version, Func<string, int, bool> vocabularyJudgedElsewhere, PartRules rules, string segment, int occurrence, int position, string parentLabel,
        string datatype, string value, char separator, char? childSeparator, string? boundTable,
        List<ValidationResult> results)
    {
        // An empty value is an absent one and HL7's explicit null asks for a deletion. Neither omits a part, and
        // both are the presence rules' subject rather than this one's.
        if (value.Length == 0 || string.Equals(value, ExplicitNull, StringComparison.Ordinal))
        {
            return;
        }

        string[] parts = value.Split(separator);

        // **Running off the end of the type's components is the loop's condition, not an early return inside
        // it.** The two read the same and only this one leaves the method mutable: a pattern variable read
        // after a guard clause is unassigned the moment a mutant empties that clause, and the resulting CS0165
        // costs every mutant in the method (see ValidateFieldRepetitions). Matched in the condition, `part` is
        // assigned wherever the body runs at all.
        for (int index = 1; tables.Component(version, datatype, index) is Hl7ElementDefinition part; index++)
        {
            string partValue = index <= parts.Length ? parts[index - 1] : string.Empty;
            string label = $"{parentLabel}.{index}";

            // A component may be table-coded in its own right — `CWE.3` is an `ID` against Table 0396 — and the
            // claim is the same one the field-level rule makes, so it is made by the same code under the same
            // rule id. 70 components bind a table in v2.5.1 and 72 in v2.6.
            if (rules.JudgesVocabulary && !vocabularyJudgedElsewhere(segment, position))
            {
                ReportUnknownCode(msg, tables, version, segment, occurrence, position, label, part, partValue, results);
            }

            // **The code of a coded composite sits in component 1, while the table binds the *field*.** So the
            // bound table has to be carried down: nothing in `CWE.1`'s own definition says which vocabulary it
            // draws on, and reading only the field would judge `MSH.9` as a whole against a table its first
            // component alone answers to.
            //
            // The bound table is matched alone rather than as the third operand of the chain: a mutant turning
            // the `&&` beside it into `||` would read `bound` where it may be unassigned, which costs this
            // method every mutant it has (see ValidateFieldRepetitions).
            if (rules.JudgesVocabulary && index == CodedIdentifierComponent && IsCodedComposite(datatype))
            {
                if (boundTable is string bound)
                {
                    ReportCodedComponent(msg, tables, version, segment, occurrence, position, label, bound, parts, results);
                }
            }

            if (part.DataType is string partType)
            {
                ReportMalformedValue(
                    msg, rules.Form, segment, occurrence, position, label, partType, partValue, results);

                // One step down, never a loop: HL7's encoding stops at the subcomponent, so a null child
                // separator is the bottom rather than an arbitrary cut-off. A primitive part resolves to no
                // definitions and returns immediately, so this costs a lookup where there is nothing below.
                if (childSeparator is char child)
                {
                    ValidateParts(
                        msg, tables, version, vocabularyJudgedElsewhere, rules, segment, occurrence, position, label, partType, partValue, child, null,
                        null, results);
                }
            }

            // Presence is matched alone and read inside its body, for the reason stated in
            // ValidateFieldRepetitions.
            if (rules.Presence is { } presence)
            {
                if (string.Equals(part.Optionality, RequiredOptionality, StringComparison.Ordinal)
                    && partValue.Length == 0)
                {
                    results.Add(new ValidationResult(
                        msg.Index, presence.Severity, presence.Rule, segment, occurrence, position,
                        $"{label} ({part.Name}) is required by HL7 {version.WireValue()} but is empty."));
                }
            }
        }
    }

    /// <summary>
    /// Reports a segment id the target's version does not define and the local range does not cover.
    /// </summary>
    /// <remarks>
    /// The check nothing did before: the required-segment rule notices only what is <em>missing</em>, so a
    /// misspelt <c>PIDD</c> parsed, validated and reported nothing at all.
    /// <para>
    /// Three conditions, and the third is not tidiness. IHE's PCIM profiles place <c>PRT</c>, importing its
    /// definition from an edition later than v2.6, and both of their published reference messages carry it — so
    /// without standing down where a profile names the segment, this rule would report the publishers' own
    /// conformant messages. That is the same precedence the value-set, structure-code and length rules take.
    /// </para>
    /// <para>
    /// With no profile applied the same message <em>is</em> reported, and that is the honest answer rather than
    /// an oversight: base v2.6 genuinely does not define <c>PRT</c>, and a reader validating against base v2.6
    /// is entitled to know the message reaches past it.
    /// </para>
    /// <para>
    /// A <b>Warning</b> — see <see cref="ValidationRules.SegmentUnknown"/> for why the standard's wording does
    /// not support an Error.
    /// </para>
    /// </remarks>
    internal static void ValidateSegmentIds(
        ParsedMessage msg, Hl7Definitions tables, Hl7Version version, Func<string, bool> segmentProfiled, List<ValidationResult> results)
    {
        if (!tables.HasEdition(version))
        {
            return;
        }

        Dictionary<string, int> occurrences = [];

        foreach ((string id, string[] _) in msg.OrderedSegments)
        {
            occurrences[id] = occurrences.GetValueOrDefault(id) + 1;
            if (id.StartsWith(Hl7Segments.LocalPrefix, StringComparison.OrdinalIgnoreCase)
                || tables.IsStandardSegment(version, id)
                || segmentProfiled(id))
            {
                continue;
            }

            results.Add(new ValidationResult(
                msg.Index, Severity.Warning, ValidationRules.SegmentUnknown, id, occurrences[id], null,
                $"{id} is not a segment HL7 {version.WireValue()} defines, and is outside the 'Z' range "
                + "reserved for locally defined segments."));
        }
    }

    /// <summary>
    /// Reports any field longer than the maximum its segment's attribute table states, for the target's version.
    /// </summary>
    /// <remarks>
    /// Generalised from the MSH-10 check this began as, and **the version is the whole reason it works now**.
    /// The first attempt read v2.5.1's tables under a v2.6 target and reported eight of the IHE publishers' own
    /// reference messages: <c>OBX-2</c> is two characters in v2.5.1 and three in v2.6. Reading
    /// <see cref="Hl7Standard.Version"/>'s own tables is what makes the rule sound rather than merely available.
    /// The rule's original case survives by construction rather than coincidence — MSH-10's limit comes from the
    /// table, which is 20 under v2.5.1 and 199 under v2.6, so the old hard-coded 20 was over-reporting on the
    /// default target.
    /// <para>
    /// <b>Silence wherever the standard is silent.</b> A segment the tables do not define (a Z-segment), a
    /// position beyond the table, and a field whose table states no maximum are all skipped rather than judged.
    /// </para>
    /// <para>
    /// <b>Each repetition is measured on its own.</b> HL7 states a maximum per field, and a repeating field's
    /// repetitions are alternatives rather than one long value, so a field repeating within its limit is not
    /// reported for the sum of its parts.
    /// </para>
    /// <para>
    /// A <b>Warning</b>, which is what this rule has always been: over-length is a real defect but receivers
    /// routinely accept it, so the severity is inherited rather than newly chosen.
    /// </para>
    /// </remarks>
    internal static void ValidateFieldLengths(ParsedMessage msg, Hl7Definitions tables, Hl7Version version, List<ValidationResult> results)
    {
        foreach ((string id, int occurrence, string[] fields, int position) in EveryField(msg))
        {
            // The pattern is tested alone and `max` read inside its body, for the reason stated in
            // ValidateFieldRepetitions.
            if (tables.Field(version, id, position)?.MaxLength is int max)
            {
                foreach (string repetition in fields[position].Split(msg.Encoding.Repetition))
                {
                    if (repetition.Length > max)
                    {
                        results.Add(new ValidationResult(
                            msg.Index, Severity.Warning, ValidationRules.FieldLength, id, occurrence, position,
                            $"{id}.{position} length {repetition.Length} exceeds {max}."));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Every field position of every segment, in document order, with which occurrence of its own id the segment
    /// is — the walk the three field-reading rules share.
    /// </summary>
    /// <remarks>
    /// Position 0, the segment id, is never yielded. Counted here rather than in each rule so the three cannot
    /// number one segment differently, the same reason the validator derives its own occurrences once.
    /// </remarks>
    private static IEnumerable<(string Id, int Occurrence, string[] Fields, int Position)> EveryField(ParsedMessage msg)
    {
        Dictionary<string, int> occurrences = [];
        foreach ((string id, string[] fields) in msg.OrderedSegments)
        {
            occurrences[id] = occurrences.GetValueOrDefault(id) + 1;
            for (int position = 1; position < fields.Length; position++)
            {
                yield return (id, occurrences[id], fields, position);
            }
        }
    }

    #endregion

    #region Public Interface

    #endregion
}
