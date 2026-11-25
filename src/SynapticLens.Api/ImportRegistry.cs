using System.Collections.Concurrent;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api;

/// <summary>
/// An imported file or promoted capture in the shared, workspace-independent source library.
/// </summary>
/// <param name="SourceId">The library id, which is also the Simulator's template id.</param>
/// <param name="Name">The source's display name.</param>
/// <param name="Messages">The parsed set.</param>
/// <param name="Validation">The findings, under <paramref name="Standard"/>.</param>
/// <param name="Standard">
/// The target the source was registered against — the effective one the validator resolved, so the error counts
/// the library shows can say what they are a verdict against rather than read as a verdict in general.
/// </param>
/// <param name="TargetWarnings">
/// Parts of that target this build could not honour, empty when it honoured all of them.
/// <para>
/// Carried on the entry rather than only announced on the registering response, because
/// <paramref name="Validation"/> is <em>kept</em>: the library lists these findings as the source's error counts,
/// so a source registered under a target that was not fully applied sits there labelled with a verdict reached
/// under less than the operator selected. Re-validating it in the Validator then disagrees, with nothing to say
/// why. The shortfall has to outlive the request that caused it for the row to stop misleading.
/// </para>
/// </param>
/// <param name="ClaimedTarget">
/// The target the messages themselves claim in MSH-21 (<see cref="ProfileClaims.ClaimedTarget"/>), or null when
/// they claim none. A fact about the messages, independent of <paramref name="Standard"/> — which is why the
/// Validator can offer it.
/// </param>
public sealed record ImportEntry(
    string SourceId,
    string Name,
    IReadOnlyList<ParsedMessage> Messages,
    IReadOnlyList<ValidationResult> Validation,
    Hl7Standard Standard,
    IReadOnlyList<TargetWarning> TargetWarnings,
    Hl7Standard? ClaimedTarget);

/// <summary>
/// App-global pool of parsed message sets (imports + promoted captures). Both the Simulator (as
/// templates) and the Analyzer consume entries here, so any workspace can use any source.
/// </summary>
public sealed class ImportRegistry
{
    #region Non-Public Data Members

    private readonly ConcurrentDictionary<string, ImportEntry> _entries = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Raised after a source is added or removed.
    /// </summary>
    /// <remarks>
    /// Every open workspace's Sources list is a copy of this registry, and a copy nobody tells goes stale the moment
    /// another tab adds a source. The relay pushes this to the renderer as <c>SourcesChanged</c>. Raised here rather
    /// than by each endpoint that registers one, because this is the one place every registration passes through.
    /// </remarks>
    public event Action? Changed;

    /// <summary>
    /// Registers a new source under a freshly generated id and returns the created entry.
    /// </summary>
    /// <remarks>
    /// <paramref name="standard"/> is required rather than defaulted so a registration path cannot forget it:
    /// every caller here validates under a target, and one that omitted it would produce a source the library then
    /// describes wrongly with nothing failing. The shortfall is derived from it here rather than passed alongside,
    /// so the two cannot describe different targets. Pass the validator's resolved <c>Standard</c>, not the one the
    /// request named — the first is what the counts were reached under.
    /// </remarks>
    /// <param name="name">The display name.</param>
    /// <param name="messages">The parsed set.</param>
    /// <param name="validation">The findings under <paramref name="standard"/>.</param>
    /// <param name="standard">The effective target <paramref name="validation"/> was reached under.</param>
    public ImportEntry Add(
        string name,
        IReadOnlyList<ParsedMessage> messages,
        IReadOnlyList<ValidationResult> validation,
        Hl7Standard standard)
    {
        ImportEntry entry = new(
            Guid.NewGuid().ToString("N"),
            name,
            messages,
            validation,
            standard,
            standard.TargetWarnings(),
            ProfileClaims.ClaimedTarget(messages));
        _entries[entry.SourceId] = entry;
        Changed?.Invoke();
        return entry;
    }

    /// <summary>
    /// Returns the entry for <paramref name="sourceId"/>, or null if unknown.
    /// </summary>
    public ImportEntry? Get(string sourceId)
        => _entries.GetValueOrDefault(sourceId);

    /// <summary>
    /// Returns all registered sources.
    /// </summary>
    public IReadOnlyList<ImportEntry> List()
        => [.. _entries.Values];

    /// <summary>
    /// Removes the source with <paramref name="sourceId"/>; returns false if it was not present.
    /// </summary>
    public bool Remove(string sourceId)
    {
        bool removed = _entries.TryRemove(sourceId, out _);
        // A remove that found nothing changed nothing, and announcing it would send every open list to re-read.
        if (removed)
        {
            Changed?.Invoke();
        }

        return removed;
    }

    #endregion
}
