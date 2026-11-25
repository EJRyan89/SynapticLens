using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Api.Tests;

/// <summary>
/// A source row says which target its counts were reached under, and which target its messages claim.
/// </summary>
/// <remarks>
/// The two are what let the renderer stop a row's error count reading as a verdict in general, and let the
/// Validator offer the target a set names for itself. Asserted over the wire because the renderer reads them from
/// the listing, not from the registry.
/// </remarks>
public class SourceTargetsEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // An infusion event naming IPEC in MSH-21, exactly as the publisher's reference message does.
    private const string ClaimsIpec =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R42^ORU_R01|M1|P|2.6|||AL|NE|||||"
        + "IHE_PCD_010^IHEPCD^1.3.6.1.4.1.19376.1.6.1.10.1^ISO\rPID|1||X\r";

    private const string ClaimsNothing =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.6\rEVN|A01|20240101120000\rPID|1||1\r";

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<TemplateSummary> ImportAndListAsync(HttpClient client, string content, object standard)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates", new { content, name = "s.hl7", standard }, Json);
        response.EnsureSuccessStatusCode();
        string id = (await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!.TemplateId;

        TemplateSummary[] rows = (await client.GetFromJsonAsync<TemplateSummary[]>("/api/templates", Json))!;
        return Assert.Single(rows, r => r.TemplateId == id);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task ARowCarriesTheTargetItsCountsWereReachedUnder()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        TemplateSummary row = await ImportAndListAsync(
            client, ClaimsNothing, new { version = "V251", profiles = new[] { new { profileId = "iti-common" } } });

        Assert.Equal(Hl7Version.V251, row.Standard.Version);
        Assert.Equal(["iti-common"], row.Standard.Profiles.Select(p => p.ProfileId));
    }

    /// <summary>
    /// The claimed target is the messages' own, whatever the source was imported under.
    /// </summary>
    [Fact]
    public async Task ARowCarriesTheTargetItsMessagesClaim()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        TemplateSummary row = await ImportAndListAsync(
            client, ClaimsIpec, new { version = "V26", profiles = new[] { new { profileId = "iti-common" } } });

        Hl7Standard claimed = Assert.IsType<Hl7Standard>(row.ClaimedTarget);
        Assert.Equal(Hl7Version.V26, claimed.Version);
        Assert.Equal(["pcd-ipec"], claimed.Profiles.Select(p => p.ProfileId));
    }

    [Fact]
    public async Task ARowWhoseMessagesClaimNothingSaysSo()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        TemplateSummary row = await ImportAndListAsync(
            client, ClaimsNothing, new { version = "V26", profiles = new[] { new { profileId = "pcd-dec" } } });

        Assert.Null(row.ClaimedTarget);
    }

    #endregion
}
