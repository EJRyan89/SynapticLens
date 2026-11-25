namespace SynapticLens.Api;

/// <summary>
/// Request body for renaming a workspace tab.
/// </summary>
public sealed record RenameWorkspaceRequest(string DisplayName);
