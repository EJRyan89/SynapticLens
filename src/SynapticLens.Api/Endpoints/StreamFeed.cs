namespace SynapticLens.Api.Endpoints;

/// <summary>
/// What one stream has recently sent, as <c>GET /api/streams/feed</c> answers for each stream of a workspace.
/// </summary>
/// <remarks>
/// The shape of a <c>MessagesSent</c> hub event without its workspace, so the renderer turns either into rows the
/// same way. The stream keeps its newest sends, not all of them — see <c>StreamInstance.RecentSends</c>.
/// </remarks>
/// <param name="StreamId">The stream that sent them.</param>
/// <param name="Items">Its recent sends, oldest first.</param>
public sealed record StreamFeed(string StreamId, IReadOnlyList<SentFeedItem> Items);
