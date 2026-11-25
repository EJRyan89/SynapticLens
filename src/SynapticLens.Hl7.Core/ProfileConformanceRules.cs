using SynapticLens.Hl7.Core.Models;
using static SynapticLens.Hl7.Core.IheMessageProfile;
using static SynapticLens.Hl7.Core.SegmentFields;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// The claims a published conformance profile makes about a segment and its fields — usage, value sets, and the
/// constraints it states — once structure resolution has decided which of its definitions governs the segment.
/// </summary>
/// <remarks>
/// Everything before that point stays with <see cref="Hl7Validator"/>: which profile a message is judged against,
/// whether its structure could be resolved and so which of <see cref="ValidateByPosition"/> and
/// <see cref="ValidateByName"/> runs, and how findings are merged and attributed when several profiles apply. Each
/// of those is precedence between claims rather than a claim, and scattering it is how a finding gets reported
/// twice.
/// <para>
/// Two answers also arrive from the validator: whether a field's value is pinned by a stronger rule, in which case
/// its value set stands down, and whether a field's format is judged elsewhere, which is passed on to
/// <see cref="ProfileDatatypeRules"/>.
/// </para>
/// </remarks>
internal static class ProfileConformanceRules
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Checks each segment against the definition governing the group it actually appears in. Supersedes — rather
    /// than supplements — the name-keyed checks, so a defect is reported once.
    /// </summary>
    internal static void ValidateByPosition(
        ParsedMessage msg, IheMessageProfile profile, IReadOnlyList<IheSegmentPlacement> placements,
        int[] occurrences, Func<string, int, bool> valuePinnedElsewhere, Func<string, int, bool> formatJudgedElsewhere,
        List<ValidationResult> results)
    {
        for (int i = 0; i < placements.Count; i++)
        {
            (string segment, string[] fields) = msg.OrderedSegments[i];
            IheSegmentPlacement placement = placements[i];
            int occurrence = occurrences[i];

            // Unsupported *here* — the same name may be perfectly legitimate in another group, which is the whole
            // reason for resolving position. Its fields are not then listed, as that buries the one useful finding.
            if (string.Equals(placement.Usage, NotSupportedUsage, StringComparison.Ordinal))
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileSegmentNotSupported,
                    segment, occurrence, null,
                    $"Segment {segment} is not supported at this position by the {profile.MessageType} profile."));
                continue;
            }

            if (profile.DefinitionFieldUsage.TryGetValue(placement.SegmentRef, out IReadOnlyList<IheFieldUsage>? usage))
            {
                ValidateFieldUsage(
                    msg, segment, occurrence, fields,
                    ResolveUsage(usage, ListFor(profile.DefinitionPredicates, placement.SegmentRef), segment, fields, msg.Encoding),
                    results);
                ProfileDatatypeRules.Validate(
                    msg, profile, segment, occurrence, fields, usage,
                    ListFor(profile.DefinitionConstraints, placement.SegmentRef), formatJudgedElsewhere, results);
            }

            ValidateConstraints(
                msg, segment, occurrence, fields, ListFor(profile.DefinitionConstraints, placement.SegmentRef), results);

            if (profile.DefinitionValueSetBindings.TryGetValue(placement.SegmentRef, out IReadOnlyList<IheValueSetBinding>? bound))
            {
                ValidateValueSets(msg, segment, occurrence, fields, bound, valuePinnedElsewhere, results);
            }
        }
    }

    /// <summary>
    /// The fallback when a message cannot be matched against the published structure: only claims that hold
    /// wherever the segment sits. Fewer findings than the positional path, never invented ones.
    /// </summary>
    internal static void ValidateByName(
        ParsedMessage msg, IheMessageProfile profile, Func<string, int, bool> valuePinnedElsewhere,
        Func<string, int, bool> formatJudgedElsewhere, List<ValidationResult> results)
    {
        foreach (string segment in profile.NotSupportedSegments.Where(msg.Segments.ContainsKey).Order(StringComparer.Ordinal))
        {
            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileSegmentNotSupported, segment, null, null,
                $"Segment {segment} is not supported by the {profile.MessageType} profile and must not be present."));
        }

        foreach ((string segment, IReadOnlyList<IheFieldUsage> usage) in profile.FieldUsage)
        {
            // A segment that should not be present at all is reported once, as a segment. Going on to list the
            // fields *it* requires would bury that one useful finding under consequences of it.
            if (profile.NotSupportedSegments.Contains(segment)
                || !msg.Segments.TryGetValue(segment, out List<string[]>? occurrences))
            {
                continue;
            }

            for (int i = 0; i < occurrences.Count; i++)
            {
                string[] fields = occurrences[i];
                ValidateFieldUsage(
                    msg, segment, i + 1, fields,
                    ResolveUsage(usage, ListFor(profile.Predicates, segment), segment, fields, msg.Encoding),
                    results);
                ProfileDatatypeRules.Validate(
                    msg, profile, segment, i + 1, fields, usage, ListFor(profile.Constraints, segment),
                    formatJudgedElsewhere, results);
                ValidateConstraints(msg, segment, i + 1, fields, ListFor(profile.Constraints, segment), results);
            }
        }

        foreach ((string segment, IReadOnlyList<IheValueSetBinding> bound) in profile.ValueSetBindings)
        {
            if (profile.NotSupportedSegments.Contains(segment)
                || !msg.Segments.TryGetValue(segment, out List<string[]>? occurrences))
            {
                continue;
            }

            for (int i = 0; i < occurrences.Count; i++)
            {
                ValidateValueSets(msg, segment, i + 1, occurrences[i], bound, valuePinnedElsewhere, results);
            }
        }
    }

    /// <summary>
    /// Field usage with every conditional usage resolved: the profile states some usages as a predicate over the
    /// message's own content, and the resolved answer is enforced exactly as a stated one would be. A field left
    /// marked <c>C</c> — conditional with no predicate to decide it — is not something we can judge, so it is
    /// carried through unchanged rather than guessed at.
    /// </summary>
    internal static IReadOnlyList<IheFieldUsage> ResolveUsage(
        IReadOnlyList<IheFieldUsage> usage, IReadOnlyList<IhePredicate> predicates, string segment, string[] fields,
        EncodingChars encoding)
    {
        if (predicates.Count == 0)
        {
            return usage;
        }

        Dictionary<int, string> resolved = predicates.ToDictionary(
            p => p.Target,
            p => IheConstraintEvaluator.HoldsForSegment(p.Condition, segment, fields, encoding) ? p.TrueUsage : p.FalseUsage);

        return [.. usage.Select(f => resolved.TryGetValue(f.Position, out string? decided) ? f with { Usage = decided } : f)];
    }

    /// <summary>
    /// Checks coded fields against the value sets the profile binds them to. Only the profile's <em>required</em>
    /// bindings reach here — suggested ones and those its library marks not-to-validate are dropped at import.
    /// </summary>
    /// <remarks>
    /// <b>Every repetition is judged on its own, and that is the publisher's own target rather than a choice
    /// made here</b>: NIST writes a binding's target as <c>18[*]</c>, meaning every occurrence. It is also what
    /// keeps a conformant message clean — MSH-18 repeats, so a message declaring <c>ASCII~8859/1</c> read as one
    /// value is a code no set contains. Data type scope already reads this way
    /// (<see cref="ProfileDatatypeRules"/>), so the two scopes agree about what a repeating field is.
    /// </remarks>
    private static void ValidateValueSets(
        ParsedMessage msg, string segment, int occurrence, string[] fields,
        IReadOnlyList<IheValueSetBinding> bound, Func<string, int, bool> valuePinnedElsewhere,
        List<ValidationResult> results)
    {
        foreach (IheValueSetBinding binding in bound)
        {
            // A field already pinned to a literal value — by the framework text or by the profile's own
            // constraints — is checked there instead: either rule is strictly narrower than the value set, so
            // running both would report one defect twice. Which fields those are is the validator's to say.
            if (valuePinnedElsewhere(segment, binding.Position))
            {
                continue;
            }

            foreach (string repetition in FieldAt(fields, binding.Position).Split(msg.Encoding.Repetition))
            {
                string code = binding.Component is null
                    ? repetition
                    : ComponentOf(repetition, binding.Component.Value, msg.Encoding);

                if (string.IsNullOrEmpty(code) || binding.Codes.Contains(code))
                {
                    continue;
                }

                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileCodeNotInValueSet, segment, occurrence, binding.Position,
                    $"{segment}.{binding.Position} is '{code}', which is not in value set {binding.ValueSet}."));
            }
        }
    }

    /// <summary>
    /// Reports the constraints a profile states on a segment that this occurrence breaches. The finding carries
    /// the publisher's own description, so it quotes the profile rather than paraphrasing it.
    /// </summary>
    private static void ValidateConstraints(
        ParsedMessage msg, string segment, int occurrence, string[] fields,
        IReadOnlyList<IheConstraint> constraints, List<ValidationResult> results)
    {
        foreach (IheConstraint constraint in constraints)
        {
            if (IheConstraintEvaluator.HoldsForSegment(constraint.Assertion, segment, fields, msg.Encoding))
            {
                continue;
            }

            results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileConstraintViolated,
                segment, occurrence, IheConstraintEvaluator.FieldPosition(constraint.Assertion),
                constraint.Description));
        }
    }

    private static void ValidateFieldUsage(
        ParsedMessage msg, string segment, int occurrence, string[] fields, IReadOnlyList<IheFieldUsage> usage,
        List<ValidationResult> results)
    {
        foreach (IheFieldUsage field in usage)
        {
            string value = field.Position < fields.Length ? fields[field.Position] : string.Empty;
            bool present = !string.IsNullOrEmpty(value);

            if (string.Equals(field.Usage, RequiredUsage, StringComparison.Ordinal) && !present)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileFieldRequired, segment, occurrence, field.Position,
                    $"{segment}.{field.Position} is required by the profile but is missing or empty."));
            }
            else if (string.Equals(field.Usage, NotSupportedUsage, StringComparison.Ordinal) && present)
            {
                results.Add(new ValidationResult(msg.Index, Severity.Error, ValidationRules.ProfileFieldNotSupported, segment, occurrence, field.Position,
                    $"{segment}.{field.Position} is not supported by the profile and must not be valued."));
            }
        }
    }

    #endregion

    #region Public Interface

    #endregion
}
