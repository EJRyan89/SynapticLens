namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Declares the refusal body on every endpoint of a route group, from the shape of the endpoint rather than from
/// an annotation each one has to remember.
/// </summary>
/// <remarks>
/// <para>
/// <b>A rule the route can be read for, not a list kept beside it.</b> Which refusal a handler can reach is not
/// visible to anything but the handler — a stream's start answers 404 from one lookup and 409 from another, three
/// calls down — so a per-endpoint declaration is a second copy of that knowledge, written once and never checked,
/// and one left off tells the typed renderer client that the call cannot fail. These two rules are what the route
/// itself says:
/// </para>
/// <list type="bullet">
/// <item>An operation that <b>changes something</b> — any method but GET — declares 400, 404 and 409. Every one
/// takes input that can fail to bind or be refused, and nearly every one reaches something by id or acts on state
/// that can be the wrong state for it.</item>
/// <item>An operation that <b>names a resource in its path</b> declares 404, because the resource can be
/// gone.</item>
/// </list>
/// <para>
/// <b>The first rule over-declares, and that is the direction chosen.</b> Creating a workspace never answers 409.
/// A declared status a call never answers costs a client one branch it never takes; an undeclared one is a call
/// the generated types say cannot fail. A read that refuses through its query rather than its path is the one case
/// neither rule sees, and declares its refusal where it is mapped with <see cref="RefusesWith"/>: a required query
/// value that does not parse is the framework's 400, and a library folder that does not exist is a 404.
/// </para>
/// <para>
/// <c>RefusalDeclarationTests</c> walks the generated document and fails an operation that breaks either rule, or
/// a read whose required query value has no 400 — so neither a route mapped outside the group nor a new read can
/// slip past it.
/// </para>
/// </remarks>
internal static class RefusalResponses
{
    #region Non-Public Data Members

    private const string ProblemJson = "application/problem+json";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The refusal statuses the route of <paramref name="endpoint"/> says it can answer, in ascending order.
    /// </summary>
    private static IEnumerable<int> StatusesFor(EndpointBuilder endpoint)
    {
        bool changes = endpoint.Metadata.OfType<HttpMethodMetadata>()
            .Any(m => m.HttpMethods.Any(method => !HttpMethods.IsGet(method)));
        bool namesAResource = endpoint is RouteEndpointBuilder { RoutePattern.Parameters.Count: > 0 };

        if (changes)
        {
            return [StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict];
        }

        return namesAResource ? [StatusCodes.Status404NotFound] : [];
    }

    /// <summary>
    /// Declares <see cref="RefusalProblem"/> on every endpoint of <paramref name="group"/> for the statuses its
    /// route says it can answer — see the type's remarks for the two rules.
    /// </summary>
    /// <param name="group">The group whose endpoints are declared.</param>
    /// <returns>The same group, for chaining.</returns>
    internal static RouteGroupBuilder DeclaringRefusals(this RouteGroupBuilder group)
    {
        // Applied as the group's convention, which the framework runs on each endpoint after its method and
        // full route pattern are known and before the endpoint's own conventions. The interface is implemented
        // explicitly, hence the cast.
        ((IEndpointConventionBuilder)group).Add(endpoint =>
        {
            foreach (int status in StatusesFor(endpoint))
            {
                endpoint.Metadata.Add(new ProducesResponseTypeMetadata(status, typeof(RefusalProblem), [ProblemJson]));
            }
        });
        return group;
    }

    /// <summary>
    /// Declares <see cref="RefusalProblem"/> for <paramref name="status"/> on one endpoint, for the read that
    /// refuses through its query — the case the group's two rules cannot see.
    /// </summary>
    /// <param name="endpoint">The endpoint whose refusal is declared.</param>
    /// <param name="status">The status it refuses with.</param>
    /// <returns>The same endpoint, for chaining.</returns>
    internal static RouteHandlerBuilder RefusesWith(this RouteHandlerBuilder endpoint, int status)
        => endpoint.Produces<RefusalProblem>(status, ProblemJson);

    #endregion

    #region Public Interface

    #endregion
}
