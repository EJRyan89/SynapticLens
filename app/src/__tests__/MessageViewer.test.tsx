import { render, screen, fireEvent } from '@testing-library/react'
import { beforeEach, describe, it, expect, vi } from 'vitest'
import MessageViewer from '../shared/MessageViewer.jsx'
import type { components } from '../api/schema'

const message = {
  msgType: 'ADT^A01',
  raw: 'MSH|^~\\&|SendApp|SendFac\rPID|1||12345',
} as unknown as components['schemas']['MessageDetail']

/**
 * The `SEG.n` label rendered beside a field value. The row is `<div><span>path</span><span>name</span><span>value
 * </span></div>`, and the path stays the first child so this helper reads the same row it always did.
 */
function labelFor(value: string): string {
  return screen.getByText(value).parentElement!.firstElementChild!.textContent!
}

/** The field name shown on the row whose path is `path` — the path cell's next sibling. */
function nameFor(path: string): string {
  return screen.getByText(path).nextElementSibling!.textContent!
}

/** The escape legend's pairs, in order — empty when the viewer renders no legend at all. */
function legend(container: HTMLElement): string[][] {
  return [...container.querySelectorAll('dt')].map((dt) => [
    dt.textContent!,
    dt.nextElementSibling!.textContent!,
  ])
}

/** The scrolling content panel: everything below the header bar, which is where every name now renders. */
const contentPanel = (container: HTMLElement) =>
  container.querySelector('.overflow-auto') as HTMLElement

describe('MessageViewer', () => {
  it('renders segments collapsed, expanding to dot-notation field labels on click', () => {
    render(<MessageViewer message={message} onClose={vi.fn()} />)

    // Segment headers show, but fields are hidden until the segment is expanded.
    expect(screen.getByText('MSH')).toBeInTheDocument()
    expect(screen.getByText('PID')).toBeInTheDocument()
    expect(screen.queryByText('MSH.2')).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: /MSH/ }))
    expect(screen.getByText('SendApp')).toBeInTheDocument()
  })

  it('numbers MSH fields the way the standard does', () => {
    // MSH-1 *is* the field separator, so a naive split labels everything from MSH-2 on one too low. Asserting
    // the label/value *pairing* is what makes this discriminating: the bare label 'MSH.3' is rendered either
    // way — under the bug it sits beside SendFac. The backend is the oracle (ParserEncoderPathTests: msh[3] ==
    // 'SendApp'), and the viewer must agree with it.
    render(<MessageViewer message={message} onClose={vi.fn()} />)
    fireEvent.click(screen.getByRole('button', { name: /MSH/ }))

    expect(labelFor('^~\\&')).toBe('MSH.2') // encoding characters
    expect(labelFor('SendApp')).toBe('MSH.3') // sending application
    expect(labelFor('SendFac')).toBe('MSH.4') // sending facility
  })

  it('numbers ordinary segments straight through', () => {
    // The control case for the MSH normalization above: PID-1 is a real field, not a delimiter.
    render(<MessageViewer message={message} onClose={vi.fn()} />)
    fireEvent.click(screen.getByRole('button', { name: /PID/ }))

    expect(labelFor('12345')).toBe('PID.3')
  })

  it('renders field labels in dash form when the notation prop says so', () => {
    render(<MessageViewer message={message} onClose={vi.fn()} notation="dash" />)

    fireEvent.click(screen.getByRole('button', { name: /MSH/ }))
    expect(screen.getByText('MSH-2')).toBeInTheDocument()
    expect(screen.queryByText('MSH.2')).not.toBeInTheDocument()
  })

  it('names a known field as text beside its path', () => {
    // On screen rather than in a `title`, which no keyboard or screen-reader path reaches — and with ~400
    // captioned fields in an expanded message, giving each a tab stop to reveal a tooltip was never viable.
    render(<MessageViewer message={message} onClose={vi.fn()} />)
    fireEvent.click(screen.getByRole('button', { name: /MSH/ }))

    expect(nameFor('MSH.4')).toBe('Sending facility')
  })

  it('names the positions the widened dictionary reaches', () => {
    // Two shapes, checked through the real component rather than through fieldName: a deep position well past
    // a segment's first twenty fields, and a whole segment's captions. NTE is the one that matters most — it
    // is the most-referenced segment across the embedded PCD profiles.
    const wide = {
      msgType: 'ORU^R01',
      raw: 'PV1|1|I|||||||||||||||||||||||||||||||||||HOME\rNTE|1|L|Device offline',
    } as unknown as components['schemas']['MessageDetail']
    render(<MessageViewer message={wide} onClose={vi.fn()} />)

    fireEvent.click(screen.getByRole('button', { name: /PV1/ }))
    expect(nameFor('PV1.36')).toBe('Discharge disposition')

    fireEvent.click(screen.getByRole('button', { name: /NTE/ }))
    expect(nameFor('NTE.3')).toBe('Comment')
  })

  it('stays silent about fields it has no name for', () => {
    // Z-segments are site-defined by definition, so no dictionary can name them — the viewer must show nothing
    // rather than invent a name. The empty cell stays, so the value column does not jump left on that row.
    const zSegment = {
      msgType: 'ADT^A01',
      raw: 'ZPD|localValue',
    } as unknown as components['schemas']['MessageDetail']
    render(<MessageViewer message={zSegment} onClose={vi.fn()} />)
    fireEvent.click(screen.getByRole('button', { name: /ZPD/ }))

    expect(nameFor('ZPD.1')).toBe('')
    // Path, name, value: the empty name cell is still there.
    expect(screen.getByText('ZPD.1').parentElement!.children).toHaveLength(3)
  })

  it('names fields independently of the field-path notation', () => {
    // The dictionary is keyed on segment + field number, not on a formatted path, so a dash-notation user
    // still gets the name — this pins that the two settings can't interfere.
    render(<MessageViewer message={message} onClose={vi.fn()} notation="dash" />)
    fireEvent.click(screen.getByRole('button', { name: /MSH/ }))

    expect(nameFor('MSH-4')).toBe('Sending facility')
  })

  it('collapses a segment again when its header is toggled twice', () => {
    render(<MessageViewer message={message} onClose={vi.fn()} />)

    const header = screen.getByRole('button', { name: /MSH/ })
    fireEvent.click(header)
    expect(screen.getByText('MSH.2')).toBeInTheDocument()
    fireEvent.click(header)
    expect(screen.queryByText('MSH.2')).not.toBeInTheDocument()
  })

  it('switches to a raw view with the HL7 text verbatim and highlighted structure', () => {
    const { container } = render(<MessageViewer message={message} onClose={vi.fn()} />)

    // `radio`, not `button`: the parsed/raw toggle is the shared `SegmentedControl` now, which exposes a
    // radiogroup because that is what a mutually-exclusive choice is. The hand-rolled version it replaced used
    // `aria-pressed`, which announces two independent toggles.
    fireEvent.click(screen.getByRole('radio', { name: 'Raw' }))
    // Parsed field rows are gone; the raw HL7 text is shown verbatim in a <pre>.
    expect(screen.queryByText('MSH.2')).not.toBeInTheDocument()
    const pre = container.querySelector('pre')
    expect(pre?.textContent).toContain('MSH|^~\\&|SendApp|SendFac')
    // The segment id is highlighted (colored span), not flat text.
    expect(screen.getByText('MSH')).toHaveClass('text-syntax-segment')
  })

  describe('raw view highlighting', () => {
    const raw = (text: string) =>
      ({ msgType: 'ADT^A01', raw: text }) as unknown as components['schemas']['MessageDetail']

    /** Render, switch to the raw view, and hand back the container. */
    function rawView(text: string) {
      const { container } = render(<MessageViewer message={raw(text)} onClose={vi.fn()} />)
      fireEvent.click(screen.getByRole('radio', { name: 'Raw' }))
      return container
    }

    /**
     * The text of every span in the raw message carrying one syntax role, in document order. Scoped to the <pre>,
     * because the escape legend below it reuses the escape colour for the sequences it names.
     */
    const marked = (container: HTMLElement, role: string): string[] =>
      [...container.querySelector('pre')!.querySelectorAll(`.text-syntax-${role}`)].map(
        (el) => el.textContent!,
      )

    it('reads MSH-2 as data rather than as the delimiters it declares', () => {
      // The encoding characters ARE the value of MSH-2 — `^` and `~` there separate nothing. Tinting them as
      // structure is the bug: it renders a field's own content as though it were punctuation between fields.
      const container = rawView('MSH|^~\\&|SendApp|SendFac')

      expect(screen.getByText('^~\\&')).toHaveClass('text-syntax-encoding')
      // Nothing inside MSH-2 was scanned: no component mark anywhere on the line, since the only `^` and `~`
      // in it live there.
      expect(marked(container, 'component')).toEqual([])
    })

    it('colours a terminated escape sequence', () => {
      const container = rawView('MSH|^~\\&|App|Fac\rNTE|1|L|first\\.br\\second')

      expect(marked(container, 'escape')).toEqual(['\\.br\\'])
      // The text itself is untouched — this is highlighting, not rendering the escape.
      expect(container.querySelector('pre')?.textContent).toContain('first\\.br\\second')
    })

    it('names the escape sequences it coloured, in a legend below the message', () => {
      // The colour says "this is structure"; the legend says what kind. Without it `\.br\` is four visible
      // characters an operator has to look up elsewhere, which is the gap colouring them opened.
      const container = rawView('MSH|^~\\&|App|Fac\rNTE|1|L|first\\.br\\second\\F\\third')

      expect(marked(container, 'escape')).toEqual(['\\.br\\', '\\F\\'])
      expect(
        screen.getByRole('heading', { name: 'Escape sequences in this message' }),
      ).toBeInTheDocument()
      expect(legend(container)).toEqual([
        ['\\.br\\', 'Line break'],
        ['\\F\\', 'Escaped field separator'],
      ])
    })

    it('keeps the legend out of the copyable text', () => {
      // The raw view promises the message verbatim, and a user copies it from the <pre>. A name placed in that
      // text flow — even visually hidden — would travel with every copy, which is why the names are a legend
      // outside it rather than annotations inside it.
      const container = rawView('MSH|^~\\&|App|Fac\rNTE|1|L|first\\.br\\second')

      const pre = container.querySelector('pre')!
      expect(pre.textContent).not.toContain('Line break')
      expect(pre.contains(container.querySelector('dl'))).toBe(false)
    })

    it('colours a sequence it cannot name, and lists nothing for it', () => {
      // `\Q9\` is defined by no edition. It is still structurally an escape, so it keeps its colour — but a
      // name would be invented, so it is left out of the legend, and a legend with nothing in it is not drawn.
      const container = rawView('MSH|^~\\&|App|Fac\rNTE|1|L|before\\Q9\\after')

      expect(marked(container, 'escape')).toEqual(['\\Q9\\'])
      expect(legend(container)).toEqual([])
      expect(screen.queryByRole('heading', { name: 'Escape sequences in this message' })).toBeNull()
    })

    it('leaves an unterminated escape character as ordinary data', () => {
      // A lone backslash is malformed rather than an escape, and the failure worth preventing is the greedy
      // one: a scanner that opens a run and never closes it swallows the rest of the line into one colour.
      const container = rawView('MSH|^~\\&|App|Fac\rNTE|1|L|a\\b')

      expect(marked(container, 'escape')).toEqual([])
      expect(container.querySelector('pre')?.textContent).toContain('a\\b')
    })

    it('will not carry an escape run across a delimiter', () => {
      // Two stray escape characters in different fields. Nothing stops a scanner pairing them — they are the
      // opening and closing character it is looking for — and the run then swallows the separator between,
      // colouring `\b|c\` as one escape and hiding a field boundary. Only the delimiter guard refuses it.
      const container = rawView('MSH|^~\\&|App|Fac\rNTE|1|L|a\\b|c\\d')

      expect(marked(container, 'escape')).toEqual([])
      // The separator between the two fields is still marked as one, which is the thing a greedy run eats.
      expect(marked(container, 'field')).toEqual(['|', '|', '|', '|', '|', '|', '|'])
    })

    it('keeps MSH-2 out of the escape scan entirely', () => {
      // MSH-2 carries the escape character by definition, so a scan that enters it opens a run inside the
      // header — the reason the encoding field is lifted out before the scan rather than after it.
      const container = rawView('MSH|^~\\&|App\\Fac|X')

      expect(marked(container, 'encoding')).toEqual(['^~\\&'])
      expect(marked(container, 'escape')).toEqual([])
      expect(marked(container, 'field')).toEqual(['|', '|', '|'])
    })

    it('highlights on the delimiters the message declares, not on the standard ones', () => {
      // A message may declare any delimiters it likes, and the backend's parser honours that. A viewer that
      // assumes `|^~&` highlights nothing here, and highlights the pipe in its data as structure.
      const container = rawView('MSH!@#$%!App!Fac\rPID!1!!a|b')

      expect(screen.getByText('@#$%')).toHaveClass('text-syntax-encoding')
      // Every field mark is the declared separator; the literal pipe in PID-3 is data and stays data.
      expect(new Set(marked(container, 'field'))).toEqual(new Set(['!']))
      expect(container.querySelector('pre')?.textContent).toContain('a|b')
    })

    it('splits the parsed tree on the declared separator too', () => {
      // The other half of the same assumption: with `|` hardcoded, `MSH!@#$%!SendApp!SendFac` is one
      // unsplittable line and every field label is wrong. Asserting the label/value pairing is what
      // discriminates — the bare label 'MSH.4' renders either way.
      render(<MessageViewer message={raw('MSH!@#$%!SendApp!SendFac')} onClose={vi.fn()} />)
      fireEvent.click(screen.getByRole('button', { name: /MSH/ }))

      expect(labelFor('!')).toBe('MSH.1')
      expect(labelFor('@#$%')).toBe('MSH.2')
      expect(labelFor('SendApp')).toBe('MSH.3')
      expect(labelFor('SendFac')).toBe('MSH.4')
    })
  })

  describe('parsed tree escapes', () => {
    const raw = (text: string) =>
      ({ msgType: 'ADT^A01', raw: text }) as unknown as components['schemas']['MessageDetail']

    /** Render and expand one segment, since a collapsed segment renders no field values to name anything in. */
    function tree(text: string, segment: string) {
      const { container } = render(<MessageViewer message={raw(text)} onClose={vi.fn()} />)
      fireEvent.click(screen.getByRole('button', { name: new RegExp(segment) }))
      return container
    }

    /** Every coloured escape sequence in the field values, in document order — the legend's are left out. */
    const escapes = (container: HTMLElement): string[] =>
      [...container.querySelectorAll('.text-syntax-escape')]
        .filter((el) => el.tagName !== 'DT')
        .map((el) => el.textContent!)

    it('names the escape sequences inside a field value', () => {
      // The gap this closes: the tree is where a reader goes to understand a field, and it was the one view
      // that showed `\.br\` as four characters with nothing to say about them.
      const container = tree('MSH|^~\\&|App|Fac\rNTE|1|L|first\\.br\\second\\F\\third', 'NTE')

      expect(escapes(container)).toEqual(['\\.br\\', '\\F\\'])
      expect(legend(container)).toEqual([
        ['\\.br\\', 'Line break'],
        ['\\F\\', 'Escaped field separator'],
      ])
      // The value still reads verbatim: this names a sequence, it does not decode one. Read off the value
      // element rather than through `getByText`, which sees only an element's *direct* text children — a value
      // carrying an escape is no longer one text node, so the whole string is not a query it can answer.
      expect(container.querySelector('.text-syntax-escape')!.parentElement!.textContent).toBe(
        'first\\.br\\second\\F\\third',
      )
    })

    it('colours a sequence it cannot name, and lists nothing for it', () => {
      // `\Q9\` is defined by no edition. It is structurally an escape either way, so it keeps the colour — but
      // a name would be invented, so the legend leaves it out and is not drawn at all.
      const container = tree('MSH|^~\\&|App|Fac\rNTE|1|L|before\\Q9\\after', 'NTE')

      expect(escapes(container)).toEqual(['\\Q9\\'])
      expect(legend(container)).toEqual([])
      expect(screen.queryByRole('heading', { name: 'Escape sequences in this message' })).toBeNull()
    })

    it('shows the legend while the segment holding the sequence is still collapsed', () => {
      // The legend is about the message, not about what happens to be expanded — so a reader learns there is an
      // escape to look for before opening anything.
      const { container } = render(
        <MessageViewer message={raw('MSH|^~\\&|App|Fac\rNTE|1|L|a\\.br\\b')} onClose={vi.fn()} />,
      )

      expect(escapes(container)).toEqual([])
      expect(legend(container)).toEqual([['\\.br\\', 'Line break']])
    })

    it('leaves an unterminated escape character as ordinary data', () => {
      const container = tree('MSH|^~\\&|App|Fac\rNTE|1|L|a\\b', 'NTE')

      expect(escapes(container)).toEqual([])
      expect(screen.getByText('a\\b')).toBeInTheDocument()
    })

    it('will not carry a run across a delimiter still inside the field value', () => {
      // The tree's version of the greedy-run trap, and the reason it is not already covered by the raw view's:
      // splitting on the field separator removes that one from a value, but the component separator is still
      // sitting in the middle of `a\b^c\d`, between two stray escape characters a naive scan would pair.
      const container = tree('MSH|^~\\&|App|Fac\rNTE|1|L|a\\b^c\\d', 'NTE')

      expect(escapes(container)).toEqual([])
      expect(screen.getByText('a\\b^c\\d')).toBeInTheDocument()
    })

    it('opens no run inside MSH-2, without a special case for it', () => {
      // The raw view lifts MSH-2 out before scanning; the tree does not need to, because the character after
      // the escape character there is the subcomponent delimiter by construction. Asserted from the negative
      // side — the characters are still on screen either way — together with the label, so a value that
      // stopped being one text node would fail here rather than silently in the numbering tests.
      const container = tree('MSH|^~\\&|App|Fac', 'MSH')

      expect(escapes(container)).toEqual([])
      expect(labelFor('^~\\&')).toBe('MSH.2')
    })

    it('colours and names the same sequences as the raw view does, for one message', () => {
      // What pins the two views to one scanner. They disagree the moment either grows a scan of its own, which
      // is the failure this change exists to make impossible rather than merely unlikely.
      const container = tree('MSH|^~\\&|App|Fac\rNTE|1|L|a\\.br\\b\\Q9\\c\\.ti-4\\d', 'NTE')
      const parsed = { coloured: escapes(container), named: legend(container) }

      fireEvent.click(screen.getByRole('radio', { name: 'Raw' }))

      expect(parsed).toEqual({
        coloured: ['\\.br\\', '\\Q9\\', '\\.ti-4\\'],
        named: [
          ['\\.br\\', 'Line break'],
          ['\\.ti-4\\', 'Temporary indent'],
        ],
      })
      expect({ coloured: escapes(container), named: legend(container) }).toEqual(parsed)
    })
  })

  describe('no name is hidden behind a hover', () => {
    const rich = {
      msgType: 'ORU^R01',
      raw: 'MSH|^~\\&|App|Fac\rNTE|1|L|a\\.br\\b\\F\\c\\Q9\\d',
    } as unknown as components['schemas']['MessageDetail']

    // Covers all three places a name could hide in a `title`: field captions, the raw view's escapes and the
    // tree's escapes. A `title` reaches no keyboard or screen reader, so none may appear.
    it('carries no title attribute anywhere in the content, in either view', () => {
      const { container } = render(<MessageViewer message={rich} onClose={vi.fn()} />)
      fireEvent.click(screen.getByRole('button', { name: /MSH/ }))
      fireEvent.click(screen.getByRole('button', { name: /NTE/ }))

      expect(contentPanel(container).querySelectorAll('[title]')).toHaveLength(0)

      fireEvent.click(screen.getByRole('radio', { name: 'Raw' }))
      expect(contentPanel(container).querySelectorAll('[title]')).toHaveLength(0)
    })
  })

  it('renders nothing when there is no message', () => {
    const { container } = render(<MessageViewer message={null} onClose={vi.fn()} />)
    expect(container).toBeEmptyDOMElement()
  })

  describe('focusing the segment a finding names', () => {
    // Three OBX with an NTE between the first two, so an occurrence number is the only way to name the right
    // one — and a rule counting every segment rather than same-named ones would land on the NTE.
    const deviceMessage = {
      msgType: 'ORU^R01',
      raw:
        'MSH|^~\\&|App|Fac\rPID|1||X\rOBR|1\r' +
        'OBX|1|NM|first\rNTE|1|P|note\rOBX|2|NM|second\rOBX|3|NM|third',
    } as unknown as components['schemas']['MessageDetail']

    // jsdom implements no layout, so scrollIntoView does not exist on the prototype. Stubbed to record the call;
    // asserting a resulting scroll position would be asserting a fiction.
    beforeEach(() => {
      Element.prototype.scrollIntoView = vi.fn()
    })

    it('opens the named occurrence and leaves its siblings alone', () => {
      render(
        <MessageViewer
          message={deviceMessage}
          onClose={vi.fn()}
          focus={{ segment: 'OBX', occurrence: 2 }}
        />,
      )

      // The second OBX is expanded — its field value is on screen — while the first and third stay collapsed.
      // Asserting the *values* rather than the labels is what discriminates: all three render an 'OBX.3' label.
      expect(screen.getByText('second')).toBeInTheDocument()
      expect(screen.queryByText('first')).not.toBeInTheDocument()
      expect(screen.queryByText('third')).not.toBeInTheDocument()
    })

    it('reveals it rather than merely opening it', () => {
      render(
        <MessageViewer
          message={deviceMessage}
          onClose={vi.fn()}
          focus={{ segment: 'OBX', occurrence: 3 }}
        />,
      )

      // Scrolled, marked for the eye, and given keyboard focus — a segment twenty rows down is otherwise opened
      // where nobody is looking.
      expect(Element.prototype.scrollIntoView).toHaveBeenCalled()
      const focused = screen.getByRole('button', { current: true })
      expect(focused).toHaveFocus()
      expect(focused.textContent).toContain('third')
    })

    it('switches back to the parsed view, since the raw view cannot show a focused segment', () => {
      const { rerender } = render(<MessageViewer message={deviceMessage} onClose={vi.fn()} />)
      fireEvent.click(screen.getByRole('radio', { name: 'Raw' }))
      expect(screen.queryByText('OBX.3')).not.toBeInTheDocument()

      rerender(
        <MessageViewer
          message={deviceMessage}
          onClose={vi.fn()}
          focus={{ segment: 'OBX', occurrence: 2 }}
        />,
      )

      expect(screen.getByText('second')).toBeInTheDocument()
    })

    it('ignores a target the message does not contain', () => {
      render(
        <MessageViewer
          message={deviceMessage}
          onClose={vi.fn()}
          focus={{ segment: 'OBX', occurrence: 9 }}
        />,
      )

      // Nothing opened, nothing marked, and no throw — the viewer shows what is there.
      expect(screen.queryByText('first')).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { current: true })).not.toBeInTheDocument()
    })

    it('closes a segment it opened itself once focus moves on', () => {
      const { rerender } = render(
        <MessageViewer
          message={deviceMessage}
          onClose={vi.fn()}
          focus={{ segment: 'OBX', occurrence: 1 }}
        />,
      )
      expect(screen.getByText('first')).toBeInTheDocument()

      rerender(
        <MessageViewer
          message={deviceMessage}
          onClose={vi.fn()}
          focus={{ segment: 'OBX', occurrence: 2 }}
        />,
      )

      // The other half of the rule below: a segment opened *for* the operator is transient, so following a second
      // finding does not silently accumulate open rows nobody asked to keep.
      expect(screen.queryByText('first')).not.toBeInTheDocument()
      expect(screen.getByText('second')).toBeInTheDocument()
    })

    it('keeps a segment the operator opened by hand open when focus moves elsewhere', () => {
      const { rerender } = render(<MessageViewer message={deviceMessage} onClose={vi.fn()} />)

      // Opened by hand — through the segment's own header rather than through a finding.
      fireEvent.click(screen.getByRole('button', { name: /third/ }))
      expect(screen.getByText('third')).toBeInTheDocument()

      rerender(
        <MessageViewer
          message={deviceMessage}
          onClose={vi.fn()}
          focus={{ segment: 'OBX', occurrence: 2 }}
        />,
      )

      // A deliberate choice outlasts a finding's reveal: closing it would fight an operator comparing two rows,
      // which is much of why anyone opens a second segment.
      expect(screen.getByText('third')).toBeInTheDocument()
      expect(screen.getByText('second')).toBeInTheDocument()
    })
  })
})
