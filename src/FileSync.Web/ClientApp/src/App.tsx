import { useCallback, useEffect, useRef, useState } from 'react'
import { getAgents, getBackendLogs } from './api/webApi'
import type { ConnectedAgent, DiagnosticLogEntry } from './types'
import './App.css'

function App() {
  const [agents, setAgents] = useState<ConnectedAgent[]>([])
  const [backendLogs, setBackendLogs] = useState<DiagnosticLogEntry[]>([])
  const [frontendLogs, setFrontendLogs] = useState<DiagnosticLogEntry[]>([])
  const [loadError, setLoadError] = useState<string | null>(null)
  const hasLoadedRef = useRef(false)
  const lastFailureMessageRef = useRef<string | null>(null)

  const addFrontendLog = useCallback((level: string, message: string) => {
    setFrontendLogs((currentLogs) => [
      {
        timestampUtc: new Date().toISOString(),
        level,
        component: 'React client',
        message,
      },
      ...currentLogs,
    ].slice(0, 50))
  }, [])

  const refreshStatus = useCallback(async () => {
    try {
      const [latestAgents, latestBackendLogs] = await Promise.all([
        getAgents(),
        getBackendLogs(),
      ])

      setAgents(latestAgents)
      setBackendLogs(latestBackendLogs)
      setLoadError(null)
      lastFailureMessageRef.current = null

      if (!hasLoadedRef.current) {
        const message = 'Initial NAS Agent connection status loaded.'
        console.info(message)
        addFrontendLog('Information', message)
        hasLoadedRef.current = true
      }
    } catch (error) {
      const message = error instanceof Error ? error.message : 'The backend status request failed.'
      setLoadError(message)

      // Repeated polling failures should not flood either browser or on-screen diagnostics.
      if (lastFailureMessageRef.current !== message) {
        console.error('Could not load File Sync backend status.', error)
        addFrontendLog('Error', `Could not load backend status: ${message}`)
        lastFailureMessageRef.current = message
      }
    }
  }, [addFrontendLog])

  useEffect(() => {
    const startupMessage = 'File Sync web client started.'
    console.info(startupMessage)
    addFrontendLog('Information', startupMessage)
    void refreshStatus()

    const refreshTimer = window.setInterval(() => {
      void refreshStatus()
    }, 1000)

    return () => window.clearInterval(refreshTimer)
  }, [addFrontendLog, refreshStatus])

  const diagnostics = [...frontendLogs, ...backendLogs]
    .sort((left, right) => right.timestampUtc.localeCompare(left.timestampUtc))

  return (
    <main>
      <header>
        <p className="eyebrow">File Sync</p>
        <h1>NAS connector status</h1>
        <p className="description">
          This first screen only proves that the web backend can receive and track local NAS connections.
        </p>
      </header>

      {loadError && (
        <section className="error-banner" aria-live="polite">
          <strong>Backend unavailable:</strong> {loadError}
        </section>
      )}

      <section className="panel">
        <div className="section-heading">
          <div>
            <p className="eyebrow">Live status</p>
            <h2>Known NAS Agents</h2>
          </div>
          <button type="button" onClick={() => void refreshStatus()}>Refresh now</button>
        </div>

        {agents.length === 0 ? (
          <p className="empty-state">No NAS Agents have connected since this backend was started.</p>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Storage node</th>
                  <th>Agent</th>
                  <th>Status</th>
                  <th>Connected UTC</th>
                  <th>Disconnected UTC</th>
                  <th>Reason</th>
                </tr>
              </thead>
              <tbody>
                {agents.map((agent) => (
                  <tr key={agent.storageNodeId}>
                    <td>{agent.storageNodeId}</td>
                    <td>{agent.agentName}</td>
                    <td>
                      <span className={`status ${agent.connectionState.toLowerCase()}`}>
                        {agent.connectionState}
                      </span>
                    </td>
                    <td>{formatUtc(agent.connectedUtc)}</td>
                    <td>{formatUtc(agent.disconnectedUtc)}</td>
                    <td>{agent.disconnectReason ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="panel">
        <div className="section-heading">
          <div>
            <p className="eyebrow">Diagnostics</p>
            <h2>Recent web logs</h2>
          </div>
          <span className="subtle">Newest first</span>
        </div>

        {diagnostics.length === 0 ? (
          <p className="empty-state">No diagnostic events have been recorded.</p>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>UTC</th>
                  <th>Level</th>
                  <th>Component</th>
                  <th>Message</th>
                </tr>
              </thead>
              <tbody>
                {diagnostics.map((entry, index) => (
                  <tr key={`${entry.timestampUtc}-${entry.component}-${index}`}>
                    <td>{formatUtc(entry.timestampUtc)}</td>
                    <td className={entry.level.toLowerCase()}>{entry.level}</td>
                    <td>{entry.component}</td>
                    <td>{entry.message}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </main>
  )
}

function formatUtc(timestamp: string | null): string {
  return timestamp ? new Date(timestamp).toISOString() : '—'
}

export default App
