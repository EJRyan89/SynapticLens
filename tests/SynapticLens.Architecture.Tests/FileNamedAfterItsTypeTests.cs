using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// A production file that declares types declares one matching its own name.
/// </summary>
/// <remarks>
/// This is StyleCop's SA1649 rather than SA1402: it does not demand one type per file, only that the file be
/// named after the type it is <em>about</em>. Satellites that exist to serve that type — the enum it returns,
/// the notification it raises — may sit beside it, which is why <c>ScheduleExecutor.cs</c> keeps
/// <c>ExecutorState</c> and <c>SentNotification</c>. What the rule forbids is a type no filename mentions, since
/// that is the one nobody can find.
/// <para>
/// There is no built-in Roslyn analyzer for either rule — StyleCop is a separate package this repo does not
/// take — so it is gated here instead.
/// </para>
/// </remarks>
public class FileNamedAfterItsTypeTests
{
    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EachProductionFileDeclaresATypeMatchingItsName()
    {
        string[] offenders =
        [
            .. SourceTree.ProductionFiles()
                .Select(f => (Name: Path.GetFileNameWithoutExtension(f), Types: DeclaredTypes.In(f)))
                .Where(f => f.Types.Count > 0 && !f.Types.Contains(f.Name, StringComparer.Ordinal))
                .Select(f => $"{f.Name}.cs declares only {string.Join(", ", f.Types)}")
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
