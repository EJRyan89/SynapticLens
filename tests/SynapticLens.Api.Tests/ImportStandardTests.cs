using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Tests;

/// <summary>
/// The import path (<c>POST /api/templates</c>) must validate a source under the caller's selected standard, not
/// always the default. A message missing the MSH routing fields (MSH-3..6) is clean under base v2.5 but fails
/// under v2.5 + IHE, which raises those fields to required — so whether the errors appear is the proof the
/// standard was threaded through, rather than the endpoint hardcoding the default profile.
/// </summary>
/// <remarks>
/// Each test stands up its own host. A shared <see cref="WebApplicationFactory{TEntryPoint}"/> would hand both
/// tests the same <c>ImportRegistry</c>, and these tests read their assertions back out of what import returned —
/// so one test's imports would be sitting in the other's registry.
/// </remarks>
public class ImportStandardTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // MSH-3..6 empty; otherwise a valid ADT^A01 (EVN/PID/PV1 present), so the routing fields are the only variable.
    private const string RoutingLessAdt =
        "MSH|^~\\&|||||20240101120000||ADT^A01|MSG1|P|2.5\rEVN|A01|20240101120000\rPID|1||PATID\rPV1|1|I";

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<TemplateCreatedResponse> ImportAsync(HttpClient client, bool iheCommon)
        => await ImportUnderAsync(client, "V251", iheCommon ? ["iti-common"] : []);

    private static async Task<TemplateCreatedResponse> ImportUnderAsync(
        HttpClient client, string version, params string[] profileIds)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates",
            new
            {
                content = RoutingLessAdt,
                name = "routingless.hl7",
                standard = new { version, profiles = profileIds.Select(id => new { profileId = id }).ToArray() },
            },
            Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!;
    }

    /// <summary>
    /// The library row for a source, as <c>GET /api/templates</c> reports it.
    /// </summary>
    private static async Task<TemplateSummary> ListedAsync(HttpClient client, string templateId)
    {
        HttpResponseMessage response = await client.GetAsync(new Uri("/api/templates", UriKind.Relative));
        response.EnsureSuccessStatusCode();
        TemplateSummary[] rows = (await response.Content.ReadFromJsonAsync<TemplateSummary[]>(Json))!;
        return rows.Single(r => r.TemplateId == templateId);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task ImportUnderBaseV25HasNoRoutingErrors()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        TemplateCreatedResponse created = await ImportAsync(client, iheCommon: false);
        Assert.DoesNotContain(created.ValidationResults, v => v.Severity == Severity.Error);
    }

    [Fact]
    public async Task ImportUnderIheFlagsTheMissingRoutingFields()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        TemplateCreatedResponse created = await ImportAsync(client, iheCommon: true);
        // MSH-3, 4, 5, 6 each missing → four required-field errors that base v2.5 would not raise.
        int routingErrors = created.ValidationResults.Count(
            v => v.Severity == Severity.Error && v.Segment == "MSH" && v.FieldIndex is >= 3 and <= 6);
        Assert.Equal(4, routingErrors);
    }

    /// <summary>
    /// A target the build could not honour in full is reported at import, and stays with the source afterwards.
    /// </summary>
    /// <remarks>
    /// The second half is the one that matters. Import <em>stores</em> its findings as the source's error counts,
    /// so without this the library row sits there labelled with a verdict reached under less than the operator
    /// selected — and re-validating the same source in the Validator produces a different answer with nothing to
    /// explain the disagreement. Reporting it once, at the moment of import, does not fix a row that keeps
    /// saying the wrong thing for the rest of the session.
    /// <para>
    /// DEC over v2.5 is the reachable case rather than a contrived one: the settings picker cannot offer a
    /// profile the catalogue does not know, but it will happily pair DEC with v2.5, and every import made under
    /// those settings is counted against a claim this build itself reports as incoherent.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AnUnhonouredTargetIsReportedAtImportAndStaysWithTheSource()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        TemplateCreatedResponse created = await ImportUnderAsync(client, "V251", "pcd-dec");

        TargetWarning atImport = Assert.Single(created.TargetWarnings);
        Assert.Equal(TargetWarningKind.ProfileNotDefinedOverVersion, atImport.Kind);
        Assert.Equal("pcd-dec", atImport.Subject);

        TemplateSummary listed = await ListedAsync(client, created.TemplateId);
        Assert.Equal(created.TargetWarnings, listed.TargetWarnings);
    }

    /// <summary>
    /// A target honoured in full leaves the source unmarked, so the marker means something when it appears.
    /// </summary>
    [Fact]
    public async Task ATargetTheBuildHonoursInFullLeavesTheSourceUnmarked()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        TemplateCreatedResponse created = await ImportUnderAsync(client, "V26", "pcd-dec");

        Assert.Empty(created.TargetWarnings);
        Assert.Empty((await ListedAsync(client, created.TemplateId)).TargetWarnings);
    }

    #endregion
}
