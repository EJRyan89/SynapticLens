using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Simulator;

namespace SynapticLens.Api.Tests;

/// <summary>
/// The Api's half of a stream that sends every message under a new MSH-10: the switch on the create request, and
/// a message read back the way a feed row says it went out.
/// </summary>
/// <remarks>
/// Each test stands up its own host, because each imports into the shared registry and reads the result back.
/// </remarks>
public class FreshControlIdEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // MSH-10 is M1.
    private const string OneMessage =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<string> CreateStreamAsync(HttpClient client, object? freshControlIds)
    {
        HttpResponseMessage imported = await client.PostAsJsonAsync(
            "/api/templates", new { content = OneMessage, name = "one.hl7" }, Json);
        imported.EnsureSuccessStatusCode();
        string templateId = (await imported.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;

        // Omitted from the body entirely when null, so the default is what the server applies rather than what
        // this test sends.
        Dictionary<string, object?> body = new()
        {
            ["workspaceId"] = await client.OpenWorkspaceAsync(WorkspaceType.Simulator),
            ["templateId"] = templateId,
            ["name"] = "s",
            ["substitutions"] = Array.Empty<object>(),
        };
        if (freshControlIds is not null)
        {
            body["freshControlIds"] = freshControlIds;
        }

        HttpResponseMessage created = await client.PostAsJsonAsync("/api/streams", body, Json);
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<StreamCreatedResponse>(Json))!.Descriptor.StreamId;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AStreamCreatedWithFreshControlIdsIssuesThem()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string streamId = await CreateStreamAsync(client, freshControlIds: true);

        Assert.True(factory.Services.GetRequiredService<StreamManager>().Get(streamId)!.FreshControlIds);
    }

    /// <summary>
    /// A body that says nothing about control ids gets verbatim replay.
    /// </summary>
    [Fact]
    public async Task ByDefaultAStreamResendsTheSourcesControlIds()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string streamId = await CreateStreamAsync(client, freshControlIds: null);

        Assert.False(factory.Services.GetRequiredService<StreamManager>().Get(streamId)!.FreshControlIds);
    }

    /// <summary>
    /// Asked with the id a feed row reports, a stream's message comes back carrying it in MSH-10 — and every other
    /// byte as stored.
    /// </summary>
    [Fact]
    public async Task AMessageReadWithItsSentControlIdCarriesIt()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        string streamId = await CreateStreamAsync(client, freshControlIds: true);

        MessageDetail detail = (await client.GetFromJsonAsync<MessageDetail>(
            $"/api/streams/{streamId}/messages/0?controlId=7K2QXA-2", Json))!;

        Assert.Equal(
            "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|7K2QXA-2|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD",
            detail.Raw.TrimEnd('\r'));
    }

    /// <summary>
    /// Asked without one, a stream's message comes back as stored.
    /// </summary>
    [Fact]
    public async Task AMessageReadWithoutAControlIdIsTheStoredOne()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        string streamId = await CreateStreamAsync(client, freshControlIds: true);

        MessageDetail detail = (await client.GetFromJsonAsync<MessageDetail>(
            $"/api/streams/{streamId}/messages/0", Json))!;

        Assert.Contains("|ADT^A01|M1|", detail.Raw, StringComparison.Ordinal);
    }

    #endregion
}
