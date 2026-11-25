using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Evaluates the assertions and predicate conditions a conformance profile states, against the values a message
/// actually carries.
/// </summary>
/// <remarks>
/// The publisher writes an assertion as a small tree over three tests and three combinators, addressing values by
/// a path such as <c>15[1]</c>, <c>21[*].3[1]</c> or <c>.</c>. Two details decide what a constraint means and are
/// easy to invert silently, so both are named here rather than left to the reader:
/// <list type="bullet">
/// <item>
/// <description>
/// <c>AtLeastOnce</c> makes a test existential over the values a path selects; without it the test is universal.
/// On a repeating field these are different claims, not a nuance.
/// </description>
/// </item>
/// <item>
/// <description>
/// A path the message does not value is judged by the constraint's own not-present behaviour rather than by
/// failing. Almost every one of these says pass, which is what keeps a constraint on a field's <em>contents</em>
/// from also reporting the field's <em>absence</em> — that being the usage rules' job.
/// </description>
/// </item>
/// </list>
/// </remarks>
public static class IheConstraintEvaluator
{
    #region Non-Public Data Members

    private const string SelfPath = ".";

    // MSH-1 and MSH-2 carry the separators themselves, so they are the two fields in HL7 that must not be parsed
    // with them: splitting MSH-2 by the repetition character it declares would leave '^' where '^~\&' was.
    private const int LastSelfDescribingMshField = 2;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// One path step, e.g. <c>21[*]</c> — the 1-based position and whether every occurrence is meant rather than
    /// only the first.
    /// </summary>
    private static (int Position, bool EveryOccurrence) ParseStep(string step)
    {
        int bracket = step.IndexOf('[', StringComparison.Ordinal);
        string digits = bracket < 0 ? step : step[..bracket];
        bool every = bracket >= 0 && step.Contains('*', StringComparison.Ordinal);

        return (int.TryParse(digits, out int position) ? position : 0, every);
    }

    /// <summary>
    /// The separator that divides one level of the message's hierarchy from the next, so a path steps down
    /// through repetitions, components and subcomponents using the message's own encoding characters.
    /// </summary>
    private static char SeparatorAt(int level, EncodingChars encoding)
        => level switch
        {
            0 => encoding.Repetition,
            1 => encoding.Component,
            _ => encoding.Subcomponent,
        };

    /// <summary>
    /// Splits each value one level further, keeping every occurrence or only the first as the step asks.
    /// </summary>
    private static List<string> Descend(
        IEnumerable<string> values, int position, bool everyOccurrence, int level, EncodingChars encoding)
    {
        List<string> next = [];
        foreach (string value in values)
        {
            string[] parts = value.Split(SeparatorAt(level, encoding));

            // Level 0 selects repetitions of a value already chosen by position, so the position has been applied
            // by the caller; deeper levels select the component or subcomponent at the position.
            if (level == 0)
            {
                next.AddRange(everyOccurrence ? parts : [parts[0]]);
                continue;
            }

            if (position - 1 < parts.Length)
            {
                next.Add(parts[position - 1]);
            }
        }

        return next;
    }

    private static bool Matches(IheAssertion assertion, string value)
        => assertion.Kind == IheAssertionKind.Format
            ? assertion.Pattern!.IsMatch(value)
            : assertion.Values!.Contains(value);

    /// <summary>
    /// Whether one leaf test holds over the values its path selected.
    /// </summary>
    private static bool Test(IheAssertion assertion, List<string> selected)
    {
        List<string> valued = [.. selected.Where(v => !string.IsNullOrEmpty(v))];
        if (valued.Count == 0)
        {
            return assertion.PassWhenNotPresent;
        }

        return assertion.AtLeastOnce
            ? valued.Any(v => Matches(assertion, v))
            : valued.All(v => Matches(assertion, v));
    }

    private static bool Holds(
        IheAssertion assertion, Func<string, List<string>> select)
        => assertion.Kind switch
        {
            IheAssertionKind.And => assertion.Operands.All(o => Holds(o, select)),
            IheAssertionKind.Or => assertion.Operands.Any(o => Holds(o, select)),
            IheAssertionKind.Not => !Holds(assertion.Operands[0], select),
            _ => Test(assertion, select(assertion.Path!)),
        };

    #endregion

    #region Public Interface

    /// <summary>
    /// Whether an assertion stated on a segment holds. Its paths are rooted at the segment's fields, so the first
    /// step names a field position and any further step steps into that field's components.
    /// </summary>
    /// <param name="assertion">The assertion or predicate condition to evaluate.</param>
    /// <param name="segment">The segment id, which decides whether MSH's self-describing fields apply.</param>
    /// <param name="fields">The segment occurrence, where index N is field N as the parser lays it out.</param>
    /// <param name="encoding">The message's own separators, so values split as it wrote them.</param>
    /// <returns>True when the segment satisfies the assertion.</returns>
    public static bool HoldsForSegment(
        IheAssertion assertion, string segment, IReadOnlyList<string> fields, EncodingChars encoding)
        => Holds(assertion, path => SelectInSegment(path, segment, fields, encoding));

    /// <summary>
    /// Whether an assertion stated on a data type holds for one value of that type. Its paths are rooted at the
    /// value, so <c>.</c> names the value itself and a numbered step names one of its components.
    /// </summary>
    /// <param name="assertion">The assertion or predicate condition to evaluate.</param>
    /// <param name="value">One occurrence of the field or component the data type governs.</param>
    /// <param name="encoding">The message's own separators, so values split as it wrote them.</param>
    /// <returns>True when the value satisfies the assertion.</returns>
    public static bool HoldsForValue(IheAssertion assertion, string value, EncodingChars encoding)
        => Holds(assertion, path => SelectInValue(path, value, encoding));

    /// <summary>
    /// Every element the assertion names, so a value set bound to any of them can tell that a constraint already
    /// governs it.
    /// </summary>
    /// <remarks>
    /// Every leaf, not the first: a constraint may test several elements at once — the profile identifier
    /// constraint tests both the universal id and its type — and treating it as governing only the first would
    /// leave the others reported twice.
    /// </remarks>
    /// <param name="assertion">The assertion to look into.</param>
    /// <returns>
    /// Each leaf's 1-based field position and, where its path reaches into the field, the component. A leaf whose
    /// path names no numbered position, as the self path at data type scope does not, yields nulls.
    /// </returns>
    public static IEnumerable<(int? Field, int? Component)> Targets(IheAssertion assertion)
    {
        if (assertion.Path is null)
        {
            return assertion.Operands.SelectMany(Targets);
        }

        string[] steps = assertion.Path.Split('.');
        (int field, _) = ParseStep(steps[0]);
        (int component, _) = steps.Length > 1 ? ParseStep(steps[1]) : (0, false);

        return [(field > 0 ? field : null, component > 0 ? component : null)];
    }

    /// <summary>
    /// The field position the assertion's first leaf names, so a finding can point at it.
    /// </summary>
    /// <param name="assertion">The assertion to look into.</param>
    /// <returns>The 1-based field position, or null.</returns>
    public static int? FieldPosition(IheAssertion assertion)
        => Targets(assertion).FirstOrDefault(t => t.Field is not null).Field;

    /// <summary>
    /// The values a segment-rooted path selects.
    /// </summary>
    /// <param name="path">The path as the profile writes it, e.g. <c>21[*].3[1]</c>.</param>
    /// <param name="segment">The segment id, which decides whether MSH's self-describing fields apply.</param>
    /// <param name="fields">The segment occurrence, where index N is field N.</param>
    /// <param name="encoding">The message's own separators.</param>
    /// <returns>Every value the path names, which may be none.</returns>
    public static List<string> SelectInSegment(
        string path, string segment, IReadOnlyList<string> fields, EncodingChars encoding)
    {
        string[] steps = path.Split('.');
        (int position, bool everyOccurrence) = ParseStep(steps[0]);
        if (position <= 0 || position >= fields.Count)
        {
            return [];
        }

        // The separator-bearing fields are taken as written; anything else would decode them with themselves.
        if (string.Equals(segment, Hl7Segments.Msh, StringComparison.Ordinal)
            && position <= LastSelfDescribingMshField)
        {
            return [fields[position]];
        }

        List<string> current = Descend([fields[position]], position, everyOccurrence, level: 0, encoding);
        for (int i = 1; i < steps.Length; i++)
        {
            (int deeper, bool every) = ParseStep(steps[i]);
            current = deeper <= 0 ? [] : Descend(current, deeper, every, level: i, encoding);
        }

        return current;
    }

    /// <summary>
    /// The values a path rooted at one value selects.
    /// </summary>
    /// <param name="path">The path as the profile writes it — <c>.</c> for the value itself, or e.g. <c>4[1]</c>.</param>
    /// <param name="value">The value the data type governs.</param>
    /// <param name="encoding">The message's own separators.</param>
    /// <returns>Every value the path names, which may be none.</returns>
    public static List<string> SelectInValue(string path, string value, EncodingChars encoding)
    {
        if (string.Equals(path, SelfPath, StringComparison.Ordinal))
        {
            return [value];
        }

        // A data type's own paths start at its components, one level below where a segment's paths start.
        string[] steps = path.Split('.');
        List<string> current = [value];
        for (int i = 0; i < steps.Length; i++)
        {
            (int position, bool every) = ParseStep(steps[i]);
            current = position <= 0 ? [] : Descend(current, position, every, level: i + 1, encoding);
        }

        return current;
    }

    #endregion
}
