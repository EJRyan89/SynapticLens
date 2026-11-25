// Converts an IHE HL7v2xConformanceProfile into the compact structure the validator embeds.
//
// Usage:  node app/scripts/import-gazelle-profile.mjs <profile-id> <transaction> <Profile.xml> [--wildcard-event]
//   e.g.  node app/scripts/import-gazelle-profile.mjs iti-pdq ITI-21 \
//           standards/gazelle-iti-profiles/iti-pdq-ITI-21-QBP_Q22-Profile.xml
//
// **A second importer rather than a flag on `import-ihe-profile.mjs`, because the schema is a different one.**
// NIST/IGAMT publishes segment and data type *libraries* keyed by id, with the message structure referring into
// them, plus separate value set and constraint documents. IHE publishes one self-contained document per message
// (`HL7MessageProfileSchema.xsd`): the structure and the definitions are the same elements, component usage sits
// on the field rather than on a data type, and there are no constraints or value sets at all. The two readers
// have their output format in common and nothing else.
//
// `--wildcard-event` stores the profile under `*` in the event position, for a profile published once per
// trigger whose content does not vary by trigger — the acknowledgements, where all five ITI-8 exports normalise
// to one document. `IheMessageProfiles.Find` tries the exact key before the wildcard, so a trigger-specific
// profile still wins wherever one exists.
//
// The XML is walked with a tag tokenizer rather than an XML library, for the same reason the NIST importer is:
// dev-only, run once per upstream release, against machine-generated input whose shape is stable. **The
// tokenizer's recurring trap is the self-closing element** — `<Field …/>` as well as `<Field …>…</Field>` — so
// every pattern here matches both. Matching only the second runs on to the next closing tag and swallows what
// follows.
//
// **It refuses rather than warns.** An unknown element, an unknown usage code, a missing message identity, a
// structure smaller than the floor, or a header granting no licence that `docs/reference/licence-basis.md` does
// not cover writes nothing at all: a profile we cannot express must not end up looking like one we checked, and
// one nobody licensed must not end up looking like one somebody did.

import { createHash } from 'node:crypto'
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { basename, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const OUT_DIR = join(
  fileURLToPath(new URL('.', import.meta.url)),
  '../../src/SynapticLens.Hl7.Core/Resources/ihe-profiles',
)

/** The usage vocabulary the schema defines. Anything else is a profile this reader does not understand. */
const USAGE_CODES = new Set(['R', 'RE', 'C', 'CE', 'O', 'X', 'B', 'W'])

/** Elements this reader knows how to treat. An unknown one fails the import — see the header. */
const KNOWN_ELEMENTS = new Set([
  'HL7v2xConformanceProfile',
  'MetaData',
  'ImpNote',
  'UseCase',
  'Purpose',
  'Encodings',
  'Encoding',
  'DynamicDef',
  'HL7v2xStaticDef',
  'SegGroup',
  'Segment',
  'Field',
  'Component',
  'SubComponent',
  'Reference',
  'Description',
  'Predicate',
  'DataValues',
  'ExValue',
])

/** A structure smaller than this is a parse that went wrong, not a message worth embedding. */
const MINIMUM_SEGMENTS = 2

/** IHE's own grant, as the profiles that carry one state it in their header comment. */
const APACHE_NOTICE = /Licensed\s+under\s+the\s+Apache\s+License,\s+Version\s+2\.0/

/**
 * The unfilled template some of the INRIA-authored profiles carry where that grant belongs. Recognised by name so
 * that it is the *only* licence-less header admitted: `docs/reference/licence-basis.md` states why these are treated
 * as Apache-2.0, and that basis covers this placeholder and nothing else.
 */
const LICENCE_PLACEHOLDER = 'PLACE_HERE_LICENCE_TEXT'

/** XML entities resolved to the characters they stand for, innermost escape last. */
function decode(text) {
  return text
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&apos;/g, "'")
    .replace(/&#(\d+);/g, (_, code) => String.fromCodePoint(Number(code)))
    .replace(/&amp;/g, '&')
}

/** Attributes of one tag, e.g. `<Segment Name="MSH" Usage="R">`. */
function attrs(tag) {
  return Object.fromEntries(
    [...tag.matchAll(/([A-Za-z0-9]+)="([^"]*)"/g)].map((m) => [m[1], decode(m[2])]),
  )
}

function fail(message) {
  throw new Error(`${message} — nothing was written.`)
}

/** Every element name the document uses, so an unknown one can be refused before anything is read from it. */
function assertElementsKnown(xml) {
  const seen = new Set([...xml.matchAll(/<([A-Za-z0-9]+)[\s/>]/g)].map((m) => m[1]))
  const unknown = [...seen].filter((name) => !KNOWN_ELEMENTS.has(name)).sort()
  if (unknown.length > 0) {
    fail(`Profile carries elements this reader does not model: ${unknown.join(', ')}`)
  }
}

/**
 * How the profile's header licenses it: `apache` where it carries IHE's notice, `placeholder` where it carries the
 * unfilled template the licence basis covers. Anything else is refused — a profile nobody has granted us is not
 * one this reader can decide to redistribute.
 */
function licenceOf(xml) {
  const header = xml.slice(0, xml.indexOf('<HL7v2xConformanceProfile'))
  if (APACHE_NOTICE.test(header)) return 'apache'
  if (header.includes(LICENCE_PLACEHOLDER)) return 'placeholder'
  fail(
    'Profile header carries neither the Apache-2.0 notice nor the placeholder the licence basis covers',
  )
}

/** The one `<HL7v2xStaticDef>` body, which is where the message itself is defined. */
function staticDefOf(xml) {
  const open = /<HL7v2xStaticDef\b([^>]*)>/.exec(xml)
  if (!open) fail('Profile has no <HL7v2xStaticDef>')

  const end = xml.lastIndexOf('</HL7v2xStaticDef>')
  if (end < 0) fail('Profile has no </HL7v2xStaticDef>')

  const identity = attrs(`<x ${open[1]}>`)
  for (const key of ['MsgType', 'EventType', 'MsgStructID']) {
    if (!identity[key])
      fail(`<HL7v2xStaticDef> states no ${key}, so the message cannot be identified`)
  }

  return { identity, body: xml.slice(open.index + open[0].length, end) }
}

/**
 * The component usage a field states, in position order. One level only: the schema also allows
 * `<SubComponent>`, and the data type library that would otherwise carry that depth does not exist in this
 * format, so subcomponent usage is counted and dropped rather than half-modelled.
 */
function readComponents(fieldBody, counts) {
  const components = []
  for (const [, rest] of fieldBody.matchAll(/<Component\b([^>]*?)\/?>/g)) {
    const a = attrs(`<x ${rest}>`)
    if (!USAGE_CODES.has(a.Usage)) fail(`Component '${a.Name}' has usage '${a.Usage}'`)
    components.push({
      position: components.length + 1,
      usage: a.Usage,
      datatype: a.Datatype ?? null,
    })
  }

  counts.subcomponents += [...fieldBody.matchAll(/<SubComponent\b/g)].length
  return components
}

/**
 * The message structure as a tree, and the field usage of each segment in it.
 *
 * The two come out of one walk because this format states them in one place: a `<Segment>` element *is* both the
 * placement and the definition. Definition ids are therefore synthesized from the segment name, and a name
 * appearing twice takes a numbered suffix — which happens in the feed messages, where PID is defined once at the
 * top level and again inside a group, with different field usage each time. Keying both on `PID` would let one
 * silently answer for the other.
 */
function readMessage(body, counts) {
  const root = { children: [] }
  const stack = [root]
  const segments = {}

  const tags = body.matchAll(/<(\/?)(SegGroup|Segment)\b([^>]*?)(\/?)>/g)
  for (const m of tags) {
    const [, closing, kind, rest, selfClosing] = m
    if (closing) {
      if (kind === 'SegGroup') stack.pop()
      continue
    }

    const a = attrs(`<x ${rest}>`)
    if (!USAGE_CODES.has(a.Usage)) fail(`${kind} '${a.Name}' has usage '${a.Usage}'`)

    if (kind === 'SegGroup') {
      const group = {
        kind: 'group',
        usage: a.Usage,
        min: Number(a.Min),
        max: a.Max, // '*' for unbounded, so kept as written
        name: a.Name,
        children: [],
      }
      stack.at(-1).children.push(group)
      if (!selfClosing) stack.push(group)
      continue
    }

    // A segment's own body is everything up to its closing tag, which is where its fields are. Self-closing
    // means a segment with no field usage stated at all, which the schema allows.
    const ref = segments[a.Name] === undefined ? a.Name : `${a.Name}_${counts.next(a.Name)}`
    let fields = []
    if (!selfClosing) {
      const from = m.index + m[0].length
      const to = body.indexOf('</Segment>', from)
      const segmentBody = body.slice(from, to < 0 ? undefined : to)
      fields = [...segmentBody.matchAll(/<Field\b([^>]*?)(?:\/>|>([\s\S]*?)<\/Field>)/g)].map(
        (f, i) => {
          const fa = attrs(`<x ${f[1]}>`)
          if (!USAGE_CODES.has(fa.Usage)) fail(`Field ${a.Name}-${i + 1} has usage '${fa.Usage}'`)
          const components = readComponents(f[2] ?? '', counts)
          return {
            position: i + 1,
            usage: fa.Usage,
            datatype: fa.Datatype ?? null,
            ...(components.length > 0 ? { components } : {}),
          }
        },
      )
    }

    segments[ref] = { name: a.Name, fields }
    stack.at(-1).children.push({
      kind: 'segment',
      usage: a.Usage,
      min: Number(a.Min),
      max: a.Max,
      ref,
    })
  }

  return { structure: root.children, segments }
}

const [profileId, transaction, source, ...flags] = process.argv.slice(2)
if (!profileId || !transaction || !source) {
  fail(
    'Usage: import-gazelle-profile.mjs <profile-id> <transaction> <Profile.xml> [--wildcard-event]',
  )
}

const wildcardEvent = flags.includes('--wildcard-event')
const raw = readFileSync(source, 'utf8')
assertElementsKnown(raw)
const licence = licenceOf(raw)

const root = attrs(
  /<HL7v2xConformanceProfile\b([^>]*)>/.exec(raw)?.[0] ?? fail('Not a conformance profile'),
)
const meta = attrs(/<MetaData\b([^>]*)\/>/.exec(raw)?.[0] ?? fail('Profile has no <MetaData>'))
const dynamic = attrs(/<DynamicDef\b([^>]*)\/>/.exec(raw)?.[0] ?? '<x/>')
const { identity, body } = staticDefOf(raw)

const suffixes = {}
const counts = {
  subcomponents: 0,
  next: (name) => (suffixes[name] = (suffixes[name] ?? 1) + 1),
}
const { structure, segments } = readMessage(body, counts)

if (Object.keys(segments).length < MINIMUM_SEGMENTS) {
  fail(
    `Only ${Object.keys(segments).length} segment definitions were read; the floor is ${MINIMUM_SEGMENTS}`,
  )
}

const event = wildcardEvent ? '*' : identity.EventType
const messageType = `${identity.MsgType}^${event}^${identity.MsgStructID}`
const revision = `IHE ${meta.Version} (${meta.Status})`
const stem = `${profileId}-${transaction}-${identity.MsgType}_${wildcardEvent ? 'Varies' : identity.EventType}`

mkdirSync(OUT_DIR, { recursive: true })
writeFileSync(
  join(OUT_DIR, `${stem}.json`),
  JSON.stringify({ profileId, messageType, revision, structure, segments }, null, 1) + '\n',
  'utf8',
)

const fieldCount = Object.values(segments).reduce((n, s) => n + s.fields.length, 0)
const componentCount = Object.values(segments).reduce(
  (n, s) => n + s.fields.reduce((m, f) => m + (f.components?.length ?? 0), 0),
  0,
)

writeFileSync(
  join(OUT_DIR, `${stem}.provenance.md`),
  `# ${meta.Name} ${identity.MsgType}^${identity.EventType} — profile provenance

Generated by \`app/scripts/import-gazelle-profile.mjs\`; do not edit by hand. Re-generate with:

\`\`\`
node app/scripts/import-gazelle-profile.mjs ${profileId} ${transaction} \\
  standards/gazelle-iti-profiles/${basename(source)}${wildcardEvent ? ' --wildcard-event' : ''}
\`\`\`

## Source

The HL7 v2 conformance profile IHE publishes for this transaction, from the Gazelle test content repository
(<https://gitlab.inria.fr/gazelle/test-content/gazelle-hl7v2-validator-resources>), whose \`master\` branch holds
the profiles matching the IHE specifications. These are the profiles IHE's own validator judges Connectathon
messages with.

**Not NIST.** The PCD profiles beside these come from the NIST DEV/PCD tool, which publishes a different format
and no longer serves ITI at all — both of its PIX/PDQ hosts are gone, so this repository is the machine-readable
source that exists.

| | |
|---|---|
| Message | \`${messageType}\` |
| Transaction | ${transaction} |
| Profile | ${meta.Name} (${meta.OrgName}) |
| Profile version | ${meta.Version}, status **${meta.Status}** |
| HL7 version declared | ${root.HL7Version} |
| Profile type | ${root.ProfileType} |
| Role | ${identity.Role ?? 'not stated'} |
| Acknowledgement mode | ${dynamic.MsgAckMode ?? 'not stated'} (accept ${dynamic.AccAck ?? '—'}, application ${dynamic.AppAck ?? '—'}) |
| Source file | \`standards/gazelle-iti-profiles/${basename(source)}\` |
| SHA-256 of source | \`${createHash('sha256').update(readFileSync(source)).digest('hex')}\` |
| Segment definitions | ${Object.keys(segments).length} |
| Field usages kept | ${fieldCount} |
| Component usages kept | ${componentCount} |
| Subcomponent usages dropped | ${counts.subcomponents} |
| Imported | ${new Date().toISOString().slice(0, 10)} |

**The declared HL7 version is ${root.HL7Version} and this build serves v2.5.1 and v2.6.** v2.5.1 is v2.5 plus
errata, and the structure entries these messages are judged against were themselves sourced from v2.5.1
Chapter 3, so the catalogue records the profile as defined over v2.5.1 rather than claiming a version this build
does not hold. The profile's own status is **${meta.Status}**, which is recorded here rather than flattened: it
is the publisher's word about its own artefact.

**The acknowledgement mode above is not enforced.** \`DynamicDef\` states what a sender *requests*, not what a
message must carry, so neither profile pins MSH-15 or MSH-16 — a decision recorded as a literal in
\`ProfileAcknowledgementPinTests\`.

## Attribution

${
  licence === 'apache'
    ? `Copyright IHE International. Licensed under the **Apache License, Version 2.0**; the notice each profile carries
in its own header is reproduced in the stored source under \`standards/gazelle-iti-profiles/\`, and a copy of the
licence is at <http://www.apache.org/licenses/LICENSE-2.0>. Unlike the NIST exports beside them, these files are
copyrighted and permissively licensed rather than public domain, so the notice travels with them.`
    : `**This profile's header grants no licence.** Where its siblings carry IHE's Apache-2.0 notice, it reads "written
by the INRIA IHE-Development Team for IHE Europe" followed by the unfilled template \`${LICENCE_PLACEHOLDER}\`,
and the repository publishes no licence of its own. It is **treated as Apache-2.0** on the notice its siblings
carry — same publisher, same repository, same transaction — which is a decision rather than a grant, stated in
\`docs/reference/licence-basis.md\` with what would reverse it. The stored source under
\`standards/gazelle-iti-profiles/\` is kept verbatim, placeholder included, and a copy of the licence is at
<http://www.apache.org/licenses/LICENSE-2.0>.`
}

## Modification notice

A **format conversion and subset only** — no usage code, cardinality or name has been altered.

Kept: the message structure, and the field and component usage of every segment it places.

Dropped: \`ImpNote\`, \`UseCase\` and \`Reference\` prose; the example values; subcomponent usage${
    counts.subcomponents === 0 ? ' (none stated)' : ` (${counts.subcomponents} elements)`
  }; and the
acknowledgement mode, which is recorded above but enforced nowhere. This format carries no constraints and no
value set library, so nothing here feeds \`Profile-ConstraintViolated\` or \`Profile-CodeNotInValueSet\` — the
coded fields it names a table for are judged by the HL7 code tables already imported.

**Definition ids are synthesized**, because this format states the structure and the definitions in one element
rather than referring into a library: the id is the segment name, with a numbered suffix where one name is
defined more than once in the same message.
`,
  'utf8',
)

process.stdout.write(
  `${stem}: ${Object.keys(segments).length} segments, ${fieldCount} fields, ${componentCount} components` +
    `${counts.subcomponents > 0 ? `, ${counts.subcomponents} subcomponents dropped` : ''}\n`,
)
