using System.Globalization;
using System.IO.Abstractions;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Receiver;
using SynapticLens.TestSupport;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// Every row of the CodeQL model pack names a method that exists, in a shape CodeQL acts on.
/// </summary>
/// <remarks>
/// The model pack is what connects the weekly C# analysis to network input: its source rows mark where a
/// received message first exists as a value CodeQL can follow, and its summary rows carry taint through
/// <c>IPath</c>, which CodeQL does not model. Two mistakes leave a row matching nothing, and CodeQL
/// reports neither — an unmatched or unsupported row is not an error to it, and an analysis with no sources
/// reports zero results, which reads exactly like an analysis that found nothing wrong:
/// <list type="bullet">
/// <item>The method it names is renamed or removed. A row is a C# identifier written as text.</item>
/// <item>A source's output is a shape the interpreter ignores. Sources take <c>ReturnValue</c>,
/// <c>Argument[n]</c> or <c>Parameter[n]</c> and nothing longer: a property of the result
/// (<c>ReturnValue.Property[…]</c>) or a callback's parameter (<c>Argument[1].Parameter[0]</c>) reads as valid
/// syntax and marks nothing.</item>
/// </list>
/// A row is told apart by its width: a source has nine columns, a summary ten. A sink or barrier row would be
/// read as a source and fail on its shape, which is the point at which this check learns about them.
/// </remarks>
public partial class CodeQLModelsNameRealMembersTests
{
    #region Non-Public Data Members

    private const string ModelDirectory = ".github/codeql/csharp-models";

    // The assemblies a row may name a type in: the transport, the codecs and the Receiver, which between them
    // are every place a received message is first held as a value.
    // System.IO.Abstractions is there for the IPath summaries.
    private static readonly Assembly[] Modelled =
    [
        typeof(ITransportChannel).Assembly, typeof(IHl7Codec).Assembly, typeof(ReceiverEndpoint).Assembly,
        typeof(IFileSystem).Assembly,
    ];

    private const BindingFlags AnyMethod =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    #endregion

    #region Non-Public Properties/Methods

    [GeneratedRegex(@"^\s*-\s*(?<row>\[.*\])\s*$")]
    private static partial Regex Row();

    // The whole of what a source output may be, as the shared interpreter in codeql/dataflow reads it.
    [GeneratedRegex(@"^(ReturnValue|(?<position>Argument|Parameter)\[(?<index>\d+)\])$")]
    private static partial Regex SourceOutput();

    // A summary's input: an argument, or the elements of one, which is how a `params` array is reached.
    [GeneratedRegex(@"^Argument\[(?<index>\d+)\](\.Element)?$")]
    private static partial Regex SummaryInput();

    /// <summary>
    /// Each model row as its column values, from every model file in the pack.
    /// </summary>
    private static List<JsonElement[]> Rows()
    {
        string directory = Path.Combine(RepositoryRoot.Find(), ModelDirectory.Replace('/', Path.DirectorySeparatorChar));
        List<JsonElement[]> rows = [];
        foreach (string path in Directory.EnumerateFiles(directory, "*.model.yml"))
        {
            foreach (string line in File.ReadLines(path))
            {
                Match row = Row().Match(line);
                if (row.Success)
                {
                    using JsonDocument parsed = JsonDocument.Parse(row.Groups["row"].Value);
                    rows.Add([.. parsed.RootElement.EnumerateArray().Select(column => column.Clone())]);
                }
            }
        }

        return rows;
    }

    private static Type? Find(string fullName)
        => Modelled.Select(assembly => assembly.GetType(fullName)).FirstOrDefault(type => type is not null);

    /// <summary>
    /// What is wrong with one row, or nothing.
    /// </summary>
    private static IEnumerable<string> ProblemsWith(JsonElement[] row)
    {
        string typeName = $"{row[0].GetString()}.{row[1].GetString()}";
        string member = row[3].GetString()!;
        Match? position;
        switch (row.Length)
        {
            case 9:
                position = SourceOutput().Match(row[6].GetString()!);
                if (!position.Success)
                {
                    yield return $"{typeName}.{member}: CodeQL ignores a source output of {row[6].GetString()}";
                }

                break;
            case 10:
                position = SummaryInput().Match(row[6].GetString()!);
                if (!position.Success || row[7].GetString() != "ReturnValue")
                {
                    yield return $"{typeName}.{member}: {row[6].GetString()} -> {row[7].GetString()} is not a shape this pack uses";
                }

                break;
            default:
                yield return $"{typeName}.{member} has {row.Length} columns, neither a source's 9 nor a summary's 10";
                yield break;
        }

        Type? type = Find(typeName);
        if (type is null)
        {
            yield return $"{typeName} does not exist";
            yield break;
        }

        MethodInfo[] methods = [.. type.GetMethods(AnyMethod).Where(m => m.Name == member)];
        if (methods.Length == 0)
        {
            yield return $"{typeName} has no method {member}";
        }
        else if (position.Groups["index"].Success && !methods.Any(m => m.GetParameters().Length > Index(position)))
        {
            yield return $"{typeName}.{member} has no {row[6].GetString()}";
        }
    }

    private static int Index(Match shape)
        => int.Parse(shape.Groups["index"].Value, CultureInfo.InvariantCulture);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryModelRowNamesAMethodInAShapeCodeQLActsOn()
    {
        List<JsonElement[]> rows = Rows();

        // Guards the degenerate pass: a pattern that reads no row finds nothing wrong with any.
        Assert.NotEmpty(rows);
        Assert.Empty(rows.SelectMany(ProblemsWith));
    }

    #endregion
}
