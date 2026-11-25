using Microsoft.AspNetCore.SignalR;

namespace SynapticLens.Api.Hubs;

/// <summary>
/// Server→client push hub. Every event payload carries a workspaceId so each tab filters its own.
/// </summary>
public sealed class ToolboxHub : Hub;
