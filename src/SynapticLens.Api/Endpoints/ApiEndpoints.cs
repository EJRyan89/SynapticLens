using System.Globalization;
using System.IO.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;
using SynapticLens.Core.Models;
using SynapticLens.Core.Refusals;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Analyzer;
using SynapticLens.Hl7.Analyzer.Models;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Generator;
using SynapticLens.Hl7.Receiver;
using SynapticLens.Hl7.Receiver.Sinks;
using SynapticLens.Hl7.Simulator;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// Registration for the SynapticLens REST API endpoints.
/// </summary>
public static class ApiEndpoints
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The refusal for a lookup that found nothing, named by <paramref name="kind"/> and carrying the id it
    /// looked for.
    /// </summary>
    /// <remarks>
    /// Thrown rather than returned as a problem, so it reaches the caller through the one mapping the domains'
    /// refusals already go through — see <see cref="ProblemResponses"/>. An endpoint composing its own problem
    /// body is a second place a failure can be named, and the two drifted apart the moment one gained a kind.
    /// </remarks>
    private static NotFoundRefusal Unknown(string kind, string what, string id)
        => new(kind, $"Unknown {what} '{id}'.", new Dictionary<string, string> { ["id"] = id });

    /// <summary>
    /// Refuses to create anything in a workspace that is not open.
    /// </summary>
    /// <remarks>
    /// A stream or receiver is reached only through the workspace it was created in — its tab lists it, and closing
    /// the workspace tears it down — so one created against a closed or mistyped id would be listed by no tab and
    /// stopped by nothing, while it sent or listened. The domains cannot ask: workspaces are this host's concept.
    /// </remarks>
    /// <exception cref="NotFoundRefusal">No workspace is open under <paramref name="workspaceId"/>.</exception>
    private static void RequireOpenWorkspace(WorkspaceManager workspaces, Guid workspaceId)
    {
        if (!workspaces.IsOpen(workspaceId))
        {
            throw Unknown(EndpointRefusalKinds.UnknownWorkspace, "workspace", workspaceId.ToString());
        }
    }

    /// <summary>
    /// The message at <paramref name="index"/> of <paramref name="messages"/>, or a refusal naming the shortfall.
    /// </summary>
    /// <remarks>
    /// Shared by the source, stream and receiver message endpoints, which are one read at three addresses: the
    /// set is found three different ways and answered for identically. They were three copies until the
    /// duplication gate said so, and the copies are what would let one of them answer a missing index
    /// differently from the other two.
    /// </remarks>
    /// <param name="messages">The set to read from.</param>
    /// <param name="index">Which message, zero-based.</param>
    /// <param name="asSent">
    /// Turns the stored message into the one actually sent, for a set whose sends differ from what it stores.
    /// Applied after the index is checked, so a missing message is refused the same way at every address.
    /// </param>
    private static Ok<MessageDetail> MessageAt(
        IReadOnlyList<ParsedMessage> messages, int index, Func<ParsedMessage, ParsedMessage>? asSent = null)
    {
        if (index < 0 || index >= messages.Count)
        {
            throw new NotFoundRefusal(
                EndpointRefusalKinds.NoMessageAtIndex,
                $"There is no message {index}; the set holds {messages.Count}.",
                new Dictionary<string, string>
                {
                    ["index"] = index.ToString(CultureInfo.InvariantCulture),
                    ["count"] = messages.Count.ToString(CultureInfo.InvariantCulture),
                });
        }

        ParsedMessage m = asSent is null ? messages[index] : asSent(messages[index]);
        return TypedResults.Ok(new MessageDetail(m.Index, m.MsgType, m.Raw, m.StartTime, m.ByteLength));
    }

    private static void MapWorkspaces(IEndpointRouteBuilder app)
    {
        app.MapPost("/workspaces", (CreateWorkspaceRequest request, WorkspaceManager workspaces) =>
            TypedResults.Ok(workspaces.Create(request.Type, request.DisplayName)));

        app.MapGet("/workspaces", (WorkspaceManager workspaces) => TypedResults.Ok(workspaces.List()));

        app.MapPatch("/workspaces/{id:guid}", (Guid id, RenameWorkspaceRequest request, WorkspaceManager workspaces) =>
        {
            Workspace updated = workspaces.Rename(id, request.DisplayName)
                ?? throw Unknown(EndpointRefusalKinds.UnknownWorkspace, "workspace", id.ToString());
            return TypedResults.Ok(updated);
        });

        app.MapDelete("/workspaces/{id:guid}", async (Guid id, WorkspaceManager workspaces, StreamManager sim, ReceiverManager recv) =>
        {
            workspaces.Close(id);
            await sim.DisposeWorkspaceAsync(id);
            await recv.DisposeWorkspaceAsync(id);
            return TypedResults.NoContent();
        });
    }

    private static void MapTemplates(IEndpointRouteBuilder app)
    {
        app.MapPost("/templates", async (ImportRequest request, ImportRegistry registry, StreamManager sim, IFileSystem fileSystem) =>
        {
            string content;
            string name;
            // The file the user picked through Load, Recent or Open file…, opened as given: LocalUserPath says why.
            LocalUserPath? filePath = LocalUserPath.From(request.FilePath);
            if (!string.IsNullOrWhiteSpace(request.Content))
            {
                content = request.Content;
                name = request.Name ?? "pasted.hl7";
            }
            else if (filePath is not null && fileSystem.File.Exists(filePath.Value))
            {
                content = await fileSystem.File.ReadAllTextAsync(filePath.Value);
                name = request.Name ?? fileSystem.Path.GetFileName(filePath.Value);
            }
            else
            {
                throw new InvalidRequestRefusal(
                    EndpointRefusalKinds.ImportContentRequired, "Provide Content or an existing FilePath.");
            }

            Hl7Parser parser = new();
            IReadOnlyList<ParsedMessage> messages = parser.ParseFile(content);
            // The validator resolves the effective target (null means the default), so the shortfall recorded
            // below describes what was actually applied rather than what the request happened to name.
            Hl7Validator validator = new(request.Standard);
            IReadOnlyList<ValidationResult> validation = validator.Validate(messages);
            IReadOnlyList<TargetWarning> targetWarnings = validator.Standard.TargetWarnings();
            ImportEntry entry = registry.Add(name, messages, validation, validator.Standard);
            sim.RegisterTemplate(entry.SourceId, name, messages, validation); // same id as the source

            return TypedResults.Ok(
                new TemplateCreatedResponse(entry.SourceId, name, messages.Count, validation, targetWarnings));
        });

        // Synthesize a message set and register it exactly like an import, so a generated source is
        // indistinguishable downstream — the Simulator can replay it with no special casing.
        app.MapPost("/generate", (GenerateRequest request, Hl7MessageGenerator generator, ImportRegistry registry, StreamManager sim) =>
        {
            // Spec is positional and not `required`, so a body omitting it deserializes to null and arrives
            // here. Answered in the endpoint's own words, because the alternative is the generator's null
            // guard — a message about an argument, written for whoever wrote the call rather than the request.
            if (request.Spec is null)
            {
                throw new InvalidRequestRefusal(
                    EndpointRefusalKinds.GenerationSpecRequired, "A generation spec is required.");
            }

            // A refusal propagates: the host answers every RefusalException the same way (see ProblemResponses).
            GenerationResult result = generator.Generate(request.Spec);
            IReadOnlyList<ParsedMessage> messages = result.Messages;
            Hl7Validator validator = new(request.Spec.Standard);
            IReadOnlyList<ValidationResult> validation = validator.Validate(messages);
            string name = string.IsNullOrWhiteSpace(request.Name) ? $"generated-{request.Spec.MsgType}" : request.Name;
            // Read from the validator's resolved target, so the warnings describe the same target the verdict
            // above was reached under — and recorded on the entry, since a generated source is registered on the
            // same path as an import and its counts mislead in exactly the same way.
            IReadOnlyList<TargetWarning> targetWarnings = validator.Standard.TargetWarnings();
            ImportEntry entry = registry.Add(name, messages, validation, validator.Standard);
            sim.RegisterTemplate(entry.SourceId, name, messages, validation); // same id as the source

            // Substitution warnings ride back with the set rather than being dropped here: a substitution that
            // silently did nothing is indistinguishable from one that worked, which is the whole reason
            // Generate returns them. Target warnings are the same argument one level up — a profile id the
            // catalogue cannot resolve narrows the offered types not at all, so the set is generated against a
            // weaker target than the caller named.
            return TypedResults.Ok(new GeneratedSetResponse(
                entry.SourceId, name, messages.Count, validation, result.Warnings, targetWarnings));
        });

        // What the generator can actually synthesize *for a target*, read from the structure map the validator
        // uses. Served rather than mirrored in the UI so the type list cannot claim more than the generator
        // supports — the same reason the two sets are distinguished at source (ACK is checkable but not
        // synthesisable). A POST because the target is a structured object, as with the re-validate endpoint;
        // it reads nothing and changes nothing.
        //
        // The target's shortfall rides back with the list rather than being computed from a bare array by the
        // caller, because emptiness here has two causes that look identical: a profile with no synthesisable
        // transactions, and a profile applied over a version it is not defined over — which admits nothing at
        // all. Only the second is a mistake, and with no type offered the caller cannot reach any other response
        // that would say so.
        app.MapPost("/generate/message-types", (GeneratableTypesRequest? request) =>
        {
            Hl7Standard target = request?.Standard ?? Hl7Standard.Default;
            return TypedResults.Ok(new GeneratableTypesResponse(
                Hl7MessageStructures.GeneratableTypesFor(target), target.TargetWarnings()));
        });

        // Which standard optional segments a type can be generated with, read from the structure the target's
        // profiles publish — served for the same reason the type list above is, and with more to get wrong: the
        // answer turns on the published positions, on what the message already carries, and on which fields this
        // build can fill, none of which a renderer could reproduce without becoming a second copy of the rule.
        // How many instances of each segment the message can carry rides along, read from the same structure.
        app.MapPost("/generate/optional-segments", (OptionalSegmentsRequest request) =>
        {
            Hl7Standard target = request.Standard ?? Hl7Standard.Default;
            return TypedResults.Ok(new OptionalSegmentsResponse(
                Hl7MessageGenerator.OptionalSegmentsFor(target, request.MsgType),
                Hl7MessageGenerator.RepeatableSegmentsFor(target, request.MsgType),
                target.TargetWarnings()));
        });

        // The conformance vocabulary itself: what may be applied to a target, and what each application implies.
        // A GET because — unlike the two above — it answers nothing about a target and takes no argument; it is
        // the same list on every call for the process lifetime.
        //
        // This exists so the target picker can stop being a list of independent booleans. Three of the facts it
        // renders live only here: `Requires`, which is why ticking DEC has always applied the PCD common layer
        // while the panel showed that box clear; `DefinedOverVersion`, without which every PCD profile ticks
        // happily over v2.5.1 and is reported as unhonourable only afterwards; and each profile's transaction
        // identity.
        app.MapGet("/hl7/profiles", () => TypedResults.Ok(new ProfileCatalogueResponse(
            [
                .. IheProfileCatalogue.Known.Select(p => new CataloguedProfile(
                    p.Id,
                    p.Domain,
                    p.Requires ?? [],
                    p.Transactions ?? [],
                    p.MessageTypes ?? [],
                    p.DefinedOverVersion,
                    p.TfRevision)),
            ],
            [
                .. IheContentModuleCatalogue.Known.Select(m => new CataloguedContentModule(
                    m.Id, m.AppliesWithin, m.TfRevision)),
            ])));

        app.MapGet("/templates", (ImportRegistry registry) =>
            TypedResults.Ok(registry.List().Select(e => new TemplateSummary(
                e.SourceId,
                e.Name,
                e.Messages.Count,
                e.Validation.Count(v => v.Severity == Severity.Error),
                e.Validation.Count(v => v.Severity == Severity.Warning),
                e.Standard,
                e.TargetWarnings,
                e.ClaimedTarget))));

        // Check an existing source against a target that need not be the one it was imported under. The registry
        // keeps import-time findings for the library's error counts; re-running the validator here is what lets a
        // source be asked "and how do you look under DEC?" without re-importing it.
        app.MapPost("/templates/{id}/validate", (string id, ValidateTemplateRequest? request, ImportRegistry registry) =>
        {
            ImportEntry entry = registry.Get(id)
                ?? throw Unknown(EndpointRefusalKinds.UnknownSource, "source", id);

            // The validator resolves the effective target (null means the default), so asking it — rather than
            // the request — is what keeps the shortfall reported here describing the target actually checked.
            Hl7Validator validator = new(request?.Standard);
            IReadOnlyList<ValidationResult> validation = validator.Validate(entry.Messages);
            return TypedResults.Ok(new TemplateValidatedResponse(
                entry.SourceId, entry.Messages.Count, validation, validator.Standard.TargetWarnings()));
        });

        // The Validator's counterpart to the stream and receiver message endpoints: a finding names a message by
        // index, so reading that message is what turns the finding into something actionable.
        app.MapGet("/templates/{id}/messages/{index:int}", (string id, int index, ImportRegistry registry) =>
        {
            ImportEntry entry = registry.Get(id)
                ?? throw Unknown(EndpointRefusalKinds.UnknownSource, "source", id);
            return MessageAt(entry.Messages, index);
        });

        app.MapDelete("/templates/{id}", async (string id, ImportRegistry registry, StreamManager sim) =>
        {
            registry.Remove(id);
            await sim.RemoveTemplateAsync(id);
            return TypedResults.NoContent();
        });
    }

    private static void MapStreams(IEndpointRouteBuilder app)
    {
        app.MapPost("/streams", (CreateStreamRequest request, WorkspaceManager workspaces, StreamManager sim) =>
        {
            RequireOpenWorkspace(workspaces, request.WorkspaceId);
            StreamInstance inst = sim.CreateInstance(request.WorkspaceId, request.TemplateId, request.Name,
                request.Substitutions ?? [], request.ValidateAcks, request.Standard, request.FreshControlIds);
            // The instance's target, not the request's: a caller may name none and be given the default, and
            // only the resolved value describes what this stream will actually apply to the acknowledgements
            // it reads back.
            return TypedResults.Ok(new StreamCreatedResponse(
                inst.Descriptor, inst.SubstitutionWarnings, inst.Standard.TargetWarnings()));
        });

        app.MapGet("/streams", (Guid workspaceId, StreamManager sim) =>
            TypedResults.Ok(sim.ListByWorkspace(workspaceId).Select(i => i.Descriptor)))
            .RefusesWith(StatusCodes.Status400BadRequest);

        // What each stream of the workspace has recently sent. The live feed is pushed once and not replayed, so a
        // view re-reads this on every transition to connected — the first included, since a stream can send before
        // the renderer's connection is up. The receivers' counterpart is GET /receivers/feed.
        app.MapGet("/streams/feed", (Guid workspaceId, StreamManager sim) =>
            TypedResults.Ok(sim.ListByWorkspace(workspaceId)
                .Select(i => new StreamFeed(i.StreamId, [.. i.RecentSends.Snapshot().Select(SentFeedItem.From)]))))
            .RefusesWith(StatusCodes.Status400BadRequest);

        // `controlId` is the id a feed row says its send carried. A stream issuing fresh control ids sends each
        // message under an id of its own, so without it the viewer opened from that row would show the source's
        // MSH-10 beside a row naming another.
        app.MapGet("/streams/{id}/messages/{index:int}", (string id, int index, string? controlId, StreamManager sim) =>
        {
            StreamInstance inst = sim.Get(id)
                ?? throw Unknown(StreamRefusalKinds.UnknownStream, "stream", id);
            return MessageAt(inst.Messages, index, m => StreamInstance.AsSent(m, controlId));
        });

        // Repointing an existing stream. Its own endpoint rather than a field on connect or schedule: those two
        // change how a stream sends, this changes what it sends, and it is the only one that has to refuse
        // outright while the stream is live.
        app.MapPost("/streams/{id}/source", (string id, ChangeStreamSourceRequest request, StreamManager sim) =>
        {
            // An unknown stream or template (404) and a live stream (409) are refusals SetSource raises itself.
            // The second lookup can only miss if the stream was removed in between, which is the same answer.
            SendSchedule? schedule = sim.SetSource(id, request.TemplateId, request.Substitutions ?? []);
            StreamInstance inst = sim.Get(id)
                ?? throw Unknown(StreamRefusalKinds.UnknownStream, "stream", id);
            return TypedResults.Ok(
                new StreamSourceChangedResponse(inst.Descriptor, inst.SubstitutionWarnings, schedule));
        });

        app.MapPost("/streams/{id}/connect", (string id, TransportOptions transport, StreamManager sim) =>
        {
            sim.SetTransport(id, transport);
            return TypedResults.NoContent();
        });

        app.MapPost("/streams/{id}/schedule", (string id, ReplayOptions options, StreamManager sim) =>
        {
            SendSchedule s = sim.BuildSchedule(id, options);
            return TypedResults.Ok(new ScheduleSummary(
                s.CycleDurationMs, s.MaxRawGapMs, s.WrapGapMs, s.CappedGapCount, s.MinIntervalMs, s.Warnings));
        });

        app.MapPost("/streams/{id}/start", async (string id, StreamManager sim) => { await sim.StartAsync(id); return TypedResults.NoContent(); });
        app.MapPost("/streams/{id}/pause", (string id, StreamManager sim) => { sim.Pause(id); return TypedResults.NoContent(); });
        app.MapPost("/streams/{id}/resume", (string id, StreamManager sim) => { sim.Resume(id); return TypedResults.NoContent(); });
        app.MapPost("/streams/{id}/stop", async (string id, StreamManager sim) => { await sim.StopAsync(id); return TypedResults.NoContent(); });
        app.MapDelete("/streams/{id}", async (string id, StreamManager sim) => { await sim.RemoveAsync(id); return TypedResults.NoContent(); });

        app.MapPost("/streams/start-all", async (Guid workspaceId, StreamManager sim) => { await sim.StartAllAsync(workspaceId); return TypedResults.NoContent(); });
        app.MapPost("/streams/stop-all", async (Guid workspaceId, StreamManager sim) => { await sim.StopAllAsync(workspaceId); return TypedResults.NoContent(); });
    }

    private static void MapReceivers(IEndpointRouteBuilder app)
    {
        // `ReceiverOptions.Standard` is non-nullable and already carries the default, so it *is* the resolved
        // target and needs no second reading. The receiver checks every message that arrives against it for as
        // long as it runs, which is why the shortfall is worth saying at the moment it is chosen.
        app.MapPost("/receivers", async (StartReceiverRequest request, WorkspaceManager workspaces, ReceiverManager recv) =>
        {
            RequireOpenWorkspace(workspaces, request.WorkspaceId);

            // Refused here, in the endpoint's words, rather than left to the capture's argument guard — whose
            // message names a constructor parameter the caller never saw.
            if (request.Options.CaptureCapacity < 1)
            {
                throw new InvalidRequestRefusal(
                    EndpointRefusalKinds.CaptureCapacityInvalid,
                    $"A receiver has to keep at least one message in memory; {request.Options.CaptureCapacity} was asked for.",
                    new Dictionary<string, string>
                    {
                        ["capacity"] = request.Options.CaptureCapacity.ToString(CultureInfo.InvariantCulture),
                    });
            }

            return TypedResults.Ok(new ReceiverStartedResponse(
                await recv.StartAsync(request.WorkspaceId, request.Options),
                request.Options.Standard.TargetWarnings()));
        });

        app.MapGet("/receivers", (Guid workspaceId, ReceiverManager recv) =>
            TypedResults.Ok(recv.ListByWorkspace(workspaceId).Select(r => r.Descriptor)))
            .RefusesWith(StatusCodes.Status400BadRequest);

        // What each receiver of the workspace has recently received — GET /streams/feed's counterpart, re-read by
        // the renderer on every transition to connected for the same reason.
        app.MapGet("/receivers/feed", (Guid workspaceId, ReceiverManager recv) =>
            TypedResults.Ok(recv.ListByWorkspace(workspaceId)
                .Select(r => new ReceiverFeed(r.ReceiverId, [.. r.RecentReceived.Snapshot().Select(ReceivedFeedItem.From)]))))
            .RefusesWith(StatusCodes.Status400BadRequest);

        app.MapDelete("/receivers/{id}", async (string id, ReceiverManager recv) => { await recv.RemoveAsync(id); return TypedResults.NoContent(); });

        app.MapPost("/receivers/{id}/start", async (string id, ReceiverManager recv) => { await recv.StartAsync(id); return TypedResults.NoContent(); });
        app.MapPost("/receivers/{id}/stop", async (string id, ReceiverManager recv) => { await recv.StopAsync(id); return TypedResults.NoContent(); });
        app.MapPost("/receivers/{id}/reconfigure", (string id, TransportOptions transport, ReceiverManager recv) => { recv.Reconfigure(id, transport); return TypedResults.NoContent(); });

        app.MapPost("/receivers/start-all", async (Guid workspaceId, ReceiverManager recv) => { await recv.StartAllAsync(workspaceId); return TypedResults.NoContent(); });
        app.MapPost("/receivers/stop-all", async (Guid workspaceId, ReceiverManager recv) => { await recv.StopAllAsync(workspaceId); return TypedResults.NoContent(); });

        app.MapGet("/receivers/{id}/messages/{index:int}", (string id, int index, ReceiverManager recv) =>
        {
            ReceiverEndpoint ep = recv.Get(id)
                ?? throw Unknown(ReceiverRefusalKinds.UnknownReceiver, "receiver", id);

            // The feed numbers a received message by its receive counter, and the capture holds only the newest
            // of them, so the counter is a position once the messages let go are taken off it.
            CaptureSnapshot capture = ep.Capture.Snapshot();
            long position = index - capture.Dropped;
            if (index >= 0 && position < 0)
            {
                throw new NotFoundRefusal(
                    EndpointRefusalKinds.MessageNoLongerHeld,
                    $"Message {index} is no longer held: this receiver keeps its newest {ep.Capture.Capacity} messages and has let {capture.Dropped} go.",
                    new Dictionary<string, string>
                    {
                        ["index"] = index.ToString(CultureInfo.InvariantCulture),
                        ["capacity"] = ep.Capture.Capacity.ToString(CultureInfo.InvariantCulture),
                        ["dropped"] = capture.Dropped.ToString(CultureInfo.InvariantCulture),
                    });
            }

            return MessageAt(capture.Messages, (int)position, m => m with { Index = index });
        });

        app.MapPost("/receivers/{id}/promote", (string id, PromoteRequest? request, ReceiverManager recv, ImportRegistry registry, StreamManager sim) =>
        {
            CaptureSnapshot capture = recv.Promote(id);
            IReadOnlyList<ParsedMessage> messages = capture.Messages;
            if (messages.Count == 0)
            {
                throw new InvalidRequestRefusal(
                    EndpointRefusalKinds.NothingToPromote, "No captured messages to promote.");
            }

            // Same reasoning as the import path: ask the validator for the target it resolved, so the shortfall
            // kept on the source describes the rules that actually ran against these captured messages.
            Hl7Validator validator = new(request?.Standard);
            IReadOnlyList<ValidationResult> validation = validator.Validate(messages);
            IReadOnlyList<TargetWarning> targetWarnings = validator.Standard.TargetWarnings();
            ImportEntry entry = registry.Add($"capture-{id[..8]}", messages, validation, validator.Standard);
            sim.RegisterTemplate(entry.SourceId, entry.Name, messages, validation);
            return TypedResults.Ok(new PromoteResponse(entry.SourceId, messages.Count, capture.Dropped, targetWarnings));
        });
    }

    private static void MapAnalysis(IEndpointRouteBuilder app)
        => app.MapPost("/analysis", (AnalyzeRequest request, ImportRegistry registry, StreamAnalyzer analyzer) =>
        {
            ImportEntry entry = registry.Get(request.SourceId)
                ?? throw Unknown(EndpointRefusalKinds.UnknownSource, "source", request.SourceId);
            // The target rides on the options rather than the analyzer, which is a singleton: measuring every
            // caller's set against whichever profile was default at start-up is the defect this closes.
            return TypedResults.Ok(analyzer.Analyze(entry.Messages, new AnalysisOptions { Standard = request.Standard }));
        });

    private static void MapLibrary(IEndpointRouteBuilder app)
    {
        // List the HL7 files (MessageLibrary.Extensions) in the configured library folder (path supplied by the client).
        // A folder that does not exist is refused by name rather than listed as empty — MessageLibrary.List says why.
        app.MapGet("/library", (string? path, MessageLibrary library) => TypedResults.Ok(library.List(LocalUserPath.From(path))))
            .RefusesWith(StatusCodes.Status404NotFound);

        // Save an existing source (by id) or raw content into the library folder as an HL7 file.
        app.MapPost("/library/save", (SaveToLibraryRequest request, MessageLibrary library, ImportRegistry registry) =>
        {
            if (string.IsNullOrWhiteSpace(request.Dir))
            {
                throw new InvalidRequestRefusal(EndpointRefusalKinds.LibraryDirRequired, "Dir is required.");
            }

            string content;
            string? fileName = request.FileName;
            if (!string.IsNullOrWhiteSpace(request.SourceId))
            {
                ImportEntry entry = registry.Get(request.SourceId)
                    ?? throw Unknown(EndpointRefusalKinds.UnknownSource, "source", request.SourceId);
                content = string.Join("\r\n", entry.Messages.Select(m => m.Raw.TrimEnd('\r', '\n')));
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    fileName = entry.Name;
                }
            }
            else if (!string.IsNullOrWhiteSpace(request.Content))
            {
                content = request.Content;
            }
            else
            {
                throw new InvalidRequestRefusal(
                    EndpointRefusalKinds.LibrarySourceRequired, "Provide a sourceId or content to save.");
            }

            string full = library.Save(LocalUserPath.From(request.Dir), fileName ?? "messages.hl7", content);
            return TypedResults.Ok(new LibrarySaveResponse(full, Path.GetFileName(full)));
        });

        // Delete a stored library file (only the kinds the folder lists are removed).
        // Folder and name rather than a path: the name is reduced to its leaf, so no value of `fileName` names a
        // file outside `dir`. Symmetric with the save above, which has always worked that way.
        app.MapDelete("/library", (string dir, string fileName, MessageLibrary library) =>
            TypedResults.Ok(new LibraryDeleteResponse(library.Delete(LocalUserPath.From(dir), fileName))));
    }

    private static void MapCertificates(IEndpointRouteBuilder app)
    {
        app.MapGet("/certificates", (Core.Net.ICertificateSource source) =>
            TypedResults.Ok(new CertificateSourceResponse(source.Kind, source.Location, source.List())));
        app.MapGet("/health", () => TypedResults.Ok(new HealthResponse("ok")));
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Maps all SynapticLens REST endpoints (workspaces, templates, streams, receivers, analysis,
    /// library, certificates) onto <paramref name="app"/>.
    /// </summary>
    /// <remarks>
    /// Every route is mapped in the one <c>/api</c> group, because that group is what declares the refusal body
    /// each operation can answer with — see <see cref="RefusalResponses"/>. A route mapped beside it would be
    /// told it cannot fail.
    /// </remarks>
    public static void MapSynapticLens(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder api = app.MapGroup("/api").DeclaringRefusals();
        MapWorkspaces(api);
        MapTemplates(api);
        MapStreams(api);
        MapReceivers(api);
        MapAnalysis(api);
        MapLibrary(api);
        MapCertificates(api);
    }

    #endregion
}
