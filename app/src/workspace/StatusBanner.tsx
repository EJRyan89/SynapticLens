import { useEffect, useState, useSyncExternalStore } from 'react'
import { useTranslation } from 'react-i18next'
import { getLiveState, reconnect, subscribeLiveState } from '../api/signalr.js'
import { Alert, Button } from '../shared/ui/index.js'
import { isBackendGone, type ApiState } from './apiState.js'

/**
 * The backend's state as the Electron main process reports it: read once on mount, then followed. Null in a
 * browser, where there is no bridge and so no process of ours to report on.
 */
function useApiState(): ApiState | null {
  const [state, setState] = useState<ApiState | null>(null)
  useEffect(() => {
    const bridge = window.synapticLens
    if (!bridge?.getApiState) return
    let live = true
    void bridge.getApiState().then((initial) => {
      if (live) setState(initial)
    })
    const stop = bridge.onApiState((next) => setState(next))
    return () => {
      live = false
      stop()
    }
  }, [])
  return state
}

/** Why the backend is gone, as one sentence. */
function useBackendReason() {
  const { t } = useTranslation('common')
  return (state: ApiState): string => {
    if (state.status === 'failed' && state.cause === 'timeout')
      return t('status.backend.why.timeout')
    if (state.status === 'failed' && state.cause === 'spawn')
      return t('status.backend.why.spawn', { detail: state.detail })
    if (state.status === 'failed' || state.status === 'exited') {
      return state.code !== null
        ? t('status.backend.why.exitCode', { code: state.code })
        : t('status.backend.why.exitSignal', { signal: state.signal })
    }
    return ''
  }
}

/**
 * The app's one statement about the things every workspace depends on: the backend process and the live connection
 * to it. Either failing looks, from inside a workspace, like a panel that stopped answering — so this says which,
 * and offers the one thing that helps.
 *
 * **Only the worst is shown.** A dead backend drops the live connection with it, and offering Reconnect against a
 * process that is not there would be a button that cannot work. A restart is the one recovery for a backend that is
 * gone: it takes every workspace's streams, receivers and sources with it, so a fresh app is the honest fix.
 */
export default function StatusBanner() {
  const { t } = useTranslation('common')
  const api = useApiState()
  const live = useSyncExternalStore(subscribeLiveState, getLiveState)
  const reason = useBackendReason()

  if (api && isBackendGone(api)) {
    return (
      <Alert
        title={t(api.status === 'exited' ? 'status.backend.exited' : 'status.backend.failed')}
        actions={
          <Button size="sm" onClick={() => void window.synapticLens?.relaunch()}>
            {t('status.backend.restart')}
          </Button>
        }
      >
        {reason(api)} {t('status.backend.consequence')}
      </Alert>
    )
  }

  if (live === 'reconnecting') {
    return (
      <Alert tone="warning" live="status" title={t('status.live.reconnecting')}>
        {t('status.live.reconnectingBody')}
      </Alert>
    )
  }

  if (live === 'disconnected') {
    return (
      <Alert
        title={t('status.live.stopped')}
        actions={
          <Button size="sm" variant="secondary" onClick={() => void reconnect()}>
            {t('status.live.reconnect')}
          </Button>
        }
      >
        {t('status.live.stoppedBody')}
      </Alert>
    )
  }

  return null
}
