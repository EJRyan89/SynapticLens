using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// How <see cref="Hl7MessageStructures"/> resolves a message type to an entry. The map's <em>contents</em> are an
/// external fact and are pinned by the conformance suite; this is the lookup itself, which is ours.
/// </summary>
/// <remarks>
/// Every case here is a way the lookup silently answered "unknown" for a message it holds an entry for, and an
/// unknown type is not checked — so the failure was a validator that quietly stopped validating rather than one
/// that reported wrongly. `Hl7Validator` reduces MSH-9 itself before calling, which is what makes these
/// boundary defences invisible to the conformance tests: planting against them left those green.
/// </remarks>
public class MessageStructureLookupTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData("ADT^A01")]           // the key itself
    [InlineData("ADT^A01^ADT_A01")]   // fully qualified, which is what MSH-9 verbatim gives you
    [InlineData("adt^a01^adt_a01")]   // and case-insensitively
    public void AQualifiedMessageTypeResolvesToTheSameEntryAsItsCodeAndEvent(string msgType)
        => Assert.Equal(["EVN", "PID", "PV1"], Hl7MessageStructures.RequiredSegments(msgType));

    [Fact]
    public void AnEntryKeyedByMessageCodeAloneIsFoundThroughATriggerEvent()
    {
        // ACK is the entry with no trigger event in its key, while the acknowledgement answering an ORU^R01
        // carries ACK^R01^ACK. Without the fallback to the code, every acknowledgement we emit is "unknown".
        Assert.Equal(["MSA"], Hl7MessageStructures.RequiredSegments("ACK^R01^ACK"));
        Assert.Equal("ACK", Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, "ACK^R01^ACK"));
    }

    [Fact]
    public void AnUnknownTypeResolvesToNullRatherThanAnEmptyAnswer()
    {
        // Null is "no entry"; an empty list would read as "requires nothing", which is a verdict rather than a
        // silence and would let an unsupported type pass as checked.
        Assert.Null(Hl7MessageStructures.RequiredSegments("XYZ^Z99^XYZ_Z99"));
        Assert.Null(Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, "XYZ^Z99^XYZ_Z99"));
    }

    /// <summary>
    /// The everyday ADT events resolve to the structure the standard states, expected values written out.
    /// </summary>
    /// <remarks>
    /// Independent literals rather than a comparison against the map, so a wrong entry fails here instead of
    /// agreeing with itself. Each was read in two places that agree — HL7 Table 0354 in Chapter 2, and the
    /// qualified form heading the trigger's own abstract message syntax in Chapter 3 — in both editions.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A02", "ADT_A02")]
    [InlineData("ADT^A03", "ADT_A03")]
    [InlineData("ADT^A05", "ADT_A05")]
    [InlineData("ADT^A11", "ADT_A09")]
    [InlineData("ADT^A12", "ADT_A12")]
    public void TheEverydayAdtEventsResolveToTheirSourcedStructure(string msgType, string expected)
        => Assert.Equal(expected, Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, msgType));

    /// <summary>
    /// IHE PAM [ITI-30]'s link, unlink and identifier change resolve to the structures v2.5.1 Chapter 3 states.
    /// </summary>
    /// <remarks>
    /// Read in v2.5.1 alone, so asserted against it alone. The identifier change is the many-to-one case:
    /// <c>ADT^A47</c> is carried by <c>ADT_A30</c>, not a structure named for its own trigger.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A24", "ADT_A24")]
    [InlineData("ADT^A37", "ADT_A37")]
    [InlineData("ADT^A47", "ADT_A30")]
    public void ThePatientIdentityEventsResolveToTheirSourcedStructure(string msgType, string expected)
        => Assert.Equal(expected, Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V251, msgType));

    /// <summary>
    /// Cancelling a discharge carries the <em>admit</em> structure, which is not a typo.
    /// </summary>
    /// <remarks>
    /// Split out and asserted alone because it is the entry a reader will assume is wrong and "correct" to
    /// <c>ADT_A13</c>. Cancelling a discharge returns the patient to the admitted state, so HL7 gives it the
    /// admit structure — the same many-to-one shape <c>A04</c> and <c>A08</c> already have with
    /// <c>ADT_A01</c>, and the reason a structure code cannot be derived from its trigger event.
    /// </remarks>
    [Fact]
    public void CancellingADischargeCarriesTheAdmitStructure()
        => Assert.Equal("ADT_A01", Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, "ADT^A13"));

    /// <summary>
    /// A structure alone claims nothing about required segments, and offers nothing to the Generator.
    /// </summary>
    /// <remarks>
    /// The scope line of the change that added these, made assertable. <c>MSH-MessageStructure</c> reads the
    /// structure map directly, while <c>KnownTypes</c> and <c>GeneratableTypes</c> both derive from the
    /// required-segment map — so widening one deliberately does not widen the others. Adding these to
    /// <c>RequiredByType</c> instead would claim required segments this change never sourced and would put the
    /// Generator on the hook to synthesise them.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A05")]
    [InlineData("ADT^A12")]
    public void AStructureOnlyTypeIsNeitherRequiredSegmentCheckedNorGeneratable(string msgType)
    {
        Assert.Null(Hl7MessageStructures.RequiredSegments(msgType));
        Assert.DoesNotContain(msgType, Hl7MessageStructures.KnownTypes);
        Assert.DoesNotContain(msgType, Hl7MessageStructures.GeneratableTypes);
    }

    /// <summary>
    /// Two entries exist only in the hand-sourced map, and the import would answer null for both.
    /// </summary>
    /// <remarks>
    /// <c>ORU^R40</c> is IHE ACM's [PCD-04] and appears in no HL7 chapter; <c>ACK</c> is keyed by message code
    /// alone because Table 0354's own Events cell for it reads "Varies", which the import refuses rather than
    /// guesses at. Deleting the hand-sourced map in favour of the table loses both, which is what this pins.
    /// <para>
    /// <b>It does not pin the precedence, and saying so matters.</b> The two sources are asserted to agree
    /// wherever they overlap, and these two are the only entries either has alone — so consulting the import
    /// first would give the identical answer everywhere. Planting the reversed order failed nothing. The
    /// hand-map-first ordering is kept as a safety property for the day an import disagrees with a cited entry,
    /// not because anything observable rests on it today.
    /// </para>
    /// </remarks>
    [Fact]
    public void TwoEntriesExistOnlyInTheHandSourcedMap()
    {
        Assert.Equal("ORU_R40", Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, "ORU^R40"));
        Assert.Equal("ACK", Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, "ACK^R01^ACK"));

        // The half that makes the assertions above mean something: the import has neither, so those answers can
        // only have come from the hand-sourced map.
        Assert.Null(Hl7Definitions.Default.MessageStructure(Hl7Version.V26, "ORU^R40"));
        Assert.Null(Hl7Definitions.Default.MessageStructure(Hl7Version.V26, "ACK"));
    }

    /// <summary>
    /// Where both sources speak, they agree — asserted rather than assumed.
    /// </summary>
    /// <remarks>
    /// The seventeen hand-sourced entries were read from Table 0354 and the per-trigger chapter sections before
    /// the table was imported. This compares them against what the import now yields, so a disagreement is a
    /// finding about the import rather than something to reconcile quietly. <c>ACK</c> and <c>ORU^R40</c> are
    /// excluded because the table does not carry them, which is the point of the test above.
    /// </remarks>
    [Theory]
    [InlineData("ADT^A01")]
    [InlineData("ADT^A02")]
    [InlineData("ADT^A03")]
    [InlineData("ADT^A04")]
    [InlineData("ADT^A05")]
    [InlineData("ADT^A08")]
    [InlineData("ADT^A11")]
    [InlineData("ADT^A12")]
    [InlineData("ADT^A13")]
    [InlineData("ADT^A28")]
    [InlineData("ADT^A31")]
    [InlineData("ADT^A40")]
    [InlineData("ORM^O01")]
    [InlineData("ORU^R01")]
    [InlineData("MDM^T02")]
    [InlineData("QBP^Q22")]
    [InlineData("QBP^Q23")]
    public void TheImportedTableAgreesWithEveryHandSourcedEntryItCovers(string msgType)
        => Assert.Equal(
            Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, msgType),
            Hl7Definitions.Default.MessageStructure(Hl7Version.V26, msgType));

    /// <summary>
    /// Types no hand-sourced entry ever covered now resolve, from the imported table.
    /// </summary>
    /// <remarks>
    /// Independent literals, and drawn from across the standard rather than one chapter: an observation, two
    /// further admits, a scheduling notice, a master-file update, a financial transaction and an immunisation.
    /// </remarks>
    [Theory]
    [InlineData("ORU^R30", "ORU_R30")]
    [InlineData("ADT^A06", "ADT_A06")]
    [InlineData("ADT^A17", "ADT_A17")]
    [InlineData("SIU^S12", "SIU_S12")]
    [InlineData("MFN^M02", "MFN_M02")]
    [InlineData("DFT^P03", "DFT_P03")]
    [InlineData("VXU^V04", "VXU_V04")]
    public void ATypeOnlyTheImportedTableCoversResolves(string msgType, string expected)
        => Assert.Equal(expected, Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, msgType));

    /// <summary>
    /// Which structure carries a trigger event is version-keyed, and the two editions genuinely disagree once.
    /// </summary>
    /// <remarks>
    /// <c>ADT^A55</c> is the single entry the two tables answer differently — <c>ADT_A52</c> under v2.5.1 and
    /// <c>ADT_A54</c> under v2.6, out of 325 they share. One case is enough to prove the keying, and it is worth
    /// knowing it is the only one: a lookup serving one edition's table for the other would be right 324 times.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, "ADT_A52")]
    [InlineData(Hl7Version.V26, "ADT_A54")]
    public void TheStructureCarryingATriggerEventFollowsTheTargetsEdition(Hl7Version version, string expected)
        => Assert.Equal(expected, Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, version, "ADT^A55"));

    /// <summary>
    /// The imported table is present and plausible for each edition.
    /// </summary>
    /// <remarks>
    /// A floor rather than an exact count, matching what the importer itself enforces: an exact figure fails on
    /// every legitimate re-import, while a collapse to nothing is the failure worth catching. The shape check is
    /// the other half — a structure code is three characters, an underscore and three more.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    public void EachEditionCarriesItsMessageStructureTable(Hl7Version version)
    {
        Assert.True(
            Hl7Definitions.Default.MessageStructureCount(version) >= 300,
            $"{version} carries only {Hl7Definitions.Default.MessageStructureCount(version)} message structures");
        Assert.Matches("^[A-Z][A-Z0-9]{2}_[A-Z0-9]{3}$", Hl7Definitions.Default.MessageStructure(version, "ADT^A01"));
    }

    [Fact]
    public void EveryKnownTypeHasASourcedStructure()
    {
        // The two maps stay separate claims, and a type may legitimately be added to the required-segment map
        // before its structure can be sourced: MessageStructure then returns null and the type is simply not
        // structure-checked, which is the silence the map's remarks describe. ADT^A40 was that case until the
        // v2.5.1 standard was obtained.
        //
        // Nothing exhibits it today, and this records that rather than mandating it. If a future type
        // legitimately arrives without a sourced structure, this fails and the exclusion becomes a deliberate
        // edit here — which is the point, since the alternative is a gap nobody notices.
        string[] unsourced =
        [
            .. Hl7MessageStructures.KnownTypes.Where(t => Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, t) is null),
        ];

        Assert.Empty(unsourced);
    }

    [Theory]
    [InlineData("ADT^A01^ADT_A01", '^', "ADT^A01")]
    [InlineData("ADT#A01#ADT_A01", '#', "ADT^A01")] // wire text under its own encoding characters
    [InlineData("ADT^A01", '^', "ADT^A01")]
    [InlineData("ACK", '^', "ACK")]                 // one component: nothing to reduce
    public void AKeyIsAlwaysCatalogueSpelledWhateverSeparatorItWasReadWith(
        string messageType, char component, string expected)
        => Assert.Equal(expected, Hl7MessageStructures.KeyOf(messageType, component));

    /// <summary>
    /// With an edition's tables absent, the hand-sourced map still answers and Table 0354's own pairings do not.
    /// </summary>
    /// <remarks>
    /// <c>ADT^A06</c> is carried by the imported Table 0354 alone, and <c>ORU^R40</c> and <c>ACK</c> by the map
    /// alone — so this tells the two sources apart rather than asserting that something answered.
    /// </remarks>
    [Fact]
    public void WithoutTheTablesOnlyTheHandSourcedMapAnswers()
    {
        Assert.Equal("ADT_A06", Hl7MessageStructures.MessageStructure(Hl7Definitions.Default, Hl7Version.V26, "ADT^A06"));

        Assert.Null(Hl7MessageStructures.MessageStructure(Hl7Definitions.Empty, Hl7Version.V26, "ADT^A06"));
        Assert.Equal("ORU_R40", Hl7MessageStructures.MessageStructure(Hl7Definitions.Empty, Hl7Version.V26, "ORU^R40"));
        Assert.Equal("ACK", Hl7MessageStructures.MessageStructure(Hl7Definitions.Empty, Hl7Version.V26, "ACK^R01^ACK"));
    }

    #endregion
}
