# SynapticLens — IHE HL7 Toolbox

_**This document states the current design, not the sequence of changes that produced it.** A new decision goes in
the section that owns its subject — Key Design Decisions for a choice and its rationale, the domain sections for
how a part works, Data Models for a shape. History is `git log`._

> Design document for SynapticLens. **Part 1** captures the design (problem, architecture, decisions, data models); **Part 2** describes the implementation (project layout, services, endpoints, per-domain design, test strategy). The codebase in this repo follows this document. See [README.md](../../README.md) for build/run instructions.

**SynapticLens** is an Electron desktop application with four complementary capabilities over HL7 v2.x message streams:
- **Simulator** — replays message streams *to* a configurable endpoint (TCP/UDP/HTTP, plain or encrypted) with high timing fidelity
- **Receiver** — receives inbound HL7 *from* an endpoint (TCP/UDP/HTTP, plain or encrypted), ACKs, displays live and/or writes to file
- **Analyzer** — inspects streams (imported files or captures) for IHE compliance, per-device tracking, and temporal gap analysis
- **Generator** — synthesizes conformant message sets from a spec, so a source can be produced rather than hand-authored

Simulator and Receiver are inverses, as are Analyzer and Generator (read vs. write). All four share a common HL7 foundation (`SynapticLens.Hl7.Core`) on top of a protocol-agnostic `SynapticLens.Core` transport + timing layer, and live in independent namespaces.

> **Shipped status:** Simulator, Receiver, Generator and Validator have workspace UIs. **The Validator is where a
> message set is examined, and analysis is now part of it** rather than a parked capability: the tab issues
> `POST /api/templates/{id}/validate` and `POST /api/analysis` together against the one target the operator
> picked, showing the per-message findings, the set-level rollup, and the devices behind them — where picking a
> device narrows the findings and the message strip to its traffic. There is no separate Analyzer tab and there is
> not meant to be one — the two were one computation at two zoom levels. `WorkspaceType.Analyzer` stays reserved
> and unused. **All three halves of `AnalysisResult` are now drawn** — compliance, devices, and the selected
> device's timing.

**Transport is pluggable** — TCP (MLLP-framed), UDP (datagram), and HTTP (body + response) are implementations behind a common transport abstraction, available to both Simulator and Receiver, plain or — over TCP and HTTP — encrypted (TLS/HTTPS) with certs from the OS store; UDP is plaintext only. **Role is decoupled from data direction**: for connection-oriented TCP either end can act as client (dials out) or server (listens), independent of whether it is sending (Simulator) or receiving (Receiver).

---

## Terms & Abbreviations

| Term | Meaning |
|---|---|
| **HL7 v2.x** | Health Level Seven version 2 — pipe-and-hat delimited healthcare messaging standard (the only version in scope) |
| **IHE** | Integrating the Healthcare Enterprise — profiles/constraints layered on HL7 for interoperability conformance |
| **MLLP** | Minimal Lower Layer Protocol — HL7's TCP framing: start block `0x0B`, end block `0x1C 0x0D` |
| **MSH** | Message Header segment. **MSH-3/4** = Sending Application/Facility; **MSH-7** = message datetime; **MSH-9** = message type; **MSH-10** = message control ID |
| **MSA** | Message Acknowledgment segment. **MSA-1** = ack code (**AA** accept / **AE** error / **AR** reject) |
| **Segment / Field / Component** | HL7 structure levels; addressed as `SEG.field[.component[.subcomponent]]` (e.g., `PV1-3`), 1-based |
| **ACK** | HL7 acknowledgment message returned to the sender for a received message |
| **ADT / ORM / ORU / MDM / QBP** | Common HL7 message types (admit-discharge-transfer, order, observation result, medical document, query-by-parameter) |
| **TLS / HTTPS / mTLS** | Encryption for TCP / HTTP respectively — UDP has none; **mTLS** = mutual TLS (client also presents a cert) |
| **X509Store** | Windows OS certificate store; certs referenced by **thumbprint**. The Windows source only — see `ICertificateSource` for the per-OS split |
| **Transport / Codec** | *Transport* = byte pipe (TCP/UDP/HTTP) in `Core`; *Codec* = HL7 framing + ACK over a transport in `Hl7.Core` |
| **Role vs Direction** | *Role* = Client (dials out) or Server (listens); *Direction* = send (Simulator) or receive (Receiver) — independent |
| **Stream** | A Simulator playback instance (a message set + schedule + transport) |
| **Template / Source** | An imported file or promoted capture in the shared source library; a Stream is instanced from one |
| **Capture** | Messages a Receiver has received; promotable into the source library for analysis/replay |
| **Workspace / Tab** | One user-spawned tab of a chosen type (Simulator/Receiver) with isolated state |
| **Worker** | `Hl7.Worker` subprocess that runs high-frequency streams with OS-level timer isolation |
| **Epoch** | Shared wall-clock t=0 captured at "Start All" so concurrent streams stay synchronized |

---

# Part 1 — Design Document

## 1. Problem Statement

Healthcare integration teams need a way to simulate realistic HL7 v2.x message traffic against a target endpoint (e.g., an integration engine, an EHR interface, or a custom C# listener — over TCP/UDP/HTTP) for testing, performance profiling, and regression validation. Real message captures from production systems contain accurate inter-message timing and clinical context, including aperiodic event-driven observations. Existing replay tools either lose the original timing fidelity, cannot handle multiple concurrent streams, or provide no validation against IHE/HL7 conformance rules.

Teams also need to **receive** HL7 traffic (acting as a test listener / capture endpoint for a system under test) and to **analyze** streams — whether imported files, replayed captures, or freshly received traffic — to confirm IHE compliance, understand per-device timing, and detect gaps or anomalies. And because a test set is not always available to begin with, they need to **generate** conformant traffic from a spec rather than hand-authoring `.hl7` files. Because all four rest on the same parsing/validation foundation, they ship as four domains within one application.

### Goals
**Simulator**
- Replay one or more HL7 v2.x streams to a configurable TCP endpoint with sub-5ms timing accuracy
- Support both periodic and aperiodic message sequences without special-casing
- Independently control each stream (start, pause, resume, stop, loop); synchronize via "Start All"
- Instantiate a stream template multiple times with per-instance field substitutions (e.g., different `PV1-3` per device/location)
- Send over TCP/UDP/HTTP; for TCP, act as client or server; encryption with certificates sourced from the OS certificate store

**Receiver**
- Receive inbound HL7 over TCP, UDP, or HTTP; plain or encrypted (TLS/HTTPS; server cert from OS store; optional mutual-TLS for TCP)
- For TCP, operate as **server** (listen for connections) or **client** (dial out to a source); accept multiple concurrent connections; de-frame into discrete messages; return ACKs
- Route received messages to sinks: live UI feed, a capture file, or both
- Feed captured messages into the Analyzer — retrospectively after capture, and (ideally) via periodic live snapshots during capture

**Transport (shared by Simulator + Receiver)**
- Pluggable protocols: **TCP** (MLLP-framed stream), **UDP** (one datagram = one message), **HTTP** (HL7 v2 in request body, ACK in response body)
- TCP role (client/server) is independent of data direction; UDP/HTTP use their natural role mapping
- Encryption per protocol: TLS (TCP), HTTPS (HTTP) — certs from the OS store. UDP is never encrypted, and a UDP endpoint configured as encrypted refuses to start

**Analyzer**
- Validate message conformance against HL7 v2 / IHE rules and produce a compliance report
- Track individual device streams when a capture contains messages from multiple senders (`MSH-3`/`MSH-4`)
- Analyze temporal gaps between messages per device — interval statistics and outlier detection
- Run over any message set: imported file, simulator template, or receiver capture

**Generator**
- Synthesize a message set from a `GenerationSpec` (message type, count, sending/receiving app + facility, patient identity and demographics, inter-message interval)
- Emit exactly the segments the validator requires for the type — generated output must validate clean under the standard it was generated for
- Space messages over time (MSH-7) and give each a unique control id (MSH-10), so a generated set is replayable by the Simulator and ACK-correlatable like real traffic
- Register output into the shared source library on the same path as an import, so nothing downstream can tell a generated source from a captured one
- Reject a message type it has no structure for, rather than emitting something non-conformant

**Shared**
- Validation/analysis are decoupled from transmission and reception (a correctness concern, not a timing one)
- Surface timing ambiguities and validation issues before replay begins, not during it

### Non-Goals
- HL7 v3 / CDA / FHIR support (out of scope)
- ~~Message generation or synthetic data creation~~ — **reversed**. Originally excluded on the assumption that real captures were always the input. In practice every test of the Simulator, and every conformance scenario, started by hand-authoring a `.hl7` file — which made the toolbox unable to produce its own test input. `Hl7.Generator` now synthesizes message sets from a spec (see §2, §4). Still a non-goal: *clinically realistic* synthetic data — the generator produces structurally conformant messages, not plausible patient stories
- Full clinical message processing / persistence to a clinical repository (the receiver is a test/capture endpoint, not an EHR)
- Multi-host / distributed deployment
- Long-term database of captures or analysis results (captures persist only to user-chosen files; analysis is per-session)

---

## 2. Architecture Overview

```mermaid
flowchart TB
    subgraph shell["Electron Shell — main process"]
        shellNote["Spawns SynapticLens.Api on startup · reads dynamic port from API stdout · kills API + Workers on exit"]
        subgraph renderer["Renderer — React / Vite"]
            rendererNote["REST via Axios to the C# API · real-time push via SignalR client"]
        end
    end

    subgraph api["SynapticLens.Api — .NET 10 / ASP.NET Core host (thin composition)"]
        core["SynapticLens.Core (protocol-agnostic)<br/>ITransportEndpoint / ITransportChannel · Tcp/Udp/Http · ICertificateSource · ScheduleExecutor"]
        hl7core["SynapticLens.Hl7.Core<br/>Parser · Encoder · Validator · Path · Codecs (Mllp/Datagram/Http) · AckParser · AckBuilder"]
        sim["Hl7.Simulator<br/>StreamManager · instances"]
        recv["Hl7.Receiver<br/>ReceiverManager · Endpoint · Sinks (UI/File) · capture buffer"]
        anz["Hl7.Analyzer<br/>DeviceTracker · GapAnalyzer · ComplianceReporter → AnalysisResult"]
        gen["Hl7.Generator<br/>GenerationSpec → Hl7MessageGenerator → ParsedMessage[]"]
        core --> hl7core
        hl7core --> sim
        hl7core --> recv
        hl7core --> anz
        hl7core --> gen
        sim -- codec over transport --> recv
        gen -- registers a source --> sim
    end

    worker["SynapticLens.Hl7.Worker — process<br/>ScheduleExecutor + codec"]
    sut["System Under Test<br/>(sends / receives HL7)"]

    renderer -- "HTTP + WebSocket (localhost)" --> api
    sim -. "stdin/stdout JSON" .-> worker
    worker -- "HL7 egress (TCP/UDP/HTTP)" --> sut
    sut -- "HL7 ingress (TCP/UDP/HTTP)" --> recv
```

**Key architectural principles**:
- `Core` is protocol-agnostic (in/outbound transport across TCP/UDP/HTTP, timing); `Hl7.Core` adds HL7 primitives on top; `Hl7.Simulator`, `Hl7.Receiver`, `Hl7.Analyzer`, and `Hl7.Generator` are independent siblings
- **Simulator and Receiver are inverses**: both bind an Hl7 codec to a Core `ITransportChannel`; the Simulator drives the codec's egress path (frame + send + parse ACK), the Receiver drives ingress (de-frame + parse + build ACK). Same transport + primitives, opposite direction
- **Analyzer and Generator are inverses**: the Analyzer reads a message set and reports on it; the Generator synthesizes one from a spec. Both sit over `Hl7.Core` and meet at the `ImportRegistry` — what the Generator writes, the Analyzer can read
- The `Api` host is a thin composition layer; domain logic lives in the libraries (keeps it testable and extractable)
- C# backend is the single source of truth for all state
- Each stream owns its own TCP connection — no cross-stream blocking
- A new protocol slots in as `SynapticLens.<Proto>.*` reusing Core unchanged
- High-frequency streams (< 200ms min interval) run in a `Worker` subprocess for OS-level timer isolation
- Receiver captures land in the same Api import registry the Analyzer consumes — no special path for captured-vs-imported messages
- The Electron renderer is purely a display and command layer — no replay/capture state held there

---

## 3. Data Flow

### Import + Validation Flow
```mermaid
flowchart TD
    a["User selects file"] --> b["POST /api/templates (file path + hl7.standard)"]
    b --> c["Hl7Parser.ParseFile() → ParsedMessage[]"]
    c --> d["new Hl7Validator(request.Standard).Validate() → ValidationResult[]"]
    d --> e["ImportRegistry stores templateId → ParsedMessage[] + ValidationResult[]"]
    e --> f["Response: templateId, messageCount, validationResults"]
    f --> g["UI renders SourceLibraryPanel row + ValidationPanel (shared across tabs)"]
    g --> h["User creates a stream instance from the template"]
    h --> i["POST /api/streams {templateId, name, substitutions[]}"]
    i --> j["FieldSubstitutor.Apply() → transformed ParsedMessage[]"]
    j --> k["StreamManager.CreateInstance() → StreamInstance"]
    k --> l["Response: streamId, descriptor, substitutionWarnings[]"]
    l --> m["UI renders the stream row in SimulatorWorkspace"]
```

Every path that produces a source validates against the caller's `hl7.standard` profile, defaulting to
`Hl7Standard.Default` (DEC over v2.6) when the request omits it: import and promote thread the selected profile the
same way the receiver and generator already do, so a library source's error/warning count reflects the user's
profile rather than always the default.

### Receive + Capture Flow (Receiver tab)
```mermaid
flowchart TD
    a["User configures a listener (port, transport, encrypted + server cert, sinks, validateOnReceive)"] --> b["POST /api/receivers → ReceiverManager opens an ITransportEndpoint (listen or dial per role)"]
    b --> c["On inbound connection (plain / TLS): per-connection read loop"]
    c --> d["Codec ingress extracts complete message(s) from the channel (buffers partial TCP reads)"]
    d --> e["Hl7Parser.Parse() → ParsedMessage (+ optional Hl7Validator)"]
    e --> f["AckBuilder builds ACK (MSA references inbound MSH-10) → sent back to client"]
    f --> g["Route to sinks"]
    g --> h["FileSink: append to capture file (rolling, bounded)"]
    g --> i["Capture buffer"]
    h --> j["Host batches → SignalR MessagesReceived"]
    i --> j
    j --> k["Live feed in ReceivedStreamView; capture buffer keeps the newest CaptureCapacity"]
```

### Generation Flow — synthesize a source instead of importing one
```mermaid
flowchart TD
    a["Caller supplies a GenerationSpec (message type, count, sending/receiving app + facility, patient, interval)"] --> b["POST /api/generate {spec, name}"]
    b --> c["Hl7MessageStructures.RequiredSegments(msgType) → the segments this type must carry"]
    c --> d["Build MSH + each required segment; unique MSH-10 per message; MSH-7 advanced by IntervalMs"]
    d --> e["Hl7Encoder.Encode() → wire text (reuses the MSH field-separator handling)"]
    e --> f["Hl7Parser.ParseFile() → ParsedMessage[] — identical in shape to an imported file"]
    f --> g["Hl7Validator.Validate() under the spec's Hl7Standard"]
    g --> h["ImportRegistry.Add + StreamManager.RegisterTemplate (same id)"]
    h --> i["Response: templateId, messageCount, validationResults — the import endpoint's response shape"]
    i -.-> note["Unknown message type → 400, rather than emitting a message the validator would reject"]
```

### Analysis Flow (over import OR capture — the Validator tab's second call)
```mermaid
flowchart TD
    a["Caller picks a source: imported template, or a receiver capture (promoted to the registry)"] --> b["POST /api/analysis {sourceId, standard}"]
    b --> c["DeviceTracker.Group() → DeviceTimeline[] (by MSH-3 / MSH-4)"]
    c --> d["GapAnalyzer.Analyze() → per-device GapReport"]
    d --> e["ComplianceReporter.Report(messages, standard) → ComplianceSummary (new Hl7Validator(standard) per call)"]
    e --> f["AnalysisResult (full result in response — synchronous, no streaming)"]
    f -.-> note["The Validator renders all three: ComplianceSummary as its rollup, DeviceTimeline as its device panel, and the selected device's GapReport as its timing panel"]
```

**The conformance target rides on `AnalysisOptions`, not on the constructor.** It used to be neither: the endpoint
called `Analyze(entry.Messages)` and `ComplianceReporter` defaulted to `new Hl7Validator()`, so analysis measured
compliance against v2.6 + ITI whatever the caller meant — a DEC capture's `ViolationsByRule` was computed against
the wrong profile, silently, and nothing said so. The fix is a shape rather than a value: `StreamAnalyzer` and
`ComplianceReporter` are **DI singletons**, so a validator chosen at construction is one answer for every caller
for the process lifetime, while the question is per request — the same capture is asked about under DEC by one
operator and under base v2.5 by the next. `AnalysisOptions.Standard` is where a per-request fact belongs; the
injected `_validator` field is gone, being a seam nothing used and the wrong shape for what it held. Two tests hold
it: one set analysed under two targets must yield **different** `ViolationsByRule`, asserted at the reporter and
again through the endpoint.

**Why the Validator issues two calls.** `/validate` answers "what is wrong with each message" and `/analysis`
answers "how does the set fare", and both run `Hl7Validator` over the set — a genuine second pass, accepted
knowingly. Pass/fail and per-rule counts are derivable client-side from the findings (a `ValidationResult` carries
its index, severity and rule), but **message type and sending device are not on a finding at all**, so the
breakdowns that make the rollup worth showing can only come from the analyser. The two calls are cheap even over
a thousand-message set, and they are issued concurrently, so the wall-clock is the slower of the two.
Consolidating them would buy that back at the price of one endpoint answering two questions.

> **Decided against — Live Analysis.** An earlier design ran the analyzer periodically over a growing receiver
> capture buffer (a `LiveAnalyzer` timer pushing `LiveAnalysisUpdated` snapshots). It was removed, and as of
> 2026-08-02 it is **not coming back** — a decision rather than a backlog item, because the question was
> re-examined once analysis had a UI and the answer changed.
>
> **It would add no information.** Both halves of what it promised already exist by other means:
> - *Per-message conformance, live:* `ReceiverOptions.ValidateOnReceive` validates every message as it arrives and
>   downgrades the acknowledgement to `AE`, so a non-conforming message is reported **to the sender** in real
>   time — a stronger channel than any panel.
> - *Set-level analysis of a capture in progress:* `ReceiverManager.Promote` is a lock-protected `Snapshot()` with
>   **no stopped-state requirement**, and the Receiver's "Save as source" control is not gated on receiver state.
>   An operator can promote a running capture at any moment and get the whole Validator over everything received
>   so far — rollup, devices, timing, findings.
>
> What remains is only *automatic* re-running, and it is not free. A periodic full re-analysis is O(n) per tick
> in what the capture holds, and `CaptureBufferSink` holds up to `CaptureCapacity` — 50,000 by default — so the
> cost is bounded but not small: at the measured ~13–21 ms per 1000 messages, a full capture is most of a second
> per tick per receiver, for as long as the receiver runs. And because each promote mints a **new** source-library
> entry, a per-tick equivalent would need a different path entirely — so this would be new surface, not a revival
> of the deleted code.
>
> **What would reopen it:** an operator asking for auto-refresh during a long soak — a real complaint, not a
> hunch. The bound on the capture makes the cost predictable; it does not make it cheap. The original shape
> ("periodic re-run over the growing buffer, results lag by ≤ one interval") is recorded here for that case, and
> it would land in the Validator, which is where analysis is rendered, not in a workspace of its own.

### Schedule Build Flow
```mermaid
flowchart TD
    a["User configures ReplayOptions (timing mode, speed, gap cap, loop count)"] --> b["POST /api/streams/{id}/schedule"]
    b --> c["Hl7ScheduleBuilder.Build(messages, options)  [Hl7.Simulator]"]
    c --> d["Compute SendSlot[] with OffsetMs + payload bytes (HL7 MSH-7 deltas)"]
    d --> e["Detect / cap outlier gaps"]
    e --> f["Compute WrapGapMs from last message Duration"]
    f --> g["Collect TimingWarning[]"]
    g --> h["StreamInstance.Schedule = frozen Core.SendSchedule"]
    h --> i["Response: cycleDurationMs, maxGapMs, cappedCount, warnings[]"]
    i --> j["UI shows schedule summary; blocks Start if warnings are unresolved errors"]
```

**Repointing an existing stream** (`POST /api/streams/{id}/source`) re-enters this flow rather than paralleling
it. A stream holds the *substituted* messages and a schedule precomputed from them, so changing the source
re-applies substitutions and rebuilds the schedule — **from the `ReplayOptions` the stream was already scheduled
with**, which `StreamInstance.Replay` now stores. That is what keeps the operator's edit to picking a source
instead of restating the timing; `LoopCount` became a projection of those options rather than a second copy.

Two consequences are deliberate. A source that suits the stored timing poorly (a single-message set under
timestamp-delta replay has no gaps to derive) yields a schedule with blocking warnings, which `SetSchedule`
already turns into `StreamStatus.Error` — the state it would have reached had it been scheduled that way to begin
with, so no rollback machinery is invented. And the repoint is **refused while the stream is live**: `ReviewAck`
correlates each acknowledgement against `Messages[SourceIndex]`, so exchanging the set mid-run would check
acknowledgements against messages that were never sent, reporting conformance failures that are artefacts of the
edit with nothing failing to say so.

### Replay Flow
```mermaid
flowchart TD
    a["User clicks Start (or Start All)"] --> b["POST /api/streams/{id}/start  (or /api/streams/start-all)"]
    b --> c["StreamManager: Client role runs on the shared epoch; Server role binds, reports Listening,
and takes its epoch when a peer connects"]
    c --> d["Core.ScheduleExecutor.Start(epoch)  [per StreamRunner, on its own task/thread]"]
    d --> e["Walk SendSlot[] in order"]
    e --> f["absoluteFireTime = epoch + slot.OffsetMs (speed already baked into offsets)"]
    f --> g["Await until absoluteFireTime (Stopwatch drift correction)"]
    g --> h["IMessageChannel.SendAsync(slot.Payload)  [Hl7 codec over transport channel]"]
    h --> i["SignalR push: StreamProgress"]
    i --> j{"More slots?"}
    j -- yes --> e
    j -- "no — looping" --> k["Increment loopNumber; continue"]
    k --> e
    j -- "no — LoopCount reached" --> l["SignalR push StreamComplete"]
    l --> m["SignalR events streamed to renderer"]
```

(The per-send wire mechanics — framing, transport send, ACK parse — are covered in the codec designs under "HL7 Layer Design".)

---

## 4. Key Design Decisions

| Decision | Choice | Rationale |
|---|---|---|
| Backend language | C# / .NET 10 | Type-safe, strong async/await, good socket control; consuming code is also C# |
| Multi-project solution | Core + Hl7.Core + Hl7.Simulator + Hl7.Receiver + Hl7.Analyzer + Hl7.Generator + Hl7.Worker + Api | Protocol-agnostic Core under HL7-specific libs; Simulator/Receiver/Analyzer/Generator decoupled siblings; thin Api host |
| Protocol-prefixed namespaces | `SynapticLens.Hl7.*` over `SynapticLens.Core` | Clear separation so a future protocol (DICOM/FHIR) slots in as `SynapticLens.<Proto>.*` reusing Core |
| Receiver as third domain | Yes, separate namespace | Inverse of Simulator; reuses Core transport + Hl7 framing primitives; test/capture endpoint, not an EHR |
| **Simulator ⇄ Receiver parity** | Shared building blocks; lock-step features | Anything not direction-specific lives in `Core`/`Hl7.Core`/shared UI and is consumed by both — so a capability added to one is structurally available to the other (see Parity section) |
| Pluggable transport | `ITransportEndpoint`/`ITransportChannel` with Tcp/Udp/Http impls | Simulator & Receiver are transport-agnostic; new protocols add one Core impl + one Hl7 codec |
| A unit's UCUM spelling is data, not a computation | `MdcTerm.Ucum`, imported from RTMMS's `UOM_UCUM` column beside the `UOM_MDC` it runs parallel to; read by `MDC-UcumUnitMismatch` | OBX-6 routinely states a unit twice — the MDC triplet in components 1-3, UCUM as the alternate in 4-6 — and until this was imported the second half went unread, so a message contradicting itself about its own units passed silently. **The nomenclature is the source rather than a UCUM engine**: the check is "is this how RTMMS spells that unit", which is a set membership, and no conversion or expression parsing is needed to answer it. Converting *between* units is a different job and needs a real UCUM engine — `UcumUnits.TryConvert`, which `MetricReporter` calls — so the two never share code. **A set per unit, not a string** — 111 of the 443 units carry several spellings (`{beat}/min`, `{beats}/min`, `1/min`, `/min`) and all are correct, so anything reading this accepts any member. Compared **ordinally**, because UCUM is case-sensitive by specification and RTMMS itself publishes both `mL` and `ml` for the millilitre; a case-insensitive set would fold two published spellings into one. The pairing is positional — entry *i* of one column names entry *i* of the other, in all 17,286 pairs — so a row whose columns disagree in length is skipped whole rather than zipped as far as the shorter, and RTMMS's `◊` placeholder for "no UCUM spelling" is dropped the way the literal `0` is dropped from the body sites |
| A listener reports where it bound, and that it is ready | `ITransportEndpoint.ListeningPort`, a `Task<int>` completed once the listener is accepting | Two facts at once because they are the same moment, and both were being guessed at. **Where**: configuring `Port = 0` lets the operating system assign at the real bind — the only way to take a port without racing whoever takes the next, since any "find a free port" helper must release it before the caller can use it. **That it is ready**: a caller can await binding instead of sleeping a fixed time and hoping, which is what `UdpDatagramRoundtrip` was doing when it timed out 1 run in 30 under load. It **faults** on a failed bind and **cancels** on disposal, so a waiter is never stranded on a listener that will not arrive and a missing URL-ACL reads as a missing URL-ACL rather than as somebody else's timeout. It never completes in Client role: a client binds nothing, and reporting the configured port would state a fact that is not true. **All three transports now assign**: HTTP was the exception while it ran on `HttpListener`, which takes a concrete port in its prefix and has no assigned-port form; on Kestrel it binds 0 and reports back like the others **The race is argued, not observed, and a Windows run cannot show it.** Measured on 2026-07-26 on Windows: 1800 concurrent free-port allocations across six processes collided zero times, because Windows does not hand out an ephemeral port it has just released. So a free-port helper that passes locally is no evidence that it is safe, and the guard test is what keeps the pattern out. |
| A disposed endpoint leaves nothing bound | `ListenAsync` binds into a **local**, then publishes it under a `Lock` guarded by a `_disposed` flag; `DisposeAsync` takes the field and empties it under that same lock. All three transports | Every transport used to acquire first and publish afterwards — TCP assigning `_listeners` after `StartListeners` returned, HTTP assigning `_host` before Kestrel had bound anything, UDP holding no reference to its socket at all — so a dispose landing inside that window read the empty field it was given, stopped nothing, and left a live socket with no reference to it. Reachable rather than theoretical: `ReceiverEndpoint.StartAsync` fires the listen and then awaits `ListeningPort` with a `BindTimeout`, so a `StopAsync` overlapping a slow bind runs precisely this. **A lock alone would not have fixed it** — it orders the two calls but still lets the dispose finish first and the bind publish into an endpoint that is already gone; the flag is what makes whichever caller loses the race responsible for closing what it opened. **The check sits after the bind rather than before it**, so an endpoint disposed earlier and one disposed mid-bind take a single path — and it is the path a deterministic test can drive, since a pre-bind fast path would take that test *off* the undo branch the real race enters. Binding stays outside the critical section, so the lock only ever covers a field swap. **UDP is the one where "who owns the socket" had no obvious answer**, and it is worth stating because the shape recurs: TCP and HTTP have two kinds of socket — the listener the transport owns, and the per-connection sockets its channels own — while UDP has one doing both jobs. It stays the `UdpChannel`'s to read, write and close on the ordinary path; the transport holds a reference for disposal alone, the single purpose `_listeners` and `_host` serve. Closing it faults the channel's receive pump, which its reader reports as end of stream, so the listen unwinds through its own exit rather than being torn down from underneath one — which is why nothing above the transport had to change |
| Each domain surfaces the bound port, and they need different machinery to do it | Receiver: `StartAsync` awaits the bind, `ReceiverDescriptor.Port` reports the port *in effect*. Simulator: `StreamDescriptor.BoundPort` + a `StreamListening` event | The capability is shared (it lives in Core), but *surfacing* it is not symmetric, and the asymmetry is in the domains rather than in taste. **Receiver**: a receiver has no user-given name, so `protocol/role :port` is its identity in the UI — two receivers on port 0 would be indistinguishable. Its `Port` field already existed and merely echoed the configuration, so it now reports the bound value while running and the configured one otherwise; the configured value stays available on `Transport`, so no second field and no frontend change. Awaiting the bind also means `POST /api/receivers` answers with a port that exists, and a failed bind is reported *by the start* rather than as a `Listening` state that flips to `Error`. **Simulator**: a new field and its own `StreamListening` event, raised the moment the socket binds. That event was originally a workaround — `AcquireChannelAsync` did not return until a peer connected, so nothing published on return arrived in time, and the peer needed the port in order to connect at all. **That blocking start is fixed**: a Server-role start now returns on bind in the `Listening` state, mirroring the Receiver. The event stays because `StartAllAsync` answers with no per-stream response, so it remains the only signal there. Client role waits for neither, in both domains: a client binds nothing and its `ListeningPort` never completes, so awaiting it would hang forever |
| A stop reports the stop, a second start does nothing, and a pause cannot strand a run — in both directions | Receiver: a start interrupted by its own cancellation writes no status at all, and `StopAsync` unpublishes the run *before* writing `Stopped`, under a `Lock` that every lifecycle write takes; a start claims a started flag, builds its endpoint and publishes its run inside that lock, and a start finding the flag set does nothing. Simulator: `StreamInstance` holds the listening endpoint and the token holding its accepted channels open, releases both in `StopAsync`, and promotes `Listening` to `Stopped` alongside `Running` and `Paused`; its status is written only through a setter taking the lock its failure is recorded under, and a pause or resume tests, writes and tells the runnable inside it. `ScheduleExecutor`: state, pause gate and paused time are one immutable phase, replaced by compare-exchange | A start and the stop that interrupts it are two threads writing one status field, so ordering them by which finished last makes the same user action report differently run to run. **The Receiver's half is a cancellation question.** `ListeningPort` is cancelled by the run's token *and* by disposal, so a stop reaches the start's `await` two ways, and treating either as a fault reports `Error` for a receiver that did exactly what was asked. Taking the run before writing is what makes "no longer the published run" mean "your result is stale", and cancelling it is what ends the wait; the lock then only has to stop the two from reading and writing across each other. A `TimeoutException` or a faulted bind still reports `Error`, because neither is a cancellation — which is what keeps the filter from swallowing the failure the start exists to answer with. Each write checks that **its own run is still the published one** rather than consulting a field a restart replaces, since a loop from a superseded run unwinding late would otherwise report the old run's failure over the new run's state. And "a start happened" is what having an endpoint says rather than what the status says: a stop landing inside a *first* start finds the status still `Idle`, which is the case a status-based guard declines to report at all. **The Simulator's half is an ownership question and a cancellation question, in that order — and one mechanism serves both roles.** A Server-role stream waiting for a peer holds a bound socket and no runnable, so a stop has nothing to stop, and saying `Stopped` while still bound trades a status that is unhelpful for one that is untrue. The endpoint and its hold token move to the instance *before* the bind — or the dial — is awaited rather than once it succeeds, so a stop landing inside that await finds an instance already holding what it must release. **Whatever was already held is released as the new endpoint arrives**, for the reason a superseded runnable is stopped: two starts reach that hand-over with no stop between them, since neither a dialling stream (still `Scheduled`) nor a finished one (`Complete`) is a state Start refuses, and an endpoint the instance stops pointing at is one nothing can ever close. **Making a start refuse or do nothing while a dial is in flight is the reachable alternative, and the weaker fix here**, although `code-review.md` asks for an idempotent start and the Receiver's start is one. Keyed on the dial, it refuses a restart the operator asked for and still misses the `Complete` route. Keyed on a held endpoint, as the Receiver's is, it closes that route only by making the restart of a finished replay a silent no-op. Releasing what the new endpoint replaces refuses nothing. **Taking and giving up that endpoint are serialized under a `SemaphoreSlim`**, which the hand-over is what makes necessary: the fields are read, awaited on and nulled across several awaits, and there are now three callers rather than two — a stop, a disposal, and a start superseding another — so interleaving leaves one reading what another has already cleared, or installing an endpoint moments after the stop that should have taken it. A semaphore rather than a `Lock` because the section awaits a cancellation and a dispose, which a `Lock` cannot span; it is not reentrant, so the release the hand-over performs is the ungated inner form. **That same hold token is what the bind wait takes**, and the cheaper-looking alternative is worth naming because it works: all three transports cancel `ListeningPort` on disposal, so letting the stop's disposal end the wait would function — and would leave the Simulator answering its own caller out of a contract belonging to whichever transport it was handed. The token is read **once**, when the source is constructed, because the release cancels and then *disposes* it and `Token` throws after that: reading it at the wait trades the quiet return for an `ObjectDisposedException`. The start then **absorbs** that cancellation and returns, releasing nothing — every route to it runs through the instance's own release, so the stop is already tearing down on its own thread, and a second caller entering a teardown written to be idempotent for a *sequential* second caller reads a field the winner has just nulled. A faulted bind and a `TimeoutException` still report and rethrow, which is what keeps the filter from swallowing the failure the start exists to answer with. **The bind timeout is a constructor parameter on both sides, defaulting to 30 seconds**, and that is what makes the branch behind it reachable in a test: 30s is long enough that no real bind meets it, so a test that waits it out is not one anybody runs, and the branch was consequently the last on this lifecycle that nothing pinned. A parameter rather than an internal seam because the convention allows `InternalsVisibleTo` only for a branch **no** public entry point can reach — this one is reachable and merely expensive, which is the case that convention excludes, and "awkward to set up" is a design answer rather than a visibility one. It is also a real property of an endpoint rather than a test affordance: how long to wait before calling a bind failed is a default, not a law. Tests pass `TimeSpan.Zero`, which removes the timing from the assertion entirely. **A second guard sits underneath, and it is the compiler**: the timeout is read from a field, so dropping the argument from the wait leaves that field unread and `IDE0052` fails the build before any test runs. **The dial is the same shape and by far the wider window.** A bind to a free port is near-instant, while `TcpTransport.OpenAsync` answers a refused connection only after five backoff delays: a start against a closed loopback port holds for **the whole backoff** and then answers 500, where a stop landing inside it ends the start at once. The dial differs from the bind in one way only — its cancellation leaves no *channel* rather than no port, so the start has a second thing to do beyond saying nothing, which is to run nothing. A dial that genuinely fails still reports and rethrows, as a failed bind does. **And `Stopped` is what a released endpoint says rather than what the status says**: a stop landing inside a *first* bind or dial never reached `Listening` or `Running`, so testing the status alone reports the stopped stream as `Scheduled` — the Receiver's `Idle` problem in the Simulator's vocabulary. `Complete` and `Error` are excluded from that promotion, since overwriting `Complete` would claim the operator cut short a stream that had in fact delivered every message. The port goes back with the socket for the same reason: a stopped stream still publishing a `BoundPort` names a listener that no longer exists, to the one reader who would dial it. The two halves therefore **report the same thing and now reach it the same way**, having started asymmetric: the Receiver has always owned and disposed its endpoint, so only its wording was ever wrong; the Simulator's endpoint was a local of the method that opened it, in either role. **The same rule reaches one layer down, into `ScheduleExecutor`**: a cancelled run is `Stopped` and never `Complete`, because the two states make a claim about *delivery* — Complete says every message went, Stopped says the operator cut it short. Its replay loop can end by its own condition observing the token rather than by an `await` throwing, which is the one exit that reaches the completion path, so the loop is followed by an explicit `ThrowIfCancellationRequested`. The distinction is only reachable for a finite replay at all: a **continuous** stream (`LoopCount = 0`, and the form's default) has no last loop, so `Stopped` is its only end — which is exactly why announcing `Complete` there was a claim about a schedule that had no end to reach. **Start against start is the same race with the endpoint as the field**, and the Receiver closes it as the transports' `TryPublish` closes bind against dispose: a start that tests the endpoint and then assigns it lets two starts — a double click — both find none, both build one, and leave the first overwritten and never disposed. **The flag is set before the factory runs**, which is what a start landing during construction finds; and it is a flag rather than the run, because a failed run is still held (its endpoint has to be given back) yet must not stop a start, while a run being stopped is no longer held yet keeps its claim until its port is free. The status cannot stand in for it either: a start from `Error` reads `Error` until its bind answers, so a second start deciding from the status would replace the first one's new run. A stop that finds a start published while it was letting a *failed* run go leaves that start's status alone. **Pause against resume is the executor's version.** With the state and the gate held apart, a resume landing between a pause's state write and its gate swap completes the gate being replaced, and the run waits on a fresh one nothing will complete while reading `Running`. As one phase, a paused phase's gate is completed by whichever resume replaced it, so it is always the gate the run waits on, and the paused total moves in the same exchange. **A lock around the fields is the reachable alternative, and correct**; the exchange is preferred because the run reads the phase on every turn of its wait loop, and because only a lock-free exchange lets a test land a pause or a resume inside another deterministically — from inside the clock read each makes — where a reentrant lock lets the call straight through. One layer up, `StreamInstance` writes the status before it tells the runnable, so a run finishing as a pause lands reports `Complete` after the pause's `Paused`, where the reverse leaves a finished stream reading live |
| Host = name or IP | `TransportOptions.Host` is a free-form string, DNS-resolved when a Client endpoint opens | A Client target accepts either a host name or an IP across all three transports (the socket/URL APIs resolve names); the connection form takes either for TCP/UDP/HTTP |
| A listener binds loopback unless told otherwise, and all three transports read `Host` the same way | `Net/ServerBinding.cs` maps `Host` → scope once; `TcpTransport`, `UdpTransport` and `HttpTransport` each express that scope in their own stack's API | `Host` used to mean something in one transport and nothing in two: HTTP read it and defaulted to loopback, while TCP bound `IPAddress.Any` and UDP bound every interface, both unconditionally — so a receiver's reach depended on which protocol it happened to speak, and a TCP or UDP one was on the LAN with no way to narrow it. Loopback is the default because a receiver should not be reachable from the network until someone says so; `+`/`*` is the existing HTTP spelling for opting out, kept rather than replaced. **An unrecognised host throws** instead of falling back to loopback as HTTP used to: a typo'd address that binds somewhere else is a receiver that looks healthy and that no device can reach, and there is no channel down here to report a fallback on. **A shared decision rather than three that agree today** — three implementations that agreed was the state this replaced. Nothing is released, so the behaviour change was taken outright rather than staged |
| Loopback means both `127.0.0.1` and `::1`, and TCP pays a second socket for it | `TcpTransport.StartListeners` binds a companion IPv6 listener on the port the primary was given; Kestrel's `ListenLocalhost` already did this for HTTP | Measured, not assumed, and the measurement reversed the plan: dialling `localhost` against an IPv4-only listener costs **2044 ms per connection** against 0.2 ms by address, because Windows resolves `::1` first and waits for it to fail. The same figure was already recorded for `HttpClient`; it was assumed not to transfer to a raw `TcpClient`, and it transfers exactly. **A dual-mode socket is not the shortcut it looks like**: one bound to `::1` refuses IPv4 outright (measured — `SocketException` after 2033 ms), so `DualMode` earns its place only on the wildcard bind, where the socket is bound to an unspecified address. The companion is **best effort** — IPv6 off, or that port already taken on `::1`, leaves the IPv4 listener standing — because what is lost is the latency, never the reach. **Two places keep IPv4 loopback alone**: HTTP on `Port = 0`, where two sockets asking the OS to choose get two numbers and only one can be reported, and UDP, where it costs nothing since `UdpClient.Connect("localhost", …)` resolves to the IPv4 address (measured) |
| Role ≠ direction | `TransportRole` (Client/Server) separate from send/receive | TCP either end can listen or dial out, independent of who sends — matches real test topologies |
| Per-transport codecs | `MllpCodec`/`DatagramCodec`/`HttpCodec` in Hl7.Core | Framing & ACK semantics differ by protocol; isolates them behind one egress/ingress abstraction |
| HTTP's message bound lives in the channel, MLLP's in the codec, and the bound itself in one constant | `Core/Net/TransportLimits.MaxMessageBytes` (16 MiB) is read by `MllpFrameReader` and by `HttpTransport`, which hands it to Kestrel's `MaxRequestBodySize` and to `HttpContent.LoadIntoBufferAsync`; `HttpCodec` reads until a read returns 0 and counts nothing | A TCP stream has no end the codec can see, so MLLP's framing counts bytes to refuse a frame that never closes. An HTTP exchange knows where its body ends, so the channel asks its framework to enforce the limit, which is what the library-first rule asks for over hand-counting bytes. The constant is in Core because both layers read it and Core cannot reference `Hl7.Core`. The response side uses `LoadIntoBufferAsync` rather than `MaxResponseContentBufferSize`, because that setting's exception also covers oversized headers and would name them as a body. A refusal is the named `MessageTooLarge`: the Server role answers 413 and the Client role fails the send. **A codec that treats one read as the whole body is the reachable alternative and is wrong**: a body larger than the buffer is parsed, acknowledged and captured as a fragment with no error anywhere |
| Captures = imports | Receiver captures land in the Api import registry | Analyzer/Simulator consume captured messages via the exact same path as imported files |
| The landing page renders sections it does not understand, and an item names its own actions | `workspace/landingSections.ts` defines `LandingSection`/`RecentItem`, where `openIn` lists the workspace types that can open the item; `workspace/recentSources.ts` is the single HL7 provider and `App.tsx` composes it; `Landing.tsx` imports neither | Two objections drove this and one mechanism answers both. **"The recent files are not clear in what this opens — it could be anything"**: a row showing only a filename does not say whether clicking replays it or checks it, so the item declares its actions and the row renders one labelled control each. **"This further pushes us into a single domain area — if I had FHIR later this needs a sizeable rework"**: because the item names its own types, the page never learns what `.hl7` is, what a message set is, or which workspace suits one. A second protocol adds a provider beside `recentSources`; `Landing` does not change. The same registry shape as `WORKSPACE_TYPES` and the same composition role as `WorkspaceHost`'s `COMPONENTS` map. Two details are load-bearing and easy to undo: the two-column layout is conditional on a section **actually arriving** — a provider can decline (no library folder set), and reserving a column for a panel that never came left the cards in 57% of the width, measured — and a provider's failure is a state (`error: true`), never an empty list, because an unreadable store and an empty one are different facts. An item's `detail` is keys and params that the page translates and joins, never finished text: a provider is a `.ts` module, where English is out of reach of both i18n gates and of the pseudo-locale. `Landing.test.tsx` drives a **fake** provider deliberately: pointing it at the real one would let the page re-acquire HL7 knowledge and still pass, and `recentSources.test.ts` exists because that fake leaves the real provider untested — reverting its catch to report an empty list passed all 334 renderer tests until that file was written |
| A workspace can open already pointed at a source, and that pointer is not persisted | `open(type, initialSourceId?)` puts it on the tab, `WorkspaceHost` passes `WorkspaceProps`, `SourceLibraryPanel`'s `autoSelectId` resolves it once the list loads | Landing's row actions have to be real: before this, `open(type)` created an empty workspace and `WorkspaceHost` passed no props, so "Replay" would have been a label on nothing. The resolution lives in the shared panel rather than in each workspace because that is where the list already is; per-workspace lookup would mean a second fetch of the same data per caller. **Not persisted, deliberately**: `session.json` stores `{type, displayName}` and `ImportRegistry` is in-memory, so an id restored from a previous run names a source the backend no longer has — a tab claiming a source it cannot load is worse than one with none, which is the same reasoning that already keeps stream and receiver state out of a restored session |
| An all-zero `GapReport` is ambiguous, so absence is read from the message count | `TimingPanel` shows "not enough messages" when `DeviceTimeline.MessageCount < 2` and otherwise renders the numbers; `MessagesSharingATimestampAreIndistinguishableFromNoDataAtAll` pins the collision | `GapReport.Empty` is what a device with fewer than two messages gets — and **exactly** what a device whose messages share a timestamp measures, every gap really being 0 ms. MSH-7 is second-precision, so anything sending faster than 1/s produces it routinely. Both readings are correct, so the report cannot distinguish them and a consumer that tries reports a real measurement as an absence — planting `meanMs === 0` as the test showed a five-message burst as having no data. A sentinel a real measurement can also produce is not a sentinel |
| A message index means position in the source, everywhere | `entry.Messages[i].Index == i` holds for every registered source; `SourceMessageIndexTests` (Api) pins it for the import and generate paths and asserts end to end that the indices `/api/analysis` reports are the ones `GET /messages/{index}` takes, and `CaptureBufferIndexTests` (Receiver) pins the promoted-capture path | Two things called "index" meet at the source library and were never checked against each other. `GET /api/templates/{id}/messages/{index}` resolves **positionally**, while `DeviceTimeline.MessageIndices` and `ValidationResult.MessageIndex` both carry a message's own `ParsedMessage.Index`. They agree only because three producers independently number densely from zero — `Hl7Parser.ParseFile` for imports, the same parser by way of `Hl7MessageGenerator.Generate`, and `CaptureBufferSink.Snapshot`'s `m with { Index = i }` re-index for captures — and **nothing re-establishes it centrally**, since `ImportRegistry.Add` stores the list untouched. Worth pinning because the failure is silent and plausible rather than loud: an off-by-one opens a real message that is the wrong one, so a device row leads confidently into somebody else's traffic with no count wrong and nothing thrown. The findings→viewer link already depended on this before the device view made it visible |
| The Validator is the one place a set is examined | The Validator tab issues `/validate` **and** `/analysis` on one click, against the one target its `StandardPicker` holds; no separate Analyzer tab, and `WorkspaceType.Analyzer` stays reserved | `ComplianceReporter`'s own summary says it "aggregates `Hl7Validator` output" — `ComplianceSummary` *is* the findings the Validator already lists, rolled up. Two tabs would show one computation at two zoom levels with no way to move between them, and the operator would have to know which zoom level lives where. The rollup deliberately leads with `ByMessageType` and `NonCompliantDevices`, which need the message type and sending device that a finding does not carry — pass/fail and per-rule counts are derivable client-side from `/validate` alone, so a view built on those would have made the target fix decorative rather than load-bearing. **The rollup's wording avoids "N errors" on purpose**: the findings panel owns that phrase and the Generator→Validator smoke pair locates the verdict by matching `/^0 errors?$/`, so repeating it matches twice and fails the pair on Playwright strict mode. Confirmed by planting exactly that, not reasoned about. Counting *messages* rather than *errors* is the more honest label anyway |
| Live analysis | ~~Periodic re-run over growing buffer~~ — **removed, and decided against** | Shipped, then pulled with the Analyzer tab; the backend `LiveAnalyzer` and its event are gone. Re-examined 2026-08-02 once analysis had a UI, and closed rather than left open: it would add **no information**. `ValidateOnReceive` already answers per-message conformance live *and* tells the sender by downgrading the ACK to `AE`; `Promote` is a snapshot with no stopped-state requirement, so a running capture can be analysed in full at any moment. Only the auto-refresh would be new, and `CaptureBufferSink` is unbounded, making a periodic full re-run O(n) per tick with n growing forever. See the decision note in §3 for what would reopen it |
| Analyzer in same app | Yes, separate namespace | Reuses Hl7.Core parser/validator; natural receive/import→analyze→simulate workflow. Its compliance half is surfaced by the Validator tab; the device and timing halves stay API-only for now |
| Analyzer execution | Synchronous, in-process | Read-only and fast; no need for Worker subprocess or SignalR streaming |
| Generator as fourth domain | Yes, separate namespace | Write counterpart to the Analyzer's read; removes the need to hand-author `.hl7` files to drive the Simulator |
| Generated = imported | Generator output goes through `Hl7Encoder` → `Hl7Parser` → `ImportRegistry` | Round-tripping through the real encoder/parser means a generated source is byte-for-byte the same kind of thing as an imported file — the Simulator needs no special case, and the encoder's MSH quirks aren't reimplemented |
| One message-structure map | `Hl7MessageStructures` in `Hl7.Core`, read by **both** validator and generator | The generator must emit exactly what the validator requires; two copies would drift. Kept as data (not `const`) — this is the seam profile-scoped structures will build on |
| Body sites come from the column RTMMS already resolved, and an ambiguous reference id resolves to nothing | `bodySites` in the term set is read from `BodySiteCF_CODE10s`, with `BodySiteRefIDs` resolved only to cross-check it and the disagreement count reported in the provenance file; `lib/mdc-resolution.mjs` treats a reference id naming several terms as unresolvable | The backlog framed this as choosing between a 424-term column and a 158-term one. **Neither figure was what it looked like**: of the 425 non-empty `BodySiteRefIDs` cells, **266 contain only the literal `0`** — a placeholder — so exactly **158 terms name a real site**, and they are the same terms `BodySiteCF_CODE10s` covers. The two columns describe one set, one of them pre-resolved, and the choice evaporates. Reading `0` as data would have given those 266 terms a site list of `[0]`, which no real site is in, so every site they carry would be reported. **The reference-id map is not injective** — 4,033 of 51,406 ids name more than one term — which is what makes the resolved column the one to trust: all 15 rows where the two disagree are that artefact, `MDC_HEAD_EAR_L` resolving to 460041 or 460273 by workbook row order. The same map already resolved *units*, so 14 terms carried unit codes decided by row order; an ambiguous id now fails to resolve and the importer's existing omit-rather-than-partial rule drops those lists, trading 14 metrics' unit checking for never checking against the wrong term's units. Picking a winner — lowest code, first seen — was rejected as a rule the nomenclature does not state, applied exactly where it cannot be checked. **The field is OBX-20 on the publisher's authority**: the imported PCD profiles name position 20 "Observation Site" as a `CWE`, which is the artefact this work needed and the reason it is not a guess. `BodySitePartCodes` reproduces the code column exactly as `partition × 65536 + code`, and the descriptions and groups are labels, so neither is imported |
| The structure code MSH-9.3 carries is a sourced map, not a derived string, and MSH-9 is reduced before any lookup | `StructureByType` beside `RequiredByType`, one cited entry per type; `Hl7MessageStructures.KeyOf(msgType, component)` reduces MSH-9 to `CODE^EVENT` with the **message's own** separator, falling back to the message code alone | Three separate traps, one mechanism. **Not derivable**: `ADT^A01`, `ADT^A04` and `ADT^A08` are all carried by `ADT_A01` (v2.5 §3.3.1/§3.3.4/§3.3.8), so a rule spelling the key with an underscore rejects the conformant `ADT^A04^ADT_A01` and accepts the wrong `ADT^A04^ADT_A04` — the inverse of a check. **Sourced per entry, and an unsourceable entry is omitted rather than guessed**, which is the rule for the next type added rather than a record of past ones. It was earned: `ADT^A28`/`A31`/`A40` and `QBP^Q22`/`Q23` were absent for months because the free mirror supplying the other six truncates before §3.3.28, and because the queries were sought in Chapter 5 — whose `QBP^Q22^RSP^K22` is the query/response *pairing*, a different fact, and taking it for a structure is exactly the mistake omission prevents. They are in **Chapter 3** (§3.3.57, §3.3.58), and all five landed once the full **v2.5.1** standard was obtained. Each was read in two independent places, the chapter section and Table 0354, because that table is laid out *structure → the events it carries* and a plain two-column parse of it yields confident nonsense (`A31 → ADT_A06`, against Chapter 3's `ADT_A05`). **The citations name their edition**, and the conformance requirement cites v2.5.1 for all eleven rather than splitting one rule across two authorities — the six older entries were re-verified there at unchanged section numbers first, which is also a measured v2.5↔v2.5.1 comparison over this surface and found no difference. **Reduction fixes a live defect rather than enabling a feature**: `RequiredSegments` was called with MSH-9 verbatim, so a message naming its structure matched nothing and went unchecked — the *more* conformant the message, the less of it was validated, and every fixture in the suite used the two-component form so nothing caught it. The code-only fallback is the second instance, and it is our own: `AckBuilder` emits `ACK^<trigger>^ACK`, whose `CODE^EVENT` is `ACK^R01`, while the entry is keyed `ACK`. Reading the separator from MSH-2 rather than assuming `^` is what the encoding-characters rule already demands everywhere else; it is load-bearing only for a message declaring its own, which is why that case has a test of its own after a planted regression showed the others passed without it. The rule **stands down where a profile pins MSH-9** — the profile states the whole field, and one defect reported twice is the trap `ComplianceRollup` already paid for |
| Generator scope | Message types = the keys of the structure map | A natural boundary: an unknown type is rejected rather than emitting something the validator would fail |
| The hand-sourced message-structure map answers ahead of the imported Table 0354 | `Hl7MessageStructures.MessageStructure(tables, version, msgType)` consults `StructureByType` first, then `Hl7Definitions.MessageStructure` | Two entries exist only in the hand-sourced map — `ORU^R40` is IHE ACM's and appears in no HL7 chapter, and `ACK` is keyed by message code alone because Table 0354's own Events cell for it reads *Varies*, which the import refuses rather than guesses at. **The ordering is currently unobservable and is kept anyway**: the two sources agree wherever both speak, and only the map has those two, so consulting the import first would answer identically — planting the reversal failed nothing, which is recorded here rather than left for someone to rediscover. It stays because a re-import that disagreed with a *cited* entry should lose to it, and learning that through a changed verdict would be the wrong way to find out |
| **Component overflow is decided against rather than unclaimed** — a field carrying more components than its data type defines is not reported | No rule; the walk in `BaseStandardRules.ValidateParts` stops at the positions the table defines and says nothing about the rest | **The standard tells receivers to tolerate it.** HL7 v2.6 Chapter 2's receiving-application rules instruct an application to *"ignore segments, fields, components, subcomponents, and extra repetitions of a field"* it does not expect, and the forward-compatibility section adds that a sender may extend a data type while the receiver is *"to understand the message and to ignore any message constituent it is not expecting"*. Extra trailing components are **how HL7 versions a data type** — v2.5.1's `CE` has six where v2.6's `CWE` has nine — so a rule reporting them would fire hardest on the ordinary case of a newer sender talking to an older target. The measurements agreed before the standard was consulted: zero findings across the thirteen publisher reference messages and zero across every `.cs` fixture in the repository, so there was no evidence it caught anything either. **Bounded repetition is deliberately not covered by this reasoning**, though the same sentence mentions repetitions: that provision governs what a receiver must cope with rather than what conforms — the distinction `Field-Repetition` already rests on — and `Y/3` is a limit the table states for one field, where a type's component count is expected to grow |
| Field definitions are keyed by HL7 version, with no fallback between editions | `Hl7Definitions.Field(version, …)`; `hl7-v251-*` and `hl7-v26-*` resources, one per edition; `Hl7Version.V251` names the errata edition it actually holds | The two editions genuinely disagree — `OBX-2` is two characters in v2.5.1 and three in v2.6, `MSH-10` is 20 and 199 — so "which edition" is not metadata, it is the answer. Serving either from the other is not an approximation but a wrong result, and it is not hypothetical: generalising `Field-Length` over v2.5.1's tables under the default v2.6 target reported **eight of the IHE publishers' own reference messages**. Hence no fallback, and hence the rename: a member called `V25` serving v2.5.1's tables would have encoded that same confusion in the type system, where it is harder to see. The rename also corrects the wire value — a generated `V251` message declares `2.5.1` in MSH-12, because that is the document it conforms to. The imported data then exposed a live defect in the rule it was meant to serve: `Field-Length`'s hard-coded maximum of 20 is v2.5.1's, and it had been over-reporting MSH-10 on the v2.6 default ever since v2.6 became the default |
| The HL7 tables are a set handed to what reads them, and an edition that is absent claims nothing | `Hl7Definitions` is an instance; `Hl7Definitions.Default` resolves once per process from the folder `SYNAPTICLENS_HL7_TABLES_PATH` names, or the assembly's resources; `Hl7Validator` holds a set and hands it to `BaseStandardRules` and `Hl7MessageStructures.MessageStructure`, and `ValidateSegmentIds` asks `HasEdition` before reading | The extracted tables are published as an accepted risk, and this keeps removing them a deletion rather than a redesign — `standards/README.md` has both, and what a removal would still need. **A configured folder replaces the assembly outright**: an edition it lacks is absent rather than borrowed, so what a verdict was checked against has one source, and a folder holding part of an edition is refused, for the reason a code table read in part is dropped whole — and refused when the API starts, since a failure that belongs to the whole process would otherwise reach each request as an unexplained 500. **An absent edition answers null from every lookup, and every rule but one already falls silent on null**, so no rule is stood down wholesale: the OBX-5 form check on a primitive type needs no table and keeps running. The exception is the segment-id rule, which needs the edition's complete list and would report every standard segment as unknown with none — so it asks, rather than infer absence from an empty list. **Tests build their own set and never reconfigure `Default`**, which is process-wide: a test that did would change what every other test in the run validates against. The generator reads `Default` itself, having no per-request state to hand a set through |
| The HL7 v2.5.1 attribute tables are imported, and the import refuses rather than warns | `app/scripts/import-hl7-tables.mjs` → `Resources/hl7-v251-{segments,datatypes}.jsonl`, read by `Hl7Definitions`; the source PDFs stay outside the repository | Four open conformance sub-rules — field lengths, repetition, composite components, base-target data types — plus the standard-segment list Z-segment handling needs, are one data-sourcing job over two table formats, so they are sourced once rather than curated field by field as messages demand them. **Extraction is the easy half; trusting it is the work.** A naive parse produced 2,164 plausible rows with 136 of them attributed to the wrong segment, because "current segment" persists across pages and a page carrying another table inherits it. So the importer validates *structurally* — sequences dense from 1, no duplicates, one `ITEM#` naming one element, every `DT` a type the standard defines, and a floor on the result — and **writes nothing at all** unless every check passes. Eleven distinct extraction defects were caught that way and none by reading the output; the two that structural rules alone could not see (a truncated `varies`, an over-greedy name continuation) are why the vocabulary check and the adjacency limit exist. Values are read by **coordinate** rather than from rendered text, because `RP/#` and `TBL#` are adjacent and both optional, so `O  0001` and `O Y  ` are indistinguishable as whitespace. Anything unreadable is **named** in the provenance rather than approximated — one data type (`MA`, whose first component carries no sequence cell) and one segment (`ZL7`, a local example). The licence position and the decision to extract at this scale are in `standards/README.md` |
| HL7's code tables are read from **Appendix A**, not the chapters, and a table read only in part is dropped whole | `readAppendixCodeTables` in `app/scripts/lib/hl7-code-tables.mjs` → `Resources/hl7-<edition>-codes.jsonl`, read by `Hl7Definitions.CodeTable` and consumed by `Field-Code` | **A partial code table is worse than none**: it reads as a complete claim and reports values the standard permits, whereas an absent one leaves the rule silent — the same "absence means not claimed" the rest of this data keeps. **That rule was stated here before anything enforced it, and the shipped data did not honour it.** Table 0396 held *one* value in v2.6 and 35 of ~200 in v2.5.1, stopping mid-alphabet at `HOT`; three more tables shipped a single bogus code each. The cause was that HL7 prints with **mirrored margins**, so a table continuing on the facing page begins ~36pt further left — which the chapter reader took as the row having escaped the table and ended it there. Table 0003 crossed the same break unharmed only because its header row *repeats* and silently re-anchored the columns, which is why this went unseen. Appendix A's consolidated Data Definition Tables are structurally immune: the header repeats on every page, **every row restates its own table number**, and a `Type` column classifies each table HL7-defined or user-defined. The chapters are still read, but only to corroborate — the disagreements are listed, per edition, in the provenance file. Two things the appendix needs that the chapters did not: its columns are read from the **body** rather than the header (v2.5.1 heads them at x=75/107/192/298/421 and lays the rows out at 104/274/352, so trusting the header yielded nothing at all for that edition), and a page whose header is a *different* register contributes nothing — the appendix carries an alphabetical `Type | Table | Name | Section` index in the same five-column shape, the same trap `segmentIndex` documents for §A.3. A value the reader cannot take as a code drops its whole table — unless it is a row HL7 writes in place of its codes, or a symbol its own table lists, each named with its citation; and a page whose rows show no description takes the column from the page before, which is what Table 0391's description-less pages need — while the table's own footnotes and worked examples do not: HL7 lays notes out on numbered rows, so `[ORC` and "In this version of" sit exactly where Table 0119's codes sit, and dropping the table over them would throw away the order control codes. **Only HL7-defined tables are carried**, never user-defined ones, because that is HL7's own line between values it states and values a site chooses — the same line the `ID`/`IS` data types draw, so the filter and the rule's scope are one decision rather than two |
| Per-trigger content is generator-only, and the structure map is shared — the difference is who reads it | `TriggerEventContent` lives in `Hl7.Generator`; `Hl7MessageStructures` stays in `Hl7.Core` | The one-map rule is not "HL7 facts go in `Hl7.Core`", it is "a fact **both** sides read gets one home, because two copies drift". The validator reads the structure map, so sharing it is what stops the generator emitting something the validator rejects. Nothing reads PV1-2: no rule mentions it and no embedded profile binds it to a value set, checked across all thirteen. Filing this beside the structure map by symmetry would advertise a check that does not exist, and the next person adding a validator rule would find a table already sitting there looking authoritative. **Sourced per entry like `StructureByType`, with the silence marked as silence**: `ADT^A01` is `I` plus an admit time (v2.5 §3.3.1 — admitted and assigned a bed); `ADT^A04` is `O` with **no** admit time (§3.3.4 — checked in as an outpatient and *not* assigned a bed, so timing an admission would contradict the trigger); `ADT^A08` is the default written out, because §3.3.8 says nothing about the class and an entry reading "we looked and the standard is silent" beats an absence indistinguishable from an oversight. A trigger with no entry falls back to the default rather than being refused — `A40`, `A47`, `A24` and `A37` carry no PV1 at all, so an entry would describe a segment their message does not have (`A28` and `A31` carry the pseudo-PV1 IHE PAM prescribes, and have entries). **A query trigger's QPD-1 and QPD-3 are the same kind of fact** — no rule reads QPD and no PDQ or PIX profile is embedded — so the query names IHE ITI states sit in the same class, but with **no** fallback: a query has no neutral name, and a default would put something other than the query's name in QPD-1 |
| Per-transaction content is generator-only too, and keyed by the profile that defines the transaction rather than by trigger | `PcdTransactionContent` in `Hl7.Generator` — OBR-4 and the default observation for DEC, ACM, IPEC and IDCO; `ModelledFor[ORU^R01]` names DEC and IDCO | DEC's [PCD-01] and IDCO's [PCD-09] are both `ORU^R01^ORU_R01` with the same segments, and say different things in them — a monitored vital sign against an implanted device's interrogation — so a trigger-keyed map cannot tell them apart, while the profile defining the transaction can, and it is the one MSH-21 names. **The structure map still holds one segment shape per type**, because the two agree on segments: the difference is content, and no validator rule reads which service or term was chosen. **PCIM is the case that is *not* content**: its observation group requires two PRT beside every OBX, so it stays unmodelled and a PCIM target is not offered `ORU^R01`. Every value is sourced — DEV TF-2 for DEC's and ACM's orders, the publishers' reference messages under `standards/nist-pcd-profiles/` for IPEC's and IDCO's — and a PCD target applying no transaction profile keeps DEC's content, the first catalogued profile defining `ORU^R01`. **MSH-15/16 are read off the defining profile's own single-value constraints** rather than written per transaction, falling back to App B.1's `AL`/`NE`: PIV's order is the one that asks for `AL`, and a second, hand-written copy of that pin is how the generator and the validator would come to disagree |
| A typed spec property is conformance-shaped; `GenerationSpec.Fields` is the way to leave the target | `PatientBirthDate` is a `DateOnly`, `PatientSex` an `AdministrativeSex` (HL7 Table 0001, wire codes in `AdministrativeSexCodes` beside `Hl7Standard.VersionWireValue`), and the address and phone arrive as *components* the generator assembles | The two routes into a message have opposite jobs, and giving them the same shape would waste both. `Fields` reaches any field with any value because departing from the conformance target is its purpose — that is how a receiver's rejection path gets exercised. The typed properties exist to make the ordinary content easy, so a value they cannot represent is one they must not accept: a free-text birth date puts violating the profiles' own `DTM` format constraint one keystroke away, for no gain over writing `PID.7` as a field. **Taking components rather than whole composites is the load-bearing half.** PID-13 under the PCD profiles is an `XTN_PCD` whose component 1 is *not supported* and whose components 2 and 3 are *required*, so a box labelled "Phone" bound straight to the field emits `Profile-FieldNotSupported` plus two `Profile-FieldRequired` from this library's own validator — confirmed by planting exactly that, which failed under DEC and ACM and passed under PcdCommon, since that profile publishes no PID. The generator emits one shape, `^PRN^PH^^^^<number>`, legal under base HL7 as well; a profiled and an unprofiled variant would mean the second was the one no test populated. Demographics default to **unset** and trailing empty PID fields are trimmed, because these fields are required-but-may-be-empty — absent is conformant, valued-but-blank is a different claim, and output nobody asked to change does not change |
| UI shell | Electron + React | Rich cross-platform UI; file system access; proven HL7 tooling pattern |
| IPC protocol | REST + SignalR | REST for commands (natural request/response); SignalR for streaming events (avoids polling) |
| TCP connection per stream | Yes, dedicated per stream | Prevents head-of-line blocking; slow ACK on one stream cannot delay another |
| Worker subprocess | For high-freq streams | OS-level thread isolation + dedicated timer avoids .NET thread pool contention for sub-200ms intervals |
| Timing computation | Pre-computed schedule | All timing resolved before replay; no runtime ambiguity; surfaces problems early |
| Loop wrap gap | Last message Duration | Preserves continuous message cadence; consistent with aperiodic event semantics |
| Gap cap | Optional, user-configured | Prevents silent multi-minute waits on aperiodic streams; surfaced as warning |
| TLS certificates | Windows cert store (`X509Store`) | No cert file management in-app; leverages OS trust chain; thumbprint-based selection |
| Validation separation | Import-time only | Keeps timing engine simple; validation is correctness concern, not timing concern |
| IHE modelled as applied profiles | `Hl7Standard` = base `Hl7Version` + `AppliedProfile[]` (each: profile id, TF revision, content modules), not an on/off flag | IHE conformance is *versioned Technical Framework revisions × named integration profiles*, and content modules (e.g. WCM) are reusable **across** profiles rather than owned by one — a boolean can express none of that. A record set fits the real structure and lets a sourced profile land without reshaping the wire |
| Profiles come from a known catalogue | `IheProfileCatalogue` lists only *implemented* profiles | Selecting a profile must never be a claim the code doesn't back; same "known set" discipline as the conformance suite's requirement authorities. Today the catalogue holds the IHE ITI common layer alone |
| A published conformance profile, where one exists, is the authority on usage | `IheMessageProfiles` (imported `Profile.xml`) supplies segment and field usage; the hand-sourced rules stand down for that message | The framework PDF's usage column could not be extracted reliably, so segment structure was unvalidated. The NIST DEV/PCD tool publishes the same information machine-readably, and it *confirmed* the hand-sourced MSH work in 24 of 25 fields while settling the one open contradiction (MSH-21). Standing the hand-sourced rules down where a profile applies is what stops a defect being reported twice; they remain for messages no profile covers. The authority now extends to pinned **values** as well, the constraints export having been consumed — see the constraints row below |
| Segments are judged by the group they appear in, and the match is all-or-nothing | `IheMessageProfile.TryPlaceSegments` walks `OrderedSegments` against the published structure, assigning each occurrence to the definition governing it; `ProfileConformanceRules.ValidateByPosition` then supersedes the name-keyed checks, and `Hl7Validator` decides which of the two paths runs | A profile describes a tree, so most claims are positional: `NTE` is `X` in the patient group and `O` after `OBR`, and `OBX` resolves to three definitions — which is why every OBX claim, including value-set bindings already embedded in the assembly, was previously discarded. The safety property carries the design: **if any segment cannot be placed, no placement is offered at all** and the position-independent claims stand instead. A partial assignment is exactly how positional checking produces confident, wrong diagnostics, and fewer findings is the acceptable failure while invented ones are not. Positional claims *supersede* rather than stack, so a defect is still reported once. Matching is greedy without backtracking, and that is **measured sufficient for these profiles rather than argued**: `ProfileStructureCoverageTests` generates message shapes from each embedded structure and asserts every one places, so a failure to place is the message's problem and not the matcher's. It stays a property of these profiles rather than a general guarantee, and the counterexample is known — an optional trailing `NTE` inside [PCD-03]'s `COMPONENTS` group eats the `NTE` opening the next `ORDER_DETAIL_SUPPLEMENT` instance and strands its `RXR`, reachable only if that group could repeat, which PIV forbids. That test is what fails on the day a profile allows it. **The stand-down is no longer silent, and one case is now a verdict.** It used to fall through to the name-keyed pass saying nothing, so a message the matcher could not resolve got *fewer* checks and no sign of it — the shorter report read as the cleaner one. `Profile-StructureUnresolved` (Warning) says so and names the segment where resolution stopped, which `TryPlaceSegments` knew and discarded. What is said now depends on what the profile knows about that name, in four cases of which only the third is a verdict on the message: locally defined and unknown to the structure (`Profile-LocalSegment`, Warning); unsupported wherever the profile places it (Warning, because `Profile-SegmentNotSupported` already reports that defect as an Error and one defect is reported once); **a name the structure does place, appearing where it cannot be accepted (`Profile-SegmentOrder`, Error)**; and a name the structure never mentions (Warning, because a profile silent about a segment says less than one stating its position — an export that under-models is indistinguishable from a message carrying a segment it should not). **A trailing run of local segments is set aside before matching, not forgiven after it** (`Hl7Validator.LocalTailStart`): Z-prefixed and not a name the structure uses, so IHE PAM's `ZBE` is not local to PAM. No published structure names a local segment, so matched whole a message ending in one never places, and every positional claim about the segments the profile *does* describe would go unchecked for the sake of one it does not. Matching what precedes the tail gives those segments exactly the placement they would have with the tail removed — nothing the structure describes is left unplaced, so the all-or-nothing property holds — and `Profile-LocalSegment` still names the tail. A local segment anywhere *but* the end is not set aside: HL7 allows one inside a group, and which group is precisely the question a partial placement would guess at. **Cardinality is decided against rather than unchecked**, and the reason is a property of HL7 v2 rather than a limit of this matcher: nothing under a *repeating* group can violate its cardinality, because the encoding carries no group-instance markers, so a second `PID` inside `PATIENT_RESULT(1..*)` is the start of the next instance rather than a duplicate within the current one. `Consume`'s greedy run is therefore the correct reading, not a shortcut — capping it at `max` would relabel legal messages. Violations remain observable only where **no** ancestor repeats, and that was measured rather than assumed, for nested groups as well as segments. Segments: `MSH`, `UAC` and `DSC` across DEC, ACM and IPEC, with no bounded `max > 1` position outside a repeating group anywhere — and `MSH` is unique by parsing while `SFT`/`DSC` at `max 0` are already `NotSupportedSegments`. Groups: the only bounded ones are `PATIENT(0..1)`, `VISIT(0..1)` and `LOCATION(0..1)`, every one of them nested inside a repeating `PATIENT_RESULT`, so the same argument covers them. That leaves `UAC`, which is why no cardinality *rule* exists — a published rule id named for cardinality that checked one optional segment would claim far more than it did. `IheStructureNode` does now carry `MaxOccurrences`, and that is not a softening of this decision: it is read only to know which message shapes a profile **admits** — which is what lets the coverage test above generate them, and what bounds a run of instances the generator emits (`TryReadInstanceCapacities`). Nothing on the reading side enforces it, and `Consume` still runs unbounded. **Extending `Hl7MessageStructures` to check order is not the route to the rest**: a name can occupy several positions (OBX, again, three), so ordering derived from that flat list would reject conformant messages — order needs the tree, which is what an imported profile carries. That tree is read in **both** directions: `TryOrderSegments` walks it emitting the segments a message should carry where `Consume` walks it consuming them, which is what lets the generator place a standard optional segment without drawing `Profile-SegmentOrder`. The two walks are written separately on purpose — a shared traversal is where a misreading neither side can see would live |
| The profile's own constraints are consumed, and become the authority on pinned values | `IheConstraint`/`IheAssertion` (imported from `PCD-Constraints.xml`), evaluated by `IheConstraintEvaluator`; `Profile-ConstraintViolated`. `ValidatePinnedMshValues` and the value-set check both stand down for a field a constraint pins | The constraints export was the last of the four NIST artefacts left unread, and it is the only one that is **not per-transaction**: every transaction's `Constraints.zip` holds the same document, byte-identical across the four checked, keyed on segment and data type ids across all of PCD — so it is stored once and every import reads it. Measuring rather than trusting the backlog note: of **184 constraints and 4 predicates**, only **36 and 2** key on ids the three implemented message types reach; the rest belong to transactions this build does not implement. Of those 36, roughly half restate values the framework-sourced rules already pinned — which is why the arbitration extends from usage to values, mirroring the existing `IsPinnedByProfileRules`. `ORA^R41^ORA_R41` keeps its hand-sourced pin for free: NIST publishes no profile for it, so no constraint exists to defer to. The genuinely new checks are `MSH-21`'s IHE OIDs, the date/time format patterns at data type scope, `EI.4`'s permitted id types, and the two conditional usages. The assertion vocabulary is closed and small — `PlainText`, `StringList`, `Format`, `AND`, `OR`, `NOT` — so it is modelled as data and an **unknown element fails the import** rather than being skipped: a constraint we cannot express must not look like one we checked |
| A constraint on a value never reports the value's absence | Each assertion carries the publisher's `NotPresentBehavior`, uniformly *pass* in these profiles | This is what makes constraints and usage disjoint rather than overlapping, and it is the publisher's design rather than ours: presence is the usage rules' claim. A missing `MSH-21.4` is one `Profile-FieldRequired` from the component usage; a wrongly-valued one is one `Profile-ConstraintViolated`. Neither ever reports the other's defect. The counterpart detail is quantification — `AtLeastOnce` makes a test existential over repetitions and its absence makes it universal, which on a repeating field is a different claim, not a nuance. Both are invertible without any embedded profile noticing, so both are pinned by unit tests directly rather than only through a message fixture |
| An embedded pattern cannot stall validation, and has no timeout | `IheMessageProfiles.ToAssertion` compiles every profile `Format` pattern, and `Hl7Definitions.LoadCodes` every range a code table states, with `RegexOptions.NonBacktracking` and no match timeout; `EmbeddedProfilePatternsTests` and `Hl7DefinitionsTests` pin both over every pattern either set carries | The patterns are the publisher's, not ours, so one written with nested quantifiers must not be able to hang a validation — and the non-backtracking engine matches in time linear in the input, which rules that out by construction. **A match timeout on the backtracking engine is the reachable alternative and is wrong**: it is wall-clock time, so a thread descheduled mid-match on a loaded machine throws out of `Validate`, and a message's verdict depends on the load rather than the message. The code tables' ranges (`99zzz`, `ISOnnnn` and the like) are held to the same rule for the same reason. Every pattern either set carries today is a simple shape the engine supports; one it does not — lookaround, a backreference — throws while its set loads, which fails every validation at once rather than one check quietly |
| The wildcard acknowledgement profile drops constraints that pin the trigger event | The importer discards a constraint whose path resolves to `MSH-9.2` when the profile declares `Event="Varies"`; the skip and its reason are recorded in the generated provenance | The acknowledgement profile matches `ACK^*^ACK` — both triggers — but is built from the `ACK^R01` export, whose constraints pin `MSH-9.2` to `R01`. Imported wholesale, **every ACM `ACK^R40` would be reported non-conformant**: a guaranteed false positive on a real path, and one no gate would have caught. The drop is justified by the profile's own declaration rather than by our judgement — a profile that declines to name a trigger cannot also constrain it — and `MSH-9.1`/`9.3`, which *are* trigger-independent, are kept. A conformance test asserting an `ACK^R40` draws no constraint finding is the guard |
| The validator orchestrates, and a rule family is a class of its own | `Hl7Validator.Validate` decides which families run and where a profile supersedes a hand-sourced rule; a family such as `MdcCodingRules` is an `internal static` class that only reports, reading segments through `SegmentFields` | The one thing that must not be scattered is **precedence**. Which rules apply, and when an imported profile's constraint stands a hand-sourced rule down, is decided in one method, because a family deciding it for itself is how a finding gets reported twice. **A family that must stand down for another rule is told so, not left to work it out**: `ProfileDatatypeRules` takes a `formatJudgedElsewhere` predicate and the validator passes `IsMessageTimestamp`, so the test for "this is MSH-7" exists once and every depth of the descent asks it; `PcdObservationRules` is likewise handed whether WCM applies, whether the message is a Report Alert, and a closure answering where the profile already requires a field. **Where a family is mostly precedence, only its reporting moves**: `ProfileConformanceRules` holds the usage, value-set and constraint claims, while identification, structure resolution (which of the positional and by-name paths runs, and how findings are attributed across several applied profiles) and the pinning stand-downs stay with the orchestrator, because each is a decision between claims rather than a claim. **A family that needs the edition is handed `Hl7Version`, never `Hl7Standard`**: the standard also carries which profiles apply, and a family able to ask `Applies(...)` is a family able to decide its own applicability. `BaseStandardRules` reads the tables it is handed, by version, and names the edition through `Hl7Version.WireValue()`, the one home of that string. The profile vocabulary the families share — the usage codes and `ListFor` — lives on `IheMessageProfile`, beside the data it describes. What a family *does* holds no state beyond its arguments, so it moves into a static class, and a change to one family is a diff to that family's file alone. **`partial` is the cheaper-looking shape and is wrong**: partials share every private member, so they hide the file's size without creating a seam, and nothing stops one half from reading the other's state |
| MSH-1 and MSH-2 are read verbatim, never parsed | `IheConstraintEvaluator` exempts them from separator splitting | They carry the separators themselves, so decoding them with the characters they declare turns `^~\&` into `^`, which would make the profile's own constraint on `MSH-2` unsatisfiable by any conformant message. The parser already treats them this way; the evaluator had to be taught the same rule, and it was a live false positive until it was |
| A coded field is checked against its value set only where the publisher marks the binding required | `IheValueSetBinding`; `Profile-CodeNotInValueSet` | The profile carries 865 bindings, but only 382 are `BindingStrength="R"` — the other 483 are *suggested*, and enforcing them would reject conformant messages (MSH-3/4's application and facility bindings among them). Three further gates are likewise the publisher's own marking, not a judgement made here: 104 identifiers sit in the value set library's `NoValidation` list; a code sits either in the field or in its first component (`CodeLocation`), so where it is read from is read from the profile too. Where a rule already pins a field to a literal the binding stands down, since a pin is strictly narrower — `HL70155` is `{SU, NE, ER, AL}` and the framework pins MSH-16 to `NE`, so a wrong-but-legal `ER` is reported once, by the narrower rule. The position-independence limit above applies here as well: `OBX`'s bindings are unreachable because the name resolves to two definitions |
| The profile binds components as well as fields, and one record serves both | `IheValueSetBinding` reused unchanged, keyed by data type in `DatatypeValueSetBindings`; checked on the descent `ValidateAgainstDatatype` already makes | The bindings file has a `<Datatype>` section as well as a `<Segment>` one, and the two differ only in what the same two numbers count: a `Target` is a field within a segment and a component within a data type, and `CodeLocation` names the element or its first child either way. So the record is reused rather than twinned — a parallel type would duplicate the shape to record nothing new — and the importer runs one walk over each scope, which is what keeps the four gates from being implemented twice and drifting. This roughly **doubles** value-set coverage (54/10/26 segment bindings joined by 49/17/57 component ones) and reaches elements no rule could previously see: the processing id in `MSH-11.1`, the name type in `PID-5.7`, the identifier type in `EI.4`, and `MSH-9`'s three components. Measured, not assumed: of 283 bindings in the file only 114/34/151 key on data types the three messages reach |
| A value set stating a *range* rather than literal codes is not enforced at all | `statesARange` at import; the sets it excludes are named in each profile's provenance | HL7 writes a code covering a user-defined range exactly as it writes a literal one — `99zzz` for any local coding scheme, `NNxxx` for a national identifier type, and likewise `ISOnnnn`, `X12Dennnn`, `NCPDPnnnnsss`. Taking those literally would report a message using `99ABC` as non-conformant, which the framework expressly permits and the OBX-3 cascade work exists to avoid; expanding them into patterns would be the first interpretation this project puts over a publisher's data, and a wrong letter-class mapping would silently widen or narrow a *closed* set with nothing to catch it. Dropping the whole set keeps the gate the same shape as the other four — a marking in the data deciding it. **The cost is named rather than buried**: it drops `CWE.3`/`CWE.6`, the coding-system bindings, which would have been the most broadly applicable check there is. `OBX-3`'s coding system is already covered by `OBX-DeviceCode` and the `MDC-*` rules, so the loss lands lightest exactly where it would have mattered most |
| A binding stands down for a constraint pinning the same element, whichever scope states it | `PinnedAtDatatypeScope` / `PinnedAtSegmentScope`, over **every** leaf of the assertion rather than the first | The report-once rule again, one level down, and with a wrinkle: the constraint may be stated on the data type (`EI_PCD.4`) or on the segment reaching into the field (`MSH_PCD01`, path `21[*].4[1]`) — the same element named two ways, and the cross-scope case is the one a check written only against the data type misses. It also forced widening the assertion's target from the first leaf to all of them: the profile-identifier constraint tests both the universal id *and* its type, so treating it as governing only the first would have left the second reported twice. Note the two artefacts **disagree rather than nest** here, so the existing "a pin is strictly narrower" justification does not carry: `EI.4`'s constraint admits `URN`, which the bound set does not, while that set admits eleven codes the constraint does not. The constraint still governs — it is the publisher's statement about *this* profile where the value set is a general HL7 table, and enforcing both would produce an effective set narrower than either artefact states, rejecting a value the publisher explicitly admits |
| The descent below a field takes the separator for its level, and stops where HL7 does | `ValidateAgainstDatatype` carries a `childSeparator`: components at field scope, subcomponents one level down, null below that | It split on the *component* separator at every level, so splitting a component yielded the component back and every element below the first was empty. Nothing failed, because a rule about an element that resolves to nothing simply never fires — which is exactly what the profiles' deepest statements were doing: `HD.3`'s value set reached through `PID-3`'s `CX.4`, and the `DTM` format constraints reached through `TQ`. Found by writing a characterisation test before adding a rule that would ride the same descent, and it had to be found: a usage or binding check under-reports on a lump, but a type check *judges* it, so `1.5&mL` would have been reported as a malformed number |
| A value must have the form of the primitive type the profile states, for two types only | `Hl7PrimitiveTypes.IsMalformed`, keyed by type **name**; `Profile-DataType` | `NM` and `SI` are not a first instalment — they are what is left. Every embedded profile states a `format` constraint on its `DTM`, `DT` and `TM` definitions, so those are already `Profile-ConstraintViolated` and a second rule would report one defect twice; `ID`/`IS` are the value sets' claim and the string types have no form. Keyed by name rather than by "no components" because the profiles record `-` and `var` as component-less definitions, and `var` governs `OBX-5`. Length is deliberately excluded — `Field-Length` owns that, and one finding should name one defect. The Error rests on a measurement, not an argument: it reports what NIST's own artefacts do not encode, and the thirteen publisher reference messages passing it is what says that is safe |
| An empty value set is written self-closing, and the reader must expect it | `readBindings` matches `<ValueSetDefinition …/>` as well as the open/close form | 15 of the library's 335 definitions enumerate nothing and are therefore self-closing. Matching only the open/close form runs from such a tag to the *next* definition's closing tag, swallowing it: the set actually named vanishes, and the empty one is filed with another table's codes. Found by reconciling the emitted bindings against an independent count of what should have survived — three `HL70200` bindings were missing — rather than by trusting the importer's own output. The same defect the MDC importer's cell reader had, one file over, which is why the guard is a test on an ordinary name-type check (`PID-5.7`) rather than a note. Nothing already shipping was wrong: no segment-scoped binding happened to reference a swallowed set |
| A profile pins field *sets*, and a rule may be narrower than its profile; MSH-9's pin is derived from the catalogue while the acknowledgement pins are decided per profile | `(Field, Allowed[])` per profile in `Hl7Validator.MshPinsByProfile`, built from `IheProfileCatalogue.Known`, with the acknowledgement values from `AcknowledgementPinsOf`; the Report Alert result-status rule keys off MSH-9 | A profile with several transactions admits several message types — ACM permits `ORU^R40^ORU_R40` or `ORA^R41^ORA_R41`, where DEC pins one literal — so pinned values are sets, with single-transaction profiles holding one-element ones. And a constraint can belong to *one* transaction rather than the whole profile: OBX-11 must be final in a Report Alert but is unconstrained in a Report Alert Status. DEC never surfaced either distinction because it has a single transaction, so profile and transaction coincided. **MSH-9 is pinned for every catalogued profile stating `MessageTypes`, with nothing to wire.** A profile's imported constraints pin MSH-9 too, but only for a message the profile matches, and a message of any other type matches nothing — so a profile left to its constraints accepts every foreign type, and no test run with that profile's own messages can see it. Deriving the pin from the catalogue makes a profile impossible to catalogue without one. **The acknowledgement values are the opposite kind of fact**: App B.1 states them per transaction, naming [PCD-01], [PCD-04] and [PCD-05] and no other, so **a profile is pinned by hand exactly when it defines a transaction B.1 names** — DEC and ACM. Every other PCD profile states its values through its imported profile's own constraints (IPEC's `MSH_PCD10-15/-16`, IDCO's, PIV's), and a hand pin beside them would be a copy of a fact no framework text supplied; PIV's own reference order carries `MSH-16` = `AL`, which is what a uniform `AL`/`NE` would have rejected. Extending DEC's shape to a profile by analogy is the tempting move and the wrong one, for that reason. The decisions are held as literals by `ProfileAcknowledgementPinTests`, absences included, and `ValidationIpecConformanceTests` pins that IPEC's own traffic is still held to its published values |
| A waveform attribute is judged on its value type, and not on where it sits | `WaveformAttributeValueTypes`, thirteen entries keyed by MDC reference id; `WCM-AttributeValueType` | The value type is stated once per attribute in its own segment table and the supplement never contradicts itself about it. Position is the opposite case: the containment hierarchy assigns each attribute a facet slot and the supplement's *own* worked examples do not follow it — one omits the sample count and shifts the rest up, another puts the resolution attribute in the sampling slot — so a positional rule would report the publisher's own messages. Keyed by reference id because the supplement writes `67945^MDC_ATTR_SA_MSMT_RES^MDC` in one place and `^MDC_ATTR_SAMPLE_RATE^MDC` in another; a code-keyed rule covers part of the set and is silent about the rest, which is this rule's whole failure mode and why `WaveformAttributeTermsTests` pins every ref id as a published term |
| Content modules are catalogued apart from profiles, and enabled *within* one | `IheContentModuleCatalogue`; `AppliedProfile.ContentModules` holds ids, read via `Hl7Standard.AppliesModule` | A content module constrains content inside a transaction and is **reusable across** profiles — WCM applies within DEC and ACM alike — so it is neither a profile nor owned by one. Storing it per applied profile is what lets the same module be reused, and means it is inert without a host profile (the settings UI disables it accordingly). WCM's rules *tighten* base rules rather than add independent ones: OBX-4 is conditional under PCD Table B.8-1 and required inside a waveform group. Note the source status — WCM Rev 1.3 is **Trial Implementation**, unlike the Final Text everything else is sourced from, and the catalogue records that rather than flattening it |
| MDC terminology is checked only where a field *claims* MDC | `MdcTerminology` (embedded RTMMS term set) validates any coded field whose coding-system component is `MDC` | This is what makes the check safe alongside the OBX-3 preference cascade: nothing is *required* to use MDC, so a LOINC- or SNOMED-coded observation is never examined. The claim enforced is narrow — if a message says a code is MDC, it must be a real, current term — and it catches the common authoring error of pairing a valid code with the wrong reference id. The term set is generated from an RTMMS export (see `src/SynapticLens.Hl7.Core/Resources/mdc-terms.provenance.md`); NIST publishes it under a royalty-free agreement with IEEE-SA, and works produced at NIST are generally not subject to US copyright. **The Error/Warning line sits at existence, not currency**: `MDC-UnknownCode` refuses a code the nomenclature does not define, and every status a *defined* term can carry — deprecated, withdrawn or rejected alike — is a Warning. That grading is our judgement, cited as such rather than as an IHE mandate, and it started as "deprecated warns so devices in the field keep working"; adding IPEC extended it, because the profile publisher's own PCD-10 reference message emits four codes RTMMS marks `Rejected`, which is that argument's own evidence. **279 terms moved from Error to Warning**, and IHE's reference message consequently validates with no Error at all — the statement the IPEC conformance test now pins. The finding also stopped paraphrasing: it quotes RTMMS's status word, because "withdrawn" was wrong for a *rejected* term (never accepted, rather than removed) and wrong again for the 86 marked `Withdrawn (Pending Ballot)`, whose withdrawal this build can source nothing about. A *provisional* term still yields nothing — it is on its way in |
| A nomenclature column is imported when it constrains a message field, and not because it is there | Six of the workbook's 46 columns are extracted (`CF_CODE10`, `RefID`, `Status`, `UOM_MDC`, `EnumValCF_CODE10s`, `BodySiteCF_CODE10s`); `UNIT_GROUPS` is **measured and declined** | Body sites were shippable because the imported PCD profiles name OBX-20 as the site field — a column earns its import by having something to be checked against, not by being populated. `UNIT_GROUPS` looked like the next candidate and is not one. Measured 2026-09-21 against the 2024-12-04 export: **15 distinct values over 865 codes, and 0 rows carry a group without also stating `UOM_MDC`.** Restricted to rows naming a single group, each group determines exactly one unit set; each multi-group combination likewise. So the column is a *name* for the unit list the import already reads per row, and `MDC-UnitNotListedForMetric` already judges OBX-6 against that list — importing it would add a second spelling of a constraint that is already enforced. **Three of the fifteen never appear alone** (`_UOM_DOSE_QUAN`, `_UOM_DOSE_QUAN_LIQUID`, `_UOM_DOSE_RATE_LIQUID`), so their own unit sets are not even recoverable from this export: a rule keyed on the group would be undefined for exactly the rows that carry two. The 51 rows whose value is the literal `0` are RTMMS's absence mark, as in the body-site columns |
| A unit's magnitude is converted by an engine, and refused where UCUM says a factor cannot do it | `Hl7.Core/UcumUnits` over `Fhir.Metrics` (BSD-3, no dependencies), reading `MdcTerm.Ucum`; consumed by `Hl7.Analyzer/MetricReporter`, which summarises a device's numeric observations per metric | Reading two observations of one metric on a common scale needs an expression reduced to a dimension and a factor — `dyn.s.cm-5.m2` is not a string comparison — so the engine is a library rather than ours. `Fhir.Metrics` is BSD-3-Clause by its own nuspec, has no dependencies of its own, and answers `false` rather than throwing on every failure path, which is what keeps the seam thin; it sits in `Hl7.Core`, so every project downstream inherits it. **`UnitsNet` and `CaliperSharp` answer a different question**: both model units in a type system of their own rather than parsing UCUM expressions, so a nomenclature unit's published spelling is not an input they accept. Writing the parser is not weighed at all, because getting UCUM's grammar subtly wrong yields a plausible number rather than an error. **There is no list of which units are special**: the engine's answer is authoritative, and a constant naming them would be a second source of truth that the next RTMMS import could silently outgrow, so the refused ones are named in a test instead, where a library release that starts converting one fails loudly. **The refusals are the load-bearing part, and the line is drawn at *logarithmic* rather than at *special*.** UCUM defines 7 of the 443 spelled units by a *function* rather than a factor — `[pH]`, `Cel`, `[degF]` and four `dB` forms. The five logarithmic ones are reported on their own scale rather than converted, because pooling them arithmetically is wrong however it is done. **The two temperatures are converted, by `UcumUnits` rather than by the engine**, which declines them: their function is affine, and `MetricReporter` converts each *reading* before computing `Min`, `Max` and `Mean`, all three of which a positive affine map preserves. `TryCanonicalUnit` reduces both to kelvin so the two scales group before either converts, and the special case is entered only when *both* ends are temperatures — `K` to `mK` still goes to the engine. **No library does this for us**: on 2026-09-21 `Fhir.Metrics` 1.4.0 was the newest release, and the only other UCUM package on NuGet had 492 downloads, far under the adoption a dependency deciding clinical magnitudes needs — so the special case is three constants here rather than a library's. **What would make this unsound is converting an aggregate**: a sum of Celsius values scaled by a factor is wrong by 273.15 per reading, so the reporter's per-reading conversion is load-bearing rather than incidental. **A unit's spellings are tried rather than its first**, because the nomenclature publishes a set and the engine accepts neither all of them nor treats them as interchangeable — `{beat}/min` reduces to `1.s-1` and `/min` to `s-1`, and it will not convert between those — so `UsableSpelling` takes the first that reduces in ordinal order, which reaches **437 of 443** (measured 2026-09-21) where any single spelling would have lost the rest by luck. **That figure is pinned by `UcumUnitsTests.TheReachOverTheNomenclaturesSpelledUnitsIsPinned` rather than only written here**, because it was wrong until it was: it read 324 from 2026-09-07, a count taken before the import learned to decode the numeric character reference in `[arb'U]` and repaired 112 units' spellings, and nothing re-measured it. Where a metric's units cannot be reconciled the summary is emitted **once per scale**, since one figure across a decibel reading and a linear one is a number nobody measured |
| OBX containment is checked; OBX-3 coding is not | `pcd-common` enforces OBX-4's shape and per-order uniqueness, and requires MDC coding **only** on device-related observations | PCD TF-2 App B.8.3 states the containment path and its uniqueness outright, so both are mechanical. OBX-3 is deliberately *not* constrained for measurements: the framework sets a **preference cascade** — Rosetta/ISO-IEEE 11073, then LOINC, then SNOMED CT, then a locally agreed scheme — so a blanket "must be MDC" rule would reject conformant messages. The narrow device-related rule is safe because both halves are stated: device segments "give in OBX-3 the MDC code", and a zero metric position is how receivers "recognize … that the segment is device-related". Validating that a code is a *real* MDC term needs the Rosetta terminology in TF Volume 3 |
| The class of acknowledgement follows what the sender asked for | `AckBuilder` emits commit codes (`CA`/`CE`/`CR`) when MSH-15 requests an accept acknowledgement, and the application codes (`AA`/`AE`/`AR`) otherwise | HL7 v2 distinguishes the *accept* acknowledgement, requested through MSH-15, from the *application* one requested through MSH-16, and the two carry different code sets. PCD-01 values MSH-15 `AL` and MSH-16 `NE`, so the correct answer is a commit acknowledgement — which is what the profile's reference message shows (`MSA\|CA`), and what this build got wrong until the ACK profile was imported: it always sent `AA`, omitted MSH-15/16 entirely, and put a bare `ACK` in MSH-9 where the profile is published as `ACK^R01^ACK`. The switch is **conditional rather than wholesale** so that original-mode peers — no MSH-15, no request — keep receiving exactly the bytes they always did; the fix is scoped to peers that asked for enhanced mode |
| The receiver stays silent only when no acknowledgement of any kind was asked for | `AckBuilder.ShouldAcknowledge` returns false — and `ReceiverEndpoint` returns no ACK bytes — only when MSH-15 (accept) is `NE` **and** MSH-16 (application) is `NE` or absent | HL7 v2 §2.9.3: an accept type of `NE` means no accept acknowledgement is returned, but original mode is equivalent to the enhanced `NE`/`AL` pair, so a request for an application ack (MSH-16) still wants an answer — and the receiver's single immediate ACK serves it. Keying suppression on MSH-15 alone would have denied that answer to a `NE`/`AL` sender. Suppression skips only the wire ACK; the message is still received, validated and shown (its ACK-sent flag false). The `null`-means-no-send path already existed in the codec contract, so this is a decision at the handler, not new plumbing. The conditional types `ER`/`SU` are still answered unconditionally — honoring the condition needs the accept/reject outcome, a follow-on |
| A profile published without a trigger event matches by wildcard | The importer records `Event="Varies"` as `ACK^*^ACK`; `IheMessageProfiles.Find` tries the exact key, then the wildcard | One acknowledgement structure answers every trigger, so the publisher declines to name one. Storing the literal `Varies` would match no real message, and a prefix match would silently over-reach; a wildcard in the event position keeps the lookup O(1) and states the "any trigger" semantics explicitly. An exactly-keyed profile still wins where one exists, so naming an event remains the stronger claim. The acknowledgement profile registers under `pcd-common` rather than `pcd-dec` — its segments are PCD's common `MSH_ACK_R01`/`MSA_PCD`/`ERR_PCD` and its trigger varies, so ACM inherits it rather than DEC owning something that was never DEC-specific |
| A second importer reads IHE's own profile format, rather than one reader learning both | `app/scripts/import-gazelle-profile.mjs` beside `import-ihe-profile.mjs`; both emit the same resource shape into `Resources/ihe-profiles` | The two artefacts share their *output* and nothing else. NIST publishes segment and data type **libraries** with the message structure referring into them, plus separate value-set and constraint documents; IHE publishes one self-contained document per message, in which the structure and the definitions are the same elements and component usage sits on the field. One reader would be a format sniffer wrapping two disjoint walks, where the genuinely shared part — writing the resource — is forty lines. **What IHE's format does not carry is the half to keep in view**: no constraints and no value set library, so `Profile-ConstraintViolated` and the profile's own value-set checks are silent under an ITI target, and a coded field the profile names a table for is judged by the imported HL7 code tables instead. Definition ids are synthesized from the segment name, numbered where one name is defined twice in a message, because the format offers no ids to key on |
| Component usage is read from the field wherever a profile states it there | `IheFieldUsage.Components`, preferred over `IheMessageProfile.Datatypes`; null falls back to the library | A data type library answers for every field of that type, which is what NIST publishes and what the PCD resources still use. IHE's ITI profiles publish no library and state usage per field — and the same type is legitimately constrained two ways in one message: `CX` requires its assigning authority in a PIX query's `QPD-3` and marks the id number not supported in `QPD-4`. A library keyed by type name cannot hold both, so a field's own components win where it has them. The fallback is what keeps this a widening rather than a migration: no existing resource is regenerated, and the NIST importer is untouched |
| A profile's MSH-9 pin admits the spellings that profile's own MSH-9.3 usage permits | `ItiPix.MessageTypes` carries `ADT^A01^ADT_A01` **and** `ADT^A01`; `ItiPdq`'s carry the qualified form alone | IHE's feed profiles mark MSH-9.3 `O` while its query, response and update notification mark it `R`, so the conformant spellings differ *within one profile*. Listing only the qualified form reports IHE's own feed messages as the wrong type; listing both everywhere accepts an unqualified query its own profile rejects. The uneven list is read from the artefacts rather than chosen, which is why it cannot be tidied into one shape. **Pinning `CODE^EVENT` alone and leaving MSH-9.3 to `MSH-MessageStructure` looks like the tidier shape and is wrong**, measured on 2026-09-13 by planting it against every catalogued profile that states message types: 25 of its entries lost their Error. The whole-field list carries two facts that have no other home. *Which types require MSH-9.3*: a two-component MSH-9 finds no imported profile that requires the component — `IheMessageProfiles.FindAll` offers it only to a profile permitting the spelling, as PIX's feed does, so that permitted message is still walked against its profile's usage — and so the requiring profile's own component usage never runs, and what remains is base HL7's `Component-Required`, a Warning — 18 entries dropped to it, DEC's `ORU^R01` sent without its structure among them. *The structure code of a type the structure map does not source*: `MSH-MessageStructure` has nothing to compare against there, so a wrong structure went entirely silent for seven entries, ACM's `ORA^R41` and PDQ's `RSP^K22` among them. Re-homing both would mean a per-type "MSH-9.3 required" rule and catalogue-fed structure codes — machinery to say what the list already says, for the one gain of a more specific rule id. `ProfileMessageTypePinTests` ranges over the catalogue asserting both properties, so a narrowing cannot land quietly |
| The ITI profiles are IHE's own work, licensed Apache-2.0, and each provenance file says on what basis | `standards/gazelle-iti-profiles/`; the importer classifies each header and writes the attribution it finds; `Architecture.Tests/GazelleProfilesStateTheirLicenceTests` holds the two in step | NIST's exports are US public domain and need none, so the attribution differs by source rather than by habit. Most IHE profiles carry the Apache-2.0 notice in their own header, which the provenance reproduces. **27 of PAM [ITI-31]'s carry an unfilled template instead** and are treated as Apache-2.0 on the notice their siblings carry — a decision rather than a grant, argued in `licence-basis.md`. The importer admits that template and nothing else licence-less, and the test pins exactly which files it covers, so the decision cannot quietly widen. **The publisher's own sample messages diverge from the publisher's own profiles** — the PDQ query in MSH-9's components, the PIX response in `MSA-2`, the PIX notification in `PID-5`, the PAM create in `PID-19` and `PID-5.6` — so each stored sample is pinned as the findings it draws rather than asserted clean. The profile is the authority on what its transaction admits, and a rule loosened until one example passes stops catching the error it exists for |
| [ITI-8]'s `ADT^A05` is admitted with the structure the transaction names, not the one v2.5.1 names | `ItiPix.MessageTypes` carries `ADT^A05^ADT_A01` and `ADT^A05` | ITI TF-2 states MSH-9.3 "shall have the value of ADT_A01 for all message types, as defined in HL7 v2.3.1 Table 0354" — the edition the feed is defined over, where A05 is still carried by `ADT_A01`; v2.5.1 moved it to `ADT_A05`. The published profile agrees with the framework, so the spelling is the transaction's on purpose and a pin admits it; `ADT^A05^ADT_A05` is reported under PIX. `MSH-MessageStructure` stands down wherever a pin states MSH-9, so v2.5.1's table does not report the transaction's spelling a second time. PAM [ITI-31] requires `ADT_A05`, so a target applying both admits no qualified pre-admission — which joint judgement reports, rather than a choice of authority hiding it |
| Profiles that publish no MSH-21 constraint are judged jointly; profiles that publish one compete | `Hl7Validator.ApplicableProfiles` returns every candidate without an identifying constraint plus the one MSH-21 selects among those with one; `ValidateAgainstProfiles` runs each walk and merges | An MSH-21 constraint is how a publisher lets a message *choose* between transactions sharing an MSH-9 — DEC and IDCO, PCIM's [DEV-51] and [DEV-52] — so there the message's own identifier governs and `Profile-Ambiguous` reports a choice it failed to make. IHE's ITI profiles publish none, so for PIX [ITI-10] and PAM [ITI-30] both defining `ADT^A31^ADT_A05` there is nothing to choose: a target applying both has claimed both. **Warning `Profile-Ambiguous` and assuming the first profile is the rejected alternative**, because it warns about a decision no message could make and then silently drops the other claim — an A31 valuing `EVN-1` passed under PIX + PAM while failing PAM alone. It is also the one place the old reading disagreed with the rest of the validator, which already treats a combined target as every claim holding: each profile's MSH-9 pin runs, and `GeneratableTypesFor` offers the intersection. **A defect two profiles state is one finding**, identical records being merged, and **each finding names the profiles that stated it** once more than one applies — without that, "not supported by the profile" under a two-profile target does not say whose claim failed. Single-profile findings are unchanged. The placement-dependent PCD rules read the identified profile's walk, which leads the list; PCD profiles all publish identifiers, so at most one of them is ever applicable |
| PAM is catalogued per transaction, as `iti-pam-identity` and `iti-pam-encounter` | Two `IheProfileCatalogue` entries, [ITI-30] and [ITI-31], each listing every trigger its transaction defines across its options | **One `iti-pam` entry is the obvious shape and does not load**: both transactions publish `ADT^A40^ADT_A39` and an acknowledgement for every trigger, with no MSH-21 constraint to tell them apart, which is exactly the pair `IheMessageProfiles.Load` refuses under one id. The split is also the framework's own — each transaction is a separate actor pair, and the artefacts carry different revisions (message profiles `2.3.1` against `8.0`), which one `TfRevision` could not state. Every trigger is listed, not only the Generator's, because the pin admits exactly what is listed: a target naming [ITI-31] that rejected an Advanced Encounter Management transfer as a foreign type would be wrong about real traffic. [ITI-31]'s `ADT^Z40^ADT_A39` is a static definition's label whose MSH-9 the transaction values as `ADT^A40^ADT_A39`, so it is not a type |
| A device-related containment row is one whose path *ends* in zero | `PcdObservationRules.IsDeviceRelated` tests the last position, not the metric position | App B.8.3 says receivers recognise a device row by the **trailing zeros** in OBX-4. Testing only the metric position classified `1.1.0.0.1` — a facet of a VMD, carrying a real observation — as describing the device. The profile publisher's reference alert settles it: it carries both shapes and values them differently, `X` on the rows that only place the device in the tree and `F` on every row carrying an alert value. That also bounds `OBX-AlertResultStatus`, which previously required `F` of *every* observation in a report alert and so rejected that message |
| A nomenclature code is identified by *any* of its published names | `MdcTerm.RefIds` is a list; `MDC-CodeNameMismatch` tests membership | RTMMS publishes more than one reference identifier for **6,703 of 48,287 codes** — synonyms and renamings, all of them correct (`68239` is both `MDC_TIME_RES_BO` and `MDC_ATTR_TIME_RES_BO`). The importer originally kept the first and the rule compared for equality, which rejected conformant messages across ~14% of the nomenclature; the fix was to widen the oracle, not to weaken the rule, so a genuinely mismatched pair is still an Error. Determinism comes from sorting the names, which is what the original "first definition wins" was reaching for. **A second fidelity bug in the same rule surfaced later**: RTMMS marks the preferred synonym by appending `(Preferred)` to the *cell*, and the importer took the cell verbatim — so 28 terms carried a name no message can legally use, and `MDC-CodeNameMismatch` rejected the very spelling the nomenclature prefers (`MDC_FLOW_FLUID_PUMP`). Nothing in the suite could see it, because every sampled test used codes whose cells carried no annotation; it was found by validating IHE's own PCD-10 reference message. The guard is now written against the *shape* — no reference id may contain a parenthesis, asserted over all 48,287 — so a future annotation of any wording fails in the suite rather than at a user. The strip is applied to the unit column too, and that is load-bearing rather than tidy: units are stated partly as reference ids and resolved through the same map, so stripping one side alone silently unresolved four terms' unit lists |
| Units are checked against the metric only where the nomenclature states them | `MdcTerm.Units`; `MDC-UnitNotListedForMetric`, a **Warning** cited to our own design | RTMMS pairs each metric with the units it admits, and the pairing is specific — 1,531 metrics allow exactly one unit. It is a *Warning*, because App B.8 requires Rosetta **terms** but nowhere requires this pairing, so an Error would present a reference pairing as a normative constraint (the same citation split `MDC-TermStatus` makes for deprecation grading). The `UOM_MDC` column mixes numeric codes with reference ids, so both sides are normalised to the code at import — before that, the profile publisher's own reference message failed. A term with any entry that resolves to neither still gets **no** unit list rather than a partial one, since a partial set would reject units the nomenclature does list; the current export has no such term, so that branch is defensive rather than load-bearing. Net: **3,511** metrics are checked, and the rule is silent for the other 44,776 — where the nomenclature genuinely states no unit (an ECG lead names a signal source, not a measured quantity), silence is the correct answer rather than "any unit is acceptable" |
| An enumerated metric's value is checked in OBX-5, per repetition, as a Warning | `MdcTerm.EnumValues`; `MDC-ValueNotListedForMetric` | RTMMS enumerates the values 351 terms admit — an alert indication is one of none/visual/audio/haptic. **Which field carries the value was evidenced, not assumed**: the publisher's own reference alert writes `OBX\|3\|CWE\|196616^MDC_EVT_ALARM^MDC\|1.1.0.0.1\|197336^MDC_EVT_BATT_DEPL^MDC`, putting the metric in OBX-3 and the value in OBX-5, both MDC-coded. It is a *Warning* on the same citation split as the units pairing (App B.8 requires Rosetta terms, not this pairing). Two departures from the units rule are deliberate: **each repetition of OBX-5 is judged separately**, because that field legitimately repeats and a wrong value must not hide behind a right one; and the import needs **no normalisation**, because `EnumValCF_CODE10s` already states resolved codes and all 1,823 of them name terms in the same workbook — no side-sheet join, contrary to an earlier note written through the shifted cell reader. Coverage is stated rather than sold: **290 of the 351 are `MDC_IDC*`**, belonging to the IDCO profile this build does not implement, so the rule reaches ~60 terms of real DEC/ACM traffic today and grows if IDCO lands |
| Spreadsheet cells are located by column reference, never by position | `cellsOf` (`app/scripts/lib/xlsx-cells.mjs`) places each cell at the column its `r` attribute names | The importer originally matched `<c …>…</c>` and indexed cells by their order among the matches. The RTMMS workbook writes empty cells **self-closing** (`<c r="F6" s="4" />`) on 54,729 of its 55,528 term rows, so those cells were dropped and every column right of them shifted left — `UOM_MDC` was silently read from `UOM_UCUM` or `CF_UCODE10` depending on how many gaps preceded it. Identity data was unaffected (`Status`/`CF_CODE10`/`RefID` are columns A–D, ahead of the first gap), and **no term ever got wrong units**: the all-or-nothing rule above turned every bad read into an omission, which is why a parser bug surfaced as 624 missing unit lists rather than a stream of false positives. Absolute placement is correct whether a writer omits, self-closes, or fully writes an empty cell |
| A profile pulls in what it is defined over | `IheProfileInfo.Requires`; `Hl7Standard.Applies` expands it transitively | IHE integration profiles build on their domain's common layer — DEC's MSH usage *is* the PCD common usage — so applying DEC alone must enforce those constraints too, or the profile silently checks less than its name claims. Expanding inside `Applies` means every rule keyed off it inherits the foundation without each call site remembering to |
| Profile-specific structure lives beside `Hl7MessageStructures`, not inside it | DEC's segment rules sit with the other profile-conditional composition in `Hl7Validator` | That map is shared vocabulary keyed by message type and used by *both* validator and generator; adding a profile dimension for a single profile would be speculative generality. Revisit when a second profile needs per-type structure |
| Version-conditional rules sit beside profile-conditional ones | `Hl7Validator` derives both the applied profiles' constraints *and* the version's from `Hl7Standard` | The two axes are independent and both real: v2.5 types MSH-7 as the composite `TS` (`<Time> ^ <Degree of Precision>`, §2.A.77) while v2.6 makes it a plain `DTM` (§2.14.9.7), and v2.6 extends MSH from 21 to 25 fields. Keeping them separate lets a profile's sourced constraint list stay whole while the *version* decides which of its fields exist — so PCD's "not supported" set is one list from Table B.1-1 filtered by version, not two hand-maintained lists |
| PCD is a common layer with the device profiles on top, and the rules Appendix B states for every transaction key on the layer | `pcd-common` (DEV TF-2 App B) carries no message types; `pcd-dec`, `pcd-acm`, `pcd-ipec` and the other device profiles each list it in `Requires`; `Hl7Validator` gates the PCD MSH usage and `PcdObservationRules` on `pcd-common` | Appendix B is written once for every PCD transaction — the MSH usage of B.1, and B.8's observation rules: OBX-4 as a containment path unique within its order, device observations coded from the nomenclature, MDC codes that name real terms. Keying those rules on DEC would leave IPEC's pump events and ACM's alerts unexamined by rules the framework writes for all of them, and repeating them per profile is a second copy of one appendix. So a profile states only what is its own — its transactions, its imported conformance profile, the prose rules its own sections add — and `WithRequired` brings the layer with it, which is why applying DEC alone checks everything DEC's name claims. **Every device profile is catalogued over v2.6** (`DefinedOverVersion`), because DEC's §3.1.4.1.1 and Table B.1-1 define PCD-01 under v2.6 conventions with MSH-12 `R`, and the other transactions follow either their own conformance statements or the publisher's reference messages |
| Profile constraints compose by union | The validator unions each applied profile's required and unsupported field sets | Two profiles can apply at once, and the result must not depend on evaluation order. The union also makes the layers' genuine differences visible rather than letting one silently win: ITI requires MSH-4..6, PCD treats them as "required if known" but requires MSH-15/16 and forbids MSH-8/14/20 |
| Viewer field numbers follow MSH normalization | `splitSegmentFields` indexes fields by HL7 field number, splicing MSH-1 back in | MSH-1 *is* the field separator, so a plain `split('\|')` consumes it and labels everything from MSH-2 on one position low — the viewer showed the sending facility as `MSH.3`. Normalizing at the split makes the frontend agree with `Hl7Parser` (and the standard) instead of quietly disagreeing, and keeps the render loop free of MSH special-casing |
| The protocol-agnostic shell is gated, not documented | `shellIsProtocolAgnostic.test.ts` parses every module under `app/src/workspace/` plus `App.tsx` and asserts the set naming a protocol **equals** `{App.tsx, workspace/recentSources.ts}` | The rule that makes a second protocol an addition rather than a rewrite was held by reading, and the suite covering the page could not see a breach: `Landing.test.tsx` drives a *fake* provider on purpose, so the page could re-acquire HL7 knowledge and still pass. Two choices carry the weight. It **parses rather than greps**, because comments legitimately discuss HL7 — `Landing.tsx` documents its own cleanliness — so a text scan would report exactly the modules whose comments prove the rule was understood; only identifiers, string literals, JSX text and import specifiers count, and a planted comment was confirmed silent while the same word as code was caught. And it asserts **equality, not emptiness**, after `LayeringTests.OnlyTheHttpTransportReachesForAspNetCore`: it fails when a third module reaches for HL7 *and* when one of the two stops needing it, which is what catches a **moved** seam — planted, and caught. Writing it also settled a contradiction in `CLAUDE.md`, which said `App.tsx` must not know what HL7 is and then that `App.tsx` composes the HL7 provider: the precise rule is the provider plus the composition root, the same allowance the backend gives its Api project |
| A workspace type's registration is checked where it is silent | `WorkspaceHost.test.tsx` iterates `WORKSPACE_TYPES` for a component and for i18n prose | Of the four places a type is declared, the backend enum is caught by `npm run typecheck` and the other two frontend ones were caught by nothing. A type with no `COMPONENTS` entry renders nothing — `WorkspaceHost` returns null by design so a restored tab of a retired type cannot crash, and that same branch hides a real mistake — and one with no prose renders a raw key, invisible to `i18n:check` because those keys are dynamic and reach it only through hand-written annotations. The tests had to iterate the registry rather than a fixture: the existing ones drove a literal two-tab array, so Generator and Validator were uncovered. The planted bad registration is **type-legal** — `Analyzer` is in the enum — which is why the compiler cannot be the thing that catches this |
| HL7 field names live in code, untranslated | `hl7FieldNames.ts`, keyed by segment + field number | They are the standard's own vocabulary, like segment ids and field paths — a translated "Sending facility" would no longer match the standard the user is validating against. Keyed on segment + number (never a formatted `MSH.4`) so the dot/dash notation setting cannot leak into reference data. Names are **paraphrased and cited by section**, never transcribed: HL7 v2.5's licence forbids redistribution (see `RequirementSource.Hl7V25`) |
| The field dictionary is complete per segment, and gated against the imported attribute tables | `hl7FieldNames.test.ts` reads `Resources/hl7-<edition>-segments.jsonl` — the same resources the backend validator embeds | Coverage was "the positions that carry meaning today", which is unmeasurable, and drifted: **87 of v2.5.1's 271 positions** across the original twelve segments had no caption, and nothing could see the gaps. Which *segments* are captioned stays a curated choice — the toolbox's own twelve plus the ones the embedded PCD profiles reference, `NTE` foremost at 23 occurrences — but naming a segment now commits to all of it. Four gates hold that against an independently sourced table: no caption for a position the edition does not define, none for a **withdrawn** or **reserved** one (nothing to caption, not an oversight), no gaps inside a named segment, and no caption whose interior words are Title Case — the shape of a pasted attribute-table column, which is the licence line `standards/README.md` draws. Writing them found three defects the prose had carried: `OBX-23`–`25` filed as v2.6 additions though v2.5.1 defines them, `MSA-5` captioned under v2.6 though it is withdrawn in **both** editions, and a v2.6 merge keyed on v2.5.1's segments that would have dropped `UAC` — a v2.6-only segment — silently |
| HL7 escape sequences are named in code, untranslated, and cited by section | `hl7EscapeNames.ts`, keyed by the sequence's *body* | Same category as the field captions above and settled the same way: they name the standard's vocabulary, so translating them would stop matching the standard being validated against, and they are **written labels rather than transcriptions** because HL7's licence permits implementing its material but not incorporating it — `hl7EscapeNames.test.ts` runs the same Title-Case check `hl7FieldNames.test.ts` does. Sourced from **v2.6 Chapter 2 §2.7.1** (nine escape sequences), **§2.7.2** (two character-set switches) and **§2.7.6** (eight FT formatting commands). The last of those is a genuinely different thing the standard keeps in a different section — a formatting command begins with `.` and is only meaningful in an **FT** field — so a name here says what a sequence *is*, never that it is valid where it was found. An unrecognised sequence gets no name rather than a guessed one, the same silence an uncaptioned field position keeps |
| The message viewer shows every name as text, never on hover | `MessageViewer`: a name column in each parsed field row, and one escape legend (`<dl>`) below either view, listed by `namedEscapes` in `shared/hl7EscapeRuns.ts` | A `title` attribute is free and reaches no keyboard or screen reader, so a name carried only there is withheld from exactly the users least able to look it up elsewhere. **A real tooltip or a hover-driven detail line is the reachable alternative, and it is the heavier and worse one here**: a fully expanded message renders several hundred captioned fields, so reaching them by keyboard needs a roving-focus composite widget rather than a tab stop each, and the viewer's scrolling panel clips positioned content, so the tooltip would be a new top-layer control jsdom cannot verify. **Escape names cannot go inline in the raw view at all**: it promises the message verbatim and is where a user copies it from, so a name in that text flow — visually hidden or not — travels with every copy. A legend outside the `<pre>` names without touching it, and one legend for the message rather than one per field is what lets both views show the identical list. The name wraps rather than truncating, since a clipped name is the same defect for a sighted reader. **Its placement follows the viewer panel's width, not the window's** (a `@container` query on the scroll panel): the same viewer sits in a wide Generator result and in a resizable feed detail panel, and a fixed name column in a 356 px panel left a long value about 66 px — a few characters per line — so a narrow panel puts the name under the value instead. DOM order is path, name, value in both layouts, which is the order a screen reader reads the row in |
| The renderer reads the API with plain effects and no query library | A fetch in `useEffect`, guarded by a `live` flag where a late answer must be ignored; the instance lists through `shared/useLiveInstanceList.ts`; commands through `useWorkspaceControl`, and a command whose answer fills the view for a selection — the Validator's check, the Generator's generate, the Sources panel selecting what it imported — through `shared/useLatestRequest.ts`, which shows only the latest request's answer. A command has no cleanup to set a flag, so the token is compared when the answer arrives, and a picked selection supersedes whatever is in flight | **TanStack Query is the reachable alternative, and here it costs more than it saves.** Most renderer calls are commands, not reads. Its main benefits, caching and merging duplicate requests, buy little against a loopback API with one user. Its costs fall on this codebase specifically: every test needs its own `QueryClient`, because a shared one carries cached answers from test to test, which is the mock-leakage trap in `code-review.md`. Its default of three retries would delay every "unavailable" state by seconds, and its refetch on window focus fires whenever the Electron window is focused, so both defaults would have to be turned off. Every key would also need the `workspaceId`, one more thing to get wrong at each call site. **The answer changes** if the renderer gains many more server reads, or if data needs caching across workspaces rather than per tab |
| Test/assertion stack | xUnit + built-in `Assert`; **NSubstitute** for mocks | Permissively-licensed only — no FluentAssertions (v8 paywall); NSubstitute (MIT) for all test doubles including stateful ones, chosen over the earlier-removed Moq (SponsorLink); hand-fakes only where NSubstitute cannot express the double at all — today just `ITransportChannel`, whose `ValueTask<int>` member can't be arranged without banned suppressions |
| The validation conformance suite is split by requirement area, over a shared fixture base | Seven `Validation*ConformanceTests` classes deriving from `ValidationConformanceBase` | One class had grown to **1418 lines and 84 tests**, with its fixtures placed deliberately beside the tests using them — which is why 21 of the repo's 26 misplaced members were in it. At that size regions and locality genuinely conflict, so the file was divided rather than its members hoisted hundreds of lines from their only use. **The taxonomy is the suite's own**: the requirement-id prefixes it already used (`ValidationMsh*`, `ValidationProfile*`, `ValidationPcd*`, `Dec`, `Acm`, `Wcm`, `Mdc`), not an invented one. **A base class rather than per-file fixtures, because the fixtures turned out not to be per-area**: measured, **15 of 22 are used by more than one area**, several by four or more — they are a shared vocabulary (the publisher's NIST reference messages, the standards under test, the message builders). Duplicating a publisher's artefact across seven files is how copies drift apart, so there is exactly one definition of each. Inheritance specifically, so all 84 test bodies moved **verbatim** — only one line changed anywhere, routing a lone direct `_parser` use through a base helper rather than widening a field. The suite's meta-tests read methods with `DeclaredOnly`, so inherited members are never counted as tests. **The traceability matrix's 42 "Enforced by" rows changed** and were checked to differ only by class name, with an identical requirement-id set: a guarantee losing its test would otherwise look just like a regenerated file |
| Libraries are held to a stricter async contract than applications | `VSTHRD111` (`ConfigureAwait`) is `none` by default and `error` for the six library projects under `src/`, scoped by `.editorconfig` path sections | The audit found **187 of its 213 findings were this one rule**, which invited a blanket `none`. The distribution argued otherwise: 168 hits in tests, 17 in the Api, 2 in the Worker — and **zero in every library**, which were already disciplined (Core carried 38 `ConfigureAwait` calls across 41 awaits). A missing `ConfigureAwait` only deadlocks when a caller we do not control awaits our code, so the rule is exactly right for the libraries and genuinely inapplicable to an ASP.NET Core app (no sync context since 1.0), a console worker, and tests. Scoping it therefore cost nothing, went green immediately, and converted a habit into a gate. **The glob is a trap worth knowing**: EditorConfig's `**/` requires at least one intervening directory, so `[src/X/**/*.cs]` silently misses every file at a project root — written that way first, it produced a section matching almost nothing and a build that was green for the wrong reason. Caught only by deleting a `ConfigureAwait` and finding the build still passed; the working form is `[src/X/**]` |
| Tests share no state — but a SUT held in a field was never the problem, and was deliberately left alone | `TestsDoNotShareStateTests` bans class/collection fixtures and mutable statics; the three Api classes now build a host per test; `private readonly` SUT fields stay | The hygiene rule as first stated was *"the SUT should never be an instance data member… so tests can run in parallel without concern over ordering or state."* The rationale does not hold for instance fields: **xUnit constructs a new instance of the test class per test**, so a `private readonly` field is already per-test state. Rewriting ~49 SUT references across 23 classes would have bought uniformity with the wording and no isolation — including two setup lines in each of `ValidationConformanceTests`' 84 tests, in the suite where the *guarantee* should be the readable thing. So that half was consciously dropped, and is recorded here so it does not return as unfinished work. What genuinely shared state was `IClassFixture<WebApplicationFactory<Program>>` in three Api classes: one host per class means one `ImportRegistry`, `StreamManager`, `WorkspaceManager` and `MessageLibrary` across that class's tests — and those tests read their assertions back out of that registry. **Measured before changing it**: all 7 passed run individually, and the one that lists every template already looked itself up by id, so this closed a latent hazard rather than fixing a live bug, and the cost is stated rather than hidden — six extra test hosts make the Api tests measurably slower. The remaining half stays a convention because it is *undetectable*: no grep distinguishes the subject of a test from a collaborator, which is exactly the judgement the 14 `Hl7Parser` fields rest on |
| Shared test helpers get their own project — and the conformance suite is deliberately excluded from it | `SynapticLens.TestSupport` (referenced by the unit suites); `Conformance.Tests` keeps its own copies | Splitting types out of the test files left the same helper written several times: an in-memory `ITransportChannel` existed **three** times (`ScriptedChannel`, `WireChannel`, `InertChannel` — the second was the first minus its blocking option, the third was the first with an empty queue), and the repository-root walk-up existed **four** times with byte-identical bodies down to the exception message. The fourth was found only by the gate written for this change: `TraceabilityTests` had a private copy sitting in the same project as `RepoLayout`, which no sharing policy would have caught because both were inside the conformance suite. **The exclusion is the substantive decision.** `SuiteRulesTests.TheSuiteDoesNotBorrowFixturesFromTheUnitSuites` fails on any `ProjectReference` naming `.Tests`, because a change made for an unrelated test must not silently move the compliance evidence — and a shared support project is that same risk under another name. Critically, it would have **passed** that rule, since the rule matches the literal string `.Tests` and the project is called `TestSupport`: compliance by accident of naming. So the conformance suite keeps ~70 duplicated lines on purpose, each file now saying so, and the two consolidation gates name Conformance as an explicit exception — which turns the decision into something executable rather than something remembered |
| What belongs in the conformance suite is decided by three questions, not case by case | The criteria live on `RequirementSource` — (1) does an external document state the fact, *severity being ours does not matter*; (2) is it what a certifier would test; (3) otherwise it is a contract with our own consumers or a quality of our own engine, and belongs in a unit suite | The suite is the evidence behind a compliance claim, so what it contains *is* the claim. It had drifted both ways: replay fidelity and gap statistics sat in it though no standard mentions them, while `ACK-CodesArePublished` and `ACK-ConditionCodesArePublished` were tagged `InternalDesign` with descriptions that said "the values **HL7 mandates**" and named **Table 0155** — the misrepresentation `RequirementSource` exists to prevent, running backwards. Applying the criteria re-sourced 3 and demoted 16, taking the suite from 82 requirements (66% external) to **66 (86% external)**. The demoted tests did not weaken anything: total tests were unchanged at 562, because the guarantees moved rather than went. Two projects gained the coverage that had been living a suite away — `Hl7.Analyzer.Tests` went from **1 test to 8**, and `Hl7ScheduleBuilderTests` did not previously exist despite this document claiming it did. **Overlap between a conformance test and a unit test is not a defect to chase**: a backlog item once proposed deleting the three codec tests the §5 framing requirements also cover, and that was closed unactioned — each sits in a file whose neighbours cover timeout, closed-channel and null-handler cases that must stay, test code here prefers explicitness over DRY, and over-trimming has already cost this repo a test that had to be restored |
| The support project carries no test framework, and so cannot contain a test | `SynapticLens.TestSupport` references neither xunit nor `Microsoft.NET.Test.Sdk` nor a runner; `TestSupportHoldsNoTestsTests` gates both halves — no `[Fact]`/`[Theory]` in its source, and no `PackageReference` naming a test framework in its csproj | The reference to xunit was held open so shared *assertion* helpers would have somewhere to live, and no such helper was ever written — every file in the project used nothing from it. Two costs were paid for that option. A `[Fact]` added there compiled cleanly, read correctly in review, and **never ran**, measured rather than assumed: a planted test executed **zero** times across a full run while the suite total stayed at 444 and every gate but this one stayed green. And xunit turns on `GenerateRuntimeConfigurationFiles`, so the library emitted a `runtimeconfig.json` and a `deps.json` naming five package assemblies that a library never copies to its output — launchable-looking and not launchable. `dotnet test` reads `IsTestProject` and was never fooled; an IDE test explorer reads the framework reference instead, hosted it, and failed on the manifest. |
| Two classes take a file-system abstraction; the rest take narrower seams or none | `System.IO.Abstractions` (MIT) is injected into `MessageLibrary` and the `POST /api/templates {filePath}` handler; `FileSink` takes a `Stream`; `Program.cs` stays concrete | The three sites look alike and are not. `MessageLibrary.List` reports each file's `Length` and `LastWriteTimeUtc` and orders by name, so its seam must carry **metadata**, not just read/write — precisely where a hand-rolled in-memory fake goes subtly wrong and the tests quietly become fiction, which is why the library wins over five bespoke members. `FileSink` never needed a file system at all: its field was typed `FileStream` but only ever used through `Stream` (`WriteByte`, `WriteAsync`, `FlushAsync`, `DisposeAsync`), and it has one construction site, so injecting the stream is smaller *and* makes the test better — it asserts the captured bytes directly instead of writing a file and reading it back. (The sink owns and disposes what it is given; a disposed `MemoryStream` still answers `ToArray()`, which is what lets the test exercise disposal and still inspect the bytes.) `Program.cs` probes for the worker executable at startup — the composition root locating its own binaries, with nothing to unit-test and nothing gained by abstracting it. The endpoint read came along because it was nearly free once the Api had the seam, and it closed a real gap: `POST /api/templates {filePath}` backs the source library's **Load** button and had **no test at all** | **Amended when capture rotation landed.** The `FileSink` half of this reasoning was correct and is now obsolete: a sink that rolls files does not write to one stream it was handed, it *creates* files, *enumerates* siblings and *deletes* the oldest — and picking the oldest needs exactly the **metadata** argument that won `System.IO.Abstractions` for `MessageLibrary` in the first place. So `FileSink` takes `IFileSystem` too, and `Hl7.Receiver` references the package. The property a stream injection would have given still holds: `MockFileSystem` touches no disk, so the tests still assert captured bytes directly rather than writing a file and reading it back. Inventing a fresh capture-file abstraction beside a library already doing this is the hand-rolled seam the library-first rule exists to avoid |
| Tests do not touch the disk, and it is gated rather than trusted | `TestsDoNotTouchTheDiskTests` fails on `File.`/`Directory.`/`Path.GetTempPath` in any test file outside eight named exceptions | Real I/O makes a test slower, dependent on a writable `%TEMP%`, and prone to leaving `synlens_lib_*` folders behind when a run is killed — which happened repeatedly during the parallel-load work. The exceptions are the checks that read the repository's own source, including the gate itself: a rule about what files exist and what they are named cannot be verified against an imaginary file system. The pattern's lookbehind is load-bearing — it distinguishes the static BCL type from the same name reached through a seam, and an earlier version that anchored only the first alternative reported `_fileSystem.Path.GetTempPath()` on a `MockFileSystem` as disk access |
| Frontend language | TypeScript (strict); the Electron main process is CommonJS checked from its JSDoc (`tsconfig.electron.json`, `checkJs`) | End-to-end type safety; the `api/` layer is typed from the OpenAPI contract (`schema.d.ts`, generated via `openapi-typescript`) — a C# DTO change surfaces as a frontend compile error. The main process gets the same treatment from its own source: a declaration file written by hand beside a `.cjs` is checked against nothing, and drifts until a test happens to exercise the member that changed. Generating the declarations and diffing them is the other route and the costlier one — a committed file to regenerate on every JSDoc edit, for a check `checkJs` makes directly. Across the bridge, the preload object `@satisfies` the renderer's `SynapticLensBridge` and `apiLifecycle.cjs` types its states with the renderer's `ApiState`, so each contract the two processes share has one declaration |
| Frontend i18n | `react-i18next` (not `.resx`) | The UI is React, not a .NET UI (where `.resx` fits); MIT. Only user-facing **prose** is translated — canonical/technical formatting (e.g. protocol casing) stays in code |
| API response typing | `TypedResults` + named response DTOs; the refusal body declared by the `/api` group (*Failure responses*) | So `openapi.json` describes response bodies (not just requests) → the frontend `api/` return types round-trip from the contract, failures included |
| OpenAPI numeric types | `JsonNumberHandling.Strict` | ASP.NET's Web JSON default (`AllowReadingFromString`) made the schema emit numbers as `["integer","string"]`; Strict keeps clean `number` types contract-wide |
| The generated contract types are gated the same way the contract is, and the generator is a saved dependency so that gate needs no network | `schema.d.ts is up to date` in `check.ps1`'s frontend group removes `app/src/api/schema.d.ts`, runs `npm run api:types`, and diffs; `openapi-typescript` is a pinned devDependency rather than an `npx -y` fetch | **The two gates compose and neither is redundant**: the backend's `openapi.json is up to date` says the contract matches the code, this says the types match the contract, and only together do they say `schema.d.ts` matches the code. Nothing said the second half before, so a change that regenerated the contract without re-running `api:types` left the frontend compiling against a contract the backend no longer served — with **every gate green, `typecheck` included**, because a stale generated file is internally consistent and simply wrong. **It was not hypothetical**: writing this found `main` already carrying it, a `CertificateSourceKind` description reworded in the contract and never regenerated into the types. **A structural check was considered and rejected** — comparing the contract's schema and path *names* against the file needs no install and would have caught that instance, but it passes when a property is added to an existing DTO, which is the shape that actually drifts. **Regenerate-and-diff, and remove the file first**, so the check cannot pass by not running: comparing the committed file against itself would report clean forever if `api:types` were ever repointed or broken, the silent-pass shape `Assert-DiffMutantsWereSelected` already exists for. **Both branches were planted rather than assumed**: a `string?` property added to `CertificateInfo` and the contract rebuilt without re-running `api:types` fails this step while `lint`, `typecheck`, `test` and `build` all pass — the property-level case, and the one a name comparison misses; and `api:types` repointed at a missing input exits non-zero with the file restored, rather than reporting clean over a file it never wrote. **A saved dependency rather than the previous `npx -y openapi-typescript@7.13.0`**, because a gating step must not depend on a registry fetch — `npm ci` is the one network dependency that group already has, and adding a second, separately-cached one buys an offline failure mode and a tool version outside Dependabot's view. The cost is a peer conflict: the generator declares `typescript@^5.x` against this repo's TypeScript 6, so `package.json` carries an `overrides` entry mapping its `typescript` to the root one — **the same shape as `eslint-plugin-jsx-a11y`'s ESLint 10 override, and verified the same way** rather than assumed: a plain `npm install` resolves with no flag, and the output under TypeScript 6 is **byte-identical** to the `npx` sandbox's under TypeScript 5 |
| The app packages for Linux and for Apple Silicon macOS, and `package.ps1` checks that what it produced is startable | `build.linux` with the `dir` target and an explicit `executableName`; `build.mac` with the `dir` target pinned to `arm64`, ad-hoc signed (`identity: "-"`) with `hardenedRuntime` off; `package.ps1` verifies each platform's artefact and the bundled apphost names — under `resources/` on Windows and Linux, and under `Contents/Resources/` inside the macOS bundle, which is what `process.resourcesPath` names there; `smoke.yml`'s `Smoke Test (Linux)` job packages the Linux app and runs the flows against it on `ubuntu-latest`, and `Smoke Test (macOS)` does the same on `macos-latest` when Smoke is dispatched with `macos` ticked | **The packaged launcher takes the platform as a parameter, and both cases are tested**, matching `WorkerLauncherResolver` and `CertificateSources.For`. A launcher that consults the platform in its dev branch and hardcodes `SynapticLens.Api.exe` in its packaged one passes its test on a Linux runner *because* the branch ignores the platform — a lock rather than a guard — and ships an app that cannot start. **`dir` rather than AppImage, deb or dmg**: it needs no `fpm` or `appimagetool`, the unpacked app is the analogue of `win-unpacked` that the smoke suite drives, and a distributable format is a distribution question, alongside code signing and auto-update. **`executableName` is declared rather than derived** from `productName` on Linux, so the fixture and the build agree by declaration instead of by a naming rule nobody can check locally; a macOS bundle and its executable take `productName` by construction. **macOS is ad-hoc signed because Apple Silicon runs nothing without a valid signature**, and electron-builder has no ad-hoc fallback: with no identity configured and no certificate in the keychain it skips signing, which leaves Electron's own signature broken by the rename and the added `api/` resources. **The hardened runtime is off** because under it, library validation rejects the ad-hoc-signed Electron frameworks and the .NET JIT needs entitlements; both belong to notarisation, which needs a Developer ID. **What proves the bundle starts is `Smoke Test (macOS)`, and it is not a merge gate**: it runs only on a dispatch with `macos` ticked, so a pull request that breaks only the macOS package merges green. Checks that run anywhere cover part of it — electron-builder's schema accepts `build.mac`, an `osx-arm64` cross-publish writes both apphosts extensionless, and `package.ps1`'s layout checks are exercised against synthetic release trees — but none of them launches the bundle, which is why a change to packaging, the Electron shell or the certificate source is dispatched against before it merges |
| Certificates come from a source chosen per operating system, and the implementations are not held in lockstep | `ICertificateSource` in `Core/Net`, with `WindowsCertificateStore` (OS store, unchanged) and `FileCertificateSource` (a directory of PEM files), selected by `CertificateSources.For(…, isWindows)` | The promise this replaces was "no in-app certificate files, leveraging the OS trust chain", and off Windows it stops meaning anything: .NET opens `CurrentUser\My` on Linux successfully, but it is a **file-backed convention nothing else on the system writes to**, so the picker is readable and permanently empty; macOS is Keychain, whose write support could not be stated without testing. **The store opening is therefore not evidence it is the right source**, which is why the choice is by platform rather than by probing — the alternative is depending on a mechanism in doubt. **Per-OS rather than one unified model** so Windows keeps exactly what it has, and Linux and macOS improve on their own schedule; macOS starts on files and can gain a Keychain source without disturbing either. **PEM, not PKCS#12**, because `TransportOptions` is persisted to `settings.json` in plain text and a password field would be written there in the clear — PEM carries cert and key in one document and needs none. A PEM-loaded certificate holds an ephemeral key that Windows `SslStream` has historically refused without a PKCS#12 round-trip, which is a second reason Windows keeps the store. **`Core` takes `System.IO.Abstractions` for this**, its first package dependency and a deliberate departure from the "one framework reference" note in its csproj: the alternative was hand-rolling a file-reading seam, which the library-first rule exists to discourage. **A directory that is not there reports no certificates; one that cannot be *read* throws** — the landing-page row above states the same principle, that an unreadable store and an empty one are different facts, and the correction here is which side absence falls on. It is the state of every fresh install on a file-reading platform, so `List()` threw on it at first and `GET /api/certificates` answered **500 on any non-Windows host**, found by CI rather than by the local run, which resolves the Windows store and never reaches the branch. Unreadability is what means "I could not look", and that is what stays distinguishable |
| The backend declares one runtime identifier per packaged platform, and resolves the worker apphost by name per platform | `<RuntimeIdentifiers>win-x64;linux-x64;osx-arm64</RuntimeIdentifiers>` in the eight `src/*.csproj`, held identical by `SourceProjectsShareOneRuntimeIdentifierListTests`, and `Api/WorkerLauncherResolver.cs` taking `IFileSystem`, a base directory and `isWindows` as parameters | **The RID list is what the lock file admits**, so `dotnet restore --locked-mode` — a gating step — rejects any target absent from it; each RID costs one empty `"net10.0/<rid>": {}` section per project, because .NET 10 draws self-contained runtime packs from known framework references rather than recording them as package dependencies. **On macOS only `osx-arm64`**: a RID that no runner or machine here can execute is lock-file weight and unverified code, and Intel Macs are that. **The eight lists are held identical by an architecture test**, because a project missing a RID passes every gate on every platform but that one — the locked restore that would reject it runs only in a publish *for* that RID, so without the test the first sign would be a failed package on the platform nobody here runs. **The apphost is resolved rather than assumed** because a self-contained publish writes `SynapticLens.Hl7.Worker.exe` on Windows and an extensionless `SynapticLens.Hl7.Worker` elsewhere — and writes the managed dll *beside* either, verified against real `linux-x64` and `osx-arm64` publishes. So a resolver that misses the apphost does not fail loudly: it finds the dll and returns a `dotnet` launcher needing a shared runtime the deployment does not ship. **The platform arrives as an argument rather than from `OperatingSystem.IsWindows()`**, because the branch worth testing is always the one for the platform the test is not running on; a function reading the ambient OS can only ever be tested for the machine running it. **What proves the code *runs* on Linux is CI** — every `ci.yml` job is `ubuntu-latest`, so the whole backend suite runs there on every pull request, and it has caught a Linux-only 500 that a full local run on Windows reported green; `Smoke Test (Linux)` then starts the packaged app. On macOS the same proof is `Smoke Test (macOS)`, run on dispatch rather than on every pull request. A cross-publish from a Windows machine proves the restore and the apphost names, not that the result starts, which is why one was rejected as the proof of the Linux artefact and is not the proof of the macOS one either |
| Release | Tag-triggered GitHub Actions in two jobs: `windows-installer` runs the gate and `scripts/package.ps1` with a read-only token and uploads the installer and its `.sha256`; `publish`, tag-gated, checks nothing out, downloads that artifact, signs a build-provenance attestation for it with `actions/attest` and creates the GitHub Release, whose notes carry the `gh attestation verify` command | One packaging source of truth; a `v*` tag builds the installer and attaches it to a GitHub Release. Code signing is the top follow-on. **The checksum alone proves nothing about origin**: it is computed on the runner and attached to the same page, so whoever can replace the installer can replace it too. The attestation is signed under the workflow's OIDC identity and held by GitHub against the repository, so a download verifies as *built by this workflow, from this commit* without trusting the page it came from. **It stays after signing, because the two answer different questions**: an Authenticode signature says a certificate holder vouched for the bytes, and a key that signs on any machine signs anything put in front of it; provenance names the workflow and commit that produced them, which no signature carries. Windows checks the first at install; the second is for anyone who wants to know what source they are running. **It runs only on a tag push in a public repository**: GitHub offers attestations to a private repository only on Enterprise Cloud, and on any other plan the step fails outright, which would fail every release rather than skip it; and an attestation is itself published, so a dispatch's never-released artefact is not given one. The notes offer the verify command only when the step succeeded. **The signing and publishing writes sit on a job that runs no project code.** `id-token: write` puts the means to mint an OIDC token in every step of the job that holds it, so beside `npm ci`, a NuGet restore and the packaging toolchain any dependency could sign provenance for bytes the workflow never built — and with `contents: write`, publish them. Both jobs belong to one run, so the attestation still names this workflow and commit; the artifact upload becomes the hand-over the release depends on. `check-workflow-rules.mjs` refuses a job holding `contents`, `id-token` or `attestations` write that checks out, provisions a toolchain or runs npm, node, dotnet or a project script, and refuses any write at workflow level |
| The release path is rehearsable without cutting a release | `release.yml`'s `workflow_dispatch` takes a required `version` input; only the `publish` job is gated on `startsWith(github.ref, 'refs/tags/v')` | The dispatch was advertised as a dry-run while **both** release-specific steps were tag-gated, so on a dispatch `github.ref` is `refs/heads/main` and neither could run — the version sync and the publish were **structurally unreachable outside a real tag**, which made the first execution of the publish path a real release. Giving the dispatch a version of its own is what lets the sync step run, so everything up to the artifact upload is exercisable on demand; what a dispatch leaves unexercised is the `publish` job — the artifact download, the attestation and `gh release create`. **The version resolves tag-first** — `github.ref_type == 'tag' && github.ref_name \|\| inputs.version` — so a tag push never consults `inputs` at all: the reverse ordering reads identically on a good day while staking the *published* version on a context that is only defined for the other event. It is passed through `env:` rather than interpolated into the `run:` body, because a `workflow_dispatch` input pasted into a shell block is a script-injection seam; `github.ref_name` had been interpolated that way and moved at the same time |
| A prerelease tag publishes as a prerelease | `gh release create` is passed `--prerelease` when the tag carries a semver prerelease (anything from the first hyphen), with the arguments built as an array | `gh` does not infer prerelease status from the tag name, so `v0.0.1-rc.1` would publish as the project's **latest** release — which is exactly what an rc is for *not* being. The array matters because a `$null` in a native command's argument list reaches the exe as an empty string rather than being dropped, so the conditional flag cannot be written inline |
| The local API authenticates, and loopback is not treated as a control | `ApiToken` (32 bytes, minted per launch, announced on stdout) + `ApiTokenMiddleware` ahead of the endpoints | **The threat model is a browser on the same machine, not the network.** Binding `IPAddress.Loopback` keeps other hosts out and does nothing about a page the user already has open, which can scan `127.0.0.1` for a port that answers — and while CORS reflected every origin it could *read* the replies: message content, socket-binding endpoints, a library delete. Standard output is the channel because a web page cannot read it while the Electron main process, which owns the pipe, can. **Middleware rather than `RequireAuthorization` per endpoint**, because the failure modes are opposite and only one is safe: a forgotten attribute is a hole that looks like working code, a forgotten exemption is a 401 the first time anyone tries it. **CORS alone cannot be the control**: a WebSocket is not subject to it, and DNS rebinding makes a hostile page same-origin, so no policy is consulted at all — which is also why the token is accepted as `access_token` in the query string, since SignalR's WebSocket transport cannot set a header. **No token can be pinned on the server side**: an environment variable naming one would let the API run with a weak or shared value that anything able to read the environment could read, so a browser development run copies the token from standard output after each restart, the price of having no bypass |
| CORS and `Host` filtering sit behind the token and are not the control | Origin predicate admitting `null` plus loopback HTTP; `AllowedHosts` narrowed from `*`; `AllowCredentials` dropped | Both are worth having and neither closes the vector alone, which is why the token exists. **`null` cannot be made exclusive** — a packaged `file://` renderer presents it and so does a sandboxed iframe — and **DNS rebinding bypasses CORS by construction**, since a host resolving to `127.0.0.1` makes the request same-origin and no policy is consulted. **A WebSocket is not subject to CORS at all**, which is why the token is also read from `access_token` in the query string: SignalR's WebSocket transport cannot set a header, and without that fallback `/hubs/toolbox` would be the one door left open. The pairing that had to go regardless is any-origin *with* `AllowCredentials`, which is the specific combination the browser's own rules exist to prevent |
| A library delete names a folder and a file, never a path | `MessageLibrary.Delete(dir, fileName)`, reducing the name to its leaf exactly as `Save` does | `Save` was safe by construction and `Delete` was not: it took a whole path and checked only that it ended `.hl7` and existed, so every `.hl7` file on the machine was reachable through a request parameter. **Reducing rather than validating**, because a path cannot be made safe by inspection — and `Path.Combine` is not what confines it, since `Combine` *discards* its first argument when the second is rooted. Written as the mirror of the save so the pair cannot diverge again; the tests are deliberately the same shape for the same reason |
| The UI says **Sources** for the in-app list and **Library** for the folder, and never uses one word for both | `SourceLibraryPanel`'s header reads "Sources", with **Open file…**, **Library** and **Paste** as its three ways in; Generator, Receiver and Validator text say "sources"; Settings and the landing page keep "message library" for the folder | Two stores under one word made the paste box's "Add to library" read as a file write when it registered a source and wrote nothing, and put a "Library" button inside a panel titled "Source library" that opened something else. The folder kept the word because Settings ("Message library folder") and the landing page already used it that way, so fewer strings move. The developer vocabulary — `ImportRegistry` as the source library, the `SourceLibraryPanel` component — is not user-facing and stays |
| The library folder holds three file kinds, and one list says which | `MessageLibrary.Extensions` — `.hl7`, `.txt`, `.msg` — is what `List` shows, what `Delete` will remove, and what a saved name may already end in; the desktop Open dialog filters on the same three but lets any file be chosen | HL7 exports are as often `.txt` or `.msg` as `.hl7` — the NIST reference messages in `standards/` are `.txt` — so a folder listing `.hl7` alone hides the files a user expects to find in it. Listing and deleting share the list so every row the folder shows carries the same controls. The Open dialog's filter is a convenience rather than a rule: the import endpoint reads any path, and an export can be named anything |
| The default conformance target is **IHE PCD DEC over v2.6**, in the backend, the renderer and the Electron seed alike | `Hl7Standard.Default`, `DEFAULT_HL7_STANDARD` and `settingsStore.cjs`'s seed state one value; tests that were written against ITI name `Targets.ItiCommonV26` rather than inheriting the default; the smoke harness seeds its own `hl7.standard` | The toolbox exists for the device profiles and DEC is the transaction they send, so an ITI default judged a device's reports by routing rules its own profile does not make — NIST's IPEC reference message failed under it. The cost is stated rather than hidden: PCD common requires MSH-15/16, so original-mode traffic is non-conformant by default in every tab that reads the target, the Receiver and the Simulator's ACK check included. **The smoke suite pins ITI** because its flows exercise transport with an original-mode fixture and independent peers — a default change should not turn a transport test red — and the default itself is pinned by unit tests. **Tests pin ITI by name, not by the default**, so what a test asserts about ITI keeps being asserted whatever the default becomes |
| The Validator **offers** the target a set claims in MSH-21, and takes it outright only when `hl7.validator.applyClaimedTarget` says so | `ProfileClaims.ClaimedTarget`, recorded on the `ImportEntry` at registration and served on `TemplateSummary.claimedTarget`; the offer and the note live in `ValidatorWorkspace` | A target changing under the operator without their seeing it is worse than a button, so offering is the default and taking it is an opt-in setting — a lasting preference, which is why it may live under `hl7.validator`. **One claim test, two readers**: the validator's choice of governing profile and the set's claimed target both go through `ProfileClaims.Claims`, so a set is never offered a target it would then be judged against differently. A row's counts say which target they were reached under (`TemplateSummary.standard`), because the same set under its claimed target can differ |
| Code obfuscation | No | MIT/open-source, no proprietary IP (HL7 is a public standard); would break reflection/JSON-by-name serialization; **code signing** is the right integrity/authenticity measure |
| The secret scan excludes generated output rather than enumerating source | `.gitleaks.toml` at the repo root allow-lists the gitignored build set; `check.ps1` passes it explicitly and runs a `secret scan self-check` beside the scan | **Exclusion, not inclusion**, because the failure modes are not symmetric: a list of source paths silently stops covering a new top-level directory, while a list of generated paths leaves anything new scanned by default. The scan reads the working tree, and locally that tree holds build output CI never has — `actions/checkout` and then the scan — so the unscoped gate was red for a finding CI structurally could not reproduce (`generic-api-key` inside `app.asar`, matching sixteen characters of minified vendor code). Measured on this checkout: **899.27 MB with one false finding → 17.84 MB with none**. That is scoping rather than a bypass, and the third instance of an exclusion InspectCode and `.jscpd.json` already carry. **Narrowing a gate is self-checked, because both ways it can go wrong print as a clean scan**: a config lacking `[extend] useDefault = true` replaces the ruleset instead of extending it and carries no rules at all, and a mistyped pattern excludes nothing. So the step plants a credential inside and outside the boundary and asserts no *tracked* file is covered by an exclusion — the last being what keeps "hides nothing CI would report" executable. The plant sits in `TestResults`: gitleaks' own default allow-list already covers `node_modules`, so a plant there would pass whether or not this config was read, and that assertion was vacuous until it was measured. Separators are written `[\\/]` for the self-check's benefit rather than gitleaks', which matches either alone on Windows. The CI pin tracks what winget serves (**8.30.1**), since the workflow's claim is that a contributor runs what CI runs and a ruleset gap makes that false with nothing failing |
| The secret scan reads the working tree and deliberately never scans history | `gitleaks dir` in `check.ps1`'s `secrets` group, gating on every pull request; no `gitleaks git` anywhere, and the scans job checks out at the default depth because nothing needs more | History was scanned once by hand on **2026-08-22** — 258 commits, 27.53 MB, **no findings** — so the reason for not gating it is no longer "nobody has triaged it". It is that **squash is the only merge method the remote allows** (`allow_merge_commit` and `allow_rebase_merge` are both off), so every commit on `main` carries the *final tree* of one pull request — which is precisely the tree this gate already read before that pull request could merge. Scanning `main`'s history therefore re-asks, once per commit, a question already answered at the only moment it could have changed anything. **The repository is public and has a single maintainer, and the limit this accepts is stated so it is not rediscovered as a surprise.** A credential committed on a branch and removed again before merge is squashed away and never reaches `main`, so no amount of history scanning here would find it — yet it *was* pushed, and is exposed. GitHub's push protection refuses a known provider's token on any branch at push time (`CONTRIBUTING.md`'s settings table records it), which covers the most damaging branch-only case and complements the working-tree scan rather than replacing it. What stays accepted is a **non-provider secret** in a commit that lives only on a branch and is squashed away before merge: the repository holds, as the `secrets` group's own comment puts it, almost nothing sensitive, so catching that is not worth a full-depth checkout on every run. The remedy, if that changes, is the branch's own range (`gitleaks git --log-opts="origin/main..HEAD"`) with a full-depth checkout. Revisit when the repository gains contributors, or when it starts holding anything sensitive — those are the conditions that change the answer, not the passage of time |
| Agent guidance has one source and runtime adapters stay thin | `CLAUDE.md` and `.claude/skills/` are canonical; `.codex/config.toml` loads all of `CLAUDE.md` as Codex's fallback, and one `.agents/skills/<name>/SKILL.md` adapter points back to each Claude skill | Duplicated instructions drift, so there is deliberately no second root `AGENTS.md` or copied Codex workflow body. Regular pointer files are used instead of a directory symlink because Windows checkout behavior otherwise depends on Developer Mode and `core.symlinks`. Discovery metadata is the one unavoidable duplicate: Codex needs `name` and `description` before it loads the body. `app/scripts/check-ai-config.mjs`, included in `docs:check`, therefore rejects a higher-precedence root instruction file, verifies the configured byte limit covers the canonical guidance, and gates one-to-one skill coverage, exact YAML metadata equality, the Codex description limit, minimal adapter contents, and canonical relative pointers. The project Codex config is deliberately restricted to its two top-level instruction settings, so a TOML table cannot silently re-scope either one. Runtime-specific tool names remain only where the Claude workflow needs to identify its adapter; shared procedure text names capabilities and maps runtime-specific examples explicitly |
| Agent environments have one setup script and a thin wrapper per runtime | `scripts/agent-setup.sh` provisions `pwsh`, the SDK `global.json` pins, the Node major `app/.nvmrc` names and `app/node_modules`; Claude Code runs it from a `SessionStart` hook in `.claude/settings.json`, Copilot from `.github/workflows/copilot-setup-steps.yml`, Codex from its environment's setup script; `check-ai-config.mjs` fails when a tracked wrapper stops calling it | Each runtime looks for setup in a different place, and the guidance half of the same problem is already solved this way: one canonical source and adapters that only point at it. **Configuring each runtime in its own settings page is the reachable alternative, and it is untracked**: nobody reviews it, a second person's environment does not get it, and three copies drift the way copied instructions do. A missing tool is also the quiet failure — a session without `pwsh` concludes the checks cannot run, and nothing reports it — so the script ends by naming what is missing, which checks that costs and the host a network policy refused. **Copilot's wrapper keeps CI's `setup-dotnet` and `setup-node` ahead of the script** rather than letting the script download both, because those actions resolve the same pins through the runner's caches; the script then finds them satisfied, which is the idempotence every step is written for. Codex's one line cannot be gated, so it holds nothing that can drift. What stays out of reach is platform, not provisioning: the release build and the Windows and macOS smoke jobs, and gitleaks, whose group is not in the default set |
| Which checks gate is stated once, and the statement is gated | `CONTRIBUTING.md` §6 carries the one table (groups, default set, verdict); `app/scripts/check-gate-inventory.mjs` reads those three facts back out of `check.ps1` and fails `docs:check` on disagreement | The drift is always in the same direction — a doc saying a check that blocks does not — and it had happened three times before anything caught it: §6 called the dead-code and duplication jobs "non-blocking" for as long as they had been gated at zero, the `local-ci` skill listed a three-group default set two promotions after the fact, and `coding-guidelines.md` tagged InspectCode, knip and jscpd `[advisory]` while all three gated. Each was true when written and left behind by a promotion, which is the failure mode a review cannot catch: nothing about the sentence looks wrong, and the reader who would notice is the one who already knows. Same argument and same tiering as `check-rule-tags.mjs` for analyzer rules — a complete inventory doc, a routing doc that must name every group but states no verdicts, and narrative docs asked only not to name a group that does not exist. **Anchored regions rather than loose parsing**: the table sits between `<!-- gate-inventory:start -->` markers so what is checked is visible in the file being checked, and outside them nothing is read except a literal `-Group x`, which prose cannot accidentally resemble the way a bare "backend" can. Two facts are deliberately *not* inferred — a step's name is not parsed for meaning, and `npm ci` is exempt **by name** (it fails the run but is not one of the checks a group is about, so it must not make a reporting group read as a gate), the same by-name exemption `check-workflow-parity.mjs` uses for provisioning. Verified by planting each of the three historical defects and watching the guard fail |
| CI is triggered by pull requests, and a superseded run is cancelled | `ci.yml` and `smoke.yml` both run on `pull_request` + `workflow_dispatch` and nothing else, and both carry `concurrency` grouped on workflow + `github.ref` with `cancel-in-progress` guarded on `github.event_name == 'pull_request'` | `main` is protected, squash is the only merge method, and a branch must be up to date with `main` before it merges — so the commit that lands is the exact tree whose checks just passed, and a `push: branches: [main]` trigger re-proved the pull request rather than proving anything new. It was **20% of CI runs** on the day this was measured (2026-08-16). The one thing it did cover is a direct push to `main` bypassing the flow, which is now `workflow_dispatch` on demand rather than a standing cost on every merge; removing it also makes the `changes` job well-defined, since its merge-base needs `github.event.pull_request.base.sha` and that is empty on a push event. **Cancellation is the larger lever and is independent of the trigger**: only the newest commit on a branch can be the one that merges, so an older run's verdict is discardable by construction, yet both runs used to cost their full wall time. It matters most in `smoke.yml`, which runs on `windows-latest` at a 2x billing multiplier and was **47% of runner spend from 9% of the jobs** when that was measured (2026-08-16). **This row is that figure's one home, and it records what motivated the change rather than what is true now** — it predates this cancellation, the Linux smoke job and documentation-only gating, all three of which move it. `smoke.yml` does not repeat it: the multiplier is the durable reason to cancel, and the share was an input to the question of whether the Windows job earns its 2x. **That question is settled** — re-measured 2026-09-20 over 14 pull-request runs, the Windows job is 34.4% of all CI and Smoke spend, well over twice the Linux job's wall-clock at twice its rate, and it stays on every pull request because it is the only coverage of the NSIS installer, win-unpacked, the `.exe` apphosts and `WindowsCertificateStore`. The figures and how to re-take them sit on the job itself, where anyone asking why it runs at 2x is already reading. **The smoke suite carries no schedule, and the gap that opens is accepted rather than unnoticed**: a scheduled run's unique catch is environment drift — a runner image update, an Electron or Playwright bump, a transitive npm shift — but drift only matters at the moment something is about to ship, and a pull request is exactly that moment, so the next one pays the detection cost instead of a weekly `windows-latest` run paying it whether or not anything changed. `workflow_dispatch` is how a drift check is asked for deliberately, and the event guard on `cancel-in-progress` is what keeps such a run from being cancelled by an unrelated push to the same ref. **`smoke.yml`'s macOS job is the one job that never runs on a pull request**: it runs only when Smoke is dispatched with its `macos` input ticked, because macOS minutes bill at roughly ten times the Linux rate on a private repository, and `smoke-linux` already drives the non-Windows paths on every pull request. It is therefore not a merge gate, and a change that could break only the macOS package is caught when someone dispatches it, not when it merges. Coverage deliberately **stays on every pull request** despite being the third-largest line, and now gates there — cadence was the lever considered and rejected, because a threshold only means anything if it is checked on the change that would breach it |
| Dependabot pull requests run nothing until a repository variable says otherwise | `vars.RUN_DEPENDABOT_CI`, read by the `changes` job's `if:` together with `github.event.pull_request.user.login`; every other job in a `pull_request` workflow declares `needs: changes`; `app/scripts/check-workflow-rules.mjs` fails the build if one stops | These are triaged and batched into a single pull request rather than merged one by one, so CI on each is spend with no decision attached to it. **The gate refuses in a step rather than skipping the job, and the cheaper shape is wrong.** A job-level `if:` costs nothing, since `vars` and the event payload resolve before a runner is allocated — but **a skipped required check *satisfies* branch protection**, so a gated-off pull request reads green with every required context satisfied and a live merge button, having run nothing. Green is not an honest rendering of "deliberately unchecked", and this is the last place in the pipeline where a silent pass could reach `main`. `ci.yml` therefore fails a step, at one rounded-up minute per `pull_request` event; `smoke.yml` keeps the cheap job-level skip, because one red required context already blocks the pull request and a second buys nothing. Deciding inside that job's *steps* instead would cost a rounded-up minute per push to decide to do nothing, and twice over, since `smoke.yml` carries its own copy of the job. **That rounding is the whole cost argument and is easy to miss**: GitHub bills **each job** rounded up to the whole minute, and many jobs here finish well inside a minute, so a wall-clock total understates the invoice. Keyed on `pull_request.user.login` rather than `github.actor`, because on a re-run or a label event the actor is whoever acted rather than the author. Default-off with no variable created, since an unset variable is the empty string; `gh variable set RUN_DEPENDABOT_CI --body true` plus a re-run turns it on, with no new commit, because variables are read at run time. **The guard exists because this failure is invisible**: a job that forgets `needs: changes` runs anyway, and the gate still looks like it worked because every other job skipped, so the evidence of the bug is one line in a job list nobody reads. Planting all three defects — a dropped `needs:`, a gate condition missing half its expression, and a new `pull_request` workflow with no gate job — fails it each time. **Accepted consequence**: with every job skipped the required checks are satisfied, so a gated-off pull request reads green having never been tested. That is correct while these are closed rather than merged, and making it visibly red would cost a rounded-up minute per push for a signal nobody acts on |
| No Dependabot group claims a dependency twice, and every scoped package is named in full | Every group in the npm entry selects by `patterns` except `npm-runtime`, the only group claiming production dependencies; `npm-scripts` names its seven script utilities rather than sweeping up `dependency-type: development`; every `@scope/name` in `app/package.json` is listed under the group meant to hold it. `app/scripts/check-dependabot-groups.mjs` (in `npm run workflows:check`, so the parity group) fails the build if a dependency is claimed by more than one group or by none, if one is left relying on a `@scope/*` wildcard, if a group names a package that is no longer a dependency, or if a lockstep pair would be raised twice | **The grouping exists so a lockstep pair cannot land mismatched** — `vitest` with `@vitest/coverage-v8`, `playwright` with `@playwright/test` — and both ways that can fail are gated rather than written down, because neither is observable from a local checkout. **What is gated is the absence of the ambiguity, not its resolution.** A `dependency-type: development` catch-all claims every devDependency, including every member of the named lanes, so which lane wins rests entirely on Dependabot's precedence; with one claim per dependency, how it would choose stops mattering. That is the only form of this fix that does not rest on a model of the tool, and it is why **a newly added devDependency must be given a lane or the gate fails** — deliberate, and loud where the alternative is silent. **An exact string is not a glob**, so a lane set by one needs no theory of matching to be correct; the `@scope/*` wildcards stay for the unscoped names they already claim and are simply not what decides a scoped one. **Simulating the matcher is the rejected alternative, and it stays rejected**: a local model of first-match assignment is not evidence, because the behaviour is visible only in the pull requests Dependabot actually opens — so a simulation that agrees with the file confirms the file's assumption rather than the tool's behaviour. Adding a `patterns:` key *beside* a `dependency-type` would still be harmful, since Dependabot ANDs the two, while replacing the type with patterns is what removes the overlap; `@microsoft/signalr` is claimed by type, uncontested, in `npm-runtime`. **A lane change is provable rather than assumed**: editing `dependabot.yml` on the default branch forces an immediate re-evaluation — one minute, measured 2026-08-30 — and `@dependabot recreate` is the same lever aimed at one pull request. Only a dependency's *own* new version waits for the Monday schedule |
| A gated-off job's actions are unverified, and a mutation run that wrote no report skips the comment job | `mutation-diff` publishes a `has_report` output, set by a `find` over `StrykerOutput` after the check step; `mutation-comments` adds `needs.mutation-diff.outputs.has_report == 'true'` to the three clauses its job-level `if:` already carried | **The job is green whether Stryker ran or skipped, and nothing else tells the two apart.** Mutation is scoped to `Hl7.Core`, so a C# change anywhere else in `src/` takes `check.ps1`'s explicit skip path and writes no `mutation-report.json`; the `if: always()` upload then finds no files and — `if-no-files-found` defaulting to `warn` — produces **no artifact at all**, which a download cannot survive. Kept at **job** level with the other three clauses rather than moved into a step, so the `pull-requests: write` scope never materialises on a run with nothing to post. **The step has three branches rather than two, because this condition replaces a loud failure with a skip.** Its path is `$outputRoot`'s spelling copied out of `check.ps1`, as the upload step's `path:` already is, so a two-branch version would report `false` if that root moved and the job would then stop running for every pull request in silence. A report found anywhere else under `tests/` is therefore an error, leaving `false` to mean only that nothing was written; the trap is in `code-review.md`. **An action inside a variable-gated job is verified by nothing** — a green run never started it — which is the limit on `coding-guidelines.md`'s licence for grouped action majors, and the reason this condition is observable only on a run and not under `check.ps1` |
| CI jobs are merged where per-minute rounding dominates, and job names state intent rather than mechanism | `scans` runs the parity, duplication and secrets groups in one job; job names state the work rather than the tool (`Backend Checks`, `Repository Scans`, `Dead Code Analysis`, `Smoke Test`) and those strings are the required-status-check contexts on `main` | **One job per group is the shape this rejects, and per-minute rounding is why.** GitHub bills each job rounded up to the whole minute, and those three groups are seconds of work each, so three jobs bill three minutes on every push where one bills one. **The argument turns on "seconds rather than minutes", not on any timing**, which is why no timing is written here: a copy of them in `ci.yml` read several times too slow a fortnight later while the conclusion still held. The saving is specific to **sub-minute** jobs: two jobs that each bill a little over a minute bill the same merged as apart, so combining them would achieve nothing, and `Backend Checks` and `Dead Code Analysis` are genuinely slow rather than rounding-bound. **It costs no pipeline latency**, because that lane runs alongside `Dead Code Analysis`, which is the critical path either way. What merging does cost is that one failure stops the job and hides the rest, which separate jobs gave for free — bought back with `!cancelled()` on the later steps. **Jobs merged, groups not**: each step is still a real `check.ps1 -Group` invocation, so a contributor runs what CI runs, `check-workflow-parity.mjs` still holds, and CONTRIBUTING.md §6's inventory is untouched. Names carry no parenthetical — a job named `Duplication (jscpd, gated at zero)` states its tool and its severity in the one place neither can be acted on, while the run itself says both. The rule the set settles on is **clear intent, no implementation detail** — `Repository Scans` rather than `Parity, jscpd & gitleaks`, and **names are distinct without a parenthetical wherever one is a required context**. The `CI /` and `Smoke /` prefixes disambiguate for a reader but not for branch protection, which matches the bare job name: two jobs called `Evaluate Change Scope` produced two identically named check runs on one commit, which is why they are `Evaluate CI Scope` and `Evaluate Smoke Test Scope`. `Mutation Testing (Changed Code)` keeps a suffix for the same reason against the monthly full run. **The names are load-bearing**: branch protection matches contexts by string, so renaming, merging or splitting a job silently blocks every pull request until the protection rule is updated in the same change |
| A tool a gate runs is a pinned dependency, never a fetch resolved while the job runs | jscpd is an `app/` devDependency reached through `npm run duplication`; gitleaks is a version-pinned binary the workflow downloads; nothing in `scripts/` calls a bare npx, and the `docs` group's grep holds `.claude/skills`, `.agents/skills` and `scripts/` to `npx --no-install` | **A fetched tool is a different tool.** Naming a version on the command line looks like a pin and is not: it resolves and downloads at run time, so the gate's cost is set by the registry rather than by this repository, and the checkout most likely to run a procedure step by step — a fresh worktree — gets whatever is served. The quiet case is a fetched Prettier major reformatting every file it is handed, which CI then rejects; the loud one is the spread the timeout row records. **The pin is the lock file, not the range**: the version `app/package-lock.json` records is what `npm ci` installs whatever caret range `app/package.json` states, and Dependabot owns the bump — which is also why jscpd stays on the 4.x line, since 5.x is a Rust rewrite and this gate reads the 4.x report's clone list. **Any jscpd bump, minor included, is verified by reading its report back rather than by the step's exit code**, because the gate counts the clones the report lists and a report that lists none passes: after the bump, the allow-listed pairs `check.ps1` names should still be found. `Invoke-Duplication` refuses a report with no `duplicates` list at all, so a renamed key fails loudly, but a report that still has the key and has stopped detecting what it used to cannot be caught by the step itself. **Reached through an npm script rather than by binary path**, so knip can see the dependency is used and so the invocation is one string rather than a shim per platform. The rule is executable rather than written down, and the guard is self-checked: a negative lookahead with a typo inside the group accepts everything and reports a clean tree, so the step plants both a bare call and a pinned one and asserts it reports exactly the first |
| jscpd's `minTokens` stays at 60, and a reported clone is never cleared by raising it | `.jscpd.json` `minTokens: 60`; a clone that is only interface-conformance shape goes on the reasoned `$allowed` list in `check.ps1` | **A coarser detector does not calibrate the gate. It switches the gate off while it still prints pass.** Measured on 2026-07-30: at `minTokens: 100` the scan reported zero clones across every file it read, which would also have excused frontend duplicates of 17 and 19 lines that were worth extracting. `.jscpd.json` is JSON and cannot carry this reason beside the value |
| A job's timeout is sized against its slowest observed run, not its typical one | `scans` is `timeout-minutes: 5`, well above the slowest run of the pinned arrangement across ordinary pull requests | **What varies is the install, not the scan.** Every tool either group runs is a pinned dependency rather than a fetch, so `duplication` and `docs` share one conditional `npm ci` and nothing resolves a version while the job runs; `actions/setup-node` caches that install, though a cold cache still reaches the registry — which is what the slowest reading is: the run whose lock file changed and so missed the cache. The guard keeps several times that, which is the shape the other small jobs have. **A guard with no room for the bad end reads as a broken check**, because a timeout cancels a step and so names no check and no file, which is the shape `mutation.yml`'s guard had too. **Readings, not reasoning, is what sizes one down — taken on the arrangement that is running**: readings taken while jscpd was still fetched from the registry at run time measured an arrangement that no longer exists, and a 10-minute guard fired twice in an hour under it. **The tempting cause is not the established one**: `actions/setup-node` keys its cache on `app/package-lock.json`, so a lock change does miss it — but under the old arrangement the fastest run had the same lock and the same absent entry as the two that timed out, so the cache never explained that spread and nothing here should be read as saying it did |
| Coverage gates on both sides, riding along with the test run that already happens | The frontend group runs `npm run test:coverage` as its test step, thresholds in `app/vite.config.js`; the backend group clears `TestResults`, merges its nine per-project reports with ReportGenerator and checks the union, floors in `check.ps1` | **No separate coverage group or job**, which is the decision that matters: a `Code Coverage` job ran the whole vitest suite a second time, instrumented, having already run it uninstrumented in `Frontend Checks` — about 222 billed minutes a day for a second execution of the same tests. Folding it in costs one distinction, that a red check now says `Frontend Checks` rather than naming coverage, and buys back a whole job. **The numbers live only in the file each runner reads** — four in `app/vite.config.js`, two in `check.ps1`'s backend group — because repeating them across CLAUDE.md, CONTRIBUTING.md and the guidelines would make every adjustment a multi-file edit whose copies drift. Two homes rather than one is forced: vitest reads its own config, and the backend's check is a script step. Each floor sits about two points under its measured figure, so a refactor that moves a branch does not fail a build for no defect. **The backend figure had to be merged before it could be gated at all**: `--collect:"XPlat Code Coverage"` writes one report per test project, each covering every assembly that project loaded, so the nine double-count shared code — the union reads **65.3% lines and 74.8% branches** where a naive sum of the same nine reads **44.4% and 37.9%**, understatements of 21 and 37 points. Gating on what was already being uploaded would have gated on that error. **`TestResults` is cleared before each run**, because `--collect` writes a new GUID directory per run and never removes the old ones; this checkout had accumulated 1,971 reports going back weeks, and a merge over them measures history rather than the commit under test. Lines and branches only on the backend against the frontend's four — that asymmetry is what each toolchain reports, not a policy choice |
| CodeQL runs weekly through `check.ps1`, and a finding never fails the run | `check.ps1 -Group codeql` builds a C# database from a traced, non-incremental Release build of the solution and a JavaScript/TypeScript one scoped by `.github/codeql/codeql-config.yml`, analyses both with the default code-scanning suite and writes `codeql-<language>.sarif`; `monitoring.yml`'s `CodeQL` job installs the CLI with `setup-codeql`, calls the group and uploads each file with `upload-sarif`, holding `security-events: write` and nothing beyond the workflow's `contents: read` | It asks the question nothing else in the pipeline asks: whether untrusted input — a frame off a socket, an HTTP request — reaches a file path, a process or a query. **The group fails when the analysis cannot run and never on a result**, because a result already has a home with an owner and a state, the repository's code-scanning alerts; failing on one as well would turn a scheduled run red over something already tracked, and a red check that is expected to be red trains the eye past the one that is not. **Weekly, beside the dependency scan, rather than on pull requests**: a pull request check would go red for results that change did not introduce, which is a check nobody owns. **It runs through `check.ps1` like every other check**, so `check-workflow-parity.mjs` keeps no exemption for it: the workflow provisions the CLI and uploads, and the build and analysis are the script's. Code scanning is free because the repository is public; on a private one it needs GitHub Advanced Security, and without it the upload fails on every run, which would leave this job permanently red — so a move back to private takes this job with it |
| The C# analysis carries this repository's own sources, sinks and summaries | `.github/codeql/csharp-models`, a model pack of `sourceModel` rows and `IPath` `summaryModel` rows, and `.github/codeql/csharp-queries`, whose `synapticlens/cs/path-injection-io-abstractions` is `cs/path-injection` over `System.IO.Abstractions`; `check.ps1 -Group codeql` passes both to the C# `database analyze` beside the default suite, and `CodeQLModelsNameRealMembersTests` fails when a row names a member that is gone or uses a shape CodeQL ignores | **Without them a C# result of zero meant nothing, at both ends.** *Sources:* CodeQL marks `TcpClient.GetStream()` and Kestrel's `Request.Body` remote and loses TCP bytes at the first `ReceiveAsync(temp)`, because a `byte[]` passed as a `Memory<byte>` is a conversion and taint written through it does not reach the array; its UDP row names `UpdClient`. So the sources sit where every codec hands up a whole message — `ReceiverEndpoint.HandleAsync`'s message, and every read of `SendResult.RawResponse`. A source's output may be `ReturnValue`, `Argument[n]` or `Parameter[n]` and nothing longer: `ReturnValue.Property[…]` and a callback's `Argument[1].Parameter[0]` are valid syntax that mark nothing, which is why the test checks shape as well as names. *Sinks:* `cs/path-injection` lists System.IO's `File`, `Directory`, `FileStream` and `StreamWriter` in QL with no models-as-data hook, and every file here goes through `IFileSystem`. The repository's query keeps the standard sanitizers but one: a boolean check on a path sanitizes it unless listed as weak, and the standard list knows neither `IFile`/`IDirectory.Exists` nor `string.IsNullOrWhiteSpace` (it spells it `IsNullOrWhitespace`), either of which would end every flow here at its first guard. *Summaries* carry taint through `IPath` as CodeQL's own rows do through `System.IO.Path`. **The Api's request parameters are remote sources too, and the trust decision about them is made per value, in the code.** A folder or file the user chose — the library folder, an import path — arrives over the loopback, token-guarded API and is wrapped in `LocalUserPath` at the endpoint, whose documentation states that boundary; the query treats a value passed to that type as a barrier, and treats `IPath.GetFileName` as one too, because a leaf joined to a folder cannot climb out of it (a bare `..` names the parent folder itself, never a file in or beyond it). `CodeQLBarriersNameRealTypesTests` fails when a type a barrier names is gone. **Dismissing the alerts on GitHub is the cheaper shape and is wrong**: the reason would live only in GitHub's state, outside the repository, and an edit to those lines raises them again. Declaring the Api's request parameters trusted wholesale is wrong the other way, because it would also hide a request path that reaches a file call with nobody having decided it is the user's own |
| Prose is a check group, so a documentation-only pull request runs it instead of two full jobs | `check.ps1 -Group docs` (in the default set) holds `docs:check` and the skills `npx` grep, moved out of `frontend` and `backend`; `ci.yml` runs it as a step of `Repository Scans` and gives `backend` and `frontend` the `if: docs_only != 'true'` that only `deadcode` carried; `app/scripts/check-docs-scope.mjs` gates the arrangement | **The defect was granularity, not selection.** Measured on a pull request of 2026-08-27 whose only change was one `SKILL.md`: `docs_only` was correctly `true` and four jobs skipped, while **Backend Checks and Frontend Checks ran in full** — because the scoping was job-level while the checks prose can break were a handful of steps inside those jobs. Skipping them as they stood would have been wrong, which is the trap: each held the only check that reads a prose change. So the steps moved instead, on the rule that **a step belongs to the group whose subject it validates, not the one whose toolchain it borrows** — both are text greps needing no build, which is the only reason they were where they were. **Two more gates read Markdown and did not move**, and are subtracted from `isDocsOnly` instead, each by the gate that owns it: everything under `app/`, because Prettier formats Markdown and `format:check` covers that tree, and `docs/reference/conformance-traceability.md`, because the conformance suite regenerates and diffs it. Exclusion rather than relocation because the alternative was a second Prettier invocation and a compiled test in a five-second group; being excluded only ever means the full set runs, so the filter stays fail-safe. Checked and cleared as unable to read prose: jscpd (`.jscpd.json`'s `format` list has no Markdown), knip, InspectCode, `i18n:check`, `lint`, the in-source-suppression grep, and every frontend test touching Markdown, all of which use fixtures rather than the tree. `secrets` **can** be broken by a credential in a `.md` and already ran on these pull requests. **A step of `Repository Scans` rather than a job of its own**, on the same per-minute rounding argument that merged that job in the first place: a dedicated job costs a rounded-up billed minute on every pull request *and* a ninth required-status-check context, while `Repository Scans` is the one job that never skips and is not on the critical path (Backend and Dead Code are the long jobs). It runs last there because it is the only step that installs — `check-ai-config.mjs` parses skill frontmatter with `yaml`, so the group opens with the dead-code group's conditional `npm ci`. **The bargain is gated, because both halves of it fail silently**: `check-docs-scope.mjs` asserts that some job no `docs_only` condition can skip still invokes `-Group docs`, and that `Invoke-Docs` still runs the two checks it is vouching for — an emptied group still reads as gating to `check-gate-inventory.mjs`, and a deleted workflow step is one fewer line. Same shape as `parityRunsTheScript`, and it runs in the `parity` group so it is never itself skipped. **The skipped contexts still report "skipped", which satisfies branch protection** — as `Dead Code Analysis` has since it was added, so no protection rule changes |
| The backlog is GitHub Issues, and an issue is not an assignment | Labels for area, kind and status (`CONTRIBUTING.md` §8), one issue template per kind in `.github/ISSUE_TEMPLATE/` with blank issues off, and `Closes #N` in the pull request that ships one; the scheduled-run reporter labels its own reports `scheduled-failure` | Several sessions work the repository at once, in worktrees and in the cloud, and every one of them finds things. **A local, untracked file is the reachable alternative, and it only works for the checkout that holds it**: a worktree has no copy and a cloud session cannot see it, so every finding has to travel through whoever holds that checkout, and two sessions appending to one file lose each other's entries with no conflict raised. An issue is one record per item, readable and writable from any checkout through `gh`, and `Closes #N` ties it to the change that ships it, which a file could only do by hand. **A Project board is the heavier alternative and buys nothing for one maintainer**: its fields duplicate what labels already say, and a board is one more place for status to disagree with the issue. What opening issues to every session must not do is turn a finding into an assignment, so an issue is information in the same sense a message from another session is — the maintainer prioritises and assigns. **A priority label is the reachable alternative and records nothing here**: every session writes to GitHub with the maintainer's credentials, so the label cannot show whether the maintainer set it or a session guessed it while filing, and what cannot move yet already carries `needs-decision`, `blocked` or `watching` — what the maintainer wants next is assigned instead. The reasoning behind a fix still lands in a tracked doc before the issue closes, because nobody reading the code searches closed issues |
| Task worktrees are nested in the hub at `.claude/worktrees/<kind>-<name>`, and the hub's tools stop at them | `npm run worktree` (`app/scripts/new-worktree.mjs`) creates them and refuses while the hub does not ignore `.claude/worktrees/`; `check-ai-config.mjs`, `check-doc-refs.mjs` and `measure-docs.mjs` skip a directory holding a `.git` entry; `.gitleaks.toml` excludes `^\.claude[\\/]worktrees[\\/]`; `npm run fleet` passes `:(exclude)` pathspecs for nested trees; `check-worktree-layout.mjs` (the `parity` group) holds the ignore entry, a dependency-free root `package.json` and `root = true` in `.editorconfig`, judging the `.gitignore` in a scratch repository because Claude Code also writes the pattern into a clone's `.git/info/exclude`, which would pass the check on that machine with the tracked line gone | **Claude Code puts worktrees there itself** — `EnterWorktree` and the desktop app create them under `.claude/worktrees/`, and `EnterWorktree` with `path:` moves a session that is already in a worktree only to another tree under that directory — so a layout anywhere else is one the runtime cannot move between. **A sibling folder beside the hub is the reachable alternative**, and its one real advantage is that nothing walking the hub can reach it; the cost is that the hub's tools must now stop at a tree, and each leak found was fixed where it starts rather than by a list of exceptions. **A tree is told apart by its `.git` entry rather than by its folder's name**, so a walker stops at any checkout wherever it sits; `gitleaks dir` reads the disk and not `.gitignore`, which is why it needs its own exclusion, and that one is **anchored at the scan root** because a tree's own path holds the same segment — matched anywhere, it would exclude every file of a tree scanning itself. **The reverse direction is three facts, each measured**: node resolves a package by walking up, so a tree with no install of its own resolved a package planted in the containing checkout's root `node_modules`, which stays harmless only while the root package declares nothing; an `.editorconfig` lookup stops only at `root = true`; and everything else found by walking up — tsconfig, ESLint and Prettier config, `Directory.Build.props`, `global.json`, the tool manifest (`isRoot: true`) — is found in the tree's own checkout before the hub's. **What it costs**: the hub holds every tree, so deleting or re-cloning it, or `git clean -x` in it, deletes them; and a Claude Code session in a tree also loads the hub's root `CLAUDE.md`, because Claude Code reads one from every directory above the working directory, and no tracked setting can exclude only the hub's copy when the hub's own session needs the same file |
| The hub is kept clean by the worktree rule and the fleet survey, and no hook refuses a hub write | Each task works in a worktree from `npm run worktree`; `npm run fleet`'s hub row shows the hub's branch and dirty count; the tracked `.claude/settings.json` holds the attribution switches and the cloud setup hook, and `check-ai-config.mjs` refuses a tracked `permissions` block or a committed `settings.local.json` | **When sessions share a checkout, one session's branch switch or commit carries another's uncommitted edits** — and the worktree rule is what keeps sessions out of the shared checkout. **Guarding the hub with a hook that reads each command and refuses hub writes is the reachable alternative, and it costs more than it saves.** To refuse `git switch` in the hub it has to know which directory each git call runs in, which means modelling Bash and PowerShell by hand — `cd` and `git -C` across separators, heredocs, here-strings, one shell handing a command to the other — and every pass over such a reader finds another spelling it misreads. Each misreading is a refusal of real work in a worktree or of the hub's own job, and a hook that refuses what it cannot judge blocks every tool in every session of the clone, while one that allows it is not a guard. **What it would guard against is an accident, not an adversary**: no session is trying to write to the hub, so the worktree rule already covers the case, and a write that slips through is a dirty or off-`main` hub that the next survey shows. **It would only ever run for Claude Code** — Codex, Copilot and a person at a terminal read the same rule and nothing enforces it for them — so it cannot make the rule hold, only make it hold for one runtime at the price of that runtime's false refusals. **A git hook in `.git/hooks` is the other reachable alternative and is weaker still**: it is per clone and untracked, `post-checkout` runs after the switch it would object to, and nothing stops an edit to a file |
| `package.ps1` stops at the first failed native command; `check.ps1` deliberately does not | `$PSNativeCommandUseErrorActionPreference = $true` in `package.ps1`, behind a null check that refuses to start without it; `check.ps1` keeps `Invoke-Step`'s by-hand `$LASTEXITCODE` checks | **`$ErrorActionPreference` does not cover native commands, and `package.ps1` is nothing but native commands** — `dotnet` and `npm` never throw, they only set `$LASTEXITCODE`, so none of its four calls was checked and every failure ran on into steps that could not work. The reported symptom was always the wrong thing: a refused `npm ci` (a dev server holding `lightningcss-win32-x64-msvc` via `@tailwindcss/vite`) surfaced four steps later as `'vite' is not recognized`, then as `'playwright' is not recognized` in the smoke step after it — two red gates, one root cause, neither message naming `node_modules`. **A failed publish is worse and was found while fixing this**: with `publish/api` absent, electron-builder treats a missing `extraResources` source as a *warning*, so packaging ran to completion and produced an **NSIS installer containing no backend at all**, caught only by the apphost verification at the foot of the script. "It packaged" and "it packaged something startable" were already known to be different facts; this is how far apart they can get. **The language feature rather than a hand-rolled `Invoke-Native`**, because it covers all four calls and every future one, where a wrapper covers only the calls someone remembered to wrap. **The null check is the load-bearing half**: on a pwsh without the preference the assignment would quietly create an ordinary variable and do nothing, leaving the guard silently absent — the same shape as the bug — so the script refuses to start instead, and `CONTRIBUTING.md` §1 now lists `pwsh` as the prerequisite it always was. **`check.ps1` is the opposite case on purpose**: `Invoke-Step` must *continue* past a failure to run the remaining steps and report them all, so it checks by hand. Linear pipeline versus result table — same hazard, opposite requirement, which is why the two scripts now differ where they used to agree by omission. Both plants were run and watched: a bogus `-Runtime` stops at the publish having never reached the renderer stage, and a corrupted `package-lock.json` stops at the install with the diagnosis rather than reaching `npm run dist` |

---

## 4a. Simulator ⇄ Receiver Parity (first-class principle)

The Simulator and Receiver are treated as **two directions of one capability**, not two separate features. They are kept in **lock-step**: every non-direction-specific concern is implemented **once** in a shared location and consumed by both, so a feature added to one is structurally present in the other. This prevents the two from drifting as the app grows.

### Shared building blocks (implement once, use in both)
| Concern | Shared home | Used by |
|---|---|---|
| Transport (protocol/role/TLS) | `Core` transports + `TransportOptions` | both |
| Certificate selection | `Core.ICertificateSource` + `GET /api/certificates` | both |
| HL7 framing & ACK | `Hl7.Core` codecs (`AckParser`/`AckBuilder`) | both (egress vs ingress of same codec) |
| Live feed event + batching | host batcher → SignalR (`MessagesSent`/`MessagesReceived`), one named item type per direction | both |
| Live feed read-back | `Core.RecentItems<T>` on each instance → `GET /api/{streams,receivers}/feed` | both, re-read on every transition to connected |
| Feed UI | shared `shared/MessageFeed.tsx` | `simulator/LiveStreamView` + `receiver/ReceivedStreamView` |
| Live feed wiring | shared `shared/useLiveFeed.ts` — buffers, retention, subscription, read-back and the merge of the two, open row, columns, filter, aggregate merge | both stream views, each naming its own event, read-back, fetch and source labels |
| Transport config UI | shared `shared/TransportConfigForm.tsx` | `SimulatorWorkspace` + `ReceiverWorkspace` (each hosts it directly) |
| Batch start/stop UI | shared `shared/StartStopAllBar.tsx` | both workspaces |
| Live instance list | shared `shared/useLiveInstanceList.ts` — the fetch, a re-fetch on each lifecycle event and a debounced one on message activity, and a selection that always resolves to a real row | both workspaces, each naming its own events |
| Message inspection | shared `shared/MessageViewer.tsx` + `GET .../messages/{index}` | both |
| Multi-endpoint lifecycle | `Core.StreamCoordinator` pattern (registry, status, start/stop) | `StreamManager` + `ReceiverManager` |
| Analysis | `Hl7.Analyzer` over the shared `ImportRegistry`, rendered by the Validator tab | simulator templates + receiver captures |

### Parity matrix (capabilities mirror across directions)
| Capability | Simulator (send) | Receiver (receive) |
|---|---|---|
| Transports | TCP/UDP/HTTP | TCP/UDP/HTTP |
| TCP role | Client **or** Server | Client **or** Server |
| Encryption + mTLS | yes (store certs) | yes (store certs) |
| Multiple concurrent endpoints | many streams | many receivers (distinct ports/remotes) |
| Batch start/stop | shared `StartStopAllBar` (Start All/Stop All) | shared `StartStopAllBar` (Start All/Stop All) |
| Live message feed | `LiveStreamView` | `ReceivedStreamView` |
| Feed read back after a connection that was not up | `StreamInstance.RecentSends` → `GET /api/streams/feed` | `ReceiverEndpoint.RecentReceived` → `GET /api/receivers/feed` |
| Per-message inspection | `MessageViewer` | `MessageViewer` |
| File ↔ wire | import file → send | receive → capture file |
| Analyze the message set | template → Validator tab (or the API) | promoted capture → Validator tab (or the API) |
| ACK handling | parses ACKs; the feed shows the code read back | builds ACKs; the feed shows the code sent |
| Instance controls | one button following the state (Start, Pause or Resume) plus Stop, disabled when there is nothing to stop | one button following the state (Start or Stop) — a receiver has no pause |
| Lifecycle transitions | the Simulator table below, pinned by `StreamTransitionTests` | the Receiver table below, pinned by `ReceiverTransitionTests` |

### Lifecycle transitions (one table per direction)

**One rule decides every cell.** An action whose end state already holds is a no-op answered `204` — a start of a
live instance, a stop of one that never started, a pause of a paused stream. An action that needs a different
state is refused with an `InvalidStateRefusal` (`409`) carrying a kind and the `status` that blocked it. **Answering
`204` having done nothing is what neither side may do**: the renderer refreshes on success, so a silent no-op
reads as an action that worked beside a list that did not change. An unknown id splits the same way — stop,
pause, resume and remove tolerate one, because what they ask for already holds of something that does not exist;
an action that has to find its instance refuses one by name (`UnknownStream`, `UnknownReceiver`).

*Live* is one definition per side, read by every guard: `StreamInstance.IsLive` (Listening, Running, Paused) and
`ReceiverEndpoint.IsLive` (Listening, Connected). A Client-role instance still dialling reads as the status before
its start, so neither guard can see it; the instance already owns the endpoint it is dialling, so a stop
releases it. Creation in a workspace that is not open is refused on both sides with `UnknownWorkspace` (`404`) by
the Api, which owns workspaces: an instance there would be listed by no tab and stopped by nothing.

**Simulator** — at rest means Idle, Scheduled, Stopped, Complete or Error:

| Action | Moves | No-op in | Refused in (kind) |
|---|---|---|---|
| Schedule | at rest → Scheduled, or Error when the schedule carries a blocking warning | — | live (`StreamNotStopped`) |
| Change source | at rest, status unchanged | — | live (`StreamNotStopped`) |
| Change connection | at rest, status unchanged | — | live (`StreamNotStopped`) |
| Start | Scheduled, Stopped, Complete, Error → Running, or Listening in Server role | live | no schedule (`ScheduleRequired`), a blocking warning (`BlockingTimingWarnings`), no connection (`TransportRequired`) — each with the stream's `name` |
| Pause | Running → Paused | Paused | everything else (`StreamNotRunning`) |
| Resume | Paused → Running | Running | everything else (`StreamNotRunning`) |
| Stop | live, or a start still binding or dialling → Stopped | Idle or Scheduled with no start in flight, Stopped, Complete, Error | — |
| Start All | each stream as Start | live streams | the whole request, before any stream starts, when one at rest would be refused |
| *Peer closes* | Running → Error (`PeerClosed` over TCP, the operating system's text otherwise) at the next send; Paused waits for Resume | — | — |

**Receiver:**

| Action | Moves | No-op in | Refused in (kind) |
|---|---|---|---|
| Change connection | Idle, Stopped, Error, status unchanged | — | live (`ReceiverNotStopped`) |
| Start | Idle, Stopped, Error → Listening in Server role, Connected in Client role, or Error when the bind fails | live | — |
| Stop | live, Error, or a start still binding or dialling → Stopped | Idle with no start in flight, Stopped | — |
| Start All | each receiver as Start | live receivers | — |
| *Peer closes* | Connected → Error (`PeerClosed`), giving up the start's claim so Start dials again | Listening: the listener goes on accepting | — |

**A peer closing is the one row that is an event rather than an action**, and it ends in Error on both sides
rather than Stopped. Stopped means the operator stopped the instance, and the two directions name one event the
same way. Error is also what a receiver's start already knows how to leave: the failed run gives up its claim,
and the next start lets its endpoint go. A Client-role receiver's dial is its only connection, so its receive
loop returning — which is what every codec's loop does when the peer closes — means the receiver is no longer
connected. A Server-role receiver only loses that one peer.

**Where the two differ, and why each difference is direction-specific:**

- **A receiver learns of a peer's close at once, and a stream at its next send.** A receiver is always reading,
  so the close arrives as the end of its loop. A stream reads only while it waits for an acknowledgement, which is
  where the TCP codecs turn a zero-byte read into `PeerClosed` rather than `NoAck` — `NoAck` would count a
  message as sent to a peer that is gone, and leave the stream Running, or Complete after its last message. A
  close in a gap between messages, or while the stream is paused, is found by the next send, because reading the
  socket in between would contend with the read that owns the acknowledgement.

- **Schedule, source, pause and resume are the Simulator's alone.** They are replay: a receiver has no schedule to
  hold, no set to send, and no timeline to pause. Listening refuses a pause for the same reason — a Server-role
  stream's clock starts when its peer connects, so there is nothing yet to hold.
- **Only the Simulator checks a start before making it**, because only a stream can be started with nothing to
  send. That is also why only its Start All has a first pass: every stream at rest is checked before any starts,
  since a refusal found halfway would answer a conflict for a request that had half happened. A start that fails
  *once attempted* — a dial nobody answers, a bind that fails — stops neither side's Start All: its reason is on
  its own row, the rest start, and the Simulator then rethrows the first such failure so the request answers as a
  single start would.
- **A stop leaves a stream's Error and Complete standing and settles a receiver's Error to Stopped.** A stream's
  Error is not only a failed run — it is also the verdict on a schedule with a blocking warning, which a stop does
  not resolve — and Complete says every message was delivered, which a stop must not overwrite. A receiver's Error
  is only ever a failed run. Both start from Error: a receiver lets go of the endpoint the failed run kept
  (`EndAsync`, shared with the stop) and starts afresh.

> **Maintenance rule**: any change touching one direction's transport, feed, config, cert, or inspection behavior must be evaluated against the other. A shared building block changes both at once; if a change can only live in one domain, it must be justified as genuinely direction-specific (e.g., replay timing, which has no receive analogue).

---

## 4b. Workspace / Tab Model

The UI is not a fixed set of tabs — it is **N user-spawned workspace tabs**, each an independent instance of one workspace **type**. Four types ship a UI today: **Simulator**, **Receiver**, **Generator** and **Validator**. The user opens as many as they need ("+" → choose type), in any mix (e.g., three Simulator tabs + two Receiver tabs). (There is no Analyzer type: the Validator tab is where a set is examined, and it renders the analyser's compliance rollup alongside the per-message findings. `WorkspaceType.Analyzer` stays reserved and unused.)

A workspace type is registered in three places, all of which a new type must touch: `workspace/workspaceTypes.ts` (the chip and icon), `workspace/WorkspaceHost.tsx` (the component), and `common.types.<type>` in i18n (the name and description). A fourth is easy to miss and has no visible failure — `WorkspaceType` in `Api/WorkspaceManager.cs`, the enum `POST /api/workspaces` binds to. A type the backend does not know fails to bind and the tab silently never opens; `WorkspaceTypeInfo.type` is therefore typed from the generated contract, so `npm run typecheck` catches it.

### Tab properties
- **Type** — chosen at creation; fixed for the tab's life; shown as a clear badge/icon + color on the tab
- **Display name** — user-editable (double-click to rename); defaults to e.g. "Simulator 1", "ADT feed", "Lab capture"
- **Isolated state** — each tab owns its execution state; closing a tab tears that state down (with confirm if it has running streams/receivers)
- **Closing the active tab hands over to its right-hand neighbour**, falling back to the left when the rightmost
  was closed — the convention browsers and editors share. It used to select the *last remaining* tab, so closing
  a middle one jumped to the far end; that was never a decision, just what the code did, and it went unnoticed
  because `useWorkspaces.close` was covered by neither suite until the coverage read found it

### State scoping (the key boundary)
- **Per-workspace (isolated)**: a Simulator tab's streams + connection config; a Receiver tab's receivers. Two tabs of the same type never share or interfere.
- **App-global (shared)**: the **source library** (`ImportRegistry` — imported files + promoted captures + generated sets) and the certificate list. Sources are read-only reference data, so any tab can pick one (a capture promoted in a Receiver tab is selectable in a Simulator tab, and is what the Validator and Generator operate on).

### Backend scoping
- Each tab gets a `WorkspaceId` (GUID) on creation; a `WorkspaceManager` (Api) tracks `{id, type, displayName}` and disposes a workspace's resources on close
- Stream/receiver resources are **tagged with their owning `WorkspaceId`**; list endpoints filter by it; **every SignalR event about a stream or receiver carries `workspaceId`** so each tab updates only from its own events. `SourcesChanged` is the one event without it, because the library it announces is app-global
- `StreamManager`/`ReceiverManager` partition instances by `WorkspaceId` (a tab's "Start All" affects only that tab's streams)

---

## 5. Data Models

### `Workspace`
```csharp
record Workspace(
    Guid WorkspaceId,
    WorkspaceType Type,       // Simulator | Receiver | Generator | Validator (| Analyzer, reserved and unused)
    string DisplayName        // user-editable
);
```
`StreamDescriptor` and `ReceiverDescriptor` each carry the owning `WorkspaceId`; SignalR event payloads include `workspaceId`.

### `ParsedMessage`
```csharp
record ParsedMessage(
    int Index,
    string Raw,
    Dictionary<string, List<string[]>> Segments,  // segId → fields → components
    string MsgType,           // e.g. "ADT^A01"
    DateTimeOffset StartTime,
    DateTimeOffset? EndTime,
    TimeSpan? Duration,       // EndTime - StartTime if both present
    int ByteLength
);
```

### `ValidationResult`
```csharp
record ValidationResult(
    int MessageIndex,
    Severity Severity,          // Error | Warning
    string RuleName,
    string Segment,
    int? SegmentOccurrence,     // 1-based over segments sharing the id; null where none is meant
    int? FieldIndex,
    string Detail
);
```
`ValidationResult.SegmentOccurrence` says **which** OBX (or NTE, or PRT) the finding is about, counting segments
that share the id in document order. Null where no single occurrence is meant: a segment reported *missing* has
none, and neither does a claim about a segment name as a whole. Device messages carry twenty or more OBX, so
without it a defect repeated down an observation list is several findings identical in every respect.

It is a **required** parameter rather than a defaulted one, on the same reasoning as `ImportRegistry.Add`: the
failure mode is a site quietly omitting it, and a default makes omission the easy path. The number is derived
**once per message** and handed to both walks over the ordered segments, since a counter kept privately in each
is the one that eventually numbers a segment two ways.

### Target warnings — `Hl7Standard.TargetWarnings()`
A conformance target can name something this build cannot honour: a profile or content module id the catalogue
does not answer to, a module carried on a profile that does not host it, or — `TargetWarningKind.ProfileNotDefinedOverVersion` — a
profile applied over an HL7 version other than the one its transactions are defined over. That last kind is
unlike the other three: nothing is missing, the target is applied in full and the verdict is real, but the claim
is incoherent.

A `TargetWarning` is always a **Warning and never a refusal**: the batch completes, no verdict changes, and
comparing one message set under two targets is what the Validator is for. It carries **no prose** — only a kind
and the offending id — so the renderer composes the sentence through i18n from the same catalogue the profile
picker uses.

It rides on the response (`TemplateValidatedResponse`, `GeneratedSetResponse`, `AnalysisResult`,
`StreamCreatedResponse`, `ReceiverStartedResponse`) because a target's shortfall belongs to no message in the
set, and a wrapper is used rather than a field on a descriptor, since the *listing* endpoints return those same
descriptors and a request-level fact means nothing there. It is also **recorded on the source it produced** —
`ImportEntry` carries it and `TemplateSummary` reports it per row — so a library row cannot quote error counts it
is unable to qualify. Every site reads the **resolved** target (`validator.Standard.TargetWarnings()`), never the
request, which is why the stream path reads `StreamInstance.Standard` rather than `CreateStreamRequest.Standard`.

### `StreamDescriptor`
```csharp
record StreamDescriptor(
    string StreamId,
    Guid WorkspaceId,
    string Name,              // user-set; defaults from source filename
    string TemplateId,
    int MessageCount,
    StreamStatus Status,      // Idle | Scheduled | Listening | Running | Paused | Stopped | Complete | Error
                              // Listening: Server role, bound and waiting for a peer
    int LoopNumber,
    IReadOnlyList<FieldSubstitution> Substitutions,
    TransportOptions? Transport,
    int? BoundPort,           // while a Server-role stream listens; null otherwise
    FailureReason? Failure    // why it last failed, named where ours; cleared when started again or stopped
);
```

### `SendSchedule` (Core — protocol-agnostic)
```csharp
record SendSchedule(
    SendSlot[] Slots,         // {SourceIndex, OffsetMs, Payload (byte[])}
    long CycleDurationMs,
    long WrapGapMs,
    long MaxRawGapMs,
    int CappedGapCount,
    TimingWarning[] Warnings
);
```
The HL7 `Hl7ScheduleBuilder` produces this from `ParsedMessage[]`; the Core `ScheduleExecutor` consumes it without any HL7 knowledge — `Payload` is already framed-ready bytes.

### `ReplayOptions`
```csharp
record ReplayOptions(
    TimingMode Mode,          // TimestampDelta | FixedRate
    double SpeedMultiplier,   // 1.0 = real time
    double? FixedRateHz,      // messages/second (FixedRate mode only)
    int LoopCount,            // 0 = infinite
    long? GapCapMs            // null = no cap
);
```

### `FieldSubstitution`
```csharp
record FieldSubstitution(
    string Path,    // "PV1-3" | "MSH-9.2" | "PV1-3.1.2"
    string Value    // replacement value (plain string; encoding chars escaped if needed)
);
```
Path format: `{SegmentId}.{FieldIndex}[.{ComponentIndex}[.{SubcomponentIndex}]]` — 1-based, matching HL7 field numbering.

### `TransportOptions` (Core — shared by Simulator & Receiver)
```csharp
record TransportOptions(
    Protocol Protocol,                // Tcp | Udp | Http
    TransportRole Role,               // Client (initiator) | Server (listener)
    string? Host,                     // remote (Client) — null/ignored for Server
    int Port,                         // remote port (Client) or bind port (Server)
    string? HttpPath,                 // Http only, e.g. "/hl7"
    Framing Framing,                  // Mllp | Raw  (Tcp/Udp; Http implies body framing)
    bool Encrypted,                   // TLS (Tcp) / HTTPS (Http); Udp refuses to start with it set
    string? ServerCertificateId,      // Server: which cert to present, as the source's own id
    string? ExpectedServerThumbprint, // Client: the thumbprint the peer must present — a real thumbprint
    string? ClientCertificateId,      // Client mTLS: which cert to present, as the source's own id
    bool RequireClientCert,           // Server: refuse a client presenting no certificate (any one passes)
    string? ExpectedClientThumbprint, // Server, with RequireClientCert: the one client certificate admitted
    bool ValidateServerCertificate    // Client: default true; disable only for dev/test
);
```
Role is independent of data direction: a Simulator may use `Server` (listen, then send to whoever connects) and a Receiver may use `Client` (dial out, then receive). UDP/HTTP fall back to their natural role if an unsupported combination is requested (surfaced as a warning).

### Receiver models (`SynapticLens.Hl7.Receiver.Models`)
```csharp
record ReceiverOptions(
    TransportOptions Transport,
    bool ValidateOnReceive,           // run Hl7Validator as messages arrive
    SinkConfig Sinks
);

record SinkConfig(
    string? FilePath,                 // non-null = also append to this capture file (the *first* one)
    FileFormat FileFormat,            // RawMllp | NewlineDelimited
    CaptureRotation Rotation          // MaxFileBytes / MaxFiles / WhenFull; default = no rotation
);

// Rotation, and the two decisions inside it:
//
//  * MaxFileBytes null is the *off switch*, so the single unbounded file a capture has always been is the
//    absence of a policy rather than a mode of its own. Rolled files are named beside the base path
//    (capture.hl7, capture-0002.hl7, ...) so the folder is implied by it and there is no second path concept.
//    Roll order is the *number*: ordinally capture-0002.hl7 sorts before capture.hl7, so a name sort
//    would retire the newest.
//  * A message is never split across a roll — the file rolls *before* one that would exceed the cap. The
//    consequence is deliberate: a message larger than the whole limit gets a file to itself which exceeds it.
//    Whole and oversized beats split (neither half re-imports) or dropped (losing the outsized message
//    somebody is most likely hunting).
//
// WhenFull = StopCapturing preserves the *earliest* data, which is right when the first occurrence is the
// interesting one — but a receiver that quietly stopped recording looks exactly like one that is recording, so
// CaptureState (Off/Writing/Full/Failed) is published on the descriptor and the status push, and the row shows
// it. Under DropOldest it never reaches Full.
//
// Sink dispatch is wrapped: HandleAsync is the codec’s onMessage handler, so an exception from a capture write
// would otherwise reach the receive loop and drop the peer. Rotation makes a full disk or a locked file ordinary
// rather than remote, so a failing sink costs the capture and not the connection.
// A failed capture latches, as a full one does: FileSink sets Failed, lets go of the file it had open, throws the
// one exception that carries the reason, and returns without touching the file system for every later message.
// Retrying per message is the cheaper-looking shape and is wrong: the causes outlast the next message, so each
// retry fails again, and each failure is a status push — thousands a second at a receiver's design rates. The
// endpoint writes that reason to Failure under _lifetime, as every other write of it is, and raises
// StatusChanged once. The latch is for the sink's life, which is the receiver's: a restart does not reopen it,
// and since a start clears Failure, a restarted receiver shows Failed without the reason beside it.
// The live feed is not a sink option: ReceiverEndpoint always adds a CaptureBufferSink, because that buffer is
// also what "promote a capture into the source library" reads. A `ToUi` flag lived here and was read by
// nothing, and suppressing the feed could not have been done by dropping a sink anyway: it means not raising
// MessageReceived, or not relaying it in EventRelay, leaving capture and promotion intact.

record ReceiverDescriptor(
    string ReceiverId,
    Guid WorkspaceId,
    Protocol Protocol,
    TransportRole Role,
    int Port,
    ReceiverStatus Status,            // Listening | Connected | Stopped | Error
    int ActiveConnections,
    int MessagesReceived,
    TransportOptions Transport,
    FailureReason? Failure,           // why it, or its capture, last failed; cleared on listen, connect or stop
    CaptureState Capture              // Off | Writing | Full | Failed
);
```
The simulator's per-stream connection config is also a `TransportOptions` (the model is shared, per §4a).

### Analyzer models (`SynapticLens.Hl7.Analyzer.Models`)
```csharp
record AnalysisResult(
    DeviceTimeline[] Devices,
    ComplianceSummary Compliance,
    int TotalMessages,
    DateTimeOffset? FirstMessage,
    DateTimeOffset? LastMessage
);

record DeviceTimeline(
    string DeviceKey,                 // MSH-3 + MSH-4 (+ optional PV1-3)
    int MessageCount,
    DateTimeOffset First,
    DateTimeOffset Last,
    Dictionary<string,int> TypeBreakdown,  // msgType → count
    GapReport Gaps
);

record GapReport(
    long MinMs, long MaxMs, double MeanMs, double MedianMs,
    double P95Ms, double P99Ms, double StdDevMs,
    GapOutlier[] Outliers,            // {AfterIndex, GapMs, Reason}
    int SuspectedMissingCount
);

record ComplianceSummary(
    int Pass, int Fail,
    Dictionary<string,TypeCompliance> ByMessageType,
    Dictionary<string,int> ViolationsByRule,
    string[] NonCompliantDevices
);
```

---

# Part 2 — Implementation Plan

---

> Context, goals, and architecture are covered in Part 1. This part details project structure, services, endpoints, tests, build steps, and verification.

## Tech Stack

| Layer | Choice |
|---|---|
| Backend runtime | .NET 10 / ASP.NET Core 10 (minimal API + SignalR) |
| Testing | xUnit + built-in Assert + NSubstitute |
| UI shell | Electron (latest stable) |
| Renderer | Vite + React 18 + Tailwind CSS |
| Real-time comms | `@microsoft/signalr` (renderer ↔ backend) |
| REST client | Axios |

---

## Solution Structure

> **Root location**: paths below are relative to the repository root.

```
SynapticLens/                          # repository root
├── SynapticLens.sln
│
├── src/
│   ├── SynapticLens.Core/         # PROTOCOL-AGNOSTIC — no HL7 knowledge
│   │   ├── SynapticLens.Core.csproj
│   │   ├── Net/
│   │   │   ├── ITransportChannel.cs    # Duplex byte pipe: SendAsync(bytes), inbound bytes event, Close
│   │   │   ├── ITransportEndpoint.cs   # Establishes channels: Initiator(OpenAsync) | Listener(StartAsync)
│   │   │   ├── TcpTransport.cs         # Client=connect(reconnect backoff) / Server=accept loop; TLS via SslStream
│   │   │   ├── UdpTransport.cs         # Datagram send/bind-receive; never encrypted
│   │   │   ├── HttpTransport.cs        # Client=HttpClient POST / Server=Kestrel endpoint; HTTPS
│   │   │   ├── ICertificateSource.cs   # Where certs come from; one implementation per OS
│   │   │   └── IMessageChannel.cs      # Egress abstraction: SendAsync(payload) → SendResult{responseBytes}
│   │   ├── Timing/
│   │   │   ├── SendSchedule.cs        # Generic {SendSlot[] (OffsetMs + payload bytes), CycleDurationMs, WrapGapMs, Warnings}
│   │   │   └── ScheduleExecutor.cs    # Walks schedule, fires payloads at absolute times; Stopwatch drift correction; pause/resume/loop state machine
│   │   ├── Streaming/
│   │   │   ├── StreamRunner.cs        # Generic run unit: schedule + channel + executor + state
│   │   │   ├── StreamCoordinator.cs   # Registry of runners; shared-epoch StartAll/StopAll; worker dispatch decision
│   │   │   └── WorkerHost.cs          # Generic subprocess orchestration (spawn, stdin schedule, stdout events)
│   │   └── Models/
│   │       ├── TransportOptions.cs    # Protocol(Tcp|Udp|Http) + Role(Client|Server) + host/port/url + TLS/certs + Framing
│   │       ├── ReplayOptions.cs       # timing only: SpeedMultiplier, FixedRateHz, LoopCount, GapCapMs
│   │       └── TimingWarning.cs
│   │
│   ├── SynapticLens.Hl7.Core/         # HL7-SPECIFIC shared lib (namespace SynapticLens.Hl7.Core)
│   │   ├── SynapticLens.Hl7.Core.csproj    # → references Core
│   │   ├── Hl7Parser.cs               # Split file → ParsedMessage[]
│   │   ├── Hl7Encoder.cs              # ParsedMessage → pipe-delimited bytes (delimiter-aware)
│   │   ├── Hl7Validator.cs            # Orchestrator: profile identification, structure resolution, stand-downs, MSH rules
│   │   ├── MdcCodingRules.cs          # Rule family: coded fields against the ISO/IEEE 11073 nomenclature
│   │   ├── ProfileDatatypeRules.cs    # Rule family: a field's value down through the profile's data type definitions
│   │   ├── PcdObservationRules.cs     # Rule family: OBX containment, Report Alert status and WCM waveforms, in document order
│   │   ├── ProfileConformanceRules.cs # Rule family: a profile's usage, value set and constraint claims, once structure is resolved
│   │   ├── BaseStandardRules.cs       # Rule family: lengths, segment ids, repetitions, element definitions and OBX-5, from the edition's own tables
│   │   ├── SegmentFields.cs           # Bounds-checked field/component reads shared by the rule families
│   │   ├── Hl7Path.cs                 # Parse/resolve "PID.3[2].1" addressing (repetition-aware)
│   │   ├── Codecs/                    # per-transport HL7 framing, both directions, over ITransportChannel
│   │   │   ├── MllpCodec.cs           # TCP: stream framing (0x0B/0x1C0x0D) egress + buffered de-frame ingress
│   │   │   ├── RawCodec.cs            # TCP: no framing (configurable segment-terminator heuristic)
│   │   │   ├── DatagramCodec.cs       # UDP: 1 datagram = 1 message; best-effort ACK
│   │   │   ├── HttpCodec.cs           # HTTP: message in body, ACK in response body
│   │   │   ├── AckParser.cs           # Parse MSA-1 → AA/AE/AR (egress side)
│   │   │   └── AckBuilder.cs          # Build ACK (MSH+MSA, echoes inbound MSH-10) (ingress side)
│   │   └── Models/
│   │       ├── ParsedMessage.cs
│   │       ├── ValidationResult.cs
│   │       └── FieldSubstitution.cs   # {Path: "PV1-3", Value: "ROOM_B"}
│   │
│   ├── SynapticLens.Hl7.Simulator/    # HL7 simulation (namespace SynapticLens.Hl7.Simulator)
│   │   ├── SynapticLens.Hl7.Simulator.csproj   # → references Core + Hl7.Core
│   │   ├── FieldSubstitutor.cs        # Apply FieldSubstitution[] to ParsedMessage[]; re-encode
│   │   ├── StreamTemplate.cs          # Parsed + validated messages from a file; source for N instances
│   │   ├── Hl7ScheduleBuilder.cs      # Build Core SendSchedule from ParsedMessage[] (MSH-7 deltas) + ReplayOptions
│   │   ├── StreamInstance.cs          # Wraps Core StreamRunner + HL7 metadata (template, subs, descriptor)
│   │   ├── StreamManager.cs           # Registry of templates + instances; delegates execution to Core StreamCoordinator
│   │   └── Models/
│   │       └── StreamDescriptor.cs
│   │
│   ├── SynapticLens.Hl7.Receiver/     # HL7 listener — inverse of Simulator (namespace SynapticLens.Hl7.Receiver)
│   │   ├── SynapticLens.Hl7.Receiver.csproj    # → references Core + Hl7.Core (no sibling refs)
│   │   ├── ReceiverEndpoint.cs        # One receiver: ITransportEndpoint (any protocol/role) + codec; parse + ACK + route
│   │   ├── ReceiverManager.cs         # Registry of endpoints; lifecycle start/stop; capture buffers
│   │   ├── Sinks/
│   │   │   ├── ISink.cs               # OnMessageReceived(ParsedMessage, raw)
│   │   │   ├── FileSink.cs            # Capture file(s): raw MLLP or newline-delimited, optional rotation
│   │   │   └── CaptureBufferSink.cs   # Newest N ParsedMessages for the live view and promotion
│   │   └── Models/
│   │       ├── ReceiverOptions.cs     # TransportOptions + ValidateOnReceive + SinkConfig
│   │       ├── SinkConfig.cs
│   │       └── ReceiverDescriptor.cs
│   │
│   ├── SynapticLens.Hl7.Analyzer/     # HL7 analysis (namespace SynapticLens.Hl7.Analyzer)
│   │   ├── SynapticLens.Hl7.Analyzer.csproj    # → references Hl7.Core only (offline; no transport/Simulator)
│   │   ├── StreamAnalyzer.cs          # Orchestrates analysis over a parsed message set
│   │   ├── DeviceTracker.cs           # Group by MSH-3/MSH-4 → per-device timelines
│   │   ├── GapAnalyzer.cs             # Per-device interval stats, gap/outlier detection
│   │   ├── ComplianceReporter.cs      # Aggregate Hl7Validator results into IHE compliance report
│   │   └── Models/
│   │       ├── AnalysisResult.cs
│   │       ├── DeviceTimeline.cs
│   │       └── GapReport.cs
│   │
│   ├── SynapticLens.Hl7.Generator/    # HL7 synthesis — write counterpart to Analyzer (namespace SynapticLens.Hl7.Generator)
│   │   ├── SynapticLens.Hl7.Generator.csproj  # → references Hl7.Core only
│   │   ├── GenerationSpec.cs          # what to synthesize (type, count, routing, patient, interval)
│   │   └── Hl7MessageGenerator.cs     # spec → ParsedMessage[] via Hl7MessageStructures + Hl7Encoder + Hl7Parser
│   │
│   ├── SynapticLens.Hl7.Worker/       # High-frequency playback subprocess (one per stream)
│   │   ├── SynapticLens.Hl7.Worker.csproj  # → references Core + Hl7.Core
│   │   ├── Program.cs                 # stdin/stdout JSON protocol
│   │   └── WorkerEngine.cs            # Core ScheduleExecutor + Hl7 codec over transport; events to stdout
│   │
│   └── SynapticLens.Api/              # ASP.NET Core host (.NET 10) — thin composition
│       ├── SynapticLens.Api.csproj    # → references Hl7.Simulator + Hl7.Receiver + Hl7.Analyzer + Hl7.Generator (+ transitively Core, Hl7.Core)
│       ├── Program.cs                 # Minimal API + SignalR wiring + DI
│       ├── Contracts.cs               # request DTOs (ImportRequest, GenerateRequest, …)
│       ├── WorkspaceManager.cs        # Open workspaces {id, type, displayName}; teardown on close
│       ├── ImportRegistry.cs          # Shared {sourceId → ParsedMessage[] + ValidationResult[]}: imports, captures, generated sets
│       ├── MessageLibrary.cs          # on-disk library folder (.hl7/.txt/.msg) browse/save/delete
│       ├── Hubs/
│       │   └── ToolboxHub.cs          # SignalR hub for push events (per-workspace ones carry workspaceId)
│       └── Endpoints/
│           ├── Endpoints.cs           # all route groups (workspace, template, stream, receiver, analysis, generate, library, connection)
│           └── Responses.cs           # named response DTOs (so openapi.json documents response bodies)
│
├── app/smoke/                         # functional smoke suite (Playwright vs the packaged app): fixtures/, drivers/, pairs/
├── tests/                             # one xUnit project per library (xUnit + built-in Assert + NSubstitute)
│   ├── SynapticLens.Core.Tests/          # TcpTransportTests, UdpTransportTests, HttpTransportTests, ScheduleExecutorTests, StreamCoordinatorTests, WorkerHostTests
│   ├── SynapticLens.Hl7.Core.Tests/      # Hl7ParserTests, Hl7EncoderTests, Hl7PathTests, Hl7ValidatorTests, MllpCodecTests, DatagramCodecTests, HttpCodecTests, AckParserTests, AckBuilderTests
│   ├── SynapticLens.Hl7.Simulator.Tests/ # AckReviewTests, ClientRoleStreamTests, FieldSubstitutorTests, Hl7ScheduleBuilderTests, PublishedTimingCodesTests, ServerRoleStreamTests, StreamLifecycleTests, StreamManagerTests, StreamSourceChangeTests
│   ├── SynapticLens.Hl7.Receiver.Tests/  # ReceiverTests, FileSinkTests
│   ├── SynapticLens.Hl7.Analyzer.Tests/  # DeviceTrackerTests, GapAnalyzerTests, ComplianceReporterTests, StreamAnalyzerTests (+ Common/AnalyzerFixtures)
│   ├── SynapticLens.Hl7.Generator.Tests/ # Hl7MessageGeneratorTests (generated output validates clean, per type)
│   ├── SynapticLens.Api.Tests/           # GenerateEndpointTests (WebApplicationFactory) + service-level state holders
│   ├── SynapticLens.Conformance.Tests/   # statement-level requirement suite + drift-gated traceability matrix
│   ├── SynapticLens.Architecture.Tests/  # NetArchTest layering guards (dependency direction)
│   ├── SynapticLens.Soak.Tests/          # the soak harness's arithmetic, command line and hold on the Api
│   └── TestData/                          # shared *.hl7 fixtures (valid, invalid, multi-device)
│
├── tools/
│   └── SynapticLens.Soak/             # soak harness: drives a running Api over REST + SignalR, reports memory, delivery, jitter
│
└── app/                               # Electron + React frontend (TypeScript, strict)
    ├── package.json
    ├── vite.config.js
    ├── tsconfig.json                  # strict; allowJs so tests import electron/*.cjs typed, checkJs off
    ├── tsconfig.electron.json         # strict checkJs over electron/*.cjs — part of `npm run typecheck`
    ├── electron/                      # main process — CommonJS (.cjs), typed by its JSDoc
    │   ├── main.cjs                   # BrowserWindow + spawn Api process + settings/session store
    │   ├── preload.cjs                # contextBridge IPC surface (window.synapticLens)
    │   ├── settingsStore.cjs          # electron-store setup
    │   └── themeFiles.cjs             # theme export/import through native Save/Open dialogs
    └── src/
        ├── main.tsx
        ├── App.tsx                    # header + renders Landing / TabBar + active workspace
        ├── global.d.ts               # types the window.synapticLens bridge
        ├── workspace/                 # dynamic tab shell
        │   ├── TabBar.tsx             # tab strip: type badge + editable name + close; "+" menu (New Simulator/Receiver)
        │   ├── Landing.tsx            # empty-state: grid of workspace types to spawn
        │   ├── WorkspaceHost.tsx      # renders the workspace component by type, scoped to its workspaceId
        │   ├── WorkspaceProvider.tsx  # provides current workspaceId (scopes API calls + event filter)
        │   ├── workspaceContext.ts    # the context object
        │   ├── useWorkspaces.ts       # open/close/rename tabs; optional layout persistence (restoreTabsOnLaunch)
        │   └── workspaceTypes.ts      # the workspace-type registry (badge, colour, component)
        ├── api/
        │   ├── http.ts                # fetch wrapper, typed from the OpenAPI contract
        │   ├── signalr.ts             # @microsoft/signalr client (events filtered by workspaceId)
        │   └── schema.d.ts            # generated from openapi.json (openapi-typescript)
        ├── simulator/                 # Simulator-workspace components
        │   ├── SimulatorWorkspace.tsx # hosts TransportConfigForm + SourceLibraryPanel (inside the new-stream form, and again when editing) + StartStopAllBar + stream controls
        │   ├── LiveStreamView.tsx     # wraps shared MessageFeed for sent messages
        │   └── liveStreamColumns.tsx  # SENT_COLUMNS registry + row types (source of truth for feed + settings)
        ├── receiver/                  # Receiver-workspace components
        │   ├── ReceiverWorkspace.tsx  # hosts TransportConfigForm + sink config + StartStopAllBar + per-receiver controls
        │   ├── ReceivedStreamView.tsx # wraps shared MessageFeed for received messages + ACK-sent badge
        │   └── receivedStreamColumns.tsx # RECEIVED_COLUMNS registry + row types (same ids as the sent set)
        ├── generator/                 # Generator-workspace components
        │   ├── GeneratorWorkspace.tsx # GenerationSpec form → POST /api/generate → the set's own verdict
        │   ├── generationSpec.ts      # pure: what the form holds → the spec that is posted
        │   ├── useGenerationOffer.ts  # served types → chosen type → served optional segments → ticks and counts
        │   ├── ContentFieldsSection.tsx, OptionalSegmentChips.tsx, SegmentInstanceRows.tsx,
        │   │   LocalSegmentRows.tsx, SubstitutionRows.tsx
        │   └── GeneratedResult.tsx    # where the set landed, unapplied substitutions, the verdict
        ├── validator/                 # Validator-workspace components
        │   ├── ValidatorWorkspace.tsx # SourceLibraryPanel + target picker → /validate + /analysis on one click
        │   ├── ComplianceRollup.tsx   # set-level view: conforming counts, by message type
        │   ├── DevicePanel.tsx        # devices, marked for conformance; selecting one narrows the set below
        │   └── TimingPanel.tsx        # the selected device's gaps; outliers open the message they followed
        ├── settings/
        │   ├── SettingsDialog.tsx     # node→tab settings (data-driven NODES registry; General/HL7/Feeds)
        │   ├── FeedColumnsConfig.tsx  # per-domain column chooser (visibility + ▲/▼ reorder + copy/reset)
        │   ├── SettingsProvider.tsx   # synchronous-hydration provider (no theme flash)
        │   ├── settingsDefaults.ts    # DEFAULT_SETTINGS, the renderer's copy of the defaults
        │   └── settingsContext.ts     # the context object
        ├── shared/                    # building blocks used across workspaces
        │   ├── TransportConfigForm.tsx # protocol/role/host/port/framing/TLS/cert form (one source of truth)
        │   ├── MessageFeed.tsx        # virtualized real-time feed (sent or received)
        │   ├── feedColumns.ts         # FeedColumnDef + resolveColumns/copyColumnsAcross helpers
        │   ├── feedBuffer.ts          # FeedBufferPolicy + trimFeedBucket (per-feed retention bound)
        │   ├── mergeFeeds.ts          # bounded chronological merge of per-source buckets (aggregate view)
        │   ├── feedFilter.ts          # free-text narrowing over the visible columns (applied before the merge)
        │   ├── FeedDetailLayout.tsx   # resizable feed + detail split (opt-in persisted ratio)
        │   ├── feedSplitStorage.ts    # toggle-gated storage adapter for the split ratio
        │   ├── MessageViewer.tsx      # segment/field inspector
        │   ├── SourceLibraryPanel.tsx # message library + imported/promoted/generated sources
        │   ├── StartStopAllBar.tsx    # shared batch start/stop controls
        │   ├── useLiveFeed.ts         # the stream views' shared feed wiring (buffers, filter, merge, open row)
        │   ├── useLiveInstanceList.ts # a workspace's streams/receivers, kept live by its own events
        │   ├── ValidationPanel.tsx    # ValidationResult[] table
        │   └── ui/                    # small primitive set: Button, Input, Field, Panel, CollapsiblePanel
        ├── i18n/                      # react-i18next bootstrap (index.ts) + locales/en/*.json
        └── __tests__/                 # Vitest + React Testing Library (*.test.tsx)
```

There is no `analyzer/` frontend directory — that domain is backend-only today. `generator/` and `validator/` each
hold one workspace and the parts only it uses; everything below the "pick a target, read the verdict" line is shared
(`shared/StandardPicker.tsx`, `shared/MessageSetResult.tsx`), for the same reason the Simulator and Receiver share
their feed primitives.

**Why this layout** (dependencies point downward; nothing below depends on anything above):
```
                          SynapticLens.Api  (host)
         ┌──────────────┬──────────────┬──────────────┬──────────────┐
   Hl7.Simulator   Hl7.Receiver   Hl7.Analyzer   Hl7.Generator       │
         │              │              │              │               │
         └──────────────┴──────┬───────┴──────────────┘               │
                               ▼                                       │
                   ┌─────────────────────────┐                        │
                   │   SynapticLens.Hl7.Core  │────────────────────────┘   (HL7 primitives)
                   └────────────┬─────────────┘
                                ▼
                       SynapticLens.Core         (protocol-agnostic: in/out transport, timing)

  Hl7.Worker ──► SynapticLens.Core + SynapticLens.Hl7.Core
```
- **`SynapticLens.Core`** knows nothing about HL7 — in/outbound transport, timing, generic streaming. A future protocol (DICOM, FHIR-over-MLLP, custom) reuses it directly.
- **`SynapticLens.Hl7.Core`** holds all HL7 primitives — parser/encoder/validator, the shared `Hl7MessageStructures` map, plus the outbound channel (frame + parse-ACK) and inbound framer (de-frame + build-ACK) that bridge HL7 onto `Core`'s byte transport.
- **`Hl7.Simulator`**, **`Hl7.Receiver`**, **`Hl7.Analyzer`**, **`Hl7.Generator`** are independent siblings, each referencing only `Hl7.Core` — none references another. (Analyzer reads a set, Generator writes one; the Analyzer is backend-only today.)
- A second protocol adds `SynapticLens.<Proto>.*` alongside, reusing `SynapticLens.Core` unchanged.

---

## C# Backend Design

### `Program.cs` (SynapticLens.Api)
- `builder.Services` registers Hl7.Simulator services (`StreamManager`, `Hl7ScheduleBuilder`, `FieldSubstitutor`), Hl7.Receiver services (`ReceiverManager`), Hl7.Analyzer services (`StreamAnalyzer`, `DeviceTracker`, `GapAnalyzer`, `ComplianceReporter`), and the `Hl7MessageGenerator`; plus the shared `ImportRegistry`, `MessageLibrary`, and `WorkspaceManager`
- `WorkspaceManager` tracks open workspaces `{id, type, displayName}`; `StreamManager`/`ReceiverManager` key instances by `WorkspaceId` and filter listings/batch ops by it; closing a workspace disposes its streams/receivers
- Maps the route groups from `Endpoints/Endpoints.cs` (workspace, template, stream, receiver, analysis, generate, library, connection)
- SignalR hub at `/hubs/toolbox`
- Binds to `http://localhost:0` (OS-assigned port); writes chosen port to stdout so Electron can read it
- `Properties/launchSettings.json` sets only `ASPNETCORE_ENVIRONMENT` — no `applicationUrl` and no https profile, deliberately. The explicit `ConfigureKestrel` `Listen` on loopback port 0 overrides any configured URL, so a fixed one (the template's, or one added to pin a port for debugging) would name a port the API never listens on, and Kestrel would log "Overriding address(es)" on every `dotnet run`. Nothing binds TLS, so an https profile would describe an endpoint that does not exist
- CORS open to `http://localhost:*` (Electron renderer origin)

### REST Endpoints

The REST surface is **not enumerated here** — it is the generated [`openapi.json`](../../openapi.json) at the repo
root, emitted on every backend build and CI-drift-gated, with each endpoint's description carried from its XML
doc. A hand-kept table here would only rot: an earlier version of it accumulated two endpoints that never existed
and omitted eight that did. Read the contract, or browse it at `/openapi/v1.json` in a dev build.

What the table cannot capture is the **scoping design**, which is the part worth stating in prose:

- **App-shared, workspace-independent:** `/api/templates`, `/api/certificates`, `/api/library`, `/api/analysis`,
  and `/api/generate` all operate on the single shared source library (`ImportRegistry`). A source is a source
  regardless of which tab created it — imported, promoted from a capture, or generated.
- **Build-constant:** `GET /api/hl7/profiles` answers with the conformance vocabulary — every implemented profile,
  what each requires, the version it is defined over, its transactions — and takes no argument, unlike the two
  target-aware endpoints beside it. It exists so no part of the frontend has to enumerate the catalogue, which is
  the same reason `POST /api/generate/message-types` is served rather than mirrored.
- **Workspace-scoped:** stream and receiver resources are tagged with their owning `WorkspaceId`; list and
  batch (`start-all`/`stop-all`) operations filter by it, and closing a workspace tears down only its own.
- **Every SignalR event about a stream or receiver carries `workspaceId`** so each tab consumes only its own events;
  `SourcesChanged`, about the app-global library, is the one that goes to every tab.

Every route is mapped by `Endpoints/ApiEndpoints.cs` into one `/api` route group, one private method per area
(workspaces, templates and generation, streams, receivers, analysis, library, certificates and health). The group
is what declares each operation's refusal body — see *Failure responses* below — so nothing is mapped beside it.

### Failure responses

**Every failure is an RFC 9457 `ProblemDetails` body, and only a refusal speaks.** A refusal is caller content
meeting a rule, and it is a `RefusalException` from `SynapticLens.Core.Refusals`: `NotFoundRefusal` → 404,
`InvalidStateRefusal` → 409, `InvalidRequestRefusal` → 400 (`GenerationRefusedException` derives from the last).
Its message becomes `detail`. **Anything else is a 500 with no `detail`** — a built-in exception's message is
written for whoever wrote the call, the same built-in types are raised by genuine faults, and a renderer shows its
own translated fallback when there is no `detail` to show. An endpoint that decides a failure itself **throws the
matching refusal** rather than composing a problem body, so there is one place a failure is named.

- **The contract declares the refusal body from the shape of each route, not from an annotation per endpoint.**
  The `/api` group's convention (`RefusalResponses`) declares `RefusalProblem` as `application/problem+json` on
  **every operation that changes something** — any method but GET — for 400, 404 and 409, and on **every
  operation naming a resource in its path** for 404. Which refusal a handler reaches is visible to nothing but the
  handler — a stream's start answers 404 from one lookup and 409 from another, three calls down — so a
  per-endpoint `.Produces<RefusalProblem>` is a second copy of that knowledge that nothing checks, and the typed
  client generated from the contract believes every call it was left off.
  **Declaring per endpoint is the reachable alternative and the wrong one** for exactly that reason.
  **The rule over-declares on purpose**:
  creating a workspace never answers 409, and a declared status a call never answers costs a client one branch,
  where an undeclared one is a call the types say cannot fail. The one case the route's shape cannot show is a
  read that refuses through its query — a required query value that does not parse (the framework's 400, with no
  `kind`) and a library folder that does not exist — and those three reads declare it where they are mapped.
  `RefusalDeclarationTests` asks the running app for its document and fails any operation breaking either rule,
  or a read whose required query value has no 400, so a route mapped outside the group fails with its method and
  path. Every handler returns `TypedResults`, so the success response is inferred and nothing else is annotated.
- **A failure is named as well as described, because `detail` is English.** A refusal carries a `Kind` and
  `Parameters`, which become the `kind` and `params` extensions on the problem body, and a renderer composes its
  own sentence from them — the same division `TargetWarning` makes on the success path, and for the same reason:
  a sentence built as English on the server is one that can never be read in another language. **`detail` still
  travels**, which is what keeps naming a failure from costing the ability to report one: a kind the renderer has
  no prose for falls back to the server's sentence, exactly as everything did before kinds existed.
- **`Kind` is a `string` in `Core` and an enum at the edge.** `Core` is protocol-agnostic, so a vocabulary naming
  templates and streams cannot live there; each domain names its own refusals in a constants class
  (`StreamRefusalKinds`, `ReceiverRefusalKinds`, `GenerationRefusalKinds`, `EndpointRefusalKinds`) and
  `FailureKind` in the Api is the
  published vocabulary. The chain from a domain constant to a translated sentence is five links, and **every one
  is held by something automatic**: `FailureKindVocabularyTests` holds the constants and the enum equal in both
  directions, the build regenerates `openapi.json` and `api:types` regenerates `schema.d.ts` (both drift-gated),
  `failureText.ts` keys a `Record` by the generated union so a kind with no decision fails `tsc`, and
  `failureText.test.ts` fails when a kind claiming prose resolves to its own raw key. The vocabulary test is the
  load-bearing one, because it is the only link a compiler cannot see.
- **A stream's or a receiver's failure is named too, on its descriptor, and it is not a refusal.** A failed dial,
  an unbindable host, a missing server certificate and a bind that outlasts its timeout stop the stream or
  receiver rather than answering a request, so their reason is held on the descriptor and read back from the
  listing — a problem body could not reach the row. They are `TransportFailureException`s from `Core/Net`, named
  from `TransportFailureKinds`: transport is `Core`'s own vocabulary, so that constants class lives in `Core` and
  joins the other four under the vocabulary test. `FailureReason.Of` turns any failure into the descriptor's
  `failure` — `{kind, params, detail}`, the members a problem body carries, so a renderer reads both the same way
  and `useFailureReasonText` shares `useFailureText`'s one catalogue lookup. **Making the dial a refusal is the
  reachable alternative and the wrong one**: a refusal is caller content meeting a rule, a peer that is not
  listening is the network, and the row would still show English because it reads the descriptor. So `POST /start`
  still answers a failed dial with a 500 and no `detail`, and the row is where the reason is read.
  **Only a sentence this application wrote is named.** An operating-system socket error is already in the
  reader's language and travels with a null `kind`; so does a fault's text, from a worker or a send. The bind
  timeout is named rather than left as .NET's `TimeoutException`, whose message ships in English only, and both
  directions reach it through one helper, `ListeningPorts.WaitForBindAsync`. A descriptor is a domain record that
  cannot reference the Api's enum, so its `kind` is a `string` in the contract, and the vocabulary test is the only
  link holding it inside `FailureKind`.
- **The generator's seventeen kinds carry no parameters yet, deliberately.** Their sentences name segment ids,
  profiles and the shapes a target admits, so a translated sentence without those parameters would say *less* than
  the English one it replaced. They ship named, show `detail`, and gain parameters later — with no second contract
  change, because the sentence rides along either way.
- **The types live in `Core` and carry no status.** A kind is protocol-agnostic; how it is answered is the host's
  business, and `DomainLibrariesDoNotReferenceAspNetCore` keeps it so. `ProblemResponses` in the API holds the
  mapping.
- **Framework configuration, not a hand-written exception handler.** `UseExceptionHandler` takes
  `StatusCodeSelector` (kind → status) and `SuppressDiagnosticsCallback` (a refusal is not logged as an unhandled
  error), and `AddProblemDetails` takes `CustomizeProblemDetails` (refusal → `detail`). Each decision already has a
  hook, and a custom `IExceptionHandler` would re-implement writing the problem-details service already does.
  `UseStatusCodePages` gives the framework's own bodiless answers — a body that does not bind, a wrong method, a
  missing token — a problem body too.
- **Without a handler the shipped app answers every throw with an empty 500.** Electron launches the apphost with
  no environment, which is Production; `dotnet run` and `WebApplicationFactory` both run Development, where the
  developer exception page answers the same throw with a stack trace. So `FailureResponseTests` forces Production.
- **A failure must keep `Access-Control-Allow-Origin`**, or the renderer sees a network error with no status and no
  body. CORS applies its headers as the response starts, so they survive the exception handler's reset whichever
  middleware is outermost; the test pins the header rather than an ordering.
- **A lookup that must find its stream or receiver refuses by name.** `StreamManager` and `ReceiverManager` each
  go through one helper rather than the dictionary indexer, whose `KeyNotFoundException` describes a key. The
  lookups that tolerate an unknown id — stop, pause, resume, remove — stay silent no-ops, for the reason the
  transition tables in §4a give.
- **A wrong-state action is a refusal, never a quiet `204`.** Every cell of the §4a tables that refuses throws an
  `InvalidStateRefusal` whose `status` parameter names the state that blocked it, so a renderer writes one
  sentence per kind rather than one per state. The renderer shows it through `useWorkspaceControl`, which every
  stream and receiver control goes through.

### SignalR Hub Events (server → client push)
All seven are pushed from `Api/Realtime/EventRelay.cs`, which is the authority for their shapes. Six belong to a
workspace and carry its id; the seventh does not. **The hub writes JSON with the REST surface's options**
(`Api/WireJson.cs`: enums by name), because a feed row reaches the renderer both ways — configured apart, an
acknowledgement finding's `severity` went over the hub as a number while the contract says `Error`.
- `MessagesSent` `{workspaceId, streamId, items: SentFeedItem[]}` — **simulator live feed**; batched. The acknowledgement and its findings ride on the item, so there is no separate ACK event
- `MessagesReceived` `{workspaceId, receiverId, items: ReceivedFeedItem[]}` — **receiver live feed**; batched
- `StreamListening` `{workspaceId, streamId, boundPort}` — a Server-role stream is bound and waiting for a peer
- `StreamComplete` `{workspaceId, streamId}`
- `StreamError` `{workspaceId, streamId}` — once per failure: a Client dial, a Server bind, or a mid-run send or worker fault
- `ReceiverStatus` `{workspaceId, receiverId, state, activeConnections, messagesReceived, capture}`
- `SourcesChanged` `{}` — **app-wide, with no `workspaceId`**: the source library gained or lost an entry, so every
  open Sources list re-reads it. Raised by `ImportRegistry.Changed`, the one place every add passes — import,
  generate and promote alike — which is why it is a hub event and not a renderer-side bus: a bus is correct only while
  every call site remembers to announce, and an add the renderer did not make (a capture promoted in another tab) has
  no call site at all. It carries nothing, because the list endpoint is the authority and a partial copy on the event
  would be a second one. A list also re-reads on every transition to connected, because a change announced before
  the window's connection came up — a set generated in another tab while it negotiated — never reaches it.

**A failure's reason is held on the descriptor, in both directions, and the events only say "refresh".**
`ReceiverDescriptor.Failure` and `StreamDescriptor.Failure` are set when their endpoint or stream fails and cleared
when it next starts or is stopped; the renderer re-fetches the list on `ReceiverStatus` and `StreamError` and shows
the reason on the row. Neither event carries the reason at all: the descriptor names it, and a copy on the event
could only be the English sentence. Keeping it only in the event is the reachable alternative and the wrong one: the reason
would be gone after any reload, and the two halves of the Simulator ⇄ Receiver pair would hold one fact in two
kinds of place. It matters most for a failed Client dial, which leaves the stream `Stopped` rather than `Error`
and answers `POST /start` with a 500 problem that carries no `detail` (a transport exception's text is withheld —
see **Failure responses**), so the renderer shows only its fallback there — the row is the only place the reason
sits beside its stream.

**Live-feed batching** (prevents UI flooding on high-frequency streams): the host coalesces per-send notifications into `MessagesSent` batches flushed every ~100ms, one batch per stream (and `MessagesReceived` per receiver), however many messages that is — at 500 Hz a batch is about fifty items, and a stalled subscriber leaves the Api's memory flat (*Soak harness*, below). The event carries only lightweight metadata — **full sent content is fetched on demand** via `GET /api/streams/{id}/messages/{index}` (returns the exact transformed bytes that were sent). The renderer keeps a capped, virtualized ring buffer (default last 1000 rows) so memory stays bounded during long/looping replays.

**A feed is pushed once and read back on every transition to connected — the first included.** The hub does not
replay, and a row pushed before the renderer's connection came up, or while it was down, never reaches the feed
otherwise. That is not only a reconnect problem: a stream can send, and a receiver take a message in, while the
first connection is still negotiating — the WebSocket upgrade has been seen to arrive after a smoke test had
already read both captured messages back over REST, leaving the feed at zero. So each instance keeps the newest
**1000** items it announced (`Core.RecentItems<T>`: `StreamInstance.RecentSends`, `ReceiverEndpoint.RecentReceived`
— 1000 because that is the renderer's default retention, so a read-back is neither trimmed on arrival nor shorter
than the feed it restores), recorded **before** the event is raised so nothing a listener heard of is missing from
the record. `GET /api/streams/feed` and `GET /api/receivers/feed` answer one batch per instance of a workspace, the
hub event's own shape, and `signalr.ts`'s `onConnected` fires on every connect; `useLiveFeed` reads on mount (a
view opened while already connected sees no transition) and on each connect. The two ways in overlap, so a row is
merged into its bucket by its `_key` rather than appended (`mergeIntoBucket`), and a read that finds nothing new
leaves the bucket's identity alone. The record lives on the instance rather than in the relay because it then goes
when the instance does. **Replaying from the hub** — a per-connection cursor the server replays on connect — is the
reachable alternative and the wrong one: it serves the reconnecting connection, not a view that mounts after the
fact, which needs the read anyway, and once that read exists a replay is a second mechanism for the same rows.

### `FieldSubstitutor.cs`
- `Apply(ParsedMessage[] messages, FieldSubstitution[] subs)` → returns new `ParsedMessage[]` with substitutions applied
- Path parsing: split on `.`; validate segment exists in message; validate field/component indices are in range
- Substitution applied to `Segments` dict in parsed form, then message re-encoded back to pipe-delimited string via `Encode(segments, encodingChars)` — uses delimiters declared in `MSH-1/MSH-2`
- Substitutions applied at stream instance creation time (before schedule build), so `SendSlot.MessageBytes` contains the final transformed bytes — no runtime string manipulation during replay
- Validation: if a substitution path references a segment not present in a given message, it is silently skipped for that message (segments are optional in many message types); a `SubstitutionWarning` is returned listing which messages had no matching segment

### `Hl7Parser.cs`
- Normalize segment terminators to `\r`, then split where `MSH|` begins a segment — at the start of the text or
  after a `\r`, never inside a value that happens to end in `MSH`
- **Total: any text yields a `ParsedMessage`, and nothing it reads can throw.** An unreadable value is absent (an
  empty field, a null timestamp), never an exception, because a throw here is not local: `ParseFile` runs over a
  whole import, so one bad timestamp would fail every message beside it, and on the Receiver it would turn a
  readable message into a rejection. `ParseTs` validates its offset and range for exactly that reason, and
  `MSH-1` is taken only when it is printable ASCII punctuation — a letter would split the segment ids themselves
- Per message: parse segments into `Dictionary<string, List<string[]>>` (segId → fields → components)
- Extract `MSH-7` → `StartTime : DateTimeOffset` (primary send timestamp)
- Extract end/duration timestamps by message type, in priority order:
  - `OBR-8` (observation end time) if OBR present
  - `EVN-6` (event occurred) for ADT events
  - `TXA-7` (document completion time) for MDM
  - Falls back to `null` if none found
- `MessageDuration = EndTime - StartTime` when both are present; `null` otherwise
- Extract `MSH-9` → message type string
- Return `ParsedMessage[]` with `Index`, `Raw`, `Segments`, `MsgType`, `StartTime`, `EndTime?`, `Duration?`, `ByteLength`

### `Hl7Validator.cs`
- Runs synchronously at import time, returns before replay is possible
- Rule sets:
  1. **MSH required** — fields 1–12 present and non-empty (HL7 2.5 §2.14)
  2. **Encoding chars** — `MSH-1 = |`, `MSH-2 = ^~\&` (or declared variant)
  3. **Known message types** — ADT (A01/A04/A08/A28/A31/A40), ORM O01, ORU R01, MDM T02, QBP Q22/Q23 → required segments enforced
  4. **Segment ordering** — required segments appear before optional per message type definition
  5. **TS data type** — datetime fields match `YYYYMMDD[HHMMSS[.S+]]([+-]ZZZZ)?`
  6. **Field length** — ST/IS/ID fields checked against HL7 2.5 table max lengths
- Returns `ValidationResult` per violation: `{MessageIndex, Severity, RuleName, Segment, FieldIndex, Detail}`

## Core Design (`SynapticLens.Core`) — protocol-agnostic

### Transport abstraction (`Net/`) — pluggable protocol + role

The transport layer is built around two interfaces so the rest of the system never names a concrete protocol:

- **`ITransportChannel`** — a duplex byte pipe for one peer: `SendAsync(bytes)`, inbound bytes via event/stream, `Close`. (For UDP a "channel" is a remote endpoint binding; for HTTP it wraps a request/response exchange.)
- **`ITransportEndpoint`** — establishes channels in one of two roles:
  - **Initiator** (client): `OpenAsync()` connects/targets a remote → channel(s)
  - **Listener** (server): `StartAsync()` binds locally and surfaces incoming channels (+ connection count, connect/disconnect events)
- `TransportOptions` (see §5) selects `Protocol` (Tcp|Udp|Http) and `Role` (Client|Server) plus host/port/url, encryption, and certs

**Implementations** (each provides Initiator and/or Listener as the protocol allows):
- **`TcpTransport`** — Initiator = connect-out (`TcpClient`, held open, reconnect backoff 1→2→4→30s); Listener = `TcpListener` accept loop (concurrent clients). TLS via `SslStream`; server cert / client-cert (mTLS) / pinning / `ValidateServerCertificate` all as before. **Either role works for either direction** — a Simulator may listen-then-send, a Receiver may dial-out-then-receive.
- **`UdpTransport`** — connectionless: Initiator sends datagrams to remote; Listener binds a port and receives. One datagram = one message (no stream framing); no MLLP ACK guarantee (see codec). **Never encrypted**: an endpoint configured with `Encrypted` refuses to dial or bind, named `EncryptionUnsupported` (the bind failure faults `ListeningPort`, so a start reads it), and the shared `TransportConfigForm` offers no encryption for UDP and clears the flag from anything it emits for UDP — hiding the checkbox alone would leave a flag set under TCP, or a saved default, reaching the refusal with no control left to clear it. **Ignoring the flag is the cheaper shape and is wrong**: the descriptor would report `encrypted: true` over plaintext with nothing on either side to say so, and this tool's job is to tell the truth about what went over the wire. **Implementing DTLS is the other way out and is not taken**: .NET has no DTLS in the box, so it would mean a third-party stack in the transport layer, and nothing here needs it.
- **`HttpTransport`** — Initiator = `HttpClient` POST (HL7 in body); Listener = **Kestrel** endpoint receiving POSTs. HTTPS via server cert from the store or injected, and **mTLS** (`RequireClientCert` → `ClientCertificateMode.RequireCertificate`), matching `TcpTransport`. ACK travels in the HTTP response body. It ran on `HttpListener` until 2026-07-27; that could not be handed a certificate by the application (HTTPS needs one bound to the port via `netsh http add sslcert` plus a URL ACL), could not demand a client certificate, and could not bind port 0 — so `ServerCertThumbprint` and `RequireClientCert` were accepted and ignored here, and none of it was testable in-process.
- **`ICertificateSource`** is where certificates come from, with **one implementation per operating system**, chosen by `CertificateSources.For(fileSystem, directory, isWindows)`. `WindowsCertificateStore` reads the OS store (`X509Store`, `CurrentUser\My`) by thumbprint — the original behaviour, kept unchanged. `FileCertificateSource` reads a directory of PEM files and selects by **file name**, for platforms where the OS store is not a real answer. It reaches a transport through `TransportFactory.Create(options, certs)`, and **every composition root must pass one**: the Api registers the per-OS choice as a DI singleton and closes over it for both managers, the Worker makes the *same* choice itself because it is a separate process with no container. Nothing passed one at all until 2026-07-27, which made the whole thumbprint path inert — an encrypted server threw "requires a server certificate" whichever cert had been selected in the UI, and an mTLS client silently presented none. The TLS tests missed it by injecting certificate *objects*; `EncryptedServerFromTheFactoryResolvesItsCertificateByThumbprint` is the one that exercises the path the UI uses.
- **A file source selects by name but reports the certificate's real thumbprint**, because those are two jobs: a server picks *which certificate to present*, and a client pins *the identity it expects to see*. Under a store they coincide, and one `TransportOptions` field did both — `ServerCertThumbprint`, documented as "Server: presented cert. Client: optional pin". Under files they diverge, so it is now `ServerCertificateId` (a source id) and `ExpectedServerThumbprint` (a real thumbprint), with `ClientCertThumbprint` renamed to `ClientCertificateId` to match. `CertificateInfo` carries **both** an `Id` and a `Thumbprint` for the same reason.
- **`Id` and `Thumbprint` must round-trip, and a test asserts it over every entry.** `FileCertificateSource.List()` shipped reporting the thumbprint as the id while `Find()` matched the file name, so every listed certificate was unselectable — the UI sent back an id naming no file. Both halves had tests; the pair did not, because `Find` was exercised with a literal file name. The invariant is now `Find(entry.Id)` returning the certificate whose `Thumbprint` is `entry.Thumbprint`, for every entry `List()` returns. There is no unit equivalent for the Windows store, whose round trip needs a real `CurrentUser\My`; the smoke TLS flow covers it, and covers it better, by picking from the rendered dropdown.

`ICertificateSource` and both interfaces know nothing about MLLP or HL7 — pure byte transport.

### `IMessageChannel.cs`
- `Task<SendResult> SendAsync(byte[] payload)` (egress) over an `ITransportChannel` — the abstraction the executor depends on
- Implemented in `Hl7.Core` per transport (`MllpCodec` for TCP, `DatagramCodec` for UDP, `HttpCodec` for HTTP); a future protocol provides its own

### `SendSchedule` + `ScheduleExecutor.cs`
- `SendSchedule` is the frozen, fully-resolved timing plan (`SendSlot[]` with `OffsetMs` + ready-to-send `Payload` bytes) — see model in §5; built before first `Start`
- `ScheduleExecutor` walks slots: absolute fire time = `epoch + slot.OffsetMs`, drift-corrected via `Stopwatch`; calls `IMessageChannel.SendAsync(slot.Payload)`
- State machine: `Idle → Running → Paused → Running → Stopped`; `CancellationTokenSource` for pause/stop
- Per send, emits a lightweight `sent` notification (`{sourceIndex, loopNumber, sentAtUtc, byteLength, ack, rawResponse}`) — Core-level, so it names no HL7 field; the Api enriches it into a feed item (see the HL7 layer) plus generic progress/looped/complete events. The host batches these into `MessagesSent` and relays channel ACKs as `AckReceived` (batching rules under SignalR events). Worker streams emit the same notifications as stdout JSON, batched identically
- Loop: repeats cycle by adding `cycleDuration × loopNumber` to base offsets — no runtime re-computation; `LoopCount = 0` increments indefinitely
- Target jitter: < 5ms for inter-message gaps ≥ 20ms

### `StreamCoordinator.cs` + `WorkerHost.cs`
- `StreamCoordinator`: registry of `StreamRunner`s; `StartAll()` captures one shared `epoch` so all runners begin at the same wall-clock t=0; `StopAll()` cancels all
- **Worker dispatch decision**: if `SendSchedule.MinIntervalMs < WorkerThresholdMs` (default 200ms — configurable), the runner executes in a `WorkerHost`-spawned subprocess; otherwise in-process
- `WorkerHost`: generic subprocess orchestration — spawn, write schedule to stdin, read JSON events from stdout, relay upward; protocol-agnostic. **Every run ends in exactly one outcome** — a `complete` line, an `error` line, a stop, or the worker exiting without saying which — and one latch decides which came first, so a stopped worker's clean exit is not taken for a crash. The last is the one nothing else would report: a missing runtime, a kill, an out-of-memory exit or a throw outside the worker's own catch leaves no event line, so the host sets `EnableRaisingEvents`, learns the exit from `Exited`, and raises `Errored` with the last 4 KiB of the worker's stderr as a `FailureReason` with no kind — the text is the runtime's, not this application's. A worker that cannot be started at all is reported the same way rather than thrown out of a start that has already marked the stream Running. **stderr is drained from the start, concurrently with stdout**, because a redirected pipe nobody reads fills and the worker's next write to it blocks — a chatty worker would stop sending with nothing to say why. stdout is read to its end before an exit is judged, so a `complete` written just before exiting wins

---

## HL7 Layer Design

Per-transport **codecs** sit between HL7 messages and the Core `ITransportChannel`. Each handles both directions; `AckParser` (read MSA) and `AckBuilder` (write MSA referencing inbound `MSH-10`) are shared across codecs.

### Addressing a field — repetitions contain components
A field splits into repetitions on `~` before anything else; components live *within* one repetition.
`SegmentFields.RepetitionOf` and `SegmentFields.ComponentOf` are the one implementation of those two splits,
and every reader goes through them — `ParsedMessage.Repetition` / `.Component`, `Hl7Path` through those, and
the validator's rule families, which hold one segment occurrence's fields and so cannot name the segment by id.
Two readers exist because both questions are asked; one split exists because there is one answer.

`SegmentFields.ComponentOf` takes a repetition rather than a field, so a caller cannot reach a component
without having said which repetition it meant. A rule that means *every* repetition splits the field itself:
the profile value-set bindings do, their published targets naming every occurrence.

A path is `SEG.field[[n]][.component[.subcomponent]]`, and **an absent `[n]` means the first repetition** —
uniformly, read and write, at every level. `Hl7PathRef.Repetition` is a plain `int` rather than a nullable
one so that default lives in the type.

**This was a data-corruption bug, not a missing feature.** `ComputeFieldValue` split on the component
separator alone, so substituting into a repeating field rejoined it without the later repetitions:
substituting a patient identifier deleted the others from the message being replayed, and the result still
parsed and still sent. Reachable from the Simulator’s substitution inputs, and untested — no fixture in the
repo had a repeating field, every `~` being an `MSH-2` declaration.

### Reading one field — `ParsedMessage.Field(segmentId, position)`
Bounds-checked, empty when the segment or the position is absent. It exists because `DeviceTracker`,
`ReceiverEndpoint` and `StreamInstance` had each written the same private helper, with three different
bounds-check idioms between them — a helper nobody can find is one the next person writes again.

It takes a **position** and offers no named accessors, deliberately. Field positions are expected to become
profile-configurable, so a `ControlId` property would bake MSH-10 into the model; this signature is unchanged on
the day an `Hl7Layout` supplies the number instead of a literal. Callers holding a local `msh` and reading
several fields with *per-field fallbacks* (`Hl7Validator`, `AckBuilder`) keep their inline reads — different
work, and routing them here would turn one segment lookup into one per field.

### The live feed items — what a row can show
A feed row is exactly what the batch item carries — `SentFeedItem` or `ReceivedFeedItem` in `Api/Endpoints/`, one
named type per direction for both the hub event and the read-back, so the two cannot describe one row differently
— and an HL7 column is a backend change before it is a UI one. **What the message was is read at the moment it went
or arrived**: the Receiver's `ReceivedNotification` always did, and the Simulator's `SentMessage` does too, because
a stream's source can be changed once it stops and a lookup of `Messages[SourceIndex]` later would describe a send
by a message it never sent. Both items carry **MSH-3..6** (the routing pairs, sender and receiver,
each pipe-joined) and **MSH-10** (the control id — what an acknowledgement
names in MSA-2, so a correlation finding is unreadable without it) and **MSH-7** (the message's own timestamp,
distinct from the wire time beside it), extracted server-side where parsing already lives rather than re-parsed
in the renderer.

MSH-7 is **nullable, and not `StartTime` forwarded blindly**. Both directions build a stand-in `ParsedMessage`
for unparseable input whose `StartTime` is *now*, so passing it through would report the moment of receipt as
the timestamp the sender wrote — a value that looks entirely plausible and is invented. A parsed message with no
readable MSH-7 separately carries the `DateTimeOffset.MinValue` sentinel. Both mean "no timestamp", and the feed
renders an em dash rather than a number.

The two registries are now **identical in ids and order**, differing only in the wire-time label, which
timestamp they read and how they render the acknowledgement — the routing pair closed the last gap, where the
Receiver had a `sender` the Simulator lacked. `copyColumnsAcross` therefore drops nothing in practice today;
it is kept because the registries are free to diverge again and because it still discards an id saved before a
column was removed.

**The patient identifier is the one column whose *rendering* is governed by a setting**
(`hl7.patientIdDisplay`, Masked or Full, defaulting to Full). It is the only field here that identifies a
person, so how much of it appears in a scrolling list is the operator’s call rather than this codebase’s.

**What that setting does not do, stated so nobody infers otherwise:** `MessageViewer` renders the full raw
message, PID-3 included, and `GET /api/streams/{id}/messages/{index}` returns it — inspecting messages
faithfully is the tool’s purpose. Masking therefore governs what is readable while scrolling a feed, and
protects nothing. Default Full follows from that: the column is opt-in, so nothing appears unrequested, and
once requested the honest default is the value the tool actually holds.

A registry is a module constant and cannot read settings, so `FeedColumnDef.render` takes a
`FeedRenderContext` third argument that the two views — its only callers — build from settings. Masking at
ingest was rejected: the choice would be baked into feed state and changing it would not re-render rows
already on screen.

On the UI side the column registries are the single source of truth for both rendering and configuration, so a
column that exists is a column the settings panel offers. `FeedColumnDef.defaultVisible` is what lets a column
be registered without being shown to someone who has never configured theirs — MSH-7 is the first to want it,
being useful beside the wire time and noise on its own.

The items are in `openapi.json` through the two read-back endpoints, so the renderer types both directions' rows off
the generated contract (`SentItem`, `ReceivedItem`) rather than hand-written mirrors of a SignalR payload.

### Applying a conformance profile

An `Hl7Standard` is a base HL7 version plus the `AppliedProfile`s over it. `IheProfileCatalogue` lists only
profiles this build implements, so selecting one is never a claim the code cannot back, and each is backed by a
conformance profile — NIST's for PCD, IHE's own for ITI — imported into an embedded JSON resource.

**A message type does not identify a profile.** DEC and IDCO both publish `ORU^R01^ORU_R01`, and a target may
apply both, so `IheMessageProfiles.FindAll` returns every candidate for a key and `Hl7Validator.ApplicableProfiles`
picks between them by running each profile's own published **MSH-21 constraint** through
`IheConstraintEvaluator`. Running the constraint beats comparing MSH-21 against
`IheProfileInfo.MessageProfileIdentifier`: a profile admits several universal ids, so a literal match misfiles a
conformant message. An unvalued MSH-21 short-circuits first, because a profile constraint passes when its path is
absent and every candidate would otherwise claim the message. Where the choice cannot be made, the message gets
`Profile-Ambiguous` — a Warning, per message rather than on the target, since a target applying both profiles
serves every message that identifies itself.

**Structure placement is not a fallback discriminator.** Choosing the governing profile by which published
structure the message places against looks better than assuming the first when MSH-21 is unvalued or matches no
applied profile, and it is wrong, because the structures of profiles sharing a message type overlap. Measured on
2026-08-07 over the thirteen publisher reference messages: IDCO's [PCD-09] message places against DEC's structure
and both of PCIM's as well as its own, and each of PCIM's [DEV-51] and [DEV-52] messages places against both PCIM
structures. MSH-21 is the only discriminator the publishers provide; where it cannot decide, the message gets
`Profile-Ambiguous`, naming the competing profiles and the one assumed, and no structural guess is made.

**A profile that publishes no MSH-21 constraint is not a candidate to choose between; it always applies.** IHE's
ITI profiles publish none, so where PIX and PAM both define a type the message is walked against each and the
findings merged — one finding per defect, each naming the profiles that stated it once more than one applied. The
Key Design Decisions row on joint judgement has the argument and the rejected alternative.

**One `(profileId, messageType)` key may hold several profiles.** PCIM publishes [DEV-51] and [DEV-52] as one
`ORU^R01^ORU_R01`, separated only by MSH-21. Several are allowed at load time **only while each describes MSH-21
differently**, so the seven identical published ACK profiles still refuse to load twice — and so two
identifier-less profiles for one message are refused under one id, which is why PAM's two transactions, both
publishing `ADT^A40^ADT_A39`, are two catalogue entries.

**Every embedded profile loads on first use, all at once.** `IheMessageProfiles` parses the whole directory behind
one `Lazy`, so the first validation pays for every profile in the build. Measured on 2026-09-15, Debug build,
.NET 10.0.12, five runs each: 245–280 ms for 24 profiles, 431–448 ms for 64 once PAM's 39 and PIX's `ADT_A05`
were embedded. Roughly linear in the resource set, and a one-off per process.

**What a profile states about itself** lives on `IheProfileInfo`: `MessageTypes` is the one home for its
transactions — the validator's MSH-9 pin reads it and `Hl7MessageStructures.GeneratableTypesFor` offers the
intersection with what is synthesisable; `IheProfileInfo.DefinedOverVersion` is the HL7 version its transactions are defined
over, which IHE states inside each transaction's own HL7 Conformance Statement, making it part of the definition
rather than a parameter; `TfRevision` names the framework revision its constraints were read from.

**`TfRevision` has no production consumer**, so a pin in `Hl7StandardTests` is the only executable thing holding
it — worth knowing before trusting that a wrong revision would surface on its own. It moves only once a profile's
constraints have actually been re-read, never per change proposal, which is the same discipline
`RequirementSource.Dev` enforces for a citation.

**A segment the structure cannot place is classified four ways, and only one is a verdict.** A `Z`-prefixed
segment the structure never names is `Profile-LocalSegment`, because HL7 reserves that prefix and the message is
conformant — and where such segments end the message they are set aside before matching, so the rest is still
checked in place. A segment `IheMessageProfile.StructureSegments` does name, appearing where the structure cannot
accept it, is `Profile-SegmentOrder`, an Error. A segment marked unsupported everywhere is
`Profile-SegmentNotSupported` alone, so one defect is reported once. Anything else is
`Profile-StructureUnresolved`, a Warning about the analysis rather than the message.

**The generator's half is `Hl7MessageStructures.ModelledFor`**: an entry written for one profile is withheld when
a *different* applied profile claims its type. That is what makes IDCO validate-only, and it is scoped to the
conflict — a rule of "the modelled profile must be applied" would withhold `ORU^R01` from base targets entirely.

**`IheDatatype.Name` carries the base HL7 type** for every field and component a profile's segments reach, which
is what `Profile-DataType` judges. `IheContentModuleCatalogue` catalogues content modules apart from profiles and
answers `AppliesWithin`, since every caller asking whether a module is known also needs to know where it applies.

**The importer refuses to guess**, which is how its grammar grows: `<FORALL>` and `<EXIST>` are n-ary `and`/`or`,
established from the publisher's own `<Description>` text rather than inferred. Only `Profile.xml` is
per-transaction in a NIST export — the value sets, bindings and constraints are one document each across PCD and
are stored once. A profile resource is named `<catalogue-id>-<transaction>-<structure>.json`
(`pcd-dec-PCD-01-ORU_R01.json`), the transaction derived from `Message.Name` and used for the **filename only**,
because two profiles publish the same export filename and writing it into the JSON would rewrite every committed
resource.

### Where the standards come from, and what may be stored

`standards/README.md` is the authority, and it sorts sources into three tiers rather than treating them alike.
**NIST-published** artefacts — the RTMMS nomenclature exports and the DEV/PCD tool's profile exports — are stored
in the repo, so the SHA-256 in each generated `*.provenance.md` is checkable and a re-import can be run by anyone
with the checkout. **IHE Technical Framework PDFs** are cited with a public URL and never stored, their
redistribution terms being unverified. **HL7 v2.x standard text** is never stored at all: the licence forbids
redistribution, so a requirement cites the section and paraphrases it.

That middle tier has a practical consequence for anyone sourcing a rule from a supplement: the document has to be
read without being kept. These PDFs defeat ordinary text extraction and `pdftoppm` is not available here, so the
working technique is to inflate the content streams and pull the text-showing operators. **Report candidates
against decoded** when doing it — an early attempt silently decoded 1 stream of 984 and read as "the document has
no text" rather than as a bug.

### Checking the acknowledgement — `AckInspector.cs` (`Hl7.Core`) + `StreamInstance`
`AckParser` answers *was it acknowledged*; this answers *was the acknowledgement any good*. Two questions, and
they live apart for a structural reason:

- **Structure** — an `ACK` requires `MSA` — is a property of one message, so it is an entry in
  `Hl7MessageStructures` and `Hl7Validator` reports it like any other required segment. The blast radius is
  wider than the Simulator that motivated it, and deliberately so: an acknowledgement arriving at a **Receiver**
  is now checked the same way. That also forced `KnownTypes` and `GeneratableTypes` apart — the generator reads
  the same map, and teaching the validator about `ACK` had silently told it to synthesise one.
- **Correlation** — `MSA-2` must name the `MSH-10` just sent — needs *two* messages, which `Hl7Validator`’s
  `Validate(ParsedMessage)` contract cannot express. Hence `AckInspector.Correlate(ack, sentControlId)`. It sits
  in `Hl7.Core` rather than in `Hl7.Simulator` because the rule is HL7’s, not simulation’s, and because that is
  what lets the conformance suite test it directly.

**How the bytes get there.** `SendResult` already carried `RawResponse`, but `SentNotification` carried only
`AckCode`, so the bytes stopped at Core’s boundary. Core must never learn HL7, so it now carries the response
through **as opaque bytes** and `StreamInstance` — the first layer entitled to know what they mean — parses,
validates and correlates them, publishing a `SentMessage{Send, AckFindings}`. The worker path relays the same
bytes base64-encoded on its `sent` event: without that, a stream dispatched out of process by the 200ms
threshold would silently skip checking, which is the divergence the two-runnables rule exists to prevent, and
the half that fails quietly.

**Per stream, not per application.** `CreateStreamRequest.ValidateAcks` defaults to true — omission gives
checking rather than silence, since the other default fails by reporting nothing. It is a switch at all because
checking costs a parse and a validation pass per message, which is real at the rates that put a stream on the
worker path; it mirrors the Receiver’s `ValidateOnReceive`, which is per-receiver for the same reason.

### `MllpCodec.cs` (`Hl7.Core`) — TCP, stream-framed
- **Egress** (implements `IMessageChannel`): frame payload (`0x0B` … `0x1C 0x0D`), send over the channel, read response, `AckParser` → `SendResult`
- **Ingress**: an `MllpFrameReader` per connection turns byte chunks into complete frames; `AckBuilder` builds the ACK and writes it back (MLLP-framed). `RawCodec` is the no-framing variant (configurable segment-terminator heuristic)
- **`MllpFrameReader` is a byte-at-a-time state machine, and that shape is the point.** Rescanning a growing buffer
  from its start on every read is the obvious implementation and costs O(n²) in a frame's size, so a peer
  dribbling one large frame in small reads makes the receiver do quadratic work; examining each byte once makes
  the cost independent of chunking. It holds at most one frame: bytes outside a frame are dropped as they arrive,
  a start block inside an open frame restarts it (the fragment before it was a write the sender abandoned), and a
  payload past `MaxFrameBytes` (16 MiB) throws. That limit exists because nothing else bounds a peer's memory — a
  connection that never sends an end block would otherwise be held for ever. The exception is unnamed
  (`InvalidDataException`, no `INamedFailure` kind) because a named kind is a contract change the renderer has to
  translate, and the failure is already readable as it stands

### `DatagramCodec.cs` (`Hl7.Core`) — UDP, datagram-bounded
- **Egress**: one message per datagram (optionally MLLP-wrapped); UDP gives no delivery guarantee, so ACK is best-effort — if the peer replies with a datagram, `AckParser` reads it, else `SendResult` = `NoAck`
- **Ingress**: each received datagram is one message; `AckBuilder` may reply to the sender's endpoint if ACKs are enabled

### `HttpCodec.cs` (`Hl7.Core`) — HTTP, request/response
- **Egress**: POST the message as the request body (`application/hl7-v2`); the HTTP response body is the ACK → `AckParser` → `SendResult` (HTTP status also mapped: 2xx≈AA, 4xx/5xx≈AE/AR)
- **Ingress**: each inbound POST body is one message; `AckBuilder` writes the ACK as the response body

### `Hl7ScheduleBuilder.cs` (`Hl7.Simulator`) — builds Core `SendSchedule` before first `Start`
- All timing pre-computed; each `SendSlot.Payload` = the (substituted) message's encoded bytes
- **Timestamp-delta mode** (periodic and aperiodic):
  - `Δt[i] = StartTime[i+1] − StartTime[i]` (from `MSH-7`); preserves every actual gap including irregular intervals
  - Optional **GapCapMs**: clamps any `Δt` over the cap; capped gaps surfaced as `TimingWarning`
  - **Loop wrap gap** = last message's `Duration` (`EndTime − StartTime`); also subject to GapCapMs; if `Duration` null, flagged as `TimingWarning`
- **Fixed-rate mode**: `offset[i] = i × (1000ms / rate)`; aperiodic source timing intentionally discarded
- **Single-message template** (`messages.Length == 1`): timestamp-delta is not applicable (no inter-message gaps), so the builder requires a **send frequency** (`FixedRateHz`, or interval ms) — the one message is scheduled at offset 0 with a **loop wrap gap = 1000ms / frequency**, repeated per `LoopCount` (default infinite). The builder rejects timestamp-delta mode for a single message with a `TimingWarning` directing the user to set a frequency
- `SpeedMultiplier` baked into offsets after gap-capping: `offset[i] = rawOffsetMs / speedMultiplier`
- Schedule summary returned to UI: total messages, cycle duration, max gap, capped count, `TimingWarning[]`

**Fresh control IDs: the HL7 layer says where, Core writes what.** A stream created with `freshControlIds` sends
every message under a new `MSH-10` (`spec-conformance.md` §6.4), and the schedule still freezes bytes. So the
builder writes a placeholder into `MSH-10` through `FieldSubstitutor` — which also pads an MSH that stopped short
of the field — and records its byte range as `SendSlot.IdentifierSpan`. `ScheduleExecutor` knows nothing of HL7:
for a spanned slot it copies the payload with a `SendIdentifiers` token over the span, and reports the token on
`SentNotification.SendIdentifier`, which `ReviewAck` correlates against and `EventRelay` puts in the feed. The
copy is made **before** the wait for the slot, so the send instant costs nothing extra. Because the span travels
inside `SendSchedule`, the worker needs no HL7 flag in its start command: it runs the same executor and relays
the token on its `sent` event. A per-run random prefix rather than a counter or the epoch, because a counter
restarts with the stream and Start All shares one epoch across streams — either repeats IDs a receiver has seen.
**Rewriting `MSH-10` per send in the HL7 layer is the obvious alternative and is wrong here**: the executor is
Core's, so the rewrite would need an HL7 callback threaded into Core and an HL7 switch in `WorkerStartCommand`,
plus a parse or re-encode per send on the path the executor keeps tight. **The flag lives on the stream, not in
`ReplayOptions`**, which is timing alone by contract; `StreamManager` routes both schedule builds — scheduling and
repointing the source — through one helper, so neither can drop it. No stored copy of each send exists; the
message opened from a feed row is rebuilt from the stored one and the row's `controlId` (`StreamInstance.AsSent`).

### `StreamInstance.cs` / `StreamManager.cs` (`Hl7.Simulator`)
- `StreamInstance` wraps a Core `StreamRunner` (schedule + a transport-appropriate codec `MllpCodec`/`DatagramCodec`/`HttpCodec` over an `ITransportChannel` + executor) plus HL7 metadata (template id, substitutions, descriptor)
- `StreamManager`: `ConcurrentDictionary<StreamId, StreamInstance>` + template registry; creates instances (applies `FieldSubstitutor`), builds schedules (`Hl7ScheduleBuilder`), and delegates start/stop/epoch-sync to Core `StreamCoordinator`

### `SynapticLens.Hl7.Worker` (subprocess for high-frequency streams)
- Spawned via Core `WorkerHost` for streams where `MinIntervalMs < WorkerThresholdMs`
- Receives `{SendSchedule, TransportOptions, Epoch}` (JSON) on stdin
- **Timing**: dedicated foreground thread, `Stopwatch` + `Thread.Sleep(1)`/busy-wait hybrid for sub-15ms accuracy; avoids .NET thread pool
- Runs Core `ScheduleExecutor` with the transport-appropriate Hl7 codec over its own `ITransportChannel`
- Writes JSON event lines to stdout: `StreamProgress`, `AckReceived`, `StreamLooped`, `StreamComplete`, `StreamError`
- Host relays stdout events to SignalR — identical event shape to in-process streams; clean exit on stdin EOF, which is how a stop reaches it. Any other exit without a `complete` or `error` line is a failure, reported with its stderr (see `WorkerHost` above)

---

## Receiver Domain Design (`SynapticLens.Hl7.Receiver`)

The inverse of the Simulator. Receives inbound HL7 over any transport, ACKs, and routes messages to sinks.

### `ReceiverEndpoint.cs`
- One per receiver: owns a Core `ITransportEndpoint` (TCP listener **or** client, UDP, or HTTP per `TransportOptions`) + a transport-appropriate codec (`MllpCodec`/`DatagramCodec`/`HttpCodec`) per channel
- On each complete inbound message (codec ingress): `Hl7Parser.Parse()` → `ParsedMessage`; if `ValidateOnReceive`, run `Hl7Validator`; the codec's `AckBuilder` path writes the ACK back over the same channel; route the message to all configured sinks
- Emits per-message `received` notifications; the host batches into `MessagesReceived` SignalR pushes (~100ms/N), identical batching to the simulator feed

### `ReceiverManager.cs`
- `ConcurrentDictionary<ReceiverId, ReceiverEndpoint>` — **multiple receivers run in parallel**, each fully independent (its own transport endpoint, codec, sinks, capture buffer). E.g., an MLLP/TCP listener on 2575, an HTTPS endpoint on 8443, and a UDP listener can all run at once
- `start` (`ReceiverOptions` → open/listen per role+protocol), `stop`, `list` with status; `startAll`/`stopAll` mirror the Simulator's batch controls
- Server-role receivers must bind distinct ports (port-conflict surfaced as a `ReceiverStatus = error` with detail); client-role and UDP receivers may target distinct remotes
- Each endpoint holds a `CaptureBufferSink` (the newest `ReceiverOptions.CaptureCapacity` parsed messages); `promote` hands what it holds to the Api `ImportRegistry` → `sourceId` usable by Analyzer/Simulator, with the count it had already let go

### Sinks (`ISink`)
- `FileSink` — appends each received message to a capture file; format `RawMllp` (exact framed bytes) or `NewlineDelimited`; flush policy bounded so capture survives a crash. A file it cannot open or write latches it `Failed`: it throws once with the reason, which the receiver reports once, and writes nothing more (Receiver models above have why)
- `CaptureBufferSink` — keeps the newest received messages in memory for the live view and promotion, **bounded
  at `ReceiverOptions.CaptureCapacity` (default 50,000)**: past it the oldest goes and is counted, and the count
  is published as `captureDropped` on the descriptor and as `dropped` on a promote. Unbounded, it is the one
  thing a soak cannot survive — measured 2026-10-01, a receiver held about 3.5 KB per generated PCD-01, and
  two receivers at 4,000 msg/s took the Api past 4.7 GB in five minutes. 50,000 is about 175 MB of those per
  receiver, which is hours of history at a device's rate and minutes at a soak's. **Newest rather than oldest**,
  because what an operator promotes mid-run is what just happened. The `FileSink` is unaffected and stays the
  complete record. **The feed still opens a message by its receive counter**: the counter is never reset and the
  capture is never cleared, so `GET /api/receivers/{id}/messages/{index}` reads position `index − dropped`, and a
  message already let go is refused as `MessageNoLongerHeld` rather than answered with whichever message now
  sits at that position. The Simulator has no counterpart to bound: it holds the source it sends, not what it
  sent
- Sinks are independent; UI feed, file, or both can be active per `SinkConfig`

> **Planned / not shipped — `LiveAnalyzer`.** A timer that snapshotted the `CaptureBufferSink` and ran the
> analyzer over it, pushing `LiveAnalysisUpdated`, once lived here. It was removed with the Analyzer tab;
> `Hl7.Receiver` no longer references `Hl7.Analyzer`. Retained as a design note for if live analysis returns (see
> the §3 note).

---

## Analyzer Domain Design (`SynapticLens.Hl7.Analyzer`)

Operates entirely offline (no TCP). Takes a parsed message set (from the same `Hl7Parser`) and produces an `AnalysisResult`. Reuses `Hl7Validator` from Core — no duplication.

### `DeviceTracker.cs`
- Groups messages by device key = `MSH-3` (Sending Application) + `MSH-4` (Sending Facility); configurable key (e.g., add `PV1-3` location)
- Produces a `DeviceTimeline` per device: ordered messages, first/last timestamp, message-type breakdown
- Handles single-device captures (one timeline) and interleaved multi-device captures transparently

### `GapAnalyzer.cs`
- Per device timeline: compute inter-message intervals from `MSH-7`
- Statistics: count, min, max, mean, median, p95, p99, standard deviation
- Outlier detection: flag intervals exceeding `mean + k·stddev` (configurable k) or an absolute threshold
- Detects suspected missing messages where an interval is an integer multiple of the modal interval (for periodic devices)

### `ComplianceReporter.cs`
- Runs `Hl7Validator` across all messages; aggregates `ValidationResult[]`
- Produces compliance summary: total messages, pass/fail counts per message type, violation breakdown by rule
- Per-device compliance rollup (which devices emit non-compliant messages)

### `StreamAnalyzer.cs`
- Top-level orchestrator: `Analyze(ParsedMessage[], AnalysisOptions)` → `AnalysisResult`
- Composes `DeviceTracker`, `GapAnalyzer`, `ComplianceReporter`
- Synchronous, in-process — analysis is fast and read-only (no Worker/SignalR streaming needed; returns full result in the REST response)

Analysis runs via `POST /api/analysis` (see the contract, `openapi.json`), which returns the full `AnalysisResult` synchronously. The Analyzer consumes `ParsedMessage[]` from the shared `ImportRegistry`, so it depends only on `Hl7.Core` — never on the Simulator or Receiver. (Report export and a workspace UI are planned, not shipped — the Analyzer is backend-only today.)

---

## Generator Domain Design (`SynapticLens.Hl7.Generator`)

The write counterpart to the Analyzer. Same shape: depends only on `Hl7.Core`, never on a sibling; synchronous and in-process; consumed over REST and registered into the shared `ImportRegistry`.

### `GenerationSpec.cs`
- Record describing what to synthesize: `MsgType` (required), `Standard` (defaults to `Hl7Standard.Default` = DEC over v2.6), `Count`, `SendingApplication`/`SendingFacility`/`ReceivingApplication`/`ReceivingFacility`, `PatientId`/`PatientFamilyName`/`PatientGivenName`, the demographics below, `IntervalMs`, optional `StartAt`, `Fields`, `LocalSegments`, `OptionalSegments`, and `Instances`.
- The routing/identity fields carry **non-empty defaults on purpose**: under the default IHE standard MSH-3..6 are R+, so defaulting them to empty would make the out-of-the-box call emit output its own validator rejects.
- **The demographics default to unset, for the opposite reason.** `PatientBirthDate` (PID-7),
  `PatientSex` (PID-8), `PatientStreet`/`PatientCity`/`PatientState`/`PatientPostalCode` (PID-11) and
  `PatientPhone` (PID-13) are *required-but-may-be-empty* under the PCD profiles, so an absent field is
  conformant and a default would be an invention. `BuildPid` trims trailing empty fields, which is what keeps a
  spec naming none of them encoding the exact PID it always did.
- **They are typed, not stringly typed, and composites arrive by component** — see the Key Design Decisions
  entry. `DateOnly` and `AdministrativeSex` make a value the profiles' `DTM` format constraint or Table 0001
  rejects unrepresentable, and `BuildHomePhone` places the number in the XTN component PID-13's profile
  actually admits rather than the one it reads like.
- **`Fields` is the escape hatch, and the typed properties above are not redundant beside it.** A path reaches
  one field; `PatientId` reaches six — `BuildSegment` weaves it through PID-3, MRG-1, ORC-3, OBR-2, OBR-3 and
  QPD-3. Collapsing the typed properties into pre-seeded fields would therefore *lose* behaviour, not
  simplify it. They are the conformant-by-default layer; `Fields` sits on top.

### `TriggerEventContent.cs`
- Per-trigger facts keyed `CODE^EVENT`, one cited entry per trigger: the visit — PV1-2 patient class and whether
  PV1-44 is valued, reached through `PatientClass` / `CarriesAdmitTime` — and, for a query trigger, the query —
  QPD-1's Message Query Name and the form QPD-3 takes, from the IHE ITI transaction that profiles it, reached
  through `QueryName`.
- **Lives here rather than in `Hl7.Core`**, and the Key Design Decisions entry says why: nothing validates
  PV1-2 or QPD, so these are facts one side reads. Contrast `Hl7MessageStructures`, which is shared precisely
  because both sides do.
- **The visit map falls back to a default and the query map does not.** An unentered trigger claims nothing
  about its visit, but a query has no neutral name — any fallback would put something other than the query's
  name in QPD-1 — so a query trigger without an entry is refused, and the generator's every-type theories catch
  one added without it.
- Lookups reduce the message type with `Hl7MessageStructures.KeyOf` before indexing, so the fully qualified
  `CODE^EVENT^STRUCTURE` form is answered rather than silently missed — live here because the generator
  qualifies MSH-9 itself.

### `Hl7MessageGenerator.cs`
- `Generate(GenerationSpec)` → `GenerationResult` (messages **and** substitution warnings).
- Required segments come from `Hl7MessageStructures` in `Hl7.Core` — the **same map `Hl7Validator` reads**, so the generator emits exactly what validation demands and the two cannot drift.
- `BuildSegment` switches over `Hl7Segments` constants (EVN/PID/PV1/MRG/ORC/OBR/OBX/TXA/QPD/RCP); no segment ids or delimiters are hardcoded (`EncodingChars.Default`). Three segments have their own builders, all because they reach past the fields they always value: `BuildPid` for the optional demographics, `BuildPv1` for what the trigger event implies about the visit, and `BuildQpd` for the query it names. PID-3 and a PIX query's QPD-3 share one `PatientIdentifier` CX, so a generated query asks about the patient the rest of the set describes. `Sparse` writes a segment as (position, value) pairs — PV1-44 is what makes it worth having — and `TrimTrailingEmpty` keeps both from reeling out separators to the highest position touched.
- Builds field arrays → `Hl7Encoder.Encode` → join → `Hl7Parser.ParseFile`. Round-tripping through the real encoder/parser means the encoder keeps sole ownership of the MSH field-separator quirk, and the result is shape-identical to an imported file.
- Per message: unique MSH-10 (`{runId}{index:D4}`, kept ≤ 20 chars for the field-length rule); MSH-7 advanced by `IntervalMs` from `StartAt`.
- Unknown `MsgType` → `GenerationRefusedException`, answered as a 400 problem (see Failure responses).
- **A refusal is its own exception type because its message is read by a person.** Every refusal carries a
  sentence written for whoever asked, and it reaches the caller verbatim as the problem's `detail` — which
  `ArgumentException` cannot carry: it appends `(Parameter 'spec')` to any message given a parameter name and
  exposes no accessor for the sentence without it. `ArgumentNullException.ThrowIfNull` stays for genuine contract
  violations, which the host answers as a detail-less 500, so a null spec is refused by the endpoint first in its
  own words.

**A field states how its values spread, and that mode is not inferred.** `GeneratedField` carries a
`FieldValueMode`: `Uniform` puts the first value on every message, `Cycle` gives message *i* value *i % count*.
The obvious alternative — one value means uniform, several mean cycle — was **considered and rejected**, because
it makes typing a second value silently change what the first one meant. That is the same quiet mode-switch this
codebase treats as a defect elsewhere (Vite's port fallback, the profile matcher's silent degradation), and the
cost of avoiding it is one enum. The combination the mode makes contradictory — `Uniform` with several values —
is **reported rather than truncated**, because silently dropping the extras would rebuild exactly the ambiguity
the mode removes. A field with no values at all is reported the same way.

Cycling is what makes a generated source worth analysing: `DeviceTracker` keys a device on MSH-3|MSH-4, so a
uniform set is one device however many messages it holds, and the Validator's device rollup, the per-device
timing view and a Receiver's grouping all get a single bucket. `GenerateEndpointTests` pins the payoff rather
than the mechanism — six messages cycling MSH-3 across two applications must produce a rollup reporting **two**
devices. Independent fields may cycle at different periods (verified live: a 2-value MSH-3 and a 3-value PID-3
interleave over six messages without interacting).

**Values are separated by newlines in the form, and that choice is provable rather than conventional.** A segment
is newline-delimited, so an HL7 field value cannot contain a newline — unlike a comma, which appears in real
values. The row therefore uses a `Textarea` in *both* modes rather than swapping to an `Input` for `Uniform`: an
`Input` cannot show or hold lines 2+, so switching a row to uniform would silently discard what had been typed,
and the backend's "applies uniformly but lists N values" warning would then be about values the user could no
longer see.

**Substitutions are applied last, and that ordering is the design.** `FieldSubstitutor` runs over the parsed
result, so a path can reach any field the structure produced rather than only the ones a template exposes — and
the set is conformant by construction *before* the caller's edits land on it. That is what lets the guarantee in
spec §8.2 stay precise while the feature exists at all: the base is guaranteed, the edits are reported.

**A non-conformant substitution is generated and reported, never refused.** The endpoint already validated every
generated set and returned the findings, so reporting cost no new mechanism, and refusing would have removed the
ability to produce deliberately-invalid messages — which is exactly what a receiver's rejection path needs to be
tested against. One boundary is deliberate rather than accidental: a substitution **cannot add a segment** (paths
reach what the message carries; an absent one is reported).

**Segments are added by `GenerationSpec.LocalSegments`, and only local ones.** A Z-segment is appended after the
required segments as a bare id and valued through `Fields`, so it gets uniform and cycled values, and the
warnings, with no second mechanism. Appending is available to a local segment precisely because no structure
describes it; a *standard* optional segment has a published position and is added by `OptionalSegments` instead
(below). Three requests are refused rather than generated: a malformed id, a duplicate (a second instance is a
count in `Instances`, below, and two ways to ask for one thing is one too many), and a Z id an applied profile
defines — PAM's `ZBE` — which is not local under that target. A generated local segment costs the
verdict nothing but its own `Profile-LocalSegment` Warning, because the validator sets a trailing local run aside
before matching; without that, one appended Z-segment would switch off every positional check in the message.

**Standard optional segments come from the profile's structure, and the offer is derived rather than listed.**
`GenerationSpec.OptionalSegments` names positions the published structure leaves to the message, and
`IheMessageProfile.TryOrderSegments` — the write counterpart of `TryPlaceSegments`, walking the same tree in the
opposite direction — decides where each one lands, so the listing order carries no meaning. The tree is the only
possible source: a name can occupy several positions, so an order derived from the flat required-segment map
would reject conformant messages. **What is on offer is computed per target and type, never enumerated**, which
is what keeps it true as the embedded profiles change: the structure must place the name exactly once somewhere
it does not require it, the message must not already carry it, the instance this build would emit must value
every field the profile requires at that position and leave empty every field it forbids, and the resulting
message must resolve back against the structure. **The last two conditions are not refinements of the first
two**, and each was found by the theory that validates every offer rather than by reading the profiles: a
template written for a segment's *required* role need not suit an optional position elsewhere — PAM requires
OBX-11, which the `OBX` template leaves empty, while ACM forbids PV1-1, which the `PV1` template values, so each
profile declines the template the other accepts — and a well-placed position can still be unreachable alone,
because the matcher enters an optional group only on the segment opening it, which is why PAM's `IN2` is not
offered and [PCD-01]'s `TQ1` is. Asking the matcher rather than reasoning about leading segments is deliberate:
the reasoning already exists as `LeadingNames`, and a second copy could disagree with the one the validator
uses. A generated optional segment costs the verdict nothing at all, which is the difference from a local one —
the structure places it, so every positional check passes over it like any other segment.

**More than one instance of a segment is a count, `GenerationSpec.Instances`, bounded where the run lands.** It
is the within-message axis, stated apart from a field's `Mode`, which is the across-messages one — the two are
easy to mistake for each other, and three vital signs asked for by cycling come out as three one-observation
messages. A count applies to a segment the message carries **once**, whichever of the three routes carried it,
and the instances are a run where the one would be, each valued through `Fields` by its own path (`OBX[2].5`).
**One mechanism rather than letting an id be listed twice**: listing twice would serve optional and local
segments and not a required one — an observation is required — so it would need a count beside it anyway, and
two ways to ask for one thing is how they come to disagree. The refusals for a repeated optional or local id
stay, pointing at the count.
- **The bound is read at the node the run lands on, by the ordering walk itself.** `TryOrderSegments` returns
  each run with its node's `MaxOccurrences`, multiplied by its group's where the run is all the group emitted and
  the segment can open it with nothing else required: [PCD-01]'s OBX opens an `OBSERVATION(0..*)` holding only
  it, so it is unbounded, while its OBR shares `ORDER_OBSERVATION` with those observations, so a second OBR would
  open an order the OBX then leave, and it stays at one. A name can occupy several positions with different
  bounds — OBX sits in `PATIENT` too — so a bound looked up by name would describe a position the message does
  not use; reading it in the walk that places the run is what makes the offer, the refusal and the placement
  describe one position. `TryPlaceSegments` still checks no cardinality; the generator is the only side that
  needs a bound, because it is the only side choosing a count.
- **Where no profile publishes the structure, `BaseStructureRepeats` decides**, and it lives in `Hl7.Generator`
  for the reason `TriggerEventContent` does: the validator reads no cardinality, so a copy beside
  `Hl7MessageStructures` would advertise a check that does not exist. It lists only a segment that is a whole
  instance of a repeating group on its own — OBX in `ORU^R01` and `MDM^T02` (v2.5.1 §7.3.1, §9.5.2), and
  `ORU^R40` from ACM — and absence means one. A test holds it to never admitting more than a profile the
  generator builds the same type for; a profile may narrow the base standard — PCIM requires two PRT in every
  observation group — and a target applying it is not offered that type, so it is no evidence either way.
- **The offer is served on the optional-segment answer**, `repeatable`, because it is one chain with the offer: a
  count applies to an optional segment only once ticked, and both are keyed to the target and type.
- **A path names the occurrence** as `SEG[n]`, HL7's own notation and the one the UI already renders findings
  in, counted as `ValidationResult.SegmentOccurrence` counts — so a finding about `OBX[3]` and a write to
  `OBX[3].5` mean one segment. The grammar is in `Hl7Path`, so the Simulator's substitution reads it too; that
  is the parity answer rather than a side effect, because a replayed device file with twenty OBX needs the fifth
  as much as a generated one does, and the Receiver substitutes nothing.

**`FieldSubstitutor` lives in `Hl7.Core`, not in a domain.** It has two consumers that never reference each
other — the Simulator applies substitutions at instance-creation time so replay needs no runtime string work, and
the Generator applies them to a freshly synthesized set. Copying it would have duplicated the one part most worth
having once: `Hl7Path.ComputeFieldValue`, whose earlier version split a field on the component separator and so
silently discarded every repetition after the first. The models (`FieldSubstitution`, `SubstitutionWarning`) were
already in `Hl7.Core/Models`, which is what made the move small.

**`GenerationResult` carries warnings because a dropped substitution is otherwise invisible.** A path naming an
absent segment, or one that does not parse, changes nothing — and a caller told nothing would read that as
success. Returning the pair forces every call site to decide, and `GeneratedSetResponse` carries them to the UI.

**The warnings are per message on the wire and grouped by path in the UI**, which is not an inconsistency. The
substitutor reports once per message because that is correct for its other consumer: the Simulator's messages
come from a file and genuinely differ, so a path can miss one and hit the next. Every message in a *generated*
set has the same structure, so a path that missed one missed all — and one typo in a set of 1000 would otherwise
render as 1000 findings. `GeneratorWorkspace` collapses them with a count rather than the API pretending the
per-message facts do not exist. Found by generating against the running API, not by a test; there is a test now.

Generation runs via `POST /api/generate` (see the contract, `openapi.json`), which registers the result exactly
like an import. The **Generator workspace** drives it: a spec form (message type, count, target, and a collapsed
section for the MSH/PID values that all have working defaults) on the left, and on the right the set's own
validation verdict, which the endpoint already returns. Showing the verdict beside the output is the
generator-emits-what-the-validator-requires relationship made checkable by the operator rather than only by the
test suite.

The type list comes from `POST /api/generate/message-types`, which serves
`Hl7MessageStructures.GeneratableTypesFor(standard)`. Served rather than mirrored in the UI: `KnownTypes` and
`GeneratableTypes` deliberately differ (an ACK is checkable but not synthesisable), and a list written in the
frontend would be free to offer a type the generator refuses.

**It takes the target, and that is the correction the first version needed.** A profile pins MSH-9 to its own
transactions, so what can be synthesized narrows with the conformance target — but the endpoint originally
ignored it. Measured across all eleven generatable types: under DEC, ten produced a message the validator then
rejected; under ACM, all eleven did, so the tab offered no correct choice at all. The fact was already in the
codebase, as the MSH-9 sets `Hl7Validator` pinned — but privately, so only the rejecting side could read it.
`IheProfileInfo.MessageTypes` is now its one home and the validator reads it from there.

The narrowing is **per message type, not per profile**: ACM defines `ORU^R40` and `ORA^R41`, and offers the first
alone because only it has a known structure. A profile **defined over another HL7 version** offers nothing:
`DefinedOverVersion` carries DEC's v2.6 (PCD TF-2 §3.1.4.1.1), and nothing else catches that incoherence — the
validator has no profile/version rule, so a DEC-shaped message generated for v2.5 validates perfectly clean while
being a conformance claim nobody should make. ACM's is deliberately **absent**, because no source in this build
states its version and the catalogue's discipline is no entry for a position we cannot source.

**The hand map is a superset of its profiles, and that is the point.** An imported profile's `RequiredSegments` is
a conservative floor — only segments required where every enclosing group is itself required — so DEC's is
`{MSH, OBR}` and ACM's `{MSH}` alone. Generating from it would emit a PCD-01 with no patient and no observation,
and an alert with no observation; `Hl7MessageStructures` is what states the shape worth sending.
`HandMapCoversItsProfilesTests` pins the one direction that can break — the map may require more, never less —
and is candidly near-vacuous today, its value being a future re-import rather than evidence the current entries
are right. The exhaustive offering oracle is what evidences those.

Two per-profile facts moved out of the generator's DEC branches and into the catalogue, so a message claiming a
profile names *that* profile: MSH-9's qualified form (`ORU^R01^ORU_R01`, `ORU^R40^ORU_R40`) via `MessageTypes`,
and MSH-21's `MessageProfileIdentifier`, whose universal id and id type come from each profile's own embedded
MSH-21 constraint. ACM's leaves the optional entity-id and namespace components empty rather than inventing them
by analogy with DEC's, which has a publisher reference message to copy.

The generator refuses a type the target does not admit (`GenerationRefusedException` → HTTP 400) rather than relying on
the UI to have filtered: `spec-conformance.md` §8.2's clean-output guarantee is unconditional, and a guarantee
that depends on the caller's menu is not one.

---

## Electron Frontend Design

### `electron/main.cjs`
- On app ready: spawns the Api via `electron/apiLauncher.cjs` — the apphost `SynapticLens.Api.exe` (bundled when packaged; in dev, preferred over `dotnet …/SynapticLens.Api.dll` so the process is uniquely named for a `processName` debugger attach, falling back to `dotnet <dll>` if the apphost isn't built)
- Reads the backend port from the `SYNAPTICLENS_LISTENING <port>` stdout line
- Leaves the backend's stdin a pipe it never ends: the backend stops when that pipe closes, which is how a main
  process that dies without running `before-quit` still takes it along — see **Failure paths** below
- Stores the port and exposes it (plus settings/session + native dialogs) to the renderer via
  `electron/preload.cjs` (`window.synapticLens`)
- Holds the backend's lifecycle as one state (`electron/apiLifecycle.cjs`) and pushes every change to the window —
  see **Failure paths** below
- Locks the window to the app's own page, checks every IPC sender and refuses every permission
  (`electron/windowSecurity.cjs`) — see **Security model** below
- On `app.before-quit`: stops the backend through the lifecycle, so an exit it caused is not reported

### React Components

> The component names below match the real tree under `app/src/` (all `.tsx`). Four workspace types ship a UI —
> Simulator, Receiver, Generator and Validator; the Analyzer is backend-only (no components).

**App shell (workspace tabs)** — `workspace/`
- **`TabBar`**: user-spawned tabs — open any number, of any registered type, via the "+" menu. Each tab shows a
  type badge (icon + color from `workspaceTypes.ts`) and an editable display name
  (double-click to rename, persisted via `PATCH /api/workspaces/{id}`) and a close button (confirm if it has
  running streams/receivers).
  **Crowding is absorbed by the tablist alone.** Tabs shrink like browser tabs to a floor that still shows several
  characters of the name — the full name is the tab's `title` — and past the floor the tablist scrolls. ＋ and ⚙
  sit *outside* the scrolling element, so no number of tabs moves them off screen, and so the ＋ menu is not
  clipped by a scroll container. A tab label never wraps. The active tab is scrolled into view whenever it
  changes, since a tab activated off the end of the strip is otherwise selected where nobody can see it. The ＋
  menu opens towards whichever half of the window has room: ＋ follows the last tab, so on a crowded strip it sits
  against ⚙ at the right edge. The window's floor is **1024×640** (`minWidth`/`minHeight` in `main.cjs`), which
  is the size the `tab-bar-overflow` smoke flow drives it to — jsdom has no layout, so only a real engine can
  say where the controls land, and the flow asserts that its seven and thirteen tabs really did crowd the strip
  so it cannot pass on one that was never under pressure.
- **`Landing`**: the empty-state shown when no tab is open — a grid of the workspace types to spawn.
- **`WorkspaceHost`**: renders the active tab's component by type. **`WorkspaceProvider`** (context in
  `workspaceContext.ts`, tab state in `useWorkspaces.ts`) scopes every REST call and SignalR subscription to that
  tab's `workspaceId`; opt-in tab-layout persistence lives here too.

**Simulator workspace** — `simulator/`
- **`SimulatorWorkspace`**: hosts the shared `TransportConfigForm` (seeded from the `hl7.simulator.connection`
  setting), the shared `SourceLibraryPanel` to pick a source and create a stream (`POST /api/streams` with any
  `FieldSubstitution[]`), the shared `StartStopAllBar` for synchronized start/stop, and per-stream schedule/replay
  controls (`/schedule` → summary + `TimingWarning[]`, then start/pause/resume/stop). A single-message source
  swaps the timing-mode toggle for a frequency input.
  **The source library sits inside the new-stream form**, not beside it: picking a source is the first step of
  configuring a stream rather than a fixture of the tab, so it folds away with the form once a stream is live.
  The same panel appears again in a stream's **edit** block, where selecting a source calls
  `POST /api/streams/{id}/source` and repoints that stream. It is placed at this call site rather than inside the
  shared `EditConnectionPanel`, which the Receiver also uses and which has no source to pick. Opening an edit
  collapses the new-stream form, so the library is on screen once rather than twice.
- **`LiveStreamView`**: wraps the shared `MessageFeed` for `MessagesSent`/`AckReceived` — auto-scroll, per-stream
  filter, in-place ACK badges; row click → `MessageViewer` via `GET /api/streams/{id}/messages/{index}`. An
  **All streams** toggle in the feed header swaps the single-stream filter for every stream in the workspace,
  merged chronologically with a Stream column naming each row's origin (see `mergeFeeds` below). The mode is
  per-tab and in-memory — a view mode, not a persisted setting. Which data columns show, and in what order, comes
  from `hl7.simulator.feedColumns` (a **persisted** setting) resolved against the `SENT_COLUMNS` registry in
  `simulator/liveStreamColumns.tsx` — the single source of truth the feed renders from and the settings UI lists.
  A **filter box** in the same header narrows the feed to rows whose visible columns contain every term typed
  (`useFeedFilter`, below); it applies to each stream's buffer *before* the aggregate merge, so a match held
  outside the merged window is still found. Like the aggregate toggle, it is per-tab and in-memory.
  How many rows it **retains** is bounded by `hl7.simulator.feedBuffer` (`trimFeedBucket`, below), applied at
  ingest and re-applied when the policy changes; the header count is therefore the held count, not total-seen.

**Receiver workspace** — `receiver/`
- **`ReceiverWorkspace`**: hosts the **same** shared `TransportConfigForm` as the Simulator (identical
  protocol/role/framing/TLS/cert/mTLS options) plus receiver-only extras (sink config, "validate on receive"),
  the shared `StartStopAllBar`, and per-receiver Start/Stop with an editable-when-stopped config (via
  `POST /api/receivers/{id}/reconfigure`). Status via `ReceiverStatus`.
- **`ReceivedStreamView`**: real-time feed of **inbound** messages (shared `MessageFeed`, `MessagesReceived`);
  columns time / sender (`MSH-3`/`MSH-4`) / msg type / bytes / ACK-sent; row click → `MessageViewer` via
  `GET /api/receivers/{id}/messages/{index}`; a **Save as source** action promotes the capture buffer into the
  shared source library (`POST /api/receivers/{id}/promote`) so the Simulator can replay it. The mirror of the
  Simulator's aggregate toggle — **All connections** — merges every receiver's buffer, with a Connection column
  labelled by `receiverLabel()` (receivers have no user-given name, so it is the same protocol/role/port string
  the receiver list shows, from one helper so the two cannot drift). Its data columns are configured
  independently of the Simulator's, via `hl7.receiver.feedColumns` + the `RECEIVED_COLUMNS` registry
  (`receiver/receivedStreamColumns.tsx`), which today registers exactly the same columns as the Simulator’s —
  so a copy across drops nothing, and the filter survives only for a future divergence. Retention is bounded
  independently too, by `hl7.receiver.feedBuffer`. The header's **filter box** is the Simulator's, unchanged:
  both views drive the same `useFeedFilter`, so the two cannot narrow differently.

**Generator workspace** — `generator/`
- **`GeneratorWorkspace`**: the spec form (message type from `POST /api/generate/message-types`, re-asked
  whenever the target changes and resetting a selection the new target no longer admits; count, spacing,
  the shared `StandardPicker`, and a collapsed **Message content** section for the MSH/PID values that all carry
  working defaults) → `POST /api/generate`. Blank content fields are **omitted from the request** rather than
  sent empty: the defaults exist because MSH-3..6 are required under IHE, so overwriting them with empty strings
  would generate messages the tool's own validator rejects. The result renders through the shared
  `MessageSetResult`, so the verdict on what was just produced is on screen beside it.
- **The sidebar is a scrolling form above a pinned Generate.** Every value in the form has a working default, so
  Generate is what most visits come for, and at the end of the form it sat below whatever was expanded above it.
  The form is `text-sm`, as the Simulator's and Receiver's are, and "New message set" is a `CollapsiblePanel` like
  "New stream" and "New receiver" — open by default and never folded automatically, because those fold once a
  run is live and a generated set is not a run. **Each Message content subsection explains itself through
  `HelpHint`**, collapsed until asked: the five paragraphs are needed once, and shown together they filled the
  sidebar. The Target panel's one-paragraph hint stays visible, as the Validator's identical panel keeps it — the
  pair shares that panel's wording, and it is the one explanation of what a verdict is reached against.
- **Every rule about what reaches the request is in one pure module**, `generationSpec.ts`: which blanks are
  omitted, which rows are dropped, and how optional segments are filtered through the offer. Its tests,
  `generationSpec.test.ts`, pin each rule without the form. The served vocabulary is `useGenerationOffer`,
  because the type list, the chosen type, the offer and the ticks form one chain: each prunes the next, and
  splitting the chain would let a caller clear one link without the one after it. The form sections are
  presentational components under `generator/`, each controlled by the workspace's state.
- **The same section offers `OptionalSegments` as chips, from an offer it reads rather than mirrors.** Which
  standard optional segments a target publishes a position for without requiring one is
  `POST /api/generate/optional-segments`, re-asked whenever the target **or the message type** changes, because
  a profile publishes positions per structure and either alone would serve a stale list. The four conditions
  behind the answer live in `Hl7MessageGenerator.OptionalSegmentsFor`; a list written in the form would be free
  to disagree with the backend that then refuses what it offered, which is the same argument that made the
  message-type list served rather than hardcoded. **Chips rather than ordered rows, and no reordering
  affordance**: the published structure decides placement, so listing order carries no meaning here where for
  the local rows below it *is* the placement. A tick the new offer no longer admits is pruned, so a segment
  coming back on offer comes back unticked rather than silently re-arming a choice made for a different type;
  the request is filtered through the current offer as well, so an in-flight answer racing a click cannot name
  an id the offer lacks. **An offer that came back empty and one that never came back are separate states** with
  separate lines — the empty-collection trap — and the empty one is ordinary: `iti-common` publishes no optional
  position for `ADT^A01`, where DEC offers three for `ORU^R01`. The response's `targetWarnings` are dropped
  deliberately: they are the warnings the type list already renders for that target, and `TargetWarnings` has
  one render site so a screen cannot show two identical lists.
- **Instance counts sit under the chips, one box per repeatable segment the message carries** — a required one at
  once, an optional one only while ticked, since a count for an unticked segment has nothing to multiply. The
  bound is the box's `max`, and a count past it is still sent: the backend's refusal states the bound, and a form
  that clamped in silence would be a second copy of it. Counts are pruned against each new answer exactly as the
  ticks are, so a count typed for one type cannot re-arm itself on another. A local segment's count is a box on
  its row instead, because nothing bounds it and nothing serves it.
- **The Validator gains nothing from this, and that is the parity conclusion rather than an omission.**
  `OptionalSegments` is a property of a `GenerationSpec`; the Validator checks a set it did not author, and a
  generated optional segment sits where the structure places it and draws no finding — there is nothing to
  display or explain. Contrast `LocalSegments`, whose `Profile-LocalSegment` Warning the Validator already
  renders through the shared `ValidationPanel`. Neither shared component changes.
- **The same section adds `LocalSegments`, and judges none of them.** Rows of a Z id, sent in the order shown and
  sitting directly above the field rows because a local segment arrives bare and is valued through those — one
  mechanism for content, not two. A row with no id is dropped, which is the blank-path rule the field rows already
  apply rather than a claim about the id; anything typed travels trimmed and otherwise untouched, `zxt` included.
  **Whether an id is local is a property of the conformance target, not of the string** — PAM defines its own
  `ZBE` — so the rule stays in `RefuseUnusableLocalSegments`, whose 400 names the reason and reaches the error
  line through `toMessage`, which prefers the sentence a response carries — a string body, or a problem body's
  `detail` — over the generic fallback. A form that silently
  upper-cased for the user would be a second copy of that rule, free to disagree with it. The guard is
  `GeneratorWorkspace.test.tsx` asserting the backend's sentence renders *and* the generic one does not: without
  it, the no-mirroring rule is a comment, and nothing else in that workspace reaches the error line at all.

**Validator workspace** — `validator/`
- **`ValidatorWorkspace`**: the shared `SourceLibraryPanel` to pick a set, the shared `StandardPicker` to choose
  a target, and — on one click, against that one target — `POST /api/templates/{id}/validate` → the shared
  `MessageSetResult` plus `POST /api/analysis` → `ComplianceRollup` above it. The target is *seeded* from
  `hl7.standard` and overridden per run, because checking one set against a second target is the activity; the
  run persists nothing, so the library's stored error counts remain the ones from import. Picking another source
  clears the previous verdict **and the rollup** — either left on screen after the subject changed reads as the
  new one's and looks entirely plausible.
- **`ComplianceRollup`**: the set-level half of the verdict — conforming/non-conforming counts and a
  per-message-type breakdown. It reads a second endpoint rather than grouping what is already on screen because
  **a `ValidationResult` carries no message type and no sender**, so those breakdowns cannot be derived from the
  findings at all. Its wording avoids `0 errors` deliberately: the findings panel owns that phrase and the smoke
  pair matches it exactly (see the decision row in §4).
- **`DevicePanel`**: every device the analyser grouped (`MSH-3|MSH-4`, plus `PV1-3` when asked), with the ones in
  `NonCompliantDevices` marked, each row showing its message count, the types it sends and its time span. **The
  span is dated unless it lies within today** (`shared/formatInstant.ts`): a time with no date reads as today,
  and a replayed or imported set's MSH-7 can be years old — the NIST IPEC sample's is in 2012. The feeds'
  opt-in Message-time column reads MSH-7 through the same function, for the same reason.
  **Selecting a row is the point** — it carries `MessageIndices`, so the findings and the message strip below
  narrow to that device's traffic, and "which box is misbehaving, and what did it actually send" is two clicks.
  The rollup listed non-compliant devices until this existed; it does not now, because this list is strictly
  larger and selectable, and two lists of one fact drift. A row **marks** rather than counts: `DeviceTimeline`
  carries no compliance data, and a count would also risk the smoke oracle above.
- **`TimingPanel`**: the selected device's `GapReport` — min/median/p95/p99/max, mean ± standard deviation, the
  modal interval, the suspected-missing count, and the outlier gaps. Two decisions are load-bearing. **"No data"
  is read from `MessageCount`, never from the numbers**, because an all-zero report is what a device with one
  message gets *and* what a device whose messages share a timestamp legitimately measures — the sentinel
  collides with a real result (§4 decision row). **The suspected-missing count always names the interval it
  assumes**, since it divides gaps by the modal interval and means nothing for a device that is not periodic;
  the alternative was suppressing it behind an invented periodicity threshold, which would have been an
  unsourced magic number. Outliers link to the message the gap followed, resolved through
  `MessageIndices[AfterDevicePosition]` — the field is a position in *this device's* ordered messages, not the
  source, which is why it was renamed from `AfterIndex` when it acquired its first consumer.

**Settings** — `settings/`
- **`SettingsDialog`** (opened from the header gear) is a **node→tab** registry that mirrors the settings schema
  (left-rail nodes = top-level modules: General = `common`, HL7 = `hl7`; a node's tab strip auto-hides when it
  has one tab). A new protocol adds one node. HL7's per-domain **Simulator** and **Receiver** tabs are each the
  one-stop for that domain: connection defaults **and** feed presentation (the `FeedColumnsConfig` + buffer
  control) together, since the feed settings are HL7-specific and their data lives under
  `hl7.{simulator,receiver}` — no separate top-level node.
  **`SettingsProvider`** (context in `settingsContext.ts`) hydrates synchronously so there is no theme flash.
- **`FeedColumnsConfig`**: per-domain column chooser (checkbox visibility + ▲/▼ reorder, no drag-and-drop
  dependency), rendered on each HL7 per-domain tab. The last visible column can't be unchecked (a feed is never
  column-less). **Copy from the other domain** is an intersection — `copyColumnsAcross` keeps only the source's
  columns this domain's registry has — so it is a deliberate action, not a live mirror.
- **Feed buffer control** (`FeedBufferPanel` in `SettingsDialog`): bounds a feed's retention by **messages**,
  **time**, or **memory**, or leaves it **unlimited**. All three bound values persist so switching modes keeps
  each; the shared `trimFeedBucket` (`shared/feedBuffer.ts`) applies the policy, keeping the newest rows and
  returning the same array reference on a no-op so the memoized feed doesn't re-render. Default `messages: 1000`
  equals the render cap `FEED_CAP`, so the previously-unbounded buckets are now bounded with no visible change.
  **Every mode keeps at least the newest row**, a message bound below one included, and the trim is where that
  is held rather than the field: the field commits what is typed, `0` on its way to `0.5`, and a settings file
  can be edited by hand.
- Adding a settings key is purely additive to the settings blob (no version bump), since
  `deepMerge`/electron-store fill missing keys from defaults. The defaults exist twice — `DEFAULT_SETTINGS` in
  `settingsDefaults.ts`, and `SETTINGS_DEFAULTS` in the CommonJS `settingsStore.cjs`, which can't import renderer
  modules — and `settingsDefaultsParity.test.ts` holds the **whole** objects strictly equal. A guard per slice
  is the cheaper shape and is wrong: it covers only the keys someone listed, so a key added to, renamed in or
  left behind on one side alone passes. A key added to the defaults is covered by the store's schema the moment
  it exists, because the schema is derived from them (*Failure paths*, below).

**Shared building blocks** — `shared/` and `shared/ui/` (described once; consumed across workspaces — see §4a)
- **`StandardPicker`**: the conformance target — HL7 version, the IHE profiles applied over it, and the content
  modules enabled within those profiles (each offered only once a host profile is applied, since a module means
  nothing on its own). Controlled and storage-agnostic. It was the body of the HL7 settings tab until the
  Generator and Validator needed the same control as a *per-run* choice; extracting rather than rewriting it is
  the rule `CLAUDE.md` states for exactly this case, and gave it three consumers instead of two copies.
  **Its vocabulary is served, by `GET /api/hl7/profiles`, and that is what the control is built on.** The version
  is a `SegmentedControl` and each profile a chip labelled by acronym — ten prose labels in a 280px sidebar wrapped
  to three lines each — but the reason for the endpoint is not the layout. Three facts the renderer had no way to
  know each fixed a defect the old flat list could not have avoided:
  - `Requires` — a profile pulled in by an applied one renders as applied, and says which profile brought it.
    `WithRequired` has always expanded that closure server-side, so ticking DEC applied the PCD common layer while
    the panel showed that box clear: the control was reporting a weaker target than the one it sent.
  - `DefinedOverVersion` — a profile the selected version cannot host is refused, and choosing a version drops the
    profiles it cannot host, the same rule the Generator applies to a message type its new target no longer admits.
    All eight PCD profiles are v2.6, so under v2.5.1 the old control let every one of them be ticked and reported
    all eight afterwards as `ProfileNotDefinedOverVersion`.
  - `Transactions` — the IHE transaction numbers, which had been embedded in the translated label. They are
    canonical identifiers, so they belong on the same side of the i18n line as MSH-9.

  **The response carries no prose, deliberately** — no display name, no description. A profile is named from the
  renderer's own `validation` catalogue keyed by id, the same division `TargetWarning` makes in carrying a kind
  rather than a sentence, and for the same reason: English composed on the server can never be read in another
  language. `IheProfileInfo.DisplayName` stays a source-reading label and is not served.
  That split leaves one seam nothing else watches — a profile added to the catalogue with no catalogue entry in
  the renderer renders as the raw key, in every language, with every gate green. `i18n:check` holds the renderer's
  catalogue and its own source to each other in both directions, but neither side knows what the *backend*
  implements, so it cannot see a served id nobody named.
  `Architecture.Tests/ProfileCatalogueHasFrontendProseTests` asserts that direction and is what closes it.
- **`MessageSetResult`**: the checked-set panel both new tabs render — how many messages were checked, the
  `ValidationPanel` findings, an index strip, and `MessageViewer` for whichever message is open. A finding's
  message index is a button here (`ValidationPanel`'s optional `onSelectMessage`), so a finding leads to the
  message it is about; the live feeds leave that off because a feed row is already the better way in. Reset by
  `key={sourceId}` rather than an effect — remounting cannot leave one piece of state behind. The index strip is
  **capped at 100 buttons** and says so when it truncates: a generated set is however many messages the operator
  asked for, and one DOM node each is ruinous at that scale, while a silently short list would read as the whole
  set. Guarded either side of the boundary by `MessageSetResult.test.tsx` against an independent literal.
  **A message number on screen is one-based; everywhere else it is the zero-based position** — the endpoint, a
  finding's `messageIndex`, the chips' test ids, the open-message state. `shared/messageNumber.ts` is the one
  place the two meet, applied at render only: a displayed number held in state and handed back would open the
  message after the one clicked. The findings' index cell, the strip and `TimingPanel`'s outlier rows all read
  it, so a finding, a chip and an outlier naming one message say the same number.
- **`TransportConfigForm`**: protocol (TCP/UDP/HTTP), TCP role, host/port or URL/path, framing (MLLP/Raw),
  encryption + cert selection (`GET /api/certificates`), mTLS. Emits a `TransportOptions`; reused verbatim by both
  workspaces and by the HL7 settings tab, so transport config cannot drift.
- **`MessageFeed`**: auto-scrolling real-time table with a capped ring buffer (`FEED_CAP`, 1000 rows rendered);
  backs both stream views. Presentational — it takes `columns`, an optional `headerExtra` control slot (which is
  how each view contributes its aggregate toggle without `MessageFeed` knowing what aggregation is), and an
  optional `total` for when `rows` is a bounded slice of a larger buffer. Memoized, so callers must pass
  referentially stable `rows`/`columns`/handlers. An optional `filtered` flag switches the header count to
  matched-of-total and gives an empty feed a "nothing matched" line — a flag rather than something derived from
  `rows.length !== total`, because those already differ with no filter in play: the aggregate view renders a
  bounded slice of a larger buffer and deliberately reports the true total. Narrowing itself happens upstream
  (see `feedFilter`), so this is all the feed needs to know about it.
- **A feed column is defined by its text, and decoration is the exception.** `FeedColumnDef.value` is required
  and returns a `string`; `render` is optional and used only where a cell needs more than its words — the two
  acknowledgement columns, where the colour carries meaning. The registry is read by three things (the feed
  renders it, `FeedColumnsConfig` lists it, `feedFilter` searches it) and the third cannot read a `ReactNode`:
  `String(<span>AA</span>)` is `[object Object]`, on exactly the columns most worth searching. A column
  supplying both is promising the two agree, or a row disappears while still showing the text searched for.
  `feedColumns.test.ts` gates that every column in both registries has a `value` and that it returns a string,
  so a column added later cannot ship unsearchable. **`FeedDetailLayout`** pairs a feed with a detail pane in a
  resizable split (`react-resizable-panels`, default 60/40). Its `persist` prop (from `common.persistFeedSplit`,
  **off by default** to match peer tools) opts into remembering the dragged ratio across detail-opens and
  launches via the library's `useDefaultLayout`, gated by `shared/feedSplitStorage.ts` so *off* is exactly the
  pre-persistence behavior: the ratio's own `localStorage` key is neither read nor written, and the library's
  computed layout is withheld so the Panels keep their 60/40 default (the gate matters — `useDefaultLayout`
  offers an even split even with nothing saved, which would otherwise silently override the default). One shared
  ratio serves both feeds.
- **`useLiveFeed`**: the feed wiring both stream views run on — the per-source buckets a hub event fills, the
  retention policy read through a ref so the subscription stays keyed on the workspace alone, the open row, the
  resolved columns, the filter, the aggregate merge and the total. It hands back the props of `FeedPane` that are
  not direction-specific, ready to spread. **What stays in each view is what the parity rule calls
  direction-specific**: which event feeds it and how a batch becomes rows, where a message is read back from, what
  a source is called, and anything the detail pane says beyond the message (the Simulator's acknowledgement
  findings). So the views remain two components that can diverge, and the duplication gate watches them like any
  other pair — a fix that reaches one view's wiring reaches the other's because there is only one. Two choices in
  its parameters protect the memoization the bucketing exists for: the subscription goes through an effect event,
  so an inline `subscribe` cannot resubscribe on every render, and a row's source is named by a field key rather
  than a function, so it cannot be handed a new identity. `useLiveFeed.test.tsx` holds **every** prop it returns
  to its identity across a batch for an unrelated source, beside `StreamViews.test.tsx`'s render counter.
- **`mergeFeeds`** (`mergeFeedBuckets`): merges the per-source feed buckets into one chronological view for the
  aggregate mode. Bounded by design — each bucket is sliced to the cap *before* merging, so the work depends on
  the cap and the number of sources rather than on how long a stream has been looping. Rows sort on a
  pre-parsed instant, not their ISO string (`…:00.5Z` sorts before `…:00Z` lexicographically).
- **`feedFilter`** (`parseFilterTerms` / `matchesFeedFilter` / `useFeedFilter`): free-text narrowing of a live
  feed, shared because searching for a control id or a message type means the same thing whichever direction the
  message travelled. Terms are whitespace-split and **all must match (AND)**, each independently, so narrowing
  works by adding words; cells are joined with a newline, which no term can contain, so two adjacent cells cannot
  combine into a match present in neither. The search runs over the **visible** columns only — hiding a column
  takes its content out of the search, which keeps the box honest (every row it returns contains the query
  somewhere the reader can see) and gives the user a way to narrow the scope with a control they already have.
  State is in-memory and per-tab, like the aggregate toggle beside it: a view mode, not a persisted setting.
  **It is free text only, with no "problems only" toggle, because
  the two directions do not agree on what a problem row is.** A Simulator row carries the findings on the
  acknowledgement it read back (`ackFindings`) — a judgement of the peer's reply; a Receiver row carries the code
  it sent (`ack`) — its own verdict on the message. Both show a code, but a problem means a different thing on
  each side. A toggle in the shared hook would
  mean something different in each view, or adopt one side's definition — either way breaking the property
  that makes the filter shared. It belongs in `useFeedFilter` only once both feeds can answer one definition.

  Two things here are load-bearing rather than incidental.
  **`apply` returns the rows array by reference when no filter is active** — `MessageFeed` is memoized, and a
  filter that rebuilt the array on every ~100ms batch would defeat the memoization the per-source bucketing
  exists to preserve, for every user including the ones who never type in the box.
  **The filter runs per bucket, before `mergeFeedBuckets`.** Because the merge slices each bucket to `FEED_CAP`
  *before* sorting, an aggregate view can only ever render the newest 1000 rows across every source; filtering
  its output would therefore search that window alone and silently miss retained messages the buffer policy says
  are still held — three busy streams at the default retention put 2000 rows out of reach. The cost is work
  proportional to what is retained, paid only while a filter is active and bounded by the user's own retention
  setting. `StreamViews.test.tsx`'s "beyond the aggregate view's merge window" case pins the ordering: it plants
  a match behind a full cap of newer rows, asserts it is genuinely outside the window first, and is the only test
  that fails when the filter is moved after the merge (verified by making that change).
- **`MessageViewer`**: segment/field tree with HL7 field names; inline highlights on violating fields. It also
  **reveals the segment a finding names** — clicking a finding's field path opens the message, expands that
  segment, scrolls it to centre and moves keyboard focus to its disclosure button, since a segment opened twenty
  rows down where nobody is looking has not been revealed. `shared/useFocusOnMount.ts` cannot do this: it fires
  once on its own element's mount, while the target changes over the viewer's life.
  Two constraints shape how that state is held. Whether a segment is open belongs to the **viewer**, not to
  `SegmentNode` — a child holding its own `useState` cannot be opened by a parent, which is the whole obstacle.
  And `react-hooks/set-state-in-effect` forbids the obvious implementation, so what the operator has changed
  *since* the current target arrived is one record tagged with that target, and what is shown is **derived** —
  the same "render from a match" shape `MessageSetResult` uses for its fetched message. The tag is the target's
  **value, not the prop's identity**, or a caller passing an inline object literal looks changed on every render
  and the operator can never collapse the focused segment. A segment opened *for* the operator is transient and
  closes when focus moves on; one opened *by hand* persists.
  `segmentOccurrenceIndex` (in `shared/hl7FieldPath.ts`) resolves "the third OBX" **independently of the
  backend**, so its definition and `Hl7Validator.SegmentOccurrences` must stay one sentence — 1-based, per
  segment id, document order. Nothing mechanically couples them; each side has a test naming the other.
  **The viewer reads a message's delimiters rather than assuming them** (`shared/hl7Delimiters.ts`), which is
  the same independence in a second place: `detectDelimiters` mirrors `Hl7Parser.DetectEncoding` clause for
  clause and is coupled to it by a sentence and a test on each side. It matters because §2.2 of
  `spec-conformance.md` promises per-message detection, and the viewer was the one surface assuming `|^~\&` —
  so a message declaring its own delimiters parsed correctly in the backend and was displayed wrongly by the
  screen showing that parse. Both views take the derived set: the raw scanner highlights on it, and
  `splitSegmentFields` splits on it, so the two halves of one component cannot disagree about what `MSH-4` is.
  **The raw view has a palette of its own** — the `--syntax-*` tokens in `index.css`, five roles: segment id,
  field separator, component separator, escape sequence, encoding characters. It is separate from the status
  tokens rather than borrowing them because a field separator is not a warning and an escape sequence is not an
  error, and a borrowed role cannot be given a second meaning later. `themeContrast.test.ts` gates it — see
  **Theme colour contrast** below, which covers every text token and not only these five.
  **`MSH-2` is lifted out of the scan before it runs, and the order is load-bearing** — the encoding-characters
  field *is* the delimiter declaration, so its four characters are data, and it contains the escape character by
  definition. Scanning it tints a field's own value as punctuation and opens an escape run inside the header.
  **A coloured escape sequence is named in a legend below the message** (`shared/hl7EscapeNames.ts` — see the
  decision table above for the sourcing, the licence rule, and why the name is never a tooltip or inline): the
  colour says *this is structure*, the legend says *which kind*, and without the second `\.br\` is four visible
  characters a reader has to look up elsewhere. It names rather than **decodes** — both views promise the
  message verbatim, so nothing in the message text changes. A sequence the table does not recognise keeps its
  colour and is left out of the legend: it is structurally an escape either way, and a name would be invented.
  The legend lists the whole message, so it shows while every segment of the parsed tree is still collapsed.
  **Both views name escapes, from one scanner** (`shared/hl7EscapeRuns.ts`), and the single scanner is the
  point rather than a tidiness: where a sequence starts and stops is the question both of the traps above are
  answers to, so a second copy would have to earn the delimiter bound and the `MSH-2` exclusion again, and the
  two views would disagree the moment one of them was fixed alone. `splitEscapeRuns` returns alternating data
  and escape runs over the message's own delimiters; the raw view colours the delimiters *inside* each data run,
  and the parsed tree renders a field value as those runs directly. **The escape role is the only one of the five
  that crosses into the parsed tree**, because the other four are delimiters that view has already consumed by
  splitting on them — re-tinting them inside a value would re-assert structure the tree resolved — whereas an
  escape sequence is content *inside* a field and survives the split intact. The tree needs no `MSH-2` case of
  its own for the same structural reason the raw view needs one badly: the character after the escape character
  in `MSH-2` *is* the subcomponent delimiter, by construction, so the bound refuses the run without being asked.
- **`SourceLibraryPanel`**: the shared source list, headed "Sources" (imports + promoted captures + generated sets).
  Three ways in: **Open file…** (desktop only — the native Open dialog, then `POST /api/templates {filePath}`),
  **Library** (browse the message-library folder; Load, save, reveal/delete) and **Paste**. Every way in selects
  what it added; click a source to view its validation.
- **`ValidationPanel`**: `ValidationResult[]` table; filter by severity/rule; counts summary. Two cells are
  controls, at two grains: the message index opens the message, and the **field path** opens the message *and*
  reveals the segment the finding names. The path is a control only where the finding names an occurrence — one
  about a *missing* segment has nothing on screen to lead to. The path renders as HL7's own `OBX[3].3`, with the
  bracket **omitted at occurrence 1**, so an ordinary path is unchanged and a bare `OBX.3` still means the first.
  A count is coloured by its severity only when it is non-zero; zero is `text-muted`, because a clean result is
  the common case and "0 errors" in red reads as the opposite of what it says. Neutral rather than `text-ok`: a
  green "0 warnings" would be a verdict of its own.
- **`TargetWarnings`** (`shared/TargetWarnings.tsx`): renders what the backend could not honour about the
  selected target. It sits inside `MessageSetResult`, which is why the Validator and the Generator both get it
  from one insertion point. The sentence itself lives in `shared/targetWarningText.ts` because it renders two
  ways — as a list, and as a row marker's `sr-only` label — and composing it twice is what the duplication gate
  catches.
- **Substitution warnings are listed per message in the Simulator and grouped by path in the Generator**, and
  `groupWarningsByPath` is pointedly **not** shared between them. A synthesized set is uniform, so one grouped
  line describes every message; a file-sourced set differs message by message, where grouping would hide which
  message lost what.
- **`shared/ui/`** primitives — `Button`, `Input`/`Select`/`Textarea`, `NumberInput`, `Field`/`Checkbox`, `Panel`,
  `CollapsiblePanel`, `SegmentedControl` (`spaced` for settings forms, `joined` for inline toolbars) and
  `ListButton` (`chip` | `row`, with an optional `selected`) and `HelpHint` (a subsection heading with its
  explanation behind an ⓘ disclosure) — the small control vocabulary everything else is built from.
  `HelpHint` is a real button with `aria-expanded`, not a `title` tooltip, which a keyboard cannot reach and a
  screen reader does not announce; its paragraph is `hidden` rather than unmounted so `aria-controls` always
  names an element that exists. It carries explanation only — an error or an empty offer is state, and stays
  visible beside it.
  The last two were sized by a fan-out rather than designed up front. `grep "rounded border"` outside this folder
  found **four** hand-rolled controls; `ListButton` covers three of them (the index chip in `MessageSetResult`,
  the device row in `DevicePanel`, the outlier row in `TimingPanel`) and the fourth,
  `MessageViewer`'s parsed/raw toggle, was a `SegmentedControl` all along in a shape the primitive did not yet
  offer — hence the variant rather than a fifth component. Two details are load-bearing: `ListButton`'s
  `selected` is **optional and undefined-by-default**, because an action row is not an unselected selectable row
  and must carry no `aria-pressed` at all; and every variant is a whole-class-name lookup, never interpolated,
  since Tailwind's scanner reads source text.
  `NumberInput` exists because a controlled `type="number"` field cannot render its committed number directly:
  every prefix of what is being typed — the empty field, `0`, `0.` — has to survive its own change event, so it
  holds the text as typed and commits only what parses, restoring the committed value on blur. **Every numeric
  field in the renderer is one, and there is no second shape.** Holding a field as a string and parsing it on
  submit is the alternative still within reach: it does not have the rewrite trap, but it is a second way to
  write a number field, and every form using it parses for itself. A field whose empty box *means* something —
  no limit on a capture's rotation, the one instance a segment carries — is the `optional` variant, which commits
  an empty box as `null` and keeps it empty on blur instead of restoring the last number. The range stays the
  caller's, and a caller cannot hold it by clamping on commit, because a clamp rewrites the prefix just typed:
  an integer field truncates (which rewrites `2.5`, never a prefix of a whole number), and a bound no backend
  refuses is held where it is applied, as `trimFeedBucket` holds a feed's.

### Theme colour contrast (`app/src/__tests__/themeContrast.test.ts`)

Every text token is held to WCAG AA (4.5:1) against each background it can actually land on. Colour is the one
part of the theme nothing else can check: jsdom has no rendering, so a component test can assert which class an
element carries but never whether the result is legible, and the smoke suite produces a screenshot no assertion
reads. Arithmetic over the declarations is the honest check available below a human eye.

Four decisions in it are deliberate:

- **The foreground list is derived from the stylesheet**, not written down — a newly declared colour is gated the
  moment it exists rather than when someone remembers to add it. Backgrounds and `--border` are subtracted;
  borders answer to WCAG's 3:1 non-text rule, which is out of scope here.
- **Backgrounds are per token where they need to be.** `RENDERED_ON` narrows a foreground to the surfaces it can
  reach, each entry naming the component that establishes it — `accent-fg` sits on an accent-filled control, and
  the five syntax roles only ever render inside `MessageViewer`'s `bg-surface` panel. Checking everything against
  everything would force a colour change for a pairing that cannot occur: `--syntax-field` and `--syntax-component`
  sit at 4.21 and 4.05 against `surface-2`, a surface the raw view never appears on. A guard test refuses an entry
  naming a token no theme declares, so a rename cannot silently stop checking one.
- **Failures are reported together**, not one per build. A palette change moves several at once.
- **Every background a row can take is a token, including the selected one.** `--surface-selected` exists
  because an alpha blend is invisible here: the gate reads `--name: #hex` declarations, so `bg-accent/20` was
  never a value it could measure, and a background a token-based check cannot see is one nothing checks. So
  `no-restricted-syntax` refuses a `bg-` class with an opacity modifier across `app/src`, outside the palette rule's two exempt files — the workspace
  cards and the target-picker chip take `--surface-selected` too — and `bg-black/50`, the modal scrim, is the one
  exemption: the text over it sits on the dialog's own opaque surface.

**A selected row is told apart from a hovered one by hue and by a marker, never by contrast ratio, and that is
forced rather than chosen.** Holding all six foregrounds a feed row carries to 4.5:1 bounds how far *any* sRGB
colour can sit from `--bg` and `--surface-2` in luminance: **1.10:1 in light and 1.27:1 in dark** (measured
2026-09-05 over the full cube; the dark figure belongs to pure black). Below about 1.4:1 the two states stop
being tellable apart, so legibility and distinctness cannot both come from the background — every colour legible
enough to gate is too close to hover to read as a different state. `shared/MessageFeed.tsx` therefore pairs
`bg-surface-selected` with a 2px `border-accent` bar, which measures 8:1 against the surface behind it, survives
greyscale, and carries the distinction for a reader who cannot separate the two hues. Unselected rows reserve
the same border width so moving the selection does not shift the columns. The margin above AA is about 0.3,
bound by `--text-muted` in light and `--err` in dark; that is what the ceiling costs, and it is why the value is
gated rather than reviewed. The same pairing already appears in `ListButton`, `SourceLibraryPanel` and both
workspace lists, which is the app's selection idiom rather than a new one.

This began as a syntax-token check and was widened when three status colours turned out to be below AA in the
light theme on the raised surface a feed row takes **on hover** — `--ok`, `--warn` and `--err` at 4.20, 4.21 and
4.05, with `--err` also below AA on the plain page background at 4.39. The ACK column is the one place
`CLAUDE.md` says the colour *is* the point, and it renders inside exactly that row.

### Custom themes (`shared/themePalette.ts`, `shared/customThemes.ts`, `settings/ThemeSettings.tsx`, `electron/themeFiles.cjs`)

A user's palette is a **patch over a built-in**, not a palette of its own: each is
`{ base: 'light' | 'dark', overrides }`, and an absent token defers to the base rather than being a colour.
That shape is what lets someone change one colour without making eighteen decisions, what gives "reset" a
meaning distinct from "set it back to today's value" — a reset token follows a later change of base — and what
keeps the built-ins the only *complete* palettes, so the build-time gate over `index.css` still covers
everything nobody has deliberately overridden.

**Several palettes, one pointer.** `common.customThemes` is a list of named palettes and
`common.activeCustomThemeId` names one of them, and that one is both **the palette the editor shows and the
palette `Custom` paints**. Listing every palette in the General tab's picker is the obvious alternative and is
wrong here: it makes choosing what to wear and choosing what to edit two selections that can disagree, which
brings back editing blind, the state the Theme tab's "Not in use" section exists to name. So the picker stays
`Light / Dark / System / Custom` and the list lives beside the editor. The rules over the list are pure
functions in `shared/customThemes.ts`: the last palette cannot be deleted, deleting the active one selects a
neighbour, and `resolveActiveTheme` falls back to the first palette, then to the default, so a stale pointer
still paints something during hydration. **The list is an array, not a map keyed by id**, because the settings
provider's `deepMerge` replaces arrays whole and merges objects key by key: a map could never persist a
deletion, as the removed key would merge back in from the stored blob. A default palette is stored unnamed and
rendered as a translated "Untitled", since a default cannot be translated and the store's CommonJS copy of the
defaults cannot reach i18n.

**Applying it changes no CSS.** `@theme inline` maps every colour utility to `var(--token)`, so writing the
overrides as inline custom properties on `<html>` retints the whole app — `shared/ui`, the syntax palette, and
anything added later — while `data-theme` still selects the base's block for the rest. Clearing those
properties matters as much as setting them: they outlive a switch back to a built-in, which would otherwise
leave "Light" wearing half of somebody's custom theme.

**The paint happens during hydration, not in an effect.** `SettingsProvider` hydrates synchronously so there is
no theme flash; the built-ins never needed more, because their values are static CSS and setting an attribute
costs nothing visible. A custom palette is properties written by JavaScript, so applying it after the first
paint shows one frame of the *base* — the flash the synchronous hydration exists to prevent, reintroduced by
the feature rather than by the loader.

**Base values are read from the stylesheet, never duplicated.** `readBasePalette` mounts a hidden element
carrying `data-theme="light"` or `"dark"` and reads the resolved custom properties off it; the token blocks are
attribute selectors, so this yields either palette whatever the document is currently wearing. A TypeScript
copy of the two palettes would drift from the one the browser actually paints, and only the latter is gated.

**A failing palette is reported, never blocked.** The check is the same `shared/themeContrast.ts` the gate
uses — which is why that module exists rather than the rules living inside a test — and the panel names every
failing pairing by token, surface and ratio as the user types. Blocking was rejected: `RENDERED_ON` is
deliberately conservative and can name a pairing that does not occur in a themed layout, and a person building
their own palette may need something the defaults do not offer (a high-contrast set, a colour-vision
accommodation). Refusing to save their work would make the app the arbiter of their accessibility needs;
saying nothing would make it complicit. So it is specific instead.

**A theme file is untrusted input.** Export writes `{ synapticLensTheme, name, base, overrides }`; import
validates against `THEME_TOKENS`, a `#rrggbb` grammar and an 80-character name, and **returns what it rejected**
rather than dropping it, because a file that silently loses half its colours looks like a file that was written
badly. `name` is optional and left the format at version 1: a reader that does not know it still reads the
palette right, and the version exists for a change an older reader would misread. **An import adds a palette and
never overwrites one**, named from the file's `name`, else the file's own name. Replacing the palette on screen
is the surprising outcome, and the one that loses work.

**Inside Electron the file goes through the OS's own Save and Open dialogs, and the renderer never names a
path.** `saveThemeFile` sends the contents and a suggested name over IPC, and `electron/themeFiles.cjs` reduces
that name to a bare file name (no separators, no control characters, no Windows device name) before offering it
inside the Documents folder, so no value the renderer sends can steer where a file lands. Both directions are
capped at 64 KiB, where a real theme is under 2 KiB, and an oversized file is refused on its size before it is
read. **Parsing stays in the renderer**: the main process only bounds and moves bytes, so the untrusted-input
rules keep one home. A plain browser keeps the `Blob` download and file input, and both transports end in the
same import function, so they cannot disagree about what an import does. `themeFiles.cjs` takes `dialog` and
`fs` as arguments, so everything around the native dialog is tested in plain Node; the dialog itself is OS UI
that no test here drives.

### `api/signalr.ts`
- `@microsoft/signalr` HubConnectionBuilder; auto-reconnect policy.
- `on(event, workspaceId, handler)` filters a subscription by the tab's `workspaceId`, or not at all given `null`,
  which only the app-wide `SourcesChanged` uses. It consumes all seven events listed under **SignalR Hub Events**,
  through the typed helpers `onMessagesSent`, `onMessagesReceived`, `onStreamListening`, `onStreamComplete`,
  `onStreamError`, `onReceiverStatus` and `onSourcesChanged`, and every component subscribes through
  `trackSubscriptions`.
- **One connection, built once and started separately.** A subscription registers its handler on the built
  connection whatever state it is in, and handlers survive a restart — so a start that fails is the
  `disconnected` state, not a rejected promise every later subscription awaits. Cached, that promise would fail
  every subscription made after a failed first start, silently and for the app's lifetime. `reconnect()` restarts the
  same connection with every handler still on it.
- **Its state is published** (`idle | connecting | connected | reconnecting | disconnected`) for the status
  banner, and `onConnected` tells a view on **every** transition to connected, the first included: the hub does
  not replay what it pushed while the connection was not up, so `useLiveInstanceList` re-reads its list,
  `useLiveFeed` reads its feed back and `SourceLibraryPanel` re-reads the Sources list then. Every view that keeps
  state from hub events is on that list; a new one joins it.

### First run — what an empty screen says

A newcomer's Sources list is empty and every workspace starts with nothing in it, so an empty state says **what to
do first**, not only that there is nothing:

- **The Sources panel**, shared by the Simulator and the Validator, names the three ways in above it — Open file…,
  Library, Paste — and the fourth, a Generator, with a button that opens one. A list that could not be read still
  says that instead (*Failure paths*, below).
- **The Simulator's feed**, with no stream, says how to make one: pick a source, say where to send it, Create stream,
  then Start.
- **The Receiver's feed**, with no receiver, says where *Start receiver* will listen and that a Simulator tab can be
  pointed at it. The place is worded by `shared/listenDescription.ts` from the form as it stands — this machine only
  for no host or `localhost`, every network interface for `+` or `*`, otherwise the address — so it follows the
  form as it is filled in.

Each feed view takes that text as a `noneYet` prop rather than composing it, because what to do first is the
workspace's knowledge and not the feed's; once a stream or receiver exists the usual prompt to select one returns.

**The conformance target is named where it is checked without a picker.** Importing a source, a receiver validating
what arrives and a stream checking the acknowledgements it reads back all use the app-wide target from Settings,
and without a line saying so a newcomer whose generic set comes back with device-profile findings has nothing on
screen to say why. `shared/AppTargetNote.tsx` sits beside each of the three and names the target; its **Change**
opens Settings at HL7 › General. The Validator and the Generator carry a picker of their own and need no note.

**A panel reaches the shell through `workspace/shellActions.ts`**, a context `App` provides: open a workspace by
type, or open Settings at a node and tab. A context rather than props, because the panels that ask sit inside
shared components several levels below any workspace; protocol-blind, because it carries a type name and a
settings location and nothing about either. A consumer offers the action only when a provider exists, so a
component rendered on its own renders without it.

**What a Generator makes reaches the tab that sent the user there.** `SourcesChanged` (*SignalR Hub Events*)
re-reads every open Sources list, so the first-run path — no sources, open a Generator, generate, go back — does not
end at a list fetched once when its tab opened. `app/smoke/pairs/first-run.spec.ts` drives that path, the case of a
Validator opened before the set exists, and the Receiver's note opening Settings, in the packaged app.

### Failure paths — what the user is told when something underneath fails

**Every failure says what happened and what to do, in the place it happened — and a failure with no place of its
own gets one.** The request-level vocabulary above (`FailureKind`, `useFailureText`) cannot reach the layers above
and below a request. Four places hold the rest, one per layer:

| Layer | Where it is said | What it offers |
|---|---|---|
| The backend process failed to start, or exited | the **status banner** under the tab strip (`StatusBanner.tsx`), `role="alert"` | **Restart SynapticLens** |
| The live connection is retrying, or gave up | the same banner — `role="status"` while retrying, an alert once stopped | **Reconnect** |
| A shell action failed (open, rename, close a tab; open a recent item), or something of the user's was not kept (settings or tab session written to disk, read at launch, or restored, a theme file exported) | a dismissible **notice** under the banner (`Notices.tsx`, `shared/appNotices.ts`) | Dismiss |
| A workspace, or the shell, threw while rendering | an **error boundary** — one per tab in `WorkspaceHost`, one around everything in `main.tsx` | Reload workspace / Close tab; Restart SynapticLens |

- **The backend's lifecycle is one state, not a log line** (`electron/apiLifecycle.cjs`): `starting`, `running`,
  `failed` (no port in time, a spawn error, or an exit before the handshake) and `exited` (after it started,
  unasked). The window opens whether or not the API started, and an API that dies later takes every action and
  every live feed with it — logged, both look like a UI that stopped answering. The main process pushes each state
  over `api-state` and answers it on request, so a window that loads late still hears it. The token never rides in
  a state.
- **The API stops when its standard input ends, so a parent that dies by any road does not leave it running**
  (`ParentLifetime`). The spawn leaves the API's stdin a pipe the main process never writes to and never ends; the
  API reads it after the handshake until a read returns zero, then asks its host to stop. stdin is the channel
  because the operating system closes every handle a dead process held, its end of this pipe included — so a
  crash, Task Manager and `app.exit` all arrive as the same end of input, with nothing for the parent to send and
  no `before-quit` to depend on. Without it a dead parent leaves Kestrel holding its port and every Simulator
  stream sending, because a worker exits only on *its* stdin ending, which needs the API to die. It is the shape
  the worker already has toward the API. The host is disposed after shutdown, as `app.Run()` does, so streams
  stop, workers see their own stdin end and receivers close their listeners rather than all of it dying with the
  process; the dispose is an explicit call and not a scope on the declaration, because the build-time OpenAPI
  generator halts `Program.cs` by throwing after `Build()` and then reads the service provider.
  **The watch starts only when the app bound a real socket (`app.Urls`)**: the integration suites run
  `Program.cs` past `StartAsync` under `WebApplicationFactory`, where there is no parent and no socket, and an
  unconditional reader would take the test process's stdin — stopping every in-process app at once when that is
  closed, swallowing keystrokes when it is a console. **An input already at its end stops the API at once**, so a
  manual run from a non-interactive shell needs its stdin held open (the browser recipe in `commands.md`); a
  terminal's stdin never ends. A Job Object is the reachable alternative and the worse one: kill-on-close has to
  be held by the Electron main process, which has no Job Object API, so it would take a native module or a
  Windows-only handle duplicated into the parent, for a case the pipe already covers.
- **The recovery for a backend that is gone is a relaunch of the whole app** (`app:relaunch`: `app.relaunch()`
  then `quit`, so `before-quit` still stops the API).
  Respawning the API in place is the reachable alternative and the worse one: every open tab's workspace id dies
  with the old process, so each tab would have to be re-created or closed, and the renderer's cached client and hub
  connection reset — more moving parts for state that is lost either way, since streams, receivers and sources
  live only in memory.
- **In Electron, a missing port means no backend, not "use the default".** `resolveBaseUrl` keeps the
  `VITE_API_PORT`/5080 fallback for a plain browser only; with the bridge present and no port it refuses with
  `BackendUnavailableError`, because 5080 belongs to whatever else listens there. `useFailureText` gives that, and
  a request that got no response at all (axios `ERR_NETWORK`), one translated sentence — the panel's own line
  agreeing with the banner, rather than axios's English "Network Error". It lives in `api/unreachable.ts` rather
  than `http.ts` because suites mock `http.ts` wholesale.
- **Only the worst state shows.** A dead backend drops the live connection too, and a Reconnect against a process
  that is not there is a button that cannot work, so the backend outranks the connection.
- **A notice is for a failure that would otherwise cost the user something or leave them wondering why nothing
  happened** — and only those. Everything else with no home stays with `reportError`, on the console. A failure
  that already has a home is not a notice: reading a theme file that fails is said in the import's own rejected
  list. One notice per kind: raising a kind already shown replaces its reason, because a save retried on every
  change would otherwise stack a line per keystroke.
  Surfacing every `reportError` is the alternative and the wrong one, because
  most are diagnostics — a rollback that failed behind an error already shown, a subscription the connection
  state already covers — and a notice for each would bury the ones that matter.
- **The settings and the tab session are written from a timer in the main process** (`electron/debouncedSave.cjs`),
  after the renderer's save has resolved. A write that fails there is the one failure the renderer cannot see for
  itself, and an exception thrown from a main-process timer is caught by nothing, so the write reports it over
  `persist-failed` and the renderer raises the notice.
- **A pending write is flushed in `before-quit`.** The same timer is a window in which a quit loses the last
  change: the renderer was told it was saved, and the process exits before the write. `debounceSave` returns
  `{ schedule, flush }`, both over one write, and `before-quit` flushes the settings and the session ahead of
  stopping the API. A write-behind store with no flush on exit drops its final change without a single failure
  anywhere to report.
- **A file the stores cannot use is kept, never replaced** (`electron/settingsStore.cjs`). An unparsable
  `settings.json` or `session.json`, one that breaks the schema, and one stamped with another version are renamed
  to `<name>.json.corrupt-<timestamp>` and the store starts from defaults. **`clearInvalidConfig` is the cheaper
  shape and is wrong, because it deletes the only copy** of whatever the user had set, and the next write makes
  that permanent. Any other failure — a folder that cannot be reached, a rename that does not work — is rethrown to
  `startupFailure.cjs`, since overwriting a file that could not be moved is the same loss. The schema is derived
  from the defaults' shape (types only; no `required`, no `additionalProperties: false`, because electron-store
  merges its defaults shallowly and a partial file is legitimate), with `version` pinned to the stamp this build
  writes, so the stamp is checked on read. The same schema refuses a wrongly shaped write, which then arrives as
  `persist-failed`. `hydrate` in the renderer refuses a stamp that is not its own as well, which is the browser
  road's equivalent: there is no main process to keep a file aside, and the malformed text stays in `localStorage`
  until the user changes a setting.
- **What was set aside reaches the window by a pull, not a push** (`persist:read-failures`, read on mount by
  `Notices.tsx`). The stores open before any window exists, so a push has nobody to receive it; it is the
  read-on-mount shape `api-state` already has, and the notice names the kept file so there is a way back.
- **A setting is saved from an effect, never from inside its state updater.** An updater must be pure, and
  StrictMode runs one twice, so a save made there is made twice. The effect compares the settings against what was
  last saved or read, by identity; a flag that skips the first run is the cheaper shape and is wrong, because
  StrictMode reruns a mount effect with its refs kept and the second run would save the hydrated defaults over a
  file the user never replaced.
- **A tab restore is all or nothing, and the tab session is written only once the user changes the strip**
  (`workspace/useWorkspaces.ts`). The saved tabs are re-created together under `Promise.allSettled`; when any one
  fails, the ones that succeeded are closed and the strip opens empty with `sessionNotRestored`, because a backend
  workspace no tab lists is one nothing on screen can stop, and a strip missing some of its tabs is not the layout
  that was saved. The run of the save effect that hydration triggers writes nothing: it shows what storage already
  holds, or an empty strip because the session could not be read or re-created, and writing that would erase the
  layout the notice is about — so storage stays as it was, and the next launch can try again, until a tab is
  opened, closed, renamed or selected or the toggle moves. **Skipping that one run is safe here where it is not for
  the settings, because it is not the mount**: `hydrated` is false when the hook mounts, so StrictMode's replay
  never reaches it. The restore asks whether the hook is mounted *now*, not whether its own cleanup ever ran: the
  hydration guard stops StrictMode's replayed mount from restoring again, so the first mount's restore is the only
  one, and a `cancelled` flag its cleanup had set would discard every tab in development. A restore that finishes
  after a real unmount closes what it made. The per-type tab counts are hook state, raised to the saved ones on
  read, so numbering belongs to one strip and still carries on across launches.
- **A failure takes the place of what failed to appear.** A feed row that would not open — most often a message the
  capture already let go of (`MessageNoLongerHeld`) — shows why in the viewer's place (`useFeedMessage`, shared by
  both directions); a message-set message that would not load keeps its selection and says why; a list that could
  not be read says so instead of rendering empty (the empty-collection-as-failure-marker trap in
  `code-review.md`). **A library folder that does not exist is refused by name** (`LibraryDirNotFound`, with its
  path) rather than listed as empty, because "no files in this folder" is the one wording that sends the user
  looking for files instead of for the folder. A blank path still answers an empty list: it means none is
  configured. Open folder reads `shell.openPath`'s answer, which is an error message rather than a rejection.
- **What takes its place is named from the cause, never from a flag alone.** A load that fails keeps what it threw
  beside the flag and renders it through `useFailureText` — the Sources panel's lists, the landing sections, the
  Generator's message types and optional segments, the target picker's profile catalogue, the transport form's
  certificate store — because a backend that is not there and an endpoint that answered with its reason are fixed
  in different places, and a flag gives both one sentence. The cause is held raw rather than as a sentence, so the
  words follow the reader's language; the component's own sentence is the fallback for an answer that gave no
  reason. The catch also hands the whole error to `reportError`, because the sentence condenses it and the
  console is where the status and the stack survive.
- **An empty catch is gated** (`no-restricted-syntax` in `app/eslint.config.js`, `SILENT_CATCH`): `catch {}`,
  `catch { /* ignore */ }` and `.catch(() => {})` in the renderer and the Electron main process. ESLint's own
  `no-empty` counts a comment as content, so the commented form passes it. Any body
  passes — report it, fall back, return a default — because the point is that the catch says what it does.

The smoke flow `app/smoke/pairs/failure-paths.spec.ts` proves the two failures that need the real thing: a backend
killed mid-session (found as a *descendant* of the process Playwright launched — on Windows that pid is a launcher,
and the Electron main process that spawns the API is its child) and a library folder that is not on disk. Restart
itself is not pressed there: a relaunched app would escape the suite and outlive the test, so the IPC handler is
what the unit tests cover.

---

## Security model

**A single-user desktop tool on the user's own machine, working on the user's own files with the user's own
permissions.** What it defends is the line between that user and everything else that can reach the process: other
pages in a browser on the same machine, peers on the network, and anything a page could make the renderer do. What
it does not try to defend against is the user, or anything already running as them.

**One line it does hold against them: the packaged executable honours no switch in its environment that makes it
something other than the app.** Anything running as the user can already do what the user can, but it then has to
do it itself. A switch the binary honours lends it the app's own bridge, IPC handlers, API token and signed process
instead, and an environment variable outlives whoever set it — a user-level variable reaches every later launch,
and a developer's shell exporting one for a dev run reaches the packaged app as well. So the fuses refuse
`ELECTRON_RUN_AS_NODE` and `NODE_OPTIONS`, and `ELECTRON_RENDERER_URL`, which points a development run at the Vite
server, is read only while `app.isPackaged` is false (`electron/appUrl.cjs`). The line is whether the
shipped binary offers the switch, not who could set it: "it already runs as the user" would excuse the fuses too.

| | Trusted | Untrusted |
|---|---|---|
| **Who** | The user, and the files they point the app at | Network peers; other local processes and browser pages; any page that is not the app's own |
| **What** | The app's own built page; the main process; the API it spawned | The bytes a peer sends (displayed in the feeds); an imported theme file; anything a page asks the bridge for |

**The boundaries, from the outside in:**

- **The API answers only its own renderer.** A per-launch token, announced on the API's standard output where no web
  page can read it, is required on every request and on the hub. CORS and `AllowedHosts` sit behind it
  and are not the control.
- **The renderer is the token's only holder, and five things keep it that way** (`electron/windowSecurity.cjs`).
  The preload bridge is handed to whatever page the window shows, so the defence is keeping that page the
  app's:
  - **the packaged app's page is its own built `index.html`**, whatever the environment names
    (`electron/appUrl.cjs`) — the page everything below is measured against;
  - **navigation is locked** to the app's own page — no link, redirect or dropped file can send the window
    elsewhere — and no new window or webview opens;
  - **every IPC handler checks its sender** is the window's top frame on the app's page, through one wrapper
    (`guardIpc`), so a handler added later is checked before it is written — and lint refuses registering on
    `ipcMain` directly, so none can skip it;
  - **a Content-Security-Policy** in the built page runs only the bundle's own script and style
    (`scripts/lib/contentSecurityPolicy.mjs`), behind React escaping everything a peer's bytes become;
  - **Electron's fuses** stop the executable being used as a Node runtime or taking code from `NODE_OPTIONS`, and
    load the app only from its integrity-checked archive (`scripts/lib/fusePolicy.mjs`, read back from every build).

  `webPreferences` are written out rather than left to Electron's defaults, permissions are refused outright, and
  the bridge opens **folders only** — `shell.openPath` on a file runs it.
- **Listeners bind loopback unless told otherwise** (§5.5 of `spec-conformance.md`), so a receiver is not on the
  network until someone says so.
- **TLS can pin the peer at either end** (§5.6). A listener requiring a client certificate admits any certificate
  until a thumbprint is pinned.

**Accepted on purpose, and why:**

- **The API names any folder or file for its own renderer** — list, save and delete library files in any folder,
  import any file, write a capture anywhere. Narrowing it would protect the user's files from the user: the native
  dialogs already reach anywhere, and the token plus the renderer's defences are what keep anyone else from asking.
  Taking a whole *path* for a delete stays refused, because that one is reached by a request parameter and every
  `.hl7` file on the machine satisfies an extension check; a delete takes a folder and a name, as a save does.
- **Three fuses stay on.** `EnableNodeCliInspectArguments`, because the smoke suite drives the packaged app through
  the Node inspector, and turning it off would leave the artefact users run untested. `GrantFileProtocolExtraPrivileges`,
  because the built page loads module scripts over `file://`; a custom protocol is the way to turn it off, and is
  a change of its own because it changes how the page and its assets load, while the navigation lock already keeps
  any other `file://` page out of the window.
  `WasmTrapHandlers`, Electron's default: off, V8 bounds-checks every WebAssembly access explicitly, which is
  slower and guards nothing the trap does not.
- **The policy covers the built page only.** Vite's development server serves inline scripts of its own, so a
  policy there would need `'unsafe-inline'` — weakening exactly the claim the built page's policy makes.
- **"Require client cert" without a pin means presence, not identity**, and the form says so in its unpinned option.

**What would change any of it:** distributing the installer (the token then authenticates a
process, not a person); any outbound link or a second window (the navigation lock assumes the app has neither); and
a page that needs `'unsafe-inline'`, which would mean the CSP's claim had stopped holding. `security.spec.ts` proves
each defence in the packaged app, and planting each one's absence was how its test was shown to fail.

---

## C# Test Strategy (one project per library)

**Framework**: xUnit + built-in Assert + NSubstitute (for mocking)

### `SynapticLens.Core.Tests`
| Test class | What it covers |
|---|---|
| `TransportTests` | All three transports in one class. TCP: client connect + server accept on loopback, raw bytes both roles, `SslStream` when `Encrypted` (self-signed). **mTLS: a client presenting its cert round-trips, and one presenting none is refused** — the second is what proves `RequireClientCert` is honoured — **and with a client certificate pinned, on TCP and HTTP alike, a valid certificate of the wrong identity is refused too**. UDP: datagram send (Initiator) ↔ bind-receive (Listener), one datagram = one inbound chunk. HTTP: client POST ↔ server endpoint returns a response body |
| `ListeningPortTests` | `ListeningPort` resolves for an assigned (`Port = 0`) listener, across transports; and the **disposal contract** — a bound listener's sockets are gone from the OS listener table afterwards, and a `ListenAsync` racing a dispose refuses with `ObjectDisposedException` rather than stranding one. That second is the bind/dispose race with the timing removed: calling the two in order enters the same branch without depending on luck. UDP additionally has its own case for the half only it had — that disposal ends the listen with **nothing cancelled** — whose handler reads from the channel rather than waiting on the token, since a handler that only waits cannot notice a closed socket |
| `TransportFactoryTests` | Every `Protocol` maps to a transport — the guard that replaced switch-exhaustiveness analysis |
| `ScheduleExecutorTests` | Mock `IMessageChannel`; fire sequence matches schedule offsets; pause/resume no skipped slots; loop cycles increment. A pause or resume landing inside another — run from inside the clock read each makes, so the interleaving is fixed — never leaves the run held while it reads `Running`. Timing is asserted as a **lower** bound only (a slot never fires early) — never an upper one, which would measure the machine rather than the code |
| `StreamCoordinatorTests` | Two runners shared epoch; stop-all cancels both; low-freq in-process vs high-freq dispatched to WorkerHost |
| `WorkerHostTests` | Spawns subprocess; writes schedule to stdin; reads/relays stdout events (incl. `listening` → bound port); clean exit on stdin EOF is not a failure; an exit before `complete`, and an executable that cannot be started, raise `Errored` with no kind and the stderr text; a worker filling stderr still completes |

### `SynapticLens.Hl7.Core.Tests`
| Test class | What it covers |
|---|---|
| `Hl7ParserTests` | Single-message parse, multi-message split, `\r`/`\n`/`\r\n` variants, missing MSH, malformed encoding chars |
| `Hl7EncoderTests` | Round-trip parse → encode is byte-identical; respects delimiters from `MSH-1/MSH-2` |
| `Hl7PathTests` | Parse `PV1-3.1.2` addressing; resolve/set values; out-of-range indices |
| `Hl7ValidatorTests` | Each rule fires on a seeded bad message; clean message produces zero violations; severity levels correct |
| `ParserAdversarialInputTests`, `RoundTripPropertyTests`, `MllpFrameReaderPropertyTests`, `AckAdversarialInputTests`, `ValidatorAdversarialInputTests`, `Hl7PathAdversarialInputTests` | Properties over generated input (see *Property-based tests* below): the parser, `ParseTs`, the ACK reader and builder, the validator under every target the picker can build, and path parsing, reading and substitution never throw on damaged or structureless input; a well-formed message under any legal delimiter set round-trips byte for byte; MLLP frames among noise come out whole however the stream is cut, a frame cut short by a start block is dropped, and the size limit holds. Each counterexample a property found is kept beside it as a named case |
| `ProfileStructureResolutionTests` | A message the structure cannot place yields one Warning naming where resolution stopped; one it accepts yields none; and the name-keyed pass **still runs alongside** — the last because the plausible mistake is raising the warning and returning, which every other test here would survive while removing the only checking such a message gets; a **trailing** run of local segments leaves every other finding exactly as it was plus one `Profile-LocalSegment` (stated as an equivalence, guarded so the untailed message must carry a positional-only finding), while a local segment mid-message still stands the structure down and a Z id the profile places (`ZBE` under PAM) is judged where it sits |
| `HandMapCoversItsProfilesTests` | Where a type has both a structure entry and an imported profile, the entry requires **at least** what the profile does (MSH excluded, being implicit) — plus a companion asserting the comparison is not empty, since every clause in the guard skips rather than fails. Near-vacuous today by construction; it exists to catch a re-import or a narrowed entry |
| `MllpCodecTests` | Egress: verifies MLLP framing bytes (`0x0B`/`0x1C0x0D`); `RawCodec` plain bytes. Ingress: **reassembles a message split across multiple reads**; back-to-back messages in one buffer; ignores inter-message noise |
| `DatagramCodecTests` | One message per datagram egress/ingress; best-effort ACK (`NoAck` when peer silent) |
| `HttpCodecTests` | Egress POSTs body, reads ACK from response (status→ack-code mapping); ingress reads body, writes ACK response |
| `AckParserTests` | Parses `MSA-1` → `AA`/`AE`/`AR`; malformed ACK handled |
| `AckReviewTests` | A returned ACK is checked, structurally and against the sent `MSH-10`; silence is not a finding; per-stream off |
| `AckBuilderTests` | Builds ACK with swapped sender/receiver and echoed `MSH-10`; correct `MSA` ack code; parses back cleanly |
| `Hl7PrimitiveTypesTests` | The `NM`/`SI` grammars at their edges, and — as much to the point — that every type the allow-list does not name is left unjudged whatever it is handed. Leniency is deliberate: an Error on a conformant value is worse than no rule |
| `ProfileDatatypeDescentTests` | A value set bound two levels below a field is read from the subcomponent it names, **and** a conformant value there reports nothing. The second half is what distinguishes reading the right element from failing on the lump around it |
| `FindingSegmentOccurrenceTests` | Findings alike in rule, segment and field name **distinct** occurrences, and every finding about a segment the message carries names one that indexes it. The relational half is load-bearing: an existence-and-bounds check cannot see a site returning a constant |
| `PublishedRuleIdsTests` | Every rule id string, pinned against an independent literal. Ours rather than HL7's, which is why it is a unit test and not a conformance one |
| `ProfileMessageTypePinTests` | Every catalogued profile stating `MessageTypes` rejects a foreign message type, and every transaction only another profile defines. The pin is derived from the catalogue, so what this guards is the derivation — a filter dropping a profile, or a special case handing one another's values. Ranges over `IheProfileCatalogue.Known`, so a new profile is covered the moment it is catalogued |
| `ProfileAcknowledgementPinTests` | Which profiles pin MSH-15/16 by hand, recorded per profile as literals, **absences included**: IDCO's and PIV's are stated by their imported profiles, and a uniform `AL`/`NE` would reject PIV's own reference order. Probed with a foreign message type, the only case in which a hand pin speaks, and **from both sides**: the opposite of `AL`/`NE` finds which fields are pinned, and `AL`/`NE` itself finds what they are pinned to — a pin permitting the wrong value still rejects the first probe. A companion holds the recorded decisions and the catalogue to the same set of profiles. ACM's [PCD-04] exception is App B.1's and stays with the conformance suite |
| `EmbeddedProfilesAreCataloguedTests` | Every embedded profile resource answers to a catalogue id, so a resource cannot be shipped under an id nothing selects |
| `WaveformAttributeTermsTests` | Every waveform attribute the validator keys on is a Published nomenclature term. This rule's failure mode is silence — a mistyped reference id matches nothing with every gate green |

### `SynapticLens.Hl7.Simulator.Tests`
| Test class | What it covers |
|---|---|
| `FieldSubstitutorTests` | Single field (`PV1-3`); component-level (`PV1-3.1`); missing segment → `SubstitutionWarning`; re-encoded message parses back to expected value |
| `Hl7ScheduleBuilderTests` | Timestamp-delta offsets match `Δt`; fixed-rate uniform; gap cap clamps + warns; loop wrap gap from last-message Duration; speed multiplier scales offsets; payload bytes reflect substitutions; **single message + frequency** → repeats at `1000/Hz` interval; **single message + timestamp-delta** → rejected with `TimingWarning` |
| `StreamInstanceTests` | Wraps Core runner; descriptor reflects template + substitutions; status transitions |
| `ServerRoleStreamTests` | Start returns once bound (status `Listening`, port published) without a peer; connecting promotes it to `Running`; the schedule epoch is taken at connect, not at start; a stop before any peer arrives reports `Stopped` **and** disposes the endpoint it bound and clears its `BoundPort`, so restarting binds a second one — including a stop landing while the bind is still pending, which is what pins ownership starting when the socket does rather than when the bind returns. A bind that outlasts its timeout is an error rather than a silent stop, which the constructor's `bindTimeout` is what lets a test reach. That pending-bind window also carries what the stop *answers* with: the start returns, and returns without throwing, which one await pins because a start that never returns cannot be asked what it threw. On a first start it reports `Stopped` rather than the `Scheduled` that preceded it, while a stream never started keeps `Scheduled`, and a faulted bind is still raised and rethrown. The endpoint is a substitute whose `DisposeAsync` does nothing, which is what makes these tests of the token rather than of the transport — real sockets bind too fast to interrupt, and a real disposal would end the wait whatever the start passed in |
| `ClientRoleStreamTests` | The dial's half of the same lifecycle, and the wider window of the two: a stop landing during the dial ends the start **and** ends it quietly, reports `Stopped` rather than the `Scheduled` that preceded it, and releases the endpoint — whether the dial was still in flight or had already connected. A second start reaching the dial releases the first endpoint rather than orphaning it, and a refused connection is still raised and rethrown. The endpoint is a substitute whose `OpenAsync` ends only on the token it is handed, which is what makes these tests of the token rather than of the transport |
| `StreamManagerTests` | Create N instances from one template; per-instance substitutions isolated; **streams partitioned by `WorkspaceId`** (list/start-all/stop-all scoped to a workspace); delegates epoch-sync to coordinator |
| `StreamSourceChangeTests` | Repointing swaps the messages, re-applies the substitutions given, and rebuilds the schedule with the options the stream already had (keeping its loop count); an unscheduled stream stays unscheduled; **refused in all three live states** (Running/Paused/Listening) and at an unknown template, each leaving the stream on the source it had |
| `StreamTransitionTests` | The Simulator's §4a transition table, one `[Theory]` per action over all eight statuses — schedule, change source, change connection, pause, resume, start, stop — each refusal asserting its kind and the `status` that blocked it, and each refused action leaving the stream as it was. Start All refuses the whole request, naming the stream, before starting any, and carries on past a dial nobody answers before rethrowing it |
| `WorkerEngineTests` | Composes Core executor + Hl7 codec over transport; events to stdout in order; timing accuracy vs Stopwatch |

### `SynapticLens.Hl7.Receiver.Tests`
| Test class | What it covers |
|---|---|
| `ReceiverTests` | End-to-end loopback per protocol (TCP server+client roles, UDP, HTTP): a simulator-side codec sends N messages → endpoint parses, ACKs (sender sees `AA`), routes to sinks; partial-read reassembly (TCP); multiple receivers in parallel on distinct ports, each independent; `startAll`/`stopAll`; duplicate server port → `error`; reconfigure while stopped, and refused while listening |
| `ReceiverTransitionTests` | The Receiver's §4a transition table, one `[Theory]` per action over every status — change connection, start, stop — reached through substitute endpoints: a live receiver refuses a new connection with `ReceiverNotStopped` and its status, Error takes one; a start from Error lets the failed run's endpoint go and listens, and a start of a live receiver opens nothing. A Client-role receiver whose receive loop returns — its peer closed — settles to Error named `PeerClosed` and dials again on Start, while a loop ended by a stop settles to Stopped. Start All restarts Error and Stopped receivers and leaves a listening one bound once; start and reconfigure refuse an unknown id, stop and remove do not |
| `ReceiverStopDuringStartTests` | What a stop reports when it overlaps a start that has not finished binding — `Stopped` rather than `Error`, on a first start as well as a restart, and whether the bind is still pending or completes as the stop lands. A never-started receiver stays `Idle`, and a bind that faults is still an `Error`. A bind that outlasts its timeout is an `Error` too — the Simulator's side of that pair asserts the same thing, because the edit that would break it would look right on either. A second start does nothing, whether it lands inside the factory building the first's endpoint or, from `Error`, while the first awaits its bind; a factory that throws gives the claim back; and a start landing while a failed receiver is stopped keeps its run. Needs a bind it can hold open, so the endpoint is a substitute: real sockets bind too fast to interrupt, and `InMemoryTransport` publishes its port synchronously |
| `FileSinkTests` | Over `MockFileSystem`: `RawMllp` round-trips through the framer; newline-delimited capture contains every message; a capture that cannot be opened, or whose write fails, latches `Failed`, throws once, releases the file and opens nothing again. No test covers surviving a crash |
| `ReceiverCaptureTests` | The capture state through a running receiver: `Off` with no file, `Writing`, `Full` while reception goes on, and a capture into an unusable folder that raises exactly one `StatusChanged` over many messages, latches `Failed` with a reason, and acknowledges every message |
| `ReceiverAdversarialInputTests` | A receiver fed damaged messages, bytes that are not UTF-8 and noise — in memory, validating under the default target, capturing `RawMllp` — keeps listening, answers every message it acknowledges with an acknowledgement stating the code the feed shows, still answers a healthy message after them, and captures exactly the bytes that arrived |

### `SynapticLens.Hl7.Analyzer.Tests`
| Test class | What it covers |
|---|---|
| `DeviceTrackerTests` | Multi-device file split by `MSH-3/MSH-4`; per-device message counts and ordering correct |
| `GapAnalyzerTests` | Interval stats (mean/p95/p99); outlier gap flagged above threshold; single-message device handled |
| `ComplianceReporterTests` | Aggregates validator results into IHE compliance summary; per-message-type pass/fail counts |

### `SynapticLens.Hl7.Generator.Tests`
| Test class | What it covers |
|---|---|
| `Hl7MessageGeneratorTests` | **Headline: a generated message validates clean against the standard it was generated for** (theory over every type in `Hl7MessageStructures`) — non-tautological because the default v2.6+IHE raises MSH-3..6 to R+; every required segment present per type; unique MSH-10 + MSH-7 spaced by `IntervalMs`; spec values land in the right fields; unknown type, **and a type the target does not admit**, → `GenerationRefusedException` |
| `GeneratableTypesForTargetTests` | The **exhaustive** oracle: across every target the picker can express (both versions × every profile subset × WCM where valid), every *offered* type generates clean — and, on the axis the validator polices, every *excluded* one genuinely would not have. Both directions, because "everything offered is clean" passes for a filter that offers nothing and "something is excluded" passes for one that excludes at random. Enumerated from the catalogues, so a profile added there is covered the day it ships |
| `GenerationOptionalSegmentTests` | Every optional segment every profiled target offers validates with **no finding at all** — one at a time, and all of a target's at once, which is the case an ordering defect would show in; the offer itself is the theory's source, so a segment this build starts offering is covered the day it is offered and a segment it cannot honour turns it red. That is what found both conditions a derivation missed: PAM's `OBX` (template leaves OBX-11 empty, which PAM requires) and ACM's `PV1` (template values PV1-1, which ACM forbids). DEC's offer is pinned as `NK1`/`PV1`/`TQ1` with `UAC` shown present-but-declined; the listing order is asserted **not** to decide placement; the five refusals each name their reason |
| `GenerationInstanceTests` | Several instances of a segment in one message: three vital signs in one DEC report numbered 1–3 with distinct OBX-4, two next of kin under PAM and PIX, a link's second patient reached as `PID[2]`, and a base-standard lab panel — each validated. Every repeat every target offers generates twice over and costs the verdict nothing, the offer being the theory's source; the offer's literals (OBX unbounded, DEC's NK1 at three, nothing but OBX under the base standard) and the refusals that carry a bound or a hint are pinned; a count composes with a cycled field rather than replacing it; `BaseStructureRepeats` never admits more than a profile shaping the same type |
| `ProfileOptionalPlacementTests` | `OptionalPlacements` is every name the structure places once where it does not require it — DEC's five as literals, including `PV1`, which is `R` inside an optional group, and excluding `OBX`/`NTE`, placed several times. The reading is deliberately **faithful rather than useful**: PAM marks `MSH` required-but-may-be-empty, so it appears, and excluding what a message carries anyway is the caller's job. `TryOrderSegments` interleaves required and optional in structure order regardless of listing order, places a twice-named required segment twice (PAM's `ADT^A24`), and refuses all-or-nothing on either an unplaceable required segment or an unplaceable optional one; every message so ordered then places against `TryPlaceSegments` |
| `GenerationLocalSegmentTests` | `LocalSegments` follow the required segments in the order listed and are valued through `Fields`; over every type each profiled target offers, the only finding is a `Profile-LocalSegment` Warning — asserted non-empty, because the default target publishes no structure and a theory over it would pass on empty reports — and with no profile, nothing; **a blanked OBX-4 under DEC is still reported beside a local segment**, the one test that fails against a validator that stands the structure down for a trailing Z-segment; a malformed id, a duplicate, and PAM's own `ZBE` under PAM → `GenerationRefusedException` |

### `SynapticLens.Api.Tests`
| Test class | What it covers |
|---|---|
| `GenerateEndpointTests` | `POST /api/generate` over a `WebApplicationFactory` in-memory host: returns a clean source of the requested size; the generated set is registered and visible to the Simulator via `/api/templates`; unknown type → `400` (not a 500); blank name → type-based label; a local segment and its field reach the registered source, and an unusable local segment id → `400` |
| `GeneratableTypesEndpointTests` | `POST /api/generate/message-types` offers the synthesisable types and **not** `ACK`; DEC offers only `ORU^R01`, and ACM only `ORU^R40` of its two transactions — the case proving the narrowing is per type rather than per profile; a profile over a version it is not defined over offers **nothing and says why**, asserted as the pair so the empty list and the warning are shown to describe one target; `POST /api/generate` refuses a type the target does not admit with a **400**, so the guarantee does not rest on the UI having filtered |
| `OptionalSegmentsEndpointTests` | `POST /api/generate/optional-segments` offers DEC's three positions as literals and nothing at all for a target publishing no structure; what it offers is then fed straight to `POST /api/generate` and the set comes back with an **empty verdict**, which is the join the endpoint exists for asserted end to end rather than trusted because both sides call one method; a segment outside the offer is a **400 naming its reason**, so the guarantee does not rest on the UI having filtered |
| `ProfileCatalogueEndpointTests` | `GET /api/hl7/profiles` serves every implemented profile with the three facts no frontend can derive — the layer it requires, the version it is defined over, its transactions — plus each content module's host profiles. And it **carries no prose**: the served property set is pinned whole, read off the raw payload rather than a record that would silently ignore an added field, so putting a display name back on the wire has to be a decision rather than an oversight |
| `RevalidateEndpointTests` | `POST /api/templates/{id}/validate` **recomputes** rather than replaying import-time findings: one source imported under base v2.5 answers differently when asked about v2.5 + IHE (MSH-3..6 become required). Plus the source-message read the findings link to, and 404s for an unknown source or an out-of-range index |
| `ChangeStreamSourceEndpointTests` | `POST /api/streams/{id}/source` changes what a stream will send; an unscheduled stream gets no schedule back and a scheduled one gets a rebuilt schedule sized to the new source; an unknown template or stream → `404` problem, a live stream → `409` |
| `FailureResponseTests` | A Production-mode host (the environment the shipped app runs in): start before schedule → `409` with the literal sentence as `detail`, `kind` `ScheduleRequired` and the stream's `name`; pausing a stream with no run → `409` `StreamNotRunning` and reconfiguring a listening receiver → `409` `ReceiverNotStopped`, each naming the `status`; creating a stream or a receiver in a workspace that is not open → `404` `UnknownWorkspace`, with nothing created; unknown stream → `404` naming it, with the id in `params`; a generator refusal → `400` with its sentence and its kind; an unexpected fault → `500` with **no** `detail`, **no** `kind` and none of the exception's text; a body that does not bind → `400` problem with no `kind`; saving content under a whitespace-only file name → `400` `LibraryFileNameRequired` with its sentence, no `params` and no folder created; an index refusal carries `index` and `count` as decimal text; a failure keeps `Access-Control-Allow-Origin` |
| `RefusalDeclarationTests` | The document the running app generates — not the checked-in file — declares `RefusalProblem` as `application/problem+json` for 400, 404 and 409 on every operation but a GET, for 404 on every operation with a path parameter, and for 400 on every GET with a required query parameter; a handful of operations whose refusals other suites drive are pinned by method and path against literal statuses |
| `FailureKindVocabularyTests` | The five kind-constant classes (four domains' refusals and Core's `TransportFailureKinds`) and `FailureKind` name **exactly** the same set, both directions, against independent literals — the one link from a named failure to a translated sentence that no compiler holds. Also that no two classes reuse a kind, and that each constant's value is its own name |
| `FailureReasonOverTheWireTests` | A receiver on an unbindable host lists `failure.kind`, `failure.params` and `failure.detail` under exactly those names — the members the renderer's catalogue reads |
| `GenerationRefusalKindTests` / `StreamRefusalKindTests` | Each refusal path carries the kind that names it and the parameters a sentence needs — a constant copied to the wrong path reads correctly at the throw site and passes the vocabulary test |
| `ImportRegistryTests`, `MessageLibraryTests`, `WorkspaceManagerTests`, `EventRelayTests` | Service-level behavior of the Api's own state holders |

Shared `tests/TestData/*.hl7` fixtures cover happy-path, each violation category, and multi-device streams.

### Property-based tests — generated input, replayed identically in the gate

Everything that reads bytes someone else wrote — the parser, the MLLP reader, the acknowledgement reader and
builder, the validator, path parsing and the receiver around them — is also tested against generated input, with
**CsCheck** (Apache-2.0, no dependencies; FsCheck would bring FSharp.Core with it). `TestSupport/Hl7Gen` builds the
input: well-formed messages under any legal delimiter set, those messages damaged — deletions, framing and
delimiter bytes inserted, truncation, duplication, extreme values, swapped lines — structureless text, and bytes
that are not UTF-8. It references no `Hl7.Core` type, so a generator cannot share the parser's mistakes. Two kinds
of property run over it: **what must be preserved** (a round trip, a frame sequence) over well-formed input only,
and **what must survive** (no exception, a readable answer, the connection kept) over everything.

**The gate replays the same cases on every run.** `TestSupport/Fuzz` draws case `i` from stream `i` of one pinned
seed, so a property fails in the change that breaks it and never in an unrelated one that happened to draw an
unlucky input. A gate that drew fresh cases each run would find more over time, and would charge each finding to
whoever was pushing when it surfaced. CsCheck's own `Sample` does not give this — a seed passed to it fixes only
the first iteration — which is why the runner generates the cases itself. **Exploring is a separate, local act**
(`docs/reference/commands.md`): CsCheck's random search, a minute per property, shrinking what it finds. Every
counterexample it finds becomes a named test beside the property, so the gate keeps it permanently.

**A property is only as honest as the double under it.** The receiver's runs over `InMemoryTransport`, whose
`DuplexChannel` delivers a chunk larger than the reader's buffer across as many reads as it takes, as a stream
does. A double that truncated it instead would cut a large message's end block off, and the property would hang
on a frame that never closes while reporting nothing about the receiver (`code-review.md` has the trap).

### Mutation testing — three runs asking different questions

Stryker.NET mutates `Hl7.Core` only, against three test suites (its own, Conformance, and Generator — the third
because `GeneratableTypesFor` lives in Hl7.Core while its tests do not). Conformance is there because it pins the
sourced HL7 and IHE values, the category of mutant `Hl7.Core`'s own suite lets survive: measured 2026-08-21, one
suite scored **47.49%** against **74.15%** for both. There are three invocations and
conflating them silently changes what the number means — two ask about the code and one asks about the tool:

- **Per pull request, scoped to the diff** (`check.ps1 -Group mutation -Since <base>`). Asks whether a test
  would have caught you breaking what you just wrote, at the point it arrives. Its floor is overridden to 0 — a
  diff can hold five mutants, and five mutants scoring 60% is not a merge decision. **Because the subject is
  `Hl7.Core` alone, this job's cost is decided by whether the diff reaches that project at all**, and the two
  cases are nowhere near each other: a change to the validator is the long case, and a change touching only the
  Simulator and the Receiver has almost nothing to mutate. **Between them, the cost follows the size of the change
  rather than the project**, and a runner is slower than a workstation, by more where the covering tests are
  heavy per mutant — so price a runner run by the runner, never by a local one. Worth knowing before picking up
  backend work rather than after pushing it: a change reaching the validator is the long case, and that is normal
  for anything that size, not a symptom.
  **Mutants are selected by changed line, so the cost follows the lines changed rather than the files they sit
  in.** Selected per file, one pull request's few hundred lines across `Hl7Validator.cs` and four smaller files
  took **1,024** mutants and was cancelled on the runner at both 60 and 90 minutes, two attempts that verified
  nothing, where its changed lines select **165** (2026-09-15). The job asks whether a test would catch someone
  breaking what they just wrote, and a mutant on a line the change did not touch answers a different question.
  **The job's deadlock guard is sized from what the work scales with on a runner — mutants selected — never from
  a local run**: a change spanning `Hl7Validator.cs` and `Hl7Definitions.cs` created 690 mutants and overran
  guards of 20 and 40 minutes (2026-08-23), and a whole-codebase mean taken on developer machines reads several
  times too fast for a runner.
- **Monthly, whole codebase** (`mutation.yml`). Asks how well the library is tested, and enforces the floor of
  70. It catches accumulation the diff run let past: the survivors in `Hl7.Core` arrived one unexamined change
  at a time. **A score is not deterministic** — the mutant universe is identical run to run, but individual
  mutants flip between killed and survived — so the number sits under the *spread* of readings rather than under
  any one: five runs of an identical tree on 2026-08-21 scored 74.42 to 75.35, and 70 is 4.4 points under the
  lowest. A threshold at the mean fails a clean tree about half the time, which is how a gate gets tuned down
  instead of fixed. It is loose on purpose, a backstop rather than the detector, where a 4-point slide is a real
  regression by any reading; tighten it only on readings from a runner. It lives in `stryker-config.json` rather
  than on the command line because Stryker requires `break <= low`, and supplying one there means restating both.
- **Per pull request, when the toolchain changes** (`check.ps1 -Group mutation -ToolProbe`). Asks whether Stryker
  still works — a question neither of the others asks, and one nothing else would notice going wrong. The job is
  gated on the diff holding C#, so the three changes that alter *what this gate does* — Stryker's pinned version
  in `.config/dotnet-tools.json`, its `stryker-config.json`, and `check.ps1` itself — were the changes that
  skipped it: 4.16.0 went to 5.0.0 with the job never started, and the new major went unexercised until a feature
  branch met it. The probe mutates one designated file, `Hl7Encoder.cs`, which is enough to exercise restore,
  build, analysis, mutation, all three suites and the report parser. **Covered is the load-bearing property of
  that choice**, not small: an uncovered file would prove Stryker mutates without proving that anything runs,
  which is why `Assert-MutantsWereTested` demands a mutant that reached `Killed`, `Survived` or `Timeout` rather
  than merely one that was selected. It takes the same 0 override as the diff run, and reports no survivors —
  they belong to a file the pull request never touched, so the list is noise and the score it invites reading
  gates nothing. It tests 16 of the file's 34 mutants (2026-09-16), so its cost is Stryker's fixed
  build-and-analysis floor plus a little, and it does not grow with the change.
  **Naming the tools manifest as C#-adjacent instead is the obvious move and buys nothing**: the diff is empty by
  construction, so the full diff job would restore, build and analyse the project in order to test zero mutants —
  paying the slowest job in CI to report exactly the outcome `no_csharp` exists to suppress — and the guard that
  matters would stay untested, since `Assert-DiffMutantsWereSelected` reads a report about changed files and
  there are none. The probe is a different question, not a cheaper version of that run.

**The rule those three trigger paths follow is worth stating on its own**, because the next tool a gate shells
out to will pose it again: **the mutation gate runs when the diff could change what the gate *does*, not only
when it changes what the gate *looks at*.** `jb` and `reportgenerator` are pinned in the same manifest and need
nothing similar — `deadcode` and `backend` are gated on `docs_only`, which a tools bump does not satisfy, so
those jobs already run on one. `no_csharp` gates exactly one job, and that is the whole extent of the problem.
Workflow files are deliberately not a trigger path: a `pull_request` run executes the workflow from the pull
request's own head, so a change to one is already exercised by the run judging it.

**Both numbers are restated here rather than only named, and both are pinned for it.** The coverage thresholds
go the other way — stated only in the file each runner reads — because there the numbers are incidental to the
prose. Here they *are* the prose: this section exists to contrast the two runs, and a reader who cannot see 70
against 0 cannot follow the argument. So `app/scripts/check-mutation-floor.mjs`, inside `docs:check`, reads
`break` out of `stryker-config.json` and the `--break-at` argument out of `check.ps1` and fails when either copy
disagrees — **or when this section stops making the claim**, since a document that says nothing would otherwise
pass. It reads the *argument* `Invoke-Mutation` passes rather than the comments there discussing it — both are
prose and only one of them runs — and `docs/adr/` is
deliberately outside its scope: a decision record states a decision at a date, so it stays true if the floor
moves and a later record supersedes it.

**A mutant that will not compile costs its whole method, so the score is gated on how many do.** Stryker
cannot attribute a CS0165 to one mutant — the diagnostic lands at the *use* of a variable, not inside the
mutated node — so it rolls back every mutant in the enclosing method and carries on, green. **The count is
scope-dependent and the two are not comparable**: a mutant in a file the `--mutate` filter excludes is dropped
before compilation, so a scoped run reports fewer than the whole-codebase run the ceiling gates on — 226
against a scoped 189 on the same tree (2026-09-20). The restructure below is therefore quoted scoped-to-scoped
and the ceiling is the whole-codebase figure. Measured scoped, 2026-09-20: **337** uncompilable mutants across
`Hl7.Core`, of which `BaseStandardRules` held **119** and
`MdcCodingRules` **48** — and in the first, `ValidateParts` (47 of 47), `ValidateFieldRepetitions` (35 of 35)
and `ValidateElementDefinitions` (16 of 16) were graded by *nothing at all* while the run reported a score.
Restructuring those two files' guard clauses to the shapes `coding-guidelines.md` states took the total to
**189**, those two files to 15 and 4, and every one of the four dark methods back into the score —
`ValidateParts` grading 27 mutants where it graded none. What remains sits mostly in
`ProfileConformanceRules` (41), `IheMessageProfiles` (36), `Hl7Validator` (27), `Hl7Standard` (23) and
`Hl7Parser` (22). `Invoke-Mutation` fails the whole-codebase run above a ceiling of **263**, which is the
whole-codebase count on the tree the runner last measured (2026-12-23), and names the worst files. The diff run
reports the count as a finding instead, because a branch touching an awkward method is not a defect in that
branch.

**The ceiling is the last measured count, not the lowest one ever reached.** A rise that no finished run can
attribute to a change is pinned at the measured figure and put on record as work, rather than held at a figure
the tree no longer meets. By file it reads `IheMessageProfiles` 43, `ProfileConformanceRules` 41,
`Hl7Validator` 30, `BaseStandardRules` 23, `Hl7Standard` 23 and `Hl7Parser` 21 (2026-12-23), and two methods are
graded by nothing at all: `ProfileConformanceRules.ValidateByName` and `Hl7Standard.TargetWarnings`. Pinning the
ceiling at the measured count keeps it doing its one job, which is catching the *next* method to go dark. Holding
it at 226 would leave the monthly run red on a rise it can no longer attribute, and a gate that is always red
teaches everyone to read red as normal. **Lower it with the restructure that removes them**, and never raise it
again without the same written reason.

**A ceiling rather than zero** — the remainder are constructs no mutant of which can
type-check, such as a target-typed conditional or a method group inside a LINQ call, and contorting the source
to please the tool buys nothing.

**A mutation run leaves the working tree as it found it, and that is enforced rather than remembered.** The
tests that keep a generated file current rewrite it whenever their rendered output differs, which under a
mutant is exactly what it does — so a local run left a mutant's empty cells in
`docs/reference/supported-standards.md` with every step green, and the next commit would have shipped them as
documentation. `Invoke-Mutation` sets `SYNAPTICLENS_GENERATED_DOCS_READONLY` for the Stryker child process and
those tests report drift instead of rewriting it; it then compares tracked files before and after the run and
fails naming any that changed, which covers a future test of the same shape that has never heard of the
variable. It **reports rather than restores**: a whole-codebase run takes over an hour, and reverting an edit
made in that window would be a gate destroying work. CI is unaffected either way — its checkout is discarded,
which is why the local run was the only route to `main`.

**The diff run selects its files with the git CLI, not with Stryker's `--since`, and that is a correctness fix
rather than a preference.** Stryker embeds LibGit2Sharp; a worktree's `.git` is a file pointing at
`<common>/worktrees/<name>` rather than a directory. Measured 2026-08-23 against one commit and one base SHA:
the hub selected **690** mutants and a worktree of the same repository selected **0**, discarding all 1,839 as
"Removed by since filter", printing "Stryker was unable to calculate a mutation score", and **exiting 0**. Every
feature session runs in a worktree, so a required check reported green over zero verification on every branch,
and the gate was only ever real in CI. `--mutate` globs computed from `git diff --name-only` select the
identical 690. Upgrading was not an alternative — 4.16.0 is the latest published version.

**Those globs carry character spans, not line numbers.** `Get-ChangedLineRanges` reads each file's changed lines
from `git diff --unified=0` and `ConvertTo-StrykerSpans` turns them into `{from..to}` offsets, because Stryker's
spans count characters: measured 2026-09-15, a method's line numbers selected none of its mutants and the same
lines as offsets selected 14. The offsets are taken in the file Stryker reads, so a changed file with uncommitted
edits is refused rather than mutated at the wrong place. **A mutant is selected only when it lies wholly inside
a span**, so an expression spanning changed and unchanged lines is outside the diff by Stryker's rule — the cost
of line selection, and smaller than mutating every untouched line of the file around it.

**The general rule, which is what survives the specific bug: a tool carrying its own git implementation cannot
be assumed worktree-aware.** Everything first-party here shells out to the git CLI and is therefore safe —
`check.ps1` (`--git-common-dir`, `git diff`, `git ls-files`), `changed-scope.mjs`, `check-doc-refs.mjs`,
`fleet.mjs` — and an audit found no second instance. Prefer the CLI when adding tooling that reads git state.

**`Assert-DiffMutantsWereSelected` is the guard, and it is aimed at the symptom rather than the cause.** After a
diff run it reads `mutation-report.json`, because "the tool ran" and "the tool checked something" are different
facts and only the first is in the exit code. **Zero selected is a legitimate outcome under line selection** — a
change to comments or constants leaves nothing to mutate — so the guard reads the report's own line numbers,
independently of the spans that selected: it fails when a changed file is missing from the report, and when any
mutant lying wholly on changed lines was removed by the mutate filter, which is exactly what wrong spans produce.
Planted by passing line numbers as spans, it failed with 167 such mutants.

One consequence worth stating: a change touching **only test files** now mutates nothing, where `--since`
would have re-tested mutants covered by a changed test; the step **skips and says so** rather than reporting
zero, because a zero-mutant run is the exact shape of the failure above.

#### Concurrency is set, because the default leaves half the runner idle

Stryker defaults to `ProcessorCount / 2`, so out of the box it leaves half of any machine idle. `check.ps1`
uses `min(ProcessorCount, 12)` instead: all of them, which is the right call for a dedicated runner and for a
developer who asked for this run.

On a 24-core machine over one 690-mutant workload, each step up in concurrency shortens the run, with
diminishing returns past c=4. The cap of 12 is where the measurements stop, and where the one timeout among them
appeared. It is computed rather than fixed because no constant suits both machines: one sized for the runner
would halve a workstation, and one sized for the workstation would oversubscribe the runner.

**That curve does not predict the CI gain, and it would be easy to think it does.** The standard GitHub Linux
runner this public repository gets reports **4** processors — Stryker's log there says *"a concurrency of 4 which
is more than recommended 2"*, and recommended is `ProcessorCount / 2` — so the transition CI actually makes is
**2→4**, on a machine with no core to spare. A private repository's runner has 2, and makes **1→2**. Neither is
transferable from the curve: four test hosts on a 24-core machine get a core each, while on the runner they
contend with each other and with the OS, so the local ratio is an upper bound rather than an estimate. **More cores would come from a self-hosted runner, and the runners stay hosted**: the
saving is not worth owning a machine that gates every merge.

**On a 2-processor runner, using both buys roughly 18% per mutant over the old default** (2026-09-04) — not the
1.7x the local c=2→c=4 step might suggest, and worth knowing before anyone reaches for a bigger knob. Treat it as an estimate
rather than a controlled result: the two runs cover different mutant sets, and a diff's mutants need not cost
what the codebase's average one does.

**Raising it does distort the score slightly, and by how much is now bounded**: Stryker counts a timeout as a
kill, so contention inflates the number rather than merely slowing it. Locally, with cores to spare, timeouts
were 0 at c=2, 4 and 8 (1 at c=12). A saturated runner produced **10 of 1486** on 2 processors (2026-09-04) and
**12 of 1973** on 4 (2026-12-23) — real, so the effect exists, and small: at most 0.67 and 0.61 points if every
one of them would otherwise have survived. That does not account for CI
scoring 78.74 against a local band of 74.42-75.35; the mutant sets differ, and the gap is the larger part of
that difference rather than the timeouts.

The cap is 12 because that is where the measurements stop and where the single timeout appeared. Computed
rather than constant, because a value sized for the runner would halve this machine and a value sized for this
machine would oversubscribe the runner sixfold.

#### The monthly run's budget is sized from the runner, and a failed scheduled run reports itself

`mutation.yml`'s `timeout-minutes` is **120**. The guard is sized from a whole-codebase run measured on the
runner the job actually gets, and that measurement, with its date and the levers weighed against it, is in
[ADR 0001](../adr/0001-size-the-monthly-mutation-guard-from-the-public-runner.md). The reading it records:
**2026-12-23**, **87.33** over **1973 tested** mutants (2656 created, 683 skipped) on 4 processors, with 1739
killed, 222 survived and **12 timeouts**.

**What the run's length scales with is tested mutants divided by the runner's processors**, and the runner's
processors are set by the repository's visibility, not by this workflow. GitHub's standard Linux runner has 4
for a public repository and 2 for a private one. `check.ps1` sets Stryker's concurrency to all of them, so the
public runner roughly halves the time per mutant with no change here. That is the lever that makes the run fit:
the same mutant set on the 2-processor runner does not fit 120 with any useful slack. **A move back to private
hosting reopens the budget**, and the ADR says by how much.

**Sizing this guard from local runs is the mistake to avoid, and it fails in the direction that says nothing.**
A 24-core machine at concurrency 12 finishes the same work many times faster, so a budget taken there kills
the run on a runner mid-flight: no score, no report, no artifact, and a log whose last word is *the operation was
canceled*, which names neither the cause nor the fix. The floor then goes another month unenforced with nothing
red to show for it.

**The 120 is the measurement plus headroom, not a round number.** It is more than twice the measured job, which is
deliberate slack for a job that runs monthly. The cost of slack is runner minutes on a genuine hang twelve times a
year, and the cost of being tight is another month with the floor unenforced and a log that explains nothing.
**The headroom is spent by mutant growth, not by the calendar**, so a rising "will be tested" count in the run's
log is the signal to re-measure. Tighten the guard only against several readings, never against one.

Three other shapes for the same problem, none taken:

- **A larger runner** is a purchase, and the public runner already supplies the cores it would buy. It stays the
  next lever if mutant growth outruns the guard.
- **Fewer mutants** (a lower mutation level, the string mutator excluded, or fewer test projects) buys time by
  testing less. The first two are already measured and rejected, and the third drops the suites that kill the
  mutants `Hl7.Core`'s own suite lets survive.
- **Sharding the monthly run across a matrix is the rejected alternative**, and it is the one someone re-derives
  from "just parallelise it". A mutation score is computed per run, so *N* shards produce *N* scores over
  disjoint mutant sets and no whole-codebase number — which is the only thing the floor can gate on. It would
  buy wall time by removing the run's entire output.

**The signal when a scheduled run does not succeed is a `notify` job in each scheduled workflow**
(`mutation.yml`, `monitoring.yml`), which opens one tracking issue per workflow and comments on it rather than
duplicating it. GitHub's only default is an email to the workflow's last committer, which the repository never
shows: `monitoring.yml` was red for three days in August and the mutation run above sat unread for two.

**`always()`, not `failure()`, and that distinction is the whole reason the job works.** A job killed by
`timeout-minutes` concludes **`cancelled`**, not `failed` — the job record for the 2026-09-01 run says so — so
`if: failure()` would have missed the exact run this exists for, and `!cancelled()` evaluates false for it too.
The cost is that cancelling a `workflow_dispatch` run by hand also reports; both workflows are
schedule-plus-dispatch only, and an issue closed in one click is much the cheaper failure. The issue is **not**
auto-closed on a later green run: that would mean holding `issues: write` on every scheduled run, against the
same rule the review-comment job follows, and a person closing it is the acknowledgement the signal is for.

**The job's token is three scopes, and the third is the one an allow-list loses.** `contents: read` checks the
script out and `issues: write` files the report, which is what the job is *for*; `actions: read` is what lets it
name the jobs that did not succeed, and an explicit `permissions:` block sets every scope it omits to `none`, so
leaving it out makes that read a 403 rather than an error anything names. The general form is in
`code-review.md`: narrowing a token turns the block into an allow-list of every call the job makes, not of the
one it was written for.

**What this narrows rather than closes, stated rather than papered over: the reporter's own failure is as
invisible as what it reports.** A `notify` job that goes red on a scheduled run has exactly the problem it
exists to fix, and nothing short of an external service changes that. What it buys is a much smaller target —
two API reads and one write under a five-minute guard — and the read that only *decorates* the report is caught
rather than fatal, so losing the job names cannot take the report down with them. That read reports `null`, not
an empty list: `code-review.md`'s *never let `catch` substitute an empty collection* applies to a reporter as
much as to an analyser, and a body reading "could not be established" is the difference between a broken lookup
and a run with nothing to name.

**The two jobs are near-identical and are still two jobs.** A reusable `workflow_call` would remove the
duplication, and cannot be used here: `check-workflow-rules.mjs` requires every job to declare
`timeout-minutes`, which GitHub rejects on a job that calls a reusable workflow. Relaxing a gate that catches a
six-hour default to de-duplicate eight lines of YAML is the wrong trade.

#### Survivors are the output; the score is not

`--break-at 0` means the diff run's number gates nothing, and the HTML report it lands in gets opened by nobody
— so its actual finding, *"a test would not have caught this change"*, was invisible unless someone went
looking. `Show-SurvivingMutants` renders survivors grouped by file to the console and to
`GITHUB_STEP_SUMMARY`, following the findings block at the foot of the same script for the same stated reason.
Diff runs only: the monthly whole-codebase run has hundreds, and a list that long is the noise this removes.

Optionally they also post as **inline pull-request review comments**, which is the distinctive part of Google's
published practice — surface individual survivors where a reviewer is already looking, and judge the tool by
whether anyone acts on one. Two things shape that implementation:

- **GitHub rejects a review comment on a line outside the diff**, with a 422 for the whole review rather than
  that one comment. The diff run selects by changed line, so its survivors normally sit inside the diff, but a
  report can come from a wider selection and one stray survivor fails the review. The
  postable subset is filtered by parsing the pull request's patch hunks — context lines included, since a
  survivor is usually on a line the change surrounds. The rest stay in the summary. The selection and the hunk
  parsing are the parts that can be wrong, so they are a pure lib
  (`app/scripts/lib/mutation-survivors.mjs`) with a vitest suite, matching `dependabot-groups.mjs`.
- **The toggle is at job level, and that is about the token rather than convenience.** Permissions cannot be
  conditional, so a posting step inside `mutation-diff` would widen that job to `pull-requests: write` on every
  run including the ones that post nothing. A job-level `if:` on `vars.MUTATION_REVIEW_COMMENTS` is evaluated
  before a runner is allocated, so while it is off the job never starts and the wider scope never exists.

#### Two cheaper-looking options that were measured and rejected

Both would have cut the run roughly in half, and both buy it by discarding this codebase's best signal:

- **`excluded-mutations: ["string"]`.** Of 58 surviving string mutants, roughly half were sourced HL7/MDC
  values nothing pinned — the `MDC_ATTR_* → "NM"/"NR"/"NA"` waveform value-type map, and the set of names a
  profile uses to defer `OBX-5` to `OBX-2` — and half are finding-message prose. They share one mutator class,
  so the exclusion cannot separate them. **Those two are now pinned** (`ValidationWcmConformanceTests` covers
  all thirteen attributes, `ObservationValueTypeCensusTests` the deferral set), which is the case
  against the exclusion rather than the case for it: those survivors are what identified the gap, and an
  exclusion would have hidden them while removing the prose.
- **`--mutation-level Basic`.** 1.92x faster (342 mutants instead of 690) and the same mistake by
  another route: comparing survivor mixes shows it drops String mutations entirely, 58 → 0.

Google's arid-mutant suppression targets logging, and this codebase has none yet. If logging lands **in
`Hl7.Core` specifically** the question reopens — but the mechanism would be `ignore-methods`, which keys on the
call site, not the class-wide exclusion rejected above. **Its payoff would be signal rather than runtime**,
unlike the two above: logging adds mutants instead of making existing ones cheaper, so suppressing them keeps
the survivor list readable and does not make the job faster. Whether `ignore-methods` suppresses only mutations
*within* a call's arguments or also a statement-removal that deletes the logging line is worth settling
empirically at that point rather than assuming; the two differ, and there will be real calls to point it at.

## Frontend Test Strategy (Vitest + React Testing Library)

Tests live in `app/src/__tests__/` as `*.test.tsx`. The current set (names match the files):

- **Shell & workspaces:** `TabBar` (spawn mixed tabs, badges, rename, close-when-running, per-tab event
  isolation), `WorkspaceHost` (renders the active tab by type), `useWorkspaces` (tab state + opt-in
  persistence/hydration), `Landing` (empty-state grid), `SimulatorWorkspace`, `ReceiverWorkspace`.
- **Shared building blocks (parity guards):** `TransportConfigForm` (protocol switch reveals role/framing/URL;
  encrypted reveals cert/mTLS; emits one `TransportOptions` shape consumed by both sides), `MessageFeed`,
  `MessageViewer`, `FeedDetailLayout`, `SourceLibraryPanel`, `ValidationPanel`, `StartStopAllBar`, `StreamViews`,
  `CollapsiblePanel`.
- **Settings & i18n:** `SettingsDialog` (tabbed by module, theme control), `pseudoLocale` (the dev pseudo-locale
  post-processor).

---

## Functional smoke suite (`app/smoke/`, Playwright + packaged Electron)

Everything above tests *pieces*. `TestsDoNotOpenSocketsTests` deliberately keeps the C# suites off real sockets,
so by construction none of them answers **"does the built product still work"** — the question that the hung
Server-role start, the IPv6 connect stall and the dead certificate-thumbprint path all slipped past a fully green
gate set. This suite answers only that question, and is not a second conformance suite.

It drives the packaged app for the host — **`app/release/win-unpacked`**, `linux-unpacked`, or
`mac-arm64/SynapticLens.app` — including the `packaged` branch of `apiLauncher.cjs` that nothing else exercises. Run it with `pwsh -File scripts/check.ps1 -Group smoke`, which
packages first, and unconditionally: packaging is cheap next to the suite, and a staleness check that guessed
wrong would smoke-test a stale build, which is a correctness failure wearing a passing badge. Not in the default gating set.

### Partnered pairs — the structure, and how it extends

The modules come in pairs, so every flow is one shape: **producer → medium → consumer**, asserting that *what the
consumer observed matches what the producer was given*. Only the medium changes — a socket for
Simulator/Receiver, a message set for Generator/Validator. `pairs/pair.ts` holds that shape and names no
transport, port, page or workspace, so **a new pair is a new instance, not a new harness**; `drivers/` holds one
UI driver per component, and a pair composes two of them.

The oracle is **MSH-10 control ids**: generation assigns them, transmission preserves them, reception records
them, validation reports against them. "Identity survives the round trip" works for every pair, and equality
rather than containment is deliberate — an extra id means state leaked in, which is a finding.

### Isolation, and why it needed no product change

`electron/main.cjs` derives its config directory from `LOCALAPPDATA`, so each test launches the app with that
pointed at a fresh temp directory: pristine `settings.json`, `session.json` and message library.
`restoreTabsOnLaunch` defaults off, so the app always opens on the landing page. Two consequences worth knowing:

- **No native file dialog is ever automated.** The library folder defaults to `<configDir>/messages`, so the
  fixture is seeded there and simply appears in the library panel.
- **Flows are isolated by the product's own boundary** — one workspace per side, since streams and receivers are
  partitioned by `WorkspaceId`. What remains app-global is the source library, so flows assert on their own ids
  and never on library counts.

Selectors match accessible names read from the app's **own** English catalog (`fixtures/labels.ts`), so a renamed
key throws with the key in the message instead of silently matching nothing. Panel scoping is mandatory:
`WorkspaceHost` keeps inactive tabs mounted under `display: none`, so an unscoped `getByTestId` matches hidden
tabs too.

### Why the independent peer exists (demonstrated, not asserted)

Two flows ship: the Simulator↔Receiver loop, and the Simulator against a raw `node:net` MLLP peer that shares no
code with the app. The second is not redundant, and this was verified by planting a **symmetric** defect —
changing MLLP's start byte, which the app's encoder and decoder both read from one constant:

| plant | what it proves |
|---|---|
| stream pointed at a closed port | the flow depends on delivery at all |
| MLLP start byte `0x0B` → `0x0C` | the loop **passes** and the peer **fails** — a symmetric defect needs an independent oracle |
| UDP peer stops honouring the datagram boundary | reads `SMOKEA1B2` twice instead of two ids: the boundary *is* the framing |
| HTTP receiver answers 200 with an empty body | `http-peer-receiver` fails — the ACK is the body, not the status |

A loop-only suite would have shipped a broken wire format. Framing is hand-rolled in the peer because it *is*
three bytes; an HL7 *parser* would not be, so ids are extracted by substring instead.

Five flows ship. Beyond the two above: a **Server-role Simulator** (the app binds, the peer dials — the path
whose start once hung), the **peer as producer** into the Receiver, and the **stream lifecycle**
(pause/resume/stop, and that a stopped stream stays stopped).

**Three peers, one per transport**, because framing is exactly what differs and a shared implementation would
defeat the point. MLLP (`node:net`) is bidirectional — it listens, dials to consume and dials to produce,
sharing one deframer. UDP (`node:dgram`) has no framing at all: a datagram is a message, and the ACK goes back
to the sender's address because there is no connection to reply down. HTTP (`node:http`) carries the message
in a POST body and the ACK in the **response body**, never the status code. What they *do* share is the HL7 text
handling — `fixtures/hl7Text.ts` — which is not transport-specific and which the duplication gate would flag if
copied.

The producing direction matters because the Receiver was otherwise only ever fed by the app's own Simulator,
which shares its codec — the same blind spot, inbound.

**UDP and HTTP are covered against the independent peer only**, in both directions, with no app↔app loop. That
is deliberate: the peer is the stronger oracle, and the loop's unique contribution — the product's own two
halves interoperating — is established for TCP, where the shared-codec risk it guards against was actually
demonstrated. Adding a loop for either is one file.

**Both halves of the exchange are asserted.** Identity proves the messages arrived; every app-as-producer flow
additionally checks that the app *read the acknowledgement back*, via the sent feed's ACK column. That is read
from the UI rather than the API deliberately — `GET /api/streams/{id}/messages/{index}` carries no ack field,
and adding one would be an `openapi.json` contract change made for a test's benefit. It earns its place because
`SendResult.NoAck` is a *normal* outcome that nothing in the product complains about, so a transport which
stopped reading acknowledgements would look entirely healthy: an empty ACK body planted in `HttpCodec` left
every app→peer flow green until this was added.

**A peer that answers *badly* is its own flow.** Every other pair partners a producer with a consumer that
behaves; `simulator-bad-ack-peer` keeps the partnership and breaks only the response — the peer returns an MSH
that claims to be an ACK and carries no MSA. Nothing about the transport is wrong, which is the point: the frame
is well formed, the bytes arrive, the send completes, and until acknowledgement checking landed the product
called that healthy. It is the payoff from the peers’ ability to answer wrongly, which four earlier plants had
established but nothing had yet used as a subject.

**On Windows, TLS is the one flow that reaches outside the isolation, and there it has to.**
`WindowsCertificateStore` — the source chosen on Windows — reads the *OS* store (`CurrentUser\My`) by
thumbprint, so `LOCALAPPDATA` cannot contain it. **The Linux job has no equivalent problem**, and the prediction
this paragraph used to carry — that a file-based platform would not — is now the shipped shape: the certificate
is minted in process with `selfsigned`, written as a PEM into the per-test config directory, and deleted with
it, so the store, the lock and the reaper are all absent from that path. `SmokeCertificates` carries `install`
and `dispose` precisely so the asymmetry stays inside the fixture rather than in every caller, and **isolation
is per-platform for the same reason**: `LOCALAPPDATA` on Windows, `--user-data-dir` elsewhere, because that is
the knob `app.getPath('userData')` reads. Everything below describes the Windows path. Every unit test covering TLS substitutes the store away, which left
the path the UI actually uses unexercised anywhere; that path was wired to nothing once already. So the fixture
installs a short-lived certificate, and its lifecycle is built so that reaching outside the isolation does not
also mean owning the machine.

**The subject is unique per worker** (`SynapticLens-Smoke-Test-<pid>-<random>`), which buys two things that turn
out to be one thing. The driver selects the certificate from the dropdown *by subject*, so a shared subject is a
control with two identical options and no defined answer; and a shared subject is also what forces cleanup to be
destructive. With unique subjects, teardown removes **its own thumbprint** and startup reaps only family
certificates whose `NotAfter` has already passed. A Playwright timeout kills the process before any `finally`, so
the reap is still the real recovery guarantee and the removal is only tidiness — but the expiry filter is a fact
about the data rather than a guess about elapsed time, since every certificate is minted a day out and an expired
one can therefore belong to no live run. The cost is that a leaked certificate lingers until it expires instead
of vanishing on the next run; it is inert, and that is the price of two runs coexisting.

**A unique subject is not isolation — the store is shared no matter what is named in it.** It is the reading
worth guarding against, because it is the one the naming invites: a distinct subject prevents two runs
*selecting* or *sweeping* each other's certificate, and does nothing about two processes calling
`New-SelfSignedCertificate` against `Cert:\CurrentUser\My` at the same moment. That is a property of the store,
not of any name in it, so per-run subjects do not make the store's last piece of machine-global state go away.

The evidence arrived through the parallel suite. Two workers passed **eleven** local runs at 78% of serial and
failed on the very first `windows-latest` run with `New-SelfSignedCertificate: Access is denied. 0x80070005` —
fifteen tests green, the TLS flow among them, so one worker minted and the other was refused. The same hazard
was latent for two concurrent *runs* and simply rarer, because two workers start together while two developers
do not.

So every mutation of the store — mint, sweep, and teardown removal — goes through
**`app/smoke/fixtures/certificateLock.ts`**, a `proper-lockfile` mutex on a `tmpdir()` path. `tmpdir()` is
per-user on Windows exactly as `Cert:\CurrentUser\My` is, so the lock's scope is the resource's scope: every
worker of every run in every worktree. With that in place the suite runs `fullyParallel` with **two workers**.

**What parallelism actually bought, since the item that asked for it expected something else.** The backlog
entry valued it at "about a quarter of the most expensive job in the pipeline". It is not that. Measured back
to back on one machine, two workers save about a third of the suite — on the run a developer waits for. On
`windows-latest` the serial and parallel runs of the `check.ps1 -Group smoke` step overlapped, with runner
variance the larger term, so there is no CI saving to claim and no CI cost either. Packaging and the runner
absorb what the suite gains. The lock is worth having on correctness alone; the parallelism is worth having for the local loop.

**The Windows job stays on every pull request, and what that costs was measured before deciding.** Over the 14
pull-request runs of 2026-09-16 to 09-20, each job rounded up to the minute as GitHub bills it, it was **34.4%**
of all CI and Smoke spend and **77.9%** of the suite's own — well over twice the Linux job's wall-clock at twice
the rate. `smoke.yml` argues why it stays anyway. **This figure records why the
decision was taken, not a number to reason from**: re-take it before revisiting, by summing
`completed_at - started_at` over `gh api repos/{owner}/{repo}/actions/runs/{id}/jobs` (`/timing` returns zeros
here).

`scripts/check.ps1 -Group smoke` still takes no single-run lock (it runs no InspectCode, no jscpd, no gitleaks,
and its outputs are per-directory), which matters because it is the slowest thing here and the one the
hub-and-spoke model in `.claude/skills/orchestrate/SKILL.md` most wants off the critical path. The exemption
survives on a narrower argument than before: this mutex spans a few seconds of certificate work rather than a
seven-minute suite, so two runs still overlap almost entirely.

**The lock forced the critical section to become non-blocking, and that is the subtle half.** `proper-lockfile`
keeps a held lock alive by touching its mtime on a timer, so a competitor can tell a live holder from a dead
one. A `setTimeout` cannot fire while the event loop is blocked, and `certificates.ts` shelled out with
`execFileSync` — three blocking calls in a row. Left that way, a slow mint would have aged its own lock past
`stale` while still holding it and admitted a second worker: the library would have been present, correctly
configured, and useless. The calls are `execFile` now, and anything added to that section has to stay
asynchronous for the same reason. `proper-lockfile` was chosen over an OS-released primitive (a pipe or socket
handle, which needs no heartbeat at all) for its portability and for not being bespoke; this is the cost that
choice carries, and it is a gate-invisible one, so it is also in `docs/guidelines/code-review.md`.

The peer **pins** that certificate as its `ca` rather than accepting anything, which is what makes it a test of
the *store* instead of merely of encryption — an app that ignored the operator's selection would otherwise pass.
The peer's own client certificate for mTLS is generated in-process (`selfsigned`) and never enters the store,
because the server only checks that a client certificate was *presented*, not that it chains anywhere. The mTLS
pair is deliberately two flows: an uncertified peer being refused is what proves the demand is real, and without
it an app ignoring `RequireClientCert` would look identical.

The **Generator/Validator** pair is the second instance of the harness and the one `pair.ts` was written
anticipating — *"a Simulator is given a source and reports its control ids, whereas a Generator invents them"*.
Its medium is the app-global source library rather than a socket: the Generator's output registers on the same
path an import takes, so the Validator finds it from another workspace with nothing carrying it across. Both
sides read their control ids from the shared `MessageSetResult` panel through one driver, because it is one
component. It also earned its keep on the first run — `WorkspaceType` had no `Generator` member, so the tab
silently never opened, which no renderer test could see because those mock the API.

**Known gaps** (follow-on increments, tracked in the backlog): the Analyzer, which has no UI to drive.

---

### Accessibility and keyboard flows

**Accessibility is checked at three layers, each catching what the one before cannot see.** `jsx-a11y` reads
source, so it knows a `role="tab"` needs a key handler but not what name a component ends up with.
`themeContrast.test.ts` holds every colour *token* to AA against each background it can land on, but not a colour
written outside the palette, nor what the browser actually paints. And jsdom computes no styles, so the renderer
suite can drive a key press but cannot say where focus lands or whether it shows. The third layer is this suite,
which renders the packaged app in a real engine:

- **`accessibility.spec.ts`** runs axe (`@axe-core/playwright`) against WCAG 2.1 A and AA, in **both built-in
  themes**, over every screen **empty and populated**: the landing page, every settings node and tab, each
  workspace type, a running feed with a message open, a generated set, a checked set, and an open help disclosure.
  It also scans the success and danger buttons under the pointer, because their colours are the sanctioned
  exception to the token palette. It fails on **every** violation, with no per-screen exclusions;
  `drivers/accessibility.ts` is the one place an exception could go, and it holds none. The driver waits for
  animations to settle first, because axe measuring contrast mid-transition reports the old theme's text on the
  new theme's background.
- **`keyboard.spec.ts`** runs the main flows with no clicks:
  - opening every workspace type, from a landing card and from the ＋ menu, then leaving that menu with Escape;
  - moving, renaming (F2) and closing (Delete) in the tab strip;
  - the settings dialog holding focus in both directions and returning it to the gear;
  - opening a sent message from the feed.

  Every Tab stop on the way to each target is checked for **visible focus** by computed style. The app sets no
  focus style of its own and removes none, so what this guards is a future `outline-none` added for looks.

**The patterns those findings settled on, so the next control follows them rather than rediscovering them:**

- **A workspace tab holds no other control.** A `role="tab"` is one control to assistive technology, so its rename
  box and × sit beside it in a shell that carries the tab's look and no role. The × is a mouse affordance:
  out of the tab order and `aria-hidden`, with Delete and F2 announced on the tab through `aria-keyshortcuts`.
- **The live feed is a single-select `grid`**, named by direction. It has one Tab stop on the rows, the arrows,
  Home and End to move, and Enter or Space to open. Moving never opens, because opening fetches the message. The
  Tab stop follows the row last moved to, then the open row, then the newest, by key, so a live feed adding rows
  does not carry it to another message. A plain table whose rows open on click left the feed unreachable without a
  mouse, and once it grew long enough to scroll, unscrollable too.
- **A modal holds and returns focus** (`shared/useDialogFocus.ts`). `aria-modal` tells a screen reader the page
  behind is inert and does nothing to the keyboard; the hook is what keeps Tab inside and puts focus back on the
  opener. It is a hook rather than `focus-trap-react` because the settings dialog is the app's only modal, so the
  library would bring configuration for cases the app does not have. A second modal is the point to revisit that.
- **A disclosure says it is open** (`aria-expanded`), and Escape closes it back onto its button.

## Soak harness (`tools/SynapticLens.Soak`)

**What sustained load does to the Api is measured, not assumed, and the instrument is kept in the tree.** The
harness launches an Api, generates a DEC source, starts receivers on loopback MLLP and fixed-rate streams into
them, and subscribes to the hub as the renderer does — plus, with `--slow-client`, a second subscriber that stalls
a second per batch. Every five seconds it samples the Api's and the workers' private bytes from outside (nothing
in the Api exists for it), and from the fast subscriber's `MessagesSent` items it computes send jitter: each
gap's distance from the period, which is how §6.3 states the promise, and drift as a rate between the median
lateness of the first and last tenth of the sends, which a late first send cannot move. How to run it is
`commands.md`.

**A tool, not a test.** What it measures belongs to the machine as much as to the code, so it may not be asserted
(the wall-clock rule in `coding-guidelines.md`); it reports and never fails. It is in the solution so every gate
builds it — a harness nobody compiled is one that no longer runs the day it is wanted — and its arithmetic has
tests of its own. It talks to the Api as raw JSON rather than through the Api's types, because it measures what a
client sees.

**The harness holds the Api's standard input, as the Electron shell does** (`ApiProcess`). The Api stops when its
stdin ends (`ParentLifetime`, *Failure paths*), so an inherited stdin would stop it straight after the handshake
whenever the soak ran from a non-interactive shell, whose stdin has already ended — a script, a scheduled task, an
agent's shell — while from a terminal, whose stdin never ends, nothing would look wrong. So the stdin is a pipe
the harness never writes to and closes only on disposal, which also gives the soak's Api the packaged app's
parent-death behaviour: a harness that crashes takes its Api with it. Its tests start the real apphost with the
test process's own stdin swapped for an ended pipe, because a test host's stdin is a console at a desk and an
ended pipe on a CI runner, and a test that left it alone would pass or fail by where it ran.

**Measured 2026-10-01** on the packaged layout (Api and workers published self-contained into one folder), 24
logical CPUs, Windows 11, validation on, two receivers, 20-minute runs:

| Run | Api private bytes | Send jitter, after 10 s |
|---|---|---|
| 4 streams × 50 Hz, before this change | 970 MB at 20 min and rising 42 MB/min — the capture holding every message | p50 2.6 ms, p99 7.2 ms, max 120 ms |
| 4 streams × 50 Hz, capture bounded, timer raised | 507–648 MB once the captures filled (~8 min), a GC sawtooth with no trend | p50 0.05 ms, p99 1.1 ms, max 81 ms |
| 8 streams × 500 Hz (4,000 msg/s) plus a stalled subscriber, after | 0.7 MB/min over 20 min and 4.8 M messages | p50 0.06 ms, p99 1.5 ms, max 22 ms |

Before the capture was bounded, the 4,000 msg/s run took the Api past 4.7 GB in five minutes. Every send in every
run was acknowledged `AA`, and drift was under 0.01 ms a minute throughout.

**A stalled hub subscriber costs the Api nothing that grows.** It handled 96,525 of the 4.87 M items in the run
above and stayed connected, while the Api's memory stayed flat — so the relay keeps no per-subscriber backlog to
bound, and bounding one was not built. What a subscriber has not handled is on its side of the socket; for the
renderer, whose WebSocket hands every frame to the event loop without backpressure, that is a renderer question,
and the backlog has it.

## Build, scaffold & verification

The original bootstrap recipe (`dotnet new sln`, project-by-project scaffolding) and the hand-run verification
checklist that guided the first build have been **removed** rather than kept stale. They were a plan, not a
description: the recipe is fully recoverable from the `.slnx` and `.csproj` files (which are the authoritative
answer and cannot drift), and the manual checklist had rotted against the shipped UI. What replaces them:

- **How the code is actually built and verified** is the gate set in [`CONTRIBUTING.md`](../../CONTRIBUTING.md)
  §6 — the backend build (0/0), `dotnet test`, and the frontend `typecheck`/`lint`/`i18n:check`/`test`/`build`
  chain, all run in CI.
- **What each behavior guarantees** is pinned by the test suites, and for HL7 conformance specifically by
  [`spec-conformance.md`](spec-conformance.md) and the generated
  [`conformance-traceability.md`](conformance-traceability.md).
- **What the build supports** — the HL7 editions, IHE profiles and content modules, and which of them it can
  generate for — is the generated [`supported-standards.md`](supported-standards.md), rebuilt from the
  catalogues by `SupportedStandardsDocTests` and drift-gated the same way, because a hand-kept list would be a
  second copy of `IheProfileCatalogue` that drifts the first time a profile lands.
