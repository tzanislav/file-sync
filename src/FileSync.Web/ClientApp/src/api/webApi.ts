import type {
  ConnectedAgent,
  DiagnosticLogEntry,
  DownloadRequestResetResult,
  PublishedFolderPage,
  PublishedDownloadRequest,
} from '../types'

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? ''

export function getAgents(): Promise<ConnectedAgent[]> {
  return getJson<ConnectedAgent[]>('/api/agents')
}

export function getBackendLogs(): Promise<DiagnosticLogEntry[]> {
  return getJson<DiagnosticLogEntry[]>('/api/logs')
}

export function getCatalogStorageNodes(): Promise<string[]> {
  return getJson<string[]>('/api/storage-nodes')
}

export function getFolderPage(
  storageNodeId: string,
  parentPath: string,
  cursor?: string | null,
): Promise<PublishedFolderPage> {
  const query = new URLSearchParams({ storageNodeId, parentPath, pageSize: '100' })

  if (cursor) {
    query.set('cursor', cursor)
  }

  return getJson<PublishedFolderPage>(`/api/folders?${query.toString()}`)
}

export function getDownloadRequests(storageNodeId: string): Promise<PublishedDownloadRequest[]> {
  const query = new URLSearchParams({ storageNodeId })
  return getJson<PublishedDownloadRequest[]>(`/api/download-requests?${query.toString()}`)
}

export function createDownloadRequest(
  storageNodeId: string,
  relativePath: string,
): Promise<PublishedDownloadRequest> {
  return postJson<PublishedDownloadRequest>('/api/download-requests', {
    storageNodeId,
    relativePath,
  })
}

export function clearDownloadRequests(storageNodeId: string): Promise<DownloadRequestResetResult> {
  return postJson<DownloadRequestResetResult>('/api/download-requests/reset', {
    storageNodeId,
  })
}

export function cancelDownloadRequest(requestId: string): Promise<PublishedDownloadRequest> {
  return postJson<PublishedDownloadRequest>(`/api/download-requests/${encodeURIComponent(requestId)}/cancel`, {})
}

export function getDownloadUrl(requestId: string): string {
  return apiBaseUrl + '/api/downloads/' + encodeURIComponent(requestId)
}

async function getJson<T>(path: string): Promise<T> {
  const response = await fetch(`${apiBaseUrl}${path}`)

  if (!response.ok) {
    throw new Error(`${path} returned HTTP ${response.status}.`)
  }

  return response.json() as Promise<T>
}

async function postJson<T>(path: string, body: object): Promise<T> {
  const response = await fetch(`${apiBaseUrl}${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })

  if (!response.ok) {
    const responseText = await response.text()
    throw new Error(responseText || `${path} returned HTTP ${response.status}.`)
  }

  return response.json() as Promise<T>
}
