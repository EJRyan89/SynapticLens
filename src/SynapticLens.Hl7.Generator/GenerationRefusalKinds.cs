namespace SynapticLens.Hl7.Generator;

/// <summary>
/// The names this domain gives its refusals, for a renderer to compose a sentence from.
/// </summary>
/// <remarks>
/// <para>
/// Constants rather than an enum because <c>RefusalException.Kind</c> is a string — see the reason there. The
/// host that answers these holds its own vocabulary of every kind the API can return, and a test asserts the two
/// sets are equal in both directions, so a kind added here without a wire name fails the build.
/// </para>
/// <para>
/// <b>These kinds carry no parameters yet</b>, so a renderer shows the refusal's own English sentence for them.
/// The sentences here are the most intricate in the codebase — lists of segment ids, profile names, the shapes a
/// target admits — and naming them is what unblocks translating the rest. Giving them parameters is a later
/// change that needs no second contract change, because the sentence rides along as <c>detail</c> either way.
/// </para>
/// </remarks>
public static class GenerationRefusalKinds
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The message type has no published structure, so nothing says what a message of it contains.
    /// </summary>
    public const string UnknownMessageType = "UnknownMessageType";

    /// <summary>
    /// The message type is known, but the selected conformance target does not admit it.
    /// </summary>
    public const string MessageTypeNotAdmitted = "MessageTypeNotAdmitted";

    /// <summary>
    /// A local segment id is not three characters beginning with the reserved local prefix.
    /// </summary>
    public const string LocalSegmentIdMalformed = "LocalSegmentIdMalformed";

    /// <summary>
    /// A local segment id is listed twice, where a second instance is asked for through the instance counts.
    /// </summary>
    public const string LocalSegmentListedTwice = "LocalSegmentListedTwice";

    /// <summary>
    /// An id offered as locally defined is one an applied profile defines, so it is not local here.
    /// </summary>
    public const string LocalSegmentDefinedByProfile = "LocalSegmentDefinedByProfile";

    /// <summary>
    /// The target publishes no structure for the type, so there is no position an optional segment could take.
    /// </summary>
    public const string NoStructureForOptionalSegment = "NoStructureForOptionalSegment";

    /// <summary>
    /// An optional segment id is listed twice, where a second instance is asked for through the instance counts.
    /// </summary>
    public const string OptionalSegmentListedTwice = "OptionalSegmentListedTwice";

    /// <summary>
    /// A generated message of this type already carries the segment, so it is not a position to add.
    /// </summary>
    public const string OptionalSegmentAlreadyCarried = "OptionalSegmentAlreadyCarried";

    /// <summary>
    /// The profile marks every position it places the segment at as unusable.
    /// </summary>
    public const string OptionalSegmentNotSupported = "OptionalSegmentNotSupported";

    /// <summary>
    /// The profile does not place the segment anywhere in the message.
    /// </summary>
    public const string OptionalSegmentNotPlaced = "OptionalSegmentNotPlaced";

    /// <summary>
    /// The profile places the segment at several positions, so naming it does not say which is meant.
    /// </summary>
    public const string OptionalSegmentPlacedSeveralWays = "OptionalSegmentPlacedSeveralWays";

    /// <summary>
    /// This build cannot fill every field the profile requires of the segment.
    /// </summary>
    public const string OptionalSegmentNotFillable = "OptionalSegmentNotFillable";

    /// <summary>
    /// Each segment can be generated alone, but the combination is not a shape the profiles admit.
    /// </summary>
    public const string OptionalSegmentCombinationNotAdmitted = "OptionalSegmentCombinationNotAdmitted";

    /// <summary>
    /// The instance counts name the same segment twice, so neither count can be the one meant.
    /// </summary>
    public const string InstancesListedTwice = "InstancesListedTwice";

    /// <summary>
    /// An instance count is below one.
    /// </summary>
    public const string InstanceCountInvalid = "InstanceCountInvalid";

    /// <summary>
    /// An instance count names a segment the message does not carry exactly once, so there is no one segment to
    /// repeat.
    /// </summary>
    public const string InstancesOfUncarriedSegment = "InstancesOfUncarriedSegment";

    /// <summary>
    /// An instance count is more than the segment's position admits under the conformance target.
    /// </summary>
    public const string InstancesNotAdmitted = "InstancesNotAdmitted";

    #endregion
}
