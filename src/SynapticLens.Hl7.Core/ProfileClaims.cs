using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Which conformance profiles a message identifies itself as following, through the message profile identifier in
/// MSH-21 — and so which conformance target a message set claims.
/// </summary>
/// <remarks>
/// <b>One test, two readers.</b> The validator asks it which of several applicable profiles governs one message;
/// the source library asks it which target a whole set claims, so the Validator can offer it. Kept in one place so
/// the two can never disagree: a set is only ever offered the target its messages would then be judged by.
/// <para>
/// <b>Only a profile that publishes an MSH-21 constraint can be claimed.</b> That is every IHE PCD transaction and
/// no IHE ITI profile — ITI publishes none, so nothing in an ITI message says which transaction it follows, and a
/// set of them claims no target. That is the answer, not a gap to fill with a guess from the message type.
/// </para>
/// </remarks>
public static class ProfileClaims
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The catalogued profiles <paramref name="msg"/> claims — those that publish an MSH-21 constraint for its
    /// message type and whose constraint it satisfies.
    /// </summary>
    private static IEnumerable<IheProfileInfo> ProfilesClaimedBy(ParsedMessage msg)
    {
        string[]? msh = msg.Segment(Hl7Segments.Msh);
        if (msh is null)
        {
            return [];
        }

        return IheProfileCatalogue.Known.Where(info =>
            IheMessageProfiles.FindAll(info.Id, msg.MsgType)
                .Any(profile => IdentifyingConstraints(profile).Length > 0 && Claims(profile, msg, msh)));
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The field carrying the message profile identifier.
    /// </summary>
    public const int IdentifierField = 21;

    /// <summary>
    /// Whether the message claims this profile, tested by the profile's own MSH-21 constraint.
    /// </summary>
    /// <remarks>
    /// The publisher states which profile identifiers its transaction may carry, so that constraint <em>is</em>
    /// the membership test and running it beats comparing MSH-21 against one catalogued string: IDCO's admits
    /// two OIDs and IPEC's admits two, so a literal comparison would misfile a conformant message that used the
    /// second. An unvalued MSH-21 is rejected up front rather than left to the constraint, which is written to
    /// pass when the field is absent — presence being the usage rules' concern — and would therefore have every
    /// candidate profile claiming a message that identifies none of them.
    /// </remarks>
    /// <param name="profile">The candidate profile.</param>
    /// <param name="msg">The message.</param>
    /// <param name="msh">The message's MSH fields, as the constraint evaluator reads them.</param>
    public static bool Claims(IheMessageProfile profile, ParsedMessage msg, IReadOnlyList<string> msh)
    {
        if (string.IsNullOrEmpty(msg.Field(Hl7Segments.Msh, IdentifierField)))
        {
            return false;
        }

        IheConstraint[] identifying = IdentifyingConstraints(profile);

        return identifying.Length > 0
            && identifying.All(c =>
                IheConstraintEvaluator.HoldsForSegment(c.Assertion, Hl7Segments.Msh, msh, msg.Encoding));
    }

    /// <summary>
    /// The profile's own constraints on MSH-21 — how its publisher says which messages claim it. None for a profile
    /// published without one, as every IHE ITI profile is.
    /// </summary>
    public static IheConstraint[] IdentifyingConstraints(IheMessageProfile profile)
        =>
        [
            .. (profile.Constraints.GetValueOrDefault(Hl7Segments.Msh) ?? [])
                .Where(c => IheConstraintEvaluator.Targets(c.Assertion).Any(t => t.Field == IdentifierField)),
        ];

    /// <summary>
    /// The conformance target <paramref name="messages"/> claims, or null when they claim none.
    /// </summary>
    /// <remarks>
    /// The profiles at least one message claims, each once and in id order, over the HL7 version they are defined
    /// over. One claiming message is enough: the rest of a set identifying nothing does not cancel what the others
    /// say. Two cases claim no target rather than guess — no message identifying a catalogued profile, and claimed
    /// profiles defined over different versions, which no single target can host.
    /// </remarks>
    /// <param name="messages">The message set.</param>
    public static Hl7Standard? ClaimedTarget(IReadOnlyList<ParsedMessage> messages)
    {
        IheProfileInfo[] claimed =
        [
            .. messages
                .SelectMany(ProfilesClaimedBy)
                .DistinctBy(info => info.Id, StringComparer.Ordinal)
                .OrderBy(info => info.Id, StringComparer.Ordinal),
        ];
        if (claimed.Length == 0)
        {
            return null;
        }

        Hl7Version[] versions = [.. claimed.Select(info => info.DefinedOverVersion).OfType<Hl7Version>().Distinct()];

        return versions.Length > 1
            ? null
            : new Hl7Standard(
                versions.Length == 1 ? versions[0] : Hl7Standard.Default.Version,
                [.. claimed.Select(info => new AppliedProfile(info.Id))]);
    }

    #endregion
}
