using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Tests;

/// <summary>
/// Creating a stream or a receiver reports the parts of the conformance target this build could not honour.
/// </summary>
/// <remarks>
/// These were the last two endpoints to accept an <c>Hl7Standard</c> in silence. Unlike import, promotion and
/// generation they register no verdict — a stream checks the acknowledgements it reads back and a receiver
/// checks what arrives, both as it happens — so nothing they produce is left carrying counts that need
/// qualifying. Reporting here is for uniformity: an operator should not have to learn which actions answer for
/// their target and which do not.
/// <para>
/// Each test stands up its own host, the same reason the import and promote tests do: these read their
/// assertions back out of managers the host owns.
/// </para>
/// </remarks>
public class CreationTargetWarningTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private const string OneMessage =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private static object TargetOf(string version, params string[] profileIds)
        => new { version, profiles = profileIds.Select(id => new { profileId = id }).ToArray() };

    private static async Task<string> ImportAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates", new { content = OneMessage, name = "s.hl7" }, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;
    }

    /// <summary>
    /// Creates a stream, sending <paramref name="standard"/> as the target — or omitting it entirely when null.
    /// </summary>
    private static async Task<StreamCreatedResponse> CreateStreamAsync(HttpClient client, object? standard)
    {
        string templateId = await ImportAsync(client);
        object body = standard is null
            ? new { workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Simulator), templateId, name = "s", substitutions = Array.Empty<object>() }
            : new { workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Simulator), templateId, name = "s", substitutions = Array.Empty<object>(), standard };

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/streams", body, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<StreamCreatedResponse>(Json))!;
    }

    private static async Task<ReceiverStartedResponse> StartReceiverAsync(HttpClient client, object standard)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/receivers",
            new
            {
                workspaceId = await client.OpenWorkspaceAsync(WorkspaceType.Receiver),
                options = new
                {
                    transport = new { protocol = "Tcp", role = "Server", port = 0, framing = "Mllp" },
                    standard,
                },
            },
            Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ReceiverStartedResponse>(Json))!;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task CreatingAStreamUnderAnUnhonouredTargetReportsIt()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        StreamCreatedResponse created = await CreateStreamAsync(client, TargetOf("V251", "pcd-dec"));

        TargetWarning warning = Assert.Single(created.TargetWarnings);
        Assert.Equal(TargetWarningKind.ProfileNotDefinedOverVersion, warning.Kind);
        Assert.Equal("pcd-dec", warning.Subject);
    }

    [Fact]
    public async Task CreatingAStreamUnderAHonouredTargetReportsNothing()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        Assert.Empty((await CreateStreamAsync(client, TargetOf("V26", "pcd-dec"))).TargetWarnings);
    }

    /// <summary>
    /// A stream created without naming a target still answers, rather than failing on the absent one.
    /// </summary>
    /// <remarks>
    /// <b>This does not discriminate how the endpoint reads the target, and saying otherwise would be a false
    /// claim.</b> <c>CreateStreamRequest.Standard</c> is nullable and <c>StreamInstance</c> resolves a null to
    /// <see cref="Hl7Standard.Default"/> — which is honoured in full by construction, so reading the request and
    /// reading the resolved instance both yield an empty list here, and no test can tell them apart. The
    /// endpoint reads the instance because that is what will actually be applied and it is the rule every other
    /// reporting site follows; the reading is a design choice held by that convention, not by this test.
    /// <para>
    /// What this does pin is that the nullable path answers at all — an endpoint that dereferenced the absent
    /// target would throw here, and nothing else in this class sends no target.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AStreamCreatedWithNoTargetStillAnswers()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        StreamCreatedResponse created = await CreateStreamAsync(client, standard: null);

        Assert.Empty(created.TargetWarnings);
        Assert.False(string.IsNullOrEmpty(created.Descriptor.StreamId));
    }

    [Fact]
    public async Task StartingAReceiverUnderAnUnhonouredTargetReportsIt()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        ReceiverStartedResponse started = await StartReceiverAsync(client, TargetOf("V251", "pcd-dec"));

        TargetWarning warning = Assert.Single(started.TargetWarnings);
        Assert.Equal(TargetWarningKind.ProfileNotDefinedOverVersion, warning.Kind);
        Assert.Equal("pcd-dec", warning.Subject);
        // The receiver still started: the target is what fell short, not the request.
        Assert.False(string.IsNullOrEmpty(started.Descriptor.ReceiverId));
    }

    [Fact]
    public async Task StartingAReceiverUnderAHonouredTargetReportsNothing()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        Assert.Empty((await StartReceiverAsync(client, TargetOf("V26", "pcd-dec"))).TargetWarnings);
    }

    #endregion
}
