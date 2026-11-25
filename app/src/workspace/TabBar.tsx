import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { WORKSPACE_TYPES, TYPE_STYLE, UNKNOWN_TYPE_STYLE } from './workspaceTypes.js'
import { useTabListNavigation, type TabProps } from '../shared/useTabListNavigation.js'
import { useFocusOnMount } from '../shared/useFocusOnMount.js'
import { tabDomId, panelDomId } from './workspaceTabIds.js'
import type { WorkspaceTab } from './workspaceContext.js'

function TypeBadge({ type }: { type: string }) {
  const { t } = useTranslation()
  // Every registered workspace type, not the two this started with: the badge renders whichever type the tab
  // holds, so a type listed in `COMPONENTS` and absent here is a name nothing declares.
  // i18n-keys: types.Simulator.name types.Receiver.name types.Generator.name types.Validator.name
  const s = TYPE_STYLE[type] ?? UNKNOWN_TYPE_STYLE
  const label = t(`types.${type}.name`)
  return (
    <span
      className={`inline-flex shrink-0 items-center justify-center w-5 h-5 rounded text-xs text-white ${s.chip}`}
      title={label}
      aria-label={label}
      data-testid={`type-badge-${type}`}
    >
      {s.icon}
    </span>
  )
}

/**
 * The inline rename box, its own component so that "focus on mount" means what it says — it mounts exactly when
 * the user asks to rename. Inlined in `Tab`, the effect would fire on the *tab's* mount, with the ref still
 * empty, and the box would come up unfocused. That also silently broke committing: Enter works by blurring, and
 * blur does nothing on an element that never had focus.
 */
function RenameBox({
  initialName,
  onDone,
}: {
  initialName: string
  /**
   * The rename ended: `name` is what to keep, or null to keep the old one. `fromKeyboard` says whether it ended
   * on Enter or Escape — the cases where focus belongs back on the tab — rather than on a click somewhere else,
   * which has already put focus where the user wanted it.
   */
  onDone: (name: string | null, fromKeyboard: boolean) => void
}) {
  const { t } = useTranslation()
  const [name, setName] = useState(initialName)
  const ref = useFocusOnMount<HTMLInputElement>()
  // Enter and Escape end the rename and unmount this box, and an unmounting input blurs — so without a latch the
  // blur would report a second ending, after the first, and commit a name Escape had just abandoned.
  const done = useRef(false)
  const finish = (value: string | null, fromKeyboard: boolean): void => {
    if (done.current) return
    done.current = true
    onDone(value, fromKeyboard)
  }

  return (
    <input
      ref={ref}
      aria-label={t('a11y.rename')}
      data-testid="tab-rename"
      value={name}
      onChange={(e) => setName(e.target.value)}
      onBlur={() => finish(name, false)}
      onKeyDown={(e) => {
        if (e.key === 'Enter') finish(name, true)
        else if (e.key === 'Escape') finish(null, true)
      }}
      className="min-w-0 bg-surface2 text-content px-1 rounded w-28"
    />
  )
}

interface WorkspaceTabProps {
  tab: WorkspaceTab
  active: boolean
  tabProps: TabProps
  onSelect: (id: string) => void
  onRename: (id: string, displayName: string) => void
  onClose: (id: string) => void
}

function Tab({ tab, active, tabProps, onSelect, onRename, onClose }: WorkspaceTabProps) {
  const { t } = useTranslation()
  const [editing, setEditing] = useState(false)
  const tabRef = useRef<HTMLDivElement>(null)

  // What looks like one tab is a shell holding three things side by side: the tab itself, the rename box while
  // renaming, and ×. They are siblings because a role="tab" is a single control to assistive technology —
  // anything interactive inside it is announced as part of the tab and cannot be reached on its own (axe:
  // nested-interactive). The shell carries the tab's look and no role, so it adds nothing to the tablist.
  return (
    <div
      // Shrinks like a browser tab, down to a floor, and the strip scrolls past that. A tab that cannot shrink
      // wraps its label onto two lines and pushes ＋ and ⚙ off the edge at the window's minimum size.
      className={`flex min-w-32 max-w-48 shrink items-center gap-1 rounded-t border-b-2 ${
        active ? 'bg-surface border-accent' : 'bg-bg border-transparent hover:bg-surface2'
      }`}
    >
      <div
        ref={tabRef}
        role="tab"
        id={tabDomId(tab.workspaceId)}
        aria-controls={panelDomId(tab.workspaceId)}
        aria-selected={active}
        // The keys the strip answers to, announced, because nothing on screen says them: Delete closes (the ×
        // is a mouse affordance and hidden from assistive technology) and F2 renames.
        aria-keyshortcuts="Delete F2"
        // Written out rather than spread: jsx-a11y is a *static* check, so `{...tabProps}` leaves it unable to
        // see the tabIndex and onKeyDown it requires on a role="tab" — the findings survive a correct fix. Being
        // explicit also puts the keyboard contract in view at the call site.
        tabIndex={tabProps.tabIndex}
        onKeyDown={(e) => {
          if (e.key === 'F2') {
            e.preventDefault()
            setEditing(true)
            return
          }
          tabProps.onKeyDown(e)
        }}
        data-tab-id={tabProps['data-tab-id']}
        // The full name, on the tab itself: the label truncates once the strip is crowded, and this is where the
        // rest of it can still be read. The label keeps its own title — the rename hint — for the part it shows.
        title={tab.displayName}
        onClick={() => onSelect(tab.workspaceId)}
        className={`flex items-center gap-2 py-1.5 pl-3 cursor-pointer ${editing ? '' : 'min-w-0 flex-1'}`}
      >
        <TypeBadge type={tab.type} />
        {!editing && (
          <span
            className="min-w-0 truncate text-sm"
            data-testid="tab-label"
            title={t('tabs.renameHint')}
            onDoubleClick={(e) => {
              e.stopPropagation()
              setEditing(true)
            }}
          >
            {tab.displayName}
          </span>
        )}
      </div>
      {editing && (
        <RenameBox
          initialName={tab.displayName}
          onDone={(name, fromKeyboard) => {
            setEditing(false)
            if (name?.trim()) onRename(tab.workspaceId, name.trim())
            // Back to the tab the rename started from, or keyboard focus would fall to the page with the box.
            if (fromKeyboard) tabRef.current?.focus()
          }}
        />
      )}
      <button
        title={t('a11y.closeTab')}
        data-testid="tab-close"
        // A mouse affordance only. Out of the tab order, because a roving tab strip is one Tab stop and a
        // focusable × per tab would double the stops; and hidden from assistive technology, because a button no
        // keyboard can reach is one a screen reader would announce and nobody could press. Delete on the tab is
        // the route to closing, and aria-keyshortcuts says so.
        aria-hidden="true"
        tabIndex={-1}
        className="shrink-0 px-2 py-1.5 text-muted hover:text-err"
        onClick={(e) => {
          e.stopPropagation()
          onClose(tab.workspaceId)
        }}
      >
        ×
      </button>
    </div>
  )
}

/**
 * Which side the new-tab menu hangs from. Whole class names in a lookup, never interpolated — Tailwind's scanner
 * reads source text, so a computed class produces no CSS.
 */
const MENU_ANCHOR = { left: 'left-0', right: 'right-0' } as const

interface TabBarProps {
  tabs: WorkspaceTab[]
  activeId: string | null
  onSelect: (id: string) => void
  onRename: (id: string, displayName: string) => void
  onClose: (id: string) => void
  onOpen: (type: string) => void
  onOpenSettings?: () => void
}

export default function TabBar({
  tabs,
  activeId,
  onSelect,
  onRename,
  onClose,
  onOpen,
  onOpenSettings,
}: TabBarProps) {
  const [menuOpen, setMenuOpen] = useState(false)
  const [menuAnchor, setMenuAnchor] = useState<keyof typeof MENU_ANCHOR>('left')
  const plusRef = useRef<HTMLButtonElement>(null)
  // Escape from anywhere in the menu closes it and puts focus back on ＋ — the item that had it is about to go,
  // and focus left on a removed element falls to the page.
  const closeMenuOnEscape = (event: KeyboardEvent<HTMLButtonElement>): void => {
    if (event.key !== 'Escape' || !menuOpen) return
    setMenuOpen(false)
    plusRef.current?.focus()
  }
  const { t } = useTranslation()
  const { tabProps } = useTabListNavigation({
    ids: tabs.map((tab) => tab.workspaceId),
    activeId,
    onActivate: onSelect,
    onClose,
  })

  // A tab activated off the end of a scrolled strip — opened from ＋, reached by arrow key, or brought forward by
  // another workspace — is otherwise selected where nobody can see it. `nearest` leaves a visible tab where it is.
  // Optional-called because jsdom implements no layout and has no scrollIntoView.
  useEffect(() => {
    if (activeId === null) return
    document
      .getElementById(tabDomId(activeId))
      ?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' })
  }, [activeId])

  return (
    <div className="flex min-w-0 items-end gap-1 px-2 pt-2 bg-bg border-b border-edge">
      {/* The tabs carried role="tab" with no tablist to belong to, which is invalid ARIA — and nothing here was
          reachable by keyboard at all. Both halves are fixed together: the roles now nest correctly, and
          useTabListNavigation supplies the roving tabIndex and arrow handling the role implies.

          The tablist wraps *only* the tabs. The new-tab and settings buttons share the row visually but are not
          tabs, and a tablist that contains them would announce its own controls as part of the tab set.

          It is also the part that scrolls, and the only part: ＋ and ⚙ sit outside it so no number of tabs can
          push them off screen, and the ＋ menu is not clipped by the scroll container it would otherwise be in. */}
      <div
        role="tablist"
        aria-label={t('a11y.workspaceTabs')}
        className="flex min-w-0 items-end gap-1 overflow-x-auto [scrollbar-width:thin]"
      >
        {tabs.map((tab) => (
          <Tab
            key={tab.workspaceId}
            tab={tab}
            active={tab.workspaceId === activeId}
            tabProps={tabProps(tab.workspaceId)}
            onSelect={onSelect}
            onRename={onRename}
            onClose={onClose}
          />
        ))}
      </div>
      <div className="relative shrink-0">
        <button
          ref={plusRef}
          aria-label={t('a11y.newTab')}
          title={t('a11y.newTab')}
          // A disclosure: it shows the buttons below, which follow it in the tab order.
          aria-expanded={menuOpen}
          onKeyDown={closeMenuOnEscape}
          data-testid="new-tab"
          className="px-2 py-1.5 text-muted hover:text-content"
          onClick={(e) => {
            // ＋ follows the last tab, so a crowded strip puts it against ⚙ at the right edge, where a menu hanging
            // rightwards opens off screen. Either half of the window has room for the menu at the minimum size.
            const { left } = e.currentTarget.getBoundingClientRect()
            setMenuAnchor(left > window.innerWidth / 2 ? 'right' : 'left')
            setMenuOpen((o) => !o)
          }}
        >
          ＋
        </button>
        {menuOpen && (
          <div
            className={`absolute z-10 mt-1 w-44 bg-surface rounded shadow-lg border border-edge ${MENU_ANCHOR[menuAnchor]}`}
          >
            {WORKSPACE_TYPES.map(({ type }) => (
              <button
                key={type}
                onKeyDown={closeMenuOnEscape}
                className="block w-full text-left px-3 py-2 text-sm hover:bg-surface2"
                onClick={() => {
                  setMenuOpen(false)
                  onOpen(type)
                }}
              >
                {t('workspace.new', { type: t(`types.${type}.name`) })}
              </button>
            ))}
          </div>
        )}
      </div>
      <button
        aria-label={t('actions.settings')}
        data-testid="open-settings"
        title={t('actions.settings')}
        className="ml-auto shrink-0 self-center px-2 py-1 text-muted hover:text-content text-lg leading-none"
        onClick={onOpenSettings}
      >
        ⚙
      </button>
    </div>
  )
}
