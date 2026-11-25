using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Api.Tests;

/// <summary>
/// Promoting a receiver capture (<c>POST /api/receivers/{id}/promote</c>) must validate the promoted messages
/// under the caller's standard, and its optional request body must actually bind. Uses the same MSH-3..6 lever
/// as the import test: a routing-less capture promoted under base v2.5 has no errors; under v2.5 + IHE it has
/// four. The error count is read back from the source library, since the promote response carries only the id.
/// </summary>
/// <remarks>
/// Each case stands up its own host. The two theory cases each start a receiver through the DI singleton and
/// promote its capture, so a shared host would give them one <c>ReceiverManager</c> and one source library
/// between them — and the assertion is read back out of that library.
/// </remarks>
public class PromoteStandardTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Valid ADT^A01 except MSH-3..6 (sending/receiving app + facility) are empty — the fields IHE raises to R+.
    private const string RoutingLessAdt =
        "MSH|^~\\&|||||20240101120000||ADT^A01|MSG1|P|2.5\rEVN|A01|20240101120000\rPID|1||PATID\rPV1|1|I";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Starts a receiver on the host's own manager and delivers one routing-less message into its capture.
    /// </summary>
    /// <remarks>
    /// Driven through the same DI singleton the promote endpoint resolves, so the endpoint sees the capture this
    /// produces. Shared by the cases below rather than written out per test — this is the setup, not the
    /// guarantee, and two copies of it is what the duplication gate is for.
    /// </remarks>
    private static async Task<string> CaptureOneMessageAsync(WebApplicationFactory<Program> factory)
    {
        ReceiverManager manager = factory.Services.GetRequiredService<ReceiverManager>();
        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), new ReceiverOptions
        {
            Transport = new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 0, Framing = Framing.Mllp },
            ValidateOnReceive = false, // capture regardless of the receiver's own profile; promote re-validates
        });

        await using (TcpTransport sender = new(new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Client, Host = "127.0.0.1", Port = desc.Port }))
        await using (ITransportChannel ch = await sender.OpenAsync())
        {
            await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(RoutingLessAdt));
        }

        await Wait.Until(() => manager.Get(desc.ReceiverId)!.MessagesReceived > 0);
        return desc.ReceiverId;
    }

    private static async Task<PromoteResponse> PromoteUnderAsync(
        HttpClient client, string receiverId, string version, params string[] profileIds)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/receivers/{receiverId}/promote",
            new { standard = new { version, profiles = profileIds.Select(id => new { profileId = id }).ToArray() } },
            Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PromoteResponse>(Json))!;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory]
    [InlineData(false, 0)] // base v2.5: MSH-3..6 optional → clean
    [InlineData(true, 4)] // v2.5 + IHE common: MSH-3..6 required → four errors
    public async Task PromoteValidatesTheCaptureUnderTheRequestedStandard(bool iheCommon, int expectedErrors)
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string receiverId = await CaptureOneMessageAsync(factory);

        // Promote over HTTP with a standard body — this exercises the optional-body binding, not just the validator.
        PromoteResponse promoted = await PromoteUnderAsync(
            client, receiverId, "V251", iheCommon ? ["iti-common"] : []);

        // Read the error count back from the source library, which is where it is stored and shown.
        TemplateSummary[] templates = (await client.GetFromJsonAsync<TemplateSummary[]>("/api/templates", Json))!;
        TemplateSummary entry = Assert.Single(templates, t => t.TemplateId == promoted.SourceId);
        Assert.Equal(expectedErrors, entry.ErrorCount);
    }

    /// <summary>
    /// A capture promoted under a target the build could not honour says so, and the source keeps saying so.
    /// </summary>
    /// <remarks>
    /// Promotion is the import path's twin: it validates as it registers and the findings become the library's
    /// error counts, so the same row sits there qualified by nothing. The receiver reads its target from the
    /// app-wide settings rather than a per-tab picker, which makes this the shortfall least likely to be
    /// noticed and most likely to be stale.
    /// </remarks>
    [Fact]
    public async Task ACapturePromotedUnderAnUnhonouredTargetKeepsTheShortfall()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string receiverId = await CaptureOneMessageAsync(factory);
        PromoteResponse promoted = await PromoteUnderAsync(client, receiverId, "V251", "pcd-dec");

        TargetWarning atPromote = Assert.Single(promoted.TargetWarnings);
        Assert.Equal(TargetWarningKind.ProfileNotDefinedOverVersion, atPromote.Kind);
        Assert.Equal("pcd-dec", atPromote.Subject);

        TemplateSummary[] templates = (await client.GetFromJsonAsync<TemplateSummary[]>("/api/templates", Json))!;
        TemplateSummary listed = Assert.Single(templates, t => t.TemplateId == promoted.SourceId);
        Assert.Equal(promoted.TargetWarnings, listed.TargetWarnings);
    }

    #endregion
}
