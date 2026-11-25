using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace SynapticLens.Api.Tests.Common;

/// <summary>
/// Builds a client carrying the API token, which every request now needs.
/// </summary>
/// <remarks>
/// The token is read from the running app's own container rather than pinned to a literal, so there is no
/// second copy to keep in step and no fixed value that could reach a build. <c>ApiTokenTests</c> is the one
/// place that exercises the *absence* of a token; every other suite is testing an endpoint rather than the
/// gate, and says so by using this.
/// </remarks>
internal static class AuthenticatedApi
{
    #region Non-Public Properties/Methods

    /// <summary>
    /// A client that presents the token this factory's app minted.
    /// </summary>
    /// <param name="factory">The factory under test.</param>
    /// <returns>A client whose default headers carry the token.</returns>
    internal static HttpClient CreateAuthenticatedClient(this WebApplicationFactory<Program> factory)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Bearer", factory.Services.GetRequiredService<ApiToken>().Value);
        return client;
    }

    #endregion

    #region Public Interface

    #endregion
}
