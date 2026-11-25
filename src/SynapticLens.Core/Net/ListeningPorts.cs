namespace SynapticLens.Core.Net;

/// <summary>
/// Waiting for a Server-role endpoint to bind, the one way both directions do it.
/// </summary>
/// <remarks>
/// A stream and a receiver each wait on <see cref="ITransportEndpoint.ListeningPort"/> with a bind timeout, and a
/// bind that outlasts it is the same failure on both sides. Shared rather than written twice, because the two
/// halves of the Simulator ⇄ Receiver pair would otherwise name that failure separately — or, as the framework's
/// own <see cref="TimeoutException"/> does, not name it at all and report it in English whatever the reader's
/// language.
/// </remarks>
public static class ListeningPorts
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The port <paramref name="listeningPort"/> completes with, or a
    /// <see cref="TransportFailureKinds.BindTimedOut"/> failure if it takes longer than
    /// <paramref name="timeout"/>.
    /// </summary>
    /// <param name="listeningPort">An endpoint's <see cref="ITransportEndpoint.ListeningPort"/>.</param>
    /// <param name="timeout">How long the bind is allowed.</param>
    /// <param name="ct">Cancels the wait; a cancellation is still an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The port the endpoint bound.</returns>
    /// <exception cref="TransportFailureException">The bind outlasted <paramref name="timeout"/>.</exception>
    public static async Task<int> WaitForBindAsync(
        this Task<int> listeningPort, TimeSpan timeout, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(listeningPort);

        try
        {
            return await listeningPort.WaitAsync(timeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw TransportFailures.BindTimedOut(timeout, ex);
        }
    }

    #endregion
}
