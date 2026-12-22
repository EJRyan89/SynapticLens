namespace SynapticLens.Api;

/// <summary>
/// A file or folder path the local user chose, arriving in a request: a folder they configured, or a file they
/// picked to load. Never blank.
/// </summary>
/// <remarks>
/// <b>This type is a trust decision, and wrapping a value in it is where the decision is made.</b> The API listens
/// on loopback only and answers nothing without the per-launch <see cref="ApiToken"/>, which only the Electron
/// main process — or a browser-driven UI the user started with that token — can present. A path such a caller
/// sends is the user's own choice of where to read or write on their own machine, with their own permissions, so
/// the backend opens it as given rather than confining it: the library folder is a setting the renderer holds and
/// sends with every call, because the backend keeps no path state, and an import names whatever file the user
/// picked.
/// <para>
/// CodeQL's path-injection query, <c>synapticlens/cs/path-injection-io-abstractions</c>, treats a value passed to
/// <see cref="From"/> as no longer tainted, which is what makes this declaration rather than a dismissed alert the
/// record of that decision. So it is constructed at the endpoint, from the request field, and nowhere else: a
/// value that did not come from the user's own choice of path — a name inside a message, a peer's reply — must not
/// pass through here, and a request path that reaches the file system without it still raises an alert.
/// <c>CodeQLBarriersNameRealTypesTests</c> fails if the query stops naming this type.
/// </para>
/// </remarks>
public sealed class LocalUserPath
{
    #region Non-Public Properties/Methods

    private LocalUserPath(string value)
        => Value = value;

    #endregion

    #region Public Interface

    /// <summary>
    /// The path exactly as the user gave it: not trimmed, normalised or resolved.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Declares <paramref name="path"/> to be the local user's own choice of path, or returns null when it is
    /// blank, which is how a request says it names no path at all.
    /// </summary>
    /// <param name="path">A path taken from a request field the user filled.</param>
    public static LocalUserPath? From(string? path)
        => string.IsNullOrWhiteSpace(path) ? null : new LocalUserPath(path);

    #endregion
}
