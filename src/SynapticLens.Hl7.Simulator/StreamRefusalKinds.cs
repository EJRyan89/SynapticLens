namespace SynapticLens.Hl7.Simulator;

/// <summary>
/// The names this domain gives its refusals, for a renderer to compose a sentence from.
/// </summary>
/// <remarks>
/// Constants rather than an enum because <c>RefusalException.Kind</c> is a string — see the reason there. The
/// host that answers these holds its own vocabulary of every kind the API can return, and a test asserts the two
/// sets are equal in both directions, so a kind added here without a wire name fails the build.
/// </remarks>
public static class StreamRefusalKinds
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// No stream is registered under the requested id.
    /// </summary>
    public const string UnknownStream = "UnknownStream";

    /// <summary>
    /// No template is registered under the requested id.
    /// </summary>
    public const string UnknownTemplate = "UnknownTemplate";

    /// <summary>
    /// The stream has no schedule, so there is nothing for a start to send.
    /// </summary>
    public const string ScheduleRequired = "ScheduleRequired";

    /// <summary>
    /// The stream's schedule carries timing warnings that block a start until they are resolved.
    /// </summary>
    public const string BlockingTimingWarnings = "BlockingTimingWarnings";

    /// <summary>
    /// The stream has no transport configured, so there is nowhere for a start to send.
    /// </summary>
    public const string TransportRequired = "TransportRequired";

    /// <summary>
    /// The stream is running, paused or listening, and what was asked for needs it stopped. Parameters:
    /// <c>status</c>.
    /// </summary>
    public const string StreamNotStopped = "StreamNotStopped";

    /// <summary>
    /// The stream has no run to pause or resume. Parameters: <c>status</c>.
    /// </summary>
    public const string StreamNotRunning = "StreamNotRunning";

    #endregion
}
