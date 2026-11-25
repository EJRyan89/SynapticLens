using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Generator;

namespace SynapticLens.Api.Tests;

/// <summary>
/// Every failure the API answers carries an RFC 9457 problem body, and only a refusal's own sentence reaches the
/// user.
/// </summary>
/// <remarks>
/// <para>
/// Each host runs in <b>Production</b>, which is how Electron launches the API. The factory's default is
/// Development, where the developer exception page answers an unhandled throw with a stack trace — so a suite left
/// on the default passes over exactly the bodiless 500 the shipped app returns.
/// </para>
/// <para>
/// Bodies are read as <see cref="JsonDocument"/> rather than deserialized into a problem type, because what matters
/// is also what is <em>absent</em>: an unexpected fault must carry no <c>detail</c> at all.
/// </para>
/// </remarks>
public class FailureResponseTests
{
    #region Non-Public Data Members

    private const string ProblemJson = "application/problem+json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private const string OneMessage =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private static WebApplicationFactory<Program> ProductionHost(Action<IServiceCollection>? services = null)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            if (services is not null)
            {
                b.ConfigureTestServices(services);
            }
        });

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string Detail(JsonElement problem)
        => problem.GetProperty("detail").GetString()!;

    private static string Kind(JsonElement problem)
        => problem.GetProperty("kind").GetString()!;

    private static string Param(JsonElement problem, string name)
        => problem.GetProperty("params").GetProperty(name).GetString()!;

    private static async Task<string> CreateUnscheduledStreamAsync(HttpClient client)
    {
        HttpResponseMessage imported = await client.PostAsJsonAsync(
            "/api/templates", new ImportRequest(null, OneMessage, "one", null), Json);
        TemplateCreatedResponse template = (await imported.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!;

        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/streams", new CreateStreamRequest(await client.OpenWorkspaceAsync(WorkspaceType.Simulator), template.TemplateId, "s", []), Json);
        StreamCreatedResponse stream = (await created.Content.ReadFromJsonAsync<StreamCreatedResponse>(Json))!;
        return stream.Descriptor.StreamId;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Starting a stream that has no schedule is a refusal of the stream's state, and says what to do.
    /// </summary>
    [Fact]
    public async Task StartingAnUnscheduledStreamIsAConflictThatSaysWhy()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();
        string id = await CreateUnscheduledStreamAsync(client);

        HttpResponseMessage response = await client.PostAsync($"/api/streams/{id}/start", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal("Build a schedule for 's' before starting.", Detail(problem));
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        // The kind is what a renderer composes its own sentence from; the sentence above is what it falls back
        // to. Both travel, so naming the failure never costs the ability to report it.
        Assert.Equal("ScheduleRequired", Kind(problem));
        // The stream is named, because the same refusal answers Start All, which has several streams to choose from.
        Assert.Equal("s", Param(problem, "name"));
    }

    /// <summary>
    /// Creating a stream or a receiver in a workspace that is not open is refused, rather than leaving something
    /// running that no tab lists and nothing stops.
    /// </summary>
    [Theory]
    [InlineData("/api/streams")]
    [InlineData("/api/receivers")]
    public async Task CreatingInAWorkspaceThatIsNotOpenIsNotFound(string path)
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();
        Guid closed = await client.OpenWorkspaceAsync(WorkspaceType.Simulator);
        (await client.DeleteAsync($"/api/workspaces/{closed}")).EnsureSuccessStatusCode();

        object body = path == "/api/streams"
            ? new { workspaceId = closed, templateId = "t", name = "s", substitutions = Array.Empty<object>() }
            : new
            {
                workspaceId = closed,
                options = new { transport = new { protocol = "Tcp", role = "Server", port = 0, framing = "Mllp" } },
            };
        HttpResponseMessage response = await client.PostAsJsonAsync(path, body, Json);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal("UnknownWorkspace", Kind(problem));
        Assert.Equal(closed.ToString(), Param(problem, "id"));
        // And nothing was created there to be found later.
        JsonElement listing = await client.GetFromJsonAsync<JsonElement>($"{path}?workspaceId={closed}", Json);
        Assert.Equal(0, listing.GetArrayLength());
    }

    /// <summary>
    /// Pausing a stream that has no run is a conflict naming the status, not a 204 that marks it paused.
    /// </summary>
    [Fact]
    public async Task PausingAStreamWithNoRunIsAConflictThatNamesItsStatus()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();
        string id = await CreateUnscheduledStreamAsync(client);

        HttpResponseMessage response = await client.PostAsync($"/api/streams/{id}/pause", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal("StreamNotRunning", Kind(problem));
        Assert.Equal("Idle", Param(problem, "status"));
    }

    /// <summary>
    /// Changing a listening receiver's connection is a conflict naming the status, not a 204 that changed nothing.
    /// </summary>
    [Fact]
    public async Task ReconfiguringAListeningReceiverIsAConflictThatNamesItsStatus()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();
        Guid workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Receiver);
        object transport = new { protocol = "Tcp", role = "Server", port = 0, framing = "Mllp" };
        HttpResponseMessage started = await client.PostAsJsonAsync(
            "/api/receivers", new { workspaceId, options = new { transport } }, Json);
        string id = (await started.Content.ReadFromJsonAsync<JsonElement>(Json))
            .GetProperty("descriptor").GetProperty("receiverId").GetString()!;

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/receivers/{id}/reconfigure", transport, Json);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal("ReceiverNotStopped", Kind(problem));
        Assert.Equal("Listening", Param(problem, "status"));
        (await client.PostAsync($"/api/receivers/{id}/stop", null)).EnsureSuccessStatusCode();
    }

    /// <summary>
    /// An unknown stream is named in the refusal, not described by the dictionary that failed to find it.
    /// </summary>
    [Fact]
    public async Task StartingAnUnknownStreamIsNotFoundAndNamesIt()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsync("/api/streams/nope/start", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal("Unknown stream 'nope'.", Detail(problem));
        Assert.Equal("UnknownStream", Kind(problem));
        // The id travels as a parameter as well as inside the sentence, which is what lets a renderer name the
        // stream in a sentence of its own rather than parsing it back out of ours.
        Assert.Equal("nope", Param(problem, "id"));
    }

    /// <summary>
    /// A generator refusal is a bad request whose detail is the sentence written for the user.
    /// </summary>
    [Fact]
    public async Task AGenerationRefusalIsABadRequestCarryingItsSentence()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/generate", new GenerateRequest(
            new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.AdtA01, LocalSegments = ["Z-1"] }, null), Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal(
            "'Z-1' is not a locally defined segment id: one is three characters, beginning with 'Z' and "
            + "followed by two upper-case letters or digits.",
            Detail(problem));
        // A generation refusal is named but carries no parameters yet, so its sentence is still the only thing
        // a renderer can show for it — see GenerationRefusalKinds for why that is staged rather than missed.
        Assert.Equal("LocalSegmentIdMalformed", Kind(problem));
        Assert.False(problem.TryGetProperty("params", out _));
    }

    /// <summary>
    /// A fault nobody anticipated is a 500 that says nothing about its cause.
    /// </summary>
    /// <remarks>
    /// No <c>detail</c> is the contract, not an omission: a renderer shows its own translated fallback when there
    /// is none, and an exception's text is neither written for a user nor safe to hand one.
    /// </remarks>
    [Fact]
    public async Task AnUnexpectedFaultIsAServerErrorWithNoDetail()
    {
        ICertificateSource broken = Substitute.For<ICertificateSource>();
        broken.List().Returns(_ => throw new InvalidOperationException("internal detail that must not leak"));
        using WebApplicationFactory<Program> factory = ProductionHost(s => s.AddSingleton(broken));
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.GetAsync("/api/certificates");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.False(problem.TryGetProperty("detail", out _));
        // No kind either: a fault is not a refusal, and naming one would tell a renderer it has a sentence for
        // something it cannot possibly have been written for.
        Assert.False(problem.TryGetProperty("kind", out _));
        Assert.DoesNotContain("must not leak", problem.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A body the framework cannot bind is answered with a problem body too, rather than with nothing.
    /// </summary>
    [Fact]
    public async Task AMalformedBodyIsABadRequestWithAProblemBody()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();

        using StringContent body = new("{\"spec\":", Encoding.UTF8, "application/json");
        HttpResponseMessage response = await client.PostAsync("/api/generate", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        // The framework built this one, so there is no refusal to name it — which is exactly why the contract
        // declares `kind` as optional rather than required.
        Assert.False(problem.TryGetProperty("kind", out _));
    }

    /// <summary>
    /// Saving content under a name that is only whitespace is a refusal the user can act on, not an empty 500.
    /// </summary>
    [Fact]
    public async Task SavingUnderABlankFileNameIsABadRequestThatNamesIt()
    {
        MockFileSystem fileSystem = new();
        using WebApplicationFactory<Program> factory = ProductionHost(s => s.AddSingleton<IFileSystem>(fileSystem));
        using HttpClient client = factory.CreateAuthenticatedClient();
        string dir = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "library");

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/library/save", new SaveToLibraryRequest(dir, "   ", null, OneMessage), Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Equal("LibraryFileNameRequired", Kind(problem));
        Assert.Equal("Enter a file name to save under.", Detail(problem));
        Assert.False(problem.TryGetProperty("params", out _));
        // Refused before anything touched the disk, so a mistake leaves no empty folder behind.
        Assert.False(fileSystem.Directory.Exists(dir));
    }

    /// <summary>
    /// A lookup that finds nothing says what it looked for.
    /// </summary>
    [Fact]
    public async Task AnUnknownTemplateIsNotFoundAndNamesIt()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.GetAsync("/api/templates/nope/messages/0");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Contains("'nope'", Detail(problem), StringComparison.Ordinal);
        Assert.Equal("UnknownSource", Kind(problem));
        Assert.Equal("nope", Param(problem, "id"));
    }

    /// <summary>
    /// A failure still carries the CORS grant, or the renderer cannot read it at all.
    /// </summary>
    /// <remarks>
    /// The exception handler clears the response before writing its own, and a response the browser receives
    /// without <c>Access-Control-Allow-Origin</c> is surfaced to script as a network error with no status and no
    /// body — every other test here would pass while the app shows none of it.
    /// </remarks>
    [Fact]
    public async Task AFailureResponseKeepsTheCorsGrant()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();
        string id = await CreateUnscheduledStreamAsync(client);

        using HttpRequestMessage request = new(HttpMethod.Post, $"/api/streams/{id}/start");
        request.Headers.Add("Origin", "http://localhost:5173");
        HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out IEnumerable<string>? origin));
        Assert.Equal("http://localhost:5173", Assert.Single(origin));
    }

    /// <summary>
    /// A refusal about numbers carries them as parameters, written as the decimal text a sentence interpolates.
    /// </summary>
    /// <remarks>
    /// The one refusal whose parameters are not already strings, so it is the one that would show a culture's
    /// digit grouping or separator if the conversion were left to the ambient culture. Pinned as text rather than
    /// parsed back, because what a renderer receives is text.
    /// </remarks>
    [Fact]
    public async Task ARefusalAboutAnIndexCarriesTheIndexAndTheCount()
    {
        using WebApplicationFactory<Program> factory = ProductionHost();
        using HttpClient client = factory.CreateAuthenticatedClient();
        HttpResponseMessage imported = await client.PostAsJsonAsync(
            "/api/templates", new ImportRequest(null, OneMessage, "one", null), Json);
        TemplateCreatedResponse template = (await imported.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!;

        HttpResponseMessage response = await client.GetAsync($"/api/templates/{template.TemplateId}/messages/7");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement problem = await ProblemAsync(response);
        Assert.Equal("NoMessageAtIndex", Kind(problem));
        Assert.Equal("7", Param(problem, "index"));
        Assert.Equal("1", Param(problem, "count"));
    }

    #endregion
}
