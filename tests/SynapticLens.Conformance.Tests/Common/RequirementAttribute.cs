namespace SynapticLens.Conformance.Tests.Common;

/// <summary>
/// Declares which catalogued requirement(s) a conformance test enforces. This is the machine-readable link
/// between <see cref="ConformanceRequirements"/> and the test that proves it, and it is what the generated
/// traceability matrix is built from.
/// </summary>
/// <remarks>
/// Both directions are gated by <c>TraceabilityTests</c>: an id here that isn't in the catalogue fails, and a
/// catalogued requirement with no test referencing it fails. Neither a typo nor an unenforced claim can survive.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirementAttribute : Attribute
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Declares the requirement this test enforces.
    /// </summary>
    /// <param name="id">A requirement id from <see cref="ConformanceRequirements"/>.</param>
    public RequirementAttribute(string id)
        => Id = id;

    /// <summary>
    /// The catalogued requirement id this test enforces.
    /// </summary>
    public string Id { get; }

    #endregion
}
