using System.IO.Abstractions;
using System.Reflection;
using System.Text.RegularExpressions;
using SynapticLens.TestSupport;

namespace SynapticLens.Api.Tests;

/// <summary>
/// Every type the custom CodeQL query names by its fully qualified name exists, and the query still names
/// <see cref="LocalUserPath"/>.
/// </summary>
/// <remarks>
/// The query's barriers are this repository's trust decisions — a value passed to <see cref="LocalUserPath"/> is
/// the local user's own choice of path, and a name reduced by <c>IPath.GetFileName</c> is a leaf — and each names
/// its type as text. A rename leaves the barrier matching nothing, and CodeQL says nothing about that: the
/// alerts it was holding back simply return, and look like new findings. The sibling of
/// <c>CodeQLModelsNameRealMembersTests</c>, which holds the model pack's rows to the same standard; it lives here
/// rather than beside that test because <see cref="LocalUserPath"/> is in the Api, which the architecture suite
/// does not reference.
/// </remarks>
public partial class CodeQLBarriersNameRealTypesTests
{
    #region Non-Public Data Members

    private const string QueryFile = ".github/codeql/csharp-queries/IoAbstractionsPathInjection.ql";

    // The assemblies a barrier may name a type in: the Api, and System.IO.Abstractions for IPath.
    private static readonly Assembly[] Named = [typeof(LocalUserPath).Assembly, typeof(IFileSystem).Assembly];

    #endregion

    #region Non-Public Properties/Methods

    // A pair of string literals; the sink list's array form names types bound elsewhere and is not read.
    [GeneratedRegex(@"hasFullyQualifiedName\(\s*""(?<namespace>[^""]+)""\s*,\s*""(?<type>[^""]+)""\s*\)")]
    private static partial Regex NamedType();

    private static string[] TypesTheQueryNames()
    {
        string path = Path.Combine(RepositoryRoot.Find(), QueryFile.Replace('/', Path.DirectorySeparatorChar));
        return
        [
            .. NamedType().Matches(File.ReadAllText(path))
                .Select(m => $"{m.Groups["namespace"].Value}.{m.Groups["type"].Value}"),
        ];
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryTypeTheQueryNamesExists()
    {
        string[] named = TypesTheQueryNames();

        // Guards the degenerate pass: a pattern that reads no name finds nothing missing.
        Assert.NotEmpty(named);
        string[] missing = [.. named.Where(name => Named.All(assembly => assembly.GetType(name) is null))];
        Assert.Empty(missing);
    }

    [Fact]
    public void TheQueryNamesLocalUserPath()
        => Assert.Contains("SynapticLens.Api.LocalUserPath", TypesTheQueryNames());

    #endregion
}
