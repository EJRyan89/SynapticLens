import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { WORKSPACE_TYPES } from './workspaceTypes.js'
import type { LandingSection, LandingSectionProvider, RecentItem } from './landingSections.js'
import type { LandingLayout } from '../settings/settingsContext.js'
import { ListButton, Panel } from '../shared/ui/index.js'
import { useFailureText } from '../shared/failureText.js'
import { useShellAction } from './useShellAction.js'

// One column per workspace type, so the grid can't drift out of step with WORKSPACE_TYPES the way a
// hardcoded count does. Spelled out as literal classes because Tailwind scans source for whole class
// names — an interpolated `sm:grid-cols-${n}` would never be generated.
const GRID_COLS: Record<number, string> = {
  1: 'sm:grid-cols-1',
  2: 'sm:grid-cols-2',
  3: 'sm:grid-cols-3',
  4: 'sm:grid-cols-4',
}

// The same four types read as a wide row on their own and as a 2x2 beside a panel. Whole class names, same
// reason as above.
const SIDE_BY_SIDE_COLS: Record<number, string> = {
  1: 'sm:grid-cols-1',
  2: 'sm:grid-cols-2',
  3: 'sm:grid-cols-2',
  4: 'sm:grid-cols-2',
}

/**
 * Shown when no workspace tabs are open: start a workspace directly, rather than discovering the ＋ menu.
 *
 * **This component knows nothing about HL7**, and that is deliberate rather than incidental. It renders
 * `LandingSection`s handed to it, and each item names the workspace types that can open it — so the page can
 * offer "replay this" without knowing what "this" is. A future protocol contributes a provider; nothing here
 * changes. `providers` is a prop so tests can drive it with a fixed list and exercise that genericism instead of
 * taking it on trust.
 */
export default function Landing({
  onOpen,
  providers = [],
  layout = 'cardsAndRecent',
}: {
  onOpen: (type: string, sourceId?: string) => void
  providers?: LandingSectionProvider[]
  layout?: LandingLayout
}) {
  const { t } = useTranslation()
  // Dynamic keys below resolve per workspace type; declared here so the i18n key-check can verify them. All four
  // registered types, because the card grid renders whatever `workspaceTypes` holds.
  // i18n-keys: types.Simulator.name types.Receiver.name types.Generator.name types.Validator.name
  // i18n-keys: types.Simulator.description types.Receiver.description
  // i18n-keys: types.Generator.description types.Validator.description
  const sections = useSections(layout === 'cardsAndRecent' ? providers : [])

  // Resolved rather than assumed from the setting: a provider can decline (no library folder configured, say),
  // and reserving a column for a panel that never arrives leaves the cards in 57% of the width with a phantom
  // gap beside them — measured at 1512px before this was conditional.
  const showSections = sections.length > 0
  const cols = showSections ? SIDE_BY_SIDE_COLS : GRID_COLS

  return (
    // Top-anchored, not centred: centring is what left 259px of dead space above and below the content.
    <div className="flex-1 overflow-auto p-8">
      <div className="mx-auto max-w-6xl">
        <div className="mb-6">
          <h1 className="text-2xl font-semibold">{t('landing.title')}</h1>
          <p className="text-muted mt-1">{t('landing.subtitle')}</p>
        </div>

        <div className={showSections ? 'grid gap-6 lg:grid-cols-[1.35fr_1fr]' : ''}>
          <div
            data-testid="landing-grid"
            className={`grid gap-4 ${cols[WORKSPACE_TYPES.length] ?? 'sm:grid-cols-2'}`}
          >
            {WORKSPACE_TYPES.map((wt) => (
              <button
                key={wt.type}
                onClick={() => onOpen(wt.type)}
                // `flex flex-col` is load-bearing, not layout decoration: the grid stretches every card to the
                // tallest, and a <button> vertically *centres* its content block by UA default — so a card whose
                // description wraps one line shorter had its whole block, icon included, nudged down. Measured
                // before the fix: Receiver's icon sat 10px below the other three, and its footer 10px above
                // theirs. Making the button a column anchors the content to the top instead.
                className={`flex flex-col text-left bg-surface border border-edge rounded-lg p-5 transition-colors ${wt.hoverBorder} hover:bg-surface2`}
              >
                <span
                  className={`inline-flex items-center justify-center w-10 h-10 rounded-lg text-lg text-white ${wt.chip}`}
                  aria-hidden="true"
                >
                  {wt.icon}
                </span>
                <div className="mt-3 font-medium">{t(`types.${wt.type}.name`)}</div>
                <p className="mt-1 text-sm text-muted">{t(`types.${wt.type}.description`)}</p>
                {/* `mt-auto` pins the footer to the bottom of the stretched card, so the four line up with each
                    other rather than each floating under a description of its own length. */}
                <span className="mt-auto pt-3 inline-block text-xs text-muted">
                  {t('workspace.newArrow', { type: t(`types.${wt.type}.name`) })}
                </span>
              </button>
            ))}
          </div>

          {showSections && (
            <div className="space-y-4">
              {sections.map((s) => (
                <SectionPanel key={s.id} section={s} onOpen={onOpen} />
              ))}
            </div>
          )}
        </div>

        <p className="text-xs text-muted mt-6">{t('landing.tip')}</p>
      </div>
    </div>
  )
}

/**
 * Resolves every provider once, and reports what came back so the caller can lay itself out around the answer.
 *
 * In the parent rather than in a child component because the column count depends on whether anything arrived,
 * and a child that renders `null` cannot tell its parent to stop reserving a column for it.
 */
function useSections(providers: LandingSectionProvider[]): LandingSection[] {
  const [sections, setSections] = useState<LandingSection[]>([])

  useEffect(() => {
    let live = true
    // A provider that throws outright is treated as absent rather than taking the page down with it — a
    // provider that wants to say "I could not read my store" returns `error: true`, which is a rendered state.
    void Promise.all(providers.map((p) => p().catch(() => null))).then((results) => {
      if (live) setSections(results.filter((s): s is LandingSection => s !== null))
    })
    return () => {
      live = false
    }
  }, [providers])

  return sections
}

function SectionPanel({
  section,
  onOpen,
}: {
  section: LandingSection
  onOpen: (type: string, sourceId?: string) => void
}) {
  const { t } = useTranslation()
  const failureText = useFailureText()
  return (
    <Panel className="p-3">
      <div className="text-sm font-medium mb-2">{t(section.titleKey)}</div>
      {section.error ? (
        // Distinct from "nothing here", and the distinction is the whole point: rendering a failed read as an
        // empty list tells the user they have nothing when in fact nobody looked. The cause names the failure
        // where there is one; with none, `failureText` falls through to the generic sentence.
        <p className="text-xs text-err">
          {failureText(section.cause, t('landing.sections.unavailable'))}
        </p>
      ) : section.items.length === 0 ? (
        <p className="text-xs text-muted">{t('landing.sections.empty')}</p>
      ) : (
        <ul className="space-y-1">
          {section.items.map((item) => (
            <li key={item.id}>
              <ItemRow item={item} onOpen={onOpen} />
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}

/**
 * One item and its actions.
 *
 * The row itself is not clickable — every action is its own labelled control, because "what does clicking this
 * do?" was the objection that shaped this whole design. A row that opened *something* would be back where the
 * first draft was.
 */
function ItemRow({
  item,
  onOpen,
}: {
  item: RecentItem
  onOpen: (type: string, sourceId?: string) => void
}) {
  const { t } = useTranslation()
  const [busy, setBusy] = useState(false)
  const shellAction = useShellAction()

  return (
    <div className="rounded border border-edge px-2 py-1.5">
      <div className="flex items-baseline gap-2">
        <span className="truncate font-mono text-xs" title={item.label}>
          {item.label}
        </span>
        <span className="ml-auto shrink-0 text-xs text-muted">
          {item.detail.map((part) => t(part.key, part.params ?? {})).join(' · ')}
        </span>
      </div>
      <div className="mt-1 flex gap-1">
        {item.openIn.map((action) => (
          <ListButton
            key={action.type}
            variant="chip"
            disabled={busy}
            data-testid={`open-${action.type}-${item.id}`}
            onClick={() => {
              setBusy(true)
              // Resolving can fail on its own — for a file, the import — and that failure is the item's to
              // report: the button comes back for another try, and the notice says why it did nothing.
              const opening = action.resolve().then((sourceId) => onOpen(action.type, sourceId))
              void opening.catch(() => setBusy(false))
              shellAction('openTabFailed', opening)
            }}
          >
            {/* The verb is the provider's choice, so its expansions are declared where they are rendered rather
                than where they are named. i18n-keys: landing.actions.replay landing.actions.validate */}
            {t(`landing.actions.${action.labelKey}`)}
          </ListButton>
        ))}
      </div>
    </div>
  )
}
