using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator.Tests;

/// <summary>
/// What the Generator offers for a conformance target must be exactly what generates clean under it.
/// </summary>
/// <remarks>
/// The guarantee in <c>spec-conformance.md</c> §8.2 — generated output validates clean under the standard it was
/// generated for — held only while the caller paired a coherent type with the target by hand. The Generator
/// workspace made the pairing a dropdown and rendered the verdict beside it, at which point the tool contradicted
/// its own spec on screen: under DEC one of eleven offered types was clean, and under ACM none were.
/// <para>
/// Both directions are pinned here, because either alone admits a useless filter. "Everything offered is clean"
/// passes for a filter that offers nothing; "something is excluded" passes for one that excludes at random. The
/// pair says the offering is *exactly* right.
/// </para>
/// </remarks>
public class GeneratableTypesForTargetTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Every conformance target the Generator's picker can express.
    /// </summary>
    /// <remarks>
    /// Enumerated from the catalogues rather than listed, so a profile or module added there is covered here the
    /// day it ships. The subset enumeration mirrors the picker exactly: each profile is an independent checkbox,
    /// and the WCM checkbox enables the module on every applied profile that hosts it — so the targets a user can
    /// actually produce are what gets tested, not a tidier set of them.
    /// </remarks>
    private static IEnumerable<(string Label, Hl7Standard Target)> PickerTargets()
    {
        string[] profileIds = [.. IheProfileCatalogue.Known.Select(p => p.Id)];
        IheContentModuleInfo wcm = IheContentModuleCatalogue.Known.Single();

        foreach (Hl7Version version in Enum.GetValues<Hl7Version>())
        {
            for (int mask = 0; mask < 1 << profileIds.Length; mask++)
            {
                string[] applied = [.. profileIds.Where((_, i) => (mask & (1 << i)) != 0)];
                yield return (Describe(version, applied, withWcm: false),
                    new Hl7Standard(version, [.. applied.Select(id => new AppliedProfile(id))]));

                if (!applied.Any(wcm.AppliesWithin.Contains))
                {
                    continue;
                }

                yield return (Describe(version, applied, withWcm: true), new Hl7Standard(version,
                    [.. applied.Select(id => new AppliedProfile(
                        id, null, wcm.AppliesWithin.Contains(id) ? [wcm.Id] : null))]));
            }
        }
    }

    private static string Describe(Hl7Version version, string[] applied, bool withWcm)
        => $"{version}[{(applied.Length == 0 ? "base" : string.Join('+', applied))}{(withWcm ? "/wcm" : "")}]";

    /// <summary>
    /// Generates one message of <paramref name="msgType"/> for <paramref name="target"/> and returns the rule ids
    /// the validator reports against it, or a synthetic marker when generation itself refused.
    /// </summary>
    private string[] FindingsFor(Hl7Standard target, string msgType)
    {
        try
        {
            ParsedMessage msg = _generator.Generate(
                new GenerationSpec { MsgType = msgType, Standard = target }).Messages[0];
            return [.. new Hl7Validator(target).Validate(msg).Select(v => v.RuleName)];
        }
        catch (GenerationRefusedException)
        {
            // A refusal is the strongest form of "this would not have been clean", so it counts as a finding
            // rather than as an absence of one.
            return ["Refused"];
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The headline: nothing on offer produces a finding under the target it was offered for.
    /// </summary>
    [Fact]
    public void EveryOfferedTypeGeneratesCleanUnderTheTargetItWasOfferedFor()
    {
        List<string> offenders = [];
        foreach ((string label, Hl7Standard target) in PickerTargets())
        {
            foreach (string msgType in Hl7MessageStructures.GeneratableTypesFor(target))
            {
                string[] findings = FindingsFor(target, msgType);
                if (findings.Length > 0)
                {
                    offenders.Add($"{label} {msgType} -> {string.Join(", ", findings.Distinct())}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    /// <summary>
    /// The complement, for the axis the validator itself polices: a type a profile's pinned MSH-9 rules out is
    /// excluded, and excluding it was warranted because it genuinely would not have been clean.
    /// </summary>
    /// <remarks>
    /// Restricted to targets whose applied profiles pin the message type, because that is the axis this rule
    /// covers. Version coherence is a separate matter with a separate test below — the validator does not enforce
    /// it, so an exclusion made on that axis cannot be justified by asking the validator.
    /// </remarks>
    [Fact]
    public void ATypeAProfileRulesOutIsExcludedAndWouldNotHaveBeenClean()
    {
        List<string> wronglyExcluded = [];
        int narrowedTargets = 0;

        foreach ((string label, Hl7Standard target) in PickerTargets())
        {
            if (target.Version is not Hl7Version.V26)
            {
                continue; // version coherence is the other test's subject
            }

            IReadOnlyCollection<string> offered = Hl7MessageStructures.GeneratableTypesFor(target);
            string[] excluded = [.. Hl7MessageStructures.GeneratableTypes.Except(offered, StringComparer.Ordinal)];
            if (excluded.Length == 0)
            {
                continue;
            }

            narrowedTargets++;
            foreach (string msgType in excluded.Where(t => FindingsFor(target, t).Length == 0))
            {
                wronglyExcluded.Add($"{label} {msgType} was excluded but generates clean");
            }
        }

        Assert.Empty(wronglyExcluded);
        // Guards against the degenerate pass: a filter that narrows nothing has nothing wrongly excluded.
        Assert.True(narrowedTargets > 0, "No target narrowed the offered types, so the filter does nothing.");
    }

    /// <summary>
    /// A PCD transaction profile offers nothing over a version it is not defined over.
    /// </summary>
    /// <remarks>
    /// This exclusion cannot be justified by asking the validator, which has no profile/version coherence rule —
    /// a DEC-shaped ORU generated for v2.5 validates perfectly clean. That is precisely why the offering has to
    /// carry it: the incoherence is real, sourced, and invisible to every other check.
    /// <para>
    /// All three are v2.6, each stated by DEV TF-2 Rev 10.0 in its own section rather than inferred from a
    /// sibling: DEC at §3.1.4.1.1, ACM at §3.4.4.1.1 and §3.5.4.1.3, IPEC from its publisher's reference message.
    /// ACM's was `null` until that was read, which left it offerable over *any* version.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(IheProfileCatalogue.PcdDec)]
    [InlineData(IheProfileCatalogue.PcdAcm)]
    [InlineData(IheProfileCatalogue.PcdIpec)]
    public void AProfileOffersNothingOverAVersionItsTransactionsAreNotDefinedOver(string profileId)
    {
        Hl7Standard overV25 = new(Hl7Version.V251, [new AppliedProfile(profileId)]);

        Assert.Empty(Hl7MessageStructures.GeneratableTypesFor(overV25));
    }

    /// <summary>
    /// The narrowing is per message type, not per profile: a profile offers those of its transactions that have
    /// a known structure, and withholds the rest.
    /// </summary>
    /// <remarks>
    /// ACM is the case that distinguishes the two. It defines [PCD-04] <c>ORU^R40</c> and [PCD-05]
    /// <c>ORA^R41</c>; only the first is in the structure map, so only the first is on offer. A per-profile rule
    /// would answer all-or-nothing and be wrong either way here.
    /// </remarks>
    [Fact]
    public void AProfileOffersOnlyThoseOfItsTransactionsWithAKnownStructure()
    {
        Hl7Standard acm = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdAcm)]);

        Assert.Equal(["ORU^R40"], Hl7MessageStructures.GeneratableTypesFor(acm));
    }

    /// <summary>
    /// DEC defines exactly one transaction, so exactly one type is on offer.
    /// </summary>
    [Fact]
    public void DecOffersItsOneTransactionAndNothingElse()
    {
        Hl7Standard dec = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.PcdDec)]);

        // The literal, not Hl7MessageTypes.OruR01 — an expectation that reads the same constant it checks pins
        // nothing (see docs/guidelines/code-review.md).
        Assert.Equal(["ORU^R01"], Hl7MessageStructures.GeneratableTypesFor(dec));
    }

    /// <summary>
    /// Each PAM transaction offers the generatable types among its own triggers, and a target applying PAM beside
    /// PIX offers only what both admit.
    /// </summary>
    /// <remarks>
    /// The combined target is the one the headline test exercises hardest, because its messages are judged against
    /// both profiles at once; pinning what it offers is what stops that test passing by offering nothing.
    /// </remarks>
    [Theory]
    [InlineData(new[] { "iti-pam-identity" }, new[] { "ADT^A24", "ADT^A28", "ADT^A31", "ADT^A37", "ADT^A40", "ADT^A47" })]
    [InlineData(
        new[] { "iti-pam-encounter" },
        new[] { "ADT^A01", "ADT^A02", "ADT^A03", "ADT^A04", "ADT^A08", "ADT^A11", "ADT^A13", "ADT^A40" })]
    [InlineData(new[] { "iti-pix", "iti-pam-identity" }, new[] { "ADT^A31", "ADT^A40" })]
    public void APamTargetOffersTheGeneratableTypesAmongItsTriggers(string[] profileIds, string[] expected)
    {
        Hl7Standard target = new(Hl7Version.V251, [.. profileIds.Select(id => new AppliedProfile(id))]);

        Assert.Equal(expected, Hl7MessageStructures.GeneratableTypesFor(target).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A target naming no profile that pins a message type constrains nothing.
    /// </summary>
    [Fact]
    public void ATargetWithNoTransactionConstraintOffersEveryGeneratableType()
    {
        Hl7Standard iti = new(Hl7Version.V26, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]);

        Assert.Equal(
            [.. Hl7MessageStructures.GeneratableTypes.Order(StringComparer.Ordinal)],
            [.. Hl7MessageStructures.GeneratableTypesFor(iti).Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Under the default target the Generator offers only what DEC defines.
    /// </summary>
    /// <remarks>
    /// The default is DEC, whose one transaction is an observation report, so a new Generator starts on that type
    /// alone. Pinned because it is visible: every other type appears only once the target is changed, and a
    /// default that silently offered nothing — or everything — would read as a fault in the picker.
    /// </remarks>
    [Fact]
    public void TheDefaultTargetOffersOnlyTheObservationReportDecDefines()
        => Assert.Equal(["ORU^R01"], Hl7MessageStructures.GeneratableTypesFor(Hl7Standard.Default));

    #endregion
}
