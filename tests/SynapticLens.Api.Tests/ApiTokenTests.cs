using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// The gate in front of every endpoint: what reaches the app without the token, and what does not.
/// </summary>
/// <remarks>
/// The only suite that exercises a request *without* the token — everywhere else the token is incidental and
/// arrives through <c>AuthenticatedApi</c>. Written against real routes rather than a probe endpoint, because
/// what is being asserted is that the pipeline covers the surface, and a route added for the test would prove
/// only that the middleware runs for routes added for the test.
/// </remarks>
public class ApiTokenTests
{
    #region Non-Public Properties/Methods

    private static HttpRequestMessage Get(string path, string? token = null, string? scheme = "Bearer")
    {
        HttpRequestMessage request = new(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme!, token);
        }

        return request;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    // Routes spanning the surface: a read, a domain listing and the liveness probe. `/api/health` is
    // deliberately among them — nothing calls it, so exempting it would buy no caller anything and would
    // leave one route answering an unauthenticated request, which is the shape somebody later mistakes
    // for "the API is open".
    [Theory]
    [InlineData("/api/templates")]
    [InlineData("/api/certificates")]
    [InlineData("/api/health")]
    public async Task ARequestWithNoTokenIsRefused(string route)
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.SendAsync(Get(route));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // Routes spanning the surface: a read, a domain listing and the liveness probe. `/api/health` is
    // deliberately among them — nothing calls it, so exempting it would buy no caller anything and would
    // leave one route answering an unauthenticated request, which is the shape somebody later mistakes
    // for "the API is open".
    [Theory]
    [InlineData("/api/templates")]
    [InlineData("/api/certificates")]
    [InlineData("/api/health")]
    public async Task ARequestCarryingTheTokenIsServed(string route)
    {
        // The other half. Without it, "everything is refused" would pass on an app that refused *everything*,
        // which is a broken build rather than a secure one.
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        using HttpResponseMessage response = await client.GetAsync(route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AWrongTokenIsRefused()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateClient();
        string real = factory.Services.GetRequiredService<ApiToken>().Value;

        // Same length and alphabet as the real one, differing in the first character — so a comparison that
        // stopped early would still refuse it, but one that compared only length or prefix would not.
        string wrong = (real[0] == 'A' ? 'B' : 'A') + real[1..];

        using HttpResponseMessage response = await client.SendAsync(Get("/api/health", wrong));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// The token is accepted from the query string, which is the only way a WebSocket can carry it.
    /// </summary>
    /// <remarks>
    /// SignalR's WebSocket transport cannot set request headers, so it appends <c>access_token</c>. A WebSocket
    /// is also not subject to CORS, so if this path did not work the hub would be the one route a page that
    /// guessed the port could still reach — the fallback is the opposite of a convenience.
    /// </remarks>
    [Fact]
    public async Task TheTokenIsAcceptedFromTheQueryStringAsAWebSocketMustSendIt()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateClient();
        string token = factory.Services.GetRequiredService<ApiToken>().Value;

        using HttpResponseMessage response = await client.GetAsync($"/api/health?access_token={token}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AnAuthorizationHeaderOfAnotherSchemeIsRefused()
    {
        // The value is read only after the Bearer prefix matches, so a scheme carrying the right secret is
        // still refused — the alternative is a middleware that accepts `Basic <token>`, which no client sends
        // and which would widen what counts as presenting the token.
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateClient();
        string token = factory.Services.GetRequiredService<ApiToken>().Value;

        using HttpResponseMessage response = await client.SendAsync(Get("/api/health", token, "Basic"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// A CORS preflight is answered rather than refused, which is what keeps the browser able to talk at all.
    /// </summary>
    /// <remarks>
    /// <b>The ordering test.</b> A preflight is an <c>OPTIONS</c> request that deliberately carries no
    /// <c>Authorization</c> header — the browser sends it to ask whether that header is permitted — so a token
    /// check registered ahead of the CORS middleware refuses it, and the real request is never sent. Nothing
    /// else here would notice: every other test in this file uses a bare <c>HttpClient</c>, which sends no
    /// preflight, so the app would look perfectly healthy while the renderer could not reach it.
    /// </remarks>
    [Fact]
    public async Task ACorsPreflightIsAnsweredWithoutTheToken()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateClient();

        using HttpRequestMessage preflight = new(HttpMethod.Options, "/api/templates");
        preflight.Headers.Add("Origin", "http://localhost:5173");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");

        using HttpResponseMessage response = await client.SendAsync(preflight);

        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Access-Control-Allow-Origin", response.Headers.Select(h => h.Key), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AnOriginThatIsNotTheRenderersIsNotAllowed()
    {
        // The policy's own claim, asserted through the response rather than by reading the predicate: an
        // ordinary web origin gets no allow header, so a browser will not hand it the reply.
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        using HttpRequestMessage request = Get("/api/health", factory.Services.GetRequiredService<ApiToken>().Value);
        request.Headers.Add("Origin", "https://evil.example");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.DoesNotContain(
            "Access-Control-Allow-Origin", response.Headers.Select(h => h.Key), StringComparer.OrdinalIgnoreCase);
    }

    #endregion
}
