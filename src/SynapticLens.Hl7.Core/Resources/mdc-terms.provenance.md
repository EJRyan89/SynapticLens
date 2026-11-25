# MDC term set — provenance

`mdc-terms.jsonl` is **derived data**, not hand-authored. Re-generate it with:

```
node app/scripts/import-mdc-terms.mjs standards/nist-rtmms/rtmms_terms_expanded_2024-12-04.xlsx
```

**Run it from a shell where `unzip` is on PATH** — Git Bash on Windows, where it ships as `/usr/bin/unzip`;
PowerShell does not have it and the script exits with `spawnSync unzip ENOENT` before writing anything. The
reader shells out rather than taking a dependency, for the reason given at the top of the script.

## Source

The ISO/IEEE 11073 (MDC) nomenclature, obtained from the **Rosetta Terminology Mapping Management System
(RTMMS)** operated by the National Institute of Standards and Technology, which publishes the nomenclature under a
royalty-free agreement with the IEEE Standards Association.

| | |
|---|---|
| Source release | December 2024 |
| Source file | `standards/nist-rtmms/rtmms_terms_expanded_2024-12-04.xlsx` |
| SHA-256 of source | `44764c20e32acb595da7c3ef33a7bac22d7eef10c3ee6e47619e195eaceaed4a` |
| Terms | 48287 |
| Terms with more than one reference id | 6703 |
| Cells with a `(Preferred)` annotation stripped | 127 |
| Terms with a usable unit list | 3497 |
| Terms whose units could not be resolved | 14 |
| Units with a UCUM spelling | 443 |
| Units whose reference id resolved to no single term | 2 |
| Placeholder (`◊`) spellings dropped | 900 |
| Units left with no spelling once it was dropped | 0 |
| Rows whose UOM_MDC and UOM_UCUM disagreed in length | 0 |
| Terms with an enumerated value set | 351 |
| Terms with a body-site list | 158 |
| Reference ids naming more than one term | 4033 |
| Terms whose body-site columns disagree | 15 |
| Imported | 2026-09-07 |

RTMMS identifies this release only as **December 2024**; no more precise publication date is published, so the
day component in the file name should not be relied on as one. The SHA-256 above is what actually identifies
which export is in use.

RTMMS publishes new exports **infrequently**, so a release date well in the past does not imply this set is
stale — check whether a newer export exists before assuming it needs refreshing.

## Attribution

Republished courtesy of the National Institute of Standards and Technology.

NIST states that works produced at NIST are generally not subject to copyright protection in the United States
(17 U.S.C. § 105), and grants the public a non-exclusive, perpetual, paid-up, royalty-free, worldwide right to
reprint such works, including in derivative works. See
[NIST's copyright, fair use and licensing statements](https://www.nist.gov/open/copyright-fair-use-and-licensing-statements-srd-data-software-and-technical-series-publications).

## Modification notice

NIST asks that derived works record what was changed. This file set is a **format conversion and subset only** —
no term, code, unit, value or status has been altered. The importer extracts six columns (`CF_CODE10`,
`RefID`, `Status`, `UOM_MDC`, `EnumValCF_CODE10s`, `BodySiteCF_CODE10s`) from every sheet carrying that
header — the ISO/IEEE 11073 partition sheets plus the proposed/withdrawn/deprecated term sheets — and writes them
as JSON Lines sorted by code. A seventh, `BodySiteRefIDs`, is read but not kept: it is compared against the
body-site codes and the disagreement count reported above.

Five conversions are worth stating, since none is a straight copy:

- **Cells are located by column reference.** Each cell is placed at the column its `r` attribute names, not at
  its position among the cells present, because the workbook writes empty cells self-closing (`<c r="F6" />`)
  and a position-counted read shifts every later column left.
- **Reference ids are collected, not chosen.** A code may appear on several rows under different reference ids;
  every one is kept, sorted. Nothing is discarded as a duplicate.
- **A reference id naming more than one term resolves to nothing.** Reference ids are not unique keys — the count
  is in the table above — so resolving one by read order lets the row order in the workbook decide which term a
  unit belongs to. An ambiguous id is treated as unresolvable and handled by the rule below.
- **Units are normalised to codes, or omitted.** The `UOM_MDC` column states units both as numeric codes and as
  reference ids; both are resolved to the numeric code. A term with any entry that resolves to neither — including
  one that resolves ambiguously — is emitted **without** a unit list rather than with a partial one, so a partial
  set can never reject a unit the nomenclature does list.
- **Body sites are taken from the resolved column, and the other is used to check it.** `BodySiteCF_CODE10s`
  already states each permitted site as a code; `BodySiteRefIDs` states the same list as reference ids. The
  codes are kept and the reference ids resolved only to compare the two, with the disagreement count reported
  above. **The literal `0` is a placeholder rather than a site** and is dropped from both: most non-empty
  body-site cells contain nothing else, and reading them as data would give those terms a list of `[0]` that
  every real site violates.
- **Enumerated values are copied, not normalised.** `EnumValCF_CODE10s` already states each permitted value as a
  code, and every one names a term in this same workbook, so the entries are parsed and sorted with no resolution
  step. Non-numeric entries would be skipped; this export has none.

- **UCUM spellings are read as a pairing, and belong to the unit rather than to the term stating it.**
  `UOM_UCUM` runs parallel to `UOM_MDC`: newlines separate units and entry *i* of one names entry *i* of the
  other, while spaces separate several acceptable spellings of the *one* unit beside them
  (`MDC_DIM_BEAT_PER_MIN` is `{beat}/min {beats}/min 1/min /min`, often written twice in the cell). Position
  is the only thing joining a spelling to a unit, so a row whose two columns hold different numbers of entries
  is skipped whole rather than zipped as far as the shorter — the count is above. The lozenge `◊`
  is RTMMS's mark for *no UCUM spelling* and is dropped, as the literal `0` is dropped from the body sites.
  The spellings are then keyed by the unit's **code**, through the same index and the same ambiguity rule the
  unit lists use.

Columns the workbook also carries (synonyms, and the body-site descriptions, part codes and groups — the last
two being the same sites in another notation and as labels) are not extracted.

`UNIT_GROUPS` is not extracted either, and that one is a decision rather than a gap: it names a set of units
that the row's own `UOM_MDC` already states in full, so consuming it would restate a constraint
`MDC-UnitNotListedForMetric` already enforces. `docs/reference/design.md` carries the measurement.

## Status distribution

- Published: 46448
- Provisional (10103): 998
- Published from RTMMSv1 coded term table: 293
- Deprecated: 221
- Rejected: 150
- Withdrawn (Pending Ballot): 86
- Withdrawn: 43
- Provisional: 31
- Published (10101:2019 Annex C): 8
- Accepted: 5
- Provisional / Pre-ballot (10101b): 4
