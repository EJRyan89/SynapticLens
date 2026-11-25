using SynapticLens.Core.Net;

namespace SynapticLens.Conformance.Tests.Common;

/// <summary>
/// In-memory <see cref="ITransportChannel"/> that hands back queued inbound chunks and records what was sent.
/// The codec is the subject here; the channel is just the wire, so standing one up in memory keeps the test on
/// the framing behaviour rather than on sockets.
/// </summary>
/// <remarks>
/// Hand-written rather than an NSubstitute substitute: arranging the <c>ValueTask&lt;int&gt;</c>
/// <c>ReceiveAsync</c> through the fluent API trips the gated CA2012/VSTHRD110 analyzers, and suppressions
/// are banned.
/// <para>
/// <b>Deliberately duplicated.</b> A near-identical <c>ScriptedChannel</c> lives in
/// <c>SynapticLens.TestSupport</c> and the unit suites share it — this suite does not, because
/// <see cref="SuiteRulesTests.TheSuiteDoesNotBorrowFixturesFromTheUnitSuites"/> exists to stop a change made for
/// an unrelated test from silently moving the compliance evidence, and a shared support project is that same
/// risk under another name. Do not "tidy this up" by taking a reference; the rule would pass only because it
/// matches the literal string <c>.Tests</c>.
/// </para>
/// </remarks>
internal sealed class WireChannel : ITransportChannel
{
    #region Non-Public Data Members

    private readonly Queue<byte[]> _inbound;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public WireChannel(params byte[][] inbound)
        => _inbound = new Queue<byte[]>(inbound);

    public List<byte[]> Sent { get; } = [];

    public bool IsConnected
        => true;
    public string RemoteDescription
        => "in-memory";

    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        Sent.Add(data.ToArray());
        return ValueTask.CompletedTask;
    }

    public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_inbound.Count == 0)
        {
            return ValueTask.FromResult(0); // EOF
        }

        byte[] chunk = _inbound.Dequeue();
        chunk.CopyTo(buffer);
        return ValueTask.FromResult(chunk.Length);
    }

    public ValueTask DisposeAsync()
        => ValueTask.CompletedTask;

    #endregion
}
