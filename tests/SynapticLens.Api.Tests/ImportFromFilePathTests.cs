using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// <c>POST /api/templates</c> importing by <c>filePath</c> rather than by pasted content.
/// </summary>
/// <remarks>
/// This is the path behind the source library's <b>Load</b> button, and it had no test at all — the import tests
/// that existed all posted <c>content</c>. It is covered here because the file-system seam made it reachable
/// without writing to disk, which is the reason it went uncovered in the first place.
/// </remarks>
public class ImportFromFilePathTests
{
    #region Non-Public Data Members

    // The enums this endpoint returns are serialized as strings, so a response carrying a finding cannot be read
    // back without the converter. Absent until Component-Required gave this fixture its first finding: the
    // assertion below had only ever deserialized an *empty* validationResults, which needs no converter at all.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // Deliberately left naming no message structure in MSH-9, which is a finding. This is an import test, not a
    // conformance one, and a response that actually carries a finding is what keeps the converter above covered.
    private const string Adt =
        "MSH|^~\\&|App|Fac|Recv|RecvFac|20240101120000||ADT^A01|MSG1|P|2.5\rEVN|A01|20240101120000\rPID|1||PATID\rPV1|1|I";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A host whose file system is the one supplied, so no test reaches the real disk.
    /// </summary>
    private static WebApplicationFactory<Program> HostWith(IFileSystem fileSystem)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureTestServices(services => services.RemoveAll<IFileSystem>().AddSingleton(fileSystem)));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AFileThatExistsIsImportedWithItsContentAndLeafName()
    {
        MockFileSystem fs = new();
        string path = fs.Path.Combine(fs.Path.GetTempPath(), "admit.hl7");
        fs.AddFile(path, new MockFileData(Adt));

        using WebApplicationFactory<Program> host = HostWith(fs);
        using HttpClient client = host.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/templates", new { filePath = path });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        TemplateCreatedResponse? created = await response.Content.ReadFromJsonAsync<TemplateCreatedResponse>(Json);
        Assert.NotNull(created);
        Assert.Equal("admit.hl7", created.Name); // the leaf, not the whole path
        Assert.Equal(1, created.MessageCount);
    }

    [Fact]
    public async Task APathThatDoesNotExistIsRejected()
    {
        // The guard matters: without it the endpoint would import an empty source and report success, which is
        // indistinguishable from a file that happens to be empty.
        MockFileSystem fs = new();

        using WebApplicationFactory<Program> host = HostWith(fs);
        using HttpClient client = host.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/templates",
            new { filePath = fs.Path.Combine(fs.Path.GetTempPath(), "absent.hl7") });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    #endregion
}
