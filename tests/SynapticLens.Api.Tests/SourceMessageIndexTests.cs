using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Analyzer.Models;

namespace SynapticLens.Api.Tests;

/// <summary>
/// A message index means the same thing everywhere a caller can use one.
/// </summary>
/// <remarks>
/// Two things called "index" meet here and are never checked against each other.
/// <c>GET /api/templates/{id}/messages/{index}</c> resolves <em>positionally</em>
/// (<c>entry.Messages[index]</c>), while <c>DeviceTimeline.MessageIndices</c> and
/// <c>ValidationResult.MessageIndex</c> both carry a message's own <c>ParsedMessage.Index</c>. They agree only
/// while every producer numbers its messages densely from zero, which three of them do independently — the
/// parser for imports, the parser again by way of the generator, and <c>CaptureBufferSink.Snapshot</c>'s
/// re-index for promoted captures — and nothing re-establishes centrally, since <c>ImportRegistry.Add</c> stores
/// the list untouched.
///
/// Worth pinning because the failure is silent and plausible: an off-by-one opens the wrong message and shows a
/// real one, so a device row leads confidently to somebody else's traffic. Nothing crashes and no count is wrong.
/// </remarks>
public class SourceMessageIndexTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Two devices interleaved, so a timeline's indices are non-contiguous and cannot be mistaken for a range.
    // Ascending MSH-7 keeps the per-device ordering identical to file order, which isolates this from the
    // OrderBy(StartTime) inside DeviceTracker.Group.
    private const string InterleavedPair =
        "MSH|^~\\&|DEVA|FAC|RCV|RFAC|20240101120001||ADT^A01|MSGA1|P|2.5\r" +
        "MSH|^~\\&|DEVB|FAC|RCV|RFAC|20240101120002||ADT^A01|MSGB1|P|2.5\r" +
        "MSH|^~\\&|DEVA|FAC|RCV|RFAC|20240101120003||ADT^A01|MSGA2|P|2.5";

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<string> ImportAsync(HttpClient client, string content)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates", new { content, name = "indices.hl7" }, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;
    }

    private static async Task<MessageDetail> MessageAtAsync(HttpClient client, string sourceId, int position)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/templates/{sourceId}/messages/{position}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MessageDetail>(Json))!;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The guarantee the Validator's device view rests on, asserted end to end.
    /// </summary>
    [Fact]
    public async Task TheIndicesAnalysisReportsAreTheIndicesTheMessageEndpointTakes()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        string sourceId = await ImportAsync(client, InterleavedPair);

        HttpResponseMessage analysed = await client.PostAsJsonAsync("/api/analysis", new { sourceId }, Json);
        analysed.EnsureSuccessStatusCode();
        AnalysisResult result = (await analysed.Content.ReadFromJsonAsync<AnalysisResult>(Json))!;

        DeviceTimeline deva = result.Devices.Single(d => d.DeviceKey == "DEVA|FAC");
        Assert.Equal([0, 2], deva.MessageIndices);

        // Literal control ids, not re-read from the fixture: asking the endpoint for the indices the analyser
        // named has to land on the two messages DEVA actually sent.
        MessageDetail first = await MessageAtAsync(client, sourceId, deva.MessageIndices[0]);
        MessageDetail second = await MessageAtAsync(client, sourceId, deva.MessageIndices[1]);
        Assert.Contains("MSGA1", first.Raw, StringComparison.Ordinal);
        Assert.Contains("MSGA2", second.Raw, StringComparison.Ordinal);
    }

    /// <summary>
    /// The invariant itself, on the import path: position in the list and the message's own index agree.
    /// </summary>
    [Fact]
    public async Task AnImportedSourceNumbersItsMessagesByPosition()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();
        string sourceId = await ImportAsync(client, InterleavedPair);

        Assert.Equal(0, (await MessageAtAsync(client, sourceId, 0)).Index);
        Assert.Equal(1, (await MessageAtAsync(client, sourceId, 1)).Index);
        Assert.Equal(2, (await MessageAtAsync(client, sourceId, 2)).Index);
    }

    /// <summary>
    /// And on the generated path, which reaches the registry by a different route.
    /// </summary>
    [Fact]
    public async Task AGeneratedSourceNumbersItsMessagesByPosition()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/generate",
            new
            {
                // Named rather than left to the default, which is DEC and admits no ADT: this test is about
                // numbering, and a refusal would hide it.
                spec = new
                {
                    msgType = "ADT^A01",
                    count = 4,
                    standard = new { version = "V26", profiles = new[] { new { profileId = "iti-common" } } },
                },
                name = "generated.hl7",
            },
            Json);
        created.EnsureSuccessStatusCode();
        string sourceId = (await created.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;

        Assert.Equal(0, (await MessageAtAsync(client, sourceId, 0)).Index);
        Assert.Equal(1, (await MessageAtAsync(client, sourceId, 1)).Index);
        Assert.Equal(2, (await MessageAtAsync(client, sourceId, 2)).Index);
        Assert.Equal(3, (await MessageAtAsync(client, sourceId, 3)).Index);
    }

    #endregion
}
