export type AgentConnectionState = 'Connected' | 'Disconnected'

export interface ConnectedAgent {
  storageNodeId: string
  agentName: string
  connectionId: string | null
  connectionState: AgentConnectionState
  connectedUtc: string | null
  disconnectedUtc: string | null
  disconnectReason: string | null
}

export interface DiagnosticLogEntry {
  timestampUtc: string
  level: string
  component: string
  message: string
}

export interface PublishedFileEntry {
  storageNodeId: string
  relativePath: string
  name: string
  isDirectory: boolean
  sizeBytes: number | null
  lastModifiedUtc: string
  lastScannedUtc: string
  exists: boolean
  isCached: boolean
}

export interface PublishedFolderPage {
  storageNodeId: string
  parentPath: string
  entries: PublishedFileEntry[]
  nextCursor: string | null
  hasMore: boolean
}

export interface PublishedShareLink {
  url: string
}

export type DownloadRequestStatus = 'Requested' | 'Accepted' | 'Queued' | 'Uploading' | 'Ready' | 'Failed' | 'Cancelled'

export interface PublishedDownloadRequest {
  requestId: string
  storageNodeId: string
  relativePath: string
  fileName: string
  status: DownloadRequestStatus
  requestedUtc: string
  acceptedUtc: string | null
  queuedUtc: string | null
  uploadStartedUtc: string | null
  completedUtc: string | null
  bytesTransferred: number | null
  totalBytes: number | null
  connectorJobId: string | null
  objectKey: string | null
  deliveryUrl: string | null
  failureMessage: string | null
}

export interface DownloadRequestResetResult {
  isCleared: boolean
  errorMessage: string | null
  removedRequestCount: number
  removedQueuedJobCount: number
  activeJobCancellationRequested: boolean
  resetUtc: string | null
}

export interface BrowserUploadResult {
  fileName: string
  length: number
  isUploaded: boolean
  relativePath: string | null
  errorMessage: string | null
}
