using System.Text.Json;
using SynapticLens.Core.Streaming;
using SynapticLens.Hl7.Worker;

// Worker subprocess: reads a WorkerStartCommand (one JSON line) from stdin, runs the schedule,
// and emits WorkerEvent JSON lines to stdout. Subsequent stdin lines are control commands.
JsonSerializerOptions json = new(JsonSerializerDefaults.Web);

string? first = await Console.In.ReadLineAsync();
if (string.IsNullOrWhiteSpace(first))
{
    return 0;
}

WorkerStartCommand? command;
try
{
    command = JsonSerializer.Deserialize<WorkerStartCommand>(first, json);
}
catch (Exception ex)
{
    Console.WriteLine(JsonSerializer.Serialize(new WorkerEvent("error", Detail: $"bad start command: {ex.Message}"), json));
    return 1;
}

if (command is null)
{
    return 1;
}

WorkerEngine engine = new(Console.Out);
await engine.RunAsync(command, Console.In);
return 0;
