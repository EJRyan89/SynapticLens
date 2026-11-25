using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Reading one field out of a parsed message, safely.
/// </summary>
/// <remarks>
/// The accessor exists because three projects had each written this privately —
/// <c>DeviceTracker.Field</c>, <c>ReceiverEndpoint.Field</c> and <c>StreamInstance.ControlIdOf</c> — with three
/// different bounds-check idioms between them. Those are the cases pinned here: a segment that is not present
/// at all, and a position past the end of a short segment, are the two an inline read gets wrong.
/// <para>
/// It deliberately takes a <em>position</em> and offers no named accessors. Field positions are expected to
/// become profile-configurable (see the note in <c>Hl7Segments</c>), so a <c>ControlId</c> property would bake
/// MSH-10 into the model and be the wrong shape to migrate.
/// </para>
/// </remarks>
public class ParsedMessageFieldTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    // PID is deliberately short — five fields — so a read past its end has something real to run off.
    private const string Message =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|MSG00001|P|2.5\rPID|1||PAT7\r";

    // PID-3 as a CX composite: id ^ ^ ^ assigning authority ^ id type.
    private const string WithPatientIds =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|MSG00001|P|2.5\rPID|1||12345^^^HOSP^MR\r";

    // Two identifiers, the *first* of which carries no assigning authority — so the repetition separator lands
    // inside what a component-first split would call component 1.
    private const string WithRepeatingPatientId =
        "MSH|^~\\&|SendApp|SendFac|RecvApp|RecvFac|20240101120000||ADT^A01|MSG00001|P|2.5\rPID|1||12345~98765^^^HOSP\r";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ReadsAFieldByItsOneBasedPosition()
    {
        ParsedMessage message = _parser.Parse(Message);

        Assert.Equal("MSG00001", message.Field("MSH", 10));
        Assert.Equal("PAT7", message.Field("PID", 3));
    }

    /// <summary>
    /// MSH keeps the parser's normalisation: index N is field N, so MSH-1 is the field separator itself.
    /// </summary>
    /// <remarks>
    /// The one segment where a naive <c>split('|')</c> disagrees with this accessor, and the reason the smoke
    /// suite's own id reader carries a comment telling the next person not to "correct" it. Pinned here so the
    /// accessor cannot quietly adopt the other convention.
    /// </remarks>
    [Fact]
    public void MshPositionsLineUpWithFieldNumbers()
    {
        ParsedMessage message = _parser.Parse(Message);

        Assert.Equal("|", message.Field("MSH", 1));
        Assert.Equal("^~\\&", message.Field("MSH", 2));
        Assert.Equal("SendApp", message.Field("MSH", 3));
    }

    [Fact]
    public void PositionZeroIsTheSegmentId()
    {
        ParsedMessage message = _parser.Parse(Message);

        Assert.Equal("PID", message.Field("PID", 0));
    }

    /// <summary>
    /// A segment the message does not carry reads as empty rather than throwing.
    /// </summary>
    /// <remarks>
    /// Empty rather than null: every caller is putting the value into a string — a feed column, a device key, a
    /// correlation comparison — and each of the three helpers this replaces had already chosen empty. A nullable
    /// return would push the same defaulting back out to all of them.
    /// </remarks>
    [Fact]
    public void AnAbsentSegmentReadsAsEmpty()
    {
        ParsedMessage message = _parser.Parse(Message);

        Assert.Equal(string.Empty, message.Field("OBX", 5));
    }

    [Fact]
    public void APositionPastTheEndOfTheSegmentReadsAsEmpty()
    {
        ParsedMessage message = _parser.Parse(Message);

        // PID has four entries (id + three fields), so 9 is well past its end.
        Assert.Equal(string.Empty, message.Field("PID", 9));
    }

    /// <summary>
    /// A negative position reads as empty rather than throwing.
    /// </summary>
    /// <remarks>
    /// Not a hypothetical once positions come from configuration rather than from literals: an unset or
    /// sentinel position arriving as -1 should read as "not there", which is what every other absence does
    /// here, rather than taking down the feed that asked.
    /// </remarks>
    [Fact]
    public void ANegativePositionReadsAsEmpty()
    {
        ParsedMessage message = _parser.Parse(Message);

        Assert.Equal(string.Empty, message.Field("MSH", -1));
    }

    [Fact]
    public void ReadsAComponentOutOfACompositeField()
    {
        ParsedMessage message = _parser.Parse(WithPatientIds);

        Assert.Equal("12345", message.Component("PID", 3, 1));
        Assert.Equal("HOSP", message.Component("PID", 3, 4));
    }

    /// <summary>
    /// A repeating field is split on repetitions <em>before</em> components, so the first component is the first
    /// repetition's — not everything up to the first component separator.
    /// </summary>
    /// <remarks>
    /// The whole reason this accessor exists rather than <c>Hl7Path.Get</c>, which has no repetition support at
    /// all. For <c>12345~98765^^^HOSP</c> a component-first read returns <c>12345~98765</c>: a value that looks
    /// like an identifier, is not one, and would be shown as a patient's id. PID-3 repeats in real traffic, so
    /// this is the ordinary case rather than an exotic one.
    /// </remarks>
    [Fact]
    public void SplitsRepetitionsBeforeComponents()
    {
        ParsedMessage message = _parser.Parse(WithRepeatingPatientId);

        Assert.Equal("12345", message.Component("PID", 3, 1));
    }

    [Fact]
    public void AComponentPastTheEndOfTheFieldReadsAsEmpty()
    {
        ParsedMessage message = _parser.Parse(WithPatientIds);

        Assert.Equal(string.Empty, message.Component("PID", 3, 9));
    }

    /// <summary>
    /// A field with no component separator is its own first component.
    /// </summary>
    /// <remarks>
    /// The common shape in practice — a bare identifier with no assigning authority — and the one a
    /// split-and-index implementation gets right only by accident.
    /// </remarks>
    [Fact]
    public void AFieldWithNoComponentsIsItsOwnFirstComponent()
    {
        ParsedMessage message = _parser.Parse(Message);

        Assert.Equal("PAT7", message.Component("PID", 3, 1));
    }

    [Fact]
    public void AnAbsentSegmentHasNoComponents()
    {
        ParsedMessage message = _parser.Parse(Message);

        Assert.Equal(string.Empty, message.Component("OBX", 5, 1));
    }

    #endregion
}
