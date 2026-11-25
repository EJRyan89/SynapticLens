# SynapticLens — Licence Basis for Bundled Data

_**Why each piece of bundled third-party data that carries no grant of its own is redistributed, and what would
reverse it.** It is written for a rights holder asking why their file ships. Data whose licence its own files
state needs no entry here: `standards/README.md` lists every source and its terms, and `LICENSE` says which of
them the MIT grant does not cover. This file holds the cases where redistribution rests on a judgement rather
than a grant — except the HL7-derived tables, whose basis `standards/README.md` states beside the seam that lets
them be removed._

## The unlicensed Gazelle PAM profiles are treated as Apache-2.0

IHE PAM's conformance profiles come from the same Gazelle test-content repository as PDQ's and PIX's
(<https://gitlab.inria.fr/gazelle/test-content/gazelle-hl7v2-validator-resources>, `master`). Those each open
with IHE's grant: "Copyright 2011 IHE International (http://www.ihe.net) Licensed under the Apache License,
Version 2.0". The repository itself publishes no licence — no `LICENSE` file, and none in its GitLab project
metadata.

Counted on 2026-09-15 over the 39 profiles PAM publishes under `PDS`/`PDC` [ITI-30] and `PES`/`PEC` [ITI-31]:

- **12 carry IHE's notice.** All seven of [ITI-30], and [ITI-31]'s `ADT_A01`, `ADT_A05`, `ADT_A10`, `ADT_A38` and
  `ACK_ALL`.
- **27 carry an unfilled template instead.** The other 26 [ITI-31] ADT profiles and `ADT_Z99` read "This HL7
  Message profile was written by the INRIA IHE-Development Team for IHE Europe PLACE_HERE_LICENCE_TEXT". No grant
  appears anywhere in them.

Taken strictly, a file with no grant is all rights reserved, so these 27 could not be redistributed. The licensed
copies under `IHE_FR/` are not a substitute: they are the French national extension, whose content differs from
the international profile being claimed.

**The basis:**

- **The 27 are treated as Apache-2.0, on the notice their siblings carry.** The publisher, repository, transaction
  and authoring team are the same, and the template's own wording names the slot where that notice belongs. This
  is an inference from intent, not a grant, and it is stated as one.
- **The placeholder is the only licence-less header admitted.** `app/scripts/import-gazelle-profile.mjs` classifies
  each header and refuses one with neither IHE's notice nor exactly this template, writing nothing. A profile
  arriving with no grant of any kind is a new question, not an extension of this answer.
- **Each generated provenance file says which case it is.** A placeholder profile's attribution states that its
  header grants no licence and points here, rather than claiming a notice the file does not carry. The stored
  source is kept verbatim, placeholder included.
- **The covered files are pinned by name.** `Architecture.Tests/GazelleProfilesStateTheirLicenceTests` lists the
  27 as literals and fails when a stored profile is neither licensed nor on that list, or when a provenance file
  and its source disagree about which case it is — so the basis cannot quietly widen to a file it was not taken
  about.

**What it buys:** every trigger [ITI-31] defines is fully checked. Shipping only the twelve licensed profiles is
the alternative, and it remains the fallback: the catalogue would still list all 31 message types from the public
Technical Framework, and the unlicensed 26 would fall back to base-HL7 checking, as ACM's `ORA^R41^ORA_R41` does.

**What reverses it:** IHE or INRIA stating that these files are *not* Apache-2.0, or a request to remove them. The
reversal is that fallback — delete the 27 sources and their resources, keep the catalogue's message types, and let
the importer's refusal stand. If Gazelle fills the template in, re-importing updates each provenance file and this
entry is removed.
