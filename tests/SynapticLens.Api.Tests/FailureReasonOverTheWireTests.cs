using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// A failure's name reaches a caller in the listing: the transport names it, the descriptor holds it, and the JSON
/// a client receives spells it <c>failure.kind</c>, <c>failure.params</c> and <c>failure.detail</c> — the same
/// three members a problem body carries.
/// </summary>
/// <remarks>
/// Read as raw JSON rather than bound to a type, because the property names are the contract the renderer's
/// catalogue reads, and a typed read would bind whatever casing the serializer happened to choose.
/// </remarks>
public class FailureReasonOverTheWireTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AReceiverThatCannotBindListsItsFailureByName()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        Guid workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Receiver);

        // A DNS name is refused before any socket is opened, so this fails the same way on every machine.
        HttpResponseMessage started = await client.PostAsJsonAsync(
            "/api/receivers",
            new
            {
                workspaceId,
                options = new
                {
                    transport = new { protocol = "Tcp", role = "Server", host = "example.com", port = 0, framing = "Mllp" },
                },
            },
            Json);
        started.EnsureSuccessStatusCode();

        JsonElement listing = await client.GetFromJsonAsync<JsonElement>($"/api/receivers?workspaceId={workspaceId}", Json);
        JsonElement failure = Assert.Single(listing.EnumerateArray().ToArray()).GetProperty("failure");

        Assert.Equal("HostNotBindable", failure.GetProperty("kind").GetString());
        Assert.Equal("example.com", failure.GetProperty("params").GetProperty("host").GetString());
        Assert.Contains("example.com", failure.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    #endregion
}
