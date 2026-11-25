namespace SynapticLens.Hl7.Receiver;

/// <summary>
/// The names this domain gives its refusals, for a renderer to compose a sentence from.
/// </summary>
/// <remarks>
/// The Receiver's half of <c>StreamRefusalKinds</c>, and held to the same rules: constants rather than an enum
/// because <c>RefusalException.Kind</c> is a string, and the host's vocabulary test asserts the API publishes
/// exactly the kinds the domains name, so a kind added here without a wire name fails the build.
/// </remarks>
public static class ReceiverRefusalKinds
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// No receiver is registered under the requested id. Parameters: <c>id</c>.
    /// </summary>
    public const string UnknownReceiver = "UnknownReceiver";

    /// <summary>
    /// The receiver is listening or connected, and what was asked for needs it stopped. Parameters:
    /// <c>status</c>.
    /// </summary>
    public const string ReceiverNotStopped = "ReceiverNotStopped";

    #endregion
}
