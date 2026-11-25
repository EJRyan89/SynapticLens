using System.Reflection;
using System.Text.RegularExpressions;
using SynapticLens.Conformance.Tests.Common;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// The conformance suite's own rules, enforced against itself. This suite is the evidence behind a compliance
/// claim, so it is held to stricter standards than the unit suites — and those standards are guarded here rather
/// than written down and hoped for. Every rule below failed loudly at least once while this suite was built.
/// </summary>
public partial class SuiteRulesTests
{
    #region Non-Public Data Members

    /// <summary>
    /// Mocking packages. The subject of a conformance test is the real implementation, never a double.
    /// </summary>
    private static readonly string[] MockingFrameworks = ["NSubstitute", "Moq", "FakeItEasy", "NMock", "Rhino.Mocks"];

    /// <summary>
    /// Meta-tests: they police the suite rather than enforce a requirement, so they carry no [Requirement].
    /// </summary>
    private static readonly string[] MetaTestClasses = [nameof(TraceabilityTests), nameof(SuiteRulesTests)];

    /// <summary>
    /// Authority-name prefixes whose documents are published openly, and which must therefore carry the URL a
    /// stakeholder can open. Prefixes rather than exact names so a new revision or supplement is covered the day
    /// it is added.
    /// </summary>
    private static readonly string[] PubliclyPublishedAuthorities = ["IHE ", "NIST "];

    // Source-generated rather than constructed: the pattern is fixed, so it is built at compile time.
    [GeneratedRegex("^[A-Z]+-[A-Za-z0-9]+$")]
    private static partial Regex IdConvention();

    #endregion

    #region Non-Public Properties/Methods

    private static IEnumerable<MethodInfo> AllTestMethods()
        => typeof(SuiteRulesTests).Assembly
            .GetTypes()
            .Where(t => !MetaTestClasses.Contains(t.Name, StringComparer.Ordinal))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttributes<FactAttribute>().Any() || m.GetCustomAttributes<TheoryAttribute>().Any());

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryConformanceTestDeclaresTheRequirementItEnforces()
    {
        string[] undeclared =
        [
            .. AllTestMethods()
                .Where(m => !m.GetCustomAttributes<RequirementAttribute>().Any())
                .Select(m => $"{m.DeclaringType!.Name}.{m.Name}"),
        ];

        Assert.True(
            undeclared.Length == 0,
            "A test in the conformance suite that enforces no catalogued requirement is untraceable evidence — "
                + "it cannot appear in the matrix, so nobody can tell what it proves. Add [Requirement(...)], or "
                + $"move it to a unit suite if it isn't a conformance guarantee: {string.Join(", ", undeclared)}");
    }

    [Fact]
    public void TheSuiteDoesNotReferenceAMockingFramework()
    {
        // Read the project file, not the assembly's referenced-assembly list: an unused PackageReference never
        // reaches metadata, so a reflection check passes on a package that is present but not yet used — it
        // would only fail once someone had already written the mock.
        string project = File.ReadAllText(RepoLayout.ConformanceProjectFile());
        string[] mocks = [.. MockingFrameworks.Where(m => project.Contains(m, StringComparison.OrdinalIgnoreCase))];

        Assert.True(
            mocks.Length == 0,
            "Conformance tests must exercise the real implementation — a mocked subject proves only that the mock "
                + "was configured as expected, which is not evidence of conformance. Remove the package so the "
                + $"temptation isn't there: {string.Join(", ", mocks)}");
    }

    [Fact]
    public void TheSuiteDoesNotBorrowFixturesFromTheUnitSuites()
    {
        // Project file again, for the same reason as the mocking check — an unused ProjectReference is invisible
        // to reflection, so this would pass right up until someone used the borrowed fixture.
        string[] borrowed =
        [
            .. File.ReadAllLines(RepoLayout.ConformanceProjectFile())
                .Where(l => l.Contains("ProjectReference", StringComparison.Ordinal))
                .Where(l => l.Contains(".Tests", StringComparison.Ordinal))
                .Select(l => l.Trim()),
        ];

        Assert.True(
            borrowed.Length == 0,
            "The conformance suite must stand alone: if its fixtures come from a unit suite, a change made for "
                + $"some unrelated unit test can silently move the evidence: {string.Join(", ", borrowed)}");
    }

    [Fact]
    public void EveryRequirementReadsAsAPlainEnglishGuarantee()
    {
        // The matrix is read by people who don't read C#. A statement naming a method or written as a fragment
        // is useless to them, so the shape is checked rather than trusted.
        List<string> bad = [];
        foreach (ConformanceRequirement requirement in ConformanceRequirements.All)
        {
            if (string.IsNullOrWhiteSpace(requirement.Statement))
            {
                bad.Add($"{requirement.Id}: empty");
                continue;
            }

            if (!requirement.Statement.EndsWith('.'))
            {
                bad.Add($"{requirement.Id}: not a sentence (no full stop)");
            }

            if (requirement.Statement.Length < 40)
            {
                bad.Add($"{requirement.Id}: too terse to be a guarantee ({requirement.Statement.Length} chars)");
            }

            if (!char.IsUpper(requirement.Statement[0]))
            {
                bad.Add($"{requirement.Id}: does not start with a capital");
            }

            if (requirement.Statement.Contains("()", StringComparison.Ordinal) || requirement.Statement.Contains('_'))
            {
                bad.Add($"{requirement.Id}: names code rather than describing the guarantee");
            }
        }

        Assert.True(bad.Count == 0, $"Requirement statements must read as guarantees: {string.Join("; ", bad)}");
    }

    [Fact]
    public void EveryRequirementCitesAKnownAuthority()
    {
        // A conformance claim has to point somewhere outside this repo, or say plainly that it doesn't. This
        // rule can't check that a citation is *accurate* — no test can compare a paraphrase to a PDF — but it
        // can stop an empty, malformed, or invented reference, and it forces the author to make the
        // conformance-vs-design call consciously rather than by omission.
        List<string> bad = [];
        foreach (ConformanceRequirement requirement in ConformanceRequirements.All)
        {
            RequirementSource s = requirement.Source;

            if (!RequirementSource.KnownAuthorities.Contains(s.Authority))
            {
                bad.Add($"{requirement.Id}: unknown authority '{s.Authority}' (a wrong version or invented appendix?)");
            }

            if (string.IsNullOrWhiteSpace(s.Citation))
            {
                bad.Add($"{requirement.Id}: no citation within {s.Authority}");
            }

            // Every IHE and NIST document we cite is published without registration, so each must carry the URL
            // a stakeholder can actually open. Matched on authority *prefixes* rather than the one literal this
            // began as, because a rule naming a single authority silently exempts every one added after it —
            // which is what happened: the DEV framework, the WCM supplement and the NIST tool all arrived after
            // it was written against "IHE ITI TF-2x" alone. The HL7 base standards are deliberately absent:
            // their licence forbids redistribution, so those URLs are null except for the public Chapter 2
            // mirror (see RequirementSource.Hl7V25).
            if (PubliclyPublishedAuthorities.Any(p => s.Authority.StartsWith(p, StringComparison.Ordinal))
                && string.IsNullOrWhiteSpace(s.Url))
            {
                bad.Add($"{requirement.Id}: {s.Authority} citation without its public URL");
            }
        }

        Assert.True(
            bad.Count == 0,
            "Every requirement must trace to a known authority or declare itself an internal design decision: "
                + string.Join("; ", bad));
    }

    [Fact]
    public void EveryRequirementIsWellFormed()
    {
        List<string> bad = [];
        foreach (ConformanceRequirement requirement in ConformanceRequirements.All)
        {
            if (!IdConvention().IsMatch(requirement.Id))
            {
                bad.Add($"'{requirement.Id}': id should read AREA-WhatItGuarantees");
            }

            if (!requirement.Section.StartsWith('§'))
            {
                bad.Add($"'{requirement.Id}': section '{requirement.Section}' should cite a spec clause (e.g. §4.1)");
            }
        }

        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    #endregion
}
