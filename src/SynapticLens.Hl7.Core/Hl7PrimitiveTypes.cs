using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// The lexical form of the HL7 primitive data types this build judges, keyed by the base type name stated for a
/// field, component or subcomponent.
/// </summary>
/// <remarks>
/// <b>Three closed allow-lists, deliberately short and deliberately separate</b>, because which types are worth
/// judging depends on what else has already judged them, and on which instrument judges them correctly.
/// <see cref="IsMalformed"/> covers <c>NM</c> and <c>SI</c>, and is what the conformance-profile rule calls.
/// <see cref="IsMalformedTimestamp"/> covers <c>DTM</c> and <c>DT</c>, and is called only at base scope: under a
/// profile those are already reported as <c>Profile-ConstraintViolated</c>, from the <c>format</c> constraint
/// every embedded profile states on its own date definitions. Folding the two together would make the profile
/// rule report one malformed date twice; see the second method for the full reasoning.
/// <para>
/// Judged by neither, in both cases for the same reasons: <c>ID</c> and <c>IS</c> are table-coded, which is the
/// value set bindings' claim to make; <c>ST</c>, <c>TX</c> and <c>FT</c> are free text with no form to check;
/// and <c>GTS</c> has a grammar of its own that nothing here has sourced. <c>TM</c> has a third method of its
/// own, <see cref="IsMalformedTime"/>, because the parser the dates use would read a time as a year.
/// </para>
/// <para>
/// Keying on the <em>name</em> rather than on "a definition with no components" is what makes the list closed.
/// The profiles record two placeholders — <c>-</c> and <c>var</c> — as component-less definitions, so a
/// structural test would take both for primitives and judge every value carried under them.
/// </para>
/// <para>
/// Form only, never length. <c>SI</c>'s four-character maximum is a length claim and <c>Field-Length</c> owns
/// those; keeping one claim per rule is what lets a finding name a single defect.
/// </para>
/// </remarks>
public static partial class Hl7PrimitiveTypes
{
    #region Non-Public Data Members

    /// <summary>
    /// HL7's explicit-null convention: two double quotes, meaning the value is to be deleted rather than stated.
    /// </summary>
    private const string ExplicitNull = "\"\"";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A number: an optional sign, then digits carrying at most one decimal point.
    /// </summary>
    [GeneratedRegex(@"^[+-]?(\d+(\.\d*)?|\.\d+)$")]
    private static partial Regex Number();

    /// <summary>
    /// A sequence id: a non-negative integer, so digits with no decimal point and no negative sign.
    /// </summary>
    [GeneratedRegex(@"^\+?\d+$")]
    private static partial Regex SequenceId();

    /// <summary>
    /// A time of day: <c>HH[MM[SS[.S…]]]</c> with an optional <c>±ZZZZ</c> offset, ranges enforced.
    /// </summary>
    /// <remarks>
    /// The ranges are the reason this is a pattern rather than a length check: <c>2430</c>, <c>1260</c> and
    /// <c>143061</c> are all correctly shaped and none of them is a time. Precision steps in whole units, so an
    /// odd digit count below the hour is rejected rather than truncated.
    /// </remarks>
    [GeneratedRegex(@"^([01]\d|2[0-3])([0-5]\d([0-5]\d(\.\d{1,4})?)?)?([+-]\d{4})?$")]
    private static partial Regex TimeOfDay();

    /// <summary>
    /// Whether the value says nothing to judge — absent, or HL7's explicit null asking for a deletion.
    /// </summary>
    /// <remarks>
    /// <c>NotNullWhen(false)</c> is what carries the null-flow analysis across the extraction: without it each
    /// caller's <c>switch</c> sees a <c>string?</c> again and the nullable warnings return as build errors.
    /// </remarks>
    private static bool IsUnstated([NotNullWhen(false)] string? value)
        => string.IsNullOrEmpty(value) || string.Equals(value, ExplicitNull, StringComparison.Ordinal);

    #endregion

    #region Public Interface

    /// <summary>
    /// Whether the value is positively not of the named type — false for every type this does not judge, so a
    /// caller can only ever report a judgement that was actually made.
    /// </summary>
    /// <param name="baseType">The base HL7 type name a profile states, e.g. <c>NM</c>.</param>
    /// <param name="value">The value as the message carries it, already split to its own level.</param>
    /// <returns>True only where the type is judged and the value does not have its form.</returns>
    public static bool IsMalformed(string? baseType, string? value)
    {
        if (IsUnstated(value))
        {
            return false;
        }

        return baseType switch
        {
            "NM" => !Number().IsMatch(value),
            "SI" => !SequenceId().IsMatch(value),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the value is positively not the date or datetime the named type calls for.
    /// </summary>
    /// <remarks>
    /// <b>Separate from <see cref="IsMalformed"/> on purpose, and merging the two would be a regression.</b> That
    /// method's only production caller is the conformance-profile rule, and every embedded profile states a
    /// <c>format</c> constraint on its own <c>DTM</c>, <c>DT</c> and <c>TM</c> definitions — already reported as
    /// <c>Profile-ConstraintViolated</c>. Teaching the shared method about dates would make the profile rule
    /// report one malformed date twice. The types a caller wants judged differ by caller, so the callers pick.
    /// <para>
    /// Judged with <see cref="Hl7Parser.ParseTs"/> rather than a pattern, which makes this the <em>stronger</em>
    /// claim — that the value names a real instant, so <c>19850230</c> fails on a February that has no 30th —
    /// and matches what <c>TS-DataType</c> has always asserted for <c>MSH-7</c>.
    /// </para>
    /// <para>
    /// <b><c>TM</c> is not judged here, and must not be.</b> <see cref="Hl7Parser.ParseTs"/> reads a time of
    /// <c>1430</c> as the <em>year</em> 1430 — accepting nonsense and rejecting valid times — so the time of day
    /// has its own matcher in <see cref="IsMalformedTime"/>. Adding a <c>TM</c> arm to this switch would undo
    /// that.
    /// </para>
    /// <para>
    /// <c>DT</c> is judged by the same parser, which accepts a value carrying a time as well as a date. That
    /// under-reports rather than over-reports, which is the direction to err.
    /// </para>
    /// </remarks>
    /// <param name="baseType">The base HL7 type name the standard states, e.g. <c>DTM</c>.</param>
    /// <param name="value">The value as the message carries it, already split to its own level.</param>
    /// <returns>True only where the type is judged and the value is not a real date or instant.</returns>
    public static bool IsMalformedTimestamp(string? baseType, string? value)
    {
        if (IsUnstated(value))
        {
            return false;
        }

        return baseType switch
        {
            "DTM" or "DT" => Hl7Parser.ParseTs(value) is null,
            _ => false,
        };
    }

    /// <summary>
    /// Whether the value is positively not the time of day the named type calls for.
    /// </summary>
    /// <remarks>
    /// <b>A third entry point rather than an arm on <see cref="IsMalformedTimestamp"/>, and the separation is
    /// the point.</b> That method judges with <see cref="Hl7Parser.ParseTs"/>, which reads a time of
    /// <c>1430</c> as the <em>year</em> 1430 — so a <c>TM</c> routed through it would be accepted for the wrong
    /// reason and a time carrying seconds rejected for none. Keeping the two apart is what stops anyone
    /// reaching for the nearer-looking of them.
    /// <para>
    /// Reach is narrow and worth knowing before extending it: of v2.6's three <c>TM</c> fields, two are
    /// Materials Management and the two <c>TM</c> components belong to <c>VH</c>, reachable only from
    /// <c>LDP-10</c>. <c>TQ1-4</c> (Explicit Time) is the one a message this build handles can carry.
    /// </para>
    /// </remarks>
    /// <param name="baseType">The base HL7 type name the standard states, e.g. <c>TM</c>.</param>
    /// <param name="value">The value as the message carries it, already split to its own level.</param>
    /// <returns>True only where the type is judged and the value is not a real time of day.</returns>
    public static bool IsMalformedTime(string? baseType, string? value)
    {
        if (IsUnstated(value))
        {
            return false;
        }

        return baseType switch
        {
            "TM" => !TimeOfDay().IsMatch(value),
            _ => false,
        };
    }

    #endregion
}
