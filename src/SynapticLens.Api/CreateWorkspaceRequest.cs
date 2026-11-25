namespace SynapticLens.Api;

/// <summary>
/// Request body for opening a workspace tab. A type-based default label is used when
/// <c>DisplayName</c> is null or blank.
/// </summary>
public sealed record CreateWorkspaceRequest(WorkspaceType Type, string? DisplayName);
