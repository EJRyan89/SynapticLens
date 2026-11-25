using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace SynapticLens.Api;

/// <summary>
/// The secret a caller must present to reach this API, minted once per process.
/// </summary>
/// <remarks>
/// <b>Binding to loopback is not a control on a desktop machine.</b> It keeps the network out, but any web page
/// the user has open can reach <c>127.0.0.1</c> on any port, and the port is a small enough space to scan. What
/// a page cannot do is read this process's standard output, which is where the value is announced and how the
/// Electron main process learns it — so the token is the thing that distinguishes the app from everything else
/// running on the machine.
/// <para>
/// Minted per launch rather than stored. There is nothing to leak between runs, nothing to rotate, and no file
/// whose permissions could be wrong; a restart invalidates every value that ever existed.
/// </para>
/// </remarks>
public sealed class ApiToken
{
    #region Non-Public Data Members

    /// <summary>
    /// The encoded value as bytes, held so a comparison never re-encodes on the hot path.
    /// </summary>
    private readonly byte[] _expected;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Mints a new token from the cryptographic random source.
    /// </summary>
    /// <remarks>
    /// 32 bytes, Base64Url-encoded. **Url rather than plain Base64 because the value travels in a query string**:
    /// SignalR's WebSocket transport cannot set a header, so <c>access_token</c> carries it, and a <c>+</c> or
    /// <c>/</c> there would be re-interpreted rather than delivered.
    /// </remarks>
    public ApiToken()
    {
        Value = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        _expected = Encoding.UTF8.GetBytes(Value);
    }

    /// <summary>
    /// The token to present, and the value announced on standard output at startup.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Whether <paramref name="presented"/> is this token.
    /// </summary>
    /// <remarks>
    /// <see cref="CryptographicOperations.FixedTimeEquals"/> rather than <c>==</c>, which returns as soon as two
    /// bytes differ and so tells a caller how much of a guess was right. That is the difference between a secret
    /// and one recoverable a character at a time. It also answers false for a length mismatch without comparing,
    /// which is safe here: the length is fixed and public.
    /// </remarks>
    /// <param name="presented">The value a request carried, or null when it carried none.</param>
    /// <returns>True only for the minted value.</returns>
    public bool Matches(string? presented)
        => !string.IsNullOrEmpty(presented)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), _expected);

    #endregion
}
