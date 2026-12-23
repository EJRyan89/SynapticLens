namespace SynapticLens.Core.Net;

/// <summary>
/// The names the transports give the failures whose sentence this application writes, for a renderer to compose
/// its own sentence from.
/// </summary>
/// <remarks>
/// Constants rather than an enum for the reason <c>RefusalException.Kind</c> gives: the API owns the wire
/// vocabulary, and a test holds that vocabulary and every constants class equal in both directions. A failure
/// whose text comes from the operating system has no entry here, because it is already in the reader's
/// language.
/// </remarks>
public static class TransportFailureKinds
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// A Client-role endpoint dialled and every attempt failed. Parameters: <c>host</c>, <c>port</c>.
    /// </summary>
    public const string ConnectFailed = "ConnectFailed";

    /// <summary>
    /// A Client-role endpoint has no host to dial. Parameters: <c>protocol</c>.
    /// </summary>
    public const string HostRequired = "HostRequired";

    /// <summary>
    /// A Server-role endpoint was given a host that names no local address it can bind. Parameters:
    /// <c>host</c>.
    /// </summary>
    public const string HostNotBindable = "HostNotBindable";

    /// <summary>
    /// An encrypted Server-role endpoint has no certificate to present — none configured, or one that is no
    /// longer installed.
    /// </summary>
    public const string ServerCertificateUnavailable = "ServerCertificateUnavailable";

    /// <summary>
    /// A Server-role endpoint did not bind within the time allowed. Parameters: <c>seconds</c>.
    /// </summary>
    public const string BindTimedOut = "BindTimedOut";

    /// <summary>
    /// An HTTP body larger than <see cref="TransportLimits.MaxMessageBytes"/> was refused. Parameters:
    /// <c>maxBytes</c>.
    /// </summary>
    public const string MessageTooLarge = "MessageTooLarge";

    /// <summary>
    /// An endpoint was configured as encrypted over a protocol this application cannot encrypt. Parameters:
    /// <c>protocol</c>.
    /// </summary>
    public const string EncryptionUnsupported = "EncryptionUnsupported";

    /// <summary>
    /// The peer at the other end of a connection closed it while this side still needed it: a Client-role
    /// receiver's only connection, or a sender's while it waited for an acknowledgement. Parameters:
    /// <c>remote</c>.
    /// </summary>
    public const string PeerClosed = "PeerClosed";

    #endregion
}
