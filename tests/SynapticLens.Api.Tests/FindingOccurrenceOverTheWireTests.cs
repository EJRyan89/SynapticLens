using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// A finding's segment occurrence survives the trip to a caller: the validator sets it, the contract carries it,
/// and the JSON a client actually receives distinguishes one observation from the next.
/// </summary>
/// <remarks>
/// The unit suite proves the validator numbers the segments and the renderer suite proves the panel formats what
/// it is handed. Neither says the number arrives — a field the serializer dropped, or one the contract omitted,
/// would leave both green and the UI showing exactly the identical rows this change exists to fix. This is the
/// only place the round trip is asserted, which is why it is worth its own file rather than a line in an
/// existing one.
/// </remarks>
public class FindingOccurrenceOverTheWireTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Three observations sharing one defect: each declares the device nomenclature and names a code it does not
    // define. Identical in rule, segment and field — so the occurrence is the only thing that can tell them
    // apart, which is precisely the property being carried over the wire.
    private const string ThreeAlikeObservations =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01^ORU_R01|MSG1|P|2.6|||AL|NE\r"
        + "PID|1||X\rOBR|1\r"
        + "OBX|1|NM|999999901^MDC_NOT_A_TERM^MDC|1.0.0.1|1|266016^MDC_DIM_MMHG^MDC\r"
        + "OBX|2|NM|999999902^MDC_NOT_A_TERM^MDC|1.0.0.2|2|266016^MDC_DIM_MMHG^MDC\r"
        + "OBX|3|NM|999999903^MDC_NOT_A_TERM^MDC|1.0.0.3|3|266016^MDC_DIM_MMHG^MDC";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task TheOccurrenceReachesTheCallerAndSeparatesOtherwiseIdenticalFindings()
    {
        using WebApplicationFactory<Program> factory = new();
        using HttpClient client = factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates",
            new
            {
                content = ThreeAlikeObservations,
                name = "three-alike.hl7",
                standard = new { version = "V26", profiles = new[] { new { profileId = "pcd-dec" } } },
            },
            Json);

        response.EnsureSuccessStatusCode();
        TemplateCreatedResponse created = (await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json))!;

        int?[] occurrences =
        [
            .. created.ValidationResults
                .Where(v => v.RuleName == "MDC-UnknownCode" && v.Segment == "OBX")
                .Select(v => v.SegmentOccurrence),
        ];

        Assert.Equal<int?>([1, 2, 3], occurrences);
    }

    #endregion
}
