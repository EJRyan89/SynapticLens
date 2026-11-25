using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// How many instances of a segment a profile's structure admits where a message would carry it.
/// </summary>
/// <remarks>
/// The number the generator bounds a repeated segment by. Read at the node the ordering walk actually lands the
/// segment on, because a name can occupy several positions with different bounds — [PCD-01] places <c>OBX</c> in
/// <c>PATIENT</c> and again in <c>OBSERVATION</c> — and a bound read anywhere else describes a position the message
/// does not use.
/// <para>
/// Unit tests rather than conformance ones, for the reason <see cref="ProfileOptionalPlacementTests"/> gives: no
/// external document mandates that we read a structure this way.
/// </para>
/// </remarks>
public class ProfileInstanceCapacityTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The one profile <paramref name="profileId"/> publishes for <paramref name="messageType"/>.
    /// </summary>
    private static IheMessageProfile Profile(string profileId, string messageType)
        => Assert.Single(IheMessageProfiles.FindAll(profileId, messageType));

    /// <summary>
    /// IHE PCD DEC's [PCD-01].
    /// </summary>
    private static IheMessageProfile Dec()
        => Profile(IheProfileCatalogue.PcdDec, "ORU^R01^ORU_R01");

    /// <summary>
    /// IHE PAM's [ITI-31] admission.
    /// </summary>
    private static IheMessageProfile PamAdmit()
        => Profile(IheProfileCatalogue.ItiPamEncounter, "ADT^A01^ADT_A01");

    /// <summary>
    /// What the structure admits for each segment of a message carrying these.
    /// </summary>
    private static IReadOnlyDictionary<string, int?> Capacities(
        IheMessageProfile profile, IReadOnlyList<string> required, params string[] optional)
    {
        Assert.True(profile.TryReadInstanceCapacities(required, optional, out IReadOnlyDictionary<string, int?> read));
        return read;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// An observation opens its own <c>OBSERVATION</c> group, which repeats without bound, so repeating the OBX is
    /// repeating the group — while the order and the patient each sit where the structure admits one.
    /// </summary>
    [Fact]
    public void AnObservationRepeatsWithoutBoundWhereItOpensARepeatingGroup()
    {
        IReadOnlyDictionary<string, int?> read =
            Capacities(Dec(), [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx]);

        Assert.Null(read[Hl7Segments.Obx]);
        Assert.Equal(1, read[Hl7Segments.Pid]);

        // ORDER_OBSERVATION repeats too, but the observations sit inside it: a second OBR would open an order the
        // OBX then leaves, so a run of OBR is bounded by its own node rather than by its group.
        Assert.Equal(1, read[Hl7Segments.Obr]);
    }

    /// <summary>
    /// A bound the profile states on the segment itself is the bound: [PCD-01] admits three next of kin.
    /// </summary>
    [Fact]
    public void ASegmentsOwnBoundIsReadWhereItsGroupDoesNotRepeat()
        => Assert.Equal(3, Capacities(Dec(), [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx], "NK1")["NK1"]);

    [Fact]
    public void AnUnboundedOptionalSegmentReadsAsUnbounded()
    {
        IReadOnlyDictionary<string, int?> read =
            Capacities(PamAdmit(), [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pv1], "NK1");

        Assert.Null(read["NK1"]);
        Assert.Equal(1, read[Hl7Segments.Pid]);
        Assert.Equal(1, read[Hl7Segments.Evn]);
    }

    /// <summary>
    /// A link's two patients are two instances of a <c>PATIENT</c> group the profile bounds at exactly two, which
    /// is what the second PID is — so the capacity is the group's, not the segment's one.
    /// </summary>
    [Fact]
    public void ALinksPatientsAreBoundedByTheirGroup()
    {
        IheMessageProfile link = Profile(IheProfileCatalogue.ItiPamIdentity, "ADT^A24^ADT_A24");

        Assert.Equal(2, Capacities(link, [Hl7Segments.Evn, Hl7Segments.Pid, Hl7Segments.Pid])[Hl7Segments.Pid]);
    }

    [Fact]
    public void ARunWithinCapacityOrdersInPlace()
    {
        Assert.True(Dec().TryOrderSegments(
            [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx, Hl7Segments.Obx, Hl7Segments.Obx],
            new Dictionary<string, int> { ["NK1"] = 3 },
            out IReadOnlyList<string> ordered));

        Assert.Equal(
            [Hl7Segments.Pid, "NK1", "NK1", "NK1", Hl7Segments.Obr, Hl7Segments.Obx, Hl7Segments.Obx, Hl7Segments.Obx],
            ordered);
    }

    [Fact]
    public void AnOptionalRunPastItsBoundDoesNotOrder()
        => Assert.False(Dec().TryOrderSegments(
            [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx],
            new Dictionary<string, int> { ["NK1"] = 4 },
            out _));

    [Fact]
    public void ARequiredRunPastItsBoundDoesNotOrder()
        => Assert.False(Dec().TryOrderSegments(
            [Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obr, Hl7Segments.Obx],
            new Dictionary<string, int>(),
            out _));

    #endregion
}
