using System.Text.Json;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The one reader every embedded JSON Lines resource goes through — the HL7 tables and the MDC term set alike.
/// </summary>
/// <remarks>
/// Driven from hand-built sources rather than the resources. The committed files are well-formed by construction,
/// so the paths that handle a file which is not — a blank line, a line deserializing to nothing, a resource that
/// is not there — can only be reached this way, and until they are the resource layer's failure behaviour is
/// whatever the code happens to say.
/// </remarks>
public class EmbeddedJsonLinesTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A blank line is skipped rather than read as a record.
    /// </summary>
    /// <remarks>
    /// Deserializing a blank line throws rather than yielding nothing, so without the skip a single stray
    /// newline in a re-imported resource takes down every lookup over it — at first use, from a static
    /// initializer, which is the least legible place a failure can surface. The line handling is the same
    /// whatever the record type, so the source here carries the simplest one that can be written by hand.
    /// </remarks>
    [Fact]
    public void ABlankLineIsSkippedRatherThanRead()
    {
        using StringReader source = new("\"alpha\"\n\n\"beta\"\n");

        Assert.Equal(["alpha", "beta"], EmbeddedJsonLines.ReadLines<string>(source, "hand-built"));
    }

    /// <summary>
    /// A line that deserializes to nothing is refused, and the failure names the source it came from.
    /// </summary>
    /// <remarks>
    /// The alternative is a null in the table, which reaches a rule as an absent definition and reads there as
    /// <em>not claimed</em> — a wrong verdict rather than a failure. Naming the source is what makes the throw
    /// actionable: every embedded table and the term set are read through this, and the message is the only
    /// thing that says which.
    /// </remarks>
    [Fact]
    public void ALineThatDeserializesToNothingIsRefusedAndNamesItsSource()
    {
        using StringReader source = new("\"alpha\"\nnull\n");

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(
            () => EmbeddedJsonLines.ReadLines<string>(source, "hl7-v251-segments.jsonl"));

        Assert.Contains("hl7-v251-segments.jsonl", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A structurally malformed line fails rather than being skipped like a blank one.
    /// </summary>
    /// <remarks>
    /// The distinction the blank-line skip has to keep: absence of a record is tolerated, a record that cannot
    /// be read is not. A skip widened to cover both would drop rows out of an imported table silently.
    /// </remarks>
    [Fact]
    public void AMalformedLineFailsRatherThanBeingSkipped()
    {
        using StringReader source = new("\"alpha\"\n{\n");

        Assert.Throws<JsonException>(() => EmbeddedJsonLines.ReadLines<string>(source, "hand-built"));
    }

    /// <summary>
    /// A resource that is not embedded is refused by name, rather than read as empty.
    /// </summary>
    /// <remarks>
    /// An empty result is the dangerous reading: a table set that loaded nothing answers every lookup with
    /// "not claimed", so every rule reading it stands down and the validator reports a clean message it has not
    /// checked. A renamed resource or a dropped <c>EmbeddedResource</c> item is the realistic way to get here.
    /// </remarks>
    [Fact]
    public void AMissingResourceIsRefusedByName()
    {
        const string Missing = "SynapticLens.Hl7.Core.Resources.no-such-set.jsonl";

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(
            () => EmbeddedJsonLines.Read<string>(Missing));

        Assert.Contains(Missing, failure.Message, StringComparison.Ordinal);
    }

    #endregion
}
