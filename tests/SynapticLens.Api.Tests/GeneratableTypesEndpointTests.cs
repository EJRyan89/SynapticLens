using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// <c>POST /api/generate/message-types</c> offers exactly what the generator can synthesize for the target asked
/// about, and <c>POST /api/generate</c> refuses anything else.
/// </summary>
/// <remarks>
/// The Generator UI needs a list of types to offer, and the tempting shortcut is to write one in the frontend.
/// That list would be a second claim about what the tool supports, free to drift from the structure map — and
/// drift in the wrong direction offers the user a type the generator refuses. Serving it keeps one source of
/// truth.
/// <para>
/// The target matters, which is the correction this endpoint carries. A profile pins MSH-9 to its own
/// transactions, so a target-blind list offered ten types under DEC that the validator then rejected and eleven
/// under ACM, every one of which failed. The 400 below is what keeps the guarantee independent of the UI
/// filtering correctly.
/// </para>
/// </remarks>
public class GeneratableTypesEndpointTests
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
    /// The endpoint's whole answer for a target: the types, and what the target could not honour.
    /// </summary>
    private sealed record Offered(string[] Types, TargetWarning[] TargetWarnings);

    /// <summary>
    /// One warning as it appears <em>on the wire</em>, with its enums read as the strings a consumer sees.
    /// </summary>
    /// <remarks>
    /// Deliberately not the production <c>TargetWarning</c>: deserialising into that type would compare each
    /// enum against itself and pin nothing, while these are the values the renderer keys its catalogue on.
    /// </remarks>
    private sealed record TargetWarning(string Kind, string Subject, string? RequiredVersion);

    private static async Task<Offered> AnswerForAsync(object? target)
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/generate/message-types", new { standard = target }, Json);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<Offered>(Json))!;
    }

    private static async Task<string[]> OfferedForAsync(object? target)
        => (await AnswerForAsync(target)).Types;

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task WithNoProfileConstrainingTheTypeEveryGeneratableTypeIsOffered()
    {
        string[] types = await OfferedForAsync(TargetOf("V26", "iti-common"));

        Assert.Contains("ADT^A01", types);
        Assert.Contains("ORU^R01", types);
    }

    /// <summary>
    /// An ACK has a known structure — so it is validated — but is meaningless without the message it answers.
    /// </summary>
    [Fact]
    public async Task AnAcknowledgementIsNotOffered()
    {
        string[] types = await OfferedForAsync(TargetOf("V26", "iti-common"));

        Assert.DoesNotContain("ACK", types);
    }

    /// <summary>
    /// DEC defines exactly one transaction ([PCD-01], an <c>ORU^R01</c>), so it offers exactly one type.
    /// </summary>
    [Fact]
    public async Task DecOffersOnlyItsOwnTransaction()
    {
        string[] types = await OfferedForAsync(TargetOf("V26", "pcd-dec"));

        Assert.Equal(["ORU^R01"], types);
    }

    /// <summary>
    /// ACM defines two transactions and offers the one with a known structure, not both and not neither.
    /// </summary>
    /// <remarks>
    /// The case that proves the narrowing is per message type rather than per profile: [PCD-04]'s
    /// <c>ORU^R40</c> is in the structure map, [PCD-05]'s <c>ORA^R41</c> is not.
    /// </remarks>
    [Fact]
    public async Task AcmOffersTheTransactionItCanSynthesizeAndNotTheOneItCannot()
        => Assert.Equal(["ORU^R40"], await OfferedForAsync(TargetOf("V26", "pcd-acm")));

    /// <summary>
    /// Each remaining PCD transaction with a known structure offers it: IPEC's pump event, PIV's order and not its
    /// response, and IDCO's result — which shares DEC's type and is offered in IDCO's own shape.
    /// </summary>
    [Theory]
    [InlineData("pcd-ipec", "ORU^R42")]
    [InlineData("pcd-piv", "RGV^O15")]
    [InlineData("pcd-idco", "ORU^R01")]
    public async Task EachPcdTransactionWithAKnownStructureIsOffered(string profileId, string msgType)
        => Assert.Equal([msgType], await OfferedForAsync(TargetOf("V26", profileId)));

    /// <summary>
    /// A profile over a version it is not defined over offers nothing, and says why in the same answer.
    /// </summary>
    /// <remarks>
    /// The reason this endpoint stopped returning a bare array. DEC is a v2.6 transaction, so over v2.5 it admits
    /// no type at all — and an empty list on its own reads as "this profile has nothing to synthesize", which is
    /// a different and blameless thing. The warning is the only way the caller learns otherwise, because with no
    /// type on offer there is no generate request to make and so no other response to carry it.
    /// <para>
    /// Both halves are asserted together: the empty list alone is what the endpoint already did, and the warning
    /// alone would not show that the two agree about the same target.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task AProfileOverTheWrongVersionOffersNothingAndSaysWhy()
    {
        Offered answer = await AnswerForAsync(TargetOf("V251", "pcd-dec"));

        Assert.Empty(answer.Types);
        TargetWarning warning = Assert.Single(answer.TargetWarnings);
        Assert.Equal("ProfileNotDefinedOverVersion", warning.Kind);
        Assert.Equal("pcd-dec", warning.Subject);
        Assert.Equal("V26", warning.RequiredVersion);

        // The same profile over its own version offers its transaction and warns about nothing, so the pairing
        // above is what produced both halves rather than DEC producing them anywhere.
        Offered coherent = await AnswerForAsync(TargetOf("V26", "pcd-dec"));
        Assert.Equal(["ORU^R01"], coherent.Types);
        Assert.Empty(coherent.TargetWarnings);
    }

    /// <summary>
    /// The guarantee cannot rest on the UI having filtered correctly, so the generator refuses too.
    /// </summary>
    [Fact]
    public async Task GeneratingATypeTheTargetDoesNotAdmitIsRejected()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/generate",
            new { spec = new { msgType = "ADT^A01", standard = TargetOf("V26", "pcd-dec"), count = 1 } },
            Json);

        // 400 rather than 500: an incompatible pairing is a bad request, exactly as an unknown type already is.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GeneratingTheTypeTheTargetAdmitsSucceeds()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/generate",
            new { spec = new { msgType = "ORU^R01", standard = TargetOf("V26", "pcd-dec"), count = 2 } },
            Json);

        response.EnsureSuccessStatusCode();
    }

    #endregion
}
