using SynapticLens.Hl7.Core.Models;
using static SynapticLens.Hl7.Core.IheMessageProfile;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// The rules that walk a valued field down through the data type definitions a profile states: the lexical form
/// of each type, the constraints and value sets stated on it, and the usage of each component it defines.
/// </summary>
/// <remarks>
/// Every rule here reports; none decides whether it runs, or stands down for a rule elsewhere. Where another rule
/// already owns a value's format, <see cref="Hl7Validator"/> says so through the <c>formatJudgedElsewhere</c>
/// argument, so the precedence between rule families is decided in one place.
/// </remarks>
internal static class ProfileDatatypeRules
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Checks each valued field against the definition of the data type governing it — the component usage that
    /// definition states, and any constraint stated on the type itself. An unvalued field is left alone: its
    /// absence is the field usage rule's claim to make, and listing the components it would have needed buries
    /// that one finding under consequences of it.
    /// </summary>
    /// <remarks>
    /// <paramref name="formatJudgedElsewhere"/> says whether a rule outside this family already judges the
    /// format of a segment's field, in which case the profile's format constraints on it stand down rather than
    /// report the same defect a second time.
    /// </remarks>
    internal static void Validate(
        ParsedMessage msg, IheMessageProfile profile, string segment, int occurrence, string[] fields,
        IReadOnlyList<IheFieldUsage> usage, IReadOnlyList<IheConstraint> segmentConstraints,
        Func<string, int, bool> formatJudgedElsewhere, List<ValidationResult> results)
    {
        foreach (IheFieldUsage field in usage)
        {
            if (field.Datatype is null || field.Position >= fields.Length || string.IsNullOrEmpty(fields[field.Position]))
            {
                continue;
            }

            foreach (string repetition in fields[field.Position].Split(msg.Encoding.Repetition))
            {
                ValidateAgainstDatatype(
                    msg, profile, segment, occurrence, $"{segment}.{field.Position}", field.Position,
                    field.Datatype, repetition, segmentConstraints, msg.Encoding.Component, field.Components,
                    formatJudgedElsewhere, results);
            }
        }
    }

    /// <summary>
    /// The separator one level below the given one, or null where the standard defines no further level: HL7
    /// nests field, component, subcomponent and stops, so the descent is bounded by the standard rather than by
    /// an arbitrary limit.
    /// </summary>
    private static char? Below(char separator, EncodingChars encoding)
        => separator == encoding.Component ? encoding.Subcomponent : null;

    /// <summary>
    /// One value against the data type definition governing it, descending into the elements one level down.
    /// </summary>
    /// <remarks>
    /// <paramref name="childSeparator"/> is what makes the descent read the right level, and it is not
    /// cosmetic: splitting a component on the <em>component</em> separator yields the component back whole, so
    /// every element below the first is empty and every rule stated about one silently matches nothing. The
    /// deepest bindings the profiles state — <c>HD.3</c> reached through <c>PID-3</c>'s <c>CX.4</c>, and the
    /// <c>DTM</c> format constraints reached through <c>TQ</c> — never fired at all while this was one
    /// separator for every level. A null means the value is a leaf: HL7 has no fourth level to descend to.
    /// </remarks>
    private static void ValidateAgainstDatatype(
        ParsedMessage msg, IheMessageProfile profile, string segment, int occurrence, string label, int position,
        string datatypeId, string value, IReadOnlyList<IheConstraint> segmentConstraints, char? childSeparator,
        IReadOnlyList<IheComponentUsage>? fieldComponents, Func<string, int, bool> formatJudgedElsewhere,
        List<ValidationResult> results)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        // MSH-7 is the one field a hand-sourced rule already judges, and it judges the stronger claim: whether the
        // value is a real instant, not merely whether it is shaped like one. Running the profile's format
        // constraint as well would report one malformed timestamp twice. Which fields those are is the
        // validator's decision; it is asked at every depth, since the position is the field's all the way down.
        if (!formatJudgedElsewhere(segment, position))
        {
            foreach (IheConstraint constraint in ListFor(profile.DatatypeConstraints, datatypeId))
            {
                if (!IheConstraintEvaluator.HoldsForValue(constraint.Assertion, value, msg.Encoding))
                {
                    results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileConstraintViolated,
                        segment, occurrence, position, $"{label}: {constraint.Description}"));
                }
            }
        }

        // A profile may state component usage on the field rather than in a data type library, and IHE's ITI
        // profiles publish no library at all. A field's own components therefore stand in, and win where both
        // exist: they are the narrower statement about that field. The name the lexical check needs comes from
        // the library where it defines the type, and from the id otherwise — which in that format is itself the
        // base HL7 type name.
        IheDatatype? datatype = profile.Datatypes.GetValueOrDefault(datatypeId);
        if (fieldComponents is not null)
        {
            datatype = new IheDatatype(datatype?.Name ?? datatypeId, fieldComponents);
        }

        if (datatype is null)
        {
            return;
        }

        // The lexical form of the type the profile states. Judged here rather than beside the field usage rules
        // because this is the one place that knows the definition governing a value at any of the three depths.
        if (Hl7PrimitiveTypes.IsMalformed(datatype.Name, value))
        {
            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileDataType,
                segment, occurrence, position, $"{label} is '{value}', which is not a valid {datatype.Name}."));
        }

        if (datatype.Components.Count == 0 || childSeparator is null)
        {
            return;
        }

        string[] components = value.Split(childSeparator.Value);

        foreach (IheValueSetBinding binding in ListFor(profile.DatatypeValueSetBindings, datatypeId))
        {
            // A component a constraint already pins is checked there instead, the value set being the weaker of
            // two overlapping rules. The constraint may be stated on the data type itself, or on the segment
            // reaching into the field — the same element named two ways, and the second is the one a check
            // written only against the data type would miss.
            if (PinnedAtDatatypeScope(ListFor(profile.DatatypeConstraints, datatypeId), binding.Position)
                || PinnedAtSegmentScope(segmentConstraints, position, binding.Position))
            {
                continue;
            }

            string part = binding.Position - 1 < components.Length ? components[binding.Position - 1] : string.Empty;
            string code = binding.Component is null ? part : part.Split(msg.Encoding.Subcomponent)[0];

            if (string.IsNullOrEmpty(code) || binding.Codes.Contains(code))
            {
                continue;
            }

            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileCodeNotInValueSet,
                segment, occurrence, position,
                $"{label}.{binding.Position} is '{code}', which is not in value set {binding.ValueSet}."));
        }

        foreach (IheComponentUsage component in ResolveComponents(datatype, ListFor(profile.DatatypePredicates, datatypeId), value, msg.Encoding))
        {
            string part = component.Position - 1 < components.Length ? components[component.Position - 1] : string.Empty;
            bool present = !string.IsNullOrEmpty(part);
            string componentLabel = $"{label}.{component.Position}";

            if (string.Equals(component.Usage, RequiredUsage, StringComparison.Ordinal) && !present)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileFieldRequired,
                    segment, occurrence, position, $"{componentLabel} is required by the profile but is missing or empty."));
            }
            else if (string.Equals(component.Usage, NotSupportedUsage, StringComparison.Ordinal) && present)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileFieldNotSupported,
                    segment, occurrence, position, $"{componentLabel} is not supported by the profile and must not be valued."));
            }

            if (component.Datatype is not null && present)
            {
                // No segment constraints below the field: the profile states those against a field and at most
                // one component of it, so nothing at this depth could be pinned by one.
                // No field-level components below the field: this format states component usage one level deep,
                // and a subcomponent's usage comes from the data type library wherever a profile publishes one.
                ValidateAgainstDatatype(
                    msg, profile, segment, occurrence, componentLabel, position, component.Datatype, part, [],
                    Below(childSeparator.Value, msg.Encoding), null, formatJudgedElsewhere, results);
            }
        }
    }

    /// <summary>
    /// Whether a constraint stated on the data type itself already pins this component.
    /// </summary>
    private static bool PinnedAtDatatypeScope(IReadOnlyList<IheConstraint> constraints, int component)
        => constraints.Any(c => IheConstraintEvaluator.Targets(c.Assertion).Any(t => t.Field == component));

    /// <summary>
    /// Whether a constraint stated on the segment already pins this component of this field.
    /// </summary>
    private static bool PinnedAtSegmentScope(IReadOnlyList<IheConstraint> constraints, int field, int component)
        => constraints.Any(c => IheConstraintEvaluator.Targets(c.Assertion).Any(t => t == (field, component)));

    /// <summary>
    /// Component usage with any conditional usage resolved, the data type analogue of the validator's field
    /// usage resolution.
    /// </summary>
    private static IReadOnlyList<IheComponentUsage> ResolveComponents(
        IheDatatype datatype, IReadOnlyList<IhePredicate> predicates, string value, EncodingChars encoding)
    {
        if (predicates.Count == 0)
        {
            return datatype.Components;
        }

        Dictionary<int, string> resolved = predicates.ToDictionary(
            p => p.Target,
            p => IheConstraintEvaluator.HoldsForValue(p.Condition, value, encoding) ? p.TrueUsage : p.FalseUsage);

        return
        [
            .. datatype.Components.Select(c => resolved.TryGetValue(c.Position, out string? decided) ? c with { Usage = decided } : c),
        ];
    }

    #endregion

    #region Public Interface

    #endregion
}
