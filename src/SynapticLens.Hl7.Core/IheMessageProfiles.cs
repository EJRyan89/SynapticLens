using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// The usage of one field within a segment definition, as the conformance profile states it.
/// </summary>
/// <param name="Position">1-based field position.</param>
/// <param name="Usage">The profile's usage code: <c>R</c>, <c>RE</c>, <c>C</c>, <c>O</c> or <c>X</c>.</param>
/// <param name="Datatype">
/// The data type definition id governing the field's contents, which keys <see cref="IheMessageProfile.Datatypes"/>
/// and the constraints stated at data type scope.
/// </param>
/// <param name="Components">
/// Component usage stated on the field itself, or null where the profile states it on the data type instead.
/// <para>
/// The two publishers differ here, which is why both shapes exist. NIST publishes a data type *library* and
/// refers fields into it, so one definition answers for every field of that type. IHE's ITI profiles publish no
/// library at all and state component usage per field — where the same type can legitimately be constrained two
/// ways in one message, as <c>CX</c> is in a PIX query: the identifier's assigning authority is required in
/// QPD-3 and the domain's id number is not supported in QPD-4. A field's own components therefore win over the
/// library where it has them, because they are the narrower statement about that field.
/// </para>
/// </param>
public sealed record IheFieldUsage(
    int Position, string Usage, string? Datatype, IReadOnlyList<IheComponentUsage>? Components = null);

/// <summary>
/// The usage of one component within a data type definition.
/// </summary>
/// <param name="Position">1-based component position.</param>
/// <param name="Usage">The profile's usage code: <c>R</c>, <c>RE</c>, <c>C</c>, <c>O</c> or <c>X</c>.</param>
/// <param name="Datatype">The data type definition id governing the component, for types built from other types.</param>
public sealed record IheComponentUsage(int Position, string Usage, string? Datatype);

/// <summary>
/// One data type definition as the profile states it. A primitive carries no components, which is recorded as an
/// empty list rather than an absence: constraints are keyed on primitives too.
/// </summary>
/// <param name="Name">The base HL7 data type, e.g. <c>EI</c> for the profile-specific id <c>EI_PCD</c>.</param>
/// <param name="Components">Component usage in position order.</param>
public sealed record IheDatatype(string Name, IReadOnlyList<IheComponentUsage> Components);

/// <summary>
/// The tests a profile's assertions are built from. The publisher's vocabulary is closed and small.
/// </summary>
public enum IheAssertionKind
{
    /// <summary>
    /// The value at a path equals a stated literal.
    /// </summary>
    PlainText,

    /// <summary>
    /// The value at a path is one of a stated list.
    /// </summary>
    StringList,

    /// <summary>
    /// The value at a path matches a stated pattern.
    /// </summary>
    Format,

    /// <summary>
    /// Every operand holds.
    /// </summary>
    And,

    /// <summary>
    /// At least one operand holds.
    /// </summary>
    Or,

    /// <summary>
    /// The single operand does not hold.
    /// </summary>
    Not,
}

/// <summary>
/// One node of a profile assertion or predicate condition, as a tree.
/// </summary>
/// <param name="Kind">Which test or combinator this node is.</param>
/// <param name="Path">
/// The element tested, as the profile writes it — <c>15[1]</c> for a field, <c>21[*].3[1]</c> for a component of
/// every repetition, or <c>.</c> for the element the constraint is stated on. Null for a combinator.
/// </param>
/// <param name="Values">The literals the value is compared against; a single one for <see cref="IheAssertionKind.PlainText"/>.</param>
/// <param name="Pattern">The compiled pattern for <see cref="IheAssertionKind.Format"/>.</param>
/// <param name="IgnoreCase">Whether the comparison is case-insensitive, as the profile marks it.</param>
/// <param name="AtLeastOnce">
/// Whether one matching repetition satisfies the test. Without it every repetition must match, which is a
/// materially different claim on a repeating field.
/// </param>
/// <param name="PassWhenNotPresent">
/// What the profile says to do when the path is not valued. Presence is the usage rules' concern, so a constraint
/// that passes here is what keeps one omission from being reported twice.
/// </param>
/// <param name="Operands">The child nodes of a combinator, empty for a leaf.</param>
public sealed record IheAssertion(
    IheAssertionKind Kind,
    string? Path,
    IReadOnlySet<string>? Values,
    Regex? Pattern,
    bool IgnoreCase,
    bool AtLeastOnce,
    bool PassWhenNotPresent,
    IReadOnlyList<IheAssertion> Operands);

/// <summary>
/// One constraint the profile states on a segment or data type.
/// </summary>
/// <param name="Id">The publisher's own constraint id, e.g. <c>MSH_PCD01-21</c>.</param>
/// <param name="Description">The publisher's own description, reported verbatim so a finding quotes the profile.</param>
/// <param name="Assertion">What must hold.</param>
public sealed record IheConstraint(string Id, string Description, IheAssertion Assertion);

/// <summary>
/// A usage the profile makes conditional on the message's own content: the target's usage is
/// <paramref name="TrueUsage"/> when the condition holds and <paramref name="FalseUsage"/> when it does not.
/// </summary>
/// <param name="Target">1-based field position, or component position when stated at data type scope.</param>
/// <param name="TrueUsage">The usage code that applies when the condition holds.</param>
/// <param name="FalseUsage">The usage code that applies when it does not.</param>
/// <param name="Description">The publisher's own description of the condition.</param>
/// <param name="Condition">The test deciding which usage applies.</param>
public sealed record IhePredicate(
    int Target,
    string TrueUsage,
    string FalseUsage,
    string Description,
    IheAssertion Condition);

/// <summary>
/// An element bound to a value set by the profile, and the codes that set permits.
/// </summary>
/// <remarks>
/// The profile binds at two scopes, and they differ only in what the two numbers count. Bound to a segment,
/// <see cref="Position"/> is a field and <see cref="Component"/> a component of it; bound to a data type, the
/// same pair reads one level down — a component of the field that type governs, and a subcomponent of it. The
/// shape is identical, so one record serves both rather than a twin that would record nothing new.
/// </remarks>
/// <param name="Position">1-based field position at segment scope, component position at data type scope.</param>
/// <param name="Component">
/// The 1-based child carrying the code, or null when the element's own value is the code — the difference
/// between a plain identifier and a coded one.
/// </param>
/// <param name="ValueSet">The binding identifier, e.g. <c>HL70155</c>, named in diagnostics.</param>
/// <param name="Codes">The permitted codes. Every value set in these profiles is closed, so this is exhaustive.</param>
public sealed record IheValueSetBinding(
    int Position,
    int? Component,
    string ValueSet,
    IReadOnlySet<string> Codes);

/// <summary>
/// One node of the structure a profile publishes: either a segment placement or a group of them.
/// </summary>
/// <param name="SegmentRef">The segment definition id at this position, or null for a group.</param>
/// <param name="SegmentName">The segment id a message would carry here, or null for a group.</param>
/// <param name="Usage">The profile's usage code <em>at this position</em>: <c>R</c>, <c>RE</c>, <c>O</c>, <c>X</c>.</param>
/// <param name="Required">Whether the profile requires at least one occurrence here.</param>
/// <param name="MaxOccurrences">
/// How many occurrences the profile permits here, or null where it permits any number.
/// <para>
/// <b>Carried, and deliberately not checked.</b> Cardinality is decided against rather than unchecked — HL7 v2
/// carries no group-instance markers, so a second <c>PID</c> inside a repeating <c>PATIENT_RESULT</c> is the next
/// instance rather than a duplicate, and <c>Consume</c>'s unbounded run is the correct reading rather than a
/// shortcut. See <c>design.md</c>. What this number is for is knowing which message shapes a profile
/// <em>admits</em>, which is what lets a test generate them and assert the matcher places every one — and that
/// guarantee is what <see cref="ValidationRules.ProfileSegmentOrder"/> rests on. Without it a generator
/// cannot tell a legitimate second group instance from one the profile forbids, and reports the difference as a
/// matcher defect.
/// </para>
/// </param>
/// <param name="Children">The group's contents, or null for a segment.</param>
public sealed record IheStructureNode(
    string? SegmentRef,
    string? SegmentName,
    string Usage,
    bool Required,
    int? MaxOccurrences,
    IReadOnlyList<IheStructureNode>? Children);

/// <summary>
/// Where one segment occurrence of a message landed in the profile's structure.
/// </summary>
/// <param name="SegmentRef">The definition id governing it, which keys its field usage and value set bindings.</param>
/// <param name="Usage">The usage code at that position — <c>X</c> here means unsupported <em>in this group</em>.</param>
public sealed record IheSegmentPlacement(string SegmentRef, string Usage);

/// <summary>
/// A position the profile's structure leaves to the message: somewhere a segment may appear and may equally be
/// left out.
/// </summary>
/// <param name="SegmentRef">
/// The definition id governing the position, which keys its field usage and value set bindings — so a caller
/// filling the segment reads what <em>this</em> position requires rather than what the name requires somewhere
/// else.
/// </param>
/// <param name="Usage">
/// The usage code at that position. <c>R</c> appears here and is not a contradiction: a required segment inside
/// an optional group is required <em>if the group is present</em>, and the group's absence is what makes the
/// whole position optional — IHE PCD [PCD-01]'s <c>PV1</c> inside <c>VISIT</c> is the case.
/// </param>
public sealed record IheOptionalPlacement(string SegmentRef, string Usage);

/// <summary>
/// What a conformance profile says about one message type, reduced to the claims that can be checked without
/// resolving group instances — see the remarks on <see cref="IheMessageProfiles"/>.
/// </summary>
/// <param name="ProfileId">The <see cref="Models.IheProfileCatalogue"/> id this profile belongs to.</param>
/// <param name="MessageType">The fully qualified type, e.g. <c>ORU^R01^ORU_R01</c>.</param>
/// <param name="Revision">The profile revision, which may differ from the Technical Framework other rules cite.</param>
/// <param name="NotSupportedSegments">
/// Segments the profile marks not-supported at <em>every</em> position they appear, so their presence anywhere is
/// a defect regardless of grouping.
/// </param>
/// <param name="RequiredSegments">
/// Segments required at a position whose enclosing groups are all themselves required, so their absence is a
/// defect regardless of which optional groups the message chose to include.
/// </param>
/// <param name="FieldUsage">
/// Field usage by segment name, for segments the structure maps to exactly one definition. A name used at several
/// positions with different definitions is absent, because which definition applies depends on the group.
/// </param>
/// <param name="ValueSetBindings">
/// Value set bindings by segment name, under the same single-definition rule as <paramref name="FieldUsage"/>.
/// Only the profile's <em>required</em> bindings appear; suggested ones and those the library lists as not to be
/// validated are excluded at import.
/// </param>
/// <param name="Structure">
/// The published structure, which resolves a message's segments to the definitions governing them. See
/// <see cref="TryPlaceSegments"/> for what that does and does not promise.
/// </param>
/// <param name="DefinitionFieldUsage">
/// Field usage keyed by segment <em>definition</em> id rather than name, so the ambiguity that forces
/// <paramref name="FieldUsage"/> to drop a name used in several groups does not arise.
/// </param>
/// <param name="DefinitionValueSetBindings">Value set bindings, likewise keyed by definition id.</param>
/// <param name="Datatypes">
/// Every data type definition the message's segments reach, keyed by the id a field's or component's
/// <see cref="IheFieldUsage.Datatype"/> names.
/// </param>
/// <param name="Constraints">
/// Constraints by segment name, under the same single-definition rule as <paramref name="FieldUsage"/>.
/// </param>
/// <param name="DefinitionConstraints">Constraints, likewise keyed by segment definition id.</param>
/// <param name="Predicates">Conditional usages by segment name, under the same single-definition rule.</param>
/// <param name="DefinitionPredicates">Conditional usages, likewise keyed by segment definition id.</param>
/// <param name="DatatypeConstraints">Constraints stated on a data type, keyed by data type definition id.</param>
/// <param name="DatatypePredicates">Conditional component usages, keyed by data type definition id.</param>
/// <param name="StructureSegments">
/// Every segment name the published structure mentions, at any position and under any usage — including
/// positions marked not-supported, which the structure still names.
/// <para>
/// This is what separates the two reasons a message fails to place. A name absent from this set is one the
/// profile never contemplated, so the message carries a local extension; a name present in it appeared
/// somewhere the structure could not accept it, which is the misordering the diagnostic is actually for. The
/// distinction is measured rather than assumed: a trailing Z-segment fails to place in every reference message
/// tested, so without it the unresolved diagnostic could never be more than a Warning. See
/// <c>Hl7Validator.ValidateAgainstProfile</c>.
/// </para>
/// </param>
/// <param name="DatatypeValueSetBindings">
/// Value set bindings stated on a data type, keyed by data type definition id — the components of any field that
/// type governs. Filtered at import like the segment-scoped ones, and additionally excluding any set that states
/// a code standing for a range rather than a literal, which cannot be enforced without rejecting conformant
/// messages.
/// </param>
/// <param name="OptionalPlacements">
/// The positions the structure leaves to the message, keyed by segment name: every name it places at exactly one
/// position that is not required under a chain of required groups.
/// <para>
/// <strong>Exactly one position, deliberately.</strong> A name the structure places twice cannot be named by a
/// caller without ambiguity — [PCD-01] places <c>OBX</c> three times and <c>NTE</c> twice — and guessing which
/// was meant is how a message ends up somewhere the structure does not accept it. The same answer a field path
/// gives a repeated segment: not offered rather than guessed at.
/// </para>
/// <para>
/// <strong>Faithful to the structure, not to what a message must carry.</strong> IHE PAM states <c>MSH</c> as
/// required-but-may-be-empty, so it appears here; HL7 v2.6 §2.5.1 makes it mandatory regardless, which is a fact
/// about HL7 rather than about this document. A caller deciding what to offer excludes the segments its message
/// carries anyway, and that covers it without this member disagreeing with the profile it reports.
/// </para>
/// </param>
public sealed record IheMessageProfile(
    string ProfileId,
    string MessageType,
    string Revision,
    IReadOnlySet<string> NotSupportedSegments,
    IReadOnlySet<string> RequiredSegments,
    IReadOnlyDictionary<string, IReadOnlyList<IheFieldUsage>> FieldUsage,
    IReadOnlyDictionary<string, IReadOnlyList<IheValueSetBinding>> ValueSetBindings,
    IReadOnlyList<IheStructureNode> Structure,
    IReadOnlyDictionary<string, IReadOnlyList<IheFieldUsage>> DefinitionFieldUsage,
    IReadOnlyDictionary<string, IReadOnlyList<IheValueSetBinding>> DefinitionValueSetBindings,
    IReadOnlyDictionary<string, IheDatatype> Datatypes,
    IReadOnlyDictionary<string, IReadOnlyList<IheConstraint>> Constraints,
    IReadOnlyDictionary<string, IReadOnlyList<IheConstraint>> DefinitionConstraints,
    IReadOnlyDictionary<string, IReadOnlyList<IhePredicate>> Predicates,
    IReadOnlyDictionary<string, IReadOnlyList<IhePredicate>> DefinitionPredicates,
    IReadOnlyDictionary<string, IReadOnlyList<IheConstraint>> DatatypeConstraints,
    IReadOnlyDictionary<string, IReadOnlyList<IhePredicate>> DatatypePredicates,
    IReadOnlyDictionary<string, IReadOnlyList<IheValueSetBinding>> DatatypeValueSetBindings,
    IReadOnlySet<string> StructureSegments,
    IReadOnlyDictionary<string, IheOptionalPlacement> OptionalPlacements)
{
    #region Non-Public Data Members

    /// <summary>
    /// The usage code for a position a conformant message does not fill.
    /// </summary>
    internal const string NotSupportedUsage = "X";

    /// <summary>
    /// The usage code for a position a conformant message must fill, as the published profiles spell it.
    /// </summary>
    internal const string RequiredUsage = "R";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The entries a scope holds for one key, or none — an absent section is not a missing one.
    /// </summary>
    internal static IReadOnlyList<T> ListFor<T>(IReadOnlyDictionary<string, IReadOnlyList<T>> scoped, string key)
        => scoped.TryGetValue(key, out IReadOnlyList<T>? found) ? found : [];

    /// <summary>
    /// The segment names that may legitimately open an instance of a group: those reachable from its start
    /// before the first placement the profile requires, since nothing after that can come first.
    /// </summary>
    private static void LeadingNames(IReadOnlyList<IheStructureNode> nodes, HashSet<string> into)
    {
        foreach (IheStructureNode node in nodes)
        {
            if (node.Children is not null)
            {
                LeadingNames(node.Children, into);
            }
            else if (node.SegmentName is not null)
            {
                into.Add(node.SegmentName);
            }

            if (node.Required)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Consumes segments against one list of nodes, in order, assigning each to the definition governing it.
    /// Greedy and without backtracking: a segment goes to the first position that accepts it.
    /// </summary>
    private static void Consume(
        IReadOnlyList<IheStructureNode> nodes,
        IReadOnlyList<string> ids,
        IheSegmentPlacement?[] placements,
        ref int position)
    {
        foreach (IheStructureNode node in nodes)
        {
            if (node.Children is null)
            {
                // Cardinality is not enforced here — a position marked X still consumes, so that the usage rule
                // can report it as unsupported *in this group*. Refusing it would abandon the whole match and
                // lose the very finding the position exists to make.
                while (position < ids.Count && string.Equals(ids[position], node.SegmentName, StringComparison.Ordinal))
                {
                    placements[position] = new IheSegmentPlacement(node.SegmentRef!, node.Usage);
                    position++;
                }

                continue;
            }

            HashSet<string> leading = new(StringComparer.Ordinal);
            LeadingNames(node.Children, leading);

            while (position < ids.Count && leading.Contains(ids[position]))
            {
                int before = position;
                Consume(node.Children, ids, placements, ref position);
                if (position == before)
                {
                    break; // no progress: stop rather than spin
                }
            }
        }
    }

    /// <summary>
    /// A run of one segment the ordering walk emitted, and how many instances the position it landed on admits —
    /// null where the structure sets no bound.
    /// </summary>
    private sealed record Run(string Name, int Count, int? Capacity);

    /// <summary>
    /// The product of two bounds, where null — no bound — absorbs the other.
    /// </summary>
    private static int? Times(int? a, int? b)
        => a is null || b is null ? null : (int)Math.Min((long)a.Value * b.Value, int.MaxValue);

    /// <summary>
    /// Whether a run of <paramref name="name"/> alone makes each of its segments a whole instance of
    /// <paramref name="group"/>: the name can open the group, and nothing else the group requires is left out.
    /// </summary>
    /// <remarks>
    /// This is when a group's repetition multiplies a segment's own bound. [PCD-01]'s <c>OBSERVATION</c> holds one
    /// <c>OBX</c> and repeats without bound, so three OBX are three observations; an A24's <c>PATIENT</c> holds one
    /// <c>PID</c> and repeats exactly twice, so two PID are its two patients. The caller has already established
    /// that the run is <em>all</em> the group emitted — an <c>OBR</c> sharing <c>ORDER_OBSERVATION</c> with the
    /// observations under it does not qualify, because a second OBR would open an order the OBX then leave.
    /// </remarks>
    private static bool OpensAlone(IheStructureNode group, string name)
    {
        HashSet<string> leading = new(StringComparer.Ordinal);
        LeadingNames(group.Children!, leading);
        if (!leading.Contains(name))
        {
            return false;
        }

        return group.Children!
            .Where(child => child.Required)
            .All(child => child.Children is null
                ? string.Equals(child.SegmentName, name, StringComparison.Ordinal)
                : LeadsWith(child, name));
    }

    /// <summary>
    /// Whether <paramref name="name"/> can open <paramref name="group"/>.
    /// </summary>
    private static bool LeadsWith(IheStructureNode group, string name)
    {
        HashSet<string> leading = new(StringComparer.Ordinal);
        LeadingNames(group.Children!, leading);
        return leading.Contains(name);
    }

    /// <summary>
    /// Emits the segments a message carrying <paramref name="required"/> and <paramref name="optional"/> would
    /// have, in the order this part of the structure places them, and returns each run with its bound.
    /// </summary>
    /// <remarks>
    /// Written as its own traversal rather than sharing one with <see cref="Consume"/>, which walks the same
    /// structure in the opposite direction. A shared misreading is the failure mode neither side could see, and
    /// it is the traversal that would carry one — the same reason <c>ProfileStructureCoverageTests</c> writes its
    /// own emitter rather than reusing this one.
    /// <para>
    /// <strong>The bound is read here, at the node a run lands on</strong>, rather than looked up by name: a name
    /// can occupy several positions with different bounds, and only the walk that places the run knows which one
    /// it used. So an offer read from this and an order checked against it describe the same position.
    /// </para>
    /// </remarks>
    private static List<Run> Order(
        IReadOnlyList<IheStructureNode> nodes,
        IReadOnlyList<string> required,
        IReadOnlyDictionary<string, int> optional,
        HashSet<string> placed,
        List<string> into,
        ref int next)
    {
        List<Run> runs = [];
        foreach (IheStructureNode node in nodes)
        {
            if (node.Children is not null)
            {
                List<Run> inner = Order(node.Children, required, optional, placed, into, ref next);
                if (inner.Count == 1 && OpensAlone(node, inner[0].Name))
                {
                    inner[0] = inner[0] with { Capacity = Times(inner[0].Capacity, node.MaxOccurrences) };
                }

                runs.AddRange(inner);
                continue;
            }

            // A position marked unsupported is one a conformant message does not fill, so nothing is placed
            // there — unlike Consume, which lets it consume so the usage rule can report it.
            if (string.Equals(node.Usage, NotSupportedUsage, StringComparison.Ordinal))
            {
                continue;
            }

            // A run rather than a single take: a group repeating over one node is how a structure names a
            // segment twice, as IHE PAM's ADT^A24 names the two patients a link joins.
            //
            // **The scan and the append are separate, and that is not a stylistic choice.** An `Add` inside the
            // loop makes every mutant that breaks the increment allocate without bound rather than merely spin,
            // and an unbounded allocation exhausts a 2-core runner before Stryker's timeout can kill the mutant
            // — taking the agent with it, which is reported as a cancelled job and names no cause. Scanning
            // first leaves the same mutants spinning harmlessly, so the timeout does its job.
            int from = next;
            while (next < required.Count
                && string.Equals(required[next], node.SegmentName, StringComparison.Ordinal))
            {
                next++;
            }

            int count = next - from;
            if (optional.TryGetValue(node.SegmentName!, out int wanted) && placed.Add(node.SegmentName!))
            {
                count += wanted;
            }

            into.AddRange(Enumerable.Repeat(node.SegmentName!, count));
            if (count > 0)
            {
                runs.Add(new Run(node.SegmentName!, count, node.MaxOccurrences));
            }
        }

        return runs;
    }

    /// <summary>
    /// Orders a message's segments and reads the bound of every run, or fails where the structure cannot place
    /// what was asked for — the one walk both public readers share, so they cannot disagree about a position.
    /// </summary>
    private bool TryOrder(
        IReadOnlyList<string> required,
        IReadOnlyDictionary<string, int> optional,
        out IReadOnlyList<string> ordered,
        out IReadOnlyList<Run> runs)
    {
        ordered = [];
        runs = [];

        // Named both ways is a contradiction rather than a request for two occurrences: the caller has said the
        // message must carry the segment and separately that this is the position it may go in, and emitting it
        // twice would satisfy neither reading.
        if (optional.Keys.Any(required.Contains) || optional.Values.Any(count => count < 1))
        {
            return false;
        }

        HashSet<string> placed = new(StringComparer.Ordinal);
        List<string> into = [];
        int next = 0;
        List<Run> found = Order(Structure, required, optional, placed, into, ref next);

        if (next < required.Count || placed.Count != optional.Count)
        {
            return false;
        }

        ordered = into;
        runs = found;
        return true;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Resolves each segment of a message to the definition governing it, given where it sits in the profile's
    /// structure — so a name used in several groups is judged by the group it actually appears in.
    /// <para>
    /// <strong>All or nothing.</strong> If any segment cannot be placed, this returns false and no placement is
    /// offered, because a partial assignment is how positional checking produces confident, wrong diagnostics.
    /// The caller then falls back to the claims that hold regardless of position.
    /// </para>
    /// <para>
    /// Matching is greedy and does not backtrack, which is sufficient for the profiles embedded here — each
    /// optional group is opened by a distinct segment, and the one ambiguous name is separated by order. That is
    /// a property of these profiles, not a general guarantee; a structure needing backtracking simply fails to
    /// match and falls back.
    /// </para>
    /// </summary>
    /// <param name="segmentIds">The message's segment ids, in document order.</param>
    /// <param name="placements">One placement per segment when this returns true; empty otherwise.</param>
    /// <param name="unplacedIndex">
    /// Where resolution stopped — the index into <paramref name="segmentIds"/> of the first segment no position
    /// accepted — or -1 when everything placed. Reported because the caller's diagnostic is only actionable if it
    /// can name the segment the structure ran out at, and this is the only place that knows it.
    /// </param>
    public bool TryPlaceSegments(
        IReadOnlyList<string> segmentIds,
        out IReadOnlyList<IheSegmentPlacement> placements,
        out int unplacedIndex)
    {
        IheSegmentPlacement?[] found = new IheSegmentPlacement?[segmentIds.Count];
        int position = 0;
        Consume(Structure, segmentIds, found, ref position);

        // The first segment with no placement, falling back to where consumption stopped. Both conditions are
        // checked because they are different failures — a gap in the middle, and a tail nothing accepted — and
        // the caller's diagnostic is only useful if it can name where the structure ran out.
        int firstUnplaced = Array.FindIndex(found, p => p is null);
        if (position < segmentIds.Count || firstUnplaced >= 0)
        {
            placements = [];
            unplacedIndex = firstUnplaced >= 0 ? firstUnplaced : position;
            return false;
        }

        placements = [.. found!];
        unplacedIndex = -1;
        return true;
    }

    /// <summary>
    /// Orders the segments a message would carry — those it must, and those its author chose — as this profile's
    /// structure places them.
    /// <para>
    /// The write counterpart of <see cref="TryPlaceSegments"/>: what that resolves out of a message, this puts
    /// into one. A sequence this returns places against that, which is what lets a generator emit an optional
    /// segment without drawing <see cref="ValidationRules.ProfileSegmentOrder"/>.
    /// </para>
    /// <para>
    /// <strong>All or nothing</strong>, for the reason placement is. A required segment the structure never
    /// mentions means the caller's required set and this document disagree, and a partial order would emit a
    /// shape neither source sanctions; an optional segment with no placement would otherwise be dropped in
    /// silence, which is indistinguishable from one that was never asked for.
    /// </para>
    /// </summary>
    /// <param name="required">
    /// The segments the message must carry beyond the ones the structure itself requires, in the order they are
    /// wanted — a name listed twice is placed twice, at the one position admitting it.
    /// </param>
    /// <param name="optional">
    /// The positions to fill as well, named by segment. Each must be a key of
    /// <see cref="OptionalPlacements"/>, and the order they are given in does not matter: the structure decides
    /// where each one lands.
    /// </param>
    /// <param name="ordered">The segment ids in document order, or empty where this returns false.</param>
    /// <returns>
    /// False where any segment named could not be placed, was named as both required and optional, or was named
    /// more times than its position admits.
    /// </returns>
    public bool TryOrderSegments(
        IReadOnlyList<string> required,
        IEnumerable<string> optional,
        out IReadOnlyList<string> ordered)
    {
        ArgumentNullException.ThrowIfNull(optional);

        return TryOrderSegments(
            required, optional.Distinct(StringComparer.Ordinal).ToDictionary(id => id, _ => 1), out ordered);
    }

    /// <summary>
    /// The same order, with a count for each optional position — how many instances of it the message carries.
    /// </summary>
    /// <remarks>
    /// A required segment is repeated by naming it as many times in <paramref name="required"/>, which already
    /// places a run; an optional one by its count here. Either way each run is held to the bound
    /// <see cref="TryReadInstanceCapacities"/> reports for it, so a message this orders is one the profile admits
    /// as well as one it places — <see cref="TryPlaceSegments"/> deliberately checks no cardinality, so this is the
    /// only place a count the structure forbids is stopped.
    /// </remarks>
    /// <param name="required">As above: a name listed several times is a run of that many.</param>
    /// <param name="optional">Each optional position, and how many instances to put there — at least one.</param>
    /// <param name="ordered">The segment ids in document order, or empty where this returns false.</param>
    public bool TryOrderSegments(
        IReadOnlyList<string> required,
        IReadOnlyDictionary<string, int> optional,
        out IReadOnlyList<string> ordered)
    {
        ArgumentNullException.ThrowIfNull(required);
        ArgumentNullException.ThrowIfNull(optional);

        if (!TryOrder(required, optional, out ordered, out IReadOnlyList<Run> runs)
            || runs.Any(run => run.Count > (run.Capacity ?? int.MaxValue)))
        {
            ordered = [];
            return false;
        }

        return true;
    }

    /// <summary>
    /// How many instances each segment of a message carrying <paramref name="required"/> and
    /// <paramref name="optional"/> may have where the structure places it — null where the profile sets no
    /// bound.
    /// </summary>
    /// <remarks>
    /// <see cref="IheStructureNode.MaxOccurrences"/> read at the node each segment lands on, multiplied by its
    /// group's bound where the segment alone is a whole instance of that group: [PCD-01]'s <c>OBX</c> is bounded
    /// at one by its node and unbounded by the <c>OBSERVATION</c> group it opens, while its <c>OBR</c> stays at one
    /// because the observations sit inside the same group instance. This is the use that member's own remarks
    /// reserve the number for — knowing which shapes a profile <em>admits</em>, since placement checks none.
    /// </remarks>
    /// <param name="required">The segments the message must carry, as <see cref="TryOrderSegments(IReadOnlyList{string}, IEnumerable{string}, out IReadOnlyList{string})"/> takes them.</param>
    /// <param name="optional">The optional positions the message fills.</param>
    /// <param name="capacities">Each segment's bound, keyed by name; empty where this returns false.</param>
    /// <returns>False where the structure cannot order the message at all.</returns>
    public bool TryReadInstanceCapacities(
        IReadOnlyList<string> required,
        IEnumerable<string> optional,
        out IReadOnlyDictionary<string, int?> capacities)
    {
        ArgumentNullException.ThrowIfNull(required);
        ArgumentNullException.ThrowIfNull(optional);

        capacities = new Dictionary<string, int?>();
        if (!TryOrder(
            required,
            optional.Distinct(StringComparer.Ordinal).ToDictionary(id => id, _ => 1),
            out _,
            out IReadOnlyList<Run> runs))
        {
            return false;
        }

        // A name the walk emitted in two runs is held to the tighter of the two, since one count applies to both.
        Dictionary<string, int?> read = new(StringComparer.Ordinal);
        foreach (Run run in runs)
        {
            read[run.Name] = read.TryGetValue(run.Name, out int? seen) && seen is not null
                ? Math.Min(seen.Value, run.Capacity ?? int.MaxValue)
                : run.Capacity;
        }

        capacities = read;
        return true;
    }

    #endregion
}

/// <summary>
/// The IHE conformance profiles this build embeds, exported from the NIST DEV/PCD test tool and converted by
/// <c>app/scripts/import-ihe-profile.mjs</c>. See the provenance files beside the resources for their source.
/// </summary>
/// <remarks>
/// <para>
/// A profile describes a message as a tree of groups, so many of its claims are <em>positional</em>: the same
/// segment name can be required in one group, optional in another and unsupported in a third. Deciding those
/// needs the message parsed into group instances, which this build does not do. Rather than guess, only the
/// position-independent claims are exposed — a segment unsupported everywhere, a segment required under a chain
/// of required groups, and field usage where a name resolves to a single definition.
/// </para>
/// <para>
/// The derivation happens here rather than in the importer so that the committed resource stays a faithful
/// conversion of the published profile, which is what its provenance file claims.
/// </para>
/// </remarks>
public static class IheMessageProfiles
{
    #region Non-Public Data Members

    // Matched by prefix and extension rather than by full path: MSBuild rewrites hyphens in *directory* names to
    // underscores when it derives resource names (Resources\ihe-profiles\x.json becomes
    // ...Resources.ihe_profiles.x.json), so spelling the folder out here would silently match nothing.
    private const string ResourcePrefix = "SynapticLens.Hl7.Core.Resources.";
    private const string ResourceSuffix = ".json";

    private const char MessageTypeSeparator = '^';

    /// <summary>
    /// Stands in the trigger-event position of a profile published without one.
    /// </summary>
    private const string EventWildcard = "*";

    private static readonly Lazy<FrozenDictionary<string, IReadOnlyList<IheMessageProfile>>> Profiles =
        new(Load);

    // The same profiles keyed by CODE^EVENT, holding only those that permit MSH-9.3 to be left out. See FindAll.
    private static readonly Lazy<FrozenDictionary<string, IReadOnlyList<IheMessageProfile>>> UnqualifiedSpellings =
        new(IndexUnqualifiedSpellings);

    // MSH-9, and its third component, the message structure.
    private const int MessageTypeField = 9;
    private const int MessageStructureComponent = 3;

    // MSH-21, where a message names the profile it claims. The field that decides between several profiles
    // published for one message type — see the guard in Load and Hl7Validator.ApplicableProfiles.
    private const int MessageProfileIdentifierField = 21;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// One node of the message structure as the resource stores it.
    /// </summary>
    private sealed record StructureNode(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("usage")] string Usage,
        [property: JsonPropertyName("min")] int Min,
        [property: JsonPropertyName("max")] string? Max,
        [property: JsonPropertyName("ref")] string? Ref,
        [property: JsonPropertyName("children")] IReadOnlyList<StructureNode>? Children);

    private sealed record SegmentDefinition(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("fields")] IReadOnlyList<FieldRecord> Fields);

    private sealed record FieldRecord(
        [property: JsonPropertyName("position")] int Position,
        [property: JsonPropertyName("usage")] string Usage,
        [property: JsonPropertyName("datatype")] string? Datatype,
        [property: JsonPropertyName("components")] IReadOnlyList<ComponentRecord>? Components = null);

    /// <summary>
    /// One stored field as the public shape, carrying whatever component usage the profile stated on the field
    /// itself. Absent for the NIST exports, which state it on the data type library instead.
    /// </summary>
    private static IheFieldUsage ToFieldUsage(FieldRecord field)
        => new(
            field.Position,
            field.Usage,
            field.Datatype,
            field.Components is null
                ? null
                : [.. field.Components.Select(c => new IheComponentUsage(c.Position, c.Usage, c.Datatype))]);

    private sealed record DatatypeDefinition(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("components")] IReadOnlyList<ComponentRecord> Components);

    private sealed record ComponentRecord(
        [property: JsonPropertyName("position")] int Position,
        [property: JsonPropertyName("usage")] string Usage,
        [property: JsonPropertyName("datatype")] string? Datatype);

    private sealed record BindingRecord(
        [property: JsonPropertyName("field")] int Field,
        [property: JsonPropertyName("component")] int? Component,
        [property: JsonPropertyName("valueSet")] string ValueSet);

    private sealed record ValueSetRecord(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("codes")] IReadOnlyList<string> Codes);

    private sealed record AssertionRecord(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("path")] string? Path,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("values")] IReadOnlyList<string>? Values,
        [property: JsonPropertyName("regex")] string? Regex,
        [property: JsonPropertyName("ignoreCase")] bool IgnoreCase,
        [property: JsonPropertyName("atLeastOnce")] bool AtLeastOnce,
        [property: JsonPropertyName("notPresent")] string? NotPresent,
        [property: JsonPropertyName("operands")] IReadOnlyList<AssertionRecord>? Operands);

    private sealed record ConstraintRecord(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("assertion")] AssertionRecord Assertion);

    private sealed record PredicateRecord(
        [property: JsonPropertyName("target")] int Target,
        [property: JsonPropertyName("trueUsage")] string TrueUsage,
        [property: JsonPropertyName("falseUsage")] string FalseUsage,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("condition")] AssertionRecord Condition);

    private sealed record ScopedRecords<T>(
        [property: JsonPropertyName("segment")] IReadOnlyDictionary<string, IReadOnlyList<T>>? Segment,
        [property: JsonPropertyName("datatype")] IReadOnlyDictionary<string, IReadOnlyList<T>>? Datatype);

    private sealed record ProfileResource(
        [property: JsonPropertyName("profileId")] string ProfileId,
        [property: JsonPropertyName("messageType")] string MessageType,
        [property: JsonPropertyName("revision")] string Revision,
        [property: JsonPropertyName("structure")] IReadOnlyList<StructureNode> Structure,
        [property: JsonPropertyName("segments")] IReadOnlyDictionary<string, SegmentDefinition> Segments,
        [property: JsonPropertyName("datatypes")] IReadOnlyDictionary<string, DatatypeDefinition>? Datatypes,
        [property: JsonPropertyName("bindings")] IReadOnlyDictionary<string, IReadOnlyList<BindingRecord>>? Bindings,
        [property: JsonPropertyName("datatypeBindings")] IReadOnlyDictionary<string, IReadOnlyList<BindingRecord>>? DatatypeBindings,
        [property: JsonPropertyName("valueSets")] IReadOnlyDictionary<string, ValueSetRecord>? ValueSets,
        [property: JsonPropertyName("constraints")] ScopedRecords<ConstraintRecord>? Constraints,
        [property: JsonPropertyName("predicates")] ScopedRecords<PredicateRecord>? Predicates);

    /// <summary>
    /// Every place a segment appears, with the usage there and whether that position is unconditional.
    /// </summary>
    private static void Flatten(
        IReadOnlyList<StructureNode> nodes,
        bool underRequiredGroups,
        List<(string Ref, string Usage, bool Unconditional)> into)
    {
        foreach (StructureNode node in nodes)
        {
            if (node.Children is not null)
            {
                Flatten(node.Children, underRequiredGroups && node.Min >= 1, into);
            }
            else if (node.Ref is not null)
            {
                into.Add((node.Ref, node.Usage, underRequiredGroups && node.Min >= 1));
            }
        }
    }

    private static IheMessageProfile Derive(ProfileResource resource)
    {
        List<(string Ref, string Usage, bool Unconditional)> places = [];
        Flatten(resource.Structure, underRequiredGroups: true, places);

        // Group by the *segment name* a message would actually carry, not the profile's internal definition id.
        List<IGrouping<string, (string Ref, string Usage, bool Unconditional)>> byName =
            [.. places.GroupBy(p => resource.Segments[p.Ref].Name, StringComparer.Ordinal)];

        HashSet<string> notSupported = new(
            byName.Where(g => g.All(p => string.Equals(p.Usage, IheMessageProfile.NotSupportedUsage, StringComparison.Ordinal)))
                .Select(g => g.Key),
            StringComparer.Ordinal);

        // A position the message may fill or leave out: the name appears once, somewhere the structure does not
        // oblige it. Read from the same flattening as the sets above, so the three readings cannot disagree —
        // what is required here is exactly what is absent from `required` below.
        Dictionary<string, IheOptionalPlacement> optional = [];
        foreach (IGrouping<string, (string Ref, string Usage, bool Unconditional)> group in byName)
        {
            (string Ref, string Usage, bool Unconditional)[] fillable =
            [
                .. group.Where(p => !string.Equals(p.Usage, IheMessageProfile.NotSupportedUsage, StringComparison.Ordinal)),
            ];

            if (fillable.Length == 1
                && !(fillable[0].Unconditional
                    && string.Equals(fillable[0].Usage, IheMessageProfile.RequiredUsage, StringComparison.Ordinal)))
            {
                optional[group.Key] = new IheOptionalPlacement(fillable[0].Ref, fillable[0].Usage);
            }
        }

        HashSet<string> required = new(
            byName.Where(g => g.Any(p => p.Unconditional && string.Equals(p.Usage, IheMessageProfile.RequiredUsage, StringComparison.Ordinal)))
                .Select(g => g.Key),
            StringComparer.Ordinal);

        Dictionary<string, IReadOnlyList<IheFieldUsage>> fields = [];
        Dictionary<string, IReadOnlyList<IheValueSetBinding>> bindings = [];
        Dictionary<string, IReadOnlyList<IheConstraint>> constraintsByName = [];
        Dictionary<string, IReadOnlyList<IhePredicate>> predicatesByName = [];
        foreach (IGrouping<string, (string Ref, string Usage, bool Unconditional)> group in byName)
        {
            string[] refs = [.. group.Select(p => p.Ref).Distinct(StringComparer.Ordinal)];
            if (refs.Length != 1)
            {
                continue; // several definitions for one name — which applies depends on the group
            }

            fields[group.Key] =
            [
                .. resource.Segments[refs[0]].Fields.Select(ToFieldUsage),
            ];

            if (resource.Constraints?.Segment?.TryGetValue(refs[0], out IReadOnlyList<ConstraintRecord>? stated) == true)
            {
                constraintsByName[group.Key] = [.. stated.Select(ToConstraint)];
            }

            if (resource.Predicates?.Segment?.TryGetValue(refs[0], out IReadOnlyList<PredicateRecord>? conditional) == true)
            {
                predicatesByName[group.Key] = [.. conditional.Select(ToPredicate)];
            }

            if (resource.Bindings?.TryGetValue(refs[0], out IReadOnlyList<BindingRecord>? bound) == true)
            {
                bindings[group.Key] =
                [
                    .. bound.Select(b => new IheValueSetBinding(
                        b.Field,
                        b.Component,
                        b.ValueSet,
                        resource.ValueSets![b.ValueSet].Codes.ToHashSet(StringComparer.Ordinal))),
                ];
            }
        }

        // The same usage and bindings again, keyed by definition id rather than name. Nothing is dropped here:
        // the ambiguity that forces a name to be skipped above is exactly what a definition id resolves.
        Dictionary<string, IReadOnlyList<IheFieldUsage>> byDefinition = [];
        Dictionary<string, IReadOnlyList<IheValueSetBinding>> bindingsByDefinition = [];
        Dictionary<string, IReadOnlyList<IheConstraint>> constraintsByDefinition = [];
        Dictionary<string, IReadOnlyList<IhePredicate>> predicatesByDefinition = [];
        foreach (string reference in places.Select(p => p.Ref).Distinct(StringComparer.Ordinal))
        {
            byDefinition[reference] =
            [
                .. resource.Segments[reference].Fields.Select(ToFieldUsage),
            ];

            if (resource.Bindings?.TryGetValue(reference, out IReadOnlyList<BindingRecord>? bound) == true)
            {
                bindingsByDefinition[reference] = [.. bound.Select(ToBinding(resource))];
            }

            if (resource.Constraints?.Segment?.TryGetValue(reference, out IReadOnlyList<ConstraintRecord>? stated) == true)
            {
                constraintsByDefinition[reference] = [.. stated.Select(ToConstraint)];
            }

            if (resource.Predicates?.Segment?.TryGetValue(reference, out IReadOnlyList<PredicateRecord>? conditional) == true)
            {
                predicatesByDefinition[reference] = [.. conditional.Select(ToPredicate)];
            }
        }

        Dictionary<string, IheDatatype> datatypes = [];
        foreach ((string id, DatatypeDefinition definition) in
            resource.Datatypes ?? new Dictionary<string, DatatypeDefinition>())
        {
            datatypes[id] = new IheDatatype(
                definition.Name,
                [.. definition.Components.Select(c => new IheComponentUsage(c.Position, c.Usage, c.Datatype))]);
        }

        return new IheMessageProfile(
            resource.ProfileId, resource.MessageType, resource.Revision, notSupported, required, fields, bindings,
            BuildStructure(resource, resource.Structure), byDefinition, bindingsByDefinition, datatypes,
            constraintsByName, constraintsByDefinition, predicatesByName, predicatesByDefinition,
            ToScoped(resource.Constraints?.Datatype, ToConstraint),
            ToScoped(resource.Predicates?.Datatype, ToPredicate),
            ToScoped(resource.DatatypeBindings, ToBinding(resource)),
            // Every name the structure mentions, taken from the same flattening the rest of this derives from,
            // so a position marked X is still a name the profile knows about.
            byName.Select(g => g.Key).ToHashSet(StringComparer.Ordinal),
            optional);
    }

    /// <summary>
    /// One scope's records as the public shape, treating an absent section as an empty one.
    /// </summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<TOut>> ToScoped<TIn, TOut>(
        IReadOnlyDictionary<string, IReadOnlyList<TIn>>? records, Func<TIn, TOut> convert)
        => (records ?? new Dictionary<string, IReadOnlyList<TIn>>())
            .ToDictionary(e => e.Key, IReadOnlyList<TOut> (e) => [.. e.Value.Select(convert)], StringComparer.Ordinal);

    private static IheConstraint ToConstraint(ConstraintRecord record)
        => new(record.Id, record.Description, ToAssertion(record.Assertion));

    private static IhePredicate ToPredicate(PredicateRecord record)
        => new(record.Target, record.TrueUsage, record.FalseUsage, record.Description, ToAssertion(record.Condition));

    /// <summary>
    /// One assertion node as the public shape. Patterns are compiled here, once per profile load, on the
    /// non-backtracking engine and with no match timeout.
    /// </summary>
    /// <remarks>
    /// The expressions come from the publisher rather than from us, so one written with nested quantifiers must
    /// not be able to stall validation. The non-backtracking engine matches in time linear in the input, which
    /// rules that out by construction. A match timeout on a backtracking engine is the reachable alternative and
    /// is wrong: it is wall-clock time, so a thread descheduled mid-match on a busy machine throws out of
    /// <c>Validate</c>, and a message's verdict depends on the load. A pattern the engine does not support —
    /// lookaround, a backreference — throws here, and because every profile loads together that fails every
    /// validation at once rather than one check quietly.
    /// </remarks>
    private static IheAssertion ToAssertion(AssertionRecord record)
    {
        IheAssertionKind kind = record.Kind switch
        {
            "plainText" => IheAssertionKind.PlainText,
            "stringList" => IheAssertionKind.StringList,
            "format" => IheAssertionKind.Format,
            "and" => IheAssertionKind.And,
            "or" => IheAssertionKind.Or,
            "not" => IheAssertionKind.Not,
            _ => throw new InvalidOperationException($"Embedded profile states an unknown assertion kind '{record.Kind}'."),
        };

        IReadOnlyList<string>? values = record.Values ?? (record.Text is null ? null : [record.Text]);
        StringComparer comparer = record.IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        return new IheAssertion(
            kind,
            record.Path,
            values?.ToHashSet(comparer),
            record.Regex is null
                ? null
                : new Regex(
                    record.Regex,
                    RegexOptions.NonBacktracking | (record.IgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None)),
            record.IgnoreCase,
            record.AtLeastOnce,
            !string.Equals(record.NotPresent, "fail", StringComparison.Ordinal),
            [.. (record.Operands ?? []).Select(ToAssertion)]);
    }

    /// <summary>
    /// The publisher's upper bound at a position, or null where it states no limit.
    /// </summary>
    /// <remarks>
    /// The profiles write <c>*</c> for unbounded and a decimal otherwise. Anything else is treated as unbounded,
    /// which is the reading that cannot make a conformant shape look inadmissible — the value's only consumer
    /// asks which shapes a profile admits. Parsed invariantly because this is a machine-readable artefact rather
    /// than anything a person typed in their own locale.
    /// </remarks>
    private static int? MaxOccurrencesOf(string? max)
        => int.TryParse(max, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bound) ? bound : null;

    /// <summary>
    /// The stored structure as the public shape, with each placement's segment name resolved.
    /// </summary>
    private static IReadOnlyList<IheStructureNode> BuildStructure(
        ProfileResource resource, IReadOnlyList<StructureNode> nodes)
        =>
        [
            .. nodes.Select(n => new IheStructureNode(
                n.Ref,
                n.Ref is null ? null : resource.Segments[n.Ref].Name,
                n.Usage,
                n.Min >= 1,
                MaxOccurrencesOf(n.Max),
                n.Children is null ? null : BuildStructure(resource, n.Children))),
        ];

    private static Func<BindingRecord, IheValueSetBinding> ToBinding(ProfileResource resource)
        => b => new IheValueSetBinding(
            b.Field, b.Component, b.ValueSet, resource.ValueSets![b.ValueSet].Codes.ToHashSet(StringComparer.Ordinal));

    private static string Key(string profileId, string messageType)
        => $"{profileId}|{messageType}";

    /// <summary>
    /// How a profile says which messages claim it: the descriptions of its own MSH-21 constraints.
    /// </summary>
    /// <remarks>
    /// The publisher's description carries the permitted universal ids verbatim, so two profiles describing
    /// MSH-21 identically are making the same claim and no message can tell them apart. Comparing the
    /// description rather than re-deriving the id list is deliberate: it is the publisher's own text, and a
    /// difference anywhere in it is a difference in what the profile admits.
    /// </remarks>
    private static string IdentifierClaimOf(IheMessageProfile profile)
        => string.Join(
            "\n",
            (profile.Constraints.GetValueOrDefault(Hl7Segments.Msh) ?? [])
                .Where(c => IheConstraintEvaluator.Targets(c.Assertion)
                    .Any(t => t.Field == MessageProfileIdentifierField))
                .Select(c => c.Description)
                .Order(StringComparer.Ordinal));

    private static FrozenDictionary<string, IReadOnlyList<IheMessageProfile>> Load()
    {
        Assembly assembly = typeof(IheMessageProfiles).GetTypeInfo().Assembly;
        Dictionary<string, List<IheMessageProfile>> loaded = [];
        Dictionary<string, string> sourceOf = [];

        foreach (string name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                || !name.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            using Stream stream = assembly.GetManifestResourceStream(name)!;
            ProfileResource resource = JsonSerializer.Deserialize<ProfileResource>(stream)
                ?? throw new InvalidOperationException($"Embedded profile '{name}' is malformed.");
            IheMessageProfile profile = Derive(resource);
            string key = Key(profile.ProfileId, profile.MessageType);

            // One profile id may publish several profiles for one message type — PCIM's [DEV-51] and [DEV-52]
            // are both ORU^R01^ORU_R01 — and the validator tells them apart by the profile identifier a message
            // carries in MSH-21. So several are allowed here, but only while each states a *different* claim on
            // that field: two that claim the same thing cannot be resolved by any message, and would fall back
            // to enumeration order silently.
            //
            // That is what still catches the acknowledgement profiles, which is what this guard was built for.
            // They are published per transaction and all declare Event="Varies", so they reduce to ACK^*^ACK,
            // and being one profile in seven copies they describe MSH-21 identically — or not at all.
            string claim = IdentifierClaimOf(profile);
            if (loaded.TryGetValue(key, out List<IheMessageProfile>? siblings))
            {
                IheMessageProfile? indistinguishable =
                    siblings.FirstOrDefault(s => string.Equals(IdentifierClaimOf(s), claim, StringComparison.Ordinal));
                if (indistinguishable is not null)
                {
                    throw new InvalidOperationException(
                        $"Embedded profiles '{name}' and '{sourceOf[$"{key}|{claim}"]}' both claim "
                        + $"'{profile.ProfileId}' / '{profile.MessageType}' and describe MSH-"
                        + $"{MessageProfileIdentifierField} identically, so no message can select between them."
                        + (claim.Length == 0 ? " Neither states an MSH-21 constraint at all." : string.Empty));
                }

                siblings.Add(profile);
            }
            else
            {
                loaded[key] = [profile];
            }

            sourceOf[$"{key}|{claim}"] = name;
        }

        return loaded.ToFrozenDictionary(e => e.Key, IReadOnlyList<IheMessageProfile> (e) => e.Value);
    }

    /// <summary>
    /// Whether the profile lets a message leave MSH-9.3 out — its own usage for that component is anything but
    /// required.
    /// </summary>
    /// <remarks>
    /// Read from the field's own components where the profile states them there, as IHE's do, and from the data
    /// type definition otherwise, as NIST's do — the same precedence the validator's walk takes. A profile stating
    /// neither is treated as requiring the component, which keeps an unqualified message away from a profile that
    /// never said it would accept one.
    /// </remarks>
    private static bool PermitsUnqualifiedSpelling(IheMessageProfile profile)
    {
        IheFieldUsage? msh9 = profile.FieldUsage.GetValueOrDefault(Hl7Segments.Msh)?
            .FirstOrDefault(f => f.Position == MessageTypeField);
        IReadOnlyList<IheComponentUsage>? components = msh9?.Components
            ?? (msh9?.Datatype is string id ? profile.Datatypes.GetValueOrDefault(id)?.Components : null);
        string? usage = components?.FirstOrDefault(c => c.Position == MessageStructureComponent)?.Usage;

        return usage is not null && !string.Equals(usage, IheMessageProfile.RequiredUsage, StringComparison.Ordinal);
    }

    private static FrozenDictionary<string, IReadOnlyList<IheMessageProfile>> IndexUnqualifiedSpellings()
        => Profiles.Value.Values
            .SelectMany(p => p)
            .Where(PermitsUnqualifiedSpelling)
            .GroupBy(p =>
            {
                string[] parts = p.MessageType.Split(MessageTypeSeparator);
                return Key(p.ProfileId, string.Join(MessageTypeSeparator, parts[0], parts[1]));
            })
            .ToFrozenDictionary(g => g.Key, IReadOnlyList<IheMessageProfile> (g) => [.. g]);

    #endregion

    #region Public Interface

    /// <summary>
    /// Every message profile this build embeds.
    /// </summary>
    /// <remarks>
    /// Exposed so a guard can range over what is actually embedded rather than over a list somebody remembered to
    /// keep up to date — a profile added to <c>Resources/ihe-profiles</c> is covered the moment it ships.
    /// </remarks>
    public static IReadOnlyCollection<IheMessageProfile> All
        => [.. Profiles.Value.Values.SelectMany(p => p)];

    /// <summary>
    /// How many message profiles this build embeds.
    /// </summary>
    public static int Count
        => All.Count;

    /// <summary>
    /// Every profile embedded for a message type under an applied conformance profile — empty when none is, in
    /// which case the caller falls back to the rules sourced by hand from the Technical Framework.
    /// <para>
    /// <b>Usually one, and not always.</b> PCIM publishes [DEV-51] and [DEV-52] as separate profiles for the
    /// same <c>ORU^R01^ORU_R01</c>, so a caller must choose; <c>Hl7Validator.ApplicableProfiles</c> does it by
    /// the profile identifier the message carries in MSH-21, and <c>Load</c> refuses to embed two that describe
    /// that field identically. Returning the set rather than picking here is what keeps that choice in the one
    /// place that has a message to make it with.
    /// </para>
    /// <para>
    /// An exact match wins. Failing that, a profile may be published for a message code and structure without
    /// naming a trigger event — the acknowledgement profile is, since one structure answers every trigger — and
    /// is stored with a wildcard in the event position. So <c>ACK^R01^ACK</c> and <c>ACK^R40^ACK</c> both resolve
    /// to <c>ACK^*^ACK</c>, while a profile that does name the event still takes precedence for that event.
    /// </para>
    /// <para>
    /// <b>A message leaving MSH-9.3 out finds a profile only where that profile permits it.</b> IHE PIX's feed
    /// marks the component optional, so <c>ADT^A01</c> is that feed's message as surely as
    /// <c>ADT^A01^ADT_A01</c> is, and is judged against the same usage. A profile requiring the component is not
    /// found this way: the MSH-9 pin reports the omission, and walking the profile too would report one defect
    /// twice.
    /// </para>
    /// </summary>
    public static IReadOnlyList<IheMessageProfile> FindAll(string profileId, string messageType)
    {
        if (Profiles.Value.TryGetValue(Key(profileId, messageType), out IReadOnlyList<IheMessageProfile>? exact))
        {
            return exact;
        }

        string[] parts = messageType.Split(MessageTypeSeparator);
        return parts.Length switch
        {
            3 => Profiles.Value.GetValueOrDefault(
                Key(profileId, string.Join(MessageTypeSeparator, parts[0], EventWildcard, parts[2]))) ?? [],
            2 => UnqualifiedSpellings.Value.GetValueOrDefault(Key(profileId, messageType))
                ?? UnqualifiedSpellings.Value.GetValueOrDefault(
                    Key(profileId, string.Join(MessageTypeSeparator, parts[0], EventWildcard)))
                ?? [],
            _ => [],
        };
    }

    #endregion
}
