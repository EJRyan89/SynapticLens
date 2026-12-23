namespace SynapticLens.Api.Endpoints;

/// <summary>
/// What one receiver has recently received, as <c>GET /api/receivers/feed</c> answers for each receiver of a
/// workspace.
/// </summary>
/// <remarks>
/// The shape of a <c>MessagesReceived</c> hub event without its workspace, so the renderer turns either into rows
/// the same way. The receiver keeps its newest messages, not all of them — see
/// <c>ReceiverEndpoint.RecentReceived</c>.
/// </remarks>
/// <param name="ReceiverId">The receiver that took them in.</param>
/// <param name="Items">Its recent messages, oldest first.</param>
public sealed record ReceiverFeed(string ReceiverId, IReadOnlyList<ReceivedFeedItem> Items);
