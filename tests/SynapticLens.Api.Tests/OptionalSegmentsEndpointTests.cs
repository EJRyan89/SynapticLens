using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// <c>POST /api/generate/optional-segments</c> offers exactly the positions the generator will accept, and
/// <c>POST /api/generate</c> refuses anything else.
/// </summary>
/// <remarks>
/// The same argument as <see cref="GeneratableTypesEndpointTests"/>, one level down: the Generator UI needs a list
/// of segments to offer, and a list written in the renderer would be a second claim about what the tool supports.
/// Here it would be a worse one — whether a position is on offer turns on the structure the target's profiles
/// publish, on what the message already carries, and on which fields this build can fill, so a renderer
/// reproducing it would be reimplementing the rule rather than mirroring a list.
/// <para>
/// The 400 below is what keeps the guarantee independent of the UI filtering correctly, and it names its reason so
/// a caller can say why rather than only that.
/// </para>
/// </remarks>
public class OptionalSegmentsEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    #endregion

    #region Non-Public Properties/Methods

    private static object TargetOf(string version, params string[] profileIds)
        => new { version, profiles = profileIds.Select(id => new { profileId = id }).ToArray() };

    /// <summary>
    /// The endpoint's whole answer for a target and type.
    /// </summary>
    private sealed record Offered(string[] Segments, Repeat[] Repeatable, object[] TargetWarnings);

    /// <summary>
    /// One repeatable segment as the wire carries it.
    /// </summary>
    private sealed record Repeat(string Segment, int? MaxInstances);

    private static async Task<Offered> OfferAsync(object? target, string msgType)
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/generate/optional-segments", new { standard = target, msgType }, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Offered>(Json))!;
    }

    private static async Task<string[]> OfferedForAsync(object? target, string msgType)
        => (await OfferAsync(target, msgType)).Segments;

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// DEC's [PCD-01] offers the three positions it publishes that this build can fill.
    /// </summary>
    /// <remarks>
    /// Literals read from the published structure: the patient group's <c>NK1</c> and the <c>VISIT</c> group's
    /// <c>PV1</c>, and the order observation's <c>TQ1</c>. <c>UAC</c> is published too and deliberately absent —
    /// its UAC-1.1 is bound to HL70615 and UAC-2 is an ED.
    /// </remarks>
    [Fact]
    public async Task DecOffersThePositionsItPublishesAndThisBuildCanFill()
        => Assert.Equal(
            ["NK1", "PV1", "TQ1"],
            await OfferedForAsync(TargetOf("V26", "pcd-dec"), "ORU^R01"));

    /// <summary>
    /// A target whose profiles publish no structure for the type offers nothing, rather than guessing a position.
    /// </summary>
    [Fact]
    public async Task ATargetWithNoPublishedStructureOffersNothing()
        => Assert.Empty(await OfferedForAsync(TargetOf("V26", "iti-common"), "ADT^A01"));

    /// <summary>
    /// A generated set carries what the endpoint offered, and validates clean.
    /// </summary>
    /// <remarks>
    /// The join the endpoint exists for: what is offered is what <c>POST /api/generate</c> accepts, asserted end
    /// to end rather than trusted because both call the same method.
    /// </remarks>
    [Fact]
    public async Task WhatIsOfferedIsWhatGenerateAccepts()
    {
        object target = TargetOf("V26", "pcd-dec");
        string[] offered = await OfferedForAsync(target, "ORU^R01");

        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/generate",
            new { spec = new { msgType = "ORU^R01", standard = target, optionalSegments = offered } },
            Json);

        response.EnsureSuccessStatusCode();
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Empty(body.GetProperty("validationResults").EnumerateArray());
        Assert.Equal(1, body.GetProperty("messageCount").GetInt32());
    }

    /// <summary>
    /// A segment the endpoint did not offer is refused with a 400 saying why.
    /// </summary>
    [Fact]
    public async Task ASegmentNotOfferedIsRefusedWithAReason()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/generate",
            new
            {
                spec = new
                {
                    msgType = "ORU^R01",
                    standard = TargetOf("V26", "pcd-dec"),
                    optionalSegments = new[] { "UAC" },
                },
            },
            Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("cannot fill", await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// The same answer says how many of each segment the message can carry: an observation without bound, and
    /// next of kin up to the three [PCD-01] admits — with no bound written as an absent number, not a sentinel.
    /// </summary>
    [Fact]
    public async Task TheOfferCarriesHowManyOfEachSegmentAPositionAdmits()
    {
        Repeat[] repeatable = (await OfferAsync(TargetOf("V26", "pcd-dec"), "ORU^R01")).Repeatable;

        Assert.Contains(new Repeat("OBX", null), repeatable);
        Assert.Contains(new Repeat("NK1", 3), repeatable);
        Assert.DoesNotContain(repeatable, r => r.Segment == "PID");
    }

    /// <summary>
    /// A count past what the offer said is refused with a 400 naming the kind, and the sentence saying the most.
    /// </summary>
    [Fact]
    public async Task ACountPastTheOfferIsRefusedWithItsKind()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/generate",
            new
            {
                spec = new
                {
                    msgType = "ORU^R01",
                    standard = TargetOf("V26", "pcd-dec"),
                    optionalSegments = new[] { "NK1" },
                    instances = new[] { new { segment = "NK1", count = 4 } },
                },
            },
            Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("InstancesNotAdmitted", problem.GetProperty("kind").GetString());
        Assert.Contains("at most 3", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    #endregion
}
