namespace SynapticLens.TestSupport;

/// <summary>
/// A generated input broke a property; the message names the input and the seed that reproduces it.
/// </summary>
public sealed class FuzzCounterexampleException : Exception
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public FuzzCounterexampleException()
    {
    }

    public FuzzCounterexampleException(string message)
        : base(message)
    {
    }

    public FuzzCounterexampleException(string message, Exception inner)
        : base(message, inner)
    {
    }

    #endregion
}
