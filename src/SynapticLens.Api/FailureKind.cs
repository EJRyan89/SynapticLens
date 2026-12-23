namespace SynapticLens.Api;

/// <summary>
/// Every failure the API names — the vocabulary a client composes its own sentence from.
/// </summary>
/// <remarks>
/// <para>
/// The wire contract, and so the one place the whole vocabulary is visible. A name reaches a client by one of two
/// roads: a refusal's, as the <c>kind</c> of the problem body answering the request, and a transport failure's,
/// as the <c>kind</c> of the <c>failure</c> a stream's or a receiver's descriptor holds. Both are this one
/// vocabulary, so a client keeps one catalogue.
/// </para>
/// <para>
/// Each domain names its own in a constants class of its own (<c>StreamRefusalKinds</c>,
/// <c>ReceiverRefusalKinds</c>, <c>GenerationRefusalKinds</c>, <c>EndpointRefusalKinds</c>, and Core's
/// <c>TransportFailureKinds</c>), because
/// <c>SynapticLens.Core</c> is protocol-agnostic and cannot hold a vocabulary naming templates and streams.
/// <c>FailureKindVocabularyTests</c> asserts this enum and those classes name exactly the same set, in both
/// directions, so neither side can gain a kind the other lacks. It is the only thing holding a descriptor's kind
/// inside this set: a descriptor is a domain record that cannot reference this enum, so its <c>kind</c> is a
/// string in the contract.
/// </para>
/// <para>
/// A member's name is its wire value — the <c>JsonStringEnumConverter</c> in <c>Program.cs</c> writes it — so
/// <b>renaming a member is a contract change</b> that a client's catalogue must follow.
/// </para>
/// </remarks>
public enum FailureKind
{
    /// <summary>
    /// No workspace is open under the requested id.
    /// </summary>
    UnknownWorkspace,

    /// <summary>
    /// No stream is registered under the requested id.
    /// </summary>
    UnknownStream,

    /// <summary>
    /// No template is registered under the requested id.
    /// </summary>
    UnknownTemplate,

    /// <summary>
    /// No source is registered under the requested id.
    /// </summary>
    UnknownSource,

    /// <summary>
    /// No receiver is registered under the requested id.
    /// </summary>
    UnknownReceiver,

    /// <summary>
    /// The requested message index falls outside the set that holds it.
    /// </summary>
    NoMessageAtIndex,

    /// <summary>
    /// The stream has no schedule, so there is nothing for a start to send.
    /// </summary>
    ScheduleRequired,

    /// <summary>
    /// The stream's schedule carries timing warnings that block a start until they are resolved.
    /// </summary>
    BlockingTimingWarnings,

    /// <summary>
    /// The stream has no transport configured, so there is nowhere for a start to send.
    /// </summary>
    TransportRequired,

    /// <summary>
    /// The stream is running, paused or listening, and what was asked for needs it stopped. Parameters:
    /// <c>status</c>.
    /// </summary>
    StreamNotStopped,

    /// <summary>
    /// The stream has no run to pause or resume. Parameters: <c>status</c>.
    /// </summary>
    StreamNotRunning,

    /// <summary>
    /// The receiver is listening or connected, and what was asked for needs it stopped. Parameters:
    /// <c>status</c>.
    /// </summary>
    ReceiverNotStopped,

    /// <summary>
    /// An import request carries neither content nor a file path that exists.
    /// </summary>
    ImportContentRequired,

    /// <summary>
    /// A generate request carries no specification to generate from.
    /// </summary>
    GenerationSpecRequired,

    /// <summary>
    /// The receiver has captured nothing, so there is no set to promote.
    /// </summary>
    NothingToPromote,

    /// <summary>
    /// A receiver was asked to hold fewer than one message in memory.
    /// </summary>
    CaptureCapacityInvalid,

    /// <summary>
    /// The requested received message has been let go to keep the capture within its capacity.
    /// </summary>
    MessageNoLongerHeld,

    /// <summary>
    /// A library request names no folder to act in.
    /// </summary>
    LibraryDirRequired,

    /// <summary>
    /// The library folder named does not exist.
    /// </summary>
    LibraryDirNotFound,

    /// <summary>
    /// A save request carries neither a source id nor content to write.
    /// </summary>
    LibrarySourceRequired,

    /// <summary>
    /// A save request names no file to write: the name is blank, or nothing is left of it once it is reduced to
    /// its leaf.
    /// </summary>
    LibraryFileNameRequired,

    /// <summary>
    /// The message type has no published structure, so nothing says what a message of it contains.
    /// </summary>
    UnknownMessageType,

    /// <summary>
    /// The message type is known, but the selected conformance target does not admit it.
    /// </summary>
    MessageTypeNotAdmitted,

    /// <summary>
    /// A local segment id is not three characters beginning with the reserved local prefix.
    /// </summary>
    LocalSegmentIdMalformed,

    /// <summary>
    /// A local segment id is listed twice, where a second instance is asked for through the instance counts.
    /// </summary>
    LocalSegmentListedTwice,

    /// <summary>
    /// An id offered as locally defined is one an applied profile defines, so it is not local here.
    /// </summary>
    LocalSegmentDefinedByProfile,

    /// <summary>
    /// The target publishes no structure for the type, so there is no position an optional segment could take.
    /// </summary>
    NoStructureForOptionalSegment,

    /// <summary>
    /// An optional segment id is listed twice, where a second instance is asked for through the instance counts.
    /// </summary>
    OptionalSegmentListedTwice,

    /// <summary>
    /// A generated message of this type already carries the segment, so it is not a position to add.
    /// </summary>
    OptionalSegmentAlreadyCarried,

    /// <summary>
    /// The profile marks every position it places the segment at as unusable.
    /// </summary>
    OptionalSegmentNotSupported,

    /// <summary>
    /// The profile does not place the segment anywhere in the message.
    /// </summary>
    OptionalSegmentNotPlaced,

    /// <summary>
    /// The profile places the segment at several positions, so naming it does not say which is meant.
    /// </summary>
    OptionalSegmentPlacedSeveralWays,

    /// <summary>
    /// This build cannot fill every field the profile requires of the segment.
    /// </summary>
    OptionalSegmentNotFillable,

    /// <summary>
    /// Each segment can be generated alone, but the combination is not a shape the profiles admit.
    /// </summary>
    OptionalSegmentCombinationNotAdmitted,

    /// <summary>
    /// The instance counts name the same segment twice, so neither count can be the one meant.
    /// </summary>
    InstancesListedTwice,

    /// <summary>
    /// An instance count is below one.
    /// </summary>
    InstanceCountInvalid,

    /// <summary>
    /// An instance count names a segment the message does not carry exactly once.
    /// </summary>
    InstancesOfUncarriedSegment,

    /// <summary>
    /// An instance count is more than the segment's position admits under the conformance target.
    /// </summary>
    InstancesNotAdmitted,

    /// <summary>
    /// A Client-role endpoint dialled and every attempt failed. Parameters: <c>host</c>, <c>port</c>.
    /// </summary>
    ConnectFailed,

    /// <summary>
    /// A Client-role endpoint has no host to dial. Parameters: <c>protocol</c>.
    /// </summary>
    HostRequired,

    /// <summary>
    /// A Server-role endpoint was given a host that names no local address it can bind. Parameters: <c>host</c>.
    /// </summary>
    HostNotBindable,

    /// <summary>
    /// An encrypted Server-role endpoint has no certificate to present.
    /// </summary>
    ServerCertificateUnavailable,

    /// <summary>
    /// A Server-role endpoint did not bind within the time allowed. Parameters: <c>seconds</c>.
    /// </summary>
    BindTimedOut,

    /// <summary>
    /// An HTTP body larger than the transport's bound was refused. Parameters: <c>maxBytes</c>.
    /// </summary>
    MessageTooLarge,

    /// <summary>
    /// An endpoint was configured as encrypted over a protocol this application cannot encrypt. Parameters:
    /// <c>protocol</c>.
    /// </summary>
    EncryptionUnsupported,

    /// <summary>
    /// The peer closed the connection while this side still needed it. Parameters: <c>remote</c>.
    /// </summary>
    PeerClosed,
}
