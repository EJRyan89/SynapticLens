import { useEffect, useSyncExternalStore } from 'react'
import { useTranslation } from 'react-i18next'
import { dismissNotice, getNotices, raiseNotice, subscribeNotices } from '../shared/appNotices.js'
import { reportError } from '../shared/reportError.js'
import { Alert } from '../shared/ui/index.js'

/** The app's notices, one dismissible line each, under the status banner. `appNotices.ts` says which failures. */
export default function Notices() {
  const { t } = useTranslation('common')
  const notices = useSyncExternalStore(subscribeNotices, getNotices)

  // The settings and the tab session are written to disk from a timer in the main process, after the renderer's
  // save has resolved — so a write that fails there reaches the window only by this road (debouncedSave.cjs).
  useEffect(
    () =>
      window.synapticLens?.onPersistFailed?.(({ what, reason }) =>
        raiseNotice(what === 'settings' ? 'settingsNotSaved' : 'sessionNotSaved', reason),
      ),
    [],
  )

  // A file the stores could not use was kept under another name before any window existed, so what was set aside
  // is read once on mount rather than pushed. The detail names where the original is, which is the one way back.
  useEffect(() => {
    window.synapticLens
      ?.getReadFailures?.()
      .then((failures) => {
        for (const { what, keptAs, reason } of failures) {
          raiseNotice(
            what === 'settings' ? 'settingsNotRead' : 'sessionNotRead',
            `${keptAs}: ${reason}`,
          )
        }
      })
      .catch((err: unknown) => reportError('reading what was set aside at launch failed', err))
  }, [])

  if (notices.length === 0) return null

  return (
    <div className="flex flex-col">
      {notices.map((notice) => (
        <Alert
          key={notice.id}
          // i18n-keys: common:notices.openTabFailed common:notices.renameTabFailed common:notices.closeTabFailed
          // i18n-keys: common:notices.settingsNotSaved common:notices.sessionNotSaved
          // i18n-keys: common:notices.settingsNotRead common:notices.sessionNotRead
          // i18n-keys: common:notices.sessionNotRestored common:notices.themeNotSaved
          title={t(`notices.${notice.kind}`)}
          onDismiss={() => dismissNotice(notice.id)}
          dismissLabel={t('notices.dismiss')}
        >
          {notice.detail}
        </Alert>
      ))}
    </div>
  )
}
