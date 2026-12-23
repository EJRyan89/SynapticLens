# SynapticLens — Conformance Specification

_**This document states the contract as it stands, not the passes that built it.** A new rule goes in the section
that owns it — §3 for a validation rule, §4 for ACK semantics, §5 for framing, §6 for timing, §8 for generation —
with its severity, its trigger and its source. History is `git log`._

> **Scope.** This document specifies the *externally-observable, standard-defined* behavior of SynapticLens:
> message parsing, validation rules, ACK semantics, per-transport framing, and timing-fidelity guarantees.
> It is the contract a user relies on and the reference the test suite is written against. Architecture and
> rationale live in [`design.md`](design.md); conventions live in [`CLAUDE.md`](../../CLAUDE.md).
>
> **Authority.** This spec describes what the code does **today**, extracted from the implementation. Where the
> code intentionally simplifies the HL7 standard, that is stated explicitly as a *known limitation* rather than
> hidden. If code and spec disagree, that is a bug in one of them — fix it, don't let them drift.
>
> **Versioning.** HL7 v2.x only (no v3 / CDA / FHIR). `Hl7Version` covers **2.5** and **2.6**; the default is
> **2.6**, since IHE PCD DEC — the base use case — is a v2.6 transaction.
> Last reconciled against source: 2026-09-30.

---

## 1. Terminology & conventions

- **Field indexing is 1-based and segment-aligned.** `ParsedMessage.Segments[seg]` is a list of occurrences; each
  occurrence is a `string[]` where **index N holds field N**. For `MSH` the parser inserts the field separator at
  index 1, so `MSH-1 = "|"`, `MSH-2 = encoding chars`, `MSH-3 = field[3]`, … — uniform with every other segment.
  Index 0 holds the 3-char segment id.
- **Encoding characters** are detected per-message from the `MSH` header (see §2.2), not assumed. Default when
  absent/short: field `|`, component `^`, repetition `~`, escape `\`, subcomponent `&`.
- **Timestamps** are HL7 TS values; parsing rules are in §2.3. All app-generated timestamps (e.g. ACK `MSH-7`) are
  **UTC** (`DateTimeOffset.UtcNow`) — the app standardizes on UTC and bans `DateTime.Now`/`Today`.
- **Rule ids** (e.g. `MSH-Required`, `Gap-Capped`) are stable identifiers emitted in `ValidationResult.RuleName` /
  `TimingWarning.Code`. Their canonical definitions are `const` fields, referenced by producers and tests alike so
  the strings cannot drift: `ValidationRules` and `Hl7AckCodes` (in `SynapticLens.Hl7.Core`) and
  `TimingWarningCodes` (in `SynapticLens.Hl7.Simulator`). The wire values quoted in this doc are those constants'
  values; **do not rename a value without updating the constant, the spec, and the UI.**

---

## 2. Parsing (`Hl7Parser`)

### 2.1 Message splitting
- A file/stream is normalized (`\r\n` and `\n` → `\r`) then split into messages at each `MSH|` **that begins a
  segment** — at the start of the text or straight after a `\r`. A value ending in `MSH` followed by a field
  separator is a value, not the start of a message. Chunks that don't start with `MSH` are discarded.
- Each message is parsed independently and assigned a 0-based `Index` in file order.
- Empty/whitespace input yields zero messages.

### 2.2 Segment & field parsing
- Each segment line ≥ 3 chars; the first 3 chars are the segment id. Lines shorter than 3 chars are skipped.
- Fields split on the detected field separator. Repeated segments are preserved both in `Segments[id]` (grouped)
  and `OrderedSegments` (original order, including interleaved repeats) — the latter drives byte-identical
  re-encoding (`Hl7Encoder`). **A parsed message re-encodes to the bytes it was read from**, delimiters included:
  a Simulator replays what was captured and a promoted capture becomes a source, so a round trip that altered
  anything would mean reporting on traffic other than the traffic given. **Exactly:** text whose segments are
  each at least three characters, separated by single `\r` and terminated by one, re-encodes byte for byte. What
  falls outside that — an empty line, a line under three characters — is dropped by the parser, and the encoder
  always terminates. An `MSH` line re-encodes from its own token, so a later line written `MSHX|…`, or a bare `MSH`
  with no separator, comes back as written.
- **Encoding detection:** `MSH-1` = the char immediately after `MSH`; `MSH-2` = the chars up to the next field
  separator (or up to 4 chars). Missing positions fall back to the defaults in §1. **`MSH-1` is taken only when it
  is printable ASCII punctuation.** A letter or digit would split the segment ids themselves (`MSA` under `M`), and
  a space, a control character or anything outside ASCII — U+FFFD is what a corrupted byte decodes to — is not a
  character a sender chose. Such a header is read with all five defaults, so the message is still read and still
  answerable.
- **Parsing never throws.** Any text yields a `ParsedMessage`; what cannot be read is reported as absent — an empty
  field, an unparseable timestamp (§2.3) — so one unreadable value never costs the messages beside it in a file,
  and a Receiver never rejects a readable message because one of its values was not.

### 2.3 Timestamp (TS) parsing — `Hl7Parser.ParseTs`
Accepts `YYYY[MM[DD[HH[MM[SS[.S+]]]]]][+/-ZZZZ]`:
- Optional trailing timezone `+HHMM` / `-HHMM` → applied as the offset. **The suffix is a sign and exactly four
  ASCII digits, within ±14:00, with minutes under sixty**; any other suffix after a sign makes the whole value
  unparseable rather than silently UTC, since reading `+0160` as an hour and a minute, or dropping it, would report
  an instant the sender never wrote. A legal offset that carries the instant outside what `DateTimeOffset`
  represents (`00010101+0100`) is unparseable too. No timezone → offset `Zero` (treated as UTC).
- Fractional seconds (`.S+`) are **dropped** (known simplification — sub-second precision is not preserved).
- Granularities accepted, longest-match first: `yyyyMMddHHmmss`, `yyyyMMddHHmm`, `yyyyMMddHH`, `yyyyMMdd`,
  `yyyyMM`, `yyyy`. Anything else → `null` (unparseable).

### 2.4 Derived fields
- `MsgType` = `MSH-9` verbatim (e.g. `ADT^A01`, or `ADT^A01^ADT_A01` where the structure is named); empty string
  if absent. **Verbatim means every component**, so a consumer matching it against a `CODE^EVENT` key reduces it
  first — `Hl7MessageStructures.KeyOf`, with the message's own component separator (§3).
- `StartTime` = `MSH-7` component 1 via `ParseTs`; **`DateTimeOffset.MinValue` if missing/invalid** (sentinel — be
  aware when computing deltas).
- `EndTime` / `Duration` derived from the first present of, in priority order: **`OBR-8`**, **`EVN-6`**, **`TXA-7`**
  (component 1, via `ParseTs`). `Duration = EndTime − StartTime` only when both are present **and** `StartTime`
  is not the `MinValue` sentinel; otherwise `Duration = null`.
- `ByteLength` = UTF-8 byte count of the raw message.

**Reading an arbitrary field** — `ParsedMessage.Field(segmentId, position)` returns field *position* of the first
occurrence of *segmentId*, or the empty string when either is absent (position 0 is the segment id). It takes a
position rather than a name because field positions are expected to become profile-configurable; nothing in this
spec fixes them as constants.

**Repetitions contain components, and the split order is load-bearing.** `12345~98765^^^HOSP` read
component-first yields `12345~98765`: two identifiers presented as one. Written component-first it is worse —
the later repetitions are dropped. `ParsedMessage.Repetition` owns the split; `ParsedMessage.Component` and
`Hl7Path` both go through it.

**Path grammar** — `SEG[[n]].field[[n]][.component[.subcomponent]]`, all indices 1-based **and at most 999** —
no segment defines a field past a few dozen, nor any data type a component past a few dozen, so three digits
leaves room for anything real, and a larger index is one nobody could mean that the writer would honour by growing
the message to that size. The two indexes are
independent: `[n]` on the segment names **which occurrence of the segment**, and on the field **which repetition
of the field**. **A path with no `[n]` addresses the first**, uniformly, for reads and writes at every level:
`PID.3` is repetition 1 of field 3 of the first PID, not the whole field. `PID.3[2].1` is component 1 of the
second repetition; `OBX[2].5` is field 5 of the second OBX; `PID[2].3[2].1` combines them. A segment occurrence
counts the segments sharing that id in document order — the **same count** `ValidationResult.SegmentOccurrence`
reports (§3), so a finding about the third OBX and a path naming `OBX[3]` mean the same segment. An index below
1, an empty or unclosed bracket, or text after it, and the path does not parse. Writing past the last repetition
grows the field, as writing past the last component already did; **a path naming an occurrence the message does
not carry reads as absent and is skipped on write**, reported by its full name (`Segment OBX[3] not present`),
since "OBX not present" would be false of a message carrying two.

**Both live feeds surface `MSH-10`, `MSH-7`, `PID-3` (component 1 of its first repetition) and the routing pairs `MSH-3`|`MSH-4` (sender) and
`MSH-5`|`MSH-6` (receiver)** per message, alongside the wire time. The routing pairs are read from the
*message*, not from the connection, so what they report is who the sender addressed — which is not necessarily
who received it. Each pair is pipe-joined and reads `|` when there is no MSH. `MSH-7` is reported as
**absent** — not as a timestamp — in either of two cases: the message carries no readable `MSH-7` (the `MinValue`
sentinel above), or it could not be parsed at all, in which case the stand-in message the app builds carries the
*current* instant and must not be mistaken for what the sender wrote. `MSH-10` is likewise empty when there is no
`MSH`. **Both also carry an acknowledgement code, from opposite ends of the exchange:** the sent feed's `ack` is
the code the peer's reply carried, and the received feed's `ack` is the code this receiver sent — `AA`, or `AE`
when validating on receipt found an error, or `AR` for a message it could not parse. Either reads `NoAck` when
nothing went across: the sender's reply never came, or the sender's `MSH-15`/`MSH-16` asked the receiver for none
(§4). These are live-feed payloads, not REST responses, so they are outside `openapi.json`.

---

## 3. Validation rules (`Hl7Validator`)

Validation runs **at import time only** (a correctness concern, decoupled from transmission/timing). `Validate`
returns one `ValidationResult{MessageIndex, Severity, RuleName, Segment, SegmentOccurrence?, FieldIndex?, Detail}`
per violation; a clean message returns none.

**A finding says which occurrence of its segment it is about.** `SegmentOccurrence` is 1-based over the segments
sharing that id, in document order, so `3` is the third OBX. It is null where no single occurrence is meant: a
segment reported *missing* has none, and neither does a claim about a segment name as a whole. This matters
because device messages carry twenty or more OBX segments, and without it a defect repeated down an observation
list is several findings identical in every respect. The UI renders it as HL7's own `OBX[3].3`, **omitting the
bracket at occurrence 1**, so an ordinary path is unchanged and a bare `OBX.3` still means the first OBX. It is
the same notation a field path takes (§2), so a finding can be answered by writing to the path it names.

Rules come from five layers, and what fires depends on the `Hl7Standard` in force — its HL7 version, the IHE
profiles applied, and any content modules enabled within them.

**Where a publisher's documents contradict each other, the reading taken is a ruling**, and
[`conformance-rulings.md`](conformance-rulings.md) holds each with its evidence: `OBX-SubIdDuplicate` enforced
though NIST's reference message breaks it, ACM's [PCD-05] held at `ORA^R41^ORA_R41` against one appendix, and
`WCM-AttributeValueType` claiming neither a facet slot nor a numeric code.

**The default target is IHE PCD DEC over v2.6** (`Hl7Standard.Default`, and the same value as the renderer's
`hl7.standard` default and the Electron seed). DEC brings the PCD common layer with it, and that layer requires
the acknowledgement fields MSH-15 and MSH-16 of every message, whatever its type. So under the default, traffic
using original-mode acknowledgement is reported as non-conformant: a Receiver validating on receipt answers it
`AE`, and a Simulator checking acknowledgements reports a peer's original-mode ACK. That is the device profiles'
position rather than an accident of the default; a user working with such traffic chooses another target. A
message type DEC does not define is judged by the base standard and the PCD common layer only — DEC's own profile
covers its observation report and nothing else.

**The target a message set claims** is read from the same MSH-21 constraints §3's profile selection uses
(`ProfileClaims`): the profiles whose constraint at least one message satisfies, over the version those profiles
are defined over. A set in which no message identifies a catalogued profile claims nothing — every IHE ITI profile
is in that position, since none publishes an MSH-21 constraint — and so does a set whose claimed profiles are
defined over different versions. A source records its claim when it is registered; the Validator offers it as a
one-click choice, or takes it outright when `hl7.validator.applyClaimedTarget` is set. It never changes what a
source's stored counts were checked against.

| Layer | Rule ids | What decides it |
|---|---|---|
| **Base HL7** | `MSH-Required`, `Encoding-Chars`, `TS-DataType`, `Field-Length`, `Field-Repetition`, `Field-RepetitionCount`, `Component-Required`, `Field-DataType`, `Field-Code`, `OBX-ValueForm`, `OBX-ComponentRequired`, `Segment-Unknown`, `Required-Segment`, `MSH-MessageStructure` | Always on, except that `MSH-MessageStructure` stands down where an applied profile pins MSH-9 — the profile states the whole field, so the narrower check would report the same defect twice. An applied profile's format constraint on `MSH-7` stands down the same way, for `TS-DataType`, which judges the stronger claim that the value is a real instant. `MSH-7`'s data type is version-conditional — composite `TS` under v2.5.1, primitive `DTM` under v2.6 (§2.3). `OBX-ValueForm` and `OBX-ComponentRequired` are the two rules here that still apply under an applied profile, because the profiles defer `OBX-5` to `OBX-2` rather than typing it. |
| **Applied profile, hand-sourced** | `MSH-Required` (widened), `MSH-NotSupported`, `MSH-FieldValue`, `Segment-NotSupported`, `OBX-SubIdFormat`, `OBX-SubIdDuplicate`, `OBX-DeviceCode`, `OBX-AlertResultStatus` | Which profiles `Hl7Standard.Profiles` names, expanded transitively through `IheProfileInfo.Requires`. Sourced by reading the Technical Framework. **`MSH-FieldValue`'s permitted set for MSH-9 is `IheProfileInfo.MessageTypes`** — the profile's transaction identity, read from the catalogue so the generator offers exactly what this rule accepts (§8.1). |
| **Applied profile, machine-read** | `Profile-SegmentRequired`, `Profile-SegmentNotSupported`, `Profile-SegmentOrder`, `Profile-FieldRequired`, `Profile-FieldNotSupported`, `Profile-CodeNotInValueSet`, `Profile-ConstraintViolated`, `Profile-DataType`, `Profile-StructureUnresolved` | An imported NIST conformance profile matching the applied profile *and* the message type. Where one exists it is authoritative on segment, field and component **usage** *and* on the field **values** it pins, and the hand-sourced rules for both stand down so a defect is reported once. **`Profile-DataType` is the exception to "machine-read"**: the profile states each element's type, but the *form* of that type is HL7's, so the grammar behind it is sourced from Chapter 2A rather than imported. |

**When a message cannot be matched against the published structure, what is reported depends on what the profile
knows about the segment where matching stopped.** Four cases, and only one is a verdict on the message:

| Where matching stopped | Reported as | Severity |
|---|---|---|
| A `Z`-prefixed segment the structure never names | `Profile-LocalSegment` | Warning |
| A segment the profile marks unsupported wherever it places it | `Profile-StructureUnresolved` | Warning |
| A segment the profile **does** place, appearing where it cannot be accepted | **`Profile-SegmentOrder`** | **Error** |
| Anything else — a segment the structure never names | `Profile-StructureUnresolved` | Warning |

In every case the position-independent checks still run, and the finding says so: a silent fallback would make a
message that could barely be checked produce a **shorter report** than one checked in full, with nothing to tell
the two apart.

**A trailing run of local segments is set aside before matching, so it does not stand the structure down.** HL7
v2.6 §2.11.1 lets a site add Z-segments to an HL7 message, and appending them is the common form. Where a message
ends in segments that are `Z`-prefixed *and* not named by the profile's structure, the segments before them are
matched on their own: if they place, every positional check runs over them exactly as it would with the tail
removed, and one `Profile-LocalSegment` Warning names the first tail segment, saying it was not checked against
the profile. If they do not place, the message is matched whole and reported by the table above. Only a
*trailing* run: §2.11.3 also allows a Z-segment inside a segment group, and which group it belongs to is what the
matcher cannot tell, so a local segment anywhere else stands the structure down as the table says. A `Z` id the
profile itself places — IHE PAM [ITI-31]'s `ZBE` — is not local to that profile and is judged where it sits.

**`Profile-SegmentOrder` is sound but not complete, and that asymmetry is deliberate.** When it fires, the
message really cannot sit that way — every message shape the embedded structures admit is placed by the matcher,
asserted on every run rather than argued. When it does not fire, nothing is claimed: HL7 v2 carries no
group-instance markers, so a misordering that a repeating group can absorb reads as the start of the next
instance. Measured, 87% of single transpositions are reported.

**The three Warnings are each a Warning for their own reason, and none is pending promotion.** HL7 reserves the
`Z` prefix for local use, so a message carrying such a segment is conformant and `Profile-LocalSegment` is a
statement about coverage, never about correctness — measured over the published reference messages, a trailing
Z-segment, matched as part of the whole message, fails to place in **11 of 11**, which is why the trailing run is
set aside rather than matched. An unsupported segment is already an Error under
`Profile-SegmentNotSupported`, and reporting its order too would count one defect twice. And a segment the
structure never names is one the profile is *silent* about, which says less than a stated position: an `EVN` in
an `ORU^R01` does not belong there and is pointedly not excused, but a published profile that under-models a
segment is indistinguishable from this, and the message would be blamed for it.
| **Content module** | `WCM-SubIdRequired`, `WCM-ObservationIdRequired`, `WCM-AttributeValueType`, `WCM-WaveformTimingUnresolved` | A module id in `AppliedProfile.ContentModules`, valid only within its host profiles. Modules *tighten* base rules rather than adding independent ones — with `WCM-AttributeValueType` the exception that proves it, since no profile states a waveform attribute's value type for it to tighten. |
| **Terminology** | `MDC-UnknownCode`, `MDC-CodeNameMismatch`, `MDC-TermStatus`, `MDC-UnitNotListedForMetric`, `MDC-UcumUnitMismatch`, `MDC-ValueNotListedForMetric`, `MDC-BodySiteNotListedForMetric` | A coded field that **declares itself** MDC-coded. Nothing requires MDC — the framework permits LOINC, SNOMED CT or a local scheme — so a field coded otherwise is not examined. |

**Existence is the Error; lifecycle is a Warning.** `MDC-UnknownCode` refuses a code the nomenclature does not
define. Everything a *defined* term's status can be — deprecated, withdrawn or rejected alike —
is `MDC-TermStatus` at **Warning**, because devices already in the field keep emitting terms whose status has
since moved on; the profile publisher's own PCD-10 reference message emits four rejected codes, which is as
direct as that evidence gets. The severity is our judgement, cited as such, not an IHE mandate. The finding
**quotes the status the nomenclature publishes** rather than paraphrasing it — a rejected term was never
accepted rather than removed, and the 86 marked `Withdrawn (Pending Ballot)` have not been withdrawn at all yet.
A *provisional* term yields nothing: it is on its way into the nomenclature rather than out.

The last three are **pairings** rather than term checks, and are Warnings for that reason: the framework requires
Rosetta *terms*, but states nothing about which unit, value or site belongs with which metric — so an Error would
present a reference pairing as a normative constraint. All are silent unless *both* fields are MDC-coded and the
nomenclature actually states the pairing:

- **`MDC-UnitNotListedForMetric`** — OBX-6 against the units RTMMS lists for OBX-3. Covers **3,497** terms.
  14 further terms name a unit through a reference id that identifies more than one term; those get **no** unit
  list rather than one resolved by workbook row order (§ the provenance file).
- **`MDC-UcumUnitMismatch`** — OBX-6's **UCUM alternate coding** against the MDC unit stated beside it in the same
  field. A CWE may carry the same concept twice — the triplet in components 1-3 and an alternate in 4-6 — and the
  IHE PCD reference messages state units exactly that way (`263762^MDC_DIM_MILLI_L^MDC^mL^mL^UCUM`), so this is a
  claim the message makes about itself: millilitres in MDC beside litres in UCUM is a contradiction no other rule
  reads. Covers the **443** units RTMMS publishes a UCUM spelling for, and a unit may have several — a beat per
  minute is `{beat}/min`, `{beats}/min`, `1/min` and `/min`, all accepted. **Silent** where no alternate coding is
  given, where it names a system other than UCUM, and for the units the nomenclature spells no UCUM way.
- **`MDC-ValueNotListedForMetric`** — OBX-5 against the values RTMMS *enumerates* for OBX-3 (an alert indication
  is one of none/visual/audio/haptic, and nothing else). **Each repetition of OBX-5 is judged separately**, since
  the field legitimately repeats and a wrong value must not hide behind a right one. Covers **351** terms — but
  **290 of those are `MDC_IDC*` (implantable cardiac)**, which belong to IDCO's interrogation results, so in DEC/ACM
  traffic the rule reaches roughly 60 terms: alert condition and dissemination status,
  alert indication, battery configuration, patient body position, and the network-configuration attributes.
- **`MDC-BodySiteNotListedForMetric`** — **OBX-20** against the sites RTMMS lists for OBX-3 (pulse oximetry SpO2
  at an earlobe, a finger, a toe — 29 sites, and not a gas-measurement site). **Each repetition of OBX-20 is
  judged separately**, for the reason OBX-5 is. Covers **158** terms.
  **The field is OBX-20 because the imported conformance profiles state it**: every PCD transaction's OBX
  definition names position 20 "Observation Site" as a `CWE`, required-if-known in its constrained flavour. That
  is a publisher artefact rather than a field number inferred from a column name.

Per-rule statements are **not enumerated here**. Each rule is enforced by a conformance test carrying a
plain-English requirement and a citation, and those are published in the generated
[conformance traceability matrix](conformance-traceability.md), which a drift gate keeps current. Hand-listing
them here would rot exactly as this document's REST-endpoint table did (see §9). `ValidationRules` is the
authoritative id list, pinned by `ContractConstantsTests`.

Four behaviours are worth stating because they are not visible from any single rule:

- **Positional resolution.** Where a message matches an imported profile's structure in full, each segment is
  judged by the definition governing the group it appears in — so one segment name may be unsupported in one
  group and permitted in another. The match is **all or nothing**: if any segment cannot be placed, no placement
  is used and only the claims that hold regardless of position are checked. Fewer findings, never invented ones.
- **Report-once.** Where two layers describe the same ground, the more specific one speaks: a machine-read
  profile supersedes hand-sourced usage *and* hand-sourced pinned values, positional resolution supersedes
  name-keyed, and a pinned field value supersedes the value-set binding covering the same field. `MSH-7` is the
  one field where a hand-sourced rule wins: `TS-DataType` judges whether the timestamp is a real instant, which
  is the stronger claim, so the profile's lexical format constraint stands down there.
  **A hand-sourced pin can be narrower than the profile that carries it**, because a profile may define several
  transactions and the framework may pin a field in only some of them — ACM pins `MSH-16` in [PCD-05] but not in
  [PCD-04], where the value is the alert recipient's own signal. Where a pin does not apply, the **value-set
  binding it would have suppressed takes over** rather than nothing: an unpinned `MSH-16` in a report alert is
  still held to HL7 Table 0155. Removing a pin therefore hands a field to a weaker rule, never to no rule, and
  that pairing is what the conformance suite asserts.
  **Content modules stand down on the same terms.** A module tightens fields the base standard leaves optional,
  so where a published profile requires the same field *at that position* it is the narrower claim and reports
  alone — a missing `OBX-4` inside a waveform group is one `Profile-FieldRequired`, not that plus
  `WCM-SubIdRequired`. The test is the **resolved placement of that occurrence**, not whether a profile covers
  the message: a profile carries several definitions for one segment name (DEC and ACM each have `OBX` with
  `OBX-4` conditional and `OBX_PCD` with it required), and answering per message would silence the module
  wherever a profile applied at all. Two situations leave the module the only rule and it still speaks there: a
  structure the matcher cannot place, and a message type no published profile covers. **A consequence worth
  stating plainly:** since DEC's and ACM's profiles both require `OBX-3` and `OBX-4` in an observation group,
  WCM's two field rules are silent for every target the picker can build — enabling the module changes no
  verdict. **`WCM-AttributeValueType` is the first of its rules that is not silent there**, because no published
  profile states anything about a waveform attribute's value type.
  **A waveform attribute is carried as the value type the supplement states** (`WCM-AttributeValueType`, Error).
  Inside a waveform group, an observation naming one of the module's thirteen attributes must give that
  attribute's value type in `OBX-2`: a sampling period or rate, sample count, resolution, encoding or sweep
  speed as `NM`; a data, scale or physiological range as `NR`; a grid or colour as `NA`; a filter label as `ST`.
  An observation naming no attribute the module defines is left alone, and so is an unvalued `OBX-2` — whether
  the field must be present is the usage rules' claim.
  **The attribute is recognised by its MDC reference id, never its numeric code.** The supplement writes the same
  kind of attribute both ways — `67945^MDC_ATTR_SA_MSMT_RES^MDC` in one example, `^MDC_ATTR_SAMPLE_RATE^MDC`
  with no code at all in another — so a code-keyed rule would cover part of the set and say nothing about the
  rest. `MDC_ATTR_NU_MSMT_RES` is **not** among the thirteen: it appears in the supplement's containment
  hierarchy and nowhere else, so nothing states its value type.
  **Two things this rule pointedly does not claim**, both because the supplement disagrees with itself:
  - *Which facet slot an attribute occupies.* The containment hierarchy assigns each one a position
    (`M.V.C.I.1` sampling, `.2` sample count, `.3` resolution, `.4` encoding, `.5` data range), and the
    supplement's own worked examples do not follow it — one omits the sample count and shifts the rest up, another
    puts the resolution attribute in the sampling slot. A positional rule would report the publisher's own
    messages, so position is not checked.
  - *Which numeric code an attribute carries.* The supplement's tables give `68320`, `67945` and `68322`, while
    Appendix A writes three of the same attributes with no numeric code at all and codes its data range `0`
    rather than `68323`. Recognition is therefore by reference id alone, and a wrong or absent code is not
    reported.

  **A waveform's samples must be placeable in time** (`WCM-WaveformTimingUnresolved`, Warning). The supplement
  offers three ways, any one of which suffices, and a waveform satisfying none of them is reported:

  | Option | Start time from | Sampling period or rate |
  |---|---|---|
  | 1 | the observation's `OBX-14` | required, anywhere under the order |
  | 2 | the order's `OBR-7` | required, anywhere under the order |
  | 3 | the order's `OBR-7`, with `OBR-8` as the end time | **not required** — the rate follows from the sample count |

  The last column is transcribed from each option's own description in §X.Y.4.2, not from the tick marks in
  Table X.Y.4.2-1: those marks are absent from the PDF's text runs altogether (not garbled), so no
  re-extraction recovers them. Each option's description states its requirement in full.

  A sampling period or rate is `MDC_ATTR_TIME_PD_SAMP` or `MDC_ATTR_SAMPLE_RATE`, and **one anywhere under the
  order satisfies every waveform beneath it**, which the supplement states outright. It may therefore appear
  *after* the observation it times, so an order's scope is gathered and judged at its end rather than checked row
  by row.
  **Option 3 is why the obvious rule would have been wrong**: "a waveform group must state its sample period or
  rate" is false as written, and shipping it would have reported conformant messages.
  **A Warning rather than an Error, and the severity follows the text.** Every obligation in that section is on an
  *actor* — a reporter "may use any option", a consumer "must support all options" and "shall use the first
  matching option". No sentence puts a `shall` on the message, so an Error would be this build inventing one.
  A waveform is recognised by **content** — value type `NA` under an identifier that is not one of the module's
  own attributes, which is what excludes the `NA`-typed grid and colour attributes — never by its depth in the
  containment hierarchy.

  **A module is in force only within the profiles it is published for.** `IheContentModuleInfo.AppliesWithin`
  decides that, not the request: carrying a module id on a profile that does not host it enables nothing, and
  nor does an id no module answers to. An unhostable pairing reaches the validator intact — the catalogue, not
  the boundary, is what stops it turning on rules the target has no claim to — and the caller is now told, as
  below.
- **An applied profile pins MSH-9 to its own transactions, independently of its imported profile.** The two
  overlap for a message of the right type and diverge for one of the wrong type: no profile matches it, so none
  of the imported constraints run, and only the pin reports it. The pin reads
  `IheProfileInfo.MessageTypes` — the same fact the Generator offers from — so the two cannot disagree.
- **Which spellings of MSH-9 a pin admits comes from that profile's own MSH-9.3 usage.** IHE's PIX feed marks
  the component optional, so `ADT^A01` and `ADT^A01^ADT_A01` are both admitted under that target; its query,
  its response and its update notification mark it required, as every PCD profile and every PAM profile does, so
  there the qualified form is the only one accepted. The difference is per message type rather than per profile.
  **Either admitted spelling is judged against the profile's usage**: a PIX feed message sent as `ADT^A01` is
  held to everything `ADT^A01^ADT_A01` is. Where the profile requires MSH-9.3, the unqualified message is reported
  once, against MSH-9, and the profile's walk does not run on it.
- **A pin admits the structure the transaction names, even where the base edition names another.** PIX
  [ITI-8] carries its pre-admission as `ADT^A05^ADT_A01` (or `ADT^A05`): ITI TF-2 states MSH-9.3 "shall have the
  value of ADT_A01 for all message types, as defined in HL7 v2.3.1 Table 0354", the edition the feed is defined
  over. v2.5.1 assigns A05 the structure `ADT_A05`, so under PIX that spelling is reported — and PAM [ITI-31]
  requires it, so a target applying both admits no qualified pre-admission at all, which is reported rather
  than resolved.
- **The ITI profiles state usage, and that is all they state.** PDQ [ITI-21], PIX [ITI-8], [ITI-9] and
  [ITI-10], and PAM [ITI-30] and [ITI-31] are checked from the conformance profiles IHE publishes: the message
  structure, and the field and component usage of every segment that structure places, down to component level
  — a PIX query's `QPD-3` must carry the assigning authority that qualifies the identifier, an update
  notification must not carry the assigned location, a PAM message must not value `EVN-1`, and a PAM merge must
  not carry a PV1. They publish **no constraints and no value set library**, so `Profile-ConstraintViolated`
  and `Profile-CodeNotInValueSet` are silent under those targets and a coded field is judged by the imported
  HL7 code tables, as any field is.
- **PAM is two targets, one per transaction.** `iti-pam-identity` is [ITI-30] Patient Identity Management and
  `iti-pam-encounter` is [ITI-31] Patient Encounter Management; each admits every trigger its transaction defines
  across all of its options, and an acknowledgement of each. [ITI-31]'s `ADT^Z99^ADT_A01` is IHE's own trigger,
  and its `ADT^Z40^ADT_A39` is not a message type — the transaction values that message's MSH-9 as
  `ADT^A40^ADT_A39` — so it is reported.
- **One applied profile may itself publish several profiles for a message type.** PCIM's [DEV-51] and [DEV-52]
  are both `ORU^R01^ORU_R01`, and the same MSH-21 test that separates two *different* applied profiles separates
  these — the resolution does not distinguish the two situations, and neither does `Profile-Ambiguous`.
- **A message type does not identify a profile; MSH-21 does.** DEC and IDCO both publish
  `ORU^R01^ORU_R01`, and a target may apply both. The profile governing a message is then the one whose
  published MSH-21 constraint the message satisfies — tested by running that constraint, because a profile
  admits *several* universal ids (IDCO's admits two, IPEC's two) and comparing against one catalogued string
  would misfile a conformant message that used the other.
  - **Where it cannot decide, it says so.** No MSH-21, or one no applied profile admits, yields
    `Profile-Ambiguous` at **Warning** against MSH-21, naming the competing profiles and which was assumed. The
    verdict that follows is real, just possibly against the wrong authority — the same reason
    `Profile-StructureUnresolved` exists.
  - **Not a target-level warning.** A target applying both profiles is perfectly serviceable: every message that
    identifies itself is judged correctly, and only the ones that do not are in doubt.
- **Profiles that publish no MSH-21 constraint are not alternatives; a message is judged against all of them.**
  PIX [ITI-10] and PAM [ITI-30] both define `ADT^A31^ADT_A05`, and IHE's ITI profiles state no identifier, so no
  message could say which it follows. A target applying both has claimed both, so each profile's walk runs:
  an update carrying the assigned location is reported by PIX, one valuing `EVN-1` by PAM.
  - **One defect is one finding.** A requirement both state — PID-5 — yields a single finding, not two.
  - **Each finding names who stated it**, as `(stated by iti-pam-identity, iti-pix)` at the end of its detail,
    whenever more than one profile was applied to the message. With one, the detail is unchanged.
  - **No `Profile-Ambiguous`**, because there was no choice to fail. A candidate that *does* publish an
    identifier still competes with its siblings exactly as above, and is judged alongside any that do not.
- **A target reports what could not be honoured, and the batch still completes.** Every applied profile and
  content module id is checked against its catalogue, and four shortfalls are reported: a **profile the build
  does not implement**, a **content module it does not implement**, a **module carried on a profile that
  does not host it**, and a **profile applied over an HL7 version it is not defined over**. Each names the id
  and, for a module, the profile that carried it.
  - **The fourth is not about a missing implementation.** The build understands such a target completely and
    applies it in full: every rule the profile states runs and the verdict is real. What it reports is that the
    *claim* is incoherent — IHE states each transaction's base version inside its own HL7 Conformance Statement
    (DEV TF-2 §3.1.4.1.1 for [PCD-01], §3.4.4.1.1 for [PCD-04]) and then documents that transaction's deviations
    from it, so the version is part of the profile's definition rather than a parameter. The warning carries the
    version the profile **is** defined over, since that is the actionable half. A layer that constrains no
    transaction of its own — the ITI and PCD common layers — states no version and is applicable over any.
  - **Warning, never refusal.** The messages are not at fault, so failing the request would gate the *target*
    rather than anything wrong with the set. Every message is still checked against the part of the target that
    *is* implemented. This holds for the version mismatch too, and deliberately: comparing one set under two
    targets is what the Validator is for, so an exploratory version change must return a result.
  - **Request-level, never a finding.** A `ValidationResult` names a message index, and this belongs to no
    message in the set — attaching it to the first, or repeating it per message, would misstate it either way.
    It rides on the response instead: `TemplateValidatedResponse`, `GeneratedSetResponse`, `AnalysisResult`,
    `GeneratableTypesResponse`, `TemplateCreatedResponse` and `PromoteResponse`.
  - **Where the verdict is *kept*, so is the shortfall.** Import, capture promotion and generation register a
    source whose findings become the library's error counts, so those counts outlive the response that carried
    them. The source therefore records what its registering target could not honour, and
    `GET /api/templates` reports it per row — otherwise a row quotes counts it cannot qualify, and the Validator
    disagrees with it for no visible reason.
  - **No verdict changes.** An unresolvable id already turned no rule on or off, so this adds information and
    nothing else; the guarantee is pinned by a test comparing the findings with and without one.
  - **Every endpoint that accepts a target reports it.** Import, capture promotion, generation, re-validation,
    analysis, the generatable-types query, stream creation and receiver creation all answer for the parts of the
    target they could not apply. The last two report for **uniformity rather than to fix a defect**: they
    validate per message at run time rather than registering a verdict, so nothing they produce is left carrying
    counts that need qualifying — but an operator should not have to learn which actions answer and which do
    not.
- **Constraints and usage are disjoint by construction.** A profile constraint states what a value must *be*;
  the usage rules state whether it must be *there*. Each constraint carries the publisher's own not-present
  behaviour, and for these profiles that is uniformly "pass" — so a missing `MSH-21.4` is one
  `Profile-FieldRequired`, a wrongly-valued one is one `Profile-ConstraintViolated`, and never both.
- **Quantification is the profile's to state.** A constraint marked *at least once* is satisfied by one matching
  repetition; without that marking every repetition must match. A message may name two profile identifiers in
  `MSH-21` and satisfy the IHE-OID constraint through either.

**Conformance constraints** (`Profile-ConstraintViolated`) come from the shared PCD constraints export rather
than from the per-transaction profile. Its 184 constraints and 4 predicates span every PCD transaction; **36 and
2** respectively key on ids the implemented message types reach. That the export really is shared is now
measured rather than assumed: the constraints files downloaded with two further transactions hash identically to
the one stored, so "stored once, read by every import" holds across four transactions in three profiles. Of those, roughly half restate values
already pinned by the framework-sourced rules (which now stand down), one is a reference to a Java class in
NIST's own tool for MDC validity — implemented natively here by the five `MDC-*` rules and skipped at import —
and the genuinely new checks are `MSH-21`'s IHE OIDs, the `DT`/`DTM`/`TM` format patterns applied at data type
scope, `EI.4`'s permitted id types, and the two conditional usages.

**Conditional usage** carries no rule id of its own. A profile predicate (for example, *`OBX-2` is required
unless `OBX-11` is `X`*) resolves the target's usage, and the resolved answer is then enforced by the ordinary
usage rules — so a breach surfaces as `Profile-FieldRequired` or `Profile-FieldNotSupported`, exactly as a
usage the profile had stated outright would.

**Value set bindings apply at two scopes.** Bound to a segment, a binding checks a field or its first component;
bound to a data type, the same pair reads one level down — a component of any field that type governs, or a
subcomponent of it. Both report `Profile-CodeNotInValueSet`, the detail naming the element (`MSH.11.1 is 'Z'`).
Component-scope bindings reach elements no other rule sees: the processing id in `MSH-11.1`, the name type in
`PID-5.7`, the identifier type in `EI.4`, the message code, trigger event and structure in `MSH-9`.

**Both scopes judge every repetition of the bound field on its own**, one finding per offending repetition,
naming that repetition's code rather than the raw field. That is what the publisher's target says — NIST writes
it `18[*]`, every occurrence — and it is also what keeps a conformant message clean: `MSH-18` repeats, so a
message declaring `ASCII~8859/1` read as one value would be reported for a code it never states.

A binding is enforced only when it survives **five filters** — four being the publisher's own marking rather
than a judgement made here, and the fifth being the limit of what can be read faithfully:

| Filter | Effect |
|---|---|
| `BindingStrength="R"` | the *suggested* bindings are not enforced; enforcing them would reject conformant messages |
| not in the library's `NoValidation` list | the publisher says not to validate these |
| the value set is present in the library | nothing is checked against a set we do not have |
| `CodeLocation` names the element or its first child | a code read from where the profile says it lives |
| the set states no code standing for a **range** | see below |

That last one matters and costs something. HL7 writes a code covering a user-defined range the way it writes a
literal — `99zzz` for any local coding scheme, `NNxxx` for a national identifier type, and likewise `ISOnnnn`,
`X12Dennnn`, `NCPDPnnnnsss`. Enforcing such a set literally would report a message using `99ABC`, which the
framework expressly permits; expanding the ranges would mean interpreting the publisher's data rather than
reading it. So the whole set is left unenforced. The cost is real and worth naming: it drops the coding-system
bindings (`CWE.3`/`CWE.6`), the most broadly applicable check available. `OBX-3`'s coding system is already
governed by `OBX-DeviceCode` and the `MDC-*` rules, so the loss lands lightest where it would have mattered most.

Where a profile constraint already pins an element, the binding covering it **stands down** — the constraint
being the narrower claim. That holds whether the constraint is stated on the data type itself or on the segment
reaching into the field; they are the same element named two ways. The two artefacts can disagree rather than
nest: `EI.4`'s constraint admits `URN`, which the value set bound to the same component does not, while that set
admits eleven codes the constraint does not. The constraint governs, so a `URN` identifier type is accepted.

**A value must also have the form of the type the profile states for it** (`Profile-DataType`, Error), at field,
component or subcomponent scope — wherever the profile's own data type definitions reach. A value carrying HL7's
explicit null (`""`) is not reported, and neither is an absent one: absence is the usage rules' claim.

**Two types are judged, `NM` and `SI`**, and the short list is the point rather than a starting position:

| Types | Why |
|---|---|
| `NM`, `SI` | **Judged.** HL7 states the form — a sign, digits and at most one decimal point; a non-negative integer — and nothing else here checks it. |
| `DTM`, `DT`, `TM` | Already reported. Every embedded profile states a `format` constraint on these definitions, so a malformed date is a `Profile-ConstraintViolated` and a second rule would report one defect twice. |
| `ID`, `IS` | Table-coded, which is `Profile-CodeNotInValueSet`'s claim. |
| `ST`, `TX`, `FT` | Free text, with no form to have. |
| `GTS` | A grammar of its own that nothing here has sourced. |
| `-`, `var` | Not types. The profiles record both as definitions with no components, which is why the judged set is keyed by **name**: anything deciding by shape would take these for primitives, and `var` governs `OBX-5`, whose value is whatever the observation says it is. |

Two consequences worth stating plainly. **Length is not part of this rule** — `SI`'s four-character maximum is a
length claim and `Field-Length` owns those, so one finding names one defect. And **this reports something the
NIST tool does not**: the publishers encode a format constraint for their date types and none for their numeric
ones. The evidence that the Error is safe is that all thirteen of their own reference messages pass it, which is
asserted per message rather than argued.

**The rules that read HL7's own tables fall silent for an edition whose tables are absent.** `Field-Length`,
`Field-Repetition`, `Field-RepetitionCount`, `Component-Required`, `Field-DataType`, `Field-Code`,
`OBX-ComponentRequired` and `Segment-Unknown` read the attribute, code and structure tables extracted from that
edition (`Hl7Definitions`, `standards/README.md`). The tables ship inside the build, so the state is reached only
where `SYNAPTICLENS_HL7_TABLES_PATH` names a folder without that edition's four files — the folder then replaces
the build's tables rather than adding to them. In it those eight rules report nothing for that edition, and say
nothing about having stood down. `OBX-ValueForm` still judges an observation value whose OBX-2 names a primitive
type, since that form check needs no table, and leaves a composite one unjudged; `MSH-MessageStructure` is checked
against the hand-sourced structure map alone (§8.1); and the generator writes a coded OBX-2 as `CWE` under
v2.5.1, whose Table 0125 says `CE`. A folder holding only part of an edition, or a variable naming no folder, is
refused rather than loaded: the API exits before it prints its handshake, naming the missing files or the folder.

**That short list is right for profile scope and wrong for base scope, which is why `Field-DataType` below judges
four types rather than two.** The date types are absent here because a profile's own `format` constraint already
reports them; with no profile applied nothing does. The two live in separate methods on `Hl7PrimitiveTypes` for
exactly that reason, and merging them would make this rule report one malformed date twice — asserted by a unit
case and, independently, by a profile conformance test.

**`Field-Length` covers every field, against the maximum its own version's attribute table states.** Both the
v2.5.1 and v2.6 tables are imported and read through `Hl7Definitions` (see `design.md`), keyed by the target's
`Hl7Version` with **no fallback between editions**. That keying is the rule rather than a detail of it: a first
attempt read v2.5.1's tables under a v2.6 target and reported **eight of the IHE publishers' own reference
messages**, because `OBX-2` is two characters in v2.5.1 and carries a three-character `CWE` in v2.6. All
thirteen reference messages pass under the version-aware rule, which is the evidence the claim rests on.

The rule's original case is now derived rather than hard-coded, and that corrected a real defect: MSH-10's
maximum is **20 under v2.5.1 and 199 under v2.6**, so the previous literal `20` was over-reporting on the
default target. Three silences: a segment the version does not define (a Z-segment), a position beyond the
table, and a field whose table states no maximum. Each repetition of a repeating field is measured on its own,
since HL7 states the maximum per field and repetitions are alternatives rather than one long value.

**`Segment-Unknown` (Warning) reports a segment id the target's version does not define, where the `Z` range does
not cover it.** Nothing checked segment ids before: the required-segment rule notices only what is *missing*, so
a mistyped id parsed, validated and reported nothing. The id is read from the first three characters, which is
what HL7 makes it, so the realistic defect is a wrong three-letter id rather than an over-long one.

Three silences, and the third is load-bearing. A `Z`-prefixed id is the range §2.5.2 **reserves** for locally
defined segments — "no such codes will be defined within the HL7 Standard" — so it is conformant and unreported.
A segment the target's own edition defines is fine, which is version-keyed: `IVC` arrives with v2.6's eClaims
chapter and is unknown under v2.5.1. And **a segment an applied profile names is not reported even where the base
version lacks it**: IHE's PCIM profiles place `PRT`, importing its definition from an edition later than v2.6,
and both of their published reference messages carry it — without that stand-down this rule would report the
publishers' own conformant messages. Same precedence the value-set, structure-code and length rules take.

With **no profile applied** the same message *is* reported, and that is the intended answer rather than an
oversight: base v2.6 genuinely does not define `PRT`, and a reader validating against base v2.6 is entitled to
know the message reaches past it.

**A Warning, not an Error, and the severity follows the text.** §2.5.2 *reserves* `Z` and undertakes that HL7
will define no such code; it does not require every local segment to use it. So an unrecognised id is reported
as unrecognised — calling it an Error would assert a prohibition the standard does not contain, the same
restraint `Encoding-Chars` already shows.

**`Field-Repetition` (Warning) reports a field carrying the repetition separator where its own version's
attribute table defines it as single-valued.** `Field-Length` reads the `LEN` column; `RP/#` sits beside it and
says whether a field may repeat at all — 495 of v2.5.1's 2,103 fields may, and 518 of v2.6's 2,466. Nothing read
it before, so a message putting `~` in a single-valued field passed silently while a receiver splitting on the
separator got two values where the standard promises one. Version-keyed through `Hl7Definitions` on the same
terms as length, with no fallback between editions: `PR1-11` repeats under v2.6 and does not under v2.5.1, and
the rule answers differently for each target.

**Two silences, and both were forced by the publishers' own reference messages** — the rule was run against the
corpus before it was written, where naively it fired twelve times:

- **`MSH-1` and `MSH-2`, which is ten of the twelve.** MSH-2 *is* the encoding characters, `^~\&`, so it contains
  the repetition separator by definition. §2.5.4 makes these two fields the delimiter declaration; a separator
  inside them is that declaration, not a repetition.
- **A field whose table states no optionality at all** — the twelfth is `QPD-3` in the PCIM query message, which
  the publishers repeat and the table marks non-repeating. Chapter 5 explains it: sequence 3 and above are
  reserved for user parameters, whose cardinality the **Query Profile** governs rather than the segment attribute
  table. The table says the same thing in its own way, by leaving the optionality blank. Where it declines to say
  whether a field is required, optional or conditional, it is not constraining that field, and reading its `RP/#`
  column as normative would claim more than the table does. That blank is a real signal and not a parse artefact:
  it covers 24 of 2,103 fields in v2.5.1 and 86 of 2,466 in v2.6, and the jump is explained by v2.6's Chapter 17,
  whose tables omit the column for many rows (`SCD` alone accounts for 37).

With both silences, all eleven reference messages produce zero findings.

**A Warning, matching `Field-Length`** — the same table, the same kind of claim, and the same reality that
receivers commonly accept it.

**There is no profile stand-down here, and none is possible.** The imported IHE profiles carry `position`,
`usage`, `name` and `datatype` per field but no cardinality, so a profile widening a field's repetition could not
be honoured and the rule would report it. That is unlike `Segment-Unknown`, where the published structures gave a
real seam. Nothing in the corpus exercises it; stating the limit is better than implying a stand-down exists.

**A field carrying *more components* than its type defines is not reported, and that is a decision rather than a gap.** Chapter 2 tells a receiving application to ignore components and subcomponents it does not expect, and describes extending a data type as how a version adds to one — so extra trailing components are the ordinary shape of a newer sender talking to an older target, not a defect. See `design.md`.

**`Field-RepetitionCount` (Warning) reports a field repeated more times than its bound allows** — the other half
of the same `RP/#` column. `Field-Repetition` asks whether a field may repeat at all; this asks whether it may
repeat this often. The two cannot both fire, since a bounded field is by definition a repeating one.

HL7 writes the bound as `Y/n`, which the importer read as unbounded until 2026-08-14 — it parsed only a bare
number, capturing one field in v2.5.1 and two in v2.6 while the source carries 35 such cells in each edition.
With the spelling learned, **34 elements state a bound in v2.5.1 and 35 in v2.6**, four of them in segments this
build routinely handles: `OBR-17` and `ORC-14` (callback phone, at most two), `PID-38` and `ERR-6`.

**Empty repetitions are not counted.** A trailing separator states nothing, and counting it would report a field
carrying exactly `max` values as carrying one too many. That guard is invisible to every other fixture and was
found by planting.

**Not exercised by the reference corpus**, which values no bounded field at all — so unlike the length and
repetition rules, this one rests on its conformance cases rather than on the publishers' messages agreeing with
it.

**`Component-Required` (Warning) reports a valued field leaving empty a component its own edition's data type
table marks required.** The third rule over the imported tables and the first to read them one level down: the
Chapter 2A component tables, which nothing consumed before. It reaches **183 of v2.6's 2,466 fields** — 52
components across 35 of its 77 composite types are marked required, 53 under v2.5.1 — and what it catches is a
composite that looks populated and is not: a `PID-3` of `^^^FAC^MR`, naming an assigning authority for an
identifier it never gives.

**The field must be valued**, and the two exclusions that follow from it are the boundary against restating
another rule. An absent field is the presence rules' subject. HL7's explicit null (`""`) asks that a value be
deleted, so the field has said something rather than omitted something, and reporting it would describe the null
as the one thing it is not. **That second exclusion is only observable through a type whose required component is
not the first** — a null occupies component 1, so on `CX` the rule is silent either way — which is why the
conformance suite asserts it through `MSG`, and why it is asserted at all: the first version of that test passed
against code that had never heard of explicit nulls.

**Two further silences need no code, because the tables already state them.** Neither edition publishes a
component table for `varies` — the type governing `OBX-5`, whose shape is whatever `OBX-3` names — and a reserved
position carries no data type at all. Both resolve to no components, so an explicit check would be a branch
nothing could reach. The guarantees are asserted anyway; the mechanism just isn't a special case.

**A field an applied profile governs stands down**, unlike `Field-Repetition`, which had no such seam. The
profile walk descends into components already and reports a missing required one as `Profile-FieldRequired`, so
both firing would name one defect twice — and the profile's usage is the authoritative one for a message claiming
it, so a profile that *relaxes* a component HL7 marks required must win rather than be contradicted. The
stand-down is gathered across every applied profile without choosing between them, the same way the segment-id
rule does it, and it is deliberately conservative: it asks only whether a profile states a typed usage for the
position, not whether the walk would have reached that placement.

**Version-keyed with no fallback, and the disagreement that shows it is the field's type rather than the
component's usage.** `EVN-2` is the composite `TS` under v2.5.1, whose first component is required, and the
primitive `DTM` under v2.6, which has no components at all. The obvious alternative does not exist: `TS.1` is the
only required component the editions differ on — required under v2.5.1, withdrawn under v2.6 — and no field can
reach it, because v2.6 retyped all 180 of v2.5.1's `TS` fields to `DTM`.

**This is what sources MSH-9.3.** `MSG` marks all three components required in both editions, so a two-component
`MSH-9` such as `ADT^A01` is reported. `MSH-MessageStructure` above says nothing about an absent third component
and still does not: its claim is that a structure code *disagrees* with the event, and an absent one disagrees
with nothing. Whether the standard demands it at all is a different claim with a different source, and this is
the rule that reads that source. Expect it on real-world traffic, which omits MSH-9.3 freely — the severity is a
Warning for exactly that reason.

**The walk reaches subcomponents, and stops there because HL7's encoding does.** A component whose own type is
composite is split again on the subcomponent separator and asked the same two questions — is a required part
empty, and does a value have its type's form — so a finding can name `PID.5.1.1` as readily as `PID.5.1`. There
is no fourth separator, so this is completion rather than a depth chosen here. In v2.6, **85 components are
themselves composite**, 12 with a required part below them and 20 with a judged one; `XPN.1` is `FN`, whose
Surname is required, and `XPN.10` is `DR`, whose two parts are `DTM`.

Both rules share that traversal, differing only in which rule id and severity each finding carries. **A
primitive-typed component is never split**, which matters because the separator can legitimately appear inside
one: an `ST` resolves to no definitions, so the walk returns before reading anything rather than judging the
halves against a table that does not exist.

**`Field-DataType` (Error) reports a value that does not have the form of the data type its own edition states
for it.** The fourth rule over the imported tables, reading the `DT` column that sits between the two the length
and repetition rules read. It closes a gap that was narrow and real: `Profile-DataType` asks this question
already, but only where a profile is applied — so against plain v2.6 nothing looked at any value's form except
`MSH-7`. An `OBX-9` of `12O`, a `PID-7` of `19850230`, a `DTM` reading `2024-01-01`: all silent until now.

**Four types are judged, and each silence has its own reason:**

| Types | Why |
|---|---|
| `NM`, `SI` | **Judged**, by the same `Hl7PrimitiveTypes.IsMalformed` the profile rule uses. 254 fields and 48 components in v2.6. |
| `DTM`, `DT` | **Judged**, and by `Hl7Parser.ParseTs` rather than a pattern — so the claim is that the value names a *real instant*, and `19850230` fails on a February that has no thirtieth. 255 date fields in v2.6; under v2.5.1 timestamps are the composite `TS`, so the component path is what reaches them. |
| `TM` | **Judged**, by its own matcher rather than `ParseTs` — which reads a time of `1430` as the **year** 1430, so it would accept nonsense and reject valid times. Ranges are enforced, so `2430` and `1260` fail on shape being insufficient. Reach is one realistically usable field: of v2.6's three, two are Materials Management, and the two `TM` components belong to `VH`, reachable only from `LDP-10`. `TQ1-4` (Explicit Time) is the one an order can carry. |
| `ID`, `IS` | Table-coded, so their values are a vocabulary claim rather than a matter of form. `Field-Code` below makes it, for `ID`. |
| `ST`, `TX`, `FT` | Free text, with no form to have. |
| `varies` | States nothing, so this rule cannot reach it. What `OBX-5` actually holds is named by `OBX-2`, and `OBX-ValueForm` below is the rule that reads it. |

**An Error, unlike its three table-reading neighbours, and the severity follows the kind of claim rather than the
source of it.** Length, repetition and missing components are structural leniencies the world tolerates —
receivers truncate, split and cope — which is why those are Warnings. A receiver handed `12O` where the standard
promises a number does not cope; it fails. That puts this with the two other value-form rules, `Profile-DataType`
and `TS-DataType`, both Errors. The evidence the Error is safe is the same one offered above: all thirteen
publisher reference messages pass, asserted per message.

**Two stand-downs.** `MSH-7` belongs to `TS-DataType`, which makes the same claim and makes it as an Error —
and it is reached by **two different paths**, a bare `DTM` field under v2.6 and component 1 of the composite `TS`
under v2.5.1, so excluding one and not the other looks correct against whichever edition you happen to test.
Both are excluded and the conformance test asserts both. And an element an applied profile states a data type for
belongs to `Profile-DataType`, the profile's definition being the authoritative one for a message claiming it;
that stand-down is shared with `Component-Required`, since a profile typing a field takes over everything inside
it.

**Version-keyed with no fallback**, like everything else reading these tables: `DG1-12` is `NM` under v2.5.1 and
withdrawn *without a data type* under v2.6, so the same message earns an Error against one edition and silence
against the other. A type the table does not state is not a type to judge against.

**`Field-Code` (Error) reports a value an edition's own code table does not define, in a field that edition types
`ID`.** The vocabulary claim the form rule leaves open, and the last of the attribute table's columns to be read.
`Profile-CodeNotInValueSet` asks it already — but only where a profile is applied, and only for the bindings that
profile happens to state, so against plain v2.6 a field bound to an HL7 table could carry anything at all: an
`MSH-15` of `ZZ`, an `ORC-1` of `QQ`, an `OBX-11` of `9`.

**The scope is HL7's own type semantics, not a preference.** `ID` is the data type for a value drawn from an
*HL7-defined* table and `IS` for a *user-defined* one, whose values are the site's to choose and so cannot be
enforced without reporting conformant messages. Only `ID` is judged. The narrowing is doubly held: the import
reads only `HL7 Table` headings, so no user-defined table is carried for an `IS` field to resolve to — pinned by
`Hl7DefinitionsTests.NoCarriedTableIsOneAUserDefinedFieldDrawsOn`, because the rule's own `ID` test cannot be made
to fail while it holds.

**The code sits in a component as often as in the field, and both are judged.** `ID` types a *field* drawn from
an HL7 table, but the two coded composites — `CWE` and `CNE` — bind a table to the field while carrying the code
in **component 1**, and a further set of components are `ID`-typed in their own right (`CWE.3`, the name of the
coding system, is `ID` against Table 0396). All three placements are one requirement and are reported under this
one rule id, the same way `Field-DataType` already spans field and component depth.

**Which vocabulary a composite's code came from is component 3's answer, and the standard states the form.**
v2.6 §2.A.14 defines the name-of-coding-system component as `HL7nnnn` for HL7 table *nnnn*. So component 1 is
judged when component 3 is **empty** — the common case, where the field's own binding speaks — or names *this*
table; a value naming any other vocabulary (LOINC, SNOMED, a local `99zzz` scheme) is drawn from that vocabulary
and the bound table has nothing to say about it. **Component 4 is never judged**: the alternate identifier is by
definition from a different vocabulary, and component 6 names which.

| Edition | `ID` fields binding a table | Covered | `ID` components binding a table | Covered | `CWE`/`CNE` fields binding a table | Covered | Tables carried | Values | Ranges |
|---|---|---|---|---|---|---|---|---|---|
| v2.5.1 | 202 | 196 | 70 | 68 | 65 | 16 | 160 | 3,042 | 5 |
| v2.6 | 206 | 203 | 72 | 65 | 543 | 70 | 158 | 2,463 | 7 |

**A few tables state a range instead of listing values, and are read as the range they state.** HL7 writes
`99zzz or L` for a local coding system, `ISOnnnn`, `HL7nnnn`, `IBTnnnn`, `X12DEnnnn`, `NCPDPnnnnsss` and
`NNxxx` — taken literally these are codes nobody sends, and every sender of the codes they stand for is
reported. Each expansion carries its citation in `app/scripts/lib/hl7-code-tables.mjs`; a range the import has
not been told about **drops its table** rather than being guessed at.

**A row stating several codes is read as each of them.** Table 0301 (Universal ID Type) writes its three local
types on one row, `L,M,N`, so the universal ID type of an `HD` or `EI` permits `L`, `M` and `N`, and not the
row's own text. The IHE PCD profiles read the row the same way: their `HL70301_PCD` value set is HL7's thirteen
codes plus `EUI64` and `EUI-64`. So a universal ID type of `EUI-64` **is reported against the plain standard**,
whose table does not list it, and is not reported under an applied PCD profile, where the field is the
profile's — the same position `OBX-2` of `PL` is in against Table 0125.

**A code that is a symbol is carried where its own table lists it, and nowhere else.** Table 0505 (Cyclic
Entry/Exit Indicator, `TQ2-7`) states exactly `#` and `*`, and Table 0523 (Computation Type, `DLT.3`) states `%`
beside `a`. Each admitted symbol is named per table, with its citation, in `app/scripts/lib/hl7-code-tables.mjs`.
A symbol anywhere else is still a value the import cannot read and still **drops its table**, because HL7 also
uses such characters as typography — `*` marks a footnote.

**What stays uncarried.** v2.6's Table 0550 (Body Parts) has one row, External Jugular, whose code neither
rendering of the standard prints, so the table cannot be carried whole and is not carried; its one placement in
that edition is `RXR-2`. The user-defined tables that also write symbols — `<` and `>` in Table 0078,
`Q<integer>D` in 0335 — are outside this rule by its scope rather than refused: a user-defined table is never
carried, however it reads.

**Table 0396 (Coding System) is read but deliberately not enforced.** It is a registry of the coding systems HL7
knows about, and it ships `99zzz`, `L`, `HL7nnnn` and `ISOnnnn` precisely for the ones it does not — a table
providing an escape hatch for "any local system" is not claiming to be exhaustive. Enforcing it reports senders
using a system newer than the edition in hand, which is not hypothetical: the publishers' own reference messages
carry `EUI-64` and `ISO639`, and IEEE's `MDC` — which IHE PCD *mandates* — was only added to the table in v2.6,
so every conformant PCD message read against v2.5.1 would be reported. The same judgement Table 0399 (Country
Code) already gets by being deferred to ISO 3166. `Profile-CodeNotInValueSet` still speaks wherever a profile
binds a real value set.

**`MSH-9`'s components are owned by other rules and are not judged here.** `MSH-9.3` is
`MSH-MessageStructure`'s subject, answered from `Hl7MessageStructures`, which is deliberately narrower than
Table 0354 and stands down for a structure nobody sourced. `MSH-9.2`'s vocabulary is extended by every profile
defining a trigger event of its own — the publishers' messages carry `R40`, `R45`, `J66` and `Z66`, none of
which HL7 Table 0003 lists and all of which are conformant.

**Silent wherever the standard has not spoken.** A table the import did not read is *not claimed* rather than
empty — the importer refuses a table it cannot read cleanly rather than shipping a partial one, because a partial
table reports codes the standard permits. Table 0399 (Country Code) is the ordinary case: HL7 defines it by
deferring to ISO 3166 rather than listing it, so nothing is carried and nothing is judged. HL7's explicit null and
an absent value say nothing to check, as everywhere.

**A field an applied profile binds belongs to `Profile-CodeNotInValueSet`**, which holds the extended set. Not a
hypothetical: the PCD profiles add `PL` to Table 0125, and two of the publishers' own reference messages send an
`OBX-2` of `PL`.

**Version-keyed with no fallback**, and Table 0125 is the case that makes it concrete: v2.5.1 lists `TS` as an
observation value type and v2.6 replaced it with `DTM`, so each value is conformant in one edition and reportable
in the other.

**An Error**, matching `Profile-CodeNotInValueSet`, which makes the identical claim from a profile's value set
rather than the standard's table. The evidence that is safe is the corpus, asserted per message **against the
plain standard as well as under each message's own profile** — and that second half is the one with teeth. Under a
profile every field the profile binds stands down, which silenced a Table 0119 truncated at a page break until the
base-standard assertion caught it: the publishers' `ORC-1` of `RE` is a code the standard defines and this build
had lost.

**Codes carried in a component rather than a field are not judged.** `CWE` and `CNE` bind a table on 543 more
fields, but which component holds the code — and which of the two coding-system triplets it belongs to — is a
second question the import has no metadata for.

**`OBX-ValueForm` (Error) reports an observation value that does not have the form its own `OBX-2` declares.**
The field no attribute table can answer for: HL7 types `OBX-5` as `varies` precisely because `OBX-2` is what
names the type each value carries, so the type is read from the message rather than looked up. `OBX-5` is
`len 99999` and repeating, and until this rule nothing examined it at all — the one field where clinical values
actually live.

**It applies under an applied profile, which no other base rule does, and the reason is that the profiles defer
rather than claim.** All nine imported IHE profiles type `OBX-5` as `var` — a placeholder with no components,
meaning *whatever `OBX-2` says*. `Profile-DataType` cannot fire on it either, `var` being outside the judged
allow-list by name. Standing down for a deferral would leave the value unjudged by everything, and would do so
on exactly the traffic the rule exists for, since PCD messages are the ones carrying observations. Where a
profile states a **real** type — PCIM's `DEV-51` and `DEV-52` give one `OBX-5` placement `CWE_PCD` — the profile
is genuinely speaking and this rule steps back. The placeholder set is `var` alone, matched case-insensitively,
and it is held to the imported corpus rather than to a guess at what a placeholder might be called: a name no
profile states is a branch no test can reach, so a mistyped one would sit in the set unnoticed and the rule
would go quiet on the profile that brought it. `ObservationValueTypeCensusTests` censuses every imported
profile's `OBX-5` and fails the build on a name that is neither `var` nor a real type, which is the evidence for
widening the set and the moment to do it.

**A composite value type is resolved to its components and each is judged.** `SN` (Structured Numeric) is the
case that earns this: it is an ordinary observation value type — `>^100`, `1^-^5` — and its numbers sit in
components 2 and 4, so a rule stopping at primitives would never look at them. Worth being precise about the
evidence here, because the obvious reading is wrong: **the reference corpus judges 21 values and every one is a
primitive** (`NM` ×20, `DTM` ×1). `CWE` is the second most common value type in it, but all nine `CWE` components
are `ST` or `ID`, so nothing inside one is judged. The composite path is therefore *not* exercised by the
publishers' messages and rests on its own conformance test — which is the reason that test uses `SN` rather than
the `CWE` a corpus-shaped fixture would have reached for. It shares the traversal the base rules use, so it
reaches subcomponents of the declared type on the same terms.

**An Error, matching `Field-DataType`** — the identical claim about the identical kind of value, differing only
in where the type was read from. All thirteen reference messages pass.

**Silent where it cannot know:** a value type naming free text, an absent `OBX-2`, an absent value, and a value
type the target's edition does not define. Whether `OBX-2` names a *valid* value type at all is HL7 Table 0125's
question, and that table's contents are not imported — only the binding is.

**`OBX-ComponentRequired` (Error) reports an observation value leaving empty a component that type marks
required.** `Component-Required`'s claim, reached the way `OBX-ValueForm` reaches form — through `OBX-2`, because
the segment table types `OBX-5` as `varies` and so states nothing about its parts. Reach is an `OBX-2` naming
`CNE`, `CX`, `ED`, `NA` or `CP`; narrow, but `NA` is the numeric array waveforms carry their samples in, so a
sender declaring `NA` and omitting the first sample is caught.

**A separate id from `Component-Required` because the two stand down differently** — the same reason
`OBX-ValueForm` is separate from `Field-DataType`. It shares `OBX-ValueForm`'s deferral exactly: it speaks under
a profile that types `OBX-5` as a placeholder, and steps back where a profile states a real type. One id
answering differently depending on which field it looked at would be unreadable in a findings list.

**An Error where `Component-Required` is a Warning**, and the disagreement is deliberate. That one is a Warning
because a missing component is a structural leniency real traffic tolerates. Here the value *is* the observation,
and its type was declared by the message rather than assumed from a table — a sender that names `NA` and then
omits the first sample has contradicted itself, which is `OBX-ValueForm`'s class of defect and takes its
severity.

**Not exercised by the reference corpus**, and stated because the same trap has now been paid for twice: the
corpus's `OBX-2` values are `NM`, `CWE`, `ST`, `PL`, `DTM` and `RP`, and none of those types requires a
component. A fixture resembling the corpus would pass against a rule that had never been written, so the
conformance test uses `NA` and a second case pins that `CWE` — which requires nothing — stays silent.

**Required-segment expectations** (`MsgType` matched case-insensitively, and reduced to `CODE^EVENT` first —
see below):

| Message type | Required segments | Message structure (MSH-9.3) |
|---|---|---|
| `ACK` | `MSA` | `ACK` |
| `ADT^A01`, `ADT^A04`, `ADT^A08`, `ADT^A13` | `EVN`, `PID`, `PV1` | `ADT_A01` |
| `ADT^A02` | `EVN`, `PID`, `PV1` | `ADT_A02` |
| `ADT^A03` | `EVN`, `PID`, `PV1` | `ADT_A03` |
| `ADT^A11` | `EVN`, `PID`, `PV1` | `ADT_A09` |
| `ADT^A24` | `EVN`, `PID` ×2 | `ADT_A24` |
| `ADT^A28`, `ADT^A31` | `EVN`, `PID`, `PV1` | `ADT_A05` |
| `ADT^A37` | `EVN`, `PID` ×2 | `ADT_A37` |
| `ADT^A40` | `EVN`, `PID`, `MRG` | `ADT_A39` |
| `ADT^A47` | `EVN`, `PID`, `MRG` | `ADT_A30` |
| `ORM^O01` | `PID`, `ORC`, `OBR` | `ORM_O01` |
| `ORU^R01` | `PID`, `OBR`, `OBX` | `ORU_R01` |
| `ORU^R40` | `PID`, `OBR`, `OBX` | `ORU_R40` |
| `MDM^T02` | `PID`, `TXA`, `OBX` | `MDM_T02` |
| `QBP^Q22`, `QBP^Q23` | `QPD`, `RCP` | `QBP_Q21` |
| `ADT^A05` | — | `ADT_A05` |
| `ADT^A12` | — | `ADT_A12` |

A message whose `MsgType` is **not** in this table is not checked for required segments (no false failures on
unknown/unsupported types).

**A segment listed twice is required twice, and counted.** A link (`ADT^A24`) and an unlink (`ADT^A37`) name
"Patient (1) Identification" and "Patient (2) Identification" (v2.5.1 §3.3.24, §3.3.37), so one PID is a
shortfall even though a PID is present. It yields one `Required-Segment` per segment id, saying how many were
required and how many the message carries.

**Structure checking now covers the standard's whole set, not the rows above.** HL7 Table 0354 is imported per
edition — **357 `CODE^EVENT` pairings for v2.6 and 340 for v2.5.1** — so `MSH-MessageStructure` answers for any
type the standard carries, while the table below remains the hand-sourced entries with their citations. Those
answer first; the import is the long tail beneath them, and the two agree wherever both speak, which a test
asserts. Two entries exist only in the hand-sourced map: `ORU^R40`, which is IHE ACM's and appears in no HL7
chapter, and `ACK`, whose Events cell in Table 0354 reads "Varies".

**Version-keyed, and the editions disagree exactly once**: `ADT^A55` is `ADT_A52` under v2.5.1 and `ADT_A54`
under v2.6, out of 325 pairings they share. Worth knowing it is one, because a lookup serving one edition's
table for the other would be right 324 times.

**Three v2.5.1 pairings are absent, and that is the import refusing rather than failing.** The published PDF's
text layer carries letter-for-digit confusions in three rows — `Mo5`, `007`, `022` where `M05`, `O07`, `O22` are
meant — and v2.6 gives one trigger event two structures (`RPI^I04`). Each is dropped and named in the provenance
file instead of being repaired, on the same principle the rest of the import follows: a corrected conformance
fact that nobody reviewed is worse than an absent one.

**The last six carry a structure and no required segments, and the dash is deliberate.** `MSH-MessageStructure`
reads the structure map directly, while the required-segment rule and the Generator's offering both derive from
the required-segment map — so sourcing a trigger event's structure widens MSH-9.3 checking without claiming what
segments it must carry and without the Generator offering to synthesise it. Those two are separate claims
needing separate sourcing; this is the cheap half, and it is what makes adding an everyday event tractable.

They complete the ordinary admit / transfer / discharge / pre-admit / cancel set: until they were sourced, an
`ADT^A03` declaring `ADT_A01` passed unexamined, because a type absent from the map is not structure-checked at
all. Each was read in two places that agree — HL7 Table 0354 in Chapter 2, laid out *structure → the events it
carries*, and the qualified form heading the trigger's own abstract message syntax in Chapter 3 — and checked
in both editions. **`ADT^A13` → `ADT_A01` is not a typo**: cancelling a discharge returns the patient to the
admitted state, so it carries the admit structure, the same many-to-one shape `A04` and `A08` already have.

**The structure column is a separate claim from the segment column, and one message type can have either without
the other.** It cannot be derived from the key, which the table shows three times over: `A01`/`A04`/`A08` share
`ADT_A01`, `A28`/`A31` share `ADT_A05`, and `Q22`/`Q23` share `QBP_Q21`. A rule spelling the key with an
underscore would reject the conformant `ADT^A04^ADT_A01` and accept the wrong `ADT^A04^ADT_A04` — the inverse of
a check.

**Every known type now carries a structure, but the *unsourced* state remains available and meaningful.** Five of
these entries were absent until the full v2.5.1 standard was obtained: the free mirror supplying the others
truncates before §3.3.28, and the two queries are defined in Chapter 3 (§3.3.57, §3.3.58) rather than Chapter 5,
which only summarises them. A type added in future whose structure cannot be read is left out of the column and
simply not structure-checked — **an invented structure code would fail conformant messages, which is worse than
not checking.** `MessageStructureLookupTests` records that nothing is in that state today, so a new omission is a
deliberate edit rather than a silent gap.

`MSH-MessageStructure` (Error) reports a present MSH-9.3 that names a structure other than the one in this table.
Two silences are deliberate: an **absent** third component is not reported, because whether v2.5.1 makes it
mandatory has not been sourced; and the rule **stands down wherever an applied profile pins MSH-9**, which states
the whole field, so one defect is never two findings.

**`MsgType` is reduced to `CODE^EVENT` before lookup, using the message's own component separator**, and the
fallback then tries the message code alone. Both steps carry their weight: the fully qualified `ADT^A01^ADT_A01`
matched nothing before the first, so the *more conformant* message went unchecked, and `ACK^R01^ACK` — the form
§4.2 has the Receiver emit — needs the second. A message declaring non-standard encoding characters in `MSH-2` is
reduced with those, never with a literal `^`.

`ACK` is in the table because an acknowledgement is a message like any other, so it is checked wherever messages
are checked — an ACK arriving at the Receiver, one read back by the Simulator (§4.3), or one imported into the
source library. `ACK` is nonetheless **not generatable**: `Hl7MessageStructures` publishes `KnownTypes`
(structure-checkable) and `GeneratableTypes` (synthesisable from a `GenerationSpec` alone) as different sets, and
`ACK` is in the first only. Its `MSA-1` reports an outcome and `MSA-2` names another message, so a generated one
would carry invented correlation or none at all (§8.1).

**Known limitations (intentional simplifications, candidates for future rules):**
- `Required-Segment` (the hand-maintained table above) approximates ordering by **presence** only. Where an
  imported profile applies, its structure supersedes this, order *is* resolved, and a segment out of place is an
  Error (`Profile-SegmentOrder`). **Under no applied profile there is still no ordering check at all.**
  Extending the hand-maintained table to check order itself is **not** the way to close that gap: a
  segment name can occupy several positions (OBX resolves to three definitions in DEC's `ORU^R01`, at patient and
  observation level), so ordering derived from a flat list would reject conformant messages. Order needs the
  structure tree, which is what an imported profile carries.
- Field-length and TS-datatype checks cover only `MSH-10` / `MSH-7` respectively, not the full version tables.
- Datatype enforcement under an applied profile covers the **form** of `NM` and `SI` (above) and the date types
  through the profiles' own format constraints. The remaining types have no form to check, so what is missing is
  not a per-type gap but the **base target**: with no profile applied nothing states an element's type, and the
  per-field tables for both editions are now imported (§ Design), so what remains for those rules is rule-writing.
- Profile **cardinality** is not checked, and under a repeating group it is **not checkable** — for nested groups
  as well as segments. HL7 v2's encoding carries no group-instance markers, so a second `PID` inside
  `PATIENT_RESULT(1..*)` reads as the start of the next instance rather than as a duplicate within the current
  one: the over-count *is* the boundary, and no violation exists to report. Where no ancestor repeats a violation
  would be observable, but in the profiles embedded here that set is `MSH` (unique by parsing), `SFT` and `DSC`
  (`max 0`, already `Profile-SegmentNotSupported`) and `UAC` — every bounded *group* (`PATIENT`, `VISIT`,
  `LOCATION`, all `0..1`) sits inside a repeating one. This is a decision, recorded in `design.md` §3, not an
  outstanding gap.
- A segment that fits nowhere is reported as a **verdict** only where the profile places that segment elsewhere
  (`Profile-SegmentOrder`). Where the structure never names it, or names it only as unsupported, the finding
  stays a diagnostic naming where resolution stopped. Either way the message falls back to position-independent
  checking, so the surrounding report is shorter than a placed message's.
- **Ordering is reported soundly, not exhaustively.** A transposition that a repeating group can absorb is not
  reported, because under HL7 v2's encoding it is indistinguishable from the next group instance — the same
  property that makes cardinality uncheckable, above.
- The profiles' value set bindings and constraint files **are** consumed, at segment and data type scope alike —
  two bullets here said otherwise for longer than it was true, which is why the descent below a field went
  unexamined until a rule needed it. What is genuinely unread is narrower: a binding naming a subcomponent other
  than the first, since every one the profiles state names the first.

---

## 4. ACK semantics

### 4.1 Reading ACKs — `AckParser` (egress / sender side)
- Input is the response bytes; UTF-8 decoded and trimmed of `\r \n` and spaces.
- The first `MSA` segment's `MSA-1` is mapped (case-insensitive via `ToUpperInvariant`):

  | `MSA-1` value | Result (`AckCode`) |
  |---|---|
  | `AA`, `CA` | `AA` (accept) |
  | `AE`, `CE` | `AE` (error) |
  | `AR`, `CR` | `AR` (reject) |
  | anything else | `NoAck` |

- Empty/null response, no parseable `MSA`, or any parse exception → **`NoAck`** (never throws).

`AckParser` answers only *"was it acknowledged"*. Whether the acknowledgement was any good is §4.3.

### 4.2 Building ACKs — `AckBuilder` (ingress / receiver side)
Given an inbound `ParsedMessage` and a chosen `AckCode`, emits a minimal 2-segment ACK:
- **Routing is swapped** so the ACK returns to the originator: inbound `MSH-3/4` (sending app/facility) become the
  ACK's receiving app/facility, and inbound `MSH-5/6` become the ACK's sending app/facility.
- `MSH-7` = current UTC `yyyyMMddHHmmss`. `MSH-10` = new 16-char id (`Guid.N`[..16]).
  `MSH-11` (processing id) and `MSH-12` (version) echo the inbound values, defaulting to `P` / `2.5`.
  `MSH-2` echoes inbound encoding chars (default `^~\&`).
- `MSH-9` = **`ACK^<trigger>^ACK`**, naming the event being answered — the trigger is the inbound `MSH-9`'s second
  component, so an acknowledgement of `ORU^R01^ORU_R01` is `ACK^R01^ACK`. A bare `ACK` is emitted only when the
  inbound message type carries no trigger component.
- **`MSA-1` depends on the acknowledgement class the sender asked for**, which HL7 v2 signals through `MSH-15`:

  | Inbound `MSH-15` | Mode | `MSA-1` for AA / AE / AR |
  |---|---|---|
  | `AL`, `ER`, `SU` | Enhanced — an **accept** (commit) acknowledgement was requested | `CA` / `CE` / `CR` |
  | absent, or `NE` | Original — no accept acknowledgement requested | `AA` / `AE` / `AR` |

  IHE PCD uses the first: PCD-01 values `MSH-15` `AL` and `MSH-16` `NE`, and the profile's reference
  acknowledgement answers with `CA`. Original-mode peers see the application codes exactly as before.
- **`MSH-15` / `MSH-16` are emitted as `NE` / `NE` in enhanced mode** — an acknowledgement does not itself request
  acknowledging — and are omitted in original mode.
- **`MSA-2` echoes the inbound `MSH-10`** (the control id being acknowledged).
- Output is `MSH…\rMSA…\r`, UTF-8, framed by the codec on the way out (see §5).

Round-trip guarantee: `AckParser.Parse(AckBuilder.Build(msg, code))` yields `code`, in either mode — the parser
aliases the commit codes onto the same outcomes (§4.1).

**Whether to acknowledge at all** — `AckBuilder.ShouldAcknowledge(inbound)`, consulted by the receiver before it
builds anything. The receiver stays silent **only when the sender requested no acknowledgement of any kind**: the
accept type `MSH-15` = `NE` (never) **and** the application type `MSH-16` = `NE` or absent. Any request for either
an accept (`MSH-15` `AL`/`ER`/`SU`) or an application (`MSH-16` `AL`/`ER`/`SU`) acknowledgement is still answered,
and original mode (no `MSH-15`) answers as before — because per HL7 v2 §2.9.3 original mode is equivalent to the
enhanced `NE`/`AL` pair (no accept ack, but an application ack). Suppression skips only the wire ACK: the message
is still parsed, validated, captured and shown, with its **ACK-sent flag false**. On MLLP/Raw/UDP the receiver
sends nothing, so a sender that (contrary to its own request) waits reads `NoAck` after `AckTimeoutMs`; over HTTP
the response body is empty, which the sender likewise reads as `NoAck`.
- **Still unconditional, a follow-on:** the conditional accept/application types `ER` (only on error) and `SU`
  (only on success) are treated as "acknowledgement requested" and answered regardless of outcome — honoring the
  *condition* needs the accept/reject decision plumbed into the choice, which this increment does not do.

### 4.3 Checking the ACK received — `Hl7Validator` + `AckInspector` (egress / sender side)
A Simulator stream created with **`validateAcks`** (the default) checks every acknowledgement it reads back. Two
independent questions, answered by two different things:

| Question | Answered by | Rule id on failure |
|---|---|---|
| Is it a well-formed acknowledgement? | `Hl7Validator`, against the `ACK` structure in §3 | `Required-Segment` (`MSA`), plus any base rule |
| Is it acknowledging *this* message? | `AckInspector.Correlate` | `ACK-ControlIdMismatch` |

- **Correlation compares `MSA-2` against the `MSH-10` the send actually carried**, ordinally — the source's own on
  a verbatim stream, and the fresh identifier written into that send on a stream issuing them (§6.4). §4.2 is the
  writing side of the same rule; this is the reading side. It cannot live in `Hl7Validator`, whose contract is `Validate(ParsedMessage)`
  — one message in isolation — while correlation needs two.
- An acknowledgement with **no `MSA` at all** yields the structural finding only. `AckInspector` deliberately stays
  silent there rather than also reporting a correlation failure: one defect, one finding.
- A response that **cannot be parsed** is reported through the existing `MSH-Required` rule, not a rule of its own.
- **Silence is not a finding.** Whether an unacknowledged send is a defect depends on what the sender asked for in
  `MSH-15`/`MSH-16` (§4.2), and `AckCode.NoAck` (§4.1) already reports it.
- Findings are per **send**, not per message: the same message replayed twice can be acknowledged correctly once
  and wrongly the next time.
- The check is per-stream and costs a parse plus a validation pass per message, which is why it can be switched
  off — mirroring the Receiver's `validateOnReceive` (§4.2) on the other direction.
- **The acknowledgement's bytes reach the sender identically in-process and out-of-process.** `SendResult` carries
  them through Core as opaque bytes (Core is protocol-agnostic and never parses them), and the worker relays them
  base64-encoded on its `sent` event, so a stream dispatched to a worker by §6's threshold is checked the same way.

---

## 5. Transport framing & ACK delivery (codecs)

All codecs implement `IHl7Codec` over a Core `ITransportChannel` and handle both directions:
egress `SendAsync(channel, payload)` → `SendResult{Code, ResponseBytes}`, and
ingress `ReceiveLoopAsync(channel, onMessage)` where `onMessage` returns the ACK bytes to send back
(or `null` to suppress the ACK). Pick a codec with `Hl7Codecs.For(transportOptions)`.

**A peer's close ends one connection, and who notices it depends on the direction.** Ingress `ReceiveLoopAsync`
returns normally when the peer closes. A listener goes on accepting other peers; a Client-role Receiver, whose
dial was its only connection, goes to Error with `PeerClosed` (with `remote`) and gives up the endpoint, so a
start dials again. Over TCP, egress reads the close where it waits for the acknowledgement and fails the send
with the same `PeerClosed` (§5.1, §5.2), so the stream goes to Error rather than counting a message as sent to a
peer that is gone. A sender reads the socket only while it waits for an ACK, so a close during a gap between
messages, or while the stream is paused, is found at the next send.

### 5.1 MLLP (`MllpCodec`) — TCP, stream-framed
- **Framing:** start block `0x0B`, payload, end block `0x1C 0x0D`.
- **Ingress reassembly:** `MllpFrameReader` reads the stream a byte at a time across reads, so a message split
  across multiple TCP segments is reassembled, multiple frames in one read are each delivered, and every byte is
  examined once however the stream is chunked. **Bytes outside a frame are discarded as they arrive** — noise from
  a peer that never sends a start block costs nothing to hold. A lone `0x1C` inside a payload is payload; only the
  pair ends a frame.
- **A start block inside an open frame starts a new frame.** `0x0B` cannot occur in HL7 content, so meeting one
  means the frame before it was cut off; the fragment is discarded rather than delivered glued to the front of the
  next message, where it would be parsed, acknowledged and captured as something the sender never sent.
- **A frame is bounded at 16 MiB of payload** (`MllpCodec.MaxFrameBytes`), room for an encapsulated document or
  a long waveform. A payload that passes it without an end block throws `InvalidDataException`, which ends the
  connection — in the Server role that peer is dropped, in the Client role the Receiver goes to Error with the
  reason. On egress an oversized reply reads as `NoAck`.
- **Egress ACK:** after sending, reads until one complete frame arrives → `AckParser`. **Peer close (0 bytes),
  before the reply or part-way through it → the send fails with `PeerClosed`**, never `NoAck`: the message may
  never have been read. **ACK read timeout = `AckTimeoutMs`, default 10 000 ms** → `NoAck`.
- ACKs are themselves MLLP-framed on the way back.

### 5.2 Raw (`RawCodec`) — TCP, unframed
- Sends payload bytes verbatim (no framing).
- Egress treats the **next inbound chunk** as the ACK; ingress treats **each inbound chunk** as one message.
  This relies on the peer's write boundaries and is a best-effort convenience for systems that don't frame —
  not reliable for messages that span TCP segments. ACK timeout = `AckTimeoutMs`, default 10 000 ms → `NoAck`.
  Peer close (0 bytes) before the reply → the send fails with `PeerClosed`, as over MLLP.

### 5.3 Datagram (`DatagramCodec`) — UDP
- **One datagram = one message** (no stream framing).
- **Egress ACK is best-effort:** waits up to `AckTimeoutMs` (**default 500 ms**) for a reply datagram; no reply
  (timeout or 0 bytes) → `NoAck`. UDP gives no delivery guarantee, and has no connection to close, so a
  zero-byte read is not `PeerClosed` here.
- **Ingress** replies with an ACK datagram only when `SendAcks` (default **true**) and `onMessage` returned bytes.

### 5.4 HTTP (`HttpCodec`)
- **The message is the request body; the ACK is the response body.** The Core HTTP channel maps egress
  `Send → POST` and the following `Receive → response body`; ingress maps `request body → Receive` and
  `Send → response body`, one request per channel.
- Empty response body → `NoAck`; otherwise `AckParser` reads the body.
- **HTTP status codes are NOT mapped to ack codes.** The ACK is determined solely by the HL7 `MSA` in the response
  body. (This corrects the earlier design sketch that proposed `2xx≈AA`; the implementation is body-only.)
- **A body is read whole, however many reads it spans.** The channel hands a body over in as many reads as it
  takes and then reports 0, and the codec reads until 0, so a request body or an acknowledgement larger than any
  one read is delivered intact in both directions rather than cut at the first buffer's worth.
- **A body is bounded at 16 MiB** (`TransportLimits.MaxMessageBytes`), the same bound as an MLLP frame (§5.1) and
  held in one place. The HTTP channel enforces it with its framework's own limit, because it knows where a body
  ends where a TCP stream does not, so the codec carries no count of its own. A body past the bound is refused by
  name (`MessageTooLarge`, with `maxBytes`) and never truncated:

  | Role | A body over the bound |
  |---|---|
  | Server (Receiver ingress) | The peer gets **413**. Nothing is parsed, acknowledged or captured, and the receiver keeps listening, as an MLLP peer is dropped without ending the listener. |
  | Client (Simulator reading the ACK) | `SendAsync` throws `MessageTooLarge`, so the stream goes to Error with the named reason on its descriptor. This is louder than MLLP egress, where an oversized reply reads as `NoAck`. |
  | Sender that receives a 413 | `NoAck`: the response body is empty, and status codes stay unmapped. |

### 5.5 Listener binding (Server role)

**A Server-role endpoint binds where `TransportOptions.Host` says, and the answer is the same for all three
transports.** `Host` is read in both roles: a Client dials it, a listener binds it.

| `Host` | Where it binds |
|---|---|
| empty, or `localhost` | **Loopback** — reachable from this machine and nowhere else. The default when nobody chose |
| `+` or `*` | Every interface, both address families |
| an IP address | That address, in either family (`0.0.0.0` and `::` therefore mean every interface too) |
| anything else | **Refused.** `ListenAsync` throws and `ListeningPort` faults |

**Loopback is the default, so a receiver is not reachable from the network until someone says so.** A device on
the LAN needs `+`, or the address of the interface it should reach.

**A host that is neither a wildcard, `localhost`, nor a parseable address is refused rather than approximated.**
A name is not resolved: a listener binds a local interface, and quietly binding loopback when the configuration
said `192.168.1.500` produces a receiver that looks healthy and that no device can reach.

**Disposing a listener leaves nothing bound, in either order, on all three transports.** A listener bound before
the endpoint is disposed is stopped by that disposal; a `ListenAsync` that binds *after* one — or during one,
which is the same window seen from the other side — throws `ObjectDisposedException` and stops the socket it had
just opened. So a stop that overlaps a start cannot strand a port: whichever call loses the race closes what it
holds. **Disposal alone is sufficient** — cancelling the token as well is how a caller ends a listener promptly,
not what makes it let go of the port.

**A loopback listener answers on both `127.0.0.1` and `::1`.** Not cosmetic: a client asking for `localhost`
resolves `::1` first on Windows and waits for that connection to fail before trying IPv4 — a stall on **every
connection** to an IPv4-only listener, where dialling the address directly has none. TCP binds a second socket to reach
both; HTTP gets the same from Kestrel's `ListenLocalhost`. **Two carve-outs**, neither affecting reach: HTTP on
an assigned port (`Port = 0`) binds IPv4 loopback alone, since two sockets asking the OS to choose get two
different numbers and only one can be reported; and UDP binds IPv4 loopback alone, which costs nothing because a
UDP client resolves `localhost` to the IPv4 address.

### 5.6 Peer certificates (TLS, TCP and HTTP)

**Encryption is TLS on TCP and HTTPS on HTTP, and nothing else.** UDP is never encrypted: a UDP endpoint configured
with `Encrypted` refuses to dial or bind, and the stream or receiver fails its start named `EncryptionUnsupported`
(with `protocol`), rather than sending plaintext under a descriptor reporting encryption. The shared transport form
offers no encryption for UDP. `TransportFactoryTests` pins the refusal in both roles.

**Each end can pin the other's certificate by thumbprint, and a pin admits that certificate alone.** One comparison
serves all four checks (`Net/ThumbprintPin.cs`): a thumbprint is hex and compared without case, and the spaces a
certificate viewer puts between octets are dropped.

| Role | Option | Admits |
|---|---|---|
| Client | `ValidateServerCertificate` on (the default), no pin | A server whose certificate chains to a trusted root |
| Client | `ExpectedServerThumbprint` | That certificate only, whatever its chain |
| Client | `ValidateServerCertificate` off | Any server — for development against self-signed certificates |
| Server | `RequireClientCert` off (the default) | Any client; none is asked for a certificate |
| Server | `RequireClientCert`, no pin | **Any client presenting a certificate** — presence, not identity |
| Server | `RequireClientCert` and `ExpectedClientThumbprint` | The client presenting that certificate only |

**Requiring a client certificate without a pin is a handshake requirement, not authentication**: any self-signed
certificate satisfies it, and the form says so in its unpinned option. The chain is not walked on the server side,
because HL7 peers commonly present self-signed or privately issued certificates that no chain would admit — the pin
is what says whose certificate it is. A pin set without `RequireClientCert` is ignored, since a listener that asks for
no certificate has none to compare. `TransportTests` pins every server row on both transports, including a valid
certificate of the wrong identity being refused.

---

## 6. Timing fidelity (Simulator)

### 6.1 Schedule construction (`Hl7ScheduleBuilder`)
Produces a frozen `SendSchedule` (`SendSlot[]` with `OffsetMs` + ready-to-send bytes). **Speed multiplier and
gap-capping are baked into the offsets**; the executor performs no runtime timing math beyond drift correction.
`SpeedMultiplier ≤ 0` is treated as `1.0`.

- **Timestamp-delta mode** (≥ 2 messages): `offset[i] = round( Σ gap / speed )`, where each `gap` is
  `StartTime[i] − StartTime[i-1]` (negative gaps clamped to 0). Preserves real (including aperiodic) cadence.
  - **`Gap-Capped`** (Warning): when `GapCapMs` is set and a raw gap exceeds it, the gap is clamped to the cap and
    counted in `CappedGapCount`.
  - **Loop wrap gap** = last message's `Duration` (also subject to the cap). If the last message has no
    `Duration`, wrap gap = 0 and **`WrapGap-Unknown`** (Warning) is emitted.
- **Fixed-rate mode:** `offset[i] = i × round(1000 / Hz / speed)`; source timing intentionally discarded.
  Missing/zero `FixedRateHz` → **`FixedRate-NoRate`** (Error).
- **Single message:** timestamp-delta is undefined → **`SingleMessage-Delta`** (Error). Requires `FixedRateHz`;
  if absent → **`SingleMessage-NoFrequency`** (Error). With a frequency, the one message repeats every
  `round(1000 / Hz / speed)` ms.
- A schedule with any **Error**-severity `TimingWarning` (`SendSchedule.HasBlockingWarnings`) must **block Start**
  in the UI/API; Warnings are informational.

### 6.2 Execution (`ScheduleExecutor`)
- **Where the epoch comes from depends on role.** A Client-role stream takes it when Start is issued, which is
  what lets Start All hold every client on one timeline. A **Server-role** stream takes it when a peer connects,
  because it has no channel until then — carrying the start-time epoch across that wait would make every slot
  inside the gap due at once, replaying it as a burst rather than as recorded.
- Each slot fires at absolute time `epoch + cycleBase + offset`, drift-corrected against `Stopwatch`/wall clock
  every wait iteration. Long waits use chunked `Task.Delay` (≤ 50 ms slices, leaving ~8 ms); the final
  **sub-16 ms** approach uses `Thread.SpinWait` to tighten jitter.
- **While a schedule runs, the process holds the system timer at 1 ms resolution** (`TimerResolution`:
  `timeBeginPeriod(1)` on Windows, released when the last running schedule in the process ends; a no-op
  elsewhere). Without it a `Task.Delay` on Windows ends on the next 15.6 ms tick, which can be past the slot the
  ~8 ms margin was meant to stop short of — lateness no spin afterwards can recover.
- **Pause/resume shifts the whole timeline by the paused duration — no slots are skipped.** The pause gate is
  checked *inside* the wait loop, so a pause mid-wait holds the pending send.
- **Looping:** `LoopCount = 0` is infinite; otherwise loops 1..N, each adding `loop × CycleDurationMs` to offsets.
- A `Sent` notification (metadata only: source index, loop number, UTC sent time, byte length as sent, ack code,
  and the identifier written into the send when its slot carries one — §6.4) is emitted per send; full content is
  fetched on demand. Worker-hosted streams emit identical events.

### 6.3 Guarantee
- **Target jitter < 5 ms** for inter-message gaps **≥ 20 ms**, measured at the send call (not the wire). Below that
  gap, or under host scheduling pressure, jitter may exceed 5 ms — this is a soft target, not a hard real-time
  guarantee. Measured 2026-10-01 with the soak harness (`design.md`, *Soak harness*): p50 0.05 ms and p99 1.1 ms at
  50 Hz on the worker path, with single outliers to ~80 ms — which is why it stays a target rather than a bound.
- **Worker dispatch:** streams whose `SendSchedule.MinIntervalMs < WorkerThresholdMs` (**default 200 ms**) run in a
  `Hl7.Worker` subprocess for timer isolation; others run in-process. `MinIntervalMs` is the smallest interval
  between consecutive sends in a cycle, including the loop wrap gap.

### 6.4 Control IDs on replay
Chosen per stream when it is created (`freshControlIds`, the "New control ID (MSH-10) on every send" checkbox).

- **Verbatim — the default.** Every send, on every loop, carries the message exactly as the stream holds it:
  the source's `MSH-10` and `MSH-7`, after the stream's substitutions and nothing else. A single-message stream
  therefore sends one control ID over and over, and a receiver that discards a control ID it has already seen keeps
  the first send and drops the rest.
- **Fresh control IDs.** Every send, on every loop, carries a new `MSH-10`:
  `<run id>-<send number>`, e.g. `7K2QXA-1`, `7K2QXA-2`. The **run id** is six random upper-case base-36 characters
  drawn each time the stream starts, so a restarted stream — or two streams released together by Start All —
  does not repeat another run's IDs; the **send number** counts every send of the run from 1, across loops.
  The ID is ASCII letters, digits and one hyphen, and at most **20 characters** for any run under 10¹³ sends — the length v2.5.1 gives `MSH-10`
  (v2.6 gives 199), so it fits either target.
  - **Only `MSH-10` changes.** `MSH-7` stays as recorded, because timestamp-delta timing (§6.1) is read from it; every
    other byte is the verbatim message's.
  - A message whose MSH stops before `MSH-10` is given the field. A **substitution on `MSH-10` is overridden** — the
    fresh ID is written over whatever the source or the substitution left there.
  - A message not beginning with `MSH`, or declaring a field separator outside ASCII, is sent verbatim; its `Sent`
    notification then carries no identifier and correlation reads its own `MSH-10`.
  - The ID is written into the frozen bytes before the executor waits for the slot, so it adds nothing to the timed
    approach of §6.2. In-process and worker-hosted streams write and report it identically.
  - Correlation (§4.3), the live feed's control-ID column, and the message opened from a feed row all use the ID the
    send carried.
- **Loops** default to `0`, infinite, in either mode.

---

## 7. Analysis (`Hl7.Analyzer`)

Operates offline over a parsed message set; read-only and synchronous.

### 7.1 Device grouping (`DeviceTracker`)
- **Device key = `MSH-3 | MSH-4`** (sending application + facility); optionally `+ PV1-3` when
  `IncludeLocationInDeviceKey` is set. Missing fields contribute empty strings.
- Within a device, messages are ordered by `StartTime`. Device order in the result is first-seen order.

### 7.2 Gap statistics (`GapAnalyzer`)
- Computed over consecutive `StartTime` deltas per device. < 2 messages → empty report.
- Reports min, max, mean, median, **p95, p99** (linear interpolation between ranks), and population std-dev.
- **Outlier flagging:** a gap is an outlier when `stdDev > 0 && gap > mean + K·stdDev`
  (**`OutlierStdDevK` default 3.0**), or, failing that, when `AbsoluteOutlierMs` is set and `gap` exceeds it.
  An outlier's `AfterDevicePosition` indexes **this device's** ordered messages, not the source: the message the
  gap followed is `DeviceTimeline.MessageIndices[AfterDevicePosition]`.
- **Suspected missing:** for a roughly-periodic device, a gap ≈ k× the modal interval (k ≥ 2, within 15%) implies
  `k−1` dropped messages. Modal interval is the most common gap bucketed to the nearest 10 ms, and is **reported**
  as `ModalIntervalMs` — the count is computed against it, so a device that is not periodic gets a number measured
  against an interval that means nothing, and a consumer that cannot see the interval cannot tell the two apart.
- **An empty report is ambiguous by construction.** Fewer than two messages yields all zeros — and so does a
  device whose messages share a timestamp, every gap genuinely being 0 ms. Both are correct; they are not
  distinguishable from the report, so "no data" must be decided from the device's message count.

### 7.3 Compliance rollup (`ComplianceReporter`)
- Runs `Hl7Validator` over every message. A message **fails** iff it has ≥ 1 `Error`-severity violation
  (Warnings alone still pass).
- **The target is the one the caller asked for** — `AnalysisOptions.Standard`, threaded to
  `ComplianceReporter.Report`, which constructs its validator per call. Unset means the default target of §3.
  Correction to earlier behaviour: analysis previously had no way to be given a target and always measured
  against the default v2.6 + ITI profile, so a DEC set's counts were computed against the wrong profile with
  nothing said. Every §3 rule therefore applies here exactly as it does to a direct validation of the same set —
  the two are the same computation, and the Validator UI issues both against one target for that reason.
- Aggregates: total pass/fail; pass/fail **per message type** (empty type → `(unknown)`); violation counts
  **per rule id**; and the set of **non-compliant device keys** (devices that emitted ≥ 1 failing message).

---

## 8. Generation (`Hl7.Generator`)

The generator is the **inverse of validation**: whatever §3 requires, it emits. That relationship — not the
generator's internals — is what these rules pin.

### 8.1 The message-structure map (`Hl7MessageStructures`)
- The required-segment matrix (§3, `Required-Segment`) lives in **one place in `Hl7.Core`** and is read by
  **both** `Hl7Validator` and `Hl7MessageGenerator`. A second copy would drift, and the generator emitting
  something the validator rejects is precisely the failure this design forecloses.
- **`KnownTypes` and `GeneratableTypes` are different sets.** Being *structure-checkable* and being
  *synthesisable from a spec alone* are different properties; `ACK` has the first and not the second (§3), and
  conflating them meant teaching the validator about acknowledgements silently told the generator to emit them.
- **A structure-map entry is offered only to the profiles it was written for, among those claiming its type.**
  The map is keyed by message type and names segments. `ORU^R01`'s — PID, OBR, OBX — is DEC's and IDCO's, which
  agree on the segments and differ in what the order and observation say; that content is the generator's, per
  transaction (§8.2). **PCIM also publishes `ORU^R01` and is not offered it**: its observation group requires two
  PRT beside every OBX, a different segment shape. The withholding is scoped to that conflict rather than to "the
  modelled profile must be applied": most targets apply no profile claiming these types at all, and are entitled
  to the generic shape.
- **Two PCD transactions have entries of their own.** IPEC's [PCD-10] pump event, `ORU^R42`, is PID, OBR, OBX
  under the structure its profile pins MSH-9.3 to, `ORU_R01`. PIV's [PCD-03] order, `RGV^O15`, is PID, ORC, RXG,
  RXR: ORC, RXG and RXR are required under a chain of required groups in PIV's structure, and **PID is a choice,
  as `ORU^R40`'s are** — PIV leaves the patient group optional, and an order for a pump that names no patient
  verifies nothing. Both are therefore checked by the required-segment rule (§3) under every target, which is
  deliberate: the publishers' reference messages for both carry every segment the entries name. PIV's response,
  `RRG^O16`, stays validate-only — it answers an order, so there is nothing to synthesize it from.
- **`GeneratableTypesFor(standard)` narrows that set to one conformance target.** A profile states its
  transactions in `IheProfileInfo.MessageTypes` — the **same** values the validator pins MSH-9 to (§3) — so the
  types offered and the types accepted are one fact with one home. The narrowing is **per message type, not per
  profile**: ACM defines `ORU^R40` and `ORA^R41` and offers only the first, because only the first has a known
  structure. Two outcomes are empty on purpose: a profile **defined over another HL7 version** admits nothing,
  and a profile none of whose transactions have a known structure admits nothing.
  `ORA^R41` has no structure entry because it waits on a published [PCD-05] conformance profile.
  **Hand-sourcing it from DEV TF-2 is the reachable alternative and is wrong**: the PDF does not carry the
  nested-group layout cleanly, which is why the other PCD transactions are imported rather than transcribed. A
  publication shows first in the NIST DEV/PCD tool's build identifiers, which on 2026-09-22 read Application
  Version 1.1.2, Application Date 2025-09-29, Resource Bundle 1.0.0, Tool Scope DEV/PCD Cycle 2025, with only
  `ORU^R40^ORU_R40` and `ACK^R40^ACK` listed under ACM. While all four are unchanged, nothing can have been
  added.
- **The map is a superset of its profiles, deliberately.** An imported profile's required-segment set is a
  conservative *floor* — only segments required where every enclosing group is itself required — so DEC's is
  `{MSH, OBR}` and ACM's is `{MSH}` alone. Generating from that floor would emit a PCD-01 with no patient and no
  observation, and an alert with no observation. The map states what makes a message **worth sending**; a test
  pins that it never requires *less* than a profile does, and MSH-9's qualified form (`ORU^R01^ORU_R01`,
  `ORU^R40^ORU_R40`) and MSH-21's profile identifier both come from the catalogue rather than from per-profile
  branches in the generator.
- **A Report Alert is not checked for its alert.** DEV TF-2 carries an ACM alert's identity, source, phase,
  state and priority as observations of their own, and no rule here requires any of them — so an `ORU^R40`
  whose only observation is a physiological reading validates clean. The generator's default ACM message is
  exactly that: OBR-4 names `MDC_EVT_ALARM` and the one observation is DEC's pulse rate. The map guarantees an
  observation, not an alert; a caller wanting one adds its observations as further `OBX` instances valued by
  path. Whether the validator should require them is an open conformance question, not a ruling.
- **A message about a person still carries a visit segment, and says it describes none.** `ADT^A28` and
  `ADT^A31` are carried by `ADT_A05`, whose PV1 is required in v2.5.1 and v2.6 alike (§3.3.28, §3.3.31), and the
  map may not require less than a profile they are judged against either: PIX [ITI-10] and PAM [ITI-30] both
  require it. The generated segment is PAM's pseudo-PV1, `PV1||N` — ITI TF-2 §3.30.5.4, "The only field
  populated is PV1-2 'Patient Class' values 'N' (Not Applicable)" — with PID-1 unvalued; [ITI-10] marks PID-1,
  PV1-1, PV1-3 and PV1-44 not supported, and base HL7 leaves all of it optional, so one shape is conformant under
  every target.
- **The event segment leaves the trigger to MSH-9 and says when the event occurred.** Every generated EVN is
  `EVN||<recorded>||||<occurred>`, both the same instant: `EVN-1` is deprecated by HL7 v2.5 and not supported by
  PAM, and `EVN-6` is required by PAM [ITI-31] in an admission or registration. Both are optional in base HL7 and
  in PIX, so the one shape holds everywhere.
- **A generated message names its structure in MSH-9.3 wherever one is sourced**, from the same map the validator
  checks against (§3) — so `ADT^A01` generates as `ADT^A01^ADT_A01`. A profile still wins where one defines the
  type, because it states MSH-9 whole and may qualify it differently from base HL7. A type whose structure is
  *unsourced* generates unqualified rather than with an invented one, which is the same silence the validator
  keeps for it — and the generator's own tests validate what they generate, so an invented code would fail there
  rather than ship.
  **Every generatable type is sourced today, so that fallback has no live example.** It remains the behaviour for
  a type added without a sourced structure, and it is covered by `MessageStructureLookupTests` — the lookup
  returning null — rather than by any generated message. Recorded here because a branch that nothing exercises
  and nobody has noticed is the one that rots.
- The map's *contents* are pinned by the conformance suite with independent literals
  (`AKnownTypeMissingAnExpectedSegmentYieldsErrorRequiredSegment`). The generator's tests may therefore read the
  map — they guard that the generator honors it, while the suite guards that it is correct.
- Held as **data, not `const`**: message structure becomes profile-scoped (§ standard/version selection), and this
  is the seam that work extends.

### 8.2 Output guarantees
- **Generated output validates clean under the standard it was generated for.** Under a target applying ITI
  common this is a real constraint, not a tautology: ITI raises MSH-3..6 to R+, so a generator that skipped the
  routing fields would fail; under the default, DEC, the PCD common layer does the same for MSH-15/16. The guarantee used to hold only while the
  caller paired a coherent type with the target by hand: under DEC, ten of the eleven then-offered types produced
  a message this library's own validator rejected, and under ACM all eleven did. It now holds because a type the
  target does not admit is **refused** (below) rather than generated.
- **The guarantee covers the synthesized base, not the caller's edits to it.** `GenerationSpec.Fields`
  are applied *after* construction, so they can set any field to any value — including one that violates the
  target. Such a set is **generated and reported, never refused**: the response carries the validator's findings
  beside the messages, and a deliberately non-conformant set is how a receiver's rejection path gets exercised.
  This and `LocalSegments` (below) are the two places the section's guarantees are conditional, and both
  conditions are explicit rather than incidental: with no fields and no local segments set, every guarantee below
  is unconditional.
- **The spec's typed properties are the other side of that line, and they are constrained by type so they stay
  on it.** `Fields` reaches any field with any value because departing from the target is its purpose; the typed
  properties exist to make the common content *easy*, so a value they cannot represent is a value they must not
  accept. `PatientBirthDate` is a `DateOnly` and `PatientSex` an `AdministrativeSex`, so neither can carry
  something the profiles' `DTM` format constraint or HL7 Table 0001 rejects — the guarantee above therefore holds
  for **every** typed spec, not merely the default one. A caller who wants a malformed birth date writes `PID.7`
  as a field, where it is reported rather than refused.
- **A composite typed property names one component, never the whole field.** The address parts land in the XAD
  and the phone number in the XTN; the caller never writes a component separator, and the composite's layout is
  one fact in one place. This is load-bearing rather than tidy: the PCD profiles type PID-13 as `XTN_PCD`, whose
  **component 1 is not supported** while components 2 and 3 are **required**, so a number written into the field
  the way it reads — `PID-13 = 5551234` — generates a message this library's own validator rejects with
  `Profile-FieldNotSupported` and two `Profile-FieldRequired`. The generator emits `^PRN^PH^^^^<number>`: use
  code and equipment type stated, the number in the local-number component, the first component left alone.
  **One shape, not a profiled and an unprofiled one** — that form is equally legal under base HL7, and a second
  shape would exist only to be the one no test populated. The local-number component is typed `NM`, so a number
  that is not digits is generated and reported like any other departure.
- **Under a PCD target, the order and the observation are the transaction's own**, read from
  `PcdTransactionContent` by the profile that defines the transaction — keyed by profile rather than trigger,
  because DEC and IDCO share `ORU^R01` and say different things in it:

  | Transaction | OBR-4 | Default observation (OBX-3 = OBX-5) | OBX-4 | Source |
  |---|---|---|---|---|
  | DEC [PCD-01] | `182777000^monitoring of patient^SCT` | pulse rate = 72 `MDC_DIM_BEAT_PER_MIN` | `1.0.0.<n>` | DEV TF-2 §B.7, App E.1; the MDC pairing |
  | ACM [PCD-04] | `196616^MDC_EVT_ALARM^MDC` | as DEC's | `1.0.0.<n>` | §B.7.1 |
  | IPEC [PCD-10] | as DEC's | `MDC_ATTR_EVT_COND` = `MDC_EVT_PUMP_DELIV_START` | `1.0.0.<n>` | the publisher's [PCD-10] reference message |
  | IDCO [PCD-09] | `754051^MDC_IDC_ENUM_SESS_TYPE_Remote^MDC` | `MDC_IDC_DEV_TYPE` = `CRT_D` | empty | the publisher's [PCD-09] reference message |

  A PCD target applying no transaction profile gets DEC's content for `ORU^R01` and ACM's for `ORU^R40`, the first
  catalogued profile defining each; one applying both DEC and IDCO gets the first listed, which names itself in
  MSH-21 and so is the profile the validator then judges the message by. **A coded observation is written in the target version's own value type**:
  v2.6's Table 0125 names `CWE` and v2.5.1's names `CE` in its place, so IPEC's event condition generated over
  v2.5.1 is `CE`. IDCO's observation carries no containment path because IDCO's rows carry none and its profile
  leaves OBX-4 required-but-may-be-empty. Outside PCD, OBR-4 stays `CBC^Complete Blood Count`. No profile binds
  `OBR-4` to a value set, so no rule separates a sourced service from a borrowed one; `GenerationPcdTransactionTests`
  and `Hl7MessageGeneratorTests` pin the values as literals, and the validator reads every MDC code against the
  nomenclature.
- **A PIV order gives what its reference order gives.** ORC-1 is `RE` (HL7 Table 0119, "observations/performed
  service to follow" — the pump programs from an order that already exists), where an `ORM^O01` places a new one,
  `NW`. RXG carries the fields PIV requires — give sub-id counter, give code, amount, units — as the publisher's
  reference order values them: 500 mL of heparin, `3333^Heparin` copied rather than chosen because nothing here
  can check a drug code. RXR-1 is the route the reference order names, Table 0162's `IV`, written
  `IV^Intravenous^HL70162` — the code in the identifier component, where the reference message puts it in the text
  one.
- **MSH-15 and MSH-16 are the transaction's.** Where the target's imported profile pins either to a single value,
  the generator writes that value — read from the same constraint the validator judges it by — and otherwise
  `AL`/`NE`, the values DEV TF-2 App B.1 gives [PCD-01], [PCD-04] and [PCD-05]. So PIV's order asks for
  application acknowledgement, `AL`, where every other PCD transaction here says `NE`.
- **A demographic left unset is absent, not blank.** PID-7..13 are *required-but-may-be-empty* under the PCD
  profiles, so an unvalued field is conformant while a valued-but-empty composite is a different claim. The
  generator trims trailing empty fields off the PID, so a spec naming no demographics encodes exactly the
  segment it encoded before they existed.
- **A field's values spread across the set in the way its `Mode` states.** `Uniform` puts the first value on
  every message; `Cycle` gives message *i* value *i % count*, wrapping when the list does not divide the message
  count. The mode is **stated, never inferred** from how many values were supplied — inferring it would mean
  adding a second value silently changed what the first one meant. A `Uniform` field carrying several values is
  therefore reported rather than quietly truncated, as is a field carrying none.
  **No guarantee in this section is weakened by cycling**: every message is still built from the same structure
  and validated the same way, and independent fields may cycle at different periods without interacting.
- **Every required segment for the type is present, as many times as its structure names it**, plus MSH. The
  second PID of a link or unlink is the same patient — v2.5.1 §3.3.24, "both patient identifiers identify the
  same patient" — so it keeps the name, numbers itself 2 in PID-1, and carries the identifier with `LINKED`
  appended in PID-3, the device MRG's `PRIOR` uses for an identifier being replaced. It is reached as `PID[2]`.
- **A generated message carries as many instances of a segment as `GenerationSpec.Instances` asks for, where its
  position admits them** — three observations in one device report, two next of kin on one admission. This is
  the *within*-message axis; a field's `Mode` is the *across*-messages one, and the two compose (`OBX[2].5` cycled
  over a set varies the second OBX of each message). A count applies to a segment the message carries **once** —
  a required one the map names once, an `OptionalSegments` entry, or a `LocalSegments` entry — and its instances
  are emitted as a run where the one would be, so the order of the list does not matter.
  - **How many a position admits is the target's to say.** Where an applied profile publishes the structure, the
    bound is the profile's own `max`, read at the node the run actually lands on, and multiplied by its group's
    `max` where the segment alone is a whole instance of that group: [PCD-01]'s OBX opens its own unbounded
    `OBSERVATION` group, so it is unbounded, while its OBR stays at one because the observations sit in the same
    `ORDER_OBSERVATION` instance, and its NK1 is bounded at the three the profile states. Every profile
    publishing the type must admit the count. **Where none does**, the base standard's repeating groups decide:
    `ORU^R01` and `MDM^T02` repeat OBX (v2.5.1 §7.3.1, §9.5.2; `ORU^R40`'s is sourced from ACM's structure), and
    nothing else repeats. **A local segment is unbounded**, since HL7 bounds a site's own segment no more than it
    places it; **MSH is one**.
  - **Each instance numbers itself** in its set id — OBX-1, OBR-1, TXA-1, NK1-1 — 1, 2, 3 in document order
    (v2.6 §2.A.72), and **under PCD each OBX carries its own containment path** `1.0.0.<n>` in OBX-4, since
    App B.8.3 requires the OBX under one OBR to differ there. Content is otherwise the template's, repeated; each
    instance is told apart through `Fields` by its own path. **A further instance costs the verdict nothing**: it
    adds no Error, and a message that validated with no finding still does — `GenerationInstanceTests` asks it of
    every repeat every target offers.
  - **Four requests are refused** with `GenerationRefusedException` (HTTP 400), each named: a segment given two
    counts, a count below one, a segment the message does not carry once — including one the map already names
    twice, whose second instance is `PID[2]` already — and a count past what the position admits, whose sentence
    states the bound.
  - **What can repeat, and how far, is served**, on the `POST /api/generate/optional-segments` answer
    (`repeatable`) from `Hl7MessageGenerator.RepeatableSegmentsFor`, rather than described here: it is derived
    per target and type, a required segment the map names once and an offered optional one each listed where its
    position admits more than one, with `maxInstances` null for no bound.
- **A discharge records when it happened.** `ADT^A03` values PV1-45 with the message's timestamp — §3.3.3: it
  "signals … that a discharge date has been recorded" — and is the only trigger that does. Transfer and the two
  cancellations (§3.3.2, §3.3.11, §3.3.13) describe the admitted visit, and take the inpatient default.
- **The trigger event changes what the message says, not only what it calls itself.** An `ADT^A01` and an
  `ADT^A04` that differed only in MSH-9 would be one message wearing two labels. `TriggerEventContent` states, per trigger, what the event implies about the visit: an A01 is
  admitted and assigned a bed (v2.5 §3.3.1), so PV1-2 is `I` and PV1-44 carries the admission time; an A04
  "has arrived or checked in as a one-time, or recurring outpatient, and **is not assigned to a bed**"
  (§3.3.4), so PV1-2 is `O` and PV1-44 is **unvalued** — filling it because the field exists would put an
  admission time on the one trigger whose own definition says the patient was not admitted. §3.3.8 is silent
  about an A08's class, so that entry is the default written out and says so. A trigger with no entry gets the
  default rather than being refused, the same silence an unsourced message structure keeps (§8.1).
  **This map is generator-only and deliberately not shared** — see §8.1's opening rule for the contrast: the
  structure map is in `Hl7.Core` *because* the validator reads it, while no rule and no embedded profile
  constrains PV1-2, so filing this beside it would imply a claim this build does not make.
- **A generated query names the query its IHE transaction defines, and asks in that transaction's form.** QPD-1
  is the Message Query Name — HL7 Table 0471 is user-defined and states no values, so the name belongs to whoever
  profiles the query — and IHE ITI TF-2 (Revision 20.2) states it: `IHE PDQ Query` for `QBP^Q22` (PDQ,
  §3.21.4.1.2.2), with no other component populated, and `IHE PIX Query` for `QBP^Q23` (PIX, §3.9.4.1.2.2).
  QPD-3 follows the same sections: a PDQ search is a parameter expression over PID, `@PID.5.1.1^<family name>`
  in the form ITI-21's own example uses, and a PIX query carries the patient's identifier with its assigning
  authority valued, `<id>^^^MRN` — the same CX PID-3 carries. **Generator-only, like the visit map above** — the
  PDQ and PIX profiles judge QPD-3's components, but nothing binds the query name QPD-1 carries — and **with no
  default**: a query trigger without
  an entry is refused, because a query has no neutral name.
- **MSH-10 is unique per message** within a generated set (an ACK correlates on it, so duplicates would make
  responses ambiguous). A `Uniform` field addressing `MSH.10` sets every message in the set to the same value,
  and that is the caller's choice rather than a defect — pinned by
  `GenerationSubstitutionTests.OverwritingTheControlIdMakesItIdenticalAcrossTheSet` so the boundary is in the
  suite and not only here. `Cycle` is how a caller sets control ids while keeping them distinct.
- **A field cannot add a segment, or an instance of one.** Paths reach what the message carries; one naming an
  absent segment, or an occurrence past the last it carries, is skipped and reported in
  `GenerationResult.Warnings`, never applied silently. Same for a path that does not parse. A locally defined
  segment is added by `LocalSegments` (below), a further instance by `Instances` (above), and a path then reaches
  it.
- **A generated set carries the locally defined segments `GenerationSpec.LocalSegments` lists, after the required
  ones and in that order**, each as a bare id valued through `Fields` — so a local segment's values may be uniform
  or cycle like any other field's. HL7 v2.6 §2.11.1 lets a site add Z-segments to an HL7 message; appending them
  is a convention rather than a rule, and it is the one position a local segment can be given without consulting
  a published structure, which is what a standard optional segment needs (below). **Three requests are
  refused** with `GenerationRefusedException` (HTTP 400), because none is a departure from the target a caller could want
  to exercise: an id that is not `Z` followed by two upper-case letters or digits (a segment id is three
  characters, §2.5.2), an id listed twice (a second instance is asked for through `Instances`, the one way to ask
  for any), and an id an applied profile's structure names for the type — IHE PAM [ITI-31] defines `ZBE`, so under
  PAM it is not local, and a bare one would be emitted where that profile expects its content.
  **What §8.2's first guarantee becomes with one:** no Error, and no finding other than a `Profile-LocalSegment`
  Warning naming it — present wherever an applied profile publishes a structure for the type, absent where none
  does — while
  every positional profile check still runs over the rest of the message, because a trailing run of local
  segments is set aside before matching (§3). `GenerationLocalSegmentTests` pins it over every type each profiled
  target offers.
- **A generated set carries the standard optional segments `GenerationSpec.OptionalSegments` lists, each where the
  target's profile publishes it** — so the order they are listed in does not matter, which is the one way they
  differ from local segments. The position comes from the published structure and can come from nowhere else: a
  segment name can occupy several positions in one message, so the required-segment map, being flat, cannot say
  which. **What §8.2's first guarantee becomes with one: nothing.** The structure places the segment, so the
  message still validates with no finding at all — the difference from a local segment, which the structure
  cannot describe.
  **What is on offer is served, not described here**, by `POST /api/generate/optional-segments` and
  `Hl7MessageGenerator.OptionalSegmentsFor`, because it is derived per target and type rather than fixed: the
  structure must place the name exactly once somewhere it does not require it, the message must not already carry
  it, every field the profile requires at that position must be one this build values and every field it forbids
  must be one this build leaves empty, and the resulting message must resolve against the structure it was
  ordered from. That last is not implied by the others — IHE PAM places `IN2` inside a group the matcher enters
  only on `IN1`, so `IN2` alone is not a shape the profile admits, where IHE PCD [PCD-01]'s `TQ1` is because the
  `OBR` opening its group is required anyway. **A request outside the offer is refused** with `GenerationRefusedException`
  (HTTP 400) naming which of those it failed, and so is an id listed twice — a second instance is a count in
  `Instances`, as it is for a local segment. `GenerationOptionalSegmentTests`
  validates every segment every profiled target offers, one at a time and all at once.
- **A skipped substitution is reported to the operator, in both tabs that apply one.** The Simulator applies
  substitutions when a stream is created and the Generator when a set is synthesized; both return the warnings
  and both now show them. The presentations differ because the data does: the Generator collapses them by path,
  since every message in a synthesized set has the same structure and one missed path missed all of them, while
  the Simulator lists them **per message**, since its messages come from a file and genuinely differ — which
  ones were skipped is the point.
- **MSH-7 advances by `IntervalMs`** from `StartAt`, so a multi-message set carries real inter-message gaps and
  is replayable under TimestampDelta rather than collapsing to a single instant.
- **Supported types = exactly the keys of the structure map**, further narrowed by the conformance target
  (§8.1). Both an unknown type **and one the target does not admit** raise `GenerationRefusedException`
  (surfaced as HTTP 400) rather than emitting a message the validator would reject. Refusing in the generator
  rather than only omitting the type from what the UI offers is deliberate: the guarantee above must not depend
  on a caller having filtered correctly.
- **Every refusal above reaches the caller named, and as the sentence it was written as.** The response is an
  RFC 9457 problem body (`application/problem+json`) whose `detail` is the refusal's own message verbatim — no
  exception type, no stack, and no framework suffix naming an argument the caller never passed — and whose `kind`
  extension is a `FailureKind` naming the refusal, with `params` carrying what varies about it. A request carrying
  no spec at all is refused in the endpoint's own words for the same reason. `GenerateEndpointTests` and
  `FailureResponseTests` pin the `detail` and the `kind`, not just the status.
- **`detail` is English, and `kind` is why that is not the end of it.** A client composes its own sentence from
  the kind and its parameters, so a failure can be read in a language the server does not know; `detail` remains
  the fallback for a kind the client has no prose for. **A kind is a promise**: its name is its wire value, so
  renaming one is a contract change. The generator's seventeen kinds carry **no parameters yet** and are answered
  with their English sentence.
- **The same holds for every API failure, not only generation.** A request naming something that does not exist is
  a 404 — including creating a stream or a receiver in a workspace that is not open — one acting on something in
  the wrong state (starting a stream with no schedule, changing a live stream's source, connection or schedule,
  pausing or resuming a stream with no run, changing a live receiver's connection) a 409, and one asking for the
  impossible a 400 — each a problem body whose `detail` and `kind` say which. **An action whose end state already
  holds is not a failure**: starting a live stream or receiver, stopping one that never started, pausing a
  paused stream and resuming a running one answer 204 and change nothing, as do a stop, pause, resume or removal naming an unknown id. No
  other action answers 204 without doing what it asked. **An
  unexpected fault is a 500 problem with no `detail` and no `kind`**: its cause is logged and never sent, so a
  client shows its own message. A failure the framework itself builds — a body that does not bind, a missing
  token — likewise carries no `kind`, which is why the contract declares it optional. Saving to the library under
  a file name that is blank, or that is nothing once reduced to its leaf, is a 400 `LibraryFileNameRequired`,
  refused before anything is created on disk.
- **The contract declares that problem body wherever it can be answered.** Every operation but a GET declares it
  for 400, 404 and 409; every operation naming a resource in its path declares it for 404; and a read with a
  required query value declares it for 400. The rule over-declares — a status declared on an operation may never
  be answered by it — and leaves no refusal undeclared, so a client generated from `openapi.json` is told of
  every refusal an operation can answer with. A missing token's 401 and an unexpected fault's 500 are not
  refusals and are not declared. `RefusalDeclarationTests` holds the generated document to it.
- **A stream's or a receiver's failure is named the same way, on its descriptor.** Its `failure` carries the same
  `kind`, `params` and `detail`, and holds the reason until the stream or receiver is next started or stopped. A
  failed dial (`ConnectFailed`, with `host` and `port`), a client with no host (`HostRequired`, with `protocol`), a
  listener host that names no local address (`HostNotBindable`, with `host`), a UDP endpoint configured as encrypted
  (`EncryptionUnsupported`, with `protocol`; §5.6), an encrypted TCP or HTTP listener with
  no certificate to present (`ServerCertificateUnavailable`, which fails the start rather than binding), a bind
  that outlasts its timeout (`BindTimedOut`, with `seconds`), an HTTP body over the 16 MiB bound
  (`MessageTooLarge`, with `maxBytes`; §5.4) and a peer that closes the connection while it is still needed
  (`PeerClosed`, with `remote`; §5) are named. **A stream run out of process carries the sentence without the
  name**: the worker relays a failure's text alone, so its row shows the English `detail`. **Text the operating system supplies — a
  refused connection, an address in use — has a null `kind`**, because it is already in the reader's language; so
  does a fault's own text. `StreamFailureDetailTests`, `ReceiverFailureReasonTests` and
  `FailureReasonOverTheWireTests` pin it, and `TransportTests` pins the kind each transport raises.
- **`POST /api/generate/message-types` answers for a target** — the list a caller should offer, **and what the
  target could not honour**. It is a POST because the target is a structured object, as with
  `POST /api/templates/{id}/validate`; it reads and changes nothing. The two halves travel together because an
  empty list has two causes that look identical: a target with no synthesisable transaction, and one applied
  over a version its profile is not defined over, which admits nothing at all. Only the second is a mistake, and
  with no type on offer there is no generate request to make and so no other response that could report it.
- **`POST /api/generate/optional-segments` answers for a target and a type** — which standard optional segments
  that message can be generated with, which segments it can carry more than one of and how many, and what the
  target could not honour. Served for the same reason and by the
  same shape as the types above, with more at stake: the answer turns on the published structure, on what the
  message already carries, and on which fields this build can fill, so a caller reproducing it would be writing a
  second copy of the rule rather than a second copy of a list.

### 8.3 Construction
- Messages are built as field arrays, encoded with **`Hl7Encoder`**, then re-read with **`Hl7Parser`**. The
  generator does not hand-assemble wire text: the encoder already owns the MSH quirk (field 1 = field separator,
  field 2 = encoding characters), and re-parsing means a generated `ParsedMessage` is identical in shape to one
  from an imported file — same `Raw`, `MsgType`, `StartTime`, `ByteLength`.

---

## 9. Reconciling this spec with the code

The code is the source of truth and this spec is extracted from it, so **the tests — not this prose — are what a
conformance claim rests on.**

**The requirement → test mapping is generated, not written here.** See
[`conformance-traceability.md`](conformance-traceability.md): every requirement SynapticLens claims, in plain
English, and the test that proves it. It is generated from the catalogue in `tests/SynapticLens.Conformance.Tests`
and drift-gated, so it cannot fall out of step with the suite. Hand-listing test names in this section would be
precisely the unenforced prose this document exists to avoid — and it rotted within a day when we tried.

**Conformance tests live in their own suite** (`tests/SynapticLens.Conformance.Tests`), held to stricter,
self-enforcing rules than the unit suites — the real implementation as subject, its own fixtures, plain-English
requirements, each tracing to a cited authority. Those rules are documented in
[`coding-guidelines.md` → The conformance suite](../guidelines/coding-guidelines.md) and guarded by
`SuiteRulesTests`. Behaviour that is *our* design choice rather than an external requirement — ACK case-leniency,
generated-id shape, validation `Detail` wording — stays in the unit suites, because it is not evidence of
conformance.

Where each area lives in the code:

| Spec area | Implementation |
|---|---|
| §2 Parsing — splitting, fields, TS, derived | `Hl7Parser` |
| §3 Validation rules | `Hl7Validator` (ids: `ValidationRules`) |
| §4 ACK semantics | `Codecs/Ack.cs` (wire codes: `Codecs/Hl7AckCodes`); §4.3 also `Hl7.Core/AckInspector.cs` |
| §5 Framing & timeouts | `Codecs/{Mllp,Raw,Datagram,Http}Codec.cs` |
| §6 Timing | `Hl7ScheduleBuilder`, `Core/Timing/{SendSchedule,ScheduleExecutor}.cs` (codes: `TimingWarningCodes`) |
| §7 Analysis | `SynapticLens.Hl7.Analyzer/*` |
| §8 Generation | `SynapticLens.Hl7.Generator/*`; the shared map is `Hl7.Core/Hl7MessageStructures.cs` |

**Published values are pinned by tests, not by convention.** The id/code constants (`ValidationRules`,
`Hl7AckCodes`, `TimingWarningCodes`) are the single source of truth for the literal strings. Renaming a *symbol*
is a compiler-checked edit — but changing its *value* is not, and that is the breaking change: the UI and every
downstream consumer key off the string. `ContractConstantsTests` pins each literal so a changed value fails the
build.

**Do not assert a contract against its own constant.** `Assert.Equal(TimingWarningCodes.GapCapped, w.Code)` reads
the same symbol on both sides, so it passes whatever the value becomes and pins nothing. Use the constants in
*behavioral* assertions — they keep producer and consumer in lockstep — but pin the *values* with independent
literals.

When you change any of these behaviors, update the matching section here in the same change **and make sure a
test enforces it** — adding a requirement to the catalogue without a test fails the build, by design. A
compliance claim is worth exactly as much as the test that would fail without it.
