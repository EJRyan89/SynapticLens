using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Tests;

/// <summary>
/// Re-validating an existing source (<c>POST /api/templates/{id}/validate</c>) must run the checks afresh under
/// the requested standard, not replay the findings import happened to store.
/// </summary>
/// <remarks>
/// That distinction is the whole endpoint. Import stamps a source with whatever target was selected at the time,
/// and the registry keeps those findings for the library's error counts — so an endpoint that returned them
/// would answer every question with the same list and look perfectly correct against a single-standard test.
/// The fixture here is the one <see cref="ImportStandardTests"/> uses for the same reason: MSH-3..6 are optional
/// in base v2.5 and required once the IHE ITI common layer is applied, so one source yields two different
/// verdicts and asking for the other one has to change the answer.
/// <para>
/// Each test stands up its own host, because the registry is per-host state these tests both write and read.
/// </para>
/// </remarks>
public class RevalidateEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // MSH-3..6 empty; otherwise a valid ADT^A01, so the routing fields are the only variable between targets.
    private const string RoutingLessAdt =
        "MSH|^~\\&|||||20240101120000||ADT^A01|MSG1|P|2.5\rEVN|A01|20240101120000\rPID|1||PATID\rPV1|1|I";

    #endregion

    #region Non-Public Properties/Methods

    private static object StandardOf(bool iheCommon)
    {
        object[] profiles = iheCommon ? [new { profileId = "iti-common" }] : [];
        return new { version = "V251", profiles };
    }

    /// <summary>
    /// A target naming profiles by raw id, so a test can ask about one the catalogue does not implement.
    /// </summary>
    private static object StandardOf(params string[] profileIds)
        => new { version = "V251", profiles = profileIds.Select(id => new { profileId = id }).ToArray() };

    /// <summary>
    /// Imports the fixture under base v2.5 — no IHE layer — and returns its source id.
    /// </summary>
    private static async Task<string> ImportUnderBaseV25Async(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates",
            new { content = RoutingLessAdt, name = "routingless.hl7", standard = StandardOf(iheCommon: false) },
            Json);
        response.EnsureSuccessStatusCode();
        TemplateCreatedResponse? created = await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json);
        return created!.TemplateId;
    }

    private static async Task<TemplateValidatedResponse> RevalidateAsync(
        HttpClient client, string templateId, bool iheCommon)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/templates/{templateId}/validate",
            new { standard = StandardOf(iheCommon) },
            Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TemplateValidatedResponse>(Json))!;
    }

    private static int RoutingErrorCount(TemplateValidatedResponse response)
        => response.ValidationResults.Count(
            v => v.Severity == Severity.Error && v.Segment == "MSH" && v.FieldIndex is >= 3 and <= 6);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task RevalidatingUnderTheImportedStandardReturnsTheSameVerdict()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string templateId = await ImportUnderBaseV25Async(client);
        TemplateValidatedResponse checkedAgain = await RevalidateAsync(client, templateId, iheCommon: false);

        Assert.Equal(templateId, checkedAgain.TemplateId);
        Assert.Equal(1, checkedAgain.MessageCount);
        Assert.DoesNotContain(checkedAgain.ValidationResults, v => v.Severity == Severity.Error);
    }

    /// <summary>
    /// The load-bearing one: the same source, asked about a stricter target, must answer differently.
    /// </summary>
    [Fact]
    public async Task RevalidatingUnderAStricterStandardFindsWhatImportDidNot()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string templateId = await ImportUnderBaseV25Async(client);
        TemplateValidatedResponse asImported = await RevalidateAsync(client, templateId, iheCommon: false);
        TemplateValidatedResponse underIhe = await RevalidateAsync(client, templateId, iheCommon: true);

        Assert.Equal(0, RoutingErrorCount(asImported));
        // MSH-3, 4, 5, 6 each missing → four required-field errors the base-v2.5 import never raised.
        Assert.Equal(4, RoutingErrorCount(underIhe));
    }

    /// <summary>
    /// A finding names a message by index; reading that message is what makes the finding actionable.
    /// </summary>
    [Fact]
    public async Task TheMessageAFindingNamesCanBeRead()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string templateId = await ImportUnderBaseV25Async(client);
        MessageDetail? message = await client.GetFromJsonAsync<MessageDetail>(
            $"/api/templates/{templateId}/messages/0", Json);

        Assert.Equal("ADT^A01", message!.MsgType);
        Assert.Contains("PID|1||PATID", message.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadingAMessagePastTheEndOfASourceIsNotFound()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string templateId = await ImportUnderBaseV25Async(client);
        HttpResponseMessage response = await client.GetAsync(
            new Uri($"/api/templates/{templateId}/messages/7", UriKind.Relative));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// A target naming a profile this build does not implement is answered, and the shortfall is reported.
    /// </summary>
    /// <remarks>
    /// The endpoint is where this matters, because the response is the only thing a caller sees: before the
    /// warning existed, asking about <c>iti-common-typo</c> returned the base-v2.5 verdict — clean — with nothing
    /// to distinguish it from a target that had genuinely been honoured. Both halves are asserted for that
    /// reason: the batch still completes with the findings it would have produced anyway, *and* it says so.
    /// </remarks>
    [Fact]
    public async Task RevalidatingAgainstAnUnknownProfileCompletesAndReportsWhatItCouldNotHonour()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string templateId = await ImportUnderBaseV25Async(client);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/templates/{templateId}/validate",
            new { standard = StandardOf("iti-common", "pcd-not-a-profile") },
            Json);
        response.EnsureSuccessStatusCode();
        TemplateValidatedResponse verdict =
            (await response.Content.ReadFromJsonAsync<TemplateValidatedResponse>(Json))!;

        // The known half of the target was still applied in full — four routing fields the ITI layer requires.
        Assert.Equal(4, RoutingErrorCount(verdict));

        TargetWarning warning = Assert.Single(verdict.TargetWarnings);
        Assert.Equal(TargetWarningKind.UnknownProfile, warning.Kind);
        Assert.Equal("pcd-not-a-profile", warning.Subject);
    }

    [Fact]
    public async Task RevalidatingAgainstAFullyImplementedTargetReportsNoShortfall()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string templateId = await ImportUnderBaseV25Async(client);
        TemplateValidatedResponse checkedAgain = await RevalidateAsync(client, templateId, iheCommon: true);

        Assert.Empty(checkedAgain.TargetWarnings);
    }

    [Fact]
    public async Task RevalidatingAnUnknownSourceIsNotFound()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates/no-such-source/validate",
            new { standard = StandardOf(iheCommon: false) },
            Json);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    #endregion
}
