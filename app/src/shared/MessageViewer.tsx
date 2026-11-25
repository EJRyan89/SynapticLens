import {
  Fragment,
  useEffect,
  useId,
  useMemo,
  useRef,
  useState,
  type ReactNode,
  type RefObject,
} from 'react'
import { useTranslation } from 'react-i18next'
import type { components } from '../api/schema'
import type { FieldPathNotation, Hl7Version } from '../settings/settingsContext.js'
import { detectDelimiters, type Hl7Delimiters } from './hl7Delimiters.js'
import { namedEscapes, splitEscapeRuns } from './hl7EscapeRuns.js'
import { formatFieldPath, segmentOccurrenceIndex, splitSegmentFields } from './hl7FieldPath.js'
import { fieldName } from './hl7FieldNames.js'
import { SegmentedControl } from './ui/index.js'

type Message = components['schemas']['MessageDetail']

/**
 * Whole class names per syntax role. Written out rather than composed as `text-syntax-${role}`: Tailwind's
 * scanner reads source text, so an interpolated class is never generated and the colour silently vanishes.
 */
const SYNTAX_CLASS = {
  segment: 'font-medium text-syntax-segment',
  encoding: 'text-syntax-encoding',
  escape: 'text-syntax-escape',
  field: 'text-syntax-field',
  component: 'text-syntax-component',
} as const

/**
 * Raw HL7 view with lightweight, dependency-free syntax highlighting: the segment id, the structural
 * delimiters, and escape sequences are colored so the message structure reads at a glance, while the field
 * data stays in the default color. Theme tokens keep it light/dark aware. Not a full parser — one character
 * scan, over the delimiters `delimiters` says the message declared rather than the ones it probably uses.
 *
 * **MSH-2 is lifted out before the scan, and that order is the point.** The encoding-characters field *is* the
 * delimiter declaration, so its four characters are data: scanning them tints a field's own value as
 * punctuation, and — since MSH-2 contains the escape character by definition — opens an escape run inside the
 * header. It is emitted whole and never entered.
 */
function RawHl7({ raw, delimiters }: { raw: string; delimiters: Hl7Delimiters }) {
  const lines = raw.split(/\r\n|\r|\n/).filter(Boolean)

  const renderLine = (line: string): ReactNode[] => {
    const parts: ReactNode[] = []
    let buf = ''
    const flush = (key: string) => {
      if (buf) {
        parts.push(<span key={key}>{buf}</span>)
        buf = ''
      }
    }
    // Colour only. What an escape sequence *is* lives in the legend below the message, never on the span: a name
    // placed in this text flow would travel with every copy of the message, and a `title` reaches no keyboard or
    // screen reader.
    const mark = (key: string, className: string, text: string) => {
      flush(`t${key}`)
      parts.push(
        <span key={key} className={className}>
          {text}
        </span>,
      )
    }

    // The segment id is everything before the first field separator.
    const firstSep = line.indexOf(delimiters.field)
    let start = 0
    if (firstSep > 0) {
      parts.push(
        <span key="seg" className={SYNTAX_CLASS.segment}>
          {line.slice(0, firstSep)}
        </span>,
      )
      start = firstSep
    }

    // MSH-2 comes out here, ahead of the scan below rather than as a case inside it: from just after the field
    // separator to the next one. MSH-1 is that separator itself and stays colored as one — it is genuinely both
    // the value of MSH-1 and the character dividing every field.
    if (firstSep > 0 && line.slice(0, firstSep) === 'MSH') {
      const next = line.indexOf(delimiters.field, firstSep + 1)
      const encodingEnd = next === -1 ? line.length : next
      if (encodingEnd > firstSep + 1) {
        mark(`f${firstSep}`, SYNTAX_CLASS.field, delimiters.field)
        mark(`e${firstSep + 1}`, SYNTAX_CLASS.encoding, line.slice(firstSep + 1, encodingEnd))
        start = encodingEnd
      }
    }

    // Escape runs are located first and the delimiters coloured *within* what is left, so the two questions
    // stay separate: `splitEscapeRuns` alone decides where a sequence begins and ends, and this loop only
    // decides what colour each remaining character wears. `at` tracks the absolute index so the React keys
    // stay the position in the line.
    let at = start
    for (const run of splitEscapeRuns(line.slice(start), delimiters)) {
      if (run.kind === 'escape') {
        // An unnamed sequence still gets its colour: it is structurally an escape either way.
        mark(`x${at}`, SYNTAX_CLASS.escape, run.text)
      } else {
        for (let i = 0; i < run.text.length; i++) {
          const ch = run.text[i]
          if (ch === delimiters.field) {
            mark(`f${at + i}`, SYNTAX_CLASS.field, ch)
          } else if (
            ch === delimiters.component ||
            ch === delimiters.repetition ||
            ch === delimiters.subcomponent
          ) {
            mark(`c${at + i}`, SYNTAX_CLASS.component, ch)
          } else {
            buf += ch
          }
        }
      }
      at += run.text.length
    }
    flush('end')
    return parts
  }

  return (
    <pre className="whitespace-pre-wrap break-all">
      {lines.map((line, li) => (
        <div key={li}>{renderLine(line)}</div>
      ))}
    </pre>
  )
}

/**
 * One HL7 segment as a Wireshark-style collapsible tree node: a disclosure header showing the segment id and
 * a dim preview of its fields, expanding to indented `SEG.n` field rows. Segments start collapsed (the header
 * preview shows the field values); click to drill into a segment.
 *
 * Whether it is open is the **viewer's** state, not this node's. It was local until a finding needed to open the
 * segment it names, which a parent cannot do to a child holding its own `useState`.
 */
function SegmentNode({
  segment,
  delimiters,
  notation,
  version,
  open,
  focused,
  onToggle,
  headerRef,
}: {
  segment: string
  delimiters: Hl7Delimiters
  notation: FieldPathNotation
  version: Hl7Version
  open: boolean
  /** Marks the segment a finding pointed at, so the eye can find it after the scroll. */
  focused?: boolean
  onToggle: () => void
  headerRef?: RefObject<HTMLButtonElement | null>
}) {
  // Indexed by HL7 field number, so `fi` below *is* the field number (MSH needs normalizing — see the helper).
  const fields = splitSegmentFields(segment, delimiters)
  const seg = fields[0]
  // The collapsed preview is the segment's raw remainder, not the normalized fields: MSH's separator field would
  // otherwise render as a stray leading delimiter.
  const preview = segment.slice(seg.length + 1)

  return (
    <div>
      <button
        type="button"
        ref={headerRef}
        aria-expanded={open}
        aria-current={focused ? 'true' : undefined}
        onClick={onToggle}
        className={`flex w-full items-center gap-1 px-1 py-0.5 text-left hover:bg-surface2 ${
          focused ? 'ring-1 ring-accent' : ''
        }`}
      >
        <span aria-hidden className="w-3 shrink-0 text-muted">
          {open ? '▾' : '▸'}
        </span>
        <span className="font-medium">{seg}</span>
        <span className="truncate text-muted">{preview}</span>
      </button>
      {open && (
        <div className="ml-2 border-l border-edge pl-4">
          {fields.slice(1).map((f, i) => {
            const fi = i + 1
            return (
              // Laid out against the viewer panel's width (`@container` on the scroll panel below), not the
              // window's: the same viewer sits in a wide Generator result and in a resizable feed detail panel.
              // Wide, the name is a column of its own. Narrow, a fixed name column would leave a long value a
              // few characters per line, so the name moves under the value instead. DOM order is path, name,
              // value either way, which is also the order a screen reader reads the row in.
              <div
                key={fi}
                className="grid grid-cols-[3.5rem_minmax(0,1fr)] gap-x-2 px-1 py-0.5 @lg:grid-cols-[3.5rem_10rem_minmax(0,1fr)]"
              >
                {/* The path stays the row's first cell, which is what the tests read a row's label from. */}
                <span className="text-muted">{formatFieldPath(seg, fi, notation)}</span>
                {/* The name is on screen rather than in a `title`, which no keyboard or screen reader reaches —
                    and at ~400 captioned fields in an expanded message, a tab stop per field to reveal one was
                    never an option. It wraps rather than truncating, since a clipped name is the same defect for
                    a sighted reader. An unnamed position keeps its (empty) cell, so every row has the same shape.
                    Untranslated: it is the standard's vocabulary, paraphrased — see hl7FieldNames for why the
                    paraphrase is load-bearing. */}
                <span className="col-start-2 row-start-2 text-muted @lg:col-start-auto @lg:row-start-auto">
                  {fieldName(version, seg, fi)}
                </span>
                {/* The one syntax role that survives into the tree: the other four are delimiters this view
                    has already consumed by splitting on them, while an escape sequence is content *inside* a
                    field. Data comes back as a bare string rather than a span so a value with nothing to name
                    renders exactly as it did — one element holding one text node.
                    MSH-2 needs no special case here, unlike in the raw view: the character after the escape
                    character in it is the subcomponent delimiter by construction, and no run may contain one. */}
                <span className="col-start-2 row-start-1 break-all @lg:col-start-auto @lg:row-start-auto">
                  {splitEscapeRuns(f, delimiters).map((run, ri) =>
                    run.kind === 'escape' ? (
                      <span key={ri} className={SYNTAX_CLASS.escape}>
                        {run.text}
                      </span>
                    ) : (
                      run.text
                    ),
                  )}
                </span>
              </div>
            )
          })}
        </div>
      )}
    </div>
  )
}

/**
 * What each escape sequence in the message is called, listed once below either view.
 *
 * **Outside the scrolling text on purpose.** The raw view promises the message verbatim and is where a user copies
 * it from, so a name placed in that text flow — even one hidden from sight — would travel with every copy. A
 * legend beside the text names without touching it, and one legend for the message rather than one per field is
 * what lets both views show the identical list: the same sequence is the same name wherever it appears.
 *
 * A `<dl>` because this is a list of term → name pairs, which is what a screen reader then announces. Nothing is
 * drawn when the message carries no sequence an edition names.
 */
function EscapeLegend({ escapes }: { escapes: { text: string; name: string }[] }) {
  const { t } = useTranslation('feed')
  const headingId = useId()
  if (escapes.length === 0) return null

  return (
    <section aria-labelledby={headingId} className="mt-3 border-t border-edge pt-2">
      <h3 id={headingId} className="mb-1 text-muted">
        {t('escapeLegend')}
      </h3>
      <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5">
        {escapes.map((escape) => (
          <Fragment key={escape.text}>
            <dt className={SYNTAX_CLASS.escape}>{escape.text}</dt>
            <dd>{escape.name}</dd>
          </Fragment>
        ))}
      </dl>
    </section>
  )
}

/**
 * Detail pane for a single message. Offers a Wireshark-style parsed tree (segments → fields) and a raw
 * plaintext view of the original HL7. `message` is the on-demand-fetched content.
 */
export default function MessageViewer({
  message,
  onClose,
  notation = 'dot',
  version = 'V251',
  focus = null,
}: {
  message: Message | null
  onClose: () => void
  notation?: FieldPathNotation
  /** Conformance version whose field dictionary captions the field rows. */
  version?: Hl7Version
  /**
   * A segment to open and reveal — how a finding leads to the segment it names. The occurrence is 1-based over
   * the segments sharing that id, matching `ValidationResult.segmentOccurrence`. A target the message does not
   * contain is ignored rather than treated as an error: the viewer's job is to show what is there.
   */
  focus?: { segment: string; occurrence: number } | null
}) {
  const { t } = useTranslation('feed')
  const focusedHeader = useRef<HTMLButtonElement | null>(null)

  const raw = message?.raw ?? ''
  // Derived from the message rather than assumed: HL7 lets a message declare its own delimiters in MSH-1/MSH-2
  // and the backend parser honours that, so a viewer hardcoding `|^~\&` disagrees with the parse it is showing.
  const delimiters = useMemo(() => detectDelimiters(raw), [raw])
  const segments = useMemo(() => raw.split(/\r|\n/).filter(Boolean), [raw])
  const escapes = useMemo(() => namedEscapes(segments, delimiters), [segments, delimiters])
  const focusedIndex =
    focus === null
      ? -1
      : segmentOccurrenceIndex(segments, focus.segment, focus.occurrence, delimiters)

  // What the operator has changed *since* the current focus target arrived, held as one record tagged with that
  // target. A new target therefore re-derives what is shown instead of an effect resetting it — writing state in
  // an effect is the cascade `react-hooks/set-state-in-effect` exists to stop, and the same "render from a match"
  // shape MessageSetResult uses for its fetched message.
  //
  // Tagged by *value* rather than by the prop's identity on purpose: a caller passing an inline object literal
  // would otherwise look changed on every render, and the operator could never collapse the focused segment or
  // leave the parsed view.
  const [chosen, setChosen] = useState<{
    target: string | null
    view: 'parsed' | 'raw' | null
    open: ReadonlySet<number>
  }>({ target: null, view: null, open: new Set() })

  const target = focus === null ? null : `${focus.segment}/${focus.occurrence}`
  const unhandled = focusedIndex >= 0 && chosen.target !== target

  const openSegments = unhandled ? new Set(chosen.open).add(focusedIndex) : chosen.open
  const view = unhandled ? 'parsed' : (chosen.view ?? 'parsed')

  const chooseView = (next: 'parsed' | 'raw') =>
    setChosen({ target, view: next, open: openSegments })
  const toggleSegment = (index: number) =>
    setChosen({
      target,
      view: chosen.view,
      open: (() => {
        const next = new Set(openSegments)
        if (!next.delete(index)) next.add(index)
        return next
      })(),
    })

  // The reveal itself, which is a DOM effect and nothing else. Opening the segment is not sufficient: it may sit
  // well below the fold in a twenty-row message. Focus moves as well as the scroll, so the reveal serves a
  // keyboard user rather than only a sighted one — `useFocusOnMount` cannot do this, since it fires once on its
  // own element's mount and this target changes over the viewer's life.
  useEffect(() => {
    if (focusedIndex < 0) return
    focusedHeader.current?.scrollIntoView({ block: 'center' })
    focusedHeader.current?.focus()
  }, [focusedIndex])

  if (!message) return null

  return (
    <div className="flex h-full min-h-0 flex-col bg-surface">
      <div className="flex items-center justify-between gap-2 border-b border-edge px-3 py-2">
        <span className="text-sm font-medium">{message.msgType || t('message')}</span>
        <div className="flex items-center gap-2">
          {/* i18n-keys: view.parsed view.raw */}
          <SegmentedControl
            label={t('a11y.viewMode')}
            variant="joined"
            value={view}
            onChange={chooseView}
            options={[
              { value: 'parsed', label: t('view.parsed') },
              { value: 'raw', label: t('view.raw') },
            ]}
          />
          <button
            aria-label={t('a11y.closeViewer')}
            title={t('a11y.closeViewer')}
            className="text-muted hover:text-content"
            onClick={onClose}
          >
            ×
          </button>
        </div>
      </div>
      <div className="@container flex-1 overflow-auto p-2 font-mono text-xs">
        {view === 'raw' ? (
          <RawHl7 raw={raw} delimiters={delimiters} />
        ) : (
          <div className="space-y-0.5">
            {segments.map((seg, i) => (
              <SegmentNode
                key={i}
                segment={seg}
                delimiters={delimiters}
                notation={notation}
                version={version}
                open={openSegments.has(i)}
                focused={i === focusedIndex}
                headerRef={i === focusedIndex ? focusedHeader : undefined}
                onToggle={() => toggleSegment(i)}
              />
            ))}
          </div>
        )}
        <EscapeLegend escapes={escapes} />
      </div>
    </div>
  )
}
