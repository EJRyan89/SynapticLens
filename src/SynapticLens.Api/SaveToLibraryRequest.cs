namespace SynapticLens.Api;

/// <summary>
/// Save into the message library: either an existing source (by id) or raw content.
/// </summary>
public sealed record SaveToLibraryRequest(string Dir, string? FileName, string? SourceId, string? Content);
