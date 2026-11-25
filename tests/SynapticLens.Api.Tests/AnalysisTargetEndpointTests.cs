using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Tests;

/// <summary>
/// <c>POST /api/analysis</c> measures compliance against the target the caller asked about.
/// </summary>
/// <remarks>
/// The analyzer is a singleton, so a reporter that took its validator at construction would measure every
/// request against whatever profile was default. The endpoint is where that would show — a request object can
/// gain a field the handler never reads — so the assertion here is that two targets give two answers, not merely
/// that the field is accepted.
/// </remarks>
public class AnalysisTargetEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // MSH-3..6 empty: optional under base v2.5, required once the IHE ITI common layer applies.
    private const string RoutingLessAdt =
        "MSH|^~\\&|||||20240101120000||ADT^A01|MSG1|P|2.5\rEVN|A01|20240101120000\rPID|1||PATID\rPV1|1|I";

    #endregion

    #region Non-Public Properties/Methods

    private static object StandardOf(bool iheCommon)
    {
        object[] profiles = iheCommon ? [new { profileId = "iti-common" }] : [];
        return new { version = "V251", profiles };
    }

    private static async Task<AnalysisResult> AnalyseAsync(HttpClient client, string sourceId, bool iheCommon)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/analysis", new { sourceId, standard = StandardOf(iheCommon) }, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AnalysisResult>(Json))!;
    }

    private static async Task<string> ImportAsync(HttpClient client)
    {
        HttpResponseMessage imported = await client.PostAsJsonAsync(
            "/api/templates",
            new { content = RoutingLessAdt, name = "routingless.hl7", standard = StandardOf(iheCommon: false) },
            Json);
        imported.EnsureSuccessStatusCode();
        return (await imported.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AnalysisCountsViolationsAgainstTheTargetItWasGiven()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string sourceId = await ImportAsync(client);

        AnalysisResult underBase = await AnalyseAsync(client, sourceId, iheCommon: false);
        AnalysisResult underIhe = await AnalyseAsync(client, sourceId, iheCommon: true);

        Assert.Equal(1, underBase.Compliance.Pass);
        Assert.Empty(underBase.Compliance.NonCompliantDevices);

        Assert.Equal(1, underIhe.Compliance.Fail);
        Assert.Equal(4, underIhe.Compliance.ViolationsByRule["MSH-Required"]);

        // Both targets were honoured in full, so neither answer carries a shortfall.
        Assert.Empty(underBase.TargetWarnings);
        Assert.Empty(underIhe.TargetWarnings);
    }

    /// <summary>
    /// A rollup measured against a partly unimplemented target says so.
    /// </summary>
    /// <remarks>
    /// The analyser is the component that was <em>told</em> a target, so it is the one that has to report what it
    /// could not honour — the same reasoning that moved <c>Standard</c> onto <c>AnalysisOptions</c> in the first
    /// place. Without this, a rollup measured against base v2.5 is indistinguishable from one measured against
    /// the profile the caller actually named.
    /// </remarks>
    [Fact]
    public async Task AnalysisReportsATargetItCouldNotHonourInFull()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        string sourceId = await ImportAsync(client);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/analysis",
            new
            {
                sourceId,
                standard = new { version = "V251", profiles = new[] { new { profileId = "pcd-not-a-profile" } } },
            },
            Json);
        response.EnsureSuccessStatusCode();
        AnalysisResult result = (await response.Content.ReadFromJsonAsync<AnalysisResult>(Json))!;

        // Still a complete rollup over the set — warning is all this does.
        Assert.Equal(1, result.TotalMessages);

        TargetWarning warning = Assert.Single(result.TargetWarnings);
        Assert.Equal(TargetWarningKind.UnknownProfile, warning.Kind);
        Assert.Equal("pcd-not-a-profile", warning.Subject);
    }

    #endregion
}
