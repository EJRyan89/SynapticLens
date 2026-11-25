using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The reads the validator's rule families make over a segment already split into fields.
/// </summary>
/// <remarks>
/// Absence reads as <em>empty</em>, and that is load-bearing rather than tidy: every caller treats empty as "not
/// valued" and stays silent. A value-set binding on a component the message leaves out is the sharpest case — any
/// other placeholder would be judged as a code and reported as outside the value set.
/// </remarks>
public class SegmentFieldsTests
{
    #region Non-Public Data Members

    // OBX split as the parser leaves it: index N is field N. OBX-3 is a CWE triplet; OBX-5 carries no components.
    private static readonly string[] Obx = ["OBX", "1", "NM", "150456^MDC_PULS_OXIM_SAT_O2^MDC", "1.0.0.1", "98"];

    // PID-3 repeating, the *first* identifier carrying no assigning authority — so the repetition separator lands
    // inside what a component-first split would call component 1. The same shape ParsedMessageFieldTests uses.
    private static readonly string[] Pid = ["PID", "1", "", "12345~98765^^^HOSP"];

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void ReadsAFieldByItsPosition()
        => Assert.Equal("98", SegmentFields.FieldAt(Obx, 5));

    [Fact]
    public void AFieldPastTheEndOfTheSegmentReadsAsEmpty()
        => Assert.Equal(string.Empty, SegmentFields.FieldAt(Obx, 6));

    [Fact]
    public void ReadsAComponentByItsOneBasedPosition()
    {
        Assert.Equal("150456", SegmentFields.ComponentAt(Obx, 3, 1, EncodingChars.Default));
        Assert.Equal("MDC", SegmentFields.ComponentAt(Obx, 3, 3, EncodingChars.Default));
    }

    [Fact]
    public void AComponentPastTheEndOfTheFieldReadsAsEmpty()
        => Assert.Equal(string.Empty, SegmentFields.ComponentAt(Obx, 3, 4, EncodingChars.Default));

    [Fact]
    public void AComponentOfAnAbsentFieldReadsAsEmpty()
        => Assert.Equal(string.Empty, SegmentFields.ComponentAt(Obx, 20, 1, EncodingChars.Default));

    /// <summary>
    /// A repeating field is split on repetitions <em>before</em> components, so a component read is the first
    /// repetition's — the same order <see cref="ParsedMessage.Component"/> reads in.
    /// </summary>
    /// <remarks>
    /// For <c>12345~98765^^^HOSP</c> a component-first read returns <c>12345~98765</c>: a value that looks like
    /// an identifier and is two of them. The two readers answering the same question differently is what this
    /// pins — one of them walking occurrences and the other reading a segment by id does not make them free to
    /// disagree about where a component starts.
    /// </remarks>
    [Fact]
    public void ReadsTheFirstRepetitionsComponents()
    {
        Assert.Equal("12345", SegmentFields.ComponentAt(Pid, 3, 1, EncodingChars.Default));
        Assert.Equal(string.Empty, SegmentFields.ComponentAt(Pid, 3, 4, EncodingChars.Default));
    }

    [Fact]
    public void ReadsAComponentOfALaterRepetition()
        => Assert.Equal("HOSP", SegmentFields.ComponentOf(
            SegmentFields.RepetitionOf(SegmentFields.FieldAt(Pid, 3), 2, EncodingChars.Default), 4, EncodingChars.Default));

    [Fact]
    public void ARepetitionPastTheEndOfTheFieldReadsAsEmpty()
        => Assert.Equal(string.Empty, SegmentFields.RepetitionOf(SegmentFields.FieldAt(Pid, 3), 3, EncodingChars.Default));

    /// <summary>
    /// A component below one, which no HL7 path names, reads as empty rather than throwing.
    /// </summary>
    /// <remarks>
    /// The positions come from imported profile bindings rather than from this code, so a zero is data reaching
    /// a reader rather than a caller's mistake — and every caller here treats empty as "not valued".
    /// </remarks>
    [Fact]
    public void AComponentBelowOneReadsAsEmpty()
        => Assert.Equal(string.Empty, SegmentFields.ComponentAt(Obx, 3, 0, EncodingChars.Default));

    #endregion
}
