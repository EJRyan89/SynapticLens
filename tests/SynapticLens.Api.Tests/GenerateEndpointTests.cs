using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;
using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Generator;

namespace SynapticLens.Api.Tests;

/// <summary>
/// Exercises POST /api/generate against the real endpoint pipeline in-memory.
/// </summary>
/// <remarks>
/// Each test stands up its own host. These share an <c>ImportRegistry</c> otherwise, and one of them lists every
/// registered template — so a sibling's generated source would be sitting in the list it inspects.
/// </remarks>
public class GenerateEndpointTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    #endregion

    #region Non-Public Properties/Methods

    private static Task<HttpResponseMessage> GenerateAsync(
        HttpClient client, GenerationSpec spec, string? name = null)
        => client.PostAsJsonAsync("/api/generate", new GenerateRequest(spec, name), Json);

    /// <summary>
    /// The refusal as the user reads it — the <c>detail</c> of the problem body the endpoint answers with.
    /// </summary>
    private static async Task<string> RefusalAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("detail").GetString()!;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task GeneratingAKnownTypeReturnsACleanSourceOfTheRequestedSize()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(
            client, new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.AdtA01, Count = 3 }, "adt-batch");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        GeneratedSetResponse? created = await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json);

        Assert.NotNull(created);
        Assert.Equal("adt-batch", created.Name);
        Assert.Equal(3, created.MessageCount);
        Assert.False(string.IsNullOrEmpty(created.TemplateId));
        Assert.DoesNotContain(created.ValidationResults, v => v.Severity == Severity.Error);
    }

    [Fact]
    public async Task AGeneratedSourceIsRegisteredAndReplayableJustLikeAnImport()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(
            client, new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.OruR01, Count = 2 });
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        // The Simulator only sees sources through the template list; appearing here is what makes a
        // generated set replayable with no special casing.
        TemplateSummary[] templates =
            (await client.GetFromJsonAsync<TemplateSummary[]>("/api/templates", Json))!;

        TemplateSummary generated = Assert.Single(templates, t => t.TemplateId == created.TemplateId);
        Assert.Equal(2, generated.MessageCount);
        Assert.Equal(0, generated.ErrorCount);
    }

    [Fact]
    public async Task GeneratingAnUnknownTypeIsRejectedAsABadRequestRatherThanFailingTheHost()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = "XYZ^Z99" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string body = await RefusalAsync(response);
        Assert.StartsWith(
            "'XYZ^Z99' has no known structure, so it cannot be generated.", body, StringComparison.Ordinal);
    }

    /// <summary>
    /// A refusal reaches the user as the sentence that was written for them, and nothing else.
    /// </summary>
    /// <remarks>
    /// The defect this pins is silent: <c>ArgumentException.Message</c> appends the parameter name, so a
    /// refusal caught and returned as <c>ex.Message</c> renders in the UI as prose followed by
    /// "(Parameter 'spec')" — a .NET artefact naming an argument no user passed. The expected sentence is
    /// written out here rather than read back from the generator, so changing it fails this test.
    /// </remarks>
    [Fact]
    public async Task ARefusalReachesTheUserAsWrittenProseWithNoParameterSuffix()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.AdtA01,
            LocalSegments = ["Z-1"],
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string body = await RefusalAsync(response);

        Assert.DoesNotContain("(Parameter", body, StringComparison.Ordinal);
        Assert.Equal(
            "'Z-1' is not a locally defined segment id: one is three characters, beginning with 'Z' and "
            + "followed by two upper-case letters or digits.",
            body);
    }

    /// <summary>
    /// A request carrying no spec at all is refused in the endpoint's own words.
    /// </summary>
    /// <remarks>
    /// <c>GenerateRequest.Spec</c> is a positional property with no <c>required</c> modifier, so a body that
    /// omits it deserializes to null and reaches the handler. Left to the generator, that is an
    /// <see cref="ArgumentNullException"/> — a genuine contract violation, whose framework message is the one
    /// thing a user can do nothing with.
    /// </remarks>
    [Fact]
    public async Task AGenerateRequestWithNoSpecIsRefusedInTheEndpointsOwnWords()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        using StringContent body = new("{\"name\":\"no-spec\"}", Encoding.UTF8, "application/json");
        HttpResponseMessage response = await client.PostAsync("/api/generate", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("A generation spec is required.", await RefusalAsync(response));
    }

    [Fact]
    public async Task AnUnnamedGeneratedSourceGetsATypeBasedLabel()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(
            client, new GenerationSpec { Standard = Targets.ItiCommonV26, MsgType = Hl7MessageTypes.MdmT02 }, "   ");
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        Assert.Contains("MDM^T02", created.Name, StringComparison.Ordinal);
    }

    /// <summary>
    /// A substitution the generator could not apply reaches the caller.
    /// </summary>
    /// <remarks>
    /// The seam this guards is the endpoint discarding <c>GenerationResult.Warnings</c>. A dropped substitution
    /// changes nothing and, without this, would say nothing — the response would be a perfectly ordinary success
    /// while the caller's edit had simply not happened.
    /// </remarks>
    [Fact]
    public async Task ASubstitutionThatCouldNotBeAppliedIsReportedInTheResponse()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.AdtA01,
            Fields = [new GeneratedField("ZZZ.1", FieldValueMode.Uniform, ["x"])],
        });
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(created.SubstitutionWarnings, w => w.Path == "ZZZ.1");
    }

    /// <summary>
    /// An applied substitution reports nothing and reaches the registered source.
    /// </summary>
    [Fact]
    public async Task AnAppliedSubstitutionLandsInTheRegisteredSource()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.OruR01,
            Fields = [new GeneratedField("OBX.5", FieldValueMode.Uniform, ["123"])],
        });
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        Assert.Empty(created.SubstitutionWarnings);

        // Read the message back out of the library rather than trusting the response: the substitution has to
        // survive registration, which is the path the Simulator and Validator both consume.
        MessageDetail detail = (await client.GetFromJsonAsync<MessageDetail>(
            $"/api/templates/{created.TemplateId}/messages/0", Json))!;

        Assert.Contains("|123", detail.Raw, StringComparison.Ordinal);
    }

    /// <summary>
    /// A local segment and the field valuing it reach the registered source, and the verdict names it.
    /// </summary>
    /// <remarks>
    /// Read back from the library, as above, because registration is the path the Simulator and Validator
    /// consume. Under DEC the returned findings are exactly the one coverage Warning a profile's structure owes a
    /// segment it does not name.
    /// </remarks>
    [Fact]
    public async Task ALocalSegmentLandsInTheRegisteredSourceAndItsVerdictSaysSo()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            MsgType = Hl7MessageTypes.OruR01,
            Standard = new Hl7Standard(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]),
            LocalSegments = ["ZXT"],
            Fields = [new GeneratedField("ZXT.1", FieldValueMode.Uniform, ["site-value"])],
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        Assert.Empty(created.SubstitutionWarnings);
        ValidationResult local = Assert.Single(created.ValidationResults);
        Assert.Equal("Profile-LocalSegment", local.RuleName);

        MessageDetail detail = (await client.GetFromJsonAsync<MessageDetail>(
            $"/api/templates/{created.TemplateId}/messages/0", Json))!;

        Assert.EndsWith("ZXT|site-value", detail.Raw.TrimEnd('\r', '\n'), StringComparison.Ordinal);
    }

    /// <summary>
    /// A local segment id the generator refuses is a bad request, not a host failure.
    /// </summary>
    [Fact]
    public async Task AnUnusableLocalSegmentIsRejectedAsABadRequest()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.AdtA01,
            LocalSegments = ["OBX"],
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string body = await RefusalAsync(response);
        Assert.DoesNotContain("(Parameter", body, StringComparison.Ordinal);
        Assert.Contains("'OBX'", body, StringComparison.Ordinal);
    }

    /// <summary>
    /// A cycled field makes a generated source carry more than one device.
    /// </summary>
    /// <remarks>
    /// The point of cycling, rather than the mechanism of it. <c>DeviceTracker</c> keys a device on
    /// MSH-3|MSH-4, so a uniform set is one device however many messages it holds — and the Validator's device
    /// rollup, the per-device timing view and a Receiver's grouping all then have a single bucket to work with.
    /// Asserting the rollup rather than the raw messages is what makes this a test of the feature's value.
    /// </remarks>
    [Fact]
    public async Task ACycledSendingApplicationProducesASetWithTwoDevices()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.OruR01,
            Count = 6,
            Fields = [new GeneratedField("MSH.3", FieldValueMode.Cycle, ["WARD-A", "WARD-B"])],
        });
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        Assert.Empty(created.SubstitutionWarnings);

        HttpResponseMessage analysis = await client.PostAsJsonAsync(
            "/api/analysis", new AnalyzeRequest(created.TemplateId, Hl7Standard.Default), Json);
        AnalysisResult result = (await analysis.Content.ReadFromJsonAsync<AnalysisResult>(Json))!;

        Assert.Equal(2, result.Devices.Count);
        Assert.Contains(result.Devices, d => d.DeviceKey.StartsWith("WARD-A", StringComparison.Ordinal));
        Assert.Contains(result.Devices, d => d.DeviceKey.StartsWith("WARD-B", StringComparison.Ordinal));
    }

    /// <summary>
    /// Generating for a target this build cannot honour in full says so, rather than quietly widening.
    /// </summary>
    /// <remarks>
    /// The Generator's stated guarantee is that it offers only what its target admits, and an unknown profile id
    /// silently breaks it in the widening direction: <c>GeneratableTypesFor</c> resolves applied ids through the
    /// catalogue and drops the ones it cannot find, so a misspelled <c>pcd-dec</c> narrows nothing and every
    /// synthesisable type is offered under a target the caller believes is DEC. The set is still generated —
    /// nothing about it is wrong — but the response now says which part of the target went unapplied.
    /// </remarks>
    [Fact]
    public async Task GeneratingForAnUnknownProfileSucceedsAndReportsTheUnhonouredTarget()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            MsgType = Hl7MessageTypes.AdtA01,
            Count = 2,
            Standard = new Hl7Standard(Hl7Version.V26, [new AppliedProfile("pcd-dec-typo")]),
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        Assert.Equal(2, created.MessageCount);

        TargetWarning warning = Assert.Single(created.TargetWarnings);
        Assert.Equal(TargetWarningKind.UnknownProfile, warning.Kind);
        Assert.Equal("pcd-dec-typo", warning.Subject);
    }

    /// <summary>
    /// A substitution that breaks conformance is returned with its findings rather than refused.
    /// </summary>
    /// <remarks>
    /// The product decision, pinned at the endpoint because that is where a caller would experience it. IHE
    /// raises MSH-3 to R+, so blanking it is a genuine violation — and the answer is a 200 carrying the verdict,
    /// which is what makes a deliberately-invalid set available for testing a receiver's rejection path.
    /// </remarks>
    [Fact]
    public async Task ASubstitutionThatBreaksConformanceIsGeneratedAndItsFindingsReturned()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await GenerateAsync(client, new GenerationSpec
        {
            Standard = Targets.ItiCommonV26,
            MsgType = Hl7MessageTypes.AdtA01,
            Fields = [new GeneratedField("MSH.3", FieldValueMode.Uniform, [string.Empty])],
        });
        GeneratedSetResponse created =
            (await response.Content.ReadFromJsonAsync<GeneratedSetResponse>(Json))!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, created.MessageCount);
        Assert.Contains(created.ValidationResults, v => v.Severity == Severity.Error);
    }

    #endregion
}
