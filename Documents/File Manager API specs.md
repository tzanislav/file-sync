# File Sync Coordinator API specs

This document defines File Sync's external Coordinator API: the browser file-manager HTTP contract, the SignalR protocol that links a NAS connector to the Coordinator, and operational HTTP endpoints. File Sync owns the NAS catalog, transfer queue, connector communication, and S3 access.

The public production base URL is normally the same-origin path `/file-sync-api`. For direct deployments, configure the equivalent File Sync origin instead.

NAS-agent implementation, local-node setup, filesystem access, and local transfer-queue code are deliberately out of scope. This document defines only what a connector sends to and receives from the Coordinator.

###### Functions #######

## Browser file-manager function reference

The following is the complete function-level contract used by the current NAS File Explorer. The first six calls are the core file-manager surface; cancellation and public sharing are optional.

```ts
interface FileManagerApi {
  // GET /api/storage-nodes
  // Returns the available NAS storage-node IDs.
  getStorageNodes(): Promise<string[]>;

  // GET /api/folders?storageNodeId={string}&parentPath={string?}&cursor={string?}&pageSize={integer?}
  // parentPath is optional; use "" or omit it for the root.
  // cursor is an opaque continuation token: omit it for the first page, then pass
  // FolderPage.nextCursor unchanged to retrieve the next page without repeating entries.
  // Do not inspect, construct, or reuse a cursor for another storage node or folder.
  // pageSize must be an integer from 1 through 500; its default is 100.
  getFolderPage(storageNodeId: string, parentPath?: string, cursor?: string | null, pageSize?: number): Promise<FolderPage>;

  // POST /api/browser-uploads as multipart/form-data.
  // targetFolderPath is "" for the root. Each File is sent as a repeated "files" form part.
  uploadFiles(storageNodeId: string, targetFolderPath: string, files: File[] | FileList): Promise<BrowserUploadResult[]>;

  // POST /api/download-requests with JSON: { storageNodeId, relativePath }.
  // Returns HTTP 202 and a request that may already be Failed if the connector is offline.
  createDownloadRequest(storageNodeId: string, relativePath: string): Promise<DownloadRequest>;

  // GET /api/download-requests?storageNodeId={string?}
  // Omit storageNodeId only when request history across all nodes is wanted.
  getDownloadRequests(storageNodeId?: string): Promise<DownloadRequest[]>;

  // GET /api/downloads/{requestId}
  // requestId must identify a Ready request. The result is the file's binary body.
  downloadCompletedFile(requestId: string): Promise<Blob>;

  // Optional: POST /api/download-requests/{requestId}/cancel with no request body.
  // Works only for Queued or Uploading requests and returns the cancelled request.
  cancelDownloadRequest(requestId: string): Promise<DownloadRequest>;

  // Optional: POST /api/shares with JSON: { storageNodeId, relativePath }.
  // Creates an Adimari public link for a current S3-cached file.
  createShareLink(storageNodeId: string, relativePath: string): Promise<PublishedShareLink>;
}

type FolderPage = {
  storageNodeId: string; // Node that owns this folder page.
  parentPath: string; // Requested folder path; "" means the node root.
  entries: FileEntry[]; // Direct child files and folders in this page.
  nextCursor: string | null; // Opaque token for the next page, or null when finished.
  hasMore: boolean; // true when another page can be requested.
};

type FileEntry = {
  storageNodeId: string; // Node that owns the entry.
  relativePath: string; // Relative path, for example "Projects/report.pdf".
  name: string; // Final path segment, for example "report.pdf".
  isDirectory: boolean; // true for a folder; false for a file.
  sizeBytes: number | null; // File size in bytes; normally null for folders.
  lastModifiedUtc: string; // Source file modification time.
  lastScannedUtc: string; // Most recent inventory observation time.
  exists: boolean; // false when a previously known entry was removed.
  isCached: boolean; // true when the current file version is already in S3.
};

type BrowserUploadResult = {
  fileName: string; // Uploaded browser filename.
  length: number; // Uploaded byte count.
  isUploaded: boolean; // true when the connector saved the file.
  relativePath: string | null; // Final NAS path when successful.
  errorMessage: string | null; // Per-file failure reason when unsuccessful.
};

type DownloadStatus =
  | "Requested"
  | "Accepted"
  | "Queued"
  | "Uploading"
  | "Ready"
  | "Failed"
  | "Cancelled";

type DownloadRequest = {
  requestId: string; // Coordinator delivery identifier.
  storageNodeId: string; // Source NAS node ID.
  relativePath: string; // Source path relative to the node root.
  fileName: string; // Browser download filename.
  status: DownloadStatus; // Current delivery lifecycle state.
  requestedUtc: string; // Time the browser requested delivery.
  acceptedUtc: string | null; // Time the Coordinator contacted the connector.
  queuedUtc: string | null; // Time the connector queued the job.
  uploadStartedUtc: string | null; // Time the connector began the S3 upload.
  completedUtc: string | null; // Time delivery succeeded, failed, or was cancelled.
  bytesTransferred: number | null; // Bytes uploaded so far.
  totalBytes: number | null; // Expected source file size in bytes.
  connectorJobId: string | null; // Connector-local transfer job identifier.
  objectKey: string | null; // Completed S3 object key.
  deliveryUrl: string | null; // Secure Coordinator download path when Ready.
  failureMessage: string | null; // Failure or cancellation description.
};

type PublishedShareLink = {
  url: string; // Adimari public download-link URL.
};
```


### Connector invokes Coordinator

```ts
interface AgentToCoordinatorHub {
  // First call after opening {baseUrl}/hubs/agent.
  // connectionKey must exactly match the Coordinator's NAS_EXPLORER_CONNECTOR_KEY.
  RegisterAgent(registration: AgentRegistration): Promise<AgentRegisteredAcknowledgement>;

  // Open a durable full-inventory scan and receive its Coordinator-assigned scanId.
  StartInventoryScan(scan: InventoryScanStartPublication): Promise<InventoryScanStartedAcknowledgement>;

  // Publish one ordered group of 1-500 files and folders from that scan.
  // batchNumber starts at 1 and increases without gaps; retrying an acknowledged
  // batch is safe. Each batch's entries need unique, non-empty relativePath values.
  PublishInventoryScanBatch(batch: InventoryScanBatchPublication): Promise<InventoryScanBatchAcknowledgement>;

  // Call only after every batch has been acknowledged. This reconciles entries
  // that were not seen during the completed scan.
  CompleteInventoryScan(scan: InventoryScanCompletionPublication): Promise<InventoryScanCompletedAcknowledgement>;

  // Remove the node's existing catalog before publishing a replacement scan.
  ReplaceInventoryCatalog(request: InventoryCatalogReplacementRequest): Promise<InventoryCatalogReplacementAcknowledgement>;

  // Publish a single filesystem upsert, delete, or rename after a scan.
  PublishInventoryChange(change: InventoryChangePublication): Promise<InventoryChangeAcknowledgement>;

  // Report delivery state after the Coordinator sends QueueDownloadRequest.
  PublishDownloadProgress(progress: DownloadRequestProgressMessage): Promise<DownloadRequestProgressAcknowledgement>;
}
```

###### Custom classes #######

```ts

// Pseudocode-only client wrapper for the SignalR connection. Its concrete shape
// depends on the SignalR client library; it is not a Coordinator response model.
type AgentConnection = {
  connection: import("@microsoft/signalr").HubConnection; // Live SignalR connection object.
  hubUrl: string; // SignalR endpoint, for example "https://example.com/hubs/agent".
  connectionId: string | null; // Coordinator-assigned ID after RegisterAgent succeeds.
  storageNodeId: string | null; // Registered node ID after RegisterAgent succeeds.
  isConnected: boolean; // true while the SignalR transport is open.
};

type AgentRegistration = {
  storageNodeId: string; // Stable node ID, for example "office-nas-01".
  agentName: string; // Human-readable connector name, for example "Office NAS".
  connectionKey: string; // Shared Coordinator secret from NAS_EXPLORER_CONNECTOR_KEY.
  browserUploadProtocol?: string | null; // Set to "browser-upload-s3-v1" to receive browser uploads.
};

type AgentRegisteredAcknowledgement = {
  storageNodeId: string; // The registered node ID, for example "office-nas-01".
  connectionId: string; // SignalR connection ID assigned by the Coordinator.
  connectedUtc: string; // Registration time, for example "2026-08-16T10:00:00+00:00".
};

type InventoryFileEntry = {
  relativePath: string; // Path relative to the node root, for example "Projects/report.pdf".
  name: string; // Final path segment, for example "report.pdf".
  isDirectory: boolean; // true for a folder; false for a file.
  sizeBytes: number | null; // File size in bytes; normally null for a folder.
  lastModifiedUtc: string; // Source modification time, for example "2026-08-16T09:30:00+00:00".
};

type InventoryScanStartPublication = {
  storageNodeId: string; // Node whose catalog is being scanned.
  startedUtc: string; // Time the connector started this full scan.
};

type InventoryScanStartedAcknowledgement = {
  storageNodeId: string; // Node whose scan was opened.
  scanId: number; // Coordinator-assigned scan generation ID.
  startedUtc: string; // Stored start time for this scan.
};

type InventoryScanBatchPublication = {
  storageNodeId: string; // Node that owns this catalog batch.
  scanId: number; // ID returned by StartInventoryScan.
  batchNumber: number; // Consecutive 1-based batch number, for example 1.
  entries: InventoryFileEntry[]; // One to 500 unique file or folder entries.
};

type InventoryScanBatchAcknowledgement = {
  storageNodeId: string; // Node whose batch was persisted.
  scanId: number; // Scan generation that accepted the batch.
  batchNumber: number; // Batch number that was acknowledged.
  publishedEntryCount: number; // Cumulative number of entries accepted in this scan.
  persistedUtc: string; // Time the Coordinator made the batch durable.
};

type InventoryScanCompletionPublication = {
  storageNodeId: string; // Node whose scan is complete.
  scanId: number; // Scan generation to reconcile.
  completedUtc: string; // Time the connector finished enumerating the node.
};

type InventoryScanCompletedAcknowledgement = {
  storageNodeId: string; // Node whose catalog was reconciled.
  scanId: number; // Completed scan generation ID.
  publishedEntryCount: number; // Total entries accepted from all scan batches.
  markedDeletedEntryCount: number; // Previously known entries now marked absent.
  completedUtc: string; // Time the Coordinator completed reconciliation.
};

type InventoryCatalogReplacementRequest = {
  storageNodeId: string; // Node whose published catalog should be cleared.
  requestedUtc: string; // Time the connector requested the replacement.
};

type InventoryCatalogReplacementAcknowledgement = {
  storageNodeId: string; // Node whose catalog was cleared.
  deletedEntryCount: number; // Number of catalog entries removed.
  abandonedScanCount: number; // In-progress scans abandoned before clearing.
  replacedUtc: string; // Time the replacement operation completed.
};

type InventoryChangeKind = "Upsert" | "Delete" | "Rename";

type InventoryChangePublication = {
  storageNodeId: string; // Node where the filesystem change occurred.
  changeKind: InventoryChangeKind; // "Upsert", "Delete", or "Rename".
  relativePath: string; // Current or destination relative path.
  entry: InventoryFileEntry | null; // Current file details for Upsert or Rename.
  previousRelativePath: string | null; // Old path for Rename; otherwise null.
  occurredUtc: string; // Time the filesystem event occurred.
};

type InventoryChangeAcknowledgement = {
  storageNodeId: string; // Node whose change was stored.
  changeKind: InventoryChangeKind; // Applied change kind.
  appliedEntryCount: number; // Number of catalog records affected.
  persistedUtc: string; // Time the Coordinator persisted the change.
};

type DownloadRequestProgressState = "Uploading" | "Ready" | "Failed";

type DownloadRequestProgressMessage = {
  requestId: string; // Delivery request ID received in QueueDownloadRequest.
  state: DownloadRequestProgressState; // "Uploading", "Ready", or "Failed".
  occurredUtc: string; // Time this delivery state was reached.
  bytesTransferred: number | null; // Bytes copied to S3 so far.
  totalBytes: number | null; // Expected source file size in bytes.
  objectKey: string | null; // S3 object key, for example "files-sync/office-nas-01/report.pdf".
  failureMessage: string | null; // Human-readable reason when state is Failed.
  sourceSizeBytes: number | null; // NAS file size used to validate the S3 cache.
  sourceLastModifiedUtc: string | null; // NAS file timestamp used to validate the S3 cache.
};

type DownloadRequestProgressAcknowledgement = {
  requestId: string; // Delivery request whose state was recorded.
  state: DownloadRequestProgressState; // Stored delivery state.
  recordedUtc: string; // Time the Coordinator persisted the update.
};
```

For every inventory call after registration, the supplied `storageNodeId` must match the connection's registered node, ignoring letter case. The Coordinator rejects calls made before registration or on behalf of another node. A scan only marks absent entries as deleted after `CompleteInventoryScan`; an interrupted scan does not reconcile the catalog.

### Details ###
###### Initialization sequence and exapme use #######

`initializeNode` belongs in the trusted NAS connector process because it receives the secret `connectionKey`. The remaining file-manager functions can run in the browser because they use a signed-in user's Firebase ID token instead.

```ts
import { HubConnection, HubConnectionBuilder, LogLevel } from "@microsoft/signalr";

// npm install @microsoft/signalr

type FileSyncClient = {
  baseUrl: string; // For example, "/file-sync-api" or "https://files.example.com".
  getFirebaseIdToken: () => Promise<string>; // Returns the signed-in user's Firebase ID token.
};

async function initializeNode(hubUrl: string, registration: AgentRegistration): Promise<AgentConnection> {
  const connection: HubConnection = new HubConnectionBuilder().withUrl(hubUrl).withAutomaticReconnect().configureLogging(LogLevel.Warning).build();
  const agentConnection: AgentConnection = { connection, hubUrl, connectionId: null, storageNodeId: null, isConnected: false };

  async function register(): Promise<void> {
    const acknowledgement = await connection.invoke<AgentRegisteredAcknowledgement>("RegisterAgent", registration);
    agentConnection.connectionId = acknowledgement.connectionId;
    agentConnection.storageNodeId = acknowledgement.storageNodeId;
    agentConnection.isConnected = true;
  }

  connection.onreconnecting(() => { agentConnection.isConnected = false; });
  connection.onclose(() => { agentConnection.isConnected = false; });
  connection.onreconnected(async () => { await register(); });

  await connection.start();
  await register();
  return agentConnection;
}

async function getFolderPage(client: FileSyncClient, storageNodeId: string, parentPath = "", cursor?: string, pageSize = 100): Promise<FolderPage> {
  const query = new URLSearchParams({ storageNodeId, parentPath, pageSize: String(pageSize) });
  if (cursor) query.set("cursor", cursor);
  return requestJson<FolderPage>(client, `/api/folders?${query}`);
}

async function showRootFiles(client: FileSyncClient, storageNodeId: string, render: (entries: FileEntry[]) => void): Promise<void> {
  const page = await getFolderPage(client, storageNodeId);
  render(page.entries);
}

async function createDownloadRequest(client: FileSyncClient, storageNodeId: string, relativePath: string): Promise<DownloadRequest> {
  return requestJson<DownloadRequest>(client, "/api/download-requests", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ storageNodeId, relativePath }) });
}

async function getDownloadRequests(client: FileSyncClient, storageNodeId: string): Promise<DownloadRequest[]> {
  return requestJson<DownloadRequest[]>(client, `/api/download-requests?${new URLSearchParams({ storageNodeId })}`);
}

async function waitForReadyDownload(client: FileSyncClient, requestId: string, storageNodeId: string): Promise<DownloadRequest> {
  for (;;) {
    const request = (await getDownloadRequests(client, storageNodeId)).find((item) => item.requestId === requestId);
    if (!request) throw new Error(`Download request ${requestId} was not found.`);
    if (request.status === "Ready") return request;
    if (request.status === "Failed" || request.status === "Cancelled") throw new Error(request.failureMessage ?? `Download is ${request.status}.`);
    await delay(2_000);
  }
}

async function downloadCompletedFile(client: FileSyncClient, requestId: string): Promise<Blob> {
  const response = await request(client, `/api/downloads/${encodeURIComponent(requestId)}`);
  return response.blob();
}

async function downloadFile(client: FileSyncClient, storageNodeId: string, relativePath: string): Promise<Blob> {
  const request = await createDownloadRequest(client, storageNodeId, relativePath);
  const readyRequest = await waitForReadyDownload(client, request.requestId, storageNodeId);
  return downloadCompletedFile(client, readyRequest.requestId);
}

async function createShareLink(client: FileSyncClient, storageNodeId: string, relativePath: string): Promise<PublishedShareLink> {
  return requestJson<PublishedShareLink>(client, "/api/shares", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ storageNodeId, relativePath }) });
}

async function shareFile(client: FileSyncClient, storageNodeId: string, relativePath: string): Promise<PublishedShareLink> {
  const request = await createDownloadRequest(client, storageNodeId, relativePath);
  await waitForReadyDownload(client, request.requestId, storageNodeId);
  return createShareLink(client, storageNodeId, relativePath);
}

async function requestJson<T>(client: FileSyncClient, path: string, init: RequestInit = {}): Promise<T> {
  const response = await request(client, path, init);
  return response.json() as Promise<T>;
}

async function request(client: FileSyncClient, path: string, init: RequestInit = {}): Promise<Response> {
  const token = await client.getFirebaseIdToken();
  const headers = new Headers(init.headers);
  headers.set("Authorization", `Bearer ${token}`);
  const response = await fetch(`${client.baseUrl.replace(/\/$/, "")}${path}`, { ...init, headers });
  if (!response.ok) throw new Error((await response.text()) || `File Sync returned HTTP ${response.status}.`);
  return response;
}

function delay(milliseconds: number): Promise<void> {
  return new Promise((resolve) => window.setTimeout(resolve, milliseconds));
}

```

### Details ###
###### Link To Front end #######


## Authentication and conventions

Every endpoint in this document requires a Firebase ID token for the Firebase project configured by File Sync.

```http
Authorization: Bearer <Firebase-ID-token>
```

- Request and response JSON property names are camelCase.
- `string` values are JSON strings; `integer` and `long` values are JSON numbers. JavaScript clients should treat all `long` fields as `number` while their values remain within JavaScript's safe-integer range.
- Timestamps are ISO-8601 UTC strings, such as `2026-08-16T12:34:56.789+00:00`.
- An unsuccessful response generally has a plain-text error body. Treat any non-2xx response as an error.
- File Sync accepts a Firebase bearer token from the browser; do not send NAS or S3 credentials to the file manager.

## Core file-manager calls

### List storage nodes

```http
GET /api/storage-nodes
```

Arguments: none.

Success response (`200 OK`):

```ts
type StorageNodesResponse = string[];
```

The response is a flat JSON array of IDs, not an array of node objects. For example:

```json
[
  "nas-dev-01",
  "office-nas-01"
]
```

Each item is the connector's configured `storageNodeId`, used unchanged by the remaining calls. It is an opaque, stable identifier, not a NAS path or a display name. File Sync does not impose a wire-format convention such as a prefix or UUID; use a non-empty ID that is unique across connectors and keep its spelling stable. Persisted IDs are limited to 200 characters; active connector IDs are compared case-insensitively, so do not distinguish nodes only by letter case.

An ID appears only after that connector has published catalog data. Its presence does not guarantee that the connector is currently online; an upload or a new download delivery can still fail if it is disconnected.

### Read one folder page

```http
GET /api/folders?storageNodeId={string}&parentPath={string?}&cursor={string?}&pageSize={integer?}
```

| Query argument | Type | Required | Rules |
| --- | --- | --- | --- |
| `storageNodeId` | `string` | Yes | A node returned by `GET /api/storage-nodes`. |
| `parentPath` | `string` | No | Omit or use `""` for the root. Otherwise it must be a normalized relative path: no leading or trailing `/`, `\\`, empty segments, `.` or `..`. |
| `cursor` | `string` | No | Opaque cursor returned by the preceding page. Return it unchanged, and use it only for the same node and folder. |
| `pageSize` | `integer` | No | `1` through `500`; default `100`. |

Success response (`200 OK`):

```ts
type FolderPage = {
  storageNodeId: string; // Node that owns this folder page.
  parentPath: string; // Requested folder path; "" means the node root.
  entries: FileEntry[]; // Direct child files and folders in this page.
  nextCursor: string | null; // Opaque token for the next page, or null when finished.
  hasMore: boolean; // true when another page can be requested.
};

type FileEntry = {
  storageNodeId: string; // Node that owns the entry.
  relativePath: string; // Relative path, for example "Projects/report.pdf".
  name: string; // Final path segment, for example "report.pdf".
  isDirectory: boolean; // true for a folder; false for a file.
  sizeBytes: number | null; // File size in bytes; normally null for folders.
  lastModifiedUtc: string; // Source file modification time.
  lastScannedUtc: string; // Most recent inventory observation time.
  exists: boolean; // false when a previously known entry was removed.
  isCached: boolean; // true when the current file version is already in S3.
};
```

Folders precede files. Request another page only when `hasMore` is true, passing the returned `nextCursor` unchanged. Use `relativePath` to identify a file for a download or share request.

### Upload browser files into the current folder

```http
POST /api/browser-uploads
Content-Type: multipart/form-data
```

Form fields:

| Field | Type | Required | Rules |
| --- | --- | --- | --- |
| `storageNodeId` | `string` | Yes | The destination NAS node. |
| `targetFolderPath` | `string` | Yes | `""` for root, or a normalized relative folder path. The folder must still exist in the published inventory. |
| `files` | `File` | Yes, repeatable | One or more browser file parts. Each part includes a filename, MIME type, and byte content. |

The maximum complete HTTP request size is 1 GiB. The destination NAS connector must be connected and support the browser-upload S3 protocol.

Success response (`200 OK`):

```ts
type BrowserUploadResult = {
  fileName: string; // Uploaded browser filename.
  length: number; // Uploaded byte count.
  isUploaded: boolean; // true when the connector saved the file.
  relativePath: string | null; // Final NAS path when successful.
  errorMessage: string | null; // Per-file failure reason when unsuccessful.
};

type BrowserUploadResponse = BrowserUploadResult[];
```

The HTTP response can succeed while individual files fail. Inspect every result's `isUploaded` and `errorMessage`.

### Request a file delivery

```http
POST /api/download-requests
Content-Type: application/json
```

```json
{
  "storageNodeId": "string",
  "relativePath": "string"
}
```

`relativePath` must identify a currently published file, not a folder. The request may reuse a current S3-cached delivery; otherwise File Sync asks the NAS connector to upload the file.

Success response (`202 Accepted`): a `DownloadRequest` as defined below. A returned request can already be `Failed` when the connector is unavailable, so check `status` rather than status code alone.

### Poll delivery status

```http
GET /api/download-requests?storageNodeId={string?}
```

| Query argument | Type | Required | Rules |
| --- | --- | --- | --- |
| `storageNodeId` | `string` | No | Pass the selected node to retrieve only its requests. Omit to retrieve requests across nodes. |

Success response (`200 OK`): up to 50 most-recent `DownloadRequest` records, newest first.

```ts
type DownloadStatus =
  | "Requested"
  | "Accepted"
  | "Queued"
  | "Uploading"
  | "Ready"
  | "Failed"
  | "Cancelled";

type DownloadRequest = {
  requestId: string; // Coordinator delivery identifier.
  storageNodeId: string; // Source NAS node ID.
  relativePath: string; // Source path relative to the node root.
  fileName: string; // Browser download filename.
  status: DownloadStatus; // Current delivery lifecycle state.
  requestedUtc: string; // Time the browser requested delivery.
  acceptedUtc: string | null; // Time the Coordinator contacted the connector.
  queuedUtc: string | null; // Time the connector queued the job.
  uploadStartedUtc: string | null; // Time the connector began the S3 upload.
  completedUtc: string | null; // Time delivery succeeded, failed, or was cancelled.
  bytesTransferred: number | null; // Bytes uploaded so far.
  totalBytes: number | null; // Expected source file size in bytes.
  connectorJobId: string | null; // Connector-local transfer job identifier.
  objectKey: string | null; // Completed S3 object key.
  deliveryUrl: string | null; // Secure Coordinator download path when Ready.
  failureMessage: string | null; // Failure or cancellation description.
};
```

Poll while a relevant request is `Requested`, `Accepted`, `Queued`, or `Uploading`. The existing Explorer polls every two seconds. When a request becomes `Ready`, use its `requestId` with the download call below.

### Download a completed delivery

```http
GET /api/downloads/{requestId}
```

| Path argument | Type | Required | Rules |
| --- | --- | --- | --- |
| `requestId` | `string` | Yes | A `DownloadRequest.requestId` whose status is `Ready`. |

Success response (`200 OK`): binary body streamed from File Sync, with an appropriate `Content-Type` and attachment filename. Browser clients should consume it as a `Blob` or stream.

The endpoint returns `404 Not Found` if the request is not ready, does not exist, or its completed S3 object is absent.

## Optional file-manager calls

### Cancel a queued or active delivery

```http
POST /api/download-requests/{requestId}/cancel
```

| Path argument | Type | Required | Rules |
| --- | --- | --- | --- |
| `requestId` | `string` | Yes | A `DownloadRequest.requestId`. No request body is required. |

Success response (`200 OK`): `DownloadRequest` with `status: "Cancelled"`.

Cancellation is supported only for `Queued` and `Uploading` requests. It requires the NAS connector to be online so it can confirm the cancellation. A non-cancellable state or unavailable connector returns `409 Conflict`.

### Create a public share link

```http
POST /api/shares
Content-Type: application/json
```

```json
{
  "storageNodeId": "string",
  "relativePath": "string"
}
```

Success response (`201 Created`):

```ts
type PublishedShareLink = {
  url: string; // Adimari public download-link URL.
};
```

This call is optional because it depends on Adimari's existing public share-link service. The file must be in the published File Sync inventory and present in the File Sync S3 namespace. Adimari must explicitly allow that namespace (normally `files-sync/`) for share operations. A new file manager can omit this feature without affecting browsing, uploading, downloading, or delivery status.

## End-to-end file-manager flows

### Browse

1. Call `GET /api/storage-nodes`.
2. Call `GET /api/folders` for the selected node and `parentPath=""`.
3. Navigate into an entry only when `isDirectory` is true, passing its `relativePath` as the next `parentPath`.
4. Use the opaque `nextCursor` to append pages.

### Upload

1. Read the destination folder page so the UI has a valid `storageNodeId` and `targetFolderPath`.
2. Send the selected browser files to `POST /api/browser-uploads`.
3. Inspect every per-file response and refresh the folder page after successful uploads.

### Download or preview

1. Send `POST /api/download-requests` for a file's `storageNodeId` and `relativePath`.
2. Poll `GET /api/download-requests?storageNodeId=...` until the matching request is `Ready`, `Failed`, or `Cancelled`.
3. For `Ready`, fetch `GET /api/downloads/{requestId}` and either save the returned binary data or open a temporary object URL for preview.

### Public sharing

1. Ensure the file has a current cached delivery. If `isCached` is false, use the download-request flow and wait for `Ready`.
2. Send `POST /api/shares` with the file's node and relative path.
3. Use the returned `url` as the public link.

## Do not use for a replacement UI

`GET /api/files?storageNodeId=...` is an unpaged baseline endpoint retained for comparison and is intended to be removed. Use the cursor-paged `/api/folders` endpoint instead.

The diagnostics endpoints (`/api/agents`, `/api/logs`), request-history reset endpoint, storage-node deletion endpoint, and development-only catalog endpoints are not required by a file manager.

## Coordinator startup requirements

These are configuration requirements, not API calls. The Coordinator will not start without both `FIREBASE_PROJECT_ID` (the Firebase project whose browser tokens it validates) and `NAS_EXPLORER_CONNECTOR_KEY` (the shared secret required by `RegisterAgent`). It also requires a `ConnectionStrings:FileSync` database connection string.

S3 configuration is additionally required for browser upload, browser download, and public-share operations. It can be supplied through the `S3` configuration section or the `NAS_EXPLORER_AWS_ACCESS_KEY_ID`, `NAS_EXPLORER_AWS_SECRET_ACCESS_KEY`, `NAS_EXPLORER_AWS_REGION`, `NAS_EXPLORER_BUCKET_NAME`, and `NAS_EXPLORER_S3_PREFIX` environment variables. Public sharing also requires `NAS_EXPLORER_SHARE_API_BASE_URL`; it is otherwise optional.





###### Link To Node #######
## NAS connector SignalR API

This is the Coordinator-to-node link. It is a SignalR hub rather than an HTTP REST API.

```text
{Coordinator base URL}/hubs/agent
```

The connector opens the hub connection, then its **first application call must be** `RegisterAgent`. The registration carries the shared `connectionKey`; the hub does not use the browser Firebase bearer-token policy. Once registered, the connection represents exactly one `storageNodeId` until it disconnects. A new registration for the same node replaces an older live connection.

The connection must remain active for the Coordinator to send browser uploads, queue a download delivery, or confirm cancellations. Every timestamp in the types below is an ISO-8601 UTC string on the wire. SignalR JSON property names are camelCase.



### Coordinator invokes connector

The connector must register handlers for these server-to-client methods before or immediately after registering. These calls are part of the wire contract; they do not prescribe how the node reads a filesystem, manages jobs, or accesses S3.

```ts
interface CoordinatorToAgentHub {
  // Sent after a browser creates a download request. The connector queues work
  // and responds with its job ID and the time it entered that queue.
  QueueDownloadRequest(message: DownloadRequestMessage): Promise<DownloadRequestAcknowledgement>;

  // Sent when a user cancels a queued or active delivery.
  CancelTransferJob(message: TransferJobCancellationMessage): Promise<TransferJobCancellationAcknowledgement>;

  // Sent by the operational reset endpoint. It has no argument.
  ClearTransferQueue(): Promise<TransferQueueResetAcknowledgement>;

  // Sent after the Coordinator stages a browser-selected file in S3.
  // Supported only when registration advertised browser-upload-s3-v1.
  ReceiveBrowserUpload(message: BrowserUploadMessage): Promise<BrowserUploadAcknowledgement>;
}

type DownloadRequestMessage = {
  requestId: string; // Coordinator delivery request ID.
  storageNodeId: string; // NAS node asked to deliver the file.
  relativePath: string; // Source file path relative to that node's root.
  fileName: string; // Desired browser download filename.
  requestedUtc: string; // Time the browser initiated the delivery.
};

type DownloadRequestAcknowledgement = {
  requestId: string; // Request ID that was queued.
  connectorJobId: string; // Connector-local queued job ID.
  queuedUtc: string; // Time the connector accepted the job.
};

type TransferJobCancellationMessage = {
  requestId: string; // Connector job's Coordinator request ID.
};

type TransferJobCancellationAcknowledgement = {
  requestId: string; // Request ID considered for cancellation.
  isCancelled: boolean; // true when the connector found and cancelled it.
  activeJobCancellationRequested: boolean; // true when an active copy was asked to stop.
  cancelledUtc: string; // Time the connector processed the cancellation.
};

type TransferQueueResetAcknowledgement = {
  removedQueuedJobCount: number; // Number of queued jobs removed.
  activeJobCancellationRequested: boolean; // true when an active job was asked to stop.
  resetUtc: string; // Time the connector processed the reset.
};

type BrowserUploadMessage = {
  uploadId: string; // Unique temporary browser-upload ID.
  storageNodeId: string; // NAS node that receives the file.
  targetFolderPath: string; // Destination folder relative to the node root.
  fileName: string; // Original browser filename.
  contentType: string; // Browser MIME type, for example "image/jpeg".
  length: number; // Expected file size in bytes.
  objectKey: string; // Temporary S3 object key the connector retrieves.
};

type BrowserUploadAcknowledgement = {
  uploadId: string; // Temporary upload ID being confirmed.
  relativePath: string; // Final NAS path chosen by the connector.
  sizeBytes: number; // Actual bytes saved to the NAS.
  lastModifiedUtc: string; // Saved file's modification time.
  completedUtc: string; // Time the connector completed the save.
};
```

## Operational and development HTTP endpoints

These endpoints are authenticated with the same Firebase bearer token as the browser API. They are not needed for ordinary browsing, upload, or delivery, but complete the Coordinator's current HTTP surface.

```ts
interface CoordinatorOperationsApi {
  // GET /api/agents
  // Current in-memory connector status since Coordinator startup.
  getAgents(): Promise<ConnectedAgentSnapshot[]>;

  // GET /api/logs
  // Current bounded in-memory Coordinator diagnostic log.
  getLogs(): Promise<BackendLogEntry[]>;

  // DELETE /api/storage-nodes/{storageNodeId}
  // Deletes a disconnected node's inventory, scan, and request history. Returns HTTP 204.
  deleteStorageNode(storageNodeId: string): Promise<void>;

  // POST /api/download-requests/reset with JSON: { storageNodeId }.
  // Clears the connector's transfer queue and this node's persisted delivery history.
  resetDownloadRequests(storageNodeId: string): Promise<DownloadRequestResetResult>;

  // Legacy only: GET /api/files?storageNodeId={string}.
  // Returns an unpaged complete catalog. New clients must use getFolderPage instead.
  getAllFilesLegacy(storageNodeId: string): Promise<FileEntry[]>;
}

type ConnectedAgentSnapshot = {
  storageNodeId: string; // Connector's stable NAS node ID.
  agentName: string; // Connector's human-readable name.
  connectionId: string | null; // Current SignalR connection ID when connected.
  connectionState: "Connected" | "Disconnected"; // Current in-memory connection state.
  connectedUtc: string | null; // Time of the active or most recent connection.
  disconnectedUtc: string | null; // Time of the most recent disconnection.
  disconnectReason: string | null; // Reported reason for the last disconnection.
  browserUploadProtocol: string | null; // Advertised browser-upload capability.
};

type BackendLogEntry = {
  timestampUtc: string; // Time the Coordinator recorded the entry.
  level: string; // Log severity, for example "Information".
  component: string; // Emitting component, for example "AgentHub".
  message: string; // Human-readable event message.
};

type DownloadRequestResetResult = {
  isCleared: boolean; // true when the connector confirmed its queue reset.
  errorMessage: string | null; // Reason reset could not be completed.
  removedRequestCount: number; // Persisted delivery records removed by the Coordinator.
  removedQueuedJobCount: number; // Connector-local queued jobs removed.
  activeJobCancellationRequested: boolean; // true when an active job was asked to stop.
  resetUtc: string | null; // Time the reset completed, or null when it failed.
};
```

### Development-only endpoints

These test-fixture endpoints return `404 Not Found` outside the `Development` environment. They are intentionally excluded from normal application and connector flows.

```ts
interface CoordinatorDevelopmentApi {
  // POST /api/development/reset-database?rebuildSchema={boolean}
  // Removes all development inventory and delivery-request data. Returns HTTP 204.
  resetDevelopmentDatabase(rebuildSchema?: boolean): Promise<void>;

  // POST /api/development/seed-catalog with the request object as JSON.
  // Adds a synthetic, deterministic catalog directly to the Coordinator database.
  seedDevelopmentCatalog(request: SeedCatalogRequest): Promise<SeedCatalogResult>;
}

type SeedCatalogRequest = {
  storageNodeId: string; // Synthetic node ID, for example "seed-catalog".
  fileCount?: number; // Number of generated files: 1 through 1,000,000; default 100,000.
  filesPerLeafFolder?: number; // Maximum generated files per leaf folder; default 250.
  replaceExisting?: boolean; // true replaces an existing synthetic node; default false.
};

type SeedCatalogResult = {
  storageNodeId: string; // Synthetic node ID that was populated.
  fileCount: number; // Number of generated file entries.
  directoryCount: number; // Number of generated folder entries.
  totalEntryCount: number; // Total generated files plus folders.
  batchCount: number; // Number of database write batches used.
  seededUtc: string; // Time the fixture generation completed.
  elapsed: string; // Generation duration as a .NET TimeSpan JSON value.
};
```
