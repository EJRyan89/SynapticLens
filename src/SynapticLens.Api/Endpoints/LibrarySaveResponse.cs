namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Result of saving a message into the library folder: the full path written and its file name.
/// </summary>
public sealed record LibrarySaveResponse(string FilePath, string FileName);
