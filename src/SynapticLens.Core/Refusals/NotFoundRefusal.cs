namespace SynapticLens.Core.Refusals;

/// <summary>
/// The request names something that does not exist — a stream, a template, a workspace.
/// </summary>
public sealed class NotFoundRefusal : RefusalException
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a refusal named by <paramref name="kind"/>, carrying <paramref name="message"/>, which should
    /// name what was looked for.
    /// </summary>
    /// <param name="kind">The stable token naming this refusal.</param>
    /// <param name="message">The sentence written for whoever asked.</param>
    /// <param name="parameters">What varies about this refusal — usually the id that was not found.</param>
    public NotFoundRefusal(string kind, string message, IReadOnlyDictionary<string, string>? parameters = null)
        : base(kind, message, parameters)
    {
    }

    #endregion
}
