using System.Collections.Concurrent;

namespace SynapticLens.Api;

/// <summary>
/// The tool a workspace tab hosts.
/// </summary>
public enum WorkspaceType
{
    /// <summary>
    /// Sends HL7 messages on a schedule.
    /// </summary>
    Simulator,

    /// <summary>
    /// Listens for and captures inbound HL7.
    /// </summary>
    Receiver,

    /// <summary>
    /// Runs analysis over a captured or imported source.
    /// </summary>
    Analyzer,

    /// <summary>
    /// Synthesizes a message set from a specification.
    /// </summary>
    Generator,

    /// <summary>
    /// Checks a message set against a conformance target.
    /// </summary>
    Validator
}

/// <summary>
/// An open workspace tab: its id, kind, and display label.
/// </summary>
public sealed record Workspace(Guid WorkspaceId, WorkspaceType Type, string DisplayName);

/// <summary>
/// Tracks open workspace tabs. Resource teardown on close is handled by the domain managers.
/// </summary>
public sealed class WorkspaceManager
{
    #region Non-Public Data Members

    private readonly ConcurrentDictionary<Guid, Workspace> _workspaces = new();

    #endregion

    #region Non-Public Properties/Methods

    // The enum name is the label in every case, so this is `ToString` with the shape kept for a type whose
    // display name ever needs to differ from its identifier.
    private static string DefaultName(WorkspaceType type)
        => type.ToString();

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates and registers a workspace of <paramref name="type"/>. A type-based default name is
    /// used when <paramref name="displayName"/> is null or blank.
    /// </summary>
    public Workspace Create(WorkspaceType type, string? displayName)
    {
        Guid id = Guid.NewGuid();
        string name = string.IsNullOrWhiteSpace(displayName) ? DefaultName(type) : displayName;
        Workspace workspace = new(id, type, name);
        _workspaces[id] = workspace;
        return workspace;
    }

    /// <summary>
    /// Returns all open workspaces.
    /// </summary>
    public IReadOnlyList<Workspace> List()
        => [.. _workspaces.Values];

    /// <summary>
    /// Whether a workspace is open under <paramref name="id"/>.
    /// </summary>
    public bool IsOpen(Guid id)
        => _workspaces.ContainsKey(id);

    /// <summary>
    /// Renames the workspace with <paramref name="id"/>; returns the updated record, or null if it
    /// does not exist.
    /// </summary>
    public Workspace? Rename(Guid id, string displayName)
    {
        if (!_workspaces.TryGetValue(id, out Workspace? workspace))
        {
            return null;
        }

        Workspace updated = workspace with { DisplayName = displayName };
        _workspaces[id] = updated;
        return updated;
    }

    /// <summary>
    /// Removes the workspace from tracking; returns false if it was not open. Domain resource
    /// teardown on close is handled separately by the domain managers.
    /// </summary>
    public bool Close(Guid id)
        => _workspaces.TryRemove(id, out _);

    #endregion
}
