namespace SynapticLens.Conformance.Tests.Common;

/// <summary>
/// One requirement SynapticLens claims to implement: a stable id, the area of our conformance spec it belongs
/// to, a plain-English statement of the guarantee, and the external authority it traces to.
/// </summary>
/// <remarks>
/// <paramref name="Statement"/> is written for a reader who does not read C#. It is what appears in the
/// generated traceability matrix, so it should state the observable guarantee — not name a method.
/// <paramref name="Source"/> is what makes a claim of *conformance* honest: it names the standard and section
/// the guarantee comes from, or declares the guarantee an internal design decision. Every claim carries one,
/// enforced by <c>SuiteRulesTests.EveryRequirementCitesAKnownAuthority</c>.
/// </remarks>
/// <param name="Id">Stable identifier, referenced by <see cref="RequirementAttribute"/> on the enforcing test.</param>
/// <param name="Section">Area of the SynapticLens conformance spec the matrix groups by (e.g. <c>§3</c>).</param>
/// <param name="Statement">Plain-English statement of the guarantee.</param>
/// <param name="Source">The external standard and section the guarantee traces to, or an internal-design marker.</param>
public sealed record ConformanceRequirement(string Id, string Section, string Statement, RequirementSource Source);
