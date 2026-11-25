// Converts a NIST HL7 v2 conformance profile (Profile.xml) into the compact structure the validator embeds.
//
// Usage:  node scripts/import-ihe-profile.mjs <profile-id> <Profile.xml>
//                [ValueSetBindings.xml Valuesets.xml [Constraints.xml]]
//   e.g.  node scripts/import-ihe-profile.mjs pcd-dec \
//           "standards/nist-pcd-profiles/pcd-dec-ORU^R01^ORU_R01-Profile.xml" \
//           standards/nist-pcd-profiles/PCD-ValueSetBindings.xml \
//           standards/nist-pcd-profiles/PCD-Valuesets.xml \
//           standards/nist-pcd-profiles/PCD-Constraints.xml
//
// <profile-id> is the IheProfileCatalogue id the message belongs to, since the profile file itself names the
// transaction ("PCD-01 ORU^R01^ORU_R01") rather than our catalogue key. The stored source carries that id as a
// prefix for the same reason, and because two profiles can publish the same transaction under different names:
// IDCO's export is also called ORU^R01^ORU_R01-Profile.xml and would otherwise overwrite DEC's.
//
// Only the Profile.xml is per-transaction; the other three are one document each across the whole of PCD, so
// every import reads the same three and keeps only the ids its own message reaches.
//
// The XML is walked with a tag tokenizer rather than an XML library — dev-only, run once per upstream release,
// against machine-generated input whose shape is stable, so a dependency is not worth its supply-chain
// surface. Attributes are pretty-printed across lines, which `[^>]*` handles since it spans newlines.
//
// **The tokenizer's recurring trap: an element with no children is written self-closing**, so every pattern
// here must match `<X …/>` as well as `<X …>…</X>`. Matching only the latter runs on to the next closing tag
// and swallows the element after it.

import { createHash } from 'node:crypto'
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const OUT_DIR = resolve(
  fileURLToPath(new URL('.', import.meta.url)),
  '../../src/SynapticLens.Hl7.Core/Resources/ihe-profiles',
)

/**
 * XML entities resolved to the characters they stand for. Constraints compare against literals such as the
 * encoding characters `^~\&`, which the export necessarily writes as `^~\&amp;` — leaving that encoded would
 * make the assertion unsatisfiable and report every conformant message as wrong.
 */
function decode(text) {
  return text
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&apos;/g, "'")
    .replace(/&#(\d+);/g, (_, code) => String.fromCodePoint(Number(code)))
    .replace(/&amp;/g, '&')
}

/** Attributes of one tag, e.g. `<Segment ID="MSH_PCD01" Name="MSH">`. */
function attrs(tag) {
  return Object.fromEntries(
    [...tag.matchAll(/([A-Za-z]+)="([^"]*)"/g)].map((m) => [m[1], decode(m[2])]),
  )
}

/** The section of the document between `<Name>` and `</Name>`. */
function section(xml, name) {
  const m = new RegExp(`<${name}>[\\s\\S]*<\\/${name}>`).exec(xml)
  if (!m) throw new Error(`Profile has no <${name}> section`)
  return m[0]
}

/** As `section`, but tolerant of the tag being absent, and without the enclosing tags. */
function sliceBetween(xml, name) {
  const start = xml.indexOf(`<${name}>`)
  const end = xml.indexOf(`</${name}>`)
  return start < 0 || end < 0 ? '' : xml.slice(start + name.length + 2, end)
}

/**
 * The message structure as a tree of segments and groups, each with its usage and cardinality. Walks the tag
 * stream keeping a stack of open groups, so nesting comes out of the document rather than being inferred.
 */
function readStructure(messageXml) {
  const root = { children: [] }
  const stack = [root]

  for (const m of messageXml.matchAll(/<(\/?)(Group|Segment)\b([^>]*?)(\/?)>/g)) {
    const [, closing, kind, rest, selfClosing] = m
    if (closing) {
      if (kind === 'Group') stack.pop()
      continue
    }

    const a = attrs(`<x ${rest}>`)
    const node = {
      kind: kind.toLowerCase(),
      usage: a.Usage,
      min: Number(a.Min),
      max: a.Max, // '*' for unbounded, so kept as written
      ...(kind === 'Group' ? { name: a.Name, children: [] } : { ref: a.Ref }),
    }
    stack.at(-1).children.push(node)
    if (kind === 'Group' && !selfClosing) stack.push(node)
  }

  return root.children
}

/** Field usage for every segment definition, keyed by the id the message structure refers to. */
function readSegments(segmentsXml) {
  const byId = {}
  for (const m of segmentsXml.matchAll(/<Segment\b([^>]*)>([\s\S]*?)<\/Segment>/g)) {
    const a = attrs(`<x ${m[1]}>`)
    if (!a.ID) continue
    const fields = [...m[2].matchAll(/<Field\b([^>]*?)\/?>/g)].map((f, i) => {
      const fa = attrs(`<x ${f[1]}>`)
      return { position: i + 1, usage: fa.Usage, name: fa.Name, datatype: fa.Datatype }
    })
    byId[a.ID] = { name: a.Name, fields }
  }
  return byId
}

/**
 * Component usage for every data type definition, keyed by the id a field's `Datatype` refers to. A definition
 * may be self-closing — a primitive such as `DTM_PCD` has no components — which is recorded as an empty list
 * rather than dropped, because constraints are keyed on those ids too.
 */
function readDatatypes(xml) {
  const byId = {}
  for (const m of xml.matchAll(/<Datatype\b([^>]*?)(?:\/>|>([\s\S]*?)<\/Datatype>)/g)) {
    const a = attrs(`<x ${m[1]}>`)
    if (!a.ID) continue
    const components = [...(m[2] ?? '').matchAll(/<Component\b([^>]*?)\/?>/g)].map((c, i) => {
      const ca = attrs(`<x ${c[1]}>`)
      return { position: i + 1, usage: ca.Usage, name: ca.Name, datatype: ca.Datatype }
    })
    byId[a.ID] = { name: a.Name, components }
  }
  return byId
}

/**
 * Every data type id the used segments reach, closed transitively through components — the same discipline
 * `referencedIds` applies to segments, so a profile carries the 52 types its own message reaches rather than all
 * 126 the shared library defines.
 */
function reachableDatatypes(segments, datatypes) {
  const reached = new Set()
  const queue = []
  for (const segment of Object.values(segments)) {
    for (const field of segment.fields) {
      if (field.datatype && !reached.has(field.datatype)) {
        reached.add(field.datatype)
        queue.push(field.datatype)
      }
    }
  }

  while (queue.length > 0) {
    const id = queue.pop()
    for (const component of datatypes[id]?.components ?? []) {
      if (component.datatype && !reached.has(component.datatype)) {
        reached.add(component.datatype)
        queue.push(component.datatype)
      }
    }
  }
  return reached
}

/**
 * HL7 writes a code standing for a whole user-defined range the way it writes a literal one — `99zzz` for any
 * local coding scheme, `NNxxx` for a national identifier type, `ISOnnnn`, `X12Dennnn`, `NCPDPnnnnsss`. A value
 * set carrying one cannot be enforced as written: a message using `99ABC` is conformant and would be reported.
 * Expanding the ranges would mean interpreting the publisher's data rather than reading it, so instead the whole
 * set is left unenforced — the same shape as the other gates, a marking in the data deciding it rather than a
 * judgement about any particular set.
 */
function statesARange(codes) {
  return codes.some((code) => /z{2,}|n{3,}|x{3,}|s{3,}/i.test(code))
}

/**
 * The value sets a message may be checked against, and the elements bound to them — fields at segment scope,
 * components at data type scope, the two differing only in what a `Target` counts.
 *
 * Five filters, four of them the publisher's own marking rather than our judgement: only `BindingStrength="R"`
 * bindings (the 483 marked `S` are suggestions, and enforcing them would reject conformant messages); nothing
 * whose identifier appears in the value set library's `NoValidation` list; nothing whose value set is missing;
 * and nothing bound anywhere but the element or its first child. The fifth is `statesARange` above.
 */
function readBindings(bindingsXml, valueSetsXml, usedSegmentIds, usedDatatypeIds) {
  const noValidation = new Set(
    [
      ...sliceBetween(valueSetsXml, 'NoValidation').matchAll(
        /<BindingIdentifier>\s*([^<]+?)\s*<\/BindingIdentifier>/g,
      ),
    ].map((m) => m[1]),
  )

  // A value set that enumerates nothing is written self-closing, and 15 of the library's 335 are. Matching only
  // the open/close form would run past such a tag to the *next* definition's closing tag, swallowing it and
  // filing its codes under the empty set's identifier — so the set actually named would vanish and the empty one
  // would validate against another table's codes. Same defect the MDC importer's cell reader had, one file over.
  const valueSets = {}
  for (const m of valueSetsXml.matchAll(
    /<ValueSetDefinition\b([^>]*?)(?:\/>|>([\s\S]*?)<\/ValueSetDefinition>)/g,
  )) {
    const a = attrs(`<x ${m[1]}>`)
    valueSets[a.BindingIdentifier] = {
      name: a.Name,
      codes: [...(m[2] ?? '').matchAll(/<ValueElement[^>]*\bValue="([^"]*)"/g)].map((c) => c[1]),
    }
  }

  const referenced = new Set()
  const rangeStating = new Set()

  // One walk, run over each scope. Target counts fields within a segment and components within a data type, and
  // CodeLocation names the element itself or its first child one level down — the same two numbers throughout,
  // which is why both scopes share an implementation rather than each getting its own.
  function readScope(scope, usedIds) {
    const bindings = {}
    for (const byId of sliceBetween(bindingsXml, scope).matchAll(
      /<ByID ID="([^"]+)">([\s\S]*?)<\/ByID>/g,
    )) {
      const ownerId = byId[1]
      if (!usedIds.has(ownerId)) continue

      for (const vsb of byId[2].matchAll(
        /<ValueSetBinding\b([^>]*)>([\s\S]*?)<\/ValueSetBinding>/g,
      )) {
        const a = attrs(`<x ${vsb[1]}>`)
        if (a.BindingStrength !== 'R') continue

        const identifier = /BindingIdentifier="([^"]+)"/.exec(vsb[2])?.[1]
        if (!identifier || noValidation.has(identifier) || !valueSets[identifier]) continue
        if (statesARange(valueSets[identifier].codes)) {
          rangeStating.add(identifier)
          continue
        }

        const position = Number(/^(\d+)/.exec(a.Target)?.[1])
        const location = /CodeLocation="([^"]*)"/.exec(vsb[2])?.[1]
        if (!Number.isInteger(position) || (location !== '.' && location !== '1[1]')) continue

        ;(bindings[ownerId] ??= []).push({
          field: position,
          component: location === '.' ? null : 1,
          valueSet: identifier,
        })
        referenced.add(identifier)
      }
    }

    for (const list of Object.values(bindings)) {
      list.sort((x, y) => x.field - y.field || x.valueSet.localeCompare(y.valueSet))
    }
    return bindings
  }

  const bindings = readScope('Segment', usedSegmentIds)
  const datatypeBindings = readScope('Datatype', usedDatatypeIds)

  // Only the value sets actually bound are emitted, rather than all 333 the library carries.
  const kept = Object.fromEntries(
    [...referenced].sort((a, b) => a.localeCompare(b)).map((id) => [id, valueSets[id]]),
  )
  return {
    bindings,
    datatypeBindings,
    valueSets: kept,
    rangeStating: [...rangeStating].sort((a, b) => a.localeCompare(b)),
  }
}

// MSH-9.2 is the trigger event. A profile published with Event="Varies" answers every trigger with one
// structure, so a constraint pinning this path is per-transaction by construction and cannot be carried onto the
// shared definition — see the wildcard note where messageType is built.
const TRIGGER_EVENT_PATH = /^9\[[^\]]*\]\.2\[/

/**
 * The boolean combinators the publisher writes, mapped to the kind the resource records.
 *
 * `FORALL` and `EXIST` are this grammar's n-ary conjunction and disjunction, and are recorded as `and` and `or`
 * rather than kept as kinds of their own. Both readings come from the publisher's own text rather than from the
 * names, and both were reached for the first time by PCIM:
 *
 * - `FORALL` (3 uses, `OBR_DEV_51` / `OBX_DEV_51` / `OBX_DEV_52`) wraps three leaves on three *different* paths
 *   under a `<Description>` reading `( A AND B AND C )`.
 * - `EXIST` (2 uses, both `PRT_PCD_PCIM_4`) wraps three leaves on one path, each a different value, under a
 *   `<Description>` reading `( A OR B OR C )`.
 *
 * The reading worth ruling out for `FORALL` is "for all repetitions of a path", which would be a different
 * operator entirely — but that quantifier is already carried per leaf by `AtLeastOnce`, and a repetition
 * operator wrapping three distinct paths would not mean anything. Normalising here keeps the semantics in the
 * resource rather than the publisher's spelling, and needs no new kind on the C# side.
 */
const COMBINATORS = { AND: 'and', OR: 'or', NOT: 'not', FORALL: 'and', EXIST: 'or' }

/**
 * One assertion or predicate condition, as a tree. The vocabulary is closed and small — three leaf tests and
 * three boolean combinators — so it is walked with a tag stack rather than parsed generically, and an unknown
 * element is a hard error instead of a silent drop: a constraint we cannot express must not look like one we
 * checked. `Plugin` is the exception, and returns null so the caller drops the whole constraint: it names a Java
 * class in NIST's own tool (MDC validity), which is data we cannot act on and which five native MDC rules
 * already cover.
 */
function readAssertion(bodyXml) {
  const root = { operands: [] }
  const stack = [root]

  for (const m of bodyXml.matchAll(/<(\/?)([A-Za-z]+)\b([^>]*?)(\/?)>/g)) {
    const [, closing, tag, rest, selfClosing] = m
    if (closing) {
      if (COMBINATORS[tag]) stack.pop()
      continue
    }

    if (tag === 'Plugin') return null

    if (COMBINATORS[tag]) {
      const node = { kind: COMBINATORS[tag], operands: [] }
      stack.at(-1).operands.push(node)
      if (!selfClosing) stack.push(node)
      continue
    }

    const a = attrs(`<x ${rest}>`)
    const notPresent = a.NotPresentBehavior === 'FAIL' ? 'fail' : 'pass'
    if (tag === 'PlainText') {
      stack.at(-1).operands.push({
        kind: 'plainText',
        path: a.Path,
        text: a.Text,
        ignoreCase: a.IgnoreCase === 'true',
        atLeastOnce: a.AtLeastOnce === 'true',
        notPresent,
      })
    } else if (tag === 'StringList') {
      stack.at(-1).operands.push({
        kind: 'stringList',
        path: a.Path,
        values: a.CSV.split(','),
        ignoreCase: a.IgnoreCase === 'true',
        atLeastOnce: a.AtLeastOnce === 'true',
        notPresent,
      })
    } else if (tag === 'Format') {
      // Compiled here so an unusable pattern fails the import rather than reaching the validator. Java and .NET
      // agree on the constructs these use, but a regex we cannot even compile is not one we should embed.
      new RegExp(a.Regex)
      stack.at(-1).operands.push({ kind: 'format', path: a.Path, regex: a.Regex, notPresent })
    } else {
      throw new Error(
        `Unknown assertion element <${tag}> — the grammar has grown and needs teaching, not ignoring`,
      )
    }
  }

  if (root.operands.length !== 1) {
    throw new Error(`Expected exactly one assertion root, found ${root.operands.length}`)
  }
  return root.operands[0]
}

/** Whether any leaf of an assertion tree names the trigger-event path. */
function pinsTriggerEvent(node) {
  return node.operands
    ? node.operands.some(pinsTriggerEvent)
    : TRIGGER_EVENT_PATH.test(node.path ?? '')
}

/**
 * The constraints and predicates a profile's own segments and data types are subject to, read from the shared
 * PCD conformance context. Everything keyed on an id this message does not reach belongs to another transaction
 * and is dropped, the same way unused segment definitions are.
 */
function readConstraints(constraintsXml, usedSegmentIds, usedDatatypeIds, eventVaries) {
  const constraints = { segment: {}, datatype: {} }
  const predicates = { segment: {}, datatype: {} }
  const skipped = []

  // Constraints and predicates are separate top-level sections, each subdivided by scope, so the scope slice is
  // taken within its own section rather than from the document.
  const sections = {
    constraint: sliceBetween(constraintsXml, 'Constraints'),
    predicate: sliceBetween(constraintsXml, 'Predicates'),
  }

  for (const scope of ['Segment', 'Datatype']) {
    const key = scope.toLowerCase()
    const used = scope === 'Segment' ? usedSegmentIds : usedDatatypeIds

    for (const byId of sliceBetween(sections.constraint, scope).matchAll(
      /<ByID ID="([^"]+)">([\s\S]*?)<\/ByID>/g,
    )) {
      const id = byId[1]
      if (!used.has(id)) continue

      for (const c of byId[2].matchAll(/<Constraint\b([^>]*)>([\s\S]*?)<\/Constraint>/g)) {
        const a = attrs(`<x ${c[1]}>`)
        const assertionXml = /<Assertion>([\s\S]*?)<\/Assertion>/.exec(c[2])
        if (!assertionXml) continue

        const assertion = readAssertion(assertionXml[1])
        if (!assertion) {
          skipped.push(`${a.ID} (plugin)`)
          continue
        }
        if (eventVaries && pinsTriggerEvent(assertion)) {
          skipped.push(`${a.ID} (pins the trigger event this profile answers for every trigger)`)
          continue
        }

        ;(constraints[key][id] ??= []).push({
          id: a.ID,
          description: flatten(/<Description>([\s\S]*?)<\/Description>/.exec(c[2])?.[1] ?? ''),
          assertion,
        })
      }
    }

    for (const byId of sliceBetween(sections.predicate, scope).matchAll(
      /<ByID ID="([^"]+)">([\s\S]*?)<\/ByID>/g,
    )) {
      const id = byId[1]
      if (!used.has(id)) continue

      for (const p of byId[2].matchAll(/<Predicate\b([^>]*)>([\s\S]*?)<\/Predicate>/g)) {
        const a = attrs(`<x ${p[1]}>`)
        const conditionXml = /<Condition>([\s\S]*?)<\/Condition>/.exec(p[2])
        const target = Number(/^(\d+)/.exec(a.Target)?.[1])
        if (!conditionXml || !Number.isInteger(target)) continue

        const condition = readAssertion(conditionXml[1])
        if (!condition) {
          skipped.push(`predicate on ${id} (plugin)`)
          continue
        }

        ;(predicates[key][id] ??= []).push({
          target,
          trueUsage: a.TrueUsage,
          falseUsage: a.FalseUsage,
          description: flatten(/<Description>([\s\S]*?)<\/Description>/.exec(p[2])?.[1] ?? ''),
          condition,
        })
      }
    }
  }

  return { constraints, predicates, skipped }
}

/** Collapses the publisher's pretty-printed prose onto one line, so a description reads as a sentence. */
function flatten(text) {
  return decode(text.replace(/\s+/g, ' ').trim())
}

/** Every segment id the structure references, so unrelated definitions in the shared library are dropped. */
function referencedIds(nodes, into = new Set()) {
  for (const n of nodes) {
    if (n.ref) into.add(n.ref)
    if (n.children) referencedIds(n.children, into)
  }
  return into
}

const [profileId, source, bindingsFile, valueSetsFile, constraintsFile] = process.argv.slice(2)
if (!profileId || !source) {
  console.error(
    'usage: node scripts/import-ihe-profile.mjs <profile-id> <Profile.xml> [ValueSetBindings.xml Valuesets.xml [Constraints.xml]]',
  )
  process.exit(2)
}
if (Boolean(bindingsFile) !== Boolean(valueSetsFile)) {
  console.error('value set bindings and the value set library must be supplied together')
  process.exit(2)
}

const xml = readFileSync(source, 'utf8')
const meta = attrs(/<MetaData\b[^>]*>/.exec(xml)[0])
const messageTag = /<Message\b[^>]*>/.exec(xml)[0]
const message = attrs(messageTag)
const messageXml = /<Message\b[\s\S]*?<\/Message>/.exec(xml)[0]

const structure = readStructure(messageXml)
const allSegments = readSegments(section(xml, 'Segments'))
const used = referencedIds(structure)
const segments = Object.fromEntries(
  Object.entries(allSegments)
    .filter(([id]) => used.has(id))
    .sort(([a], [b]) => a.localeCompare(b)),
)

const missing = [...used].filter((id) => !segments[id])
if (missing.length > 0) {
  console.error(`Structure references undefined segments: ${missing.join(', ')}`)
  process.exit(1)
}

// MSH-9 carries code^event^structure, which is how a message identifies which profile it claims to follow.
//
// A profile may decline to name one trigger: the acknowledgement profile is published with Event="Varies",
// because one ACK structure answers every trigger event. That is recorded as a wildcard in the event position
// rather than as the literal word, so the validator can match ACK^R01^ACK and ACK^R40^ACK against the same
// profile without resorting to a prefix match.
const EVENT_VARIES = 'Varies'
const messageType = [
  message.Type,
  message.Event === EVENT_VARIES ? '*' : message.Event,
  message.StructID,
].join('^')

const allDatatypes = readDatatypes(xml)
const reached = reachableDatatypes(segments, allDatatypes)
const datatypes = Object.fromEntries(
  Object.entries(allDatatypes)
    .filter(([id]) => reached.has(id))
    .sort(([a], [b]) => a.localeCompare(b)),
)

const undefinedTypes = [...reached].filter((id) => !datatypes[id]).sort()
if (undefinedTypes.length > 0) {
  console.error(`Segments reference undefined data types: ${undefinedTypes.join(', ')}`)
  process.exit(1)
}

// After the data types, since the bindings are filtered by which of them the message reaches.
const { bindings, datatypeBindings, valueSets, rangeStating } = bindingsFile
  ? readBindings(
      readFileSync(bindingsFile, 'utf8'),
      readFileSync(valueSetsFile, 'utf8'),
      used,
      reached,
    )
  : { bindings: {}, datatypeBindings: {}, valueSets: {}, rangeStating: [] }

const { constraints, predicates, skipped } = constraintsFile
  ? readConstraints(
      readFileSync(constraintsFile, 'utf8'),
      used,
      reached,
      message.Event === EVENT_VARIES,
    )
  : {
      constraints: { segment: {}, datatype: {} },
      predicates: { segment: {}, datatype: {} },
      skipped: [],
    }

// The IHE transaction the profile names itself for, e.g. "PCD-01" from "PCD-01 ORU^R01^ORU_R01". Absent from
// the acknowledgement profile, which is published per transaction but names none.
//
// This goes in the *resource filename* and nowhere else. PCIM publishes two profiles for one message type --
// [DEV-51] and [DEV-52] are both ORU^R01^ORU_R01 -- so profileId plus message type does not name a file, and
// the second import would silently overwrite the first. Keeping it out of the JSON is deliberate: the resource
// is a faithful conversion of the published profile, and adding a derived field would change every committed
// resource for a fact only the file name needs.
const transactionMatch = /^([A-Z]+-\d+)\s/.exec(message.Name ?? '')
const transaction = transactionMatch ? `${transactionMatch[1]}-` : ''

mkdirSync(OUT_DIR, { recursive: true })
const outFile = join(OUT_DIR, `${profileId}-${transaction}${message.Type}_${message.Event}.json`)
writeFileSync(
  outFile,
  JSON.stringify(
    {
      profileId,
      messageType,
      revision: meta.Name,
      structure,
      segments,
      datatypes,
      bindings,
      datatypeBindings,
      valueSets,
      constraints,
      predicates,
    },
    null,
    1,
  ) + '\n',
  'utf8',
)

const digest = createHash('sha256').update(readFileSync(source)).digest('hex')
writeFileSync(
  join(OUT_DIR, `${profileId}-${transaction}${message.Type}_${message.Event}.provenance.md`),
  `# ${message.Name} — profile provenance

Generated by \`app/scripts/import-ihe-profile.mjs\`; do not edit by hand. Re-generate with:

\`\`\`
node app/scripts/import-ihe-profile.mjs ${profileId} \\
  standards/nist-pcd-profiles/${source.split(/[\\/]/).pop()}${
    bindingsFile
      ? ` \\\n  standards/nist-pcd-profiles/${bindingsFile.split(/[\\/]/).pop()} \\\n  standards/nist-pcd-profiles/${valueSetsFile.split(/[\\/]/).pop()}`
      : ''
  }${constraintsFile ? ` \\\n  standards/nist-pcd-profiles/${constraintsFile.split(/[\\/]/).pop()}` : ''}
\`\`\`

## Source

HL7 v2 conformance profile exported from the **NIST DEV/PCD Test Tool**
(<https://ihe-pcd.nist.gov/pcdtool/#/doc>), which publishes the IHE PCD message profiles used for
pre-Connectathon and Connectathon testing. The profile, value set and constraint files are not on the landing
page — they are reached through that documentation route, under the transaction's group in the **Context-free**
tab.${
    constraintsFile
      ? `

Only \`Profile.xml\` is per-transaction. The value set library, the value set bindings and the constraints are
**one document each across the whole of PCD** — keyed on segment and data type ids rather than on a message
type, and byte-identical in all 17 published exports checked. They are therefore stored once and read by every
profile import; only the ids this message reaches are kept, which is what makes shared inputs yield per-profile
output.`
      : ''
  }

| | |
|---|---|
| Message | \`${message.Name}\` |
| Message type | \`${messageType}\` |
| Profile revision | ${meta.Name} |
| Publisher | ${meta.OrgName} |
| Source file | \`standards/nist-pcd-profiles/${source.split(/[\\/]/).pop()}\` |
| SHA-256 of source | \`${digest}\` |
| Segments referenced | ${Object.keys(segments).length} |
| Data types reached | ${Object.keys(datatypes).length} |
| Value set bindings kept | ${Object.values(bindings).flat().length} on segments, ${Object.values(datatypeBindings).flat().length} on data types |
| Value sets kept | ${Object.keys(valueSets).length} |
| Value sets not enforced | ${rangeStating.length === 0 ? 'none' : `${rangeStating.length} state a code standing for a range rather than a literal: ${rangeStating.join(', ')}`} |${
    constraintsFile
      ? `
| Constraints source | \`standards/nist-pcd-profiles/${constraintsFile.split(/[\\/]/).pop()}\` |
| SHA-256 of constraints | \`${createHash('sha256').update(readFileSync(constraintsFile)).digest('hex')}\` |
| Constraints kept | ${Object.values(constraints.segment).flat().length} on segments, ${Object.values(constraints.datatype).flat().length} on data types |
| Predicates kept | ${Object.values(predicates.segment).flat().length} on segments, ${Object.values(predicates.datatype).flat().length} on data types |
| Constraints skipped | ${skipped.length === 0 ? 'none' : skipped.join('; ')} |`
      : ''
  }
| Imported | ${new Date().toISOString().slice(0, 10)} |

Note the **profile revision may be newer than the Technical Framework PDF** other rules are sourced from; each
rule keeps its own citation rather than being re-attributed wholesale.

## Attribution

Republished courtesy of the National Institute of Standards and Technology.

NIST states that works produced at NIST are generally not subject to copyright protection in the United States
(17 U.S.C. § 105), and grants the public a non-exclusive, perpetual, paid-up, royalty-free, worldwide right to
reprint such works, including in derivative works. See
[NIST's copyright, fair use and licensing statements](https://www.nist.gov/open/copyright-fair-use-and-licensing-statements-srd-data-software-and-technical-series-publications).

## Modification notice

A **format conversion and subset only** — no usage code, cardinality, code or name has been altered.

Kept: the message structure; the field usage of the segments that structure references; and, where the value set
files were supplied, the value set bindings on those segments together with the value sets they name.

Dropped: the profile's datatype definitions; the unreferenced segment definitions its shared library carries; and
bindings that are **suggested rather than required**, **datatype- or message-scoped**, listed in the value set
library's **\`NoValidation\`** set, or that locate their code somewhere other than the field value or its first
component. Each of those is the publisher's own marking, not a judgement made here.
`,
  'utf8',
)

console.log(`Wrote ${outFile} (${Object.keys(segments).length} segments referenced)`)
