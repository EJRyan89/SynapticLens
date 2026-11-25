# ANSI/HL7 V2.5.1-2007 published tables — provenance

`hl7-v251-segments.jsonl`, `-datatypes.jsonl`, `-structures.jsonl` and `-codes.jsonl` are
**derived data**, not hand-authored. Re-generate them with:

```
node app/scripts/import-hl7-tables.mjs "<directory holding V251_*.pdf>"
```

## Source

ANSI/HL7 V2.5.1-2007, obtained under HL7's no-cost licence.

**The source is deliberately absent from this repository and must stay so.** That licence forbids
redistribution; see the HL7 row in [`standards/README.md`](../../../standards/README.md), which is the
authoritative statement of what may be done with the text. Supply your own licensed copy's directory to re-run
the import. The per-file hashes below identify the edition these values were read from, so another copy can be
checked against it.

## What was imported

| | |
|---|---|
| Segments with a field table | 150 |
| Field definitions | 2103 |
| Data types with a component table | 77 |
| Component definitions | 425 |
| Segment ids in the Appendix A index | 151 |
| Index entries with no field table | 1 |
| Message structures (Table 0354) | 340 |
| HL7-defined code tables | 160 |
| Code values | 3042 |
| Range patterns | 5 |

**The code tables are read from Appendix A's consolidated Data Definition Tables, not from the chapters.** Both
renderings exist and the appendix is the better one: it repeats its column header on every page, every row
restates its own table number, and it classifies each table HL7-defined or user-defined in a column of its own.
The chapters have none of those properties, and HL7 prints with mirrored margins — so a chapter table whose
header row does not repeat is truncated at a page break with nothing to say so. Table 0396 shipped as a single
value that way.

The chapters are still read, purely to corroborate. Where the two disagree the appendix is taken and the
disagreement is listed here, because a disagreement is worth a reader's attention even when it is not worth
refusing the table over.

Tables the two readings differ on (10):

- `0003` — 0 value(s) the chapter reading missed; 2 the appendix does not carry (K31, Q31)
- `0070` — 215 value(s) the chapter reading missed
- `0119` — 45 value(s) the chapter reading missed
- `0207` — 0 value(s) the chapter reading missed; 1 the appendix does not carry (Not present)
- `0254` — 88 value(s) the chapter reading missed
- `0354` — 5 value(s) the chapter reading missed; 10 the appendix does not carry (ADT_A12, BRP_O30, MFR_M04, MFR_M05, MFR_M06)
- `0359` — 1 value(s) the chapter reading missed
- `0396` — 54 value(s) the chapter reading missed
- `0418` — 1 value(s) the chapter reading missed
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

- `ACK` seq 0 (Varies) — no message code derivable
- `MFR_M05` seq 0 (Mo5) — no message code derivable
- `OMN_O07` seq 0 (007) — no message code derivable
- `ORL_O22` seq 0 (022) — no message code derivable

## Source files

| File | SHA-256 |
|---|---|
| `V251_ANSI_Cover.pdf` | `2fadb5352c632c0cd2c9b46d4e02e7bd45703b3f4eb2bd8cb6be22d62f635c9a` |
| `V251_Appendix_A.pdf` | `4b9338d9d7727aca1f6eaa67e9facc30f474389f024760abdd32bd5219e06e9e` |
| `V251_Appendix_B.pdf` | `32465b6cc3b732efc8578a35cf9445d4731e9d8d6c05f45430c5720b0767edf9` |
| `V251_Appendix_C.pdf` | `cf97b4d141c47ad6ed5a91240630788f6759af4fce0be6ee39d3a9c4640f4127` |
| `V251_Appendix_D.pdf` | `539a27cd151b0e30f48ffc830b4d592e3d997ca9f47359b2881b9ef45d63a302` |
| `V251_Appendix_E.pdf` | `37692f6fa61d34dc5ed144f0284b173778902ea4b635d2eee2ef21eb30bd21eb` |
| `V251_CH01.pdf` | `713b1674968e1f66cc01b27bc67030d8f96f3196b62dd287215820266026c26c` |
| `V251_CH02.pdf` | `f9af5ba02eafd410a4a9e1b79f6451fc7a909e9fe2637c9a2164c40d214b3971` |
| `V251_CH02A.pdf` | `b8eb380dc2dfd5b075ef81e58ed7b3152dbbd142f77d3d4f83f3177f5816747b` |
| `V251_CH03.pdf` | `643f3a7e3467240cb55a88300302aa1a4cdbe215a5199dc5f0047863e773ed82` |
| `V251_CH04.pdf` | `32d7a0d24181d61092cd53fdef3572301cb389400d610ea6a79f9706a6cc3717` |
| `V251_CH05.pdf` | `4e9a60563052032613b2ee45cf8db740a8086f03da669fd4977326d69ac19306` |
| `V251_CH06.pdf` | `dca5e041d2bd1231c51b7acfe1654e8a5c9d1eeb7b7d9c540e197f79436f2ebd` |
| `V251_CH07.pdf` | `782c0aae18134be96c1af4fd0b0d5a6b316370aca953cb8a44d3a6290e599177` |
| `V251_CH08.pdf` | `c1fdbb6316e7de9d0e8accc0010771dfcc1f01dd85e7be1d36a397d6e11ba4fa` |
| `V251_CH09.pdf` | `50043b4a614d209d7d9964ad26541da9e18447b5319523a241f315eb0629480e` |
| `V251_CH10.pdf` | `c312f9ef72626ce46080b90ec23c28a2e0dfc6529a4d5523737f5d5d14fac5a5` |
| `V251_CH11.pdf` | `79e3dec447ac56ede0ab7311df5d8e5a8ad617e5f05cdeb6ccdffe6c90d7fa2d` |
| `V251_CH12.pdf` | `80612dae260262dc479c171dcea4e5c83070346e5f5ef902a7d54da65bb8f4b8` |
| `V251_CH13.pdf` | `7e378374344e3f50b2eed043d91b5dd667ace6775dce985fc79591510eb572a1` |
| `V251_CH14.pdf` | `09aa76834b14fd71183a1434477971473eff08e26b9e3c289c823476408aa753` |
| `V251_CH15.pdf` | `a7c451dcafdfb4b9f66d2e16cd719dc5776747e6af97d8b3fab9dfd2099e94c2` |
