using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SynapticLens.Api.Tests.Common;

/// <summary>
/// Opens a workspace through the API, for a test that creates a stream or a receiver.
/// </summary>
/// <remarks>
/// Creation refuses a workspace that is not open, so a test cannot invent an id: it opens one, the way the
/// renderer does before it creates anything.
/// </remarks>
internal static class OpenWorkspace
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Opens a workspace of <paramref name="type"/> and returns its id.
    /// </summary>
    /// <param name="client">An authenticated client of the API under test.</param>
    /// <param name="type">The tool the workspace hosts.</param>
    /// <returns>The open workspace's id.</returns>
    internal static async Task<Guid> OpenWorkspaceAsync(this HttpClient client, WorkspaceType type)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/workspaces", new CreateWorkspaceRequest(type, null), Json);
        response.EnsureSuccessStatusCode();
        Workspace workspace = (await response.Content.ReadFromJsonAsync<Workspace>(Json))!;
        return workspace.WorkspaceId;
    }

    #endregion

    #region Public Interface

    #endregion
}
