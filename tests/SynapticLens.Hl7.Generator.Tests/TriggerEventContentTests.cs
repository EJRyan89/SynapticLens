using SynapticLens.Hl7.Core;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// The per-trigger map's own contract, as distinct from what the generator does with it.
/// </summary>
/// <remarks>
/// Worth a file of its own because two of the three claims below are **unreachable through the generator**.
/// <c>Generate</c> refuses a message type outside <c>GeneratableTypesFor</c>, whose keys are the bare
/// <c>CODE^EVENT</c> form, so neither the qualified form nor an unknown trigger can arrive at
/// <c>BuildPv1</c> — and a stated contract nothing exercises is a stated contract nothing checks. Asserting it
/// here is what makes "qualified or not" true rather than merely written down.
/// </remarks>
public class TriggerEventContentTests
{
    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A fully qualified message type is answered like the bare one it reduces to.
    /// </summary>
    /// <remarks>
    /// The trap <c>Hl7MessageStructures</c> already paid for: MSH-9 is <c>CODE^EVENT^STRUCTURE</c> whenever the
    /// message names its structure, and the generator qualifies MSH-9 itself — so a lookup keyed on the raw
    /// value matches nothing and silently returns the default, with the *more* conformant form being the one
    /// that goes unanswered.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A04", "O")]
    [InlineData("ADT^A04^ADT_A01", "O")] // the structure is ADT_A01, which is not a typo — see StructureByType
    [InlineData("adt^a04", "O")]         // the map is case-insensitive, like every other HL7 lookup here
    [InlineData("ADT^A01^ADT_A01", "I")]
    public void ATriggerIsAnsweredWhicheverFormItArrivesIn(string msgType, string expected)
        => Assert.Equal(expected, TriggerEventContent.PatientClass(msgType));

    /// <summary>
    /// A trigger the map says nothing about gets the default rather than an exception.
    /// </summary>
    /// <remarks>
    /// Silence means "nothing specific is claimed", the same answer <c>MessageStructure</c> gives for a type
    /// whose structure could not be sourced. <c>ADT^A40</c> is the honest case — a real trigger with no entry,
    /// because its message carries no PV1 for an entry to describe.
    /// </remarks>
    [Theory]
    [InlineData(Hl7MessageTypes.AdtA40)]
    [InlineData("XYZ^Z99")]
    public void ATriggerWithNoEntryFallsBackToTheDefaultVisit(string msgType)
    {
        Assert.Equal("I", TriggerEventContent.PatientClass(msgType));
        Assert.True(TriggerEventContent.CarriesAdmitTime(msgType));
    }

    /// <summary>
    /// The admit time follows the trigger, not the patient class.
    /// </summary>
    /// <remarks>
    /// Stated as its own test because the two are separate fields on the entry and could have been one: an
    /// implementation deriving "admitted" from "class is inpatient" agrees with the map on every row it holds
    /// today, and would be wrong the moment an outpatient trigger needs a time.
    /// </remarks>
    [Fact]
    public void OnlyTheAdmissionIsTimed()
    {
        Assert.True(TriggerEventContent.CarriesAdmitTime(Hl7MessageTypes.AdtA01));
        Assert.False(TriggerEventContent.CarriesAdmitTime(Hl7MessageTypes.AdtA04));
    }

    /// <summary>
    /// A query trigger is named whichever form its message type arrives in.
    /// </summary>
    [Theory]
    [InlineData("QBP^Q22", "IHE PDQ Query")]
    [InlineData("QBP^Q22^QBP_Q21", "IHE PDQ Query")]
    [InlineData("QBP^Q23", "IHE PIX Query")]
    [InlineData("qbp^q23^qbp_q21", "IHE PIX Query")]
    public void AQueryTriggerIsNamedWhicheverFormItArrivesIn(string msgType, string expected)
        => Assert.Equal(expected, TriggerEventContent.QueryName(msgType));

    /// <summary>
    /// A trigger with no query entry is refused rather than given a name.
    /// </summary>
    /// <remarks>
    /// The opposite of the visit map's fallback, and deliberately: a query has no neutral name, so any default
    /// would put something other than the query's name in QPD-1.
    /// </remarks>
    [Theory]
    [InlineData(Hl7MessageTypes.AdtA01)]
    [InlineData("QBP^Q99")]
    public void ATriggerWithNoQueryEntryIsRefused(string msgType)
        => Assert.Throws<NotSupportedException>(() => TriggerEventContent.QueryName(msgType));

    #endregion
}
