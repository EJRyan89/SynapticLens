import { useEffect, useState, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { useTabListNavigation } from '../shared/useTabListNavigation.js'
import { useDialogFocus } from '../shared/useDialogFocus.js'
import { ThemeSettings } from './ThemeSettings.jsx'
import { GeneralSettings } from './GeneralSettings.jsx'
import { Hl7GeneralSettings } from './Hl7GeneralSettings.jsx'
import { Hl7SimulatorSettings } from './Hl7SimulatorSettings.jsx'
import { Hl7ReceiverSettings } from './Hl7ReceiverSettings.jsx'
import type { SettingsLocation } from '../workspace/shellActions.js'

interface SettingsTab {
  id: string
  labelKey: string
  Panel: () => ReactNode
}
interface SettingsNode {
  id: string
  labelKey: string
  tabs: SettingsTab[]
}

// The dialog's shape mirrors the settings schema: left-hand nodes are top-level modules (common → `General`,
// `hl7`, and future protocols like DICOM/FHIR), each with its own tabs for that module's sub-areas
// (hl7.simulator, hl7.receiver, …). A node's tab strip is hidden while it has a single tab, so `General`
// stays uncluttered today and grows one automatically the moment a second tab is added.
//
// Each protocol node leads with a `General` tab for its module-wide preferences. Tab ids are unique across
// nodes (e.g. `hl7General`) even though the displayed label is shared ("General"), so routing stays
// unambiguous — the label is the same because both are, to the reader, "the general settings".
//
// Feed presentation (columns + retention buffer) lives on HL7's per-domain Simulator/Receiver tabs, beside each
// domain's connection defaults — the data is under `hl7.{simulator,receiver}`, and the settings are HL7-specific
// (HL7-aware columns are coming), so a per-domain tab is the honest home rather than a top-level node.
//
// Each Panel is one module under src/settings/, so adding a tab is an import plus an entry here. This file is
// the registry and the chrome, nothing else — panels do not know they are in a dialog.
//
// Not here yet, one entry away: an `Analyzer` tab under HL7 (that module's UI is parked pending redesign).
const NODES: SettingsNode[] = [
  {
    id: 'general',
    labelKey: 'nodes.general',
    tabs: [
      { id: 'general', labelKey: 'tabs.general', Panel: GeneralSettings },
      { id: 'theme', labelKey: 'tabs.theme', Panel: ThemeSettings },
    ],
  },
  {
    id: 'hl7',
    labelKey: 'nodes.hl7',
    tabs: [
      { id: 'hl7General', labelKey: 'tabs.general', Panel: Hl7GeneralSettings },
      { id: 'simulator', labelKey: 'tabs.simulator', Panel: Hl7SimulatorSettings },
      { id: 'receiver', labelKey: 'tabs.receiver', Panel: Hl7ReceiverSettings },
    ],
  },
]

/**
 * Global settings dialog (opened from the header gear): module nodes on the left, their tabs on top.
 *
 * `at` opens it on a particular page — how a note beside a check takes the operator straight to the setting it
 * names. Applied on each opening, so it lands there however the dialog was left; without it the dialog opens where
 * it was last, which is the gear's behaviour.
 */
export default function SettingsDialog({
  open,
  onClose,
  at,
}: {
  open: boolean
  onClose: () => void
  at?: SettingsLocation | null
}) {
  const { t } = useTranslation('settings')
  // i18n-keys: nodes.general nodes.hl7 tabs.general tabs.theme tabs.simulator tabs.receiver
  const [nodeId, setNodeId] = useState(at?.node ?? NODES[0].id)
  const [tabId, setTabId] = useState<string | null>(at?.tab ?? null)

  // Adjusted while rendering, on the opening itself, rather than in an effect — an effect would paint one frame of
  // the old page first, and set state in a cascade the lint rule exists to stop.
  const [wasOpen, setWasOpen] = useState(open)
  if (open !== wasOpen) {
    setWasOpen(open)
    if (open && at) {
      setNodeId(at.node)
      setTabId(at.tab ?? null)
    }
  }
  // In on open, held inside while open, back to the gear on close — see useDialogFocus for why each matters.
  const panelRef = useDialogFocus<HTMLDivElement>(open)

  // Derived (not synced via an effect) so the tab always resolves to one the active node actually has:
  // the user's pick if it belongs to this node, otherwise the node's first tab.
  const node = NODES.find((n) => n.id === nodeId) ?? NODES[0]
  const tab = node.tabs.find((x) => x.id === tabId) ?? node.tabs[0]

  // Both strips run the same navigation as the workspace tabs — the module list down its column, the section
  // tabs across their row. Neither is closable, so no onClose: Delete stays available to whatever has focus.
  const { tabProps: moduleProps } = useTabListNavigation({
    ids: NODES.map((n) => n.id),
    activeId: node.id,
    onActivate: (id) => {
      setNodeId(id)
      setTabId(null) // land on the node's first tab
    },
    orientation: 'vertical',
  })
  const { tabProps: sectionProps } = useTabListNavigation({
    ids: node.tabs.map((x) => x.id),
    activeId: tab.id,
    onActivate: setTabId,
  })

  // Escape closes. The listener is on `document` rather than the panel for two reasons: a handler on the
  // role="dialog" element trips jsx-a11y/no-noninteractive-element-interactions, and a panel-scoped listener
  // would only fire while focus is inside — so Escape would stop working the moment focus drifted.
  useEffect(() => {
    if (!open) {
      return
    }
    const onKeyDown = (event: KeyboardEvent): void => {
      if (event.key === 'Escape') {
        onClose()
      }
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [open, onClose])

  if (!open) return null

  const ActivePanel = tab.Panel
  const panelId = 'settings-panel'
  // The panel is named by whichever strip is the more specific one on screen: the section tab when that strip
  // renders, otherwise the module node (the General node has a single tab, so its strip is hidden).
  const panelLabelledBy =
    node.tabs.length > 1 ? `settings-tab-${tab.id}` : `settings-node-${node.id}`

  return (
    // role="presentation" is the honest description of a backdrop: it carries no meaning, only a redundant
    // mouse shortcut for dismissal whose keyboard equivalent is Escape above. Dismissing on a self-targeted
    // click also let the panel's stopPropagation handler go away, removing a finding rather than muting it.
    <div
      role="presentation"
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/50"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose()
      }}
    >
      <div
        ref={panelRef}
        role="dialog"
        aria-modal="true"
        aria-label={t('title')}
        tabIndex={-1}
        className="bg-surface text-content border border-edge rounded-lg w-[46rem] max-w-[92vw] p-5 shadow-xl"
      >
        <div className="flex items-center justify-between mb-4">
          <h2 className="font-semibold">{t('title')}</h2>
          <button
            aria-label={t('a11y.close')}
            title={t('a11y.close')}
            className="text-muted hover:text-content"
            onClick={onClose}
          >
            ×
          </button>
        </div>

        <div className="flex gap-5">
          <div
            role="tablist"
            aria-orientation="vertical"
            aria-label={t('a11y.modules')}
            className="w-40 shrink-0 space-y-1 border-r border-edge pr-3"
          >
            {NODES.map((n) => {
              const active = n.id === node.id
              return (
                <button
                  key={n.id}
                  role="tab"
                  id={`settings-node-${n.id}`}
                  aria-controls={panelId}
                  aria-selected={active}
                  tabIndex={moduleProps(n.id).tabIndex}
                  onKeyDown={moduleProps(n.id).onKeyDown}
                  data-tab-id={n.id}
                  onClick={() => {
                    setNodeId(n.id)
                    setTabId(null) // land on the node's first tab
                  }}
                  className={`w-full text-left px-3 py-2 rounded text-sm transition-colors ${
                    active
                      ? 'bg-accent text-accent-fg'
                      : 'text-muted hover:bg-surface2 hover:text-content'
                  }`}
                >
                  {t(n.labelKey)}
                </button>
              )
            })}
          </div>

          <div className="flex-1 min-w-0">
            {node.tabs.length > 1 && (
              <div
                role="tablist"
                aria-label={t('a11y.sections')}
                className="flex gap-1 border-b border-edge mb-4"
              >
                {node.tabs.map((x) => {
                  const active = x.id === tab.id
                  return (
                    <button
                      key={x.id}
                      role="tab"
                      id={`settings-tab-${x.id}`}
                      aria-controls={panelId}
                      aria-selected={active}
                      tabIndex={sectionProps(x.id).tabIndex}
                      onKeyDown={sectionProps(x.id).onKeyDown}
                      data-tab-id={x.id}
                      onClick={() => setTabId(x.id)}
                      className={`px-3 py-1.5 text-sm border-b-2 -mb-px transition-colors ${
                        active
                          ? 'border-accent text-content'
                          : 'border-transparent text-muted hover:text-content'
                      }`}
                    >
                      {t(x.labelKey)}
                    </button>
                  )
                })}
              </div>
            )}

            <div
              role="tabpanel"
              id={panelId}
              aria-labelledby={panelLabelledBy}
              className="min-h-[20rem] max-h-[70vh] overflow-y-auto pr-1"
            >
              <ActivePanel />
            </div>
          </div>
        </div>
      </div>
    </div>
  )
}
