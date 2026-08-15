import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import {
  cancelDownloadRequest,
  clearDownloadRequests,
  createDownloadRequest,
  getAgents,
  getBackendLogs,
  getDownloadUrl,
  getDownloadRequests,
  getFiles,
} from './api/webApi'
import type { ConnectedAgent, DiagnosticLogEntry, PublishedDownloadRequest, PublishedFileEntry } from './types'
import './App.css'

const rootFolderPath = ''

function startBrowserDownload(deliveryUrl: string, fileName: string) {
  const downloadLink = document.createElement('a')
  downloadLink.href = deliveryUrl
  downloadLink.download = fileName
  downloadLink.style.display = 'none'
  document.body.appendChild(downloadLink)
  downloadLink.click()
  downloadLink.remove()
}

function App() {
  const [agents, setAgents] = useState<ConnectedAgent[]>([])
  const [catalogEntries, setCatalogEntries] = useState<PublishedFileEntry[]>([])
  const [downloadRequests, setDownloadRequests] = useState<PublishedDownloadRequest[]>([])
  const [backendLogs, setBackendLogs] = useState<DiagnosticLogEntry[]>([])
  const [frontendLogs, setFrontendLogs] = useState<DiagnosticLogEntry[]>([])
  const [selectedStorageNodeId, setSelectedStorageNodeId] = useState('')
  const [currentFolderPath, setCurrentFolderPath] = useState(rootFolderPath)
  const [statusError, setStatusError] = useState<string | null>(null)
  const [catalogError, setCatalogError] = useState<string | null>(null)
  const [downloadRequestError, setDownloadRequestError] = useState<string | null>(null)
  const [isCatalogLoading, setIsCatalogLoading] = useState(false)
  const [requestingRelativePaths, setRequestingRelativePaths] = useState<string[]>([])
  const [isClearingDownloadRequests, setIsClearingDownloadRequests] = useState(false)
  const [cancellingRequestIds, setCancellingRequestIds] = useState<string[]>([])
  const hasLoadedStatusRef = useRef(false)
  const lastStatusFailureRef = useRef<string | null>(null)
  const lastCatalogFailureRef = useRef<string | null>(null)
  const lastDownloadRequestFailureRef = useRef<string | null>(null)
  const lastCatalogNodeRef = useRef<string | null>(null)
  const browserDownloadsAwaitingCompletionRef = useRef(new Set<string>())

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
      setStatusError(null)
      lastStatusFailureRef.current = null

      if (!hasLoadedStatusRef.current) {
        const message = 'Initial NAS Agent connection status loaded.'
        console.info(message)
        addFrontendLog('Information', message)
        hasLoadedStatusRef.current = true
      }
    } catch (error) {
      const message = error instanceof Error ? error.message : 'The backend status request failed.'
      setStatusError(message)

      // Repeated polling failures should not flood either browser or on-screen diagnostics.
      if (lastStatusFailureRef.current !== message) {
        console.error('Could not load File Sync backend status.', error)
        addFrontendLog('Error', `Could not load backend status: ${message}`)
        lastStatusFailureRef.current = message
      }
    }
  }, [addFrontendLog])

  const refreshCatalog = useCallback(async (storageNodeId: string) => {
    if (!storageNodeId) {
      setCatalogEntries([])
      setCatalogError(null)
      return
    }

    setIsCatalogLoading(true)

    try {
      const latestEntries = await getFiles(storageNodeId)
      setCatalogEntries(latestEntries)
      setCatalogError(null)
      lastCatalogFailureRef.current = null

      if (lastCatalogNodeRef.current !== storageNodeId) {
        const message = `Loaded ${latestEntries.length} catalog entries for NAS node ${storageNodeId}.`
        console.info(message)
        addFrontendLog('Information', message)
        lastCatalogNodeRef.current = storageNodeId
      }
    } catch (error) {
      const message = error instanceof Error ? error.message : 'The catalog request failed.'
      setCatalogError(message)

      if (lastCatalogFailureRef.current !== message) {
        console.error(`Could not load the catalog for NAS node ${storageNodeId}.`, error)
        addFrontendLog('Error', `Could not load catalog for ${storageNodeId}: ${message}`)
        lastCatalogFailureRef.current = message
      }
    } finally {
      setIsCatalogLoading(false)
    }
  }, [addFrontendLog])

  const refreshDownloadRequests = useCallback(async (storageNodeId: string) => {
    if (!storageNodeId) {
      setDownloadRequests([])
      setDownloadRequestError(null)
      return
    }

    try {
      const latestRequests = await getDownloadRequests(storageNodeId)
      setDownloadRequests(latestRequests)
      setDownloadRequestError(null)
      lastDownloadRequestFailureRef.current = null
    } catch (error) {
      const message = error instanceof Error ? error.message : 'The download request status request failed.'
      setDownloadRequestError(message)

      if (lastDownloadRequestFailureRef.current !== message) {
        console.error(`Could not load download requests for NAS node ${storageNodeId}.`, error)
        addFrontendLog('Error', `Could not load download requests for ${storageNodeId}: ${message}`)
        lastDownloadRequestFailureRef.current = message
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

  useEffect(() => {
    setSelectedStorageNodeId((currentSelection) => {
      if (currentSelection && agents.some((agent) => agent.storageNodeId === currentSelection)) {
        return currentSelection
      }

      return agents[0]?.storageNodeId ?? ''
    })
  }, [agents])

  useEffect(() => {
    setCurrentFolderPath(rootFolderPath)
    setDownloadRequests([])
    void refreshCatalog(selectedStorageNodeId)
    void refreshDownloadRequests(selectedStorageNodeId)

    if (!selectedStorageNodeId) {
      return undefined
    }

    const refreshTimer = window.setInterval(() => {
      void refreshCatalog(selectedStorageNodeId)
      void refreshDownloadRequests(selectedStorageNodeId)
    }, 2000)

    return () => window.clearInterval(refreshTimer)
  }, [refreshCatalog, refreshDownloadRequests, selectedStorageNodeId])

  useEffect(() => {
    if (currentFolderPath && !catalogEntries.some((entry) =>
      entry.isDirectory && entry.relativePath === currentFolderPath)) {
      setCurrentFolderPath(rootFolderPath)
    }
  }, [catalogEntries, currentFolderPath])

  useEffect(() => {
    for (const request of downloadRequests) {
      if (!browserDownloadsAwaitingCompletionRef.current.has(request.requestId)) {
        continue
      }

      if (request.status === 'Ready') {
        browserDownloadsAwaitingCompletionRef.current.delete(request.requestId)
        startBrowserDownload(getDownloadUrl(request.requestId), request.fileName)
        addFrontendLog('Information', 'S3 upload completed and the browser download started for ' + request.relativePath + '.')
      } else if (request.status === 'Failed' || request.status === 'Cancelled') {
        browserDownloadsAwaitingCompletionRef.current.delete(request.requestId)
        const reason = request.status === 'Cancelled' ? 'was cancelled' : 'failed'
        addFrontendLog('Warning', 'The browser download was not started because delivery ' + reason + ' for ' + request.relativePath + '.')
      }
    }
  }, [addFrontendLog, downloadRequests])

  const visibleEntries = useMemo(() => {
    return catalogEntries
      .filter((entry) => getParentFolderPath(entry.relativePath) === currentFolderPath)
      .sort(compareEntries)
  }, [catalogEntries, currentFolderPath])

  const breadcrumbs = getBreadcrumbs(currentFolderPath)
  const diagnostics = [...frontendLogs, ...backendLogs]
    .sort((left, right) => right.timestampUtc.localeCompare(left.timestampUtc))

  const handleStorageNodeChanged = (storageNodeId: string) => {
    setSelectedStorageNodeId(storageNodeId)
    setCurrentFolderPath(rootFolderPath)
  }

  const refreshAll = () => {
    const message = 'Manual web status, catalog, and download request refresh requested.'
    console.info(message)
    addFrontendLog('Information', message)
    void refreshStatus()
    void refreshCatalog(selectedStorageNodeId)
    void refreshDownloadRequests(selectedStorageNodeId)
  }

  const handleDownload = async (entry: PublishedFileEntry) => {
    if (!selectedStorageNodeId) {
      return
    }

    setRequestingRelativePaths((currentPaths) => [...currentPaths, entry.relativePath])

    try {
      const request = await createDownloadRequest(selectedStorageNodeId, entry.relativePath)
      setDownloadRequests((currentRequests) => [
        request,
        ...currentRequests.filter((currentRequest) => currentRequest.requestId !== request.requestId),
      ])
      setDownloadRequestError(null)

      let message: string

      if (request.status === 'Ready') {
        startBrowserDownload(getDownloadUrl(request.requestId), request.fileName)
        message = 'Reused the current S3 upload and started the browser download for ' + entry.relativePath + '.'
      } else if (request.status === 'Failed') {
        message = 'Download request for ' + entry.relativePath + ' was recorded as failed: ' +
          (request.failureMessage ?? 'No reason supplied.')
      } else {
        browserDownloadsAwaitingCompletionRef.current.add(request.requestId)
        message = 'Download request for ' + entry.relativePath + ' was queued as connector job ' +
          (request.connectorJobId ?? 'pending') + '.'
      }
      console.info(message)
      addFrontendLog(request.status === 'Failed' ? 'Warning' : 'Information', message)
    } catch (error) {
      const message = error instanceof Error ? error.message : 'The download request could not be created.'
      setDownloadRequestError(message)
      console.error(`Could not create a download request for ${entry.relativePath}.`, error)
      addFrontendLog('Error', `Could not request ${entry.relativePath}: ${message}`)
    } finally {
      setRequestingRelativePaths((currentPaths) =>
        currentPaths.filter((relativePath) => relativePath !== entry.relativePath))
    }
  }

  const handleClearDownloadRequests = async () => {
    if (!selectedStorageNodeId) {
      return
    }

    setIsClearingDownloadRequests(true)

    try {
      const reset = await clearDownloadRequests(selectedStorageNodeId)
      setDownloadRequests([])
      browserDownloadsAwaitingCompletionRef.current.clear()
      setDownloadRequestError(null)

      const activeWorkDescription = reset.activeJobCancellationRequested
        ? ' An active upload was asked to stop.'
        : ''
      const message = 'Cleared ' + reset.removedRequestCount + ' request record(s) and ' +
        reset.removedQueuedJobCount + ' queued connector job(s) for ' +
        selectedStorageNodeId + '.' + activeWorkDescription
      console.info(message)
      addFrontendLog('Information', message)
    } catch (error) {
      const message = error instanceof Error ? error.message : 'The download request reset failed.'
      setDownloadRequestError(message)
      console.error('Could not reset download requests for ' + selectedStorageNodeId + '.', error)
      addFrontendLog('Error', 'Could not reset download requests for ' + selectedStorageNodeId + ': ' + message)
    } finally {
      setIsClearingDownloadRequests(false)
    }
  }

  const handleCancelDownloadRequest = async (request: PublishedDownloadRequest) => {
    setCancellingRequestIds((currentIds) => [...currentIds, request.requestId])

    try {
      const cancelledRequest = await cancelDownloadRequest(request.requestId)
      setDownloadRequests((currentRequests) => currentRequests.map((currentRequest) =>
        currentRequest.requestId === cancelledRequest.requestId ? cancelledRequest : currentRequest))
      browserDownloadsAwaitingCompletionRef.current.delete(request.requestId)
      setDownloadRequestError(null)

      const message = 'Cancelled ' + request.relativePath +
        (request.status === 'Uploading' ? '; the active upload was asked to stop.' : '; the queued upload was removed.')
      console.info(message)
      addFrontendLog('Information', message)
    } catch (error) {
      const message = error instanceof Error ? error.message : 'The upload cancellation failed.'
      setDownloadRequestError(message)
      console.error('Could not cancel download request ' + request.requestId + '.', error)
      addFrontendLog('Error', 'Could not cancel ' + request.relativePath + ': ' + message)
    } finally {
      setCancellingRequestIds((currentIds) => currentIds.filter((requestId) => requestId !== request.requestId))
    }
  }

  return (
    <main>
      <header>
        <p className="eyebrow">File Sync</p>
        <h1>NAS file browser</h1>
        <p className="description">
          Browse the table of contents currently published by a connected NAS connector. Download reuses a current S3 upload or uploads the file, then starts the browser download.
        </p>
      </header>

      {statusError && (
        <section className="error-banner" aria-live="polite">
          <strong>Backend status unavailable:</strong> {statusError}
        </section>
      )}

      <section className="panel">
        <div className="section-heading">
          <div>
            <p className="eyebrow">Catalog</p>
            <h2>Browse NAS files</h2>
          </div>
          <button type="button" onClick={refreshAll}>Refresh now</button>
        </div>

        {agents.length === 0 ? (
          <p className="empty-state">No NAS Agents have connected since this backend was started, so there is no catalog to browse yet.</p>
        ) : (
          <>
            <label className="field-label" htmlFor="storage-node">NAS storage node</label>
            <select
              id="storage-node"
              value={selectedStorageNodeId}
              onChange={(event) => handleStorageNodeChanged(event.target.value)}
            >
              {agents.map((agent) => (
                <option key={agent.storageNodeId} value={agent.storageNodeId}>
                  {agent.storageNodeId} ({agent.connectionState})
                </option>
              ))}
            </select>

            {catalogError && (
              <p className="catalog-error" aria-live="polite">
                Could not load this catalog: {catalogError}
              </p>
            )}

            <div className="browser-toolbar">
              <nav aria-label="Current folder" className="breadcrumbs">
                <button
                  type="button"
                  className={currentFolderPath ? 'breadcrumb-button' : 'breadcrumb-button current'}
                  onClick={() => setCurrentFolderPath(rootFolderPath)}
                  aria-current={currentFolderPath ? undefined : 'page'}
                >
                  {selectedStorageNodeId}
                </button>
                {breadcrumbs.map((breadcrumb) => (
                  <span className="breadcrumb-segment" key={breadcrumb.path}>
                    <span className="breadcrumb-separator">/</span>
                    <button
                      type="button"
                      className={breadcrumb.path === currentFolderPath ? 'breadcrumb-button current' : 'breadcrumb-button'}
                      onClick={() => setCurrentFolderPath(breadcrumb.path)}
                      aria-current={breadcrumb.path === currentFolderPath ? 'page' : undefined}
                    >
                      {breadcrumb.name}
                    </button>
                  </span>
                ))}
              </nav>
              <span className="subtle">
                {isCatalogLoading ? 'Refreshing catalog...' : `${visibleEntries.length} item${visibleEntries.length === 1 ? '' : 's'}`}
              </span>
            </div>

            {visibleEntries.length === 0 ? (
              <p className="empty-state">
                {isCatalogLoading ? 'Loading catalog...' : 'This folder has no published items.'}
              </p>
            ) : (
              <div className="table-wrap">
                <table className="catalog-table">
                  <thead>
                    <tr>
                      <th>Name</th>
                      <th>Type</th>
                      <th>Size</th>
                      <th>Modified UTC</th>
                      <th>Cache</th>
                      <th>Action</th>
                    </tr>
                  </thead>
                  <tbody>
                    {visibleEntries.map((entry) => (
                      <tr key={entry.relativePath}>
                        <td>
                          {entry.isDirectory ? (
                            <button
                              type="button"
                              className="entry-button folder"
                              onClick={() => setCurrentFolderPath(entry.relativePath)}
                            >
                              {entry.name}
                            </button>
                          ) : (
                            <span className="entry-name file">{entry.name}</span>
                          )}
                        </td>
                        <td>{entry.isDirectory ? 'Folder' : 'File'}</td>
                        <td>{entry.isDirectory ? '-' : formatFileSize(entry.sizeBytes)}</td>
                        <td>{formatUtc(entry.lastModifiedUtc)}</td>
                        <td>
                          {!entry.isDirectory && entry.isCached ? (
                            <span
                              className="cache-indicator"
                              title="Current S3 cache available"
                              aria-label="Current S3 cache available"
                            >
                              ●
                            </span>
                          ) : '-'}
                        </td>
                        <td>
                          {entry.isDirectory ? (
                            '-'
                          ) : (
                            <button
                              type="button"
                              className="download-button"
                              disabled={requestingRelativePaths.includes(entry.relativePath)}
                              onClick={() => void handleDownload(entry)}
                            >
                              {requestingRelativePaths.includes(entry.relativePath) ? 'Queuing...' : 'Download'}
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </>
        )}
      </section>

      <section className="panel">
        <div className="section-heading">
          <div>
            <p className="eyebrow">Download requests</p>
            <h2>S3 delivery jobs</h2>
          </div>
          <div>
            <span className="subtle">The connector reports upload state and final object location</span>
            <button
              type="button"
              disabled={!selectedStorageNodeId || isClearingDownloadRequests}
              onClick={() => void handleClearDownloadRequests()}
            >
              {isClearingDownloadRequests ? 'Clearing...' : 'Clear queue and request history'}
            </button>
          </div>
        </div>

        {downloadRequestError && (
          <p className="catalog-error" aria-live="polite">
            Could not load download request status: {downloadRequestError}
          </p>
        )}

        {!selectedStorageNodeId ? (
          <p className="empty-state">Select a connected NAS node to see its download requests.</p>
        ) : downloadRequests.length === 0 ? (
          <p className="empty-state">No download requests have been created for this NAS node.</p>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>File</th>
                  <th>Status</th>
                  <th>Connector job</th>
                  <th>Transfer</th>
                  <th>Object</th>
                  <th>Action</th>
                  <th>Details</th>
                </tr>
              </thead>
              <tbody>
                {downloadRequests.slice(0, 10).map((request) => (
                  <tr key={request.requestId}>
                    <td>{request.relativePath}</td>
                    <td><span className={`status ${request.status.toLowerCase()}`}>{request.status}</span></td>
                    <td>{request.connectorJobId ?? '-'}</td>
                    <td>{formatTransferProgress(request.bytesTransferred, request.totalBytes)}</td>
                    <td>
                      {request.status === 'Ready' && request.objectKey ? (
                        <a className="delivery-link" href={getDownloadUrl(request.requestId)} download={request.fileName}>Download file</a>
                      ) : (
                        request.objectKey ?? '-'
                      )}
                    </td>
                    <td>
                      {isCancellable(request.status) ? (
                        <button
                          type="button"
                          className="cancel-button"
                          disabled={isClearingDownloadRequests || cancellingRequestIds.includes(request.requestId)}
                          onClick={() => void handleCancelDownloadRequest(request)}
                        >
                          {cancellingRequestIds.includes(request.requestId) ? 'Cancelling...' : 'Cancel'}
                        </button>
                      ) : '-'}
                    </td>
                    <td>{request.failureMessage ?? '-'}</td>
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
            <p className="eyebrow">Live status</p>
            <h2>Known NAS Agents</h2>
          </div>
          <span className="subtle">Updates every second</span>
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
                    <td>{agent.disconnectReason ?? '-'}</td>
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

function getParentFolderPath(relativePath: string): string {
  const separatorIndex = relativePath.lastIndexOf('/')
  return separatorIndex === -1 ? rootFolderPath : relativePath.slice(0, separatorIndex)
}

function getBreadcrumbs(folderPath: string): Array<{ name: string, path: string }> {
  const pathParts = folderPath.split('/').filter(Boolean)

  return pathParts.map((name, index) => ({
    name,
    path: pathParts.slice(0, index + 1).join('/'),
  }))
}

function compareEntries(left: PublishedFileEntry, right: PublishedFileEntry): number {
  if (left.isDirectory !== right.isDirectory) {
    return left.isDirectory ? -1 : 1
  }

  return left.name.localeCompare(right.name, undefined, { sensitivity: 'base' })
}

function formatFileSize(sizeBytes: number | null): string {
  if (sizeBytes === null) {
    return '-'
  }

  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = sizeBytes
  let unitIndex = 0

  while (value >= 1024 && unitIndex < units.length - 1) {
    value /= 1024
    unitIndex++
  }

  const digits = unitIndex === 0 || value >= 10 ? 0 : 1
  return `${value.toFixed(digits)} ${units[unitIndex]}`
}

function formatTransferProgress(bytesTransferred: number | null, totalBytes: number | null): string {
  if (bytesTransferred === null || totalBytes === null) {
    return '-'
  }

  if (totalBytes === 0) {
    return '0 B'
  }

  return `${formatFileSize(bytesTransferred)} / ${formatFileSize(totalBytes)}`
}

function isCancellable(status: PublishedDownloadRequest['status']): boolean {
  return status === 'Queued' || status === 'Uploading'
}

function formatUtc(timestamp: string | null): string {
  return timestamp ? new Date(timestamp).toISOString() : '-'
}

export default App
