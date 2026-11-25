using SynapticLens.Core.Failures;
using SynapticLens.Core.Models;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Simulator.Models;

/// <summary>
/// Where a stream is in its lifecycle. <c>Listening</c> is Server-role only: bound and waiting for a peer,
/// which is the state a Server-role start returns in — without it the start has nowhere to stop and blocks
/// until something connects. Mirrors <c>ReceiverStatus.Listening</c>.
/// </summary>
public enum StreamStatus { Idle, Scheduled, Listening, Running, Paused, Stopped, Complete, Error }

/// <summary>
/// Public view of a stream instance (workspace-scoped).
/// </summary>
/// <param name="StreamId">Identifies the stream.</param>
/// <param name="WorkspaceId">The workspace the stream belongs to.</param>
/// <param name="Name">The user-given name, which is how a stream is identified in the UI.</param>
/// <param name="TemplateId">The source set being replayed.</param>
/// <param name="MessageCount">How many messages the set holds.</param>
/// <param name="Status">Where the stream is in its lifecycle.</param>
/// <param name="LoopNumber">Which pass through the set is running, for a looping stream.</param>
/// <param name="Substitutions">Field substitutions applied when the instance was created.</param>
/// <param name="Transport">The connection as configured.</param>
/// <param name="BoundPort">
/// The port a Server-role stream is listening on while it waits for a peer, or null when it is not listening.
/// The only way to learn what the operating system assigned when <see cref="TransportOptions.Port"/> was
/// configured as 0 — and without it the peer cannot know where to dial.
/// </param>
/// <param name="Failure">
/// Why the stream last failed, such as a dial that could not connect, or null when it has not failed since it was
/// last started or stopped. Named where this application wrote the sentence, so a renderer can say it in the
/// reader's language. The same fact a receiver's descriptor carries, held the same way, so a listing refreshed
/// after a failure is reported can still say why.
/// </param>
public sealed record StreamDescriptor(
    string StreamId,
    Guid WorkspaceId,
    string Name,
    string TemplateId,
    int MessageCount,
    StreamStatus Status,
    int LoopNumber,
    IReadOnlyList<FieldSubstitution> Substitutions,
    TransportOptions? Transport,
    int? BoundPort,
    FailureReason? Failure);
