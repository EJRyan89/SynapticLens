using SynapticLens.Core.Failures;
using SynapticLens.Core.Models;

namespace SynapticLens.Hl7.Receiver.Models;

/// <summary>
/// Public view of a receiver (workspace-scoped).
/// </summary>
/// <param name="ReceiverId">Identifies the receiver.</param>
/// <param name="WorkspaceId">The workspace the receiver belongs to.</param>
/// <param name="Protocol">The transport protocol in use.</param>
/// <param name="Role">Whether the receiver listens (Server) or dials out (Client).</param>
/// <param name="Port">
/// The port <em>in effect</em>: while listening, the one actually bound — which is the only way to learn what
/// the operating system assigned when <see cref="TransportOptions.Port"/> was configured as 0. Otherwise the
/// configured value. The configured value is always available in its own right on <see cref="Transport"/>.
/// </param>
/// <param name="Status">Where the receiver is in its lifecycle.</param>
/// <param name="ActiveConnections">Currently-open inbound connections.</param>
/// <param name="MessagesReceived">Messages received since the receiver started.</param>
/// <param name="Transport">The connection as configured.</param>
/// <param name="Failure">
/// Why the receiver last failed, such as a bind that could not succeed, or null when it has not. Named where this
/// application wrote the sentence, so a renderer can say it in the reader's language.
/// </param>
/// <param name="Capture">
/// Whether this receiver is capturing to disk, and whether that capture has stopped because its file set is
/// full. Published because a stopped capture is otherwise invisible — the receiver goes on receiving,
/// parsing and acknowledging perfectly, so nothing else about it would look wrong.
/// </param>
/// <param name="CaptureDropped">
/// How many received messages the in-memory capture has let go to stay within its capacity. Published beside the
/// file capture state for the same reason: a receiver that has dropped its oldest messages still looks entirely
/// healthy, and a promote taken now holds less than the run.
/// </param>
public sealed record ReceiverDescriptor(
    string ReceiverId,
    Guid WorkspaceId,
    Protocol Protocol,
    TransportRole Role,
    int Port,
    ReceiverStatus Status,
    int ActiveConnections,
    int MessagesReceived,
    TransportOptions Transport,
    FailureReason? Failure = null,
    CaptureState Capture = CaptureState.Off,
    long CaptureDropped = 0);
