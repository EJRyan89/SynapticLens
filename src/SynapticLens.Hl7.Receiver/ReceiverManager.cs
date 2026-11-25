using System.Collections.Concurrent;
using System.IO.Abstractions;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.Hl7.Receiver.Sinks;

namespace SynapticLens.Hl7.Receiver;

/// <summary>
/// Registry of receivers, partitioned by workspace. Multiple receivers run in parallel, each fully
/// independent (own transport, codec, sinks, capture buffer).
/// </summary>
public sealed class ReceiverManager : IAsyncDisposable
{
    #region Non-Public Data Members

    private readonly ConcurrentDictionary<string, ReceiverEndpoint> _receivers = new();
    private readonly Func<TransportOptions, ITransportEndpoint>? _transportFactory;
    private readonly Func<TransportOptions, IHl7Codec>? _codecFactory;
    private readonly IFileSystem? _fileSystem;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The receiver registered as <paramref name="receiverId"/>.
    /// </summary>
    /// <remarks>
    /// The Receiver's twin of <c>StreamManager.Instance</c>: an action that must find its receiver refuses by
    /// name, and the ones that tolerate an unknown id — stop and remove — stay quiet, in both directions.
    /// </remarks>
    /// <exception cref="NotFoundRefusal">No receiver is registered under <paramref name="receiverId"/>.</exception>
    private ReceiverEndpoint Endpoint(string receiverId)
        => _receivers.TryGetValue(receiverId, out ReceiverEndpoint? found)
            ? found
            : throw new NotFoundRefusal(
                ReceiverRefusalKinds.UnknownReceiver,
                $"Unknown receiver '{receiverId}'.",
                new Dictionary<string, string> { ["id"] = receiverId });

    #endregion

    #region Public Interface

    /// <param name="transportFactory">Injectable for tests; defaults to the real transport factory.</param>
    /// <param name="codecFactory">Injectable for tests; defaults to picking a codec from the transport.</param>
    /// <param name="fileSystem">
    /// Where receivers write their capture files. Injectable so rotation can be exercised without a disk;
    /// defaults to the real one.
    /// </param>
    public ReceiverManager(
        Func<TransportOptions, ITransportEndpoint>? transportFactory = null,
        Func<TransportOptions, IHl7Codec>? codecFactory = null,
        IFileSystem? fileSystem = null)
    {
        _transportFactory = transportFactory;
        _codecFactory = codecFactory;
        _fileSystem = fileSystem;
    }

    public event Action<ReceiverEndpoint, ReceivedNotification>? MessageReceived;
    public event Action<ReceiverEndpoint>? StatusChanged;

    public async Task<ReceiverDescriptor> StartAsync(Guid workspaceId, ReceiverOptions options)
    {
        ReceiverEndpoint endpoint = new(
            Guid.NewGuid().ToString("N"), workspaceId, options, _transportFactory, _codecFactory, _fileSystem);
        endpoint.MessageReceived += n => MessageReceived?.Invoke(endpoint, n);
        endpoint.StatusChanged += () => StatusChanged?.Invoke(endpoint);
        _receivers[endpoint.ReceiverId] = endpoint;

        await endpoint.StartAsync().ConfigureAwait(false);
        return endpoint.Descriptor;
    }

    public ReceiverEndpoint? Get(string receiverId)
        => _receivers.GetValueOrDefault(receiverId);

    public IReadOnlyList<ReceiverEndpoint> ListByWorkspace(Guid workspaceId)
        => [.. _receivers.Values.Where(r => r.WorkspaceId == workspaceId)];

    /// <summary>
    /// Starts a single receiver that is idle, stopped or failed. A receiver that is already live is a no-op.
    /// </summary>
    /// <exception cref="NotFoundRefusal">The receiver is not registered.</exception>
    public Task StartAsync(string receiverId)
        => Endpoint(receiverId).StartAsync();

    /// <summary>
    /// Stops a single receiver, leaving it in the list (Stopped) so it can be started again.
    /// </summary>
    public async Task StopAsync(string receiverId)
    {
        if (_receivers.TryGetValue(receiverId, out ReceiverEndpoint? r))
        {
            await r.StopAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Replaces a receiver's connection in place, keeping its id and capture.
    /// </summary>
    /// <exception cref="NotFoundRefusal">The receiver is not registered.</exception>
    /// <exception cref="InvalidStateRefusal">The receiver is listening or connected.</exception>
    public void Reconfigure(string receiverId, TransportOptions transport)
        => Endpoint(receiverId).Reconfigure(transport);

    /// <summary>
    /// Starts every receiver in a workspace that is not already live, including any in error.
    /// </summary>
    /// <remarks>
    /// Nothing is checked first, unlike the Simulator's: a receiver always has its connection, so none could
    /// start with nothing to do. A bind that fails leaves that receiver in error and the rest still start, which
    /// the Simulator's Start All mirrors for a failed dial or bind.
    /// </remarks>
    public async Task StartAllAsync(Guid workspaceId)
    {
        foreach (ReceiverEndpoint r in ListByWorkspace(workspaceId))
        {
            await r.StartAsync().ConfigureAwait(false);
        }
    }

    public async Task StopAllAsync(Guid workspaceId)
    {
        foreach (ReceiverEndpoint r in ListByWorkspace(workspaceId))
        {
            await r.StopAsync().ConfigureAwait(false);
        }
    }

    public async Task RemoveAsync(string receiverId)
    {
        if (_receivers.TryRemove(receiverId, out ReceiverEndpoint? r))
        {
            await r.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async Task DisposeWorkspaceAsync(Guid workspaceId)
    {
        foreach (ReceiverEndpoint r in ListByWorkspace(workspaceId))
        {
            await RemoveAsync(r.ReceiverId).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The captured messages (re-indexed) ready to promote into the shared source library, and how many earlier
    /// ones the capture had already let go.
    /// </summary>
    public CaptureSnapshot Promote(string receiverId)
        => _receivers.TryGetValue(receiverId, out ReceiverEndpoint? r) ? r.Capture.Snapshot() : new([], 0);

    public async ValueTask DisposeAsync()
    {
        foreach (ReceiverEndpoint r in _receivers.Values)
        {
            await r.DisposeAsync().ConfigureAwait(false);
        }
    }

    #endregion
}
