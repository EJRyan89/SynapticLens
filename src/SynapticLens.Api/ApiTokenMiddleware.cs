namespace SynapticLens.Api;

/// <summary>
/// Refuses any request that does not carry the <see cref="ApiToken"/>.
/// </summary>
/// <remarks>
/// <b>Middleware rather than <c>RequireAuthorization</c> on each endpoint, and the reason is what happens to the
/// endpoint nobody remembers.</b> A per-endpoint rule protects the endpoints somebody thought about; this sits
/// in the pipeline, so an endpoint added later is covered before it is written. The failure modes are opposite:
/// forgetting the attribute leaves a hole that looks like working code, while forgetting to exempt something
/// here produces a 401 the first time anyone tries it.
/// <para>
/// <b>It must be registered after <c>UseCors</c>.</b> A CORS preflight is an <c>OPTIONS</c> request that
/// deliberately carries no <c>Authorization</c> header — the browser sends it precisely to ask whether that
/// header is allowed — so a token check ahead of the CORS middleware refuses every preflight and the real
/// request is never sent. The CORS middleware answers a preflight itself and does not call what follows, which
/// is what keeps that exchange out of here.
/// </para>
/// <para>
/// <b>The query-string fallback is required rather than a convenience.</b> SignalR's WebSocket transport cannot
/// set request headers and puts the token in <c>access_token</c>; and a WebSocket is not subject to CORS at all,
/// so without this the hub would be the one door left open to a page that guessed the port.
/// </para>
/// </remarks>
internal sealed class ApiTokenMiddleware
{
    #region Non-Public Data Members

    private const string BearerPrefix = "Bearer ";
    private const string QueryKey = "access_token";

    private readonly RequestDelegate _next;
    private readonly ApiToken _token;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The token this request carries, from the header or the query string, or null.
    /// </summary>
    private static string? Presented(HttpContext context)
    {
        string header = context.Request.Headers.Authorization.ToString();
        if (!string.IsNullOrEmpty(header) && header.StartsWith(BearerPrefix, StringComparison.Ordinal))
        {
            return header[BearerPrefix.Length..];
        }

        return context.Request.Query.TryGetValue(QueryKey, out Microsoft.Extensions.Primitives.StringValues fromQuery)
            ? fromQuery.ToString()
            : null;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates the middleware.
    /// </summary>
    /// <param name="next">The rest of the pipeline.</param>
    /// <param name="token">The token every request must present.</param>
    public ApiTokenMiddleware(RequestDelegate next, ApiToken token)
    {
        _next = next;
        _token = token;
    }

    /// <summary>
    /// Passes the request on only if it presented the token.
    /// </summary>
    /// <remarks>
    /// No body on a refusal, and no hint about which part was wrong: a missing token and a wrong one are the
    /// same answer, because telling them apart is only useful to someone guessing.
    /// </remarks>
    /// <param name="context">The request.</param>
    /// <returns>A task that completes when the request has been handled.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
        if (!_token.Matches(Presented(context)))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await _next(context).ConfigureAwait(false);
    }

    #endregion
}
