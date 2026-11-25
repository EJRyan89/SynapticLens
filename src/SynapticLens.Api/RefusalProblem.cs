using Microsoft.AspNetCore.Mvc;

namespace SynapticLens.Api;

/// <summary>
/// The RFC 9457 problem body a failure is answered with: the standard members, plus the two extensions that let
/// a client name the failure in its reader's language.
/// </summary>
/// <remarks>
/// <para>
/// Declared as the response type on every endpoint that can answer with it — by the <c>/api</c> route group, from
/// each route's shape (see <see cref="Endpoints.RefusalResponses"/>) — which is what puts <see cref="Kind"/> and
/// <see cref="FailureKind"/> into the generated contract. The body itself is still written by the framework's
/// problem-details service from a plain <see cref="ProblemDetails"/> whose <c>Extensions</c>
/// <see cref="ProblemResponses.Customize"/> fills — this type describes that body rather than producing it, and
/// <c>FailureResponseTests</c> pins the two together by reading the bytes.
/// </para>
/// <para>
/// <b><see cref="Kind"/> is nullable, and that is not a hedge.</b> A framework 400 for a body that does not bind,
/// and a 500 for an unexpected fault, are real answers on these same endpoints and neither is a refusal, so they
/// carry no kind at all. Declaring it required would be a contract that lies about the most common failure a
/// client has to handle.
/// </para>
/// </remarks>
public sealed class RefusalProblem : ProblemDetails
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Which failure this is, or null when the response is not a refusal and only <c>detail</c> can speak.
    /// </summary>
    public FailureKind? Kind { get; init; }

    /// <summary>
    /// What varies about this failure — the id that was not found, the state that blocked it — for a client to
    /// interpolate into its own sentence. Absent when the kind says everything, or when there is no kind.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Params { get; init; }

    #endregion
}
