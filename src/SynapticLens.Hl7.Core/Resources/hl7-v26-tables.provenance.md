# ANSI/HL7 V2.6-2007 published tables — provenance

`hl7-v26-segments.jsonl`, `-datatypes.jsonl`, `-structures.jsonl` and `-codes.jsonl` are
**derived data**, not hand-authored. Re-generate them with:

```
node app/scripts/import-hl7-tables.mjs "<directory holding V26_*.pdf>"
```

## Source

ANSI/HL7 V2.6-2007, obtained under HL7's no-cost licence.

**The source is deliberately absent from this repository and must stay so.** That licence forbids
redistribution; see the HL7 row in [`standards/README.md`](../../../standards/README.md), which is the
authoritative statement of what may be done with the text. Supply your own licensed copy's directory to re-run
the import. The per-file hashes below identify the edition these values were read from, so another copy can be
checked against it.

## What was imported

| | |
|---|---|
| Segments with a field table | 170 |
| Field definitions | 2466 |
| Data types with a component table | 77 |
| Component definitions | 440 |
| Segment ids in the Appendix A index | 171 |
| Index entries with no field table | 1 |
| Message structures (Table 0354) | 357 |
| HL7-defined code tables | 158 |
| Code values | 2463 |
| Range patterns | 7 |

**The code tables are read from Appendix A's consolidated Data Definition Tables, not from the chapters.** Both
renderings exist and the appendix is the better one: it repeats its column header on every page, every row
restates its own table number, and it classifies each table HL7-defined or user-defined in a column of its own.
The chapters have none of those properties, and HL7 prints with mirrored margins — so a chapter table whose
header row does not repeat is truncated at a page break with nothing to say so. Table 0396 shipped as a single
value that way.

The chapters are still read, purely to corroborate. Where the two disagree the appendix is taken and the
disagreement is listed here, because a disagreement is worth a reader's attention even when it is not worth
refusing the table over.

Tables the two readings differ on (6):

- `0119` — 6 value(s) the chapter reading missed
- `0207` — 0 value(s) the chapter reading missed; 1 the appendix does not carry (Not present)
- `0254` — 100 value(s) the chapter reading missed
- `0391` — 123 value(s) the chapter reading missed; 2 the appendix does not carry (CLOCK_AND_STATS_WITH_NOTES, CLOCK_AND_STATS_WITH_NOTES_ALT)
- `0396` — 107 value(s) the chapter reading missed; 3 the appendix does not carry (06, 07, 08)
- `0495` — 11 value(s) the chapter reading missed

**A range convention is expanded, never shipped as a literal.** HL7 states a few tables' values as a shape
rather than a list — `99zzz or L`, `ISOnnnn`, `HL7nnnn`, `NNxxx` — and taking those literally rejects every
conformant sender of the codes they stand for. Each expansion carries its citation in
`app/scripts/lib/hl7-code-tables.mjs`; a range that has not been sourced drops its table rather than being
guessed at.

Every imported table is **dense**: its sequence numbers run 1..N with no gaps and no repeats, and no ITEM#
appears under two segments. The import refuses to write anything otherwise — see the header comment on the
importer for why that is the substance of this script rather than a formality.

**Read but not written**, because nothing consumes them and both are the parts of an attribute table closest to
HL7's own text: the five-digit **ITEM#** that anchors each segment row and carries the invariant above, and each
segment's **published name and defining section**, which the Appendix A index supplies for the counts above. The
emitted attributes are the ones a validation rule reasons over — see `standards/README.md`.

Excluded by name, because the source renders them unreadably rather than because they were missed:

- `MA` — component 1 carries no sequence cell in the source rendering

Segment ids the index lists but no chapter gives a field table for, so they carry no fields here:

`ZL7`

Rows read but excluded, named rather than silently dropped:

- `table 0550` seq 0 (Â) — a value this cannot read as a code
- `table 0550` seq 0 (CHESTÂ) — a value this cannot read as a code
- `table 0550` seq 0 (KIDNÂ) — a value this cannot read as a code
- `table 0227` seq 0 () — Appendix A never classified it HL7-defined or user-defined
- `table 0291` seq 0 () — Appendix A never classified it HL7-defined or user-defined
- `table 0292` seq 0 () — Appendix A never classified it HL7-defined or user-defined
- `table 0834` seq 0 () — Appendix A never classified it HL7-defined or user-defined
- `RCD` seq 2 (," for segment field name definition conventions.) — sequence did not ascend
- `RP` seq 2 ("). Application ID’s must be unique across a given HL7) — sequence did not ascend
- `ACK` seq 0 (Varies) — no message code derivable
- `RPI^I04` seq 0 (RPI_I01 and RPI_I04) — the table gives one trigger event two structures

## Source files

| File | SHA-256 |
|---|---|
| `V26_Appendix_A.pdf` | `0448250504325e91f253c8a5f5fb8dc6916fd5d898cfe9a5e692c75b3230eec3` |
| `V26_Appendix_B.pdf` | `943aec893fd4a0422744eac2ba44c7b3ba6591ac1120ecee45deb6f35f6e1988` |
| `V26_Appendix_C.pdf` | `d708cd184bc04d2d063aebf219078ca01d679f73ba2e0506ae117a11e608b0f6` |
| `V26_Appendix_D.pdf` | `bf801d125a34efb522b8e4646a44dff8353a66cf2812a2f5edfd145eb9d69bcf` |
| `V26_Appendix_E.pdf` | `01130e3b70c120812f2fb78ab528f2453f6ade8ef555e96b25713be1efb5f310` |
| `V26_CH01_Intro.pdf` | `2a5c9540a7c520129293f191982ea810fb62ffd4a50325116873011540f6fda4` |
| `V26_CH02A_DataTypes.pdf` | `5b44aee11f8416f0d032749580d65e065fed7cbf9c594115e4d2530008a272cb` |
| `V26_CH02B_Conformance.pdf` | `43944ae9c6cfaa7e25df0e391d30786c61be6a8bab81148f740074940f2524c3` |
| `V26_CH02_Control.pdf` | `1dc9160309ed97535fb683967bb087fb0049e2b8b25472fc6efb07e12c3ad0b3` |
| `V26_CH03_PatientAdmin.pdf` | `95205ed411e8c76d10af48398cd965b37257bb6bd599c6fe2058797b340ecc46` |
| `V26_CH04_Orders.pdf` | `a3e4a6bca754ec47cf2a00beee2bdd52721ac5aa7376fa286b726bfa34b5e51d` |
| `V26_CH05_Queries.pdf` | `9d388c45c8a8d302512ba4296fde6a7677ee25d3d5c462e2a87ec3e7e84a6533` |
| `V26_CH06_FinancialMngmt.pdf` | `574dedae4d3d99967658b6013e186dc5f3d9da62fdf6eecca7741782aea52cda` |
| `V26_CH07_Observations.pdf` | `97e142b67a715438c68a0d59929fddc2c529099f0390c28bb17620a275c2331e` |
| `V26_CH08_MasterFiles.pdf` | `6d8ef98db72a8474c35fcf4345abcaa7f73be98fdbc38236c42167986b524b3c` |
| `V26_CH09_MedRecords.pdf` | `2d1552be5106ebf111037783d0b14d51305e05cb28259e6b8b6df43eb2de5ee4` |
| `V26_CH10_Scheduling.pdf` | `f59db970fb570d4fcc19440fda43081d172f91d1ea57db5826df2df6c2b2f6ce` |
| `V26_CH11_PatientReferral.pdf` | `cdc35ac188068a2a88b29340e62c0d8834453e97d353de94f632bd570f5133b3` |
| `V26_CH12_PatientCare.pdf` | `ac13f62742b2f2f5223d5277a6dbaa8331bd59968fc57d21b93cb2aa9658e926` |
| `V26_CH13_ClinicalLabAuto.pdf` | `049e3175c58d4ff449cce9f1ce9a668ced7de2cc57c117f335366af881189ccc` |
| `V26_CH14_AppMngmt.pdf` | `546fed7c9d68c9793be32b3a75aebd859f539225cb0cbfd6599252a506cb8309` |
| `V26_CH15_PersMngmt.pdf` | `0c5f747d6ac03769266febe160f6376a28746518928b42408d94bf21b5a670fc` |
| `V26_CH16_eClaims.pdf` | `aee71424511ae9a4bd207dc7db7175b0241aadb4ab5caa1e20cb1f401da71b13` |
| `V26_CH17_MatMngmt.pdf` | `d291b60957d14cb94efef3799ed595ea852544c00b1afa9d9e8df9c81f0a0eca` |
