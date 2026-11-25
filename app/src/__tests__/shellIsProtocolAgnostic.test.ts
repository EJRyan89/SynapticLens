import { readdirSync, readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import ts from 'typescript'
import { describe, it, expect } from 'vitest'

/**
 * The renderer shell is protocol-agnostic, the same way `SynapticLens.Core` is, and this is the frontend's
 * `Architecture.Tests/LayeringTests`.
 *
 * `app/src/workspace/` renders tabs, a landing page and a tab strip; it must not know what HL7 *is*, so that a
 * second protocol is a provider added beside `recentSources.ts` rather than a rewrite of `Landing.tsx`. Until
 * this file existed the rule was held by reading — `Landing.tsx` still asserts its own cleanliness in a doc
 * comment — and the suite covering that page could not notice a breach, because `Landing.test.tsx` drives a
 * *fake* provider on purpose.
 */

/** Where the shell lives: every module under `workspace/`, plus the composition root that wires it. */
const SRC = join(dirname(fileURLToPath(import.meta.url)), '..')

/**
 * What counts as naming a protocol. One array rather than one regex so a second protocol extends the
 * vocabulary instead of forking the rule.
 */
const PROTOCOL_VOCABULARY = [/hl7/i]

/**
 * The modules allowed to name a protocol, and the only ones.
 *
 * `recentSources.ts` is the provider — the single place the landing page meets HL7 — and `App.tsx` is the
 * composition root that hands it to `Landing`, the same allowance the backend gives its Api project over the
 * libraries it composes. Everything else in the shell is protocol-blind.
 */
const MAY_NAME_A_PROTOCOL = ['App.tsx', 'workspace/recentSources.ts']

/** Every shell module, as a `src`-relative posix path so the expectations read like the paths a person types. */
function shellModules(): string[] {
  const inWorkspace = readdirSync(join(SRC, 'workspace'))
    .filter((f) => f.endsWith('.ts') || f.endsWith('.tsx'))
    .map((f) => `workspace/${f}`)
  return ['App.tsx', ...inWorkspace].sort()
}

/**
 * Whether a module names a protocol anywhere the compiler can see it.
 *
 * **Parsed rather than grepped, and that is the substance of this file.** Comments legitimately discuss HL7:
 * `Landing.tsx`'s doc comment says it knows nothing about it, and `landingSections.ts` explains what a `.hl7`
 * file is. A regex over source text would report exactly the modules whose comments prove the author
 * understood the rule. So only what the *program* says counts — identifiers, string and template literals,
 * JSX text, and import specifiers (themselves string literals).
 *
 * Worth knowing before planting against this: **an alias still names what it aliases**. `import type
 * { Hl7StandardSetting as Setting }` keeps `Hl7StandardSetting` in the tree as the specifier's `propertyName`,
 * so renaming at the import does not hide a protocol from this walk — which is correct, and is also why a
 * first attempt at planting a moved seam here passed and looked like a broken gate.
 */
function namesAProtocol(relativePath: string): boolean {
  const source = ts.createSourceFile(
    relativePath,
    readFileSync(join(SRC, relativePath), 'utf8'),
    ts.ScriptTarget.Latest,
    /* setParentNodes */ false,
    relativePath.endsWith('.tsx') ? ts.ScriptKind.TSX : ts.ScriptKind.TS,
  )

  let found = false
  const visit = (node: ts.Node): void => {
    if (found) return
    if (
      ts.isIdentifier(node) ||
      ts.isStringLiteralLike(node) ||
      ts.isJsxText(node) ||
      ts.isTemplateHead(node) ||
      ts.isTemplateMiddle(node) ||
      ts.isTemplateTail(node)
    ) {
      if (PROTOCOL_VOCABULARY.some((pattern) => pattern.test(node.text))) {
        found = true
        return
      }
    }
    ts.forEachChild(node, visit)
  }
  ts.forEachChild(source, visit)
  return found
}

describe('the renderer shell is protocol-agnostic', () => {
  it('lets exactly the provider and the composition root name a protocol', () => {
    // Equality, not emptiness — the same choice, for the same reason, as
    // `LayeringTests.OnlyTheHttpTransportReachesForAspNetCore`: this fails when a third module reaches for
    // HL7 *and* when one of these two stops needing it. The second half is what keeps a moved seam from
    // going unnoticed, and it is the half an "assert no offenders" rule cannot express.
    const offenders = shellModules().filter(namesAProtocol)

    expect(offenders).toEqual(MAY_NAME_A_PROTOCOL)
  })

  it.each(shellModules().filter((m) => !MAY_NAME_A_PROTOCOL.includes(m)))(
    '%s names no protocol',
    (module) => {
      // The same fact per module. Worth stating twice: the equality above diffs two lists, while this names
      // the file that broke the seam — which is the thing a reader needs first.
      expect(namesAProtocol(module)).toBe(false)
    },
  )

  it('reads the program rather than the prose', () => {
    // The guard that keeps the guard honest. `Landing.tsx` discusses HL7 at length in its doc comment and
    // must still come back clean; if this ever fails, the walk has regressed to something grep-like and the
    // rule above will start reporting the modules that document it.
    const landing = readFileSync(join(SRC, 'workspace/Landing.tsx'), 'utf8')

    expect(landing).toMatch(/HL7/)
    expect(namesAProtocol('workspace/Landing.tsx')).toBe(false)
  })
})
