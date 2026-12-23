using System.Reflection;
using SynapticLens.Api.Endpoints;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Generator;
using SynapticLens.Hl7.Receiver;
using SynapticLens.Hl7.Simulator;

namespace SynapticLens.Api.Tests;

/// <summary>
/// The kinds the domains name their refusals and transport failures with, and the <see cref="FailureKind"/>
/// vocabulary the contract publishes, are the same set — in both directions.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is the link in the chain no compiler holds.</b> A refusal's <c>Kind</c> is a string, because
/// <c>SynapticLens.Core</c> is protocol-agnostic and cannot own a vocabulary naming templates and streams, so
/// nothing stops a domain naming a kind the contract has never heard of — it would reach the renderer as an
/// unknown token and be shown as English, silently, which is the whole defect naming exists to close. A
/// descriptor's <c>failure.kind</c> is a string in the contract too, so for a transport failure this test is the
/// only link to the enum at all.
/// </para>
/// <para>
/// Every other link is held by something automatic: the enum reaches <c>openapi.json</c> through the build and
/// <c>schema.d.ts</c> through <c>api:types</c>, both drift-gated, and the renderer's catalogue is a
/// <c>Record</c> keyed by the generated union, so a kind with no entry fails <c>tsc</c>.
/// </para>
/// <para>
/// The expected set is written out as literals rather than derived from either side. A test that asked one side
/// to describe the other would pass on any two sets that happen to match, including two that are wrong the same
/// way; these literals are the third opinion that makes a rename show up as a failure.
/// </para>
/// </remarks>
public class FailureKindVocabularyTests
{
    #region Non-Public Data Members

    /// <summary>
    /// Every kind the API can answer with, named independently of both the enum and the domain constants.
    /// </summary>
    private static readonly string[] EveryKind =
    [
        "UnknownWorkspace",
        "UnknownStream",
        "UnknownTemplate",
        "UnknownSource",
        "UnknownReceiver",
        "NoMessageAtIndex",
        "ScheduleRequired",
        "BlockingTimingWarnings",
        "TransportRequired",
        "StreamNotStopped",
        "StreamNotRunning",
        "ReceiverNotStopped",
        "ImportContentRequired",
        "GenerationSpecRequired",
        "NothingToPromote",
        "CaptureCapacityInvalid",
        "MessageNoLongerHeld",
        "LibraryDirRequired",
        "LibraryDirNotFound",
        "LibrarySourceRequired",
        "LibraryFileNameRequired",
        "UnknownMessageType",
        "MessageTypeNotAdmitted",
        "LocalSegmentIdMalformed",
        "LocalSegmentListedTwice",
        "LocalSegmentDefinedByProfile",
        "NoStructureForOptionalSegment",
        "OptionalSegmentListedTwice",
        "OptionalSegmentAlreadyCarried",
        "OptionalSegmentNotSupported",
        "OptionalSegmentNotPlaced",
        "OptionalSegmentPlacedSeveralWays",
        "OptionalSegmentNotFillable",
        "OptionalSegmentCombinationNotAdmitted",
        "InstancesListedTwice",
        "InstanceCountInvalid",
        "InstancesOfUncarriedSegment",
        "InstancesNotAdmitted",
        "ConnectFailed",
        "HostRequired",
        "HostNotBindable",
        "ServerCertificateUnavailable",
        "BindTimedOut",
        "MessageTooLarge",
        "EncryptionUnsupported",
        "PeerClosed",
    ];

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The values of every public string constant on <paramref name="kinds"/>.
    /// </summary>
    private static IEnumerable<string> ConstantsOf(Type kinds)
        => kinds.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f is { IsLiteral: true, IsInitOnly: false } && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!);

    /// <summary>
    /// Every kind any domain names, gathered from the five constants classes.
    /// </summary>
    private static string[] DomainKinds()
        =>
        [
            .. ConstantsOf(typeof(StreamRefusalKinds)),
            .. ConstantsOf(typeof(ReceiverRefusalKinds)),
            .. ConstantsOf(typeof(GenerationRefusalKinds)),
            .. ConstantsOf(typeof(EndpointRefusalKinds)),
            .. ConstantsOf(typeof(TransportFailureKinds)),
        ];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TheContractPublishesExactlyTheKindsTheDomainsName()
    {
        Assert.Equal(EveryKind.Order(), Enum.GetNames<FailureKind>().Order());
        Assert.Equal(EveryKind.Order(), DomainKinds().Order());
    }

    [Fact]
    public void NoTwoDomainsNameTheSameKind()
    {
        // A duplicate would make one domain's failure indistinguishable from another's on the wire while both
        // tests above still passed, because a set comparison cannot see a repeat.
        string[] kinds = DomainKinds();
        Assert.Equal(kinds.Length, kinds.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void AKindIsWrittenAsItsOwnName()
    {
        // The constant's value is the wire token, so a constant whose value drifted from its name would rename a
        // kind for every client while reading correctly at every throw site.
        foreach (FieldInfo field in typeof(StreamRefusalKinds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Concat(typeof(ReceiverRefusalKinds).GetFields(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(GenerationRefusalKinds).GetFields(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(EndpointRefusalKinds).GetFields(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(TransportFailureKinds).GetFields(BindingFlags.Public | BindingFlags.Static)))
        {
            Assert.Equal(field.Name, (string)field.GetRawConstantValue()!);
        }
    }

    #endregion
}
