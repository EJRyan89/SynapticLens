import { useTranslation } from 'react-i18next'
import { Alert, Button } from '../shared/ui/index.js'
import { reasonOf } from '../shared/appNotices.js'

/**
 * What a tab shows in place of a workspace that threw while rendering.
 *
 * Its streams and receivers live in the backend under the tab's workspace id, so reloading costs only what was on
 * screen — which is why reloading is offered first, and closing the tab second.
 */
export function WorkspaceCrash({
  error,
  onReload,
  onClose,
}: {
  error: unknown
  onReload: () => void
  onClose: () => void
}) {
  const { t } = useTranslation('common')
  return (
    <div className="p-4">
      <Alert
        title={t('crash.workspace.title')}
        actions={
          <>
            <Button size="sm" onClick={onReload}>
              {t('crash.workspace.reload')}
            </Button>
            <Button size="sm" variant="secondary" onClick={onClose}>
              {t('crash.workspace.close')}
            </Button>
          </>
        }
      >
        <p>{t('crash.workspace.body')}</p>
        <p className="mt-1 font-mono text-xs text-muted">{reasonOf(error)}</p>
      </Alert>
    </div>
  )
}

/**
 * What the window shows when something outside every workspace threw while rendering — the shell itself. Nothing
 * on screen can be trusted at that point, so the one action is a fresh start: a relaunch in the desktop app, a
 * reload in a browser.
 */
export function AppCrash({ error }: { error: unknown }) {
  const { t } = useTranslation('common')
  const restart = () => {
    const bridge = window.synapticLens
    if (bridge?.relaunch) void bridge.relaunch()
    else window.location.reload()
  }
  return (
    <div className="flex h-screen items-start justify-center bg-bg p-8 text-content">
      <div className="w-full max-w-2xl">
        <Alert
          title={t('crash.app.title')}
          actions={
            <Button size="sm" onClick={restart}>
              {t('status.backend.restart')}
            </Button>
          }
        >
          <p>{t('crash.app.body')}</p>
          <p className="mt-1 font-mono text-xs text-muted">{reasonOf(error)}</p>
        </Alert>
      </div>
    </div>
  )
}
