import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { ErrorBoundary } from 'react-error-boundary'
import './index.css'
import './i18n/index.js' // initialize i18next before anything renders
import App from './App.jsx'
import { SettingsProvider } from './settings/SettingsProvider.jsx'
import { AppCrash } from './workspace/CrashFallback.jsx'
import { reportError } from './shared/reportError.js'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    {/* The last line: anything outside a workspace's own boundary — the shell, the settings provider — that
        throws while rendering would otherwise leave a blank window. Outside the provider, so a provider that
        throws is caught too. */}
    <ErrorBoundary
      fallbackRender={({ error }) => <AppCrash error={error} />}
      onError={(error) => reportError('the app crashed', error)}
    >
      <SettingsProvider>
        <App />
      </SettingsProvider>
    </ErrorBoundary>
  </StrictMode>,
)
