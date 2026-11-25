namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of a library delete: whether a file was removed.
/// </summary>
public sealed record LibraryDeleteResponse(bool Deleted);
