using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// HL7 Table 0001 as <see cref="AdministrativeSex"/> spells it, and the codes it maps to.
/// </summary>
/// <remarks>
/// A unit suite rather than the conformance one, by the three questions on <c>RequirementSource</c>: HL7 does
/// state the table, but no applied profile binds PID-8 to a value set and the validator makes no claim about the
/// field — so nothing a certifier would test rests on this. What it pins is a quality of our own engine: the
/// vocabulary the generator offers maps onto the table's codes, and every member maps onto exactly one.
/// </remarks>
public class AdministrativeSexCodesTests
{
    #region Public Interface

    /// <summary>
    /// Every member of the enum, so one added without a code fails here rather than at generation time.
    /// </summary>
    public static TheoryData<AdministrativeSex> EveryMember()
        => new([.. Enum.GetValues<AdministrativeSex>()]);

    #endregion

    #region Test Methods

    [Theory]
    [InlineData(AdministrativeSex.Female, "F")]
    [InlineData(AdministrativeSex.Male, "M")]
    [InlineData(AdministrativeSex.Other, "O")]
    [InlineData(AdministrativeSex.Unknown, "U")]
    [InlineData(AdministrativeSex.Ambiguous, "A")]
    [InlineData(AdministrativeSex.NotApplicable, "N")]
    public void EachMemberCarriesItsTable0001Code(AdministrativeSex sex, string expected)
        => Assert.Equal(expected, sex.WireValue());

    /// <summary>
    /// And the mapping is total and injective, which the row-by-row theory above cannot say on its own.
    /// </summary>
    /// <remarks>
    /// Total because an unmapped member throws rather than encoding as empty — an unvalued PID-8 reads as "not
    /// stated", so the failure would be silent. Injective because two members sharing a code would make the
    /// choice between them meaningless on the wire.
    /// </remarks>
    [Fact]
    public void TheCodesAreDistinctAndEveryMemberHasOne()
    {
        string[] codes = [.. Enum.GetValues<AdministrativeSex>().Select(AdministrativeSexCodes.WireValue)];

        Assert.DoesNotContain(codes, code => string.IsNullOrEmpty(code));
        Assert.Equal(codes.Length, codes.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [MemberData(nameof(EveryMember))]
    public void NoMemberEncodesToSomethingOtherThanASingleLetter(AdministrativeSex sex)
        => Assert.Equal(1, sex.WireValue().Length);

    #endregion
}
