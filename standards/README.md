# Standards sources

_**States what belongs here and on what terms**, not how the folder came to look this way. A new source is added to
the table below with the importer that reads it; history is `git log`._

The upstream artefacts the importers convert into embedded resources. They live here so that the SHA-256 hashes
recorded in each generated `*.provenance.md` are **checkable**, and so a re-import can be run by anyone with the
repo rather than only by whoever originally downloaded the file.

## What belongs here

**Only sources a committed importer output derives from.** Every file here should back a generated resource and a
provenance record; anything else accretes. A new IHE PCD profile becomes a data drop by landing its export in
`nist-pcd-profiles/` and re-running the importer.

That rule had drifted: two ACK profile exports were stored while backing no output, and the shared artefacts had
been copied in per transaction. Both are corrected below, and the naming convention that keeps it from recurring
is: **a profile source is named `<catalogue-id>-<transaction>-Profile.xml`.** The prefix is not decoration —
IDCO's export is also called `ORU^R01^ORU_R01-Profile.xml`, so landing it beside DEC's would have overwritten
the file that DEC's committed resource and its recorded SHA-256 both refer to.

| Directory | Source | Consumed by |
|---|---|---|
| `nist-rtmms/` | RTMMS nomenclature export (expanded), December 2024 | `app/scripts/import-mdc-terms.mjs` |
| `nist-pcd-profiles/` | [NIST DEV/PCD test tool](https://ihe-pcd.nist.gov/pcdtool/#/doc) conformance profile exports | `app/scripts/import-ihe-profile.mjs` |
| `gazelle-iti-profiles/` | [IHE's own HL7 v2 conformance profiles](https://gitlab.inria.fr/gazelle/test-content/gazelle-hl7v2-validator-resources) for PDQ, PIX and both PAM transactions, with one sample message per transaction | `app/scripts/import-gazelle-profile.mjs` |

**The ITI profiles come from IHE because NIST publishes none that can be reached.** On 2026-09-12 both of NIST's
PIX/PDQ tool hosts (`hl7.connectathon-pixpdq.nist.gov`, `pixpdqtests.nist.gov`) answered nothing while
`ihe-pcd.nist.gov` still served, and the matching directory in Gazelle's IGAMT tree held only a `.gitkeep`. So
IHE's own `HL7v2xConformanceProfile` documents are the source, although they carry no constraints and no value
sets. Check those NIST hosts again before assuming the richer NIST format exists for an ITI transaction.

The profile exports are **not** on the tool's landing page: follow the documentation route linked above, then the
transaction's group under the **Context-free** tab. Each transaction offers a `Profile.xml`, a
`ValueSetBindings.xml`, a `Valuesets.xml`, a `Constraints.zip` and usually a reference `Message.txt`. Take the
reference message even when it is not yet consumed — it is an artefact written by the publisher rather than by
us, and it has caught more defects here than any other single source.

**Only `Profile.xml` is per-transaction.** The other three exports are one document each across the whole of PCD,
keyed on segment and datatype ids rather than on a message type, so each is stored once and read by every import:

| Stored once as | SHA-256 (first 12) | Identical across |
|---|---|---|
| `PCD-Valuesets.xml` | `1CD1F16AB8BE` | 17 / 17 exports |
| `PCD-ValueSetBindings.xml` | `C506BBD9F654` | 17 / 17 exports |
| `PCD-Constraints.xml` | `77B380357913` | 17 / 17 exports (the inner `Constraints1.xml`) |

Landing a new transaction adds one file, not four. **The `Constraints.zip` files are *not* identical to each
other** — a zip embeds timestamps, so all 17 hash differently while their inner XML does not; compare the
extracted document, never the archive. If a future revision ever does differ per transaction, that is the
assumption to revisit, and the table above is what to re-measure.

**Every published ACK profile is the same profile.** All seven checked (`R01`, `R40`, `R42`, `R44`, `R45`, `O15`,
`O16`) are byte-identical once their document id, their `Name`, and the id of the MSH definition their structure
points at are normalised away — and each export defines all the MSH variants anyway. So one source is stored and
one resource embedded (`pcd-common-ACK_Varies.json`), which is what `IheMessageProfiles` already assumed when it
made a second embedded ACK profile a load-time error. Measured rather than inherited, because the assumption is
what lets an ACK for any transaction be checked at all.

The RTMMS *base* export is deliberately absent: it carries ~20k codes against the expanded export's ~48k, and
validating against it would report valid terms as unknown. See the importer's header comment.

## Licensing — the sources are not on the same footing

| Tier | Basis | What we do |
|---|---|---|
| **NIST-published** — RTMMS exports, DEV/PCD tool profile exports | Works produced at NIST are generally not subject to copyright protection in the United States (17 U.S.C. § 105), with a royalty-free right to reprint including in derivative works. This is already the basis on which the *derived* resources are republished. | **Store here.** |
| **IHE-published conformance profiles** — the PDQ, PIX and PAM profile XML, and the sample messages beside them | Copyright IHE International, licensed **Apache-2.0** in each file's own header; the repository states no project-level licence, so the header is the thing to cite. Redistribution is permitted and carries the notice. **27 of PAM [ITI-31]'s headers carry an unfilled `PLACE_HERE_LICENCE_TEXT` template instead**, and are treated as Apache-2.0 on their siblings' notice — `docs/reference/licence-basis.md` states the basis and what would reverse it. | **Store here, and reproduce the notice** — each generated provenance file does, or says the header grants none and cites the decision. The importer refuses any other licence-less header. |
| **IHE Technical Framework PDFs** | Free public downloads, but under IHE's own terms, which have **not** been verified for redistribution. | **Cite with a public URL; do not store.** |
| **HL7 v2.x standard text** | The no-cost licence requires registration and **forbids redistribution** — see the note on `RequirementSource.Hl7V25` in `tests/SynapticLens.Conformance.Tests/Common/RequirementSource.cs`. | **Never store.** Cite the section and paraphrase; never paste the text. |

**The HL7 row, read firsthand.** The licence shipped with the v2.5.1 PDFs (`IP Copyright and Trademarks.pdf`) was
read on 2026-08-14 rather than inferred, and it is slightly wider than "forbids redistribution": the document
states that reproduction "in any form is strictly forbidden without the written permission of the publisher", and
the non-member tier authorises using the material to build products that implement, "**but do not directly
incorporate**, the Specified Material in whole or in part". *Incorporate* is the operative word and it reaches
further than *redistribute* — pasting an attribute table into a source file would breach it even though the file
is never published on its own. Paraphrasing a rule and citing its section does not.

**A systematic extraction of the standard's tables was taken on 2026-08-14, as a considered decision.**
`Resources/hl7-v251-*.jsonl` and `hl7-v26-*.jsonl` hold, per element, its **sequence number, length, data type,
optionality, repeatability, bounded repeat count, element name**, and whether the position is **reserved** — one
pair of files per edition, 2,103 field definitions across 150 segments for v2.5.1 and 2,466 across 170 for v2.6,
plus 425 and 440 data-type components. **Both editions are kept because they disagree**: `OBX-2` is two
characters in v2.5.1 and three in v2.6, so serving one for the other is a wrong answer rather than an
approximation. That is a different act from paraphrasing a rule and citing its section, and it was weighed rather
than assumed: the licence permits implementing but not *incorporating*, and the line between "facts a validator
needs" and "a reproduction of the attribute tables" is not one this project can rule on with confidence. Ed
decided to proceed. Recorded here so the decision is visible and revisitable, rather than implicit in a generated
file — and so that anyone who later concludes it went too far knows exactly what to remove.

**That inventory is exhaustive, and saying so is the point of it.** It was not, until 2026-08-14: this paragraph
named five attributes when ten were being written, and the omissions were the element names, HL7's own five-digit
**ITEM#** identifiers, the **published segment names** and the **sections defining them**. Those are the parts of
an attribute table closest to its actual text, so a record that left them out could not do the job this record
exists for. Three of the four were then **removed from the resources entirely**, because nothing read them back:
ITEM# was never even deserialised, and the segment names and sections were deserialised and unused. They are
still read during the import — ITEM# anchors each segment row and carries the "one ITEM# names one element"
invariant, the index supplies the segment names for the run's own report — and simply not written out. Element
names stayed, having one use: naming the component in a `Component-Required` finding.

**A second extraction followed on 2026-08-14: HL7's code tables, decided the same way.** The question was put
explicitly — importing a *code table* is a step beyond the attribute tables, since a table of permitted values is
more plainly "the Specified Material" than a column of lengths and data types — and Ed's answer was that the
licensing position is not a concern. Recorded here in those terms, dated, so the decision is as revisitable as
the first one.

**What that unblocked, and what it has taken.** `Resources/hl7-<edition>-structures.jsonl` holds **HL7 Table 0354
inverted** — 357 `CODE^EVENT → structure` pairings for v2.6 and 340 for v2.5.1, read from Chapter 2 and consumed
by `MSH-MessageStructure`. `Resources/hl7-<edition>-codes.jsonl` holds the **values of the HL7-defined code
tables**, one line per table: **154 tables and 2,569 values for v2.6, 138 and 2,362 for v2.5.1**, read from the
chapters and consumed by `Field-Code`. Only HL7-defined tables are taken, which is the enforceability line and
also the whole of the filter: a `User-defined Table` heading is skipped, its values being site-specific. Appendix
A §A.5's registry lists **166 HL7-defined and 365 user-defined** tables, so the twelve HL7-defined ones missing
from v2.6 are tables whose values the chapters state in a form this import refuses rather than guesses at.

**Refusal is per table and named, because a partial code table is worse than none** — it reads as a complete
claim and reports values the standard permits. Table 0356 goes for that reason: its single value `ISO 2022-1994`
breaks across two lines and reads as `ISO 2022-` and `1994`, so both would be enforced and the real value
reported. Every such refusal is listed in the provenance file.

**The reference corpus is what says the extraction is faithful, and it earned that three times over.** Reading
these tables is harder than the attribute tables: the value column is centred in some chapters and left-aligned in
others, a table can be interrupted by a worked example nested in its own comment column, and the prose after one
begins at a margin only a few points away. Each of those shipped a truncated table that looked entirely correct,
and each was caught by validating the publishers' own thirteen messages — `MSH-18` of `UNICODE UTF-8`, `ORC-1` of
`RE`, `OBX-11` of `R`. See `codeTables` in the importer for what each cost and what the reading rules now are.

**Two things the source itself got wrong, worth recording because the import refuses rather than repairs them.**
Table 0354 gives one trigger event two structures in v2.6 (`RPI^I04` under both `RPI_I01` and `RPI_I04`), and the
v2.5.1 PDF's text layer carries letter-for-digit confusions in three rows (`Mo5`, `007`, `022` for `M05`, `O07`,
`O22`). Each is dropped and named in the provenance file rather than guessed at, which costs three v2.5.1
entries and is the right trade: a repaired conformance fact that nobody reviewed is worse than an absent one.

**Also worth knowing before citing an edition from these PDFs:** the v2.6 Appendix A file carries
`Version 2.5.1` in some page headers and `Version 2.6` in others. Cite the chapter you actually read.

**The general rule that leaves behind: imported standards material earns its place by being read.** Anything
carried "in case it is useful later" is the weakest possible position under a licence that permits implementing
but not incorporating — it is reproduction with no implementation to justify it. Adding a column to this import
means naming the rule that consumes it.

**The extracted tables are published with the public repository, as an accepted risk — decided on 2026-11-24.**
Publishing the repository distributes them to anyone, under a `LICENSE` whose grant does not reach them, so the
decision was taken again for that audience rather than inherited from the private one. They are what the
inventory above says: a copy of the standard's own tables less the columns nothing reads, not a paraphrase of
them. The maintainer weighed asking HL7 for written permission, and removing them, and chose to publish them as
they are; `LICENSE` and the README's License section say that the MIT grant does not cover them.

**Removing them is built to be a deletion.** `Hl7Definitions.Default` reads the folder `SYNAPTICLENS_HL7_TABLES_PATH`
names in place of the assembly's resources, and every rule that reads the tables falls silent for an edition that
is absent (`docs/reference/design.md`). So deleting the eight `EmbeddedResource` items and their files leaves a
build that runs and validates without them, and a user with a licensed copy points the variable at the output of
`import-hl7-tables.mjs`. Three things a removal would still have to do, because the seam does not: give the
importer an output folder of its own, since it writes into `Resources/`; give CI a licensed copy, since the
backend test suites and the frontend's `hl7FieldNames.test.ts` read the tables; and tell a user that a verdict
was reached without them. The validator falls silent without saying so, against the rule in
`docs/guidelines/code-review.md` that analysis which stands down says so — tolerable only while no installed copy
can be in that state.

**So a working copy is deliberately absent from this folder, and that is not an oversight to correct.** Obtaining
one is free: register an HL7 account, accept the no-cost licence, and download from the Standards section of
`hl7.org`. Keep it **outside the repository** — not merely uncommitted — so that no future `git add -A`, archive
or packaging step can sweep it in. Two things to know before sourcing from one:

- **The published editions are not interchangeable.** An entry must cite the edition it was actually read in;
  v2.5 and v2.5.1 are different documents, however close, and `RequirementSource` distinguishes them for that
  reason.
- **The tables extract messily, so corroborate before trusting one reading.** HL7 Table 0354 is laid out
  *structure → the trigger events it carries*, which a plain two-column parse silently inverts: doing exactly
  that produced `A31 → ADT_A06`, while Chapter 3 §3.3.31 gives `ADT_A05`. Two independent readings agreeing is
  the bar, and per-trigger chapter sections are the better of the two.

Attribution for the stored NIST material, and the modification notice for the converted forms, live in the
generated provenance files next to each resource — see
`src/SynapticLens.Hl7.Core/Resources/mdc-terms.provenance.md`.
