using Microsoft.AspNetCore.Http;

namespace SynapticLens.Core.Net;

/// <summary>
/// Server-side HTTP channel: Receive reads the request body across as many calls as it takes and then reports 0;
/// Send writes the response body and closes.
/// </summary>
/// <remarks>
/// Short-lived by design — one instance per POST — and a file of its own for the same reason as
/// <see cref="HttpClientChannel"/>. Wraps Kestrel's <see cref="HttpContext"/>; it was
/// <c>HttpListenerContext</c> until the Server role moved to Kestrel for TLS it could otherwise not serve.
/// <para>
/// The bound is Kestrel's own <c>MaxRequestBodySize</c>, which <see cref="HttpTransport"/> sets, so no byte is
/// counted here. Kestrel raises its refusal on the first read when the declared length is over the limit and
/// mid-read for a chunked body; either surfaces as <c>MessageTooLarge</c>.
/// </para>
/// </remarks>
internal sealed class HttpServerChannel : ITransportChannel
{
    #region Non-Public Data Members

    private readonly HttpContext _context;
    private readonly int _maxBytes;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public HttpServerChannel(HttpContext context, int maxBytes)
    {
        _context = context;
        _maxBytes = maxBytes;
        RemoteDescription = context.Connection.RemoteIpAddress is null
            ? "http-client"
            : $"{context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}";
    }

    public string RemoteDescription { get; }
    public bool IsConnected
        => true;

    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        try
        {
            return await _context.Request.Body.ReadAsync(buffer, ct).ConfigureAwait(false);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            throw TransportFailures.MessageTooLarge(_maxBytes, ex);
        }
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        _context.Response.ContentType = HttpTransport.ContentType;
        _context.Response.StatusCode = 200;
        await _context.Response.Body.WriteAsync(data, ct).ConfigureAwait(false);
    }

    /// <remarks>
    /// Nothing to close: Kestrel completes the response when the request delegate returns, where
    /// <c>HttpListener</c> required the response be closed explicitly.
    /// </remarks>
    public ValueTask DisposeAsync()
        => ValueTask.CompletedTask;

    #endregion
}
