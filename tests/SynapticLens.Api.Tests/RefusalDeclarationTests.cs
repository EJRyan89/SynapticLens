using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace SynapticLens.Api.Tests;

/// <summary>
/// The generated contract declares the refusal body on every operation that can answer with one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The document is generated here, from the running app, rather than read from the checked-in file.</b> The
/// file is held to the code by its own drift gate, so reading it would make this test only as current as the last
/// build; asking the app's own document provider tests the code as it stands.
/// </para>
/// <para>
/// The rules are read off the document — the method, the path's parameters, the query's required values — and
/// not off the convention that declares them, so this is a second opinion rather than the convention describing
/// itself. A route mapped outside the <c>/api</c> group, or a new read that refuses through its query, fails
/// here with its method and path.
/// </para>
/// <para>
/// The statuses and the schema are written out as literals, independent of the constants under test.
/// </para>
/// </remarks>
public sealed class RefusalDeclarationTests
{
    #region Non-Public Data Members

    private const string RefusalSchema = "#/components/schemas/RefusalProblem";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// One operation of the document: its method, its path, and the operation object itself.
    /// </summary>
    private sealed record Operation(string Method, string Path, JsonElement Body);

    /// <summary>
    /// How a failure names <paramref name="operation"/>: its method and its path.
    /// </summary>
    private static string Named(Operation operation)
        => $"{operation.Method.ToUpperInvariant()} {operation.Path}";

    /// <summary>
    /// Every operation of the document the app generates now.
    /// </summary>
    private static async Task<IReadOnlyList<Operation>> OperationsAsync()
    {
        using WebApplicationFactory<Program> factory = new();
        IOpenApiDocumentProvider provider = factory.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        OpenApiDocument document = await provider.GetOpenApiDocumentAsync();
        string json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1);

        using JsonDocument parsed = JsonDocument.Parse(json);
        List<Operation> operations = [];
        foreach (JsonProperty path in parsed.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (JsonProperty method in path.Value.EnumerateObject())
            {
                operations.Add(new Operation(method.Name, path.Name, method.Value.Clone()));
            }
        }

        return operations;
    }

    /// <summary>
    /// Whether <paramref name="operation"/> declares the refusal body as its answer for <paramref name="status"/>.
    /// </summary>
    private static bool DeclaresRefusal(Operation operation, string status)
        => operation.Body.GetProperty("responses").TryGetProperty(status, out JsonElement response)
            && response.TryGetProperty("content", out JsonElement content)
            && content.TryGetProperty("application/problem+json", out JsonElement media)
            && media.GetProperty("schema").TryGetProperty("$ref", out JsonElement reference)
            && reference.GetString() == RefusalSchema;

    /// <summary>
    /// The parameters <paramref name="operation"/> takes from <paramref name="location"/>.
    /// </summary>
    private static IEnumerable<JsonElement> ParametersIn(Operation operation, string location)
        => operation.Body.TryGetProperty("parameters", out JsonElement parameters)
            ? parameters.EnumerateArray().Where(p => p.GetProperty("in").GetString() == location)
            : [];

    /// <summary>
    /// The operations that miss any of <paramref name="statuses"/>, each named with the status it misses.
    /// </summary>
    private static string[] Missing(IEnumerable<Operation> operations, params string[] statuses)
        => [.. operations.SelectMany(o => statuses.Where(s => !DeclaresRefusal(o, s)).Select(s => $"{Named(o)} {s}"))];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Any method but GET changes something, and every one of them can be refused as a bad request, a missing
    /// resource or the wrong state.
    /// </summary>
    [Fact]
    public async Task EveryOperationThatChangesSomethingDeclaresAllThreeRefusals()
    {
        Operation[] changing = [.. (await OperationsAsync()).Where(o => o.Method != "get")];

        // Not vacuous: the API has lifecycle operations on both sides, and every one of them must be in the walk.
        Assert.True(changing.Length > 20, $"Only {changing.Length} changing operations were found.");
        Assert.Empty(Missing(changing, "400", "404", "409"));
    }

    /// <summary>
    /// An operation that names a resource in its path can be asked for one that is gone.
    /// </summary>
    [Fact]
    public async Task EveryOperationNamingAResourceInItsPathDeclaresNotFound()
    {
        Operation[] addressed = [.. (await OperationsAsync()).Where(o => ParametersIn(o, "path").Any())];

        Assert.Contains(addressed, o => o.Method == "get");
        Assert.Empty(Missing(addressed, "404"));
    }

    /// <summary>
    /// A read whose query value is required is refused by the framework when that value does not parse, and the
    /// body that refusal carries is the same problem body, with no kind.
    /// </summary>
    [Fact]
    public async Task EveryReadWithARequiredQueryValueDeclaresBadRequest()
    {
        Operation[] queried = [.. (await OperationsAsync()).Where(o => o.Method == "get"
            && ParametersIn(o, "query").Any(p => p.TryGetProperty("required", out JsonElement r) && r.GetBoolean()))];

        Assert.NotEmpty(queried);
        Assert.Empty(Missing(queried, "400"));
    }

    /// <summary>
    /// Refusals other suites drive over the wire, pinned by name in the contract: a stream's start answers 404 for
    /// an unknown stream and 409 for one with no schedule, and creating a stream answers 404 for an unknown
    /// template — so a rule above that grew an exception would still have to get past these.
    /// </summary>
    [Theory]
    [InlineData("post", "/api/streams/{id}/start", "404")]
    [InlineData("post", "/api/streams/{id}/start", "409")]
    [InlineData("post", "/api/streams", "404")]
    [InlineData("post", "/api/receivers/{id}/reconfigure", "409")]
    [InlineData("delete", "/api/workspaces/{id}", "404")]
    [InlineData("post", "/api/library/save", "400")]
    [InlineData("get", "/api/library", "404")]
    public async Task ARefusalTheseOperationsAnswerWithIsDeclared(string method, string path, string status)
    {
        Operation operation = Assert.Single(await OperationsAsync(), o => o.Method == method && o.Path == path);
        Assert.True(DeclaresRefusal(operation, status), $"{Named(operation)} does not declare {status}.");
    }

    #endregion
}
