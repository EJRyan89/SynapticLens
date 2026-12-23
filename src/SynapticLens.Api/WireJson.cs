using System.Text.Json;
using System.Text.Json.Serialization;

namespace SynapticLens.Api;

/// <summary>
/// How this API writes JSON, applied to the REST endpoints and the SignalR hub alike.
/// </summary>
/// <remarks>
/// <b>One configuration for both, because a feed row reaches the renderer both ways</b>: pushed in a hub event, and
/// read back over REST after a connection that was not up. Configured apart, the hub wrote enums as numbers — an
/// acknowledgement finding's severity arrived as <c>0</c> where the contract, and the renderer reading it, say
/// <c>Error</c>.
/// </remarks>
public static class WireJson
{
    #region Public Interface

    /// <summary>
    /// Applies the wire conventions to <paramref name="options"/>.
    /// </summary>
    /// <param name="options">The serializer options of one surface — REST or the hub.</param>
    public static void Configure(JsonSerializerOptions options)
    {
        // Enums as their names (Protocol, TransportRole, Framing, WorkspaceType, TimingMode, AckCode, Severity, ...).
        options.Converters.Add(new JsonStringEnumConverter());
        // Keep numbers as plain integers/numbers in the OpenAPI contract. The Web JSON defaults enable
        // AllowReadingFromString, which makes the schema exporter declare numerics as ["integer","string"];
        // Strict rejects string-encoded numbers (the client always sends real numbers) and emits clean types.
        options.NumberHandling = JsonNumberHandling.Strict;
    }

    /// <summary>
    /// A fresh set of options as the wire uses them, for a test that reads what was pushed or answered.
    /// </summary>
    public static JsonSerializerOptions Options()
    {
        JsonSerializerOptions options = new(JsonSerializerDefaults.Web);
        Configure(options);
        return options;
    }

    #endregion
}
