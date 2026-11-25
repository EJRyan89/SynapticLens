using System.Text.Json;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// Every profile and content module the backend serves has a name the frontend can render.
/// </summary>
/// <remarks>
/// The target picker's list is the served catalogue, and each entry is named from the renderer's own
/// <c>validation</c> catalogue keyed by id — that split is what keeps the names translatable while the ids stay
/// canonical. It leaves one seam, and nothing else watches it: a profile added to
/// <see cref="IheProfileCatalogue"/> without prose renders as the raw key <c>profiles.pcd-new.short</c>, in the
/// control, in every language, with every gate green.
/// <para>
/// <c>npm run i18n:check</c> cannot catch it. It verifies that the keys a <c>t()</c> call names exist, and the
/// call here is dynamic — so the check is satisfied by the annotation beside it, which is written by the same
/// person who would have forgotten the catalogue entry. This asserts the other direction: not that every key
/// used exists, but that every id served is covered.
/// </para>
/// <para>
/// It sits on the backend side because that is where the ids are added. A renderer test would have to enumerate
/// them to check them, which is the mirrored list this change removed.
/// </para>
/// </remarks>
public class ProfileCatalogueHasFrontendProseTests
{
    #region Non-Public Data Members

    private const string Catalog = "app/src/i18n/locales/en/validation.json";

    #endregion

    #region Non-Public Properties/Methods

    private static JsonElement Section(string name)
    {
        string path = Path.Combine(RepositoryRoot.Find(), Catalog.Replace('/', Path.DirectorySeparatorChar));
        using JsonDocument catalog = JsonDocument.Parse(File.ReadAllText(path));
        return catalog.RootElement.GetProperty(name).Clone();
    }

    /// <summary>
    /// The ids under a catalog section that are missing either half of their prose.
    /// </summary>
    /// <remarks>
    /// Both halves are required rather than just the acronym: the short form is the chip's label and the name is
    /// what the detail line expands it into, so an entry with one of them renders an acronym nothing explains.
    /// </remarks>
    private static string[] Unnamed(string section, IEnumerable<string> ids)
    {
        JsonElement prose = Section(section);

        return
        [
            .. ids
                .Where(id => !prose.TryGetProperty(id, out JsonElement entry)
                    || !entry.TryGetProperty("short", out _)
                    || !entry.TryGetProperty("name", out _))
                .Order(StringComparer.Ordinal),
        ];
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryServedProfileHasAShortFormAndAName()
        => Assert.Empty(Unnamed("profiles", IheProfileCatalogue.Known.Select(p => p.Id)));

    [Fact]
    public void EveryServedContentModuleHasAShortFormAndAName()
        => Assert.Empty(Unnamed("modules", IheContentModuleCatalogue.Known.Select(m => m.Id)));

    /// <summary>
    /// The check reads a catalog that is really there, so a moved file fails loudly rather than passing empty.
    /// </summary>
    /// <remarks>
    /// Without this the two assertions above are vacuous the moment the path is wrong: a missing section throws,
    /// but a renamed catalog holding neither section would too — and the failure would read as a JSON problem
    /// rather than as "this gate is no longer looking at anything".
    /// </remarks>
    [Fact]
    public void TheFrontendCatalogIsWhereThisExpectsIt()
    {
        string path = Path.Combine(RepositoryRoot.Find(), Catalog.Replace('/', Path.DirectorySeparatorChar));

        Assert.True(File.Exists(path), $"{Catalog} is not there — this gate reads it to check profile prose.");
    }

    #endregion
}
