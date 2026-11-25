using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// <c>POST /api/streams/{id}/source</c> points an existing stream at a different source.
/// </summary>
/// <remarks>
/// Each test stands up its own host: these import into the shared registry and then read the result back, so a
/// shared factory would hand one test another's sources.
/// </remarks>
public class ChangeStreamSourceEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private const string OneMessage =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    private const string TwoMessages = OneMessage
        + "MSH|^~\\&|App|Fac|R|RF|20240101120100||ADT^A01|M2|P|2.5\rEVN|A01|20240101120100\rPID|1||2\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<string> ImportAsync(HttpClient client, string content, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates", new { content, name }, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;
    }

    private static async Task<string> CreateStreamAsync(HttpClient client, string templateId)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/streams",
            new { workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Simulator), templateId, name = "s", substitutions = Array.Empty<object>() },
            Json);
        response.EnsureSuccessStatusCode();
        StreamCreatedResponse created = (await response.Content.ReadFromJsonAsync<StreamCreatedResponse>(Json))!;
        return created.Descriptor.StreamId;
    }

    private static Task<HttpResponseMessage> ChangeSourceAsync(
        HttpClient client, string streamId, string templateId)
        => client.PostAsJsonAsync($"/api/streams/{streamId}/source", new { templateId }, Json);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task RepointingAStreamChangesWhatItWillSend()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string one = await ImportAsync(client, OneMessage, "one.hl7");
        string two = await ImportAsync(client, TwoMessages, "two.hl7");
        string streamId = await CreateStreamAsync(client, one);

        HttpResponseMessage response = await ChangeSourceAsync(client, streamId, two);
        response.EnsureSuccessStatusCode();
        StreamSourceChangedResponse changed =
            (await response.Content.ReadFromJsonAsync<StreamSourceChangedResponse>(Json))!;

        Assert.Equal(two, changed.Descriptor.TemplateId);
        Assert.Equal(2, changed.Descriptor.MessageCount);
    }

    /// <summary>
    /// An unscheduled stream has no timing to rebuild, so none comes back — and that is not an error.
    /// </summary>
    [Fact]
    public async Task RepointingAnUnscheduledStreamReturnsNoSchedule()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string one = await ImportAsync(client, OneMessage, "one.hl7");
        string two = await ImportAsync(client, TwoMessages, "two.hl7");
        string streamId = await CreateStreamAsync(client, one);

        StreamSourceChangedResponse changed = (await (await ChangeSourceAsync(client, streamId, two))
            .Content.ReadFromJsonAsync<StreamSourceChangedResponse>(Json))!;

        Assert.Null(changed.Schedule);
    }

    /// <summary>
    /// A scheduled stream keeps its timing and gets a schedule rebuilt over the new messages.
    /// </summary>
    [Fact]
    public async Task RepointingAScheduledStreamRebuildsItsSchedule()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string one = await ImportAsync(client, OneMessage, "one.hl7");
        string two = await ImportAsync(client, TwoMessages, "two.hl7");
        string streamId = await CreateStreamAsync(client, one);

        HttpResponseMessage scheduled = await client.PostAsJsonAsync(
            $"/api/streams/{streamId}/schedule",
            new { mode = "FixedRate", fixedRateHz = 10, speedMultiplier = 1, loopCount = 2 },
            Json);
        scheduled.EnsureSuccessStatusCode();

        StreamSourceChangedResponse changed = (await (await ChangeSourceAsync(client, streamId, two))
            .Content.ReadFromJsonAsync<StreamSourceChangedResponse>(Json))!;

        Assert.NotNull(changed.Schedule);
        // One slot per message of the new source — a stale schedule would still carry one.
        Assert.Equal(2, changed.Schedule.Slots.Count);
    }

    /// <summary>
    /// An unknown source is something the request names that does not exist, so it is not found — the stream
    /// exists and is fine, which is what separates this from a stream that cannot change source right now.
    /// </summary>
    [Fact]
    public async Task RepointingAtAnUnknownSourceIsNotFound()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string one = await ImportAsync(client, OneMessage, "one.hl7");
        string streamId = await CreateStreamAsync(client, one);

        HttpResponseMessage response = await ChangeSourceAsync(client, streamId, "no-such-source");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task RepointingAnUnknownStreamIsNotFound()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string one = await ImportAsync(client, OneMessage, "one.hl7");

        HttpResponseMessage response = await ChangeSourceAsync(client, "no-such-stream", one);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    #endregion
}
