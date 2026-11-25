# SynapticLens — Conformance Rulings

_**Where a published standard disagrees with itself, or with its publisher's own tooling, this is the position the
validator holds and the evidence it rests on.** Each ruling is what a device vendor disputing a verdict needs to
see: what the documents say, what was counted, which reading was taken and why, and what would change it. The
rules themselves are specified in `spec-conformance.md`; this file holds only the judgement calls behind three of
them._

**None of these is the validator's to settle.** Each is a question for the IHE PCD technical committee. Until the
committee answers it, the validator holds the position below, and a verdict that follows from one is a deliberate
reading of an ambiguous document rather than a defect. A ruling that the committee contradicts is replaced, and
the rule with it.

## OBX-4 is unique within an order, though NIST's reference message repeats one

**Rule:** `OBX-SubIdDuplicate`, Error, under `pcd-common`.

DEV TF-2 Appendix B.8.3 states that *"each OBX in a set grouped within the scope of an OBR segment must have a
distinct value of OBX-4"*, and gives its reason: OBX-4 is the containment path that places an observation in the
device's containment tree, so a repeated value leaves an observation that cannot be placed. Re-read against
**DEV TF-2 Rev 10.0** on 2026-08-06, B.8.3 is unchanged from Rev 9.0 and the prose around it is more explicit
still — *"the only requirement is that the OBX-4 uniquely identifies each instance of a metric within a
containment"*.

**NIST's own reference [PCD-01] message breaks the rule** — two metrics share `1.0.1.14128427.1` — and NIST's
machine-readable constraints do not encode it, so NIST's validator passes a message this one reports.

**The rule is enforced.** The framework text is explicit, states its rationale, and grows more explicit across
revisions. Being stricter than a reference implementation is not a reason to relax a rule the governing document
states plainly.

**What follows:** a message that passes NIST's validator can fail this one, and that is the first difference
anyone comparing the two tools sees. `ValidationPcdCommonConformanceTests` pins the reference message as drawing
this one finding and no other. The disagreement is with the tooling rather than the specification, so re-reading
the document cannot resolve it: only the committee can say whether the reference message or the framework text is
authoritative.

## ACM's [PCD-05] is `ORA^R41^ORA_R41`, though one appendix says `ORU^R41`

**Rule:** `MSH-FieldValue` on MSH-9 under `pcd-acm`, whose permitted set is `IheProfileCatalogue`'s message types
for the profile.

The ACM text contradicts itself twice about what MSH-9 carries for [PCD-05] Report Alert Status, and both
contradictions survive in **DEV TF-2 Rev 10.0**, re-read on 2026-08-06:

- **§3.5.4.1.3 disagrees with itself in one sentence** — *"a message template of ORA_R1"* beside *"an effective
  MSH-9 field value of ORA^R41^ORA_R41"*. The section heading agrees with the second.
- **Appendix B.1 names a different message code** — *"For [PCD-05], this field must contain ORU^R41^ORU_R41"* —
  `ORU` where §3.5.4.1.3 says `ORA`.

Counted across the whole document, `ORU^R41` appears **once** and `ORA^R41` **six times**.

**The validator holds `ORA^R41^ORA_R41`.** Two things favour it: the weight of usage across the document, and
that the section which *owns* the transaction uses it, while the contradicting instance is a field definition in
an appendix.

**What follows:** a message built to Appendix B.1's `ORU^R41` is reported as the wrong message type, and a vendor
who read the appendix will disagree. Counting is the only evidence the document offers. `ORA^R41` also has no
published NIST profile, so it is checked by ACM's hand-sourced rules alone and the Generator does not offer it —
a separate matter from this ruling, set out in `spec-conformance.md` §8.1.

## A waveform attribute's facet slot and numeric code are not checked

**Rule:** `WCM-AttributeValueType`, under the `wcm` content module, recognising an attribute by its MDC
reference id alone.

The WCM supplement states both facts and then contradicts itself on both in its own worked examples. The shipped
rules come from **Rev 1.3 Trial Implementation** (January 2018), the only form available; PCD TF-2 Rev 9.0 defers
to the supplement rather than incorporating it.

- **Facet position.** Table X.Y.2-2's containment hierarchy assigns each waveform attribute a slot — `M.V.C.I.1`
  sampling, `.2` sample count, `.3` resolution, `.4` encoding, `.5` data range. Neither worked example follows it.
  Appendix A runs sample rate `.1`, resolution `.2`, encoding `.3`, data range `.4`, omitting the sample count and
  shifting the rest up; §X.Y.4.5's example puts the resolution attribute in the sampling slot.
- **Numeric code.** The supplement's tables give `68320`, `67945` and `68322`. Appendix A writes three of the same
  attributes with no numeric code at all, and codes its data range `0` rather than `68323`. The same kind of
  attribute appears as `67945^MDC_ATTR_SA_MSMT_RES^MDC` in one place and `^MDC_ATTR_SAMPLE_RATE^MDC` in another.

**The rule claims neither.** A positional rule, or one keyed on the numeric code, would report the publisher's own
example messages as non-conformant.

**What follows:** a message placing attributes in the wrong facet slots, or carrying wrong or absent numeric codes,
is accepted. Both are written into `spec-conformance.md` as deliberate non-claims rather than left as silent gaps,
because a rule that quietly checks less than the standard says is the failure this avoids.
`MDC_ATTR_NU_MSMT_RES` is not among the thirteen attributes: it appears in the containment hierarchy and nowhere
else, so nothing states its value type. **Should WCM reach Final Text, or a later supplement appear, this ruling
is re-read against it** — the contradictions may not survive.
