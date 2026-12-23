using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Tests;

/// <summary>
/// What a feed reads back after a connection that was not up: <c>GET /api/streams/feed</c> and
/// <c>GET /api/receivers/feed</c>, the two directions of one read.
/// </summary>
/// <remarks>
/// The hub pushes each feed row once and does not replay it, so a row pushed before the renderer's connection came
/// up exists for that feed only here. One stream sends to one receiver over loopback in the same host, so a single
/// message is read back from both ends — which is also how the pair is held alike.
/// </remarks>
public class FeedReadBackTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = WireJson.Options();

    // MSH-10 is FEED1, read back below as a literal from both ends.
    private const string OneMessage =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|FEED1|P|2.5\rEVN|A01|20240101120000\rPID|1||PAT7\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A receiver listening on loopback, and a stream that has sent <see cref="OneMessage"/> to it once; returns the
    /// two workspaces once the receiver has taken the message in.
    /// </summary>
    private static async Task<(Guid SimulatorWorkspace, Guid ReceiverWorkspace)> SendOneMessageAsync(HttpClient client)
    {
        Guid receiverWorkspace = await client.OpenWorkspaceAsync(WorkspaceType.Receiver);
        HttpResponseMessage started = await client.PostAsJsonAsync("/api/receivers", new
        {
            workspaceId = receiverWorkspace,
            options = new { transport = new { protocol = "Tcp", role = "Server", host = "127.0.0.1", port = 0, framing = "Mllp" } },
        }, Json);
        started.EnsureSuccessStatusCode();
        int port = (await started.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("descriptor").GetProperty("port").GetInt32();

        Guid simulatorWorkspace = await client.OpenWorkspaceAsync(WorkspaceType.Simulator);
        HttpResponseMessage imported = await client.PostAsJsonAsync(
            "/api/templates", new { content = OneMessage, name = "one.hl7" }, Json);
        imported.EnsureSuccessStatusCode();
        string templateId = (await imported.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;
        HttpResponseMessage created = await client.PostAsJsonAsync("/api/streams", new
        {
            workspaceId = simulatorWorkspace,
            templateId,
            name = "s",
            substitutions = Array.Empty<object>(),
        }, Json);
        created.EnsureSuccessStatusCode();
        string streamId = (await created.Content.ReadFromJsonAsync<StreamCreatedResponse>(Json))!.Descriptor.StreamId;

        (await client.PostAsJsonAsync($"/api/streams/{streamId}/connect",
            new { protocol = "Tcp", role = "Client", host = "127.0.0.1", port, framing = "Mllp" }, Json))
            .EnsureSuccessStatusCode();
        // >= the 200ms worker threshold, so the stream runs in this process.
        (await client.PostAsJsonAsync($"/api/streams/{streamId}/schedule",
            new { mode = "FixedRate", fixedRateHz = 1, loopCount = 1 }, Json))
            .EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/streams/{streamId}/start", null)).EnsureSuccessStatusCode();

        // The stream's record is the later of the two ends to hold the message: the receiver records it on arrival,
        // before it acknowledges, and the stream once that acknowledgement is back.
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(30));
        while ((await StreamFeedsAsync(client, simulatorWorkspace)).Single().Items.Count == 0)
        {
            await Task.Delay(50, deadline.Token);
        }

        return (simulatorWorkspace, receiverWorkspace);
    }

    private static async Task<StreamFeed[]> StreamFeedsAsync(HttpClient client, Guid workspaceId)
        => (await client.GetFromJsonAsync<StreamFeed[]>($"/api/streams/feed?workspaceId={workspaceId}", Json))!;

    private static async Task<ReceiverFeed[]> ReceiverFeedsAsync(HttpClient client, Guid workspaceId)
        => (await client.GetFromJsonAsync<ReceiverFeed[]>($"/api/receivers/feed?workspaceId={workspaceId}", Json))!;

    #endregion

    #region Test Methods

    /// <summary>
    /// What a stream sent before anyone was listening is read back, and so is what the receiver took in.
    /// </summary>
    [Fact]
    public async Task BothEndsOfASendAreReadBack()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        (Guid simulatorWorkspace, Guid receiverWorkspace) = await SendOneMessageAsync(client);

        SentFeedItem sent = Assert.Single(Assert.Single(await StreamFeedsAsync(client, simulatorWorkspace)).Items);
        ReceivedFeedItem received = Assert.Single(Assert.Single(await ReceiverFeedsAsync(client, receiverWorkspace)).Items);
        Assert.Equal("FEED1", sent.ControlId);
        Assert.Equal("FEED1", received.ControlId);
        Assert.Equal("PAT7", sent.PatientId);
        Assert.Equal("PAT7", received.PatientId);
    }

    /// <summary>
    /// A workspace is answered for its own instances only, as every other per-workspace read is.
    /// </summary>
    [Fact]
    public async Task AFeedIsReadPerWorkspace()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        (Guid simulatorWorkspace, Guid receiverWorkspace) = await SendOneMessageAsync(client);

        Assert.Empty(await StreamFeedsAsync(client, receiverWorkspace));
        Assert.Empty(await ReceiverFeedsAsync(client, simulatorWorkspace));
    }

    /// <summary>
    /// The hub writes JSON as the REST surface does, so one feed row reads the same pushed and read back.
    /// </summary>
    /// <remarks>
    /// Asserted on the options the host actually resolved for the hub, against a literal: configured apart, an
    /// acknowledgement finding's severity went over the hub as <c>0</c> while the contract says <c>Error</c>.
    /// </remarks>
    [Fact]
    public void TheHubWritesEnumsByName()
    {
        using WebApplicationFactory<Program> factory = new();
        JsonSerializerOptions hub = factory.Services
            .GetRequiredService<IOptions<JsonHubProtocolOptions>>().Value.PayloadSerializerOptions;

        Assert.Equal("\"Error\"", JsonSerializer.Serialize(Severity.Error, hub));
    }

    #endregion
}
