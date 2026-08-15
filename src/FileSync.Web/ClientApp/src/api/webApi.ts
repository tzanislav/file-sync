import type {
  ConnectedAgent,
  DiagnosticLogEntry,
  DownloadRequestResetResult,
  BrowserUploadResult,
  PublishedFolderPage,
  PublishedDownloadRequest,
  PublishedShareLink,
} from '../types'
import { getFirebaseIdToken } from '../firebase'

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

export async function removeStorageNode(storageNodeId: string): Promise<void> {
  const response = await fetch(`${apiBaseUrl}/api/storage-nodes/${encodeURIComponent(storageNodeId)}`, {
    method: 'DELETE',
    headers: await getAuthenticationHeaders(),
  })

  if (!response.ok) {
    const responseText = await response.text()
    throw new Error(responseText || `Could not remove storage node (${response.status}).`)
  }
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

export function createShareLink(
  storageNodeId: string,
  relativePath: string,
): Promise<PublishedShareLink> {
  return postJson<PublishedShareLink>('/api/shares', {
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

export async function uploadFiles(
  storageNodeId: string,
  targetFolderPath: string,
  files: File[],
): Promise<BrowserUploadResult[]> {
  const formData = new FormData()
  formData.append('storageNodeId', storageNodeId)
  formData.append('targetFolderPath', targetFolderPath)

  for (const file of files) {
    formData.append('files', file, file.name)
  }

  const response = await fetch(`${apiBaseUrl}/api/browser-uploads`, {
    method: 'POST',
    headers: await getAuthenticationHeaders(),
    body: formData,
  })

  if (!response.ok) {
    const responseText = await response.text()
    throw new Error(responseText || `/api/browser-uploads returned HTTP ${response.status}.`)
  }

  return response.json() as Promise<BrowserUploadResult[]>
}

export async function downloadCompletedFile(requestId: string): Promise<Blob> {
  const response = await fetch(`${apiBaseUrl}/api/downloads/${encodeURIComponent(requestId)}`, {
    headers: await getAuthenticationHeaders(),
  })

  if (!response.ok) {
    throw new Error(`/api/downloads/${requestId} returned HTTP ${response.status}.`)
  }

  return response.blob()
}

async function getJson<T>(path: string): Promise<T> {
  const response = await fetch(`${apiBaseUrl}${path}`, {
    headers: await getAuthenticationHeaders(),
  })

  if (!response.ok) {
    throw new Error(`${path} returned HTTP ${response.status}.`)
  }

  return response.json() as Promise<T>
}

async function postJson<T>(path: string, body: object): Promise<T> {
  const response = await fetch(`${apiBaseUrl}${path}`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...await getAuthenticationHeaders(),
    },
    body: JSON.stringify(body),
  })

  if (!response.ok) {
    const responseText = await response.text()
    throw new Error(responseText || `${path} returned HTTP ${response.status}.`)
  }

  return response.json() as Promise<T>
}

async function getAuthenticationHeaders(): Promise<Record<string, string>> {
  return { Authorization: `Bearer ${await getFirebaseIdToken()}` }
}
