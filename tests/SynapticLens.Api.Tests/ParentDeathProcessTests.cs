using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// The API as Electron runs it: a child process holding its parent's end of a stdin pipe. When that end closes the
/// API stops, and with it everything it started.
/// </summary>
/// <remarks>
/// End to end through the real apphost, because the property is about a process and not a class: that the wiring in
/// <c>Program.cs</c> starts the watch after the handshake, that stopping the host disposes the managers, and that
/// the process exits with success. Closing the pipe from the test is what the operating system does to a dead
/// parent's handles, so it stands for a crash and a hard kill as well as a clean quit. Every test reaps the child
/// in a <c>finally</c> through <see cref="SpawnedApi"/>, because the failure under test is an API left running.
/// </remarks>
public class ParentDeathProcessTests
{
    #region Non-Public Data Members

    // Generous for a loaded CI runner, and a bound rather than a wait: the stop itself takes a moment.
    private static readonly TimeSpan ExitBound = TimeSpan.FromSeconds(15);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private const string OneMessage =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<T> PostAsync<T>(HttpClient client, string route, object body)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(route, body, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task PostAsync(HttpClient client, string route, object body)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(route, body, Json);
        response.EnsureSuccessStatusCode();
    }

    // Reads until the peer has ended the connection, discarding what the stream sends meanwhile. A reset counts as
    // the end: a process killed with data in flight can produce either, and both mean the socket is gone.
    private static async Task ReadUntilTheConnectionEndsAsync(NetworkStream stream)
    {
        byte[] buffer = new byte[4096];
        try
        {
            while (await stream.ReadAsync(buffer) > 0)
            {
            }
        }
        catch (IOException)
        {
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// An idle API exits with success once its stdin ends, and says why.
    /// </summary>
    [Fact]
    public async Task AnIdleApiExitsWhenItsStandardInputEnds()
    {
        await using SpawnedApi api = await SpawnedApi.StartAsync();

        api.CloseStandardInput();
        int exitCode = await api.WaitForExitAsync(ExitBound);

        Assert.Equal(0, exitCode);
        Assert.Contains("standard input closed", api.Output, StringComparison.Ordinal);
    }

    /// <summary>
    /// A running stream is not what keeps the API alive: the API stops, and the connection the stream held to its
    /// peer ends with it.
    /// </summary>
    /// <remarks>
    /// The peer is owned by the test, so what is asserted is the thing a user would see: the port the stream sent
    /// to stops being written to. Without the stop, the API stays up and the stream keeps sending to it for as long
    /// as the machine runs.
    /// </remarks>
    [Fact]
    public async Task ARunningStreamEndsWithTheApi()
    {
        // The peer stays bound for the whole test, so the port it reports is never handed on after being given
        // back, which is the race the bind-zero rule in ListeningPortTests exists to keep out.
        using TcpListener peer = new(IPAddress.Loopback, port: 0);
        peer.Start();
        int peerPort = ((IPEndPoint)peer.LocalEndpoint).Port;
        await using SpawnedApi api = await SpawnedApi.StartAsync();
        using HttpClient client = api.CreateClient();

        Workspace workspace = await PostAsync<Workspace>(client, "/api/workspaces", new { type = "Simulator", displayName = "w" });
        TemplateCreatedResponse template = await PostAsync<TemplateCreatedResponse>(
            client, "/api/templates", new { content = OneMessage, name = "one.hl7" });
        StreamCreatedResponse stream = await PostAsync<StreamCreatedResponse>(client, "/api/streams", new
        {
            workspaceId = workspace.WorkspaceId,
            templateId = template.TemplateId,
            name = "s",
            substitutions = Array.Empty<object>(),
        });
        string streamId = stream.Descriptor.StreamId;
        await PostAsync(client, $"/api/streams/{streamId}/connect", new { protocol = "Tcp", role = "Client", host = "127.0.0.1", port = peerPort });
        await PostAsync(client, $"/api/streams/{streamId}/schedule", new { mode = "FixedRate", fixedRateHz = 10, speedMultiplier = 1, loopCount = 0 });
        await PostAsync(client, $"/api/streams/{streamId}/start", new { });

        using TcpClient accepted = await peer.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(30));
        NetworkStream received = accepted.GetStream();
        byte[] firstBytes = new byte[1];
        int read = await received.ReadAsync(firstBytes).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(read > 0, "The stream sent nothing before its stdin was closed, so the test proved nothing.");

        api.CloseStandardInput();
        int exitCode = await api.WaitForExitAsync(ExitBound);
        await ReadUntilTheConnectionEndsAsync(received).WaitAsync(ExitBound);

        Assert.Equal(0, exitCode);
    }

    #endregion
}
