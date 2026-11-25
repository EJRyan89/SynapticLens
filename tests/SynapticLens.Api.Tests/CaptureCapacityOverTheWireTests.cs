using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Receiver;

namespace SynapticLens.Api.Tests;

/// <summary>
/// A receiver's capture capacity as a client sees it: refused when it is not a capacity, published as a dropped
/// count once the capture runs past it, and honoured by the two calls that read the capture — opening one
/// received message by its feed number, and promoting the lot.
/// </summary>
/// <remarks>
/// No socket is opened. The receiver is configured with a host name, which is refused before anything binds, so
/// it exists — capture and all — without listening; messages go straight into its capture through the same DI
/// singleton the endpoints read.
/// </remarks>
public class CaptureCapacityOverTheWireTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    #endregion

    #region Non-Public Properties/Methods

    private static object Options(int captureCapacity)
        => new
        {
            transport = new { protocol = "Tcp", role = "Server", host = "example.com", port = 0, framing = "Mllp" },
            captureCapacity,
        };

    /// <summary>
    /// A receiver holding two messages, three having arrived: FIRST let go, SECOND and THIRD held.
    /// </summary>
    private static async Task<(string ReceiverId, Guid WorkspaceId)> CapturePastCapacityAsync(
        WebApplicationFactory<Program> factory, HttpClient client)
    {
        Guid workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Receiver);
        HttpResponseMessage started = await client.PostAsJsonAsync(
            "/api/receivers", new { workspaceId, options = Options(captureCapacity: 2) }, Json);
        started.EnsureSuccessStatusCode();
        string receiverId = (await started.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("descriptor").GetProperty("receiverId").GetString()!;

        ReceiverEndpoint endpoint = factory.Services.GetRequiredService<ReceiverManager>().Get(receiverId)!;
        foreach (string control in new[] { "FIRST", "SECOND", "THIRD" })
        {
            await endpoint.Capture.OnMessageAsync(
                new Hl7Parser().Parse($"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|{control}|P|2.5\rPID|1||X"),
                []);
        }

        return (receiverId, workspaceId);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task ACapacityBelowOneIsRefusedByName(int capacity)
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/receivers", new { workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Receiver), options = Options(capacity) }, Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("CaptureCapacityInvalid", problem.GetProperty("kind").GetString());
        Assert.Contains("at least one message", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheListingSaysHowManyMessagesTheCaptureLetGo()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        (_, Guid workspaceId) = await CapturePastCapacityAsync(factory, client);

        JsonElement listing = await client.GetFromJsonAsync<JsonElement>($"/api/receivers?workspaceId={workspaceId}", Json);

        Assert.Equal(1, Assert.Single(listing.EnumerateArray().ToArray()).GetProperty("captureDropped").GetInt64());
    }

    [Fact]
    public async Task AMessageIsOpenedByItsFeedNumberEvenAfterOlderOnesWent()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        (string receiverId, _) = await CapturePastCapacityAsync(factory, client);

        JsonElement third = await client.GetFromJsonAsync<JsonElement>($"/api/receivers/{receiverId}/messages/2", Json);

        Assert.Equal(2, third.GetProperty("index").GetInt32()); // the number the feed showed, not a position
        Assert.Contains("|THIRD|", third.GetProperty("raw").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMessageTheCaptureLetGoIsRefusedAsNoLongerHeld()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        (string receiverId, _) = await CapturePastCapacityAsync(factory, client);

        HttpResponseMessage response = await client.GetAsync($"/api/receivers/{receiverId}/messages/0");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("MessageNoLongerHeld", problem.GetProperty("kind").GetString());
        Assert.Equal("2", problem.GetProperty("params").GetProperty("capacity").GetString());
    }

    [Fact]
    public async Task APromotePastCapacityCarriesTheNewestAndTheDroppedCount()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        (string receiverId, _) = await CapturePastCapacityAsync(factory, client);

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/receivers/{receiverId}/promote", new { }, Json);
        response.EnsureSuccessStatusCode();
        JsonElement promoted = await response.Content.ReadFromJsonAsync<JsonElement>(Json);

        Assert.Equal(2, promoted.GetProperty("messageCount").GetInt32());
        Assert.Equal(1, promoted.GetProperty("dropped").GetInt64());
    }

    #endregion
}
