# src — the backend libraries

_**Loads on top of the repository root `CLAUDE.md`, which stays authoritative for anything spanning more than this
tree** — the dependency graph and the layering rule it states, both parity pairs, the conventions, and the
Electron/API wiring. Present tense, same three rules: history is `git log`, a dated decision is `docs/adr/`,
rationale for a design is `docs/reference/design.md`._

The architecture *map* stays at the root because it is about how these projects depend on each other.
What is here is interior to them: how the three seams below actually work, and how to get them wrong.

## Transport abstraction (the central design)

- `ITransportEndpoint` establishes channels in one of two **roles** — `OpenAsync` (Client/initiator) or `ListenAsync` (Server/listener). `ITransportChannel` is a duplex byte pipe. Implementations: `TcpTransport`, `UdpTransport`, `HttpTransport` (all in `Core/Net`).
- **Role is decoupled from data direction.** A Simulator (sender) may run as Server and a Receiver may run as Client. Code that opens a channel must handle both roles — see `StreamManager.AcquireChannelAsync` / `ReceiverEndpoint`.
- HL7 framing lives in `Hl7.Core/Codecs` as `IHl7Codec` (both directions): `MllpCodec` (TCP), `RawCodec`, `DatagramCodec` (UDP), `HttpCodec`. Pick one with `Hl7Codecs.For(transportOptions)`. Egress is adapted to Core's `IMessageChannel` via `CodecMessageChannel`; ingress is `codec.ReceiveLoopAsync(channel, onMessage)` where the handler returns ACK bytes the codec sends back.
- HTTP keeps `ITransportChannel` byte-only: the ACK is the HTTP response *body* (an HL7 ACK), not the status code. Binding `+`/all-interfaces over HTTP needs a Windows URL-ACL.
- **`Host` is read in both roles, and one place decides what it means for a listener** — `Net/ServerBinding.cs`, consumed by all three transports. Empty or `localhost` → loopback (the default, so a receiver is not on the network until someone says so); `+`/`*` → every interface; an IP → that address; **anything else throws**, because a listener that quietly binds loopback instead of the address it was given looks healthy and is unreachable. **A loopback listener binds `127.0.0.1` *and* `::1`** — a client dialling `localhost` tries `::1` first on Windows and pays **2044 ms per connection** waiting for it to fail otherwise (measured; 0.2 ms by address). TCP takes a second socket to get this and HTTP gets it from `ListenLocalhost`; the exceptions are HTTP on `Port = 0` and UDP, both noted in `spec-conformance.md` §5.5.

## Timing (`Core/Timing`)

- A `SendSchedule` is fully pre-computed before replay: `SendSlot[]` carries `OffsetMs` + ready-to-send `Payload` bytes. **Speed multiplier and gap-capping are baked into the offsets by the builder**, so `ScheduleExecutor` just fires at `epoch + offset` with Stopwatch drift correction.
- Pause shifts the whole timeline by the paused duration (no slots skipped); the pause gate is checked *inside* the wait loop, not just between slots.
- Worker dispatch: `StreamCoordinator.ShouldUseWorker` sends sub-`WorkerThresholdMs` (default 200ms) streams out-of-process via `WorkerHost`/`Hl7.Worker` (stdin = `WorkerStartCommand` JSON, stdout = `WorkerEvent` JSON lines). Both in-process `StreamRunner` and `WorkerHost` implement `IStreamRunnable` so the host relays identical events.
- **Which worker executable to launch is decided in one place, `Api/WorkerLauncherResolver.cs`, and the platform is an argument.** A self-contained publish writes `SynapticLens.Hl7.Worker.exe` on Windows and an extensionless `SynapticLens.Hl7.Worker` elsewhere, **with the managed dll beside either one** — so a resolver that misses the apphost does not fail loudly, it finds the dll and returns a `dotnet` launcher needing a runtime the deployment does not ship. It takes `IFileSystem` and `isWindows` as parameters rather than reading `File.Exists` and `OperatingSystem.IsWindows()`, because the branch worth testing is always the one for the platform the test is not running on. **The backend declares `win-x64;linux-x64;osx-arm64`** in its eight `src/*.csproj`, and `SourceProjectsShareOneRuntimeIdentifierListTests` holds the eight identical; that list is what a `--locked-mode` restore admits, so a new target means changing all eight and regenerating the lock files with `dotnet restore SynapticLens.slnx --force-evaluate`.

## HL7 parsing model (`Hl7.Core`) — easy to get wrong

- `ParsedMessage.Segments` maps segment id → occurrences; each occurrence is a `string[]` where **index N is field N** (1-based). For MSH the parser inserts the field separator at index 1, so `MSH-1` = `"|"`, `MSH-2` = encoding chars, `MSH-3` = field[3], etc. — uniform with other segments.
- `ParsedMessage.OrderedSegments` preserves original segment order (incl. interleaved repeats); `Hl7Encoder` uses it for byte-identical round-trips. If you mutate segments, update `OrderedSegments` and re-encode.
- **`MsgType` is MSH-9 verbatim, every component** — so it is `ADT^A01^ADT_A01` whenever the message names its
  structure. **Never match it against a `CODE^EVENT` key directly**: reduce it with
  `Hl7MessageStructures.KeyOf(msgType, msg.Encoding.Component)` first, passing the *message's* separator rather
  than a literal `^`. Skipping that is how the fully qualified — more conformant — message came to be the one
  that went unchecked. `Hl7MessageStructures.MessageStructure` answers what MSH-9.3 should say, and returns null
  for a type whose structure has not been sourced; null means *not claimed*, so neither the validator nor the
  generator invents one.
- `Hl7Path` parses/resolves `SEG[[occ]].field[[rep]][.component[.subcomponent]]` — the segment's `[n]` is which
  occurrence, counted as `ValidationResult.SegmentOccurrence` counts, and the field's is which repetition; neither
  given means the first. `FieldSubstitutor` clones + re-encodes. **It lives in `Hl7.Core`, not the Simulator** — two consumers that never reference each other: the Simulator applies substitutions at instance-creation time (never during replay), the Generator applies them to a freshly synthesized set. Both get warnings back for a path naming an absent segment or one that does not parse; **surface those** — a dropped substitution changes nothing and otherwise says nothing.
- **HL7 vocabulary is centralized as constants** (in `Hl7.Core`, same pattern as `ValidationRules`/`Hl7AckCodes`): `Hl7Segments` (segment ids — `Msh`, `Obr`, `Obx`, …), `Hl7MessageTypes` (`AdtA01`, `OruR01`, …, `Ack`), and `EncodingChars.DefaultEncodingCharacters`. **Reference these, don't hardcode `"MSH"` etc.** These are `const` because the standard fixes them. **Field *positions* (e.g. MSH-3 = sending app) are deliberately NOT constants** — they're expected to become configurable, so when that lands they'll be properties on an `Hl7Layout`/profile object (data, not `const`), not added to `Hl7Segments`. **Meanwhile, read a field through `ParsedMessage.Field(segmentId, position)`** — bounds-checked, empty when absent, and the seam a layout will later supply the number to. A helper nobody can find is one the next person writes again. (Code holding a local `msh` and reading several fields with per-field fallbacks — `Hl7Validator`, `AckBuilder` — keeps its inline reads: different work, and routing them here would turn one lookup into one per field.)

## What a conformance target admits (the Generator ⇄ Validator pair, backend half)

**The maintenance rule itself is in the root `CLAUDE.md`** — the Generator writes a set and the Validator
reads one, so a change to either is evaluated against the other. What follows is how that is enforced here.

**What can be generated depends on the target, and that is one fact with one home.** A profile pins MSH-9 to its
own transactions, so `IheProfileInfo.MessageTypes` states them, `Hl7Validator` reads its `MSH-FieldValue` set from
there, and `Hl7MessageStructures.GeneratableTypesFor(standard)` offers the intersection. Two answers are empty on
purpose: a profile `DefinedOverVersion` a different version (DEC is v2.6 — and **nothing else catches that**,
since the validator has no profile/version rule), and a profile whose transactions are absent from the structure
map. The narrowing is **per type, not per profile**: ACM offers `ORU^R40` and withholds `ORA^R41`. The generator
**refuses** a type the target does not admit rather than trusting the caller's menu. Shipping the picker without
this meant the tab offered ten types under DEC, and eleven under ACM, that its own verdict panel then reported as
invalid.

**`Hl7MessageStructures` is deliberately stricter than the imported profiles, not derived from them.** A profile's
`RequiredSegments` is a conservative floor — only segments required where every enclosing group is itself required
— so DEC's is `{MSH, OBR}` and ACM's `{MSH}`. Generating from it would emit a PCD-01 with no patient or
observation and an alert with no observation; the map states what is worth *sending*.
`HandMapCoversItsProfilesTests` pins that the map never requires *less*, and per-profile facts (MSH-9's qualified
form, MSH-21's `MessageProfileIdentifier`) live in `IheProfileCatalogue` rather than in per-profile branches in
the generator. **The map names segments, not content**: DEC and IDCO share `ORU^R01`'s entry and differ only in
what the order and observation say, which is `Hl7.Generator`'s `PcdTransactionContent`, keyed by the profile
defining the transaction — a shared trigger is exactly why it cannot be keyed by trigger. MSH-15/16 are read off
the defining profile's own constraints, so PIV's `AL` has one home.

## Analysis is per request, not per process

- **The conformance target is a per-request fact and must ride on `AnalysisOptions.Standard`.** `StreamAnalyzer`
  and `ComplianceReporter` are DI **singletons**, so a validator chosen at construction answers for every caller
  for the process lifetime — which is exactly how analysis came to measure every set against the default v2.6 +
  ITI profile silently. Constructor-injected per-request state in this layer is the bug, not the fix.
