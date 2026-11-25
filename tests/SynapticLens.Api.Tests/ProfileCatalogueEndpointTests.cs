using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// <c>GET /api/hl7/profiles</c> serves the conformance catalogue's <em>structure</em>, and none of its prose.
/// </summary>
/// <remarks>
/// The target picker has to know three things no frontend can derive: which profiles a profile implies, which
/// HL7 version each is defined over, and which transactions each defines. Mirroring them in the renderer would
/// be a second claim about the catalogue, free to drift — the same argument that put
/// <c>POST /api/generate/message-types</c> on the wire rather than in the UI.
/// <para>
/// What must <em>not</em> cross is the English. <c>IheProfileInfo.DisplayName</c> is a source-reading label, and
/// a name composed on the server is a name that can never be read in another language; the renderer names a
/// profile from its own catalogue, keyed by id. That is asserted here rather than left to reviewer discipline,
/// because adding a field to a response record is exactly the change nobody notices.
/// </para>
/// </remarks>
public class ProfileCatalogueEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// One catalogued profile as a consumer reads it, with its enums as the strings they arrive as.
    /// </summary>
    private sealed record Profile(
        string Id,
        string Domain,
        string[] Requires,
        string[] Transactions,
        string[] MessageTypes,
        string? DefinedOverVersion,
        string? TfRevision);

    /// <summary>
    /// One catalogued content module as a consumer reads it.
    /// </summary>
    private sealed record ContentModule(string Id, string[] AppliesWithin, string TfRevision);

    private sealed record Catalogue(Profile[] Profiles, ContentModule[] ContentModules);

    private static async Task<HttpResponseMessage> GetAsync()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.GetAsync("/api/hl7/profiles");
        response.EnsureSuccessStatusCode();
        return response;
    }

    private static async Task<Catalogue> CatalogueAsync()
    {
        using HttpResponseMessage response = await GetAsync();
        return (await response.Content.ReadFromJsonAsync<Catalogue>(Json))!;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Every profile the build implements is offered, so the picker's list cannot be shorter than the truth.
    /// </summary>
    [Fact]
    public async Task EveryImplementedProfileIsServed()
    {
        Catalogue catalogue = await CatalogueAsync();

        Assert.Equal(
            [
                "iti-common", "iti-pam-encounter", "iti-pam-identity", "iti-pdq", "iti-pix", "pcd-acm",
                "pcd-common", "pcd-dec", "pcd-idco", "pcd-ipec", "pcd-memdmc", "pcd-memls", "pcd-pcim", "pcd-piv",
            ],
            catalogue.Profiles.Select(p => p.Id).Order());
    }

    /// <summary>
    /// A transaction profile carries the layer it is defined on top of, which is what lets the picker show an
    /// implied layer as applied rather than as unticked.
    /// </summary>
    /// <remarks>
    /// The defect this closes: <c>WithRequired</c> expands the closure server-side, so ticking DEC has always
    /// applied the PCD common layer — while the panel showed that box clear. The UI was reporting a target it
    /// was not sending.
    /// </remarks>
    [Fact]
    public async Task ATransactionProfileCarriesTheLayerItRequires()
    {
        Catalogue catalogue = await CatalogueAsync();

        Profile dec = catalogue.Profiles.Single(p => p.Id == "pcd-dec");
        Profile common = catalogue.Profiles.Single(p => p.Id == "pcd-common");

        Assert.Equal(["pcd-common"], dec.Requires);
        Assert.Empty(common.Requires);
    }

    /// <summary>
    /// A profile carries the version it is defined over, so the picker can refuse the pairing up front.
    /// </summary>
    /// <remarks>
    /// Without it every PCD profile ticks happily over v2.5.1 and comes back afterwards as eight
    /// <c>ProfileNotDefinedOverVersion</c> warnings — a target the control could have known was incoherent
    /// before it was sent.
    /// </remarks>
    [Fact]
    public async Task AProfileCarriesTheVersionItIsDefinedOver()
    {
        Catalogue catalogue = await CatalogueAsync();

        Assert.Equal("V26", catalogue.Profiles.Single(p => p.Id == "pcd-acm").DefinedOverVersion);

        // The common layers constrain the MSH of whatever they are layered under, so they claim no version and
        // are applicable over any of them. Null rather than a version is what says so.
        Assert.Null(catalogue.Profiles.Single(p => p.Id == "iti-common").DefinedOverVersion);
    }

    /// <summary>
    /// A profile carries its transaction numbers and its MSH-9 values — the two identities of one transaction.
    /// </summary>
    [Fact]
    public async Task AProfileCarriesBothIdentitiesOfItsTransactions()
    {
        Catalogue catalogue = await CatalogueAsync();

        Profile acm = catalogue.Profiles.Single(p => p.Id == "pcd-acm");

        Assert.Equal(["PCD-04", "PCD-05"], acm.Transactions);
        Assert.Equal(["ORU^R40^ORU_R40", "ORA^R41^ORA_R41"], acm.MessageTypes);
    }

    /// <summary>
    /// A content module carries the profiles it may be enabled within, which is what makes it appear under a
    /// host rather than sitting permanently disabled.
    /// </summary>
    [Fact]
    public async Task AContentModuleCarriesTheProfilesItAppliesWithin()
    {
        Catalogue catalogue = await CatalogueAsync();

        ContentModule wcm = Assert.Single(catalogue.ContentModules);

        Assert.Equal("wcm", wcm.Id);
        Assert.Equal(["pcd-dec", "pcd-acm"], wcm.AppliesWithin);
    }

    /// <summary>
    /// No English crosses the wire — not a display name, not a description, nothing a translator would own.
    /// </summary>
    /// <remarks>
    /// Asserted on the raw property names rather than on the deserialised record, because a record deserialises
    /// happily while ignoring an extra field: reading the payload is the only way to see one that was added.
    /// The catalogue's own <c>DisplayName</c> is the specific thing this keeps off the wire, so it is named, and
    /// the property set is pinned whole so a differently-named prose field cannot slip past a check that only
    /// looked for that one.
    /// </remarks>
    [Fact]
    public async Task TheResponseCarriesNoProse()
    {
        using HttpResponseMessage response = await GetAsync();
        using JsonDocument payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        JsonElement profile = payload.RootElement.GetProperty("profiles")[0];
        string[] served = [.. profile.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

        Assert.Equal(
            ["definedOverVersion", "domain", "id", "messageTypes", "requires", "tfRevision", "transactions"],
            served);
        Assert.DoesNotContain("IHE ITI common constraints", await response.Content.ReadAsStringAsync());
    }

    #endregion
}
