using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using SynapticLens.Soak;

SoakOptions options;
try
{
    options = SoakOptions.Parse(args);
}
catch (ArgumentException ex)
{
    await Console.Error.WriteLineAsync(ex.Message);
    await Console.Error.WriteLineAsync(
        "usage: SynapticLens.Soak [--minutes m] [--streams n] [--receivers n] [--rate hz] [--slow-client] "
        + "[--no-validate] [--capture-capacity n] [--out report.md] [--api path]");
    return 2;
}

// Not disposed: the Ctrl+C handler holds it for the life of the process, which is exactly as long as it is needed.
CancellationTokenSource cts = new();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // finish the report and kill the Api tree rather than leaving it orphaned
    cts.Cancel();
};

await using ApiProcess api = await ApiProcess.StartAsync(options.Api, cts.Token);
using ApiClient client = new(api.Port, api.Token);
Console.WriteLine($"Api up on port {api.Port}; soaking {options.Streams} stream(s) at {options.RateHz} Hz into "
    + $"{options.Receivers} receiver(s) for {options.Minutes} min.");

await using FeedObserver fast = await FeedObserver.ConnectAsync(client.BaseAddress, api.Token, TimeSpan.Zero, cts.Token);
await using FeedObserver? slow = options.SlowClient
    ? await FeedObserver.ConnectAsync(client.BaseAddress, api.Token, TimeSpan.FromSeconds(1), cts.Token)
    : null;

Guid receiverWorkspace = await client.CreateWorkspaceAsync("Receiver", cts.Token);
Guid simulatorWorkspace = await client.CreateWorkspaceAsync("Simulator", cts.Token);
string source = await client.GenerateSourceAsync(20, cts.Token);

List<(string Id, int Port)> receivers = [];
for (int r = 0; r < options.Receivers; r++)
{
    receivers.Add(await client.StartReceiverAsync(receiverWorkspace, options.Validate, options.CaptureCapacity, cts.Token));
}

for (int s = 0; s < options.Streams; s++)
{
    (_, int port) = receivers[s % receivers.Count];
    await client.StartStreamAsync(
        simulatorWorkspace, source, $"soak {s + 1}", port, options.RateHz, options.Validate, cts.Token);
}

List<Sample> samples = [];
Stopwatch clock = Stopwatch.StartNew();
TimeSpan duration = TimeSpan.FromMinutes(options.Minutes);
while (clock.Elapsed < duration && !cts.IsCancellationRequested)
{
    try
    {
        await Task.Delay(options.SampleInterval, cts.Token);
    }
    catch (OperationCanceledException)
    {
        break;
    }

    long received = (await client.ReceiversAsync(receiverWorkspace, CancellationToken.None))
        .Sum(r => r!["messagesReceived"]!.GetValue<long>());
    Sample sample = Sample.Take(api, clock.Elapsed, received, fast.SentItems);
    samples.Add(sample);
    Console.WriteLine(sample.ToConsole());
}

JsonArray streams = await client.StreamsAsync(simulatorWorkspace, CancellationToken.None);
JsonNode? promoted = null;
try
{
    promoted = await client.PromoteAsync(receivers[0].Id, CancellationToken.None);
}
catch (InvalidOperationException ex)
{
    Console.WriteLine($"Promote refused: {ex.Message}");
}
catch (TaskCanceledException)
{
    Console.WriteLine("Promote did not answer within the client's timeout.");
}

string report = SoakReport.Render(options, samples, fast, slow, streams, promoted);
if (options.Out is { } path)
{
    await File.WriteAllTextAsync(path, report, CancellationToken.None);
    Console.WriteLine($"Report written to {path}");
}
else
{
    Console.WriteLine(report);
}

return 0;

/// <summary>
/// One reading of the run: how much memory the Api and its workers hold, and how far delivery has got.
/// </summary>
internal sealed record Sample(
    TimeSpan Elapsed, double ApiPrivateMb, double ApiWorkingSetMb, double WorkersPrivateMb, int Workers,
    long Received, long SentSeen)
{
    private const double Mb = 1024 * 1024;

    /// <summary>
    /// Reads the Api's memory and that of every worker started since it was. Workers are found by name, not by
    /// parentage, which is what <see cref="Process"/> can see on every platform; a worker belonging to another
    /// running copy of the app would be counted too, so a soak wants the machine to itself.
    /// </summary>
    public static Sample Take(ApiProcess api, TimeSpan elapsed, long received, long sentSeen)
    {
        api.Process.Refresh();
        Process[] workers = [.. Process.GetProcessesByName("SynapticLens.Hl7.Worker").Where(p => StartedAfter(p, api.StartedAt))];
        double workersMb = workers.Sum(w => w.PrivateMemorySize64) / Mb;
        foreach (Process w in workers)
        {
            w.Dispose();
        }

        return new Sample(elapsed, api.Process.PrivateMemorySize64 / Mb, api.Process.WorkingSet64 / Mb, workersMb,
            workers.Length, received, sentSeen);
    }

    private static bool StartedAfter(Process p, DateTime start)
    {
        try
        {
            return p.StartTime >= start;
        }
        catch (InvalidOperationException)
        {
            return false; // exited while being read
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // another user's process
        }
    }

    public string ToConsole()
        => string.Create(CultureInfo.InvariantCulture,
            $"{Elapsed:mm\\:ss}  api {ApiPrivateMb,8:F1} MB  workers {WorkersPrivateMb,8:F1} MB ({Workers})  "
            + $"sent {SentSeen,10}  received {Received,10}");
}
