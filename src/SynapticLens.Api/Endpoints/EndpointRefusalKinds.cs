namespace SynapticLens.Api.Endpoints;

/// <summary>
/// The names the endpoints give the refusals they raise themselves, rather than propagate from a domain.
/// </summary>
/// <remarks>
/// An endpoint refuses in its own words where the alternative is a domain's argument guard — a message about a
/// parameter, written for whoever wrote the call. These are those cases, and they are named the same way
/// everything else is so a renderer needs no second mechanism for them.
/// </remarks>
public static class EndpointRefusalKinds
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// No workspace is open under the requested id.
    /// </summary>
    public const string UnknownWorkspace = "UnknownWorkspace";

    /// <summary>
    /// No source is registered under the requested id.
    /// </summary>
    public const string UnknownSource = "UnknownSource";

    /// <summary>
    /// The requested message index falls outside the set that holds it.
    /// </summary>
    public const string NoMessageAtIndex = "NoMessageAtIndex";

    /// <summary>
    /// An import request carries neither content nor a file path that exists.
    /// </summary>
    public const string ImportContentRequired = "ImportContentRequired";

    /// <summary>
    /// A generate request carries no specification to generate from.
    /// </summary>
    public const string GenerationSpecRequired = "GenerationSpecRequired";

    /// <summary>
    /// The receiver has captured nothing, so there is no set to promote.
    /// </summary>
    public const string NothingToPromote = "NothingToPromote";

    /// <summary>
    /// A receiver was asked to hold fewer than one message in memory.
    /// </summary>
    public const string CaptureCapacityInvalid = "CaptureCapacityInvalid";

    /// <summary>
    /// The requested received message has been let go to keep the capture within its capacity.
    /// </summary>
    public const string MessageNoLongerHeld = "MessageNoLongerHeld";

    /// <summary>
    /// A library request names no folder to act in.
    /// </summary>
    public const string LibraryDirRequired = "LibraryDirRequired";

    /// <summary>
    /// The library folder named does not exist.
    /// </summary>
    public const string LibraryDirNotFound = "LibraryDirNotFound";

    /// <summary>
    /// A save request carries neither a source id nor content to write.
    /// </summary>
    public const string LibrarySourceRequired = "LibrarySourceRequired";

    /// <summary>
    /// A save request names no file to write: the name is blank, or nothing is left of it once it is reduced to
    /// its leaf.
    /// </summary>
    public const string LibraryFileNameRequired = "LibraryFileNameRequired";

    #endregion
}
