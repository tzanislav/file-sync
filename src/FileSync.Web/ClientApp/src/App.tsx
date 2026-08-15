import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import {
  cancelDownloadRequest,
  clearDownloadRequests,
  createDownloadRequest,
  createShareLink,
  downloadCompletedFile,
  getAgents,
  getBackendLogs,
  getCatalogStorageNodes,
  getDownloadRequests,
  getFolderPage,
  removeStorageNode,
  uploadFiles,
} from './api/webApi'
import type { BrowserUploadResult, ConnectedAgent, DiagnosticLogEntry, PublishedDownloadRequest, PublishedFileEntry } from './types'
import BuildFooter from './BuildFooter'
import './App.css'

const rootFolderPath = ''

async function startBrowserDownload(requestId: string, fileName: string) {
  const file = await downloadCompletedFile(requestId)
  const deliveryUrl = URL.createObjectURL(file)
  const downloadLink = document.createElement('a')
  downloadLink.href = deliveryUrl
  downloadLink.download = fileName
  downloadLink.style.display = 'none'
  document.body.appendChild(downloadLink)
  downloadLink.click()
  downloadLink.remove()
  URL.revokeObjectURL(deliveryUrl)
}

async function copyToClipboard(text: string) {
  if (navigator.clipboard?.writeText) {
    await navigator.clipboard.writeText(text)
    return
  }

  const textArea = document.createElement('textarea')
  textArea.value = text
  textArea.style.position = 'fixed'
  textArea.style.opacity = '0'
  document.body.appendChild(textArea)
  textArea.select()
  const copied = document.execCommand('copy')
  textArea.remove()

  if (!copied) {
    throw new Error('The browser could not copy the share link.')
  }
}

function getErrorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Unknown error.'
}

function App() {
  const [agents, setAgents] = useState<ConnectedAgent[]>([])
  const [catalogStorageNodeIds, setCatalogStorageNodeIds] = useState<string[]>([])
  const [catalogEntries, setCatalogEntries] = useState<PublishedFileEntry[]>([])
  const [catalogNextCursor, setCatalogNextCursor] = useState<string | null>(null)
  const [catalogHasMore, setCatalogHasMore] = useState(false)
  const [downloadRequests, setDownloadRequests] = useState<PublishedDownloadRequest[]>([])
  const [backendLogs, setBackendLogs] = useState<DiagnosticLogEntry[]>([])
  const [frontendLogs, setFrontendLogs] = useState<DiagnosticLogEntry[]>([])
  const [selectedStorageNodeId, setSelectedStorageNodeId] = useState('')
  const [currentFolderPath, setCurrentFolderPath] = useState(rootFolderPath)
  const [statusError, setStatusError] = useState<string | null>(null)
  const [catalogError, setCatalogError] = useState<string | null>(null)
  const [downloadRequestError, setDownloadRequestError] = useState<string | null>(null)
  const [isCatalogLoading, setIsCatalogLoading] = useState(false)
  const [isLoadingMoreCatalog, setIsLoadingMoreCatalog] = useState(false)
  const [isDiagnosticsExpanded, setIsDiagnosticsExpanded] = useState(false)
  const [requestingRelativePaths, setRequestingRelativePaths] = useState<string[]>([])
  const [sharingRelativePaths, setSharingRelativePaths] = useState<string[]>([])
  const [copiedShareRelativePath, setCopiedShareRelativePath] = useState<string | null>(null)
  const [shareError, setShareError] = useState<string | null>(null)
  const [isClearingDownloadRequests, setIsClearingDownloadRequests] = useState(false)
  const [isUploadingFiles, setIsUploadingFiles] = useState(false)
  const [isRemovingStorageNode, setIsRemovingStorageNode] = useState(false)
  const [uploadSummary, setUploadSummary] = useState<string | null>(null)
  const [cancellingRequestIds, setCancellingRequestIds] = useState<string[]>([])
  const hasLoadedStatusRef = useRef(false)
  const lastStatusFailureRef = useRef<string | null>(null)
  const lastCatalogFailureRef = useRef<string | null>(null)
  const lastDownloadRequestFailureRef = useRef<string | null>(null)
  const lastCatalogFolderRef = useRef<string | null>(null)
  const catalogRequestSequenceRef = useRef(0)
  const isCatalogRequestInFlightRef = useRef(false)
  const catalogLoadedPageCountRef = useRef(1)
  const browserDownloadsAwaitingCompletionRef = useRef(new Set<string>())
  const shareCopyResetTimerRef = useRef<number | null>(null)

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
      const [latestAgents, latestBackendLogs, latestCatalogStorageNodeIds] = await Promise.all([
        getAgents(),
        getBackendLogs(),
        getCatalogStorageNodes(),
      ])

      setAgents(latestAgents)
      setBackendLogs(latestBackendLogs)
      setCatalogStorageNodeIds(latestCatalogStorageNodeIds)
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

  const loadCatalogPage = useCallback(async (
    storageNodeId: string,
    parentPath: string,
    cursor: string | null,
    append: boolean,
  ) => {
    if (!storageNodeId) {
      isCatalogRequestInFlightRef.current = false
      setCatalogEntries([])
      setCatalogNextCursor(null)
      setCatalogHasMore(false)
      setCatalogError(null)
      return
    }

    const requestSequence = ++catalogRequestSequenceRef.current
    isCatalogRequestInFlightRef.current = true

    if (append) {
      setIsLoadingMoreCatalog(true)
    } else {
      setIsCatalogLoading(true)
      setIsLoadingMoreCatalog(false)
    }

    try {
      const page = await getFolderPage(storageNodeId, parentPath, cursor)

      if (requestSequence !== catalogRequestSequenceRef.current) {
        return
      }

      setCatalogEntries((currentEntries) => append
        ? [...currentEntries, ...page.entries]
        : page.entries)
      setCatalogNextCursor(page.nextCursor)
      setCatalogHasMore(page.hasMore)
      catalogLoadedPageCountRef.current = append
        ? catalogLoadedPageCountRef.current + 1
        : 1
      setCatalogError(null)
      lastCatalogFailureRef.current = null

      const folderKey = `${storageNodeId}:${parentPath}`

      if (!append && lastCatalogFolderRef.current !== folderKey) {
        const message = `Loaded ${page.entries.length} catalog entries for ${storageNodeId}:${parentPath || '/'}.`
        console.info(message)
        addFrontendLog('Information', message)
        lastCatalogFolderRef.current = folderKey
      }
    } catch (error) {
      if (requestSequence !== catalogRequestSequenceRef.current) {
        return
      }

      const message = error instanceof Error ? error.message : 'The catalog request failed.'
      setCatalogError(message)

      if (lastCatalogFailureRef.current !== message) {
        console.error(`Could not load the catalog folder ${parentPath} for NAS node ${storageNodeId}.`, error)
        addFrontendLog('Error', `Could not load catalog folder ${parentPath || '/'} for ${storageNodeId}: ${message}`)
        lastCatalogFailureRef.current = message
      }
    } finally {
      if (requestSequence === catalogRequestSequenceRef.current) {
        isCatalogRequestInFlightRef.current = false
        if (append) {
          setIsLoadingMoreCatalog(false)
        } else {
          setIsCatalogLoading(false)
        }
      }
    }
  }, [addFrontendLog])

  const refreshCatalog = useCallback(async (storageNodeId: string, parentPath: string) => {
    const pageCountToRefresh = catalogLoadedPageCountRef.current

    if (!storageNodeId || pageCountToRefresh <= 1) {
      await loadCatalogPage(storageNodeId, parentPath, null, false)
      return
    }

    const requestSequence = ++catalogRequestSequenceRef.current
    isCatalogRequestInFlightRef.current = true
    setIsCatalogLoading(true)
    setIsLoadingMoreCatalog(false)

    try {
      const refreshedEntries: PublishedFileEntry[] = []
      let cursor: string | null = null
      let lastPage = null as Awaited<ReturnType<typeof getFolderPage>> | null
      let refreshedPageCount = 0

      for (let pageNumber = 0; pageNumber < pageCountToRefresh; pageNumber++) {
        const page = await getFolderPage(storageNodeId, parentPath, cursor)

        if (requestSequence !== catalogRequestSequenceRef.current) {
          return
        }

        refreshedEntries.push(...page.entries)
        lastPage = page
        refreshedPageCount++

        if (!page.hasMore || !page.nextCursor) {
          break
        }

        cursor = page.nextCursor
      }

      if (requestSequence !== catalogRequestSequenceRef.current || !lastPage) {
        return
      }

      catalogLoadedPageCountRef.current = refreshedPageCount
      setCatalogEntries(refreshedEntries)
      setCatalogNextCursor(lastPage.nextCursor)
      setCatalogHasMore(lastPage.hasMore)
      setCatalogError(null)
      lastCatalogFailureRef.current = null
    } catch (error) {
      if (requestSequence !== catalogRequestSequenceRef.current) {
        return
      }

      const message = error instanceof Error ? error.message : 'The catalog request failed.'
      setCatalogError(message)

      if (lastCatalogFailureRef.current !== message) {
        console.error(`Could not refresh the catalog folder ${parentPath} for NAS node ${storageNodeId}.`, error)
        addFrontendLog('Error', `Could not refresh catalog folder ${parentPath || '/'} for ${storageNodeId}: ${message}`)
        lastCatalogFailureRef.current = message
      }
    } finally {
      if (requestSequence === catalogRequestSequenceRef.current) {
        isCatalogRequestInFlightRef.current = false
        setIsCatalogLoading(false)
      }
    }
  }, [addFrontendLog, loadCatalogPage])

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

  const availableStorageNodeIds = useMemo(() => Array.from(new Set([
    ...agents.map((agent) => agent.storageNodeId),
    ...catalogStorageNodeIds,
  ])).sort((left, right) => left.localeCompare(right)), [agents, catalogStorageNodeIds])

  useEffect(() => {
    setSelectedStorageNodeId((currentSelection) => {
      if (currentSelection && availableStorageNodeIds.includes(currentSelection)) {
        return currentSelection
      }

      return availableStorageNodeIds[0] ?? ''
    })
  }, [availableStorageNodeIds])

  const navigateToFolder = useCallback((folderPath: string) => {
    catalogRequestSequenceRef.current++
    catalogLoadedPageCountRef.current = 1
    setCurrentFolderPath(folderPath)
    setCatalogEntries([])
    setCatalogNextCursor(null)
    setCatalogHasMore(false)
    setIsLoadingMoreCatalog(false)
  }, [])

  useEffect(() => {
    navigateToFolder(rootFolderPath)
  }, [navigateToFolder, selectedStorageNodeId])

  useEffect(() => {
    setDownloadRequests([])
    void refreshDownloadRequests(selectedStorageNodeId)

    if (!selectedStorageNodeId) {
      return undefined
    }

    const refreshTimer = window.setInterval(() => {
      void refreshDownloadRequests(selectedStorageNodeId)
    }, 2000)

    return () => window.clearInterval(refreshTimer)
  }, [refreshDownloadRequests, selectedStorageNodeId])

  useEffect(() => {
    void refreshCatalog(selectedStorageNodeId, currentFolderPath)
  }, [currentFolderPath, refreshCatalog, selectedStorageNodeId])

  useEffect(() => {
    if (!selectedStorageNodeId) {
      return undefined
    }

    const refreshTimer = window.setInterval(() => {
      if (!isCatalogRequestInFlightRef.current) {
        void refreshCatalog(selectedStorageNodeId, currentFolderPath)
      }
    }, 2000)

    return () => window.clearInterval(refreshTimer)
  }, [currentFolderPath, refreshCatalog, selectedStorageNodeId])

  useEffect(() => {
    for (const request of downloadRequests) {
      if (!browserDownloadsAwaitingCompletionRef.current.has(request.requestId)) {
        continue
      }

      if (request.status === 'Ready') {
        browserDownloadsAwaitingCompletionRef.current.delete(request.requestId)
        setCatalogEntries((currentEntries) => currentEntries.map((entry) =>
          entry.relativePath === request.relativePath ? { ...entry, isCached: true } : entry))

        if (request.storageNodeId === selectedStorageNodeId &&
            getParentFolderPath(request.relativePath) === currentFolderPath) {
          void refreshCatalog(selectedStorageNodeId, currentFolderPath)
        }

        void startBrowserDownload(request.requestId, request.fileName)
          .then(() => addFrontendLog('Information', 'S3 upload completed and the browser download started for ' + request.relativePath + '.'))
          .catch((error) => addFrontendLog('Error', 'The completed download could not be started: ' + getErrorMessage(error)))
      } else if (request.status === 'Failed' || request.status === 'Cancelled') {
        browserDownloadsAwaitingCompletionRef.current.delete(request.requestId)
        const reason = request.status === 'Cancelled' ? 'was cancelled' : 'failed'
        addFrontendLog('Warning', 'The browser download was not started because delivery ' + reason + ' for ' + request.relativePath + '.')
      }
    }
  }, [addFrontendLog, currentFolderPath, downloadRequests, refreshCatalog, selectedStorageNodeId])

  const breadcrumbs = getBreadcrumbs(currentFolderPath)
  const diagnostics = [...frontendLogs, ...backendLogs]
    .sort((left, right) => right.timestampUtc.localeCompare(left.timestampUtc))

  const handleStorageNodeChanged = (storageNodeId: string) => {
    setSelectedStorageNodeId(storageNodeId)
  }

  const handleRemoveStorageNode = async () => {
    if (!selectedStorageNodeId || isRemovingStorageNode) {
      return
    }

    const storageNodeId = selectedStorageNodeId
    const agent = agents.find((candidate) => candidate.storageNodeId === storageNodeId)

    if (agent?.connectionState === 'Connected') {
      setCatalogError('Disconnect this NAS connector before removing its storage node.')
      return
    }

    if (!window.confirm(`Remove ${storageNodeId}? This permanently deletes its catalog, scan history, and download-request history.`)) {
      return
    }

    setIsRemovingStorageNode(true)
    setCatalogError(null)

    try {
      await removeStorageNode(storageNodeId)
      setAgents((currentAgents) => currentAgents.filter((candidate) => candidate.storageNodeId !== storageNodeId))
      setCatalogStorageNodeIds((currentNodeIds) => currentNodeIds.filter((nodeId) => nodeId !== storageNodeId))
      setCatalogEntries([])
      setDownloadRequests([])
      addFrontendLog('Information', `Removed storage node ${storageNodeId} and its persisted history.`)
    } catch (error) {
      const message = getErrorMessage(error)
      setCatalogError(message)
      addFrontendLog('Error', `Could not remove storage node ${storageNodeId}: ${message}`)
    } finally {
      setIsRemovingStorageNode(false)
    }
  }

  const refreshAll = () => {
    const message = 'Manual web status, catalog, and download request refresh requested.'
    console.info(message)
    addFrontendLog('Information', message)
    void refreshStatus()
    void refreshCatalog(selectedStorageNodeId, currentFolderPath)
    void refreshDownloadRequests(selectedStorageNodeId)
  }

  const handleLoadMoreCatalog = () => {
    if (!selectedStorageNodeId || !catalogHasMore || !catalogNextCursor ||
        isCatalogLoading || isLoadingMoreCatalog || isCatalogRequestInFlightRef.current) {
      return
    }

    void loadCatalogPage(selectedStorageNodeId, currentFolderPath, catalogNextCursor, true)
  }

  const handleFileSelection = async (event: React.ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(event.target.files ?? [])
    // Permit choosing the same photo again after it was renamed on the NAS or after a failed attempt.
    event.target.value = ''

    if (!selectedStorageNodeId || files.length === 0 || isUploadingFiles) {
      return
    }

    const storageNodeId = selectedStorageNodeId
    const targetFolderPath = currentFolderPath
    setIsUploadingFiles(true)
    setUploadSummary(null)

    try {
      const results = await uploadFiles(storageNodeId, targetFolderPath, files)
      const uploadedResults = results.filter((result) => result.isUploaded)
      const failedResults = results.filter((result) => !result.isUploaded)
      const message = getUploadSummary(uploadedResults, failedResults)
      setUploadSummary(message)
      addFrontendLog(failedResults.length === 0 ? 'Information' : 'Warning', message)

      if (uploadedResults.length > 0 &&
          selectedStorageNodeId === storageNodeId &&
          currentFolderPath === targetFolderPath) {
        void refreshCatalog(storageNodeId, targetFolderPath)
      }
    } catch (error) {
      const message = 'Could not upload the selected file' + (files.length === 1 ? '' : 's') + ': ' + getErrorMessage(error)
      setUploadSummary(message)
      console.error('Could not upload files to the current NAS folder.', error)
      addFrontendLog('Error', message)
    } finally {
      setIsUploadingFiles(false)
    }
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
        setCatalogEntries((currentEntries) => currentEntries.map((currentEntry) =>
          currentEntry.relativePath === entry.relativePath ? { ...currentEntry, isCached: true } : currentEntry))
        void startBrowserDownload(request.requestId, request.fileName)
          .catch((error) => addFrontendLog('Error', 'The completed download could not be started: ' + getErrorMessage(error)))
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

  const handleShare = async (entry: PublishedFileEntry) => {
    if (!selectedStorageNodeId || !entry.isCached) {
      return
    }

    setSharingRelativePaths((currentPaths) => [...currentPaths, entry.relativePath])
    setShareError(null)

    try {
      const share = await createShareLink(selectedStorageNodeId, entry.relativePath)
      await copyToClipboard(share.url)

      if (shareCopyResetTimerRef.current !== null) {
        window.clearTimeout(shareCopyResetTimerRef.current)
      }

      setCopiedShareRelativePath(entry.relativePath)
      shareCopyResetTimerRef.current = window.setTimeout(() => {
        setCopiedShareRelativePath(null)
        shareCopyResetTimerRef.current = null
      }, 3000)

      addFrontendLog('Information', 'Created and copied an Adimari share link for ' + entry.relativePath + '.')
    } catch (error) {
      const message = 'Could not create a share link for ' + entry.relativePath + ': ' + getErrorMessage(error)
      setShareError(message)
      console.error('Could not create an Adimari share link.', error)
      addFrontendLog('Error', message)
    } finally {
      setSharingRelativePaths((currentPaths) =>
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

        {availableStorageNodeIds.length === 0 ? (
          <p className="empty-state">No NAS Agent or published catalog is available to browse yet.</p>
        ) : (
          <>
            <label className="field-label" htmlFor="storage-node">NAS storage node</label>
            <select
              id="storage-node"
              value={selectedStorageNodeId}
              onChange={(event) => handleStorageNodeChanged(event.target.value)}
            >
              {availableStorageNodeIds.map((storageNodeId) => {
                const agent = agents.find((candidate) => candidate.storageNodeId === storageNodeId)

                return (
                  <option key={storageNodeId} value={storageNodeId}>
                    {storageNodeId} ({agent?.connectionState ?? 'published catalog'})
                  </option>
                )
              })}
            </select>
            <button
              type="button"
              className="danger-button"
              disabled={!selectedStorageNodeId || isRemovingStorageNode}
              onClick={() => void handleRemoveStorageNode()}
            >
              {isRemovingStorageNode ? 'Removing...' : 'Remove storage node'}
            </button>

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
                  onClick={() => navigateToFolder(rootFolderPath)}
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
                      onClick={() => navigateToFolder(breadcrumb.path)}
                      aria-current={breadcrumb.path === currentFolderPath ? 'page' : undefined}
                    >
                      {breadcrumb.name}
                    </button>
                  </span>
                ))}
              </nav>
              <span className="subtle">
                {isCatalogLoading
                  ? 'Refreshing folder...'
                  : `${catalogEntries.length} loaded item${catalogEntries.length === 1 ? '' : 's'}${catalogHasMore ? ' · more available' : ''}`}
              </span>
            </div>

            <div className="upload-toolbar">
              <label className={`upload-button ${isUploadingFiles ? 'disabled' : ''}`}>
                <input
                  type="file"
                  multiple
                  accept="image/*,video/*,application/pdf,.doc,.docx,.xls,.xlsx,.zip,.txt"
                  disabled={!selectedStorageNodeId || isUploadingFiles}
                  onChange={(event) => void handleFileSelection(event)}
                />
                {isUploadingFiles ? 'Uploading files...' : 'Upload files to this folder'}
              </label>
              <span className="subtle">Choose multiple photos or files from this device.</span>
            </div>

            {uploadSummary && (
              <p className="upload-summary" aria-live="polite">{uploadSummary}</p>
            )}

            {shareError && (
              <p className="share-error" role="alert">{shareError}</p>
            )}

            {catalogEntries.length === 0 ? (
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
                    {catalogEntries.map((entry) => (
                      <tr key={entry.relativePath}>
                        <td>
                          {entry.isDirectory ? (
                            <button
                              type="button"
                              className="entry-button folder"
                              onClick={() => navigateToFolder(entry.relativePath)}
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
                            <div className="entry-actions">
                              <button
                                type="button"
                                className="download-button"
                                disabled={requestingRelativePaths.includes(entry.relativePath)}
                                onClick={() => void handleDownload(entry)}
                              >
                                {requestingRelativePaths.includes(entry.relativePath) ? 'Queuing...' : 'Download'}
                              </button>
                              <button
                                type="button"
                                className="share-button"
                                disabled={!entry.isCached || sharingRelativePaths.includes(entry.relativePath)}
                                title={entry.isCached
                                  ? 'Create and copy a public Adimari share link'
                                  : 'Share becomes available once the current file version has uploaded to S3'}
                                onClick={() => void handleShare(entry)}
                              >
                                {sharingRelativePaths.includes(entry.relativePath)
                                  ? 'Creating...'
                                  : copiedShareRelativePath === entry.relativePath ? 'Copied!' : 'Share'}
                              </button>
                            </div>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            {catalogHasMore && (
              <div className="catalog-pagination">
                <button
                  type="button"
                  className="load-more-button"
                  disabled={isCatalogLoading || isLoadingMoreCatalog}
                  onClick={handleLoadMoreCatalog}
                >
                  {isLoadingMoreCatalog ? 'Loading more...' : 'Load more'}
                </button>
              </div>
            )}
          </>
        )}
      </section>

      <section className="panel diagnostics-panel">
        <button
          type="button"
          className="diagnostics-toggle"
          aria-expanded={isDiagnosticsExpanded}
          aria-controls="diagnostics-content"
          onClick={() => setIsDiagnosticsExpanded((isExpanded) => !isExpanded)}
        >
          <span className="diagnostics-toggle-label">
            <span className="eyebrow">Diagnostics</span>
            <span className="diagnostics-toggle-title">Jobs, agent status, and recent logs</span>
          </span>
          <span className={`diagnostics-chevron ${isDiagnosticsExpanded ? 'expanded' : ''}`} aria-hidden="true">⌄</span>
        </button>

        {isDiagnosticsExpanded && (
          <div id="diagnostics-content" className="diagnostics-content">
            <section className="diagnostics-block">
              <div className="section-heading">
                <div>
                  <p className="eyebrow">Download requests</p>
                  <h2>S3 delivery jobs</h2>
                </div>
                <div className="diagnostics-block-actions">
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
                <p className="empty-state">Select a NAS node to see its download requests.</p>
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
                              <button
                                type="button"
                                className="delivery-link"
                                onClick={() => void startBrowserDownload(request.requestId, request.fileName)
                                  .catch((error) => addFrontendLog('Error', 'The completed download could not be started: ' + getErrorMessage(error)))}
                              >
                                Download file
                              </button>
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

            <section className="diagnostics-block">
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

            <section className="diagnostics-block">
              <div className="section-heading">
                <div>
                  <p className="eyebrow">Web logs</p>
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
          </div>
        )}
      </section>

      <BuildFooter />
    </main>
  )
}

function getBreadcrumbs(folderPath: string): Array<{ name: string, path: string }> {
  const pathParts = folderPath.split('/').filter(Boolean)

  return pathParts.map((name, index) => ({
    name,
    path: pathParts.slice(0, index + 1).join('/'),
  }))
}

function getParentFolderPath(relativePath: string): string {
  const separatorIndex = relativePath.lastIndexOf('/')
  return separatorIndex < 0 ? rootFolderPath : relativePath.slice(0, separatorIndex)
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

function getUploadSummary(uploadedResults: BrowserUploadResult[], failedResults: BrowserUploadResult[]): string {
  if (failedResults.length === 0) {
    return `Uploaded ${uploadedResults.length} file${uploadedResults.length === 1 ? '' : 's'} to this folder.`
  }

  const failedNames = failedResults.slice(0, 3).map((result) => result.fileName).join(', ')
  const extraFailureCount = failedResults.length - 3
  const failureDetails = failedNames + (extraFailureCount > 0 ? ` and ${extraFailureCount} more` : '')
  const successfulDescription = uploadedResults.length === 0
    ? 'No files were uploaded'
    : `Uploaded ${uploadedResults.length} file${uploadedResults.length === 1 ? '' : 's'}`

  return `${successfulDescription}; ${failedResults.length} failed (${failureDetails}).`
}

function isCancellable(status: PublishedDownloadRequest['status']): boolean {
  return status === 'Queued' || status === 'Uploading'
}

function formatUtc(timestamp: string | null): string {
  return timestamp ? new Date(timestamp).toISOString() : '-'
}

export default App
