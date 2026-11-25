using System.Net.Http.Headers;
using System.Threading.Channels;

namespace SynapticLens.Core.Net;

/// <summary>
/// Client-side HTTP channel: Send posts the body; Receive returns the buffered response body (the ACK) across as
/// many calls as it takes and then reports 0.
/// </summary>
/// <remarks>
/// A file of its own rather than a private type nested in <see cref="HttpTransport"/>, matching
/// <see cref="StreamChannel"/> — TCP's channel has always lived this way, and a channel implementation is a
/// findable thing in its own right rather than an implementation detail of the endpoint that hands it out.
/// <para>
/// The response is bounded with <c>LoadIntoBufferAsync</c> rather than the client's
/// <c>MaxResponseContentBufferSize</c>, because the latter's exception also covers oversized headers and would
/// misname them.
/// </para>
/// </remarks>
internal sealed class HttpClientChannel : ITransportChannel
{
    #region Non-Public Data Members

    private readonly HttpClient _http;
    private readonly string _url;
    private readonly int _maxBytes;
    private readonly Action _onDispose;
    private readonly Channel<byte[]> _responses = Channel.CreateUnbounded<byte[]>();
    private ReadOnlyMemory<byte>? _current;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public HttpClientChannel(HttpClient http, string url, int maxBytes, Action onDispose)
    {
        _http = http;
        _url = url;
        _maxBytes = maxBytes;
        _onDispose = onDispose;
        RemoteDescription = url;
    }

    public string RemoteDescription { get; }
    public bool IsConnected
        => true;

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        using ByteArrayContent content = new(data.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue(HttpTransport.ContentType);
        using HttpRequestMessage request = new(HttpMethod.Post, _url);
        request.Content = content;
        using HttpResponseMessage response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        try
        {
            await response.Content.LoadIntoBufferAsync(_maxBytes, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw TransportFailures.MessageTooLarge(_maxBytes, ex);
        }

        byte[] body = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        await _responses.Writer.WriteAsync(body, ct).ConfigureAwait(false);
    }

    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        _current ??= await _responses.Reader.ReadAsync(ct).ConfigureAwait(false);
        ReadOnlyMemory<byte> remainder = _current.Value;
        if (remainder.IsEmpty)
        {
            _current = null; // the end of this response body; the next call waits for the next response
            return 0;
        }

        int n = Math.Min(remainder.Length, buffer.Length);
        remainder[..n].CopyTo(buffer);
        _current = remainder[n..];
        return n;
    }

    public ValueTask DisposeAsync()
    {
        _http.Dispose();
        _onDispose();
        return ValueTask.CompletedTask;
    }

    #endregion
}
