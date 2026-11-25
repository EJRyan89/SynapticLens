import js from '@eslint/js'
import globals from 'globals'
import reactHooks from 'eslint-plugin-react-hooks'
import reactRefresh from 'eslint-plugin-react-refresh'
import tseslint from 'typescript-eslint'
import prettier from 'eslint-config-prettier/flat'
import i18next from 'eslint-plugin-i18next'
import jsxA11y from 'eslint-plugin-jsx-a11y'
import { defineConfig, globalIgnores } from 'eslint/config'

const react = [reactHooks.configs.flat.recommended, reactRefresh.configs.vite]

// A catch that says nothing: `catch {}`, `catch { /* ignore */ }`, `.catch(() => {})`. It turns a failed action into
// a click that seems to do nothing — the failure is caught, and then nobody is told. ESLint's own `no-empty` misses
// the commented form, because it counts a comment as content. A body that does anything
// passes: report it, fall back, return a default — the point is that the catch says what it does about the failure.
//
// Selectors rather than a rule of their own, so they ride in the same `no-restricted-syntax` list as each block's
// other selectors: a second block setting the rule for the same files would replace that list, not add to it.
const SILENT_CATCH_MESSAGE =
  'This catch says nothing about the failure. Show it, report it (reportError), or say what it falls back to — see docs/guidelines/coding-guidelines.md.'
const SILENT_CATCH = [
  { selector: 'CatchClause > BlockStatement[body.length=0]', message: SILENT_CATCH_MESSAGE },
  {
    selector:
      'CallExpression[callee.property.name="catch"] > :function > BlockStatement[body.length=0]',
    message: SILENT_CATCH_MESSAGE,
  },
]

// Semantic colour tokens only — the reasons are on the block that applies them. A constant because two blocks need
// the list: the one for every renderer module, and the `.ts` block that adds RETURNED_PROSE to it.
const TOKENS_ONLY = [
  {
    selector:
      'Literal[value=/(^|[^a-z-])(bg|text|border|ring|from|via|to|divide|outline|decoration|accent|caret|shadow|fill|stroke)-(slate|gray|zinc|neutral|stone|red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple|fuchsia|pink|rose)-[0-9]{2,3}([^0-9]|$)/]',
    message:
      'Use a semantic token (bg-surface, text-content, border-edge, text-err, …) — a raw palette class only works in one theme. See docs/guidelines/coding-guidelines.md.',
  },
  {
    selector:
      'TemplateElement[value.raw=/(^|[^a-z-])(bg|text|border|ring|from|via|to|divide|outline|decoration|accent|caret|shadow|fill|stroke)-(slate|gray|zinc|neutral|stone|red|orange|amber|yellow|lime|green|emerald|teal|cyan|sky|blue|indigo|violet|purple|fuchsia|pink|rose)-[0-9]{2,3}([^0-9]|$)/]',
    message:
      'Use a semantic token (bg-surface, text-content, border-edge, text-err, …) — a raw palette class only works in one theme. See docs/guidelines/coding-guidelines.md.',
  },
  {
    selector: 'Literal[value=/(^|[^a-z-])bg-(?!black\\x2F)[a-z][a-z0-9-]*\\x2F[0-9[]/]',
    message:
      'A background must be a token, not an alpha blend (bg-surface-selected, not bg-accent/10) — the contrast gate reads --name: #hex declarations, so a blend is never measured. See docs/guidelines/coding-guidelines.md.',
  },
  {
    selector: 'TemplateElement[value.raw=/(^|[^a-z-])bg-(?!black\\x2F)[a-z][a-z0-9-]*\\x2F[0-9[]/]',
    message:
      'A background must be a token, not an alpha blend (bg-surface-selected, not bg-accent/10) — the contrast gate reads --name: #hex declarations, so a blend is never measured. See docs/guidelines/coding-guidelines.md.',
  },
]

// A `.ts` module that returns English: `return 'just now'`, `` return `${n} min ago` ``, or an object literal
// carrying either from an arrow's expression body. JSX text is held by i18next/no-literal-string, and `i18n:check`
// reads the keys in `t()` calls, so prose composed in a plain module is out of reach of both — and of the
// pseudo-locale, which only alters what passes through the catalogue. The module returns a key and its params
// instead (`shared/listenDescription.ts` is the shape), and the component that renders it translates.
//
// Narrow on purpose, because the plugin's own `mode: 'all'` is not usable here: it reports every id, i18n key,
// DOM selector and event name in these modules. So *prose* is letters separated by whitespace — a key, an id and
// a class token have none — or, in a template, a word set off from an interpolation (`${bytes} B`). A literal
// passed straight to a call is left alone: that is `reportError('…')` and `new Error('…')`, which a developer
// reads. `.ts` only: in a component a returned string is mostly a class list, and its JSX text has its own rule.
const PROSE_IN_LITERAL = String.raw`/[A-Za-z]\s+[A-Za-z]/`
const PROSE_IN_TEMPLATE = String.raw`/[A-Za-z]\s+[A-Za-z]|^\s+[A-Za-z]|[A-Za-z][.:,;!?]?\s+$/`
const RETURNED = ':matches(ReturnStatement, ArrowFunctionExpression[expression=true])'
const RETURNED_PROSE_MESSAGE =
  'This module returns English prose, which neither i18n gate sees. Return an i18n key and its params (shared/listenDescription.ts has the shape) and translate where it renders — see docs/guidelines/coding-guidelines.md.'
const RETURNED_PROSE = [
  {
    selector: `${RETURNED} Literal[value=${PROSE_IN_LITERAL}]:not(:matches(CallExpression, NewExpression, TSLiteralType) > Literal)`,
    message: RETURNED_PROSE_MESSAGE,
  },
  {
    selector: `${RETURNED} TemplateElement[value.raw=${PROSE_IN_TEMPLATE}]:not(:matches(CallExpression, NewExpression) > TemplateLiteral > TemplateElement)`,
    message: RETURNED_PROSE_MESSAGE,
  },
]

export default defineConfig([
  // schema.d.ts is generated from openapi.json; coverage/ is the vitest HTML report, whose bundled scripts
  // otherwise get linted the moment anyone runs `npm run test:coverage` — an advisory step dirtying a gating one.
  globalIgnores(['dist', 'coverage', 'test-results', 'playwright-report', 'src/api/schema.d.ts']),
  {
    files: ['**/*.{js,jsx}'],
    extends: [js.configs.recommended, ...react],
    languageOptions: {
      globals: globals.browser,
      parserOptions: { ecmaFeatures: { jsx: true } },
    },
  },
  // Node code, in the two shapes this repo keeps outside the renderer. Neither was linted at all until these
  // blocks existed: the tier above matches `.js`/`.jsx`, and every file here is `.mjs` or `.cjs` — so 16 files,
  // including the four Electron modules that ship inside the installer, sat outside every gate. They get node
  // globals rather than browser ones, and none of the React rules. Split by module system rather than merged
  // with an override, because `sourceType` is the whole difference between them.
  {
    files: ['scripts/**/*.mjs'],
    extends: [js.configs.recommended],
    languageOptions: { globals: globals.node, sourceType: 'module' },
  },
  {
    files: ['electron/**/*.cjs'],
    extends: [js.configs.recommended],
    // preload.cjs runs in the renderer's preload context, so `window` is legitimate there alongside node.
    languageOptions: {
      globals: { ...globals.node, ...globals.browser },
      sourceType: 'commonjs',
    },
    // A handler registered on `ipcMain` directly answers any frame; through `ipc` (guardIpc, windowSecurity.cjs) it
    // runs only for the window's own page. The preload bridge belongs to whatever page the window shows, so a direct
    // registration is a hole that works perfectly — refused here, alongside the silent-catch selectors that share the
    // rule's list.
    rules: {
      'no-restricted-syntax': [
        'error',
        ...SILENT_CATCH,
        {
          selector:
            'CallExpression[callee.object.name="ipcMain"][callee.property.name=/^(handle|handleOnce|on|once)$/]',
          message:
            'Register IPC handlers through `ipc` (guardIpc in electron/windowSecurity.cjs), which checks the sender is the app’s own page — a handler on ipcMain answers any frame.',
        },
      ],
    },
  },
  {
    // Application code gets the *type-checked* tier. The rules that matter here need type information and are
    // simply absent from `recommended`: `no-floating-promises` (an unawaited call whose rejection surfaces
    // nowhere) and `no-misused-promises` (an async function passed where a void return is expected, so React
    // discards the promise). Both were live here — a rejected SignalR subscription and a failed i18n init were
    // each silent. This is the frontend counterpart to the VSTHRD async analyzers on the backend.
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/**/__tests__/**', 'src/**/*.test.{ts,tsx}'],
    extends: [js.configs.recommended, ...tseslint.configs.recommendedTypeChecked, ...react],
    languageOptions: {
      globals: globals.browser,
      parserOptions: {
        ecmaFeatures: { jsx: true },
        // `allowDefaultProject` covers files that are linted but do not exist on disk. eslintI18nRule.test.ts
        // lints a virtual `src/__probe__.tsx` through this very config — that is the point of the test, so the
        // gate is exercised for real rather than mocked — and the project service rejects any path it cannot
        // find, which turned the rule's own test green-for-nothing by making it a parse error instead.
        projectService: { allowDefaultProject: ['src/__probe__.tsx', 'src/__probe__.ts'] },
        tsconfigRootDir: import.meta.dirname,
      },
    },
  },
  {
    // Tests stay on the untyped tier, deliberately. Measured when this was introduced: the type-checked tier
    // reported 103 findings in tests against 55 in application code, and *all* 77 `no-unsafe-*` among them came
    // from untyped `.mjs` imports (ruleInventory, xlsxCells) and loose mocks — application code had zero. The
    // same call as scoping VSTHRD111 to the libraries: apply the rule where the failure mode is real, and do not
    // pay for strictness over test doubles.
    files: ['src/**/__tests__/**/*.{ts,tsx}', 'src/**/*.test.{ts,tsx}'],
    extends: [js.configs.recommended, ...tseslint.configs.recommended, ...react],
    languageOptions: {
      globals: globals.browser,
      parserOptions: { ecmaFeatures: { jsx: true } },
    },
  },
  {
    // Anything TypeScript outside src/ (config files, scripts) — untyped tier, no project needed.
    files: ['**/*.{ts,tsx}'],
    ignores: ['src/**'],
    extends: [js.configs.recommended, ...tseslint.configs.recommended],
    languageOptions: {
      globals: globals.browser,
      parserOptions: { ecmaFeatures: { jsx: true } },
    },
  },
  {
    // The one sanctioned bypass of `no-empty-pattern`, and it is a framework requirement rather than a
    // preference: Playwright reads a fixture's dependencies out of its destructuring pattern, so `async ({},
    // use)` is how a fixture declares "depends on no other fixture". Naming a parameter instead changes what
    // Playwright injects. Scoped to the fixtures directory so it cannot spread to the flows or drivers.
    //
    // Ends when: Playwright offers a non-destructuring way to declare a dependency-free fixture.
    files: ['smoke/fixtures/**/*.ts'],
    rules: { 'no-empty-pattern': 'off' },
  },
  {
    // i18n regression guard: fail on hardcoded user-facing JSX text so the localization sweep can't
    // regress. `jsx-text-only` scopes to JSX text children (attribute literals like the "PV1.3"
    // placeholder stay out of scope). The `words.exclude` regex allows text with no ASCII letter — i.e.
    // the icon-button glyphs (×, ＋, ▶, ⏸, …) — so only real prose is flagged. Application JSX only
    // (tests may assert literal text). Intentional letter text (e.g. an "ms" unit) has to go through the
    // catalog like everything else — in-source suppressions are banned, so there is no inline escape.
    files: ['src/**/*.{tsx,jsx}'],
    ignores: ['src/**/__tests__/**', 'src/**/*.test.{tsx,jsx}'],
    plugins: { i18next },
    rules: {
      'i18next/no-literal-string': [
        'error',
        { mode: 'jsx-text-only', words: { exclude: ['^[^a-zA-Z]+$'] } },
      ],
    },
  },
  {
    // Domain boundary, the frontend counterpart to Architecture.Tests/LayeringTests. The Simulator and Receiver
    // are two directions of one capability and must stay in lock-step, which the parity rule in CLAUDE.md says
    // they do by sharing through `shared/` — never by reaching into each other. Held by hand until now.
    //
    // ESLint's built-in no-restricted-imports rather than eslint-plugin-import: it expresses exactly this and
    // costs no new dependency.
    files: ['src/simulator/**/*.{ts,tsx}'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            {
              group: ['**/receiver/*', '**/receiver/**'],
              message:
                'The Simulator must not import from the Receiver. Anything both need belongs in src/shared/.',
            },
          ],
        },
      ],
    },
  },
  {
    files: ['src/receiver/**/*.{ts,tsx}'],
    rules: {
      'no-restricted-imports': [
        'error',
        {
          patterns: [
            {
              group: ['**/simulator/*', '**/simulator/**'],
              message:
                'The Receiver must not import from the Simulator. Anything both need belongs in src/shared/.',
            },
          ],
        },
      ],
    },
  },
  {
    // Semantic colour tokens only. `bg-surface`, `text-content`, `border-edge` and friends are defined per
    // `[data-theme]`, so a raw palette class looks right in whichever theme it was written in and wrong in the
    // other. Caught in string and template literals alike, since a class list is often built from both.
    //
    // Exceptions are files, not inline escapes, so the sanctioned set stays countable: `shared/ui/Button.tsx`
    // (success/danger are semantic *by colour* — green means go) and `workspace/workspaceTypes.ts` (workspace
    // identity chips are deliberately fixed hues). Everything else uses tokens.
    //
    // A background with an opacity modifier (`bg-accent/10`) is refused here too, and it has to live in this
    // block: a second config object setting `no-restricted-syntax` would replace these selectors rather than add
    // to them. `themeContrast.test.ts` reads `--name: #hex` declarations, so a blend is a background nothing
    // measures. `bg-black/50` is exempt — a modal scrim, whose text sits on the dialog's own opaque surface. The
    // `\x2F` is a `/`: esquery ends a regex literal at the first one it meets. The two exempt files carry no blend.
    //
    // The silent-catch selectors (SILENT_CATCH, above) share this list for the reason just given. The `.ts` block
    // after this one adds RETURNED_PROSE to it, and the two after that restore what the palette-exempt files keep.
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/**/__tests__/**', 'src/**/*.test.{ts,tsx}'],
    rules: {
      'no-restricted-syntax': ['error', ...SILENT_CATCH, ...TOKENS_ONLY],
    },
  },
  {
    // RETURNED_PROSE, for `.ts` modules. It joins the list rather than sitting in a block of its own for the
    // reason the block above gives: a second `no-restricted-syntax` would replace these selectors, not add to them.
    files: ['src/**/*.ts'],
    ignores: ['src/**/__tests__/**', 'src/**/*.test.ts'],
    rules: {
      'no-restricted-syntax': ['error', ...SILENT_CATCH, ...TOKENS_ONLY, ...RETURNED_PROSE],
    },
  },
  {
    // The palette exceptions: success/danger are semantic *by colour* (green means go), and workspace identity
    // chips are deliberately fixed hues. Being later, these replace the lists above for the two files — dropping
    // the palette selectors and keeping the silent-catch ones, which no file is exempt from, and for the `.ts`
    // one the returned-prose ones as well.
    files: ['src/shared/ui/Button.tsx'],
    rules: { 'no-restricted-syntax': ['error', ...SILENT_CATCH] },
  },
  {
    files: ['src/workspace/workspaceTypes.ts'],
    rules: { 'no-restricted-syntax': ['error', ...SILENT_CATCH, ...RETURNED_PROSE] },
  },
  {
    // Accessibility, gating. It ran advisory in its own config for one change while the backlog was worked
    // through; that backlog is now empty, so it moves here where a regression fails the build. The findings it
    // caught were not pedantic — the workspace tab strip could not be reached from the keyboard at all, and the
    // settings dialog had no Escape handler.
    //
    // Two things worth knowing before adding a tab-like control. The keyboard handler goes on the `role="tab"`
    // element, never on the `role="tablist"` container (a non-interactive role cannot carry one). And these
    // rules read the source *statically*, so `tabIndex`/`onKeyDown` must be literal attributes — arriving via
    // `{...spread}` leaves a correctly-implemented control still reporting. `shared/useTabListNavigation.ts`
    // carries the pattern; `shared/useFocusOnMount.ts` is why no `autoFocus` exception is needed.
    ...jsxA11y.flatConfigs.recommended,
    files: ['src/**/*.{tsx,jsx}'],
    // Tests assert on rendered markup rather than authoring UI, so a finding there is about a fixture.
    ignores: ['src/**/__tests__/**', 'src/**/*.test.{tsx,jsx}'],
  },
  {
    // The renderer is TypeScript only. `allowJs` cannot say so: tsconfig.json turns it on so a test importing an
    // Electron `.cjs` module gets that module's JSDoc types, which would equally let a `.js` file into `src`
    // unchecked. So a JavaScript file there is refused outright, whatever it holds. Last of the blocks that set
    // `no-restricted-syntax`, because a later one would replace this list rather than add to it.
    files: ['src/**/*.{js,jsx,mjs,cjs}'],
    rules: {
      'no-restricted-syntax': [
        'error',
        {
          selector: 'Program',
          message:
            'src is TypeScript only — write this module as .ts or .tsx. See docs/guidelines/coding-guidelines.md.',
        },
      ],
    },
  },
  prettier, // must be last: turns off ESLint rules that conflict with Prettier
])
