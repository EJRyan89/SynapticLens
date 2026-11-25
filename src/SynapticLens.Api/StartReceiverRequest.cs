using SynapticLens.Hl7.Receiver.Models;

namespace SynapticLens.Api;

/// <summary>
/// Request to start a receiver in the given workspace with the supplied transport/framing <c>Options</c>.
/// </summary>
public sealed record StartReceiverRequest(Guid WorkspaceId, ReceiverOptions Options);
