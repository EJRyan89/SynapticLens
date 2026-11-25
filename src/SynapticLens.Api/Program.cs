using System.IO.Abstractions;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using SynapticLens.Api;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Hubs;
using SynapticLens.Api.Realtime;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Analyzer;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Generator;
using SynapticLens.Hl7.Receiver;
using SynapticLens.Hl7.Simulator;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Bind to an OS-assigned port on localhost; the chosen port is printed to stdout for Electron.
// HTTP/1.1 only, and deliberately: this endpoint has no TLS, so HTTP/2 cannot be negotiated (ALPN needs it) and
// Kestrel warned on every start that it was falling back. Nothing here wants HTTP/2 either — there is no gRPC,
// and SignalR reaches this hub over a WebSocket, which is an HTTP/1.1 upgrade.
builder.WebHost.ConfigureKestrel(o => o.Listen(System.Net.IPAddress.Loopback, 0, lo => lo.Protocols = HttpProtocols.Http1));

builder.Services.AddSignalR();

// OpenAPI document for the REST surface. Served at /openapi/v1.json at runtime (dev), and emitted to a
// checked-in openapi.json at build time (see SynapticLens.Api.csproj) so the API contract is reviewable
// and CI can fail on drift. Generated only — never hand-edit openapi.json.
builder.Services.AddOpenApi(options =>
    options.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Info.Title = "SynapticLens API";
        doc.Info.Version = "v1";
        doc.Info.Description = "REST surface for the SynapticLens HL7 v2.x toolbox (Simulator / Receiver / Analyzer). "
            + "Real-time events are delivered separately over the SignalR hub at /hubs/toolbox.";
        return Task.CompletedTask;
    }));

// CORS is *behind* the token, not in front of it, and the policy is written on that understanding.
//
// The renderer has no single origin to name: packaged it is loaded from a file:// URL, which presents `null`,
// and in dev it is Vite on a port that changes per run. So the list below is as narrow as it can be made, and
// it is deliberately not the control — `null` cannot be made exclusive (a sandboxed iframe presents the same),
// and a DNS-rebinding page bypasses CORS entirely by making the request same-origin. Both are stopped by
// ApiTokenMiddleware. What this does buy: a page on an ordinary origin cannot read a reply, and it cannot use
// the Authorization header without a preflight this refuses.
//
// AllowCredentials is gone. Nothing here uses cookies, and any-origin plus credentials is the specific pairing
// the browser's own rules exist to prevent.
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.SetIsOriginAllowed(IsRendererOrigin).AllowAnyHeader().AllowAnyMethod()));

// One instance per process, resolved by the middleware and printed at startup.
builder.Services.AddSingleton<ApiToken>();

// Every failure is an RFC 9457 problem body. A refusal's sentence becomes its detail; see ProblemResponses.
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ProblemResponses.Customize);

// Accept/emit enums as strings (Protocol, TransportRole, Framing, WorkspaceType, TimingMode, ...).
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    // Keep numbers as plain integers/numbers in the OpenAPI contract. The Web JSON defaults enable
    // AllowReadingFromString, which makes the schema exporter declare numerics as ["integer","string"];
    // Strict rejects string-encoded numbers (the client always sends real numbers) and emits clean types.
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict;
});

// The HL7 tables are resolved now rather than on the first validation, because SYNAPTICLENS_HL7_TABLES_PATH can
// name a folder that is missing or holds an edition in part. Resolved lazily, that failure belongs to the whole
// process and would surface as an unexplained 500 on every request that validates; here it stops the process
// before it prints its handshake, with the reason on stderr.
_ = Hl7Definitions.Default;

// Domain services (singletons — the backend is the single source of truth for all state).
// Per-OS: the Windows store where there is one worth reading, a directory of PEM files elsewhere. Resolved
// once here rather than per transport, so both roles and every workspace see the same source.
//
// The service type is inferred from the factory, which is safe *because* CertificateSources.For is declared to
// return ICertificateSource. Were it to return a concrete type, this would register that instead and the
// GetRequiredService<ICertificateSource> below would fail at run time rather than at compile time. IDE0001 is
// gated, so the explicit generic argument cannot be kept as a guard; this note is the guard.
builder.Services.AddSingleton(sp => CertificateSources.For(
    sp.GetRequiredService<IFileSystem>(),
    CertificateSources.ResolveDirectory(Environment.GetEnvironmentVariable(CertificateSources.DirectoryVariable)),
    isWindows: OperatingSystem.IsWindows()));
builder.Services.AddSingleton<WorkspaceManager>();
builder.Services.AddSingleton<ImportRegistry>();
// The concrete file system. Registered rather than used directly so MessageLibrary and the import endpoint
// can be tested against an in-memory one; this is the only place the real disk is bound.
builder.Services.AddSingleton<IFileSystem, FileSystem>();
builder.Services.AddSingleton<MessageLibrary>();
// Both managers are handed a transport factory closed over the certificate store. Without it the store is
// reachable only by GET /api/certificates, which populates the UI's dropdown — so a thumbprint chosen there
// resolved to nothing: an encrypted server refused to start and an mTLS client presented no certificate.
builder.Services.AddSingleton(sp => new StreamManager(TransportsUsing(sp))
{
    // If the worker apphost is alongside the Api, prefer out-of-process for high-frequency streams. Its file
    // name is platform-dependent, so the platform is passed rather than read inside — see WorkerLauncherResolver.
    WorkerLauncher = WorkerLauncherResolver.Resolve(
        sp.GetRequiredService<IFileSystem>(),
        AppContext.BaseDirectory,
        isWindows: OperatingSystem.IsWindows())
});
// The file system comes from DI so a receiver capturing to disk shares the one the message library uses.
builder.Services.AddSingleton(sp => new ReceiverManager(
    TransportsUsing(sp), codecFactory: null, fileSystem: sp.GetRequiredService<IFileSystem>()));
builder.Services.AddSingleton<Hl7MessageGenerator>();
builder.Services.AddSingleton<DeviceTracker>();
builder.Services.AddSingleton<GapAnalyzer>();
builder.Services.AddSingleton<ComplianceReporter>();
builder.Services.AddSingleton<StreamAnalyzer>();
builder.Services.AddSingleton<EventRelay>();

WebApplication app = builder.Build();

app.UseCors();

// Without this the shipped app, which runs in Production, answers any throw with an empty 500; Development hides
// that behind the developer exception page. Status pages give the framework's own bodiless answers (a body that
// does not bind, a wrong method, a missing token) a problem body too. A failure must still carry
// Access-Control-Allow-Origin or the renderer sees a network error instead of the body; CORS applies its headers
// as the response starts, so they survive the handler's reset in either order, and FailureResponseTests pins the
// header rather than the order.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = ProblemResponses.StatusFor,
    SuppressDiagnosticsCallback = ProblemResponses.SuppressDiagnostics,
});
app.UseStatusCodePages();

// After UseCors and before everything else but the failure handling above. A CORS preflight carries no
// Authorization header by design, and the CORS middleware answers it without calling on — so this order is what
// lets a preflight through while every real request is checked. Reversing the two refuses every preflight and the
// app cannot talk to its own backend.
app.UseMiddleware<ApiTokenMiddleware>();

// Activate the event relay so domain events are pushed to SignalR clients.
_ = app.Services.GetRequiredService<EventRelay>();

#if DEBUG
// Serve the OpenAPI document at /openapi/v1.json for local dev only. Excluded from Release builds
// (the packaged app), so the endpoint is physically absent from production binaries. The checked-in
// openapi.json is still generated at build time in every configuration (see SynapticLens.Api.csproj),
// since build-time generation uses the AddOpenApi services, not this runtime endpoint.
app.MapOpenApi();
#endif
app.MapSynapticLens();
app.MapHub<ToolboxHub>("/hubs/toolbox");

await app.StartAsync();

// The startup handshake, read by the Electron main process. **The port line stays last, and that ordering is
// load-bearing**: main.cjs resolves its startup promise the moment it matches the port, so anything printed
// after it may arrive too late to be read. A new line goes above, never below.
//
// Standard output is the channel precisely because a web page cannot read it — see ApiToken. Standard input is
// the other half of the contract: the parent holds its end open for as long as it wants the API running, and the
// API stops when that end closes — see ParentLifetime.
Console.WriteLine($"SYNAPTICLENS_TOKEN {app.Services.GetRequiredService<ApiToken>().Value}");

string address = app.Urls.FirstOrDefault() ?? "http://127.0.0.1:0";
int port = new Uri(address).Port;
Console.WriteLine($"SYNAPTICLENS_LISTENING {port}");
Console.Out.Flush();

// Watching stdin is gated on having bound a real socket, which is also what the port fallback above is about.
// Everything after Build() runs under WebApplicationFactory too, and there the host has no socket and no parent:
// an unconditional reader would read the *test process's* stdin, stopping every in-process app at once when that
// is closed and swallowing keystrokes when it is a console. The watch starts after the handshake so it cannot
// print ahead of the port line; an end of input that arrived during startup is still pending when the read
// begins, so it is not lost. Task.Run because a console-stream read blocks a thread.
if (app.Urls.Count > 0)
{
    _ = Task.Run(() => ParentLifetime.StopWhenInputEndsAsync(Console.OpenStandardInput(), app.Lifetime, app.Logger));
}

await app.WaitForShutdownAsync();

// Disposed after shutdown, as `app.Run()` does, so the stream and receiver managers stop what they hold and
// workers see their own stdin end, rather than all of it dying with the process. Deliberately not `await using`
// on the declaration: the build-time OpenAPI generator halts this program by throwing after Build() and then reads
// the service provider, so a scope that disposes on the way out of that throw breaks the build.
await app.DisposeAsync();
return;

// The origins the renderer can actually present. `null` is what a packaged file:// page sends; the loopback
// hosts are Vite in dev, on a port that changes per run and so cannot be named. Any other origin is refused,
// which is all a CORS policy can do here — see the note at AddCors for why that is not the control.
static bool IsRendererOrigin(string origin)
{
    if (string.Equals(origin, "null", StringComparison.Ordinal))
    {
        return true;
    }

    return Uri.TryCreate(origin, UriKind.Absolute, out Uri? parsed)
        && parsed.Scheme == Uri.UriSchemeHttp
        && (parsed.Host == "localhost" || parsed.Host == "127.0.0.1");
}

// The one place transports are built for the running app, so the one place the certificate store is bound to
// them. Kept as a named function rather than repeated inline so the two managers cannot drift apart.
// Fully qualified: ASP.NET Core has a TransportOptions of its own in scope here, and the unqualified name binds
// to that one.
static Func<SynapticLens.Core.Models.TransportOptions, ITransportEndpoint> TransportsUsing(IServiceProvider sp)
{
    ICertificateSource certs = sp.GetRequiredService<ICertificateSource>();
    return transportOptions => TransportFactory.Create(transportOptions, certs);
}
