using SynapticLens.Core.Refusals;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// The generator will not synthesize the requested set, and <see cref="Exception.Message"/> says why in a
/// sentence written for the person who asked.
/// </summary>
/// <remarks>
/// <para>
/// This is a refusal of caller <em>content</em>, not a violated argument contract: a spec naming an unknown
/// message type, a segment id the conformance target defines, or a combination no published structure admits is
/// a well-formed request for something that cannot be generated. A caller cannot avoid it by reading the
/// signature, which is what separates it from <see cref="ArgumentNullException"/> and friends — those stay,
/// and mean a bug.
/// </para>
/// <para>
/// It is an <see cref="InvalidRequestRefusal"/>, so a host answers it the way it answers any request that asks
/// for the impossible, without knowing this type. It has a name of its own because the generator raises many of
/// them and a caller in this library may want to catch exactly these.
/// </para>
/// <para>
/// Its kinds come from <see cref="GenerationRefusalKinds"/> and carry no parameters yet, so a renderer shows the
/// sentence above. Both halves of that are deliberate, and the reason is on that class.
/// </para>
/// </remarks>
public sealed class GenerationRefusedException : InvalidRequestRefusal
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a refusal named by <paramref name="kind"/>, carrying <paramref name="message"/>, which is shown
    /// to the user as written.
    /// </summary>
    /// <param name="kind">One of <see cref="GenerationRefusalKinds"/>.</param>
    /// <param name="message">The sentence written for whoever asked.</param>
    /// <param name="parameters">What varies about this refusal; none carry any yet.</param>
    public GenerationRefusedException(
        string kind, string message, IReadOnlyDictionary<string, string>? parameters = null)
        : base(kind, message, parameters)
    {
    }

    #endregion
}
