using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SynapticLens.Soak;

/// <summary>
/// The REST calls a soak makes, as raw JSON.
/// </summary>
/// <remarks>
/// Deliberately not compiled against the Api's request and response types: the harness measures the Api from the
/// outside, as the renderer does, and a contract it shared at compile time would let a change the renderer must
/// see slip past it.
/// </remarks>
internal sealed class ApiClient : IDisposable
{
    #region Non-Public Data Members

    private readonly HttpClient _http;

    #endregion

    #region Non-Public Properties/Methods

    private async Task<JsonNode> PostAsync(string path, object? body, CancellationToken ct)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync(path, body, ct).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"POST {path} answered {(int)response.StatusCode}: {text}");
        }

        return string.IsNullOrEmpty(text) ? new JsonObject() : JsonNode.Parse(text)!;
    }

    #endregion

    #region Public Interface

    public ApiClient(int port, string token)
    {
        // Long enough for a promote, which validates every held message inside the request.
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public string BaseAddress => _http.BaseAddress!.ToString().TrimEnd('/');

    public async Task<Guid> CreateWorkspaceAsync(string type, CancellationToken ct)
        => (await PostAsync("/api/workspaces", new { type, displayName = $"soak {type}" }, ct).ConfigureAwait(false))
            ["workspaceId"]!.GetValue<Guid>();

    /// <summary>
    /// A generated PCD-01 set under the default target, registered as a source; returns its id.
    /// </summary>
    public async Task<string> GenerateSourceAsync(int count, CancellationToken ct)
        => (await PostAsync(
                "/api/generate",
                new { spec = new { msgType = "ORU^R01", count, intervalMs = 1000 }, name = "soak source" },
                ct).ConfigureAwait(false))
            ["templateId"]!.GetValue<string>();

    /// <summary>
    /// Starts a loopback MLLP receiver; returns its id and the port it bound.
    /// </summary>
    public async Task<(string Id, int Port)> StartReceiverAsync(
        Guid workspaceId, bool validate, int? captureCapacity, CancellationToken ct)
    {
        JsonObject options = new()
        {
            ["transport"] = new JsonObject
            {
                ["protocol"] = "Tcp",
                ["role"] = "Server",
                ["host"] = string.Empty,
                ["port"] = 0,
                ["framing"] = "Mllp",
            },
            ["validateOnReceive"] = validate,
        };
        if (captureCapacity is int capacity)
        {
            options["captureCapacity"] = capacity;
        }

        JsonNode descriptor = (await PostAsync("/api/receivers", new JsonObject
        {
            ["workspaceId"] = workspaceId,
            ["options"] = options,
        }, ct).ConfigureAwait(false))["descriptor"]!;
        return (descriptor["receiverId"]!.GetValue<string>(), descriptor["port"]!.GetValue<int>());
    }

    /// <summary>
    /// Creates a fixed-rate, endlessly looping Client-role stream at <paramref name="port"/> and starts it.
    /// </summary>
    public async Task<string> StartStreamAsync(
        Guid workspaceId, string templateId, string name, int port, double rateHz, bool validateAcks,
        CancellationToken ct)
    {
        string id = (await PostAsync("/api/streams", new
        {
            workspaceId,
            templateId,
            name,
            substitutions = Array.Empty<object>(),
            validateAcks,
        }, ct).ConfigureAwait(false))["descriptor"]!["streamId"]!.GetValue<string>();

        await PostAsync($"/api/streams/{id}/connect", new
        {
            protocol = "Tcp",
            role = "Client",
            host = "127.0.0.1",
            port,
            framing = "Mllp",
        }, ct).ConfigureAwait(false);
        await PostAsync($"/api/streams/{id}/schedule", new
        {
            mode = "FixedRate",
            speedMultiplier = 1.0,
            fixedRateHz = rateHz,
            loopCount = 0,
        }, ct).ConfigureAwait(false);
        await PostAsync($"/api/streams/{id}/start", null, ct).ConfigureAwait(false);
        return id;
    }

    /// <summary>
    /// The workspace's receivers as the Api describes them.
    /// </summary>
    public async Task<JsonArray> ReceiversAsync(Guid workspaceId, CancellationToken ct)
        => JsonNode.Parse(await _http.GetStringAsync($"/api/receivers?workspaceId={workspaceId}", ct)
            .ConfigureAwait(false))!.AsArray();

    /// <summary>
    /// The workspace's streams as the Api describes them.
    /// </summary>
    public async Task<JsonArray> StreamsAsync(Guid workspaceId, CancellationToken ct)
        => JsonNode.Parse(await _http.GetStringAsync($"/api/streams?workspaceId={workspaceId}", ct)
            .ConfigureAwait(false))!.AsArray();

    /// <summary>
    /// Promotes a receiver's capture to a source and returns the Api's answer.
    /// </summary>
    public Task<JsonNode> PromoteAsync(string receiverId, CancellationToken ct)
        => PostAsync($"/api/receivers/{receiverId}/promote", null, ct);

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    /// <inheritdoc/>
    public void Dispose()
        => _http.Dispose();

    #endregion
}
