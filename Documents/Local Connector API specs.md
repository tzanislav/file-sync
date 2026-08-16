# Local Connector API specs

This document defines the local NAS connector's dashboard HTTP API, its machine-local configuration, and its outbound Coordinator connection. The connector is a .NET process that runs beside the NAS folder, watches and scans that folder, persists transfer jobs locally, and connects outward to the File Sync Coordinator.

The dashboard defaults to `http://localhost:5080`. It currently has no HTTP authentication, so keep `LocalDashboard:Url` bound to loopback unless network access is protected separately.

###### Functions #######

## Local dashboard function reference

The status/setup/dashboard records use camelCase JSON names; `/api/configuration` preserves .NET configuration section and property names such as `AgentConnection` and `StorageNodeId`. Timestamps are ISO-8601 UTC strings. The dashboard has no bearer-token requirement because it is designed for the local operator on the connector machine.

```ts
interface LocalConnectorApi {
  // GET / returns the local operator HTML dashboard.
  getDashboardHtml(): Promise<string>;

  // GET /api/status returns outbound Coordinator connection state.
  getStatus(): Promise<AgentStatusSnapshot>;

  // GET /api/logs returns the bounded local diagnostic log.
  getLogs(): Promise<AgentLogEntry[]>;

  // GET /api/inventory/status returns watcher, scan, and inventory-work queue state.
  getInventoryStatus(): Promise<InventoryRuntimeSnapshot>;

  // GET /api/transfers/status returns persisted queue and active upload state.
  getTransferStatus(): Promise<TransferQueueSnapshot>;

  // POST /api/transfers/reset has no body and cancels local queued and active transfer work.
  resetTransfers(): Promise<TransferQueueClearResult>;

  // POST /api/inventory/scan has no body and requests a full local scan. Returns HTTP 202.
  requestInventoryScan(): Promise<void>;

  // GET /api/setup returns safe setup fields; credentials are represented only by booleans.
  getSetup(): Promise<ConnectorSetupSnapshot>;

  // POST /api/setup/validate checks a proposed setup without writing it.
  validateSetup(update: ConnectorSetupUpdate): Promise<ConnectorSetupValidation>;

  // PUT /api/setup saves valid setup, reconnects, and queues a scan or catalog replacement.
  saveSetup(update: ConnectorSetupUpdate): Promise<ConnectorSetupSnapshot>;

  // GET /api/configuration returns the merged base/local configuration with secrets blanked.
  getRedactedConfiguration(): Promise<LocalConnectorConfiguration>;

  // PUT /api/configuration replaces local overrides. Blank secrets preserve existing values.
  // Advanced changes apply after the connector restarts.
  saveConfiguration(configuration: LocalConnectorConfiguration): Promise<ConfigurationSaveResult>;

  // POST /api/reconnect has no body and asks the connector to reconnect to the Coordinator. Returns HTTP 202.
  reconnect(): Promise<void>;
}
```

###### Custom classes #######

```ts
type AgentConnectionState = "Starting" | "Connecting" | "Connected" | "Reconnecting" | "Disconnected" | "Stopping";

type AgentStatusSnapshot = {
  connectionState: AgentConnectionState; // Current outbound SignalR lifecycle state.
  storageNodeId: string; // Stable node ID, for example "office-nas-01".
  agentName: string; // Human-readable connector name, for example "Office NAS".
  coordinatorHubUrl: string; // Target hub URL, for example "https://files.example.com/hubs/agent".
  lastConnectedUtc: string | null; // Time the connection was last registered successfully.
  lastDisconnectReason: string | null; // Most recent SignalR disconnect reason.
  connectionAttempt: number; // Current or most recent connection attempt number.
};

type AgentLogEntry = {
  timestampUtc: string; // Time the connector recorded the event.
  level: string; // Log level, for example "Information" or "Warning".
  component: string; // Emitting service, for example "AgentConnectionService".
  message: string; // Human-readable diagnostic message.
};

type InventoryRuntimeSnapshot = {
  isWatcherRunning: boolean; // true while FileSystemWatcher is monitoring the target folder.
  watchedFolder: string | null; // Resolved absolute folder currently being watched.
  queueDepth: number; // Number of pending inventory events or scan requests.
  queueCapacity: number; // Maximum allowed inventory queue depth.
  lastEventUtc: string | null; // Time the inventory worker last observed work or an error.
  lastEventDescription: string | null; // Description of the latest queued filesystem event.
  lastFullScanUtc: string | null; // Time the last full inventory reconciliation completed.
  lastFullScanReason: string | null; // Why the last full scan was requested.
  lastError: string | null; // Latest watcher or inventory-worker error.
};

type ActiveTransferJobSnapshot = {
  jobId: string; // Connector-local persisted transfer job ID.
  requestId: string; // Coordinator download request ID.
  attemptCount: number; // Current S3 upload attempt number.
  relativePath: string; // NAS file path relative to the connector target folder.
  bytesTransferred: number | null; // Bytes uploaded so far.
  totalBytes: number | null; // Source file size in bytes when resolved.
};

type TransferQueueSnapshot = {
  queueCapacity: number; // Maximum number of unfinished persisted jobs.
  maxConcurrentUploads: number; // Number of transfer workers allowed to upload at once.
  queuedJobCount: number; // Jobs waiting in the local SQLite queue.
  activeJobCount: number; // Jobs currently uploading to S3.
  activeJobs: ActiveTransferJobSnapshot[]; // Details for each active upload worker.
  lastQueuedUtc: string | null; // Time the latest job entered the queue.
  lastJobId: string | null; // Most recently created local job ID.
  lastRequestId: string | null; // Most recently queued Coordinator request ID.
  lastRelativePath: string | null; // Most recently queued source path.
  lastCompletedUtc: string | null; // Time the latest job completed, failed, or was cancelled.
  lastObjectKey: string | null; // S3 object key from the latest successful upload.
  lastError: string | null; // Latest transfer error.
  databasePath: string; // Absolute path of the connector-local SQLite job database.
};

type TransferQueueClearResult = {
  removedQueuedJobCount: number; // Number of persisted queued jobs deleted.
  activeJobCancellationRequested: boolean; // true when one or more active jobs were asked to stop.
};

type ConnectorSetupUpdate = {
  coordinatorHubUrl: string; // Absolute HTTP(S) Coordinator hub URL.
  targetFolder: string; // NAS root folder to scan, for example "D:\\NAS\\Files".
  connectionKey: string | null; // Shared connector key; blank preserves the current key on save.
  s3AccessKeyId: string | null; // S3 access key; blank preserves the current value on save.
  s3SecretAccessKey: string | null; // S3 secret; blank preserves the current value on save.
  s3Region: string | null; // S3 region, for example "eu-west-1".
  s3BucketName: string | null; // Private File Sync bucket name.
  s3KeyPrefix: string | null; // File Sync key prefix, for example "files-sync/".
};

type ConnectorSetupValidation = {
  isValid: boolean; // true only when every proposed setup value is acceptable.
  resolvedTargetFolder: string | null; // Absolute target-folder path when it is valid.
  errors: string[]; // Validation messages; empty when isValid is true.
};

type ConnectorSetupSnapshot = {
  coordinatorHubUrl: string; // Active Coordinator hub URL.
  targetFolder: string; // Configured target-folder text.
  resolvedTargetFolder: string; // Resolved absolute target-folder path.
  localOverridesPath: string; // Absolute path to appsettings.Local.json.
  hasConnectionKey: boolean; // true when a key exists; the key itself is never returned.
  s3Region: string; // Active S3 region.
  s3BucketName: string; // Active S3 bucket name.
  s3KeyPrefix: string; // Active S3 object-key prefix.
  hasS3AccessKeyId: boolean; // true when an S3 access key exists; its value is never returned.
  hasS3SecretAccessKey: boolean; // true when an S3 secret exists; its value is never returned.
  version: number; // Incremented after each saved setup update.
};

type AgentConnectionConfiguration = {
  StorageNodeId?: string; // Stable connector ID; advanced setting that requires restart to apply.
  AgentName?: string; // Human-readable connector name; advanced setting that requires restart to apply.
  CoordinatorHubUrl?: string; // Outbound Coordinator SignalR URL.
  ConnectionKey?: string; // Shared secret; GET returns this as an empty string.
  ReconnectDelaySeconds?: number; // Delay between failed full reconnect attempts; default 5.
};

type InventoryConfiguration = {
  TargetFolder?: string; // Local NAS folder used as the catalog root.
  PublicationRetryDelaySeconds?: number; // Delay before retrying a failed Coordinator publication; default 5.
  ScanBatchSize?: number; // Entries per full-scan batch; clamped to 1 through 500.
  ReconciliationIntervalMinutes?: number; // Periodic full-scan interval; default 15.
  QueueCapacity?: number; // Maximum queued inventory work items; default 1000.
  EventSettleDelayMilliseconds?: number; // Delay used to settle filesystem events; default 500.
  WatcherInternalBufferSize?: number; // FileSystemWatcher buffer size; default 65536.
};

type TransferConfiguration = {
  QueueCapacity?: number; // Maximum unfinished persisted transfer jobs; default 100.
  MaxConcurrentUploads?: number; // Simultaneous S3 upload workers; default 2.
  PublicationRetryDelaySeconds?: number; // Delay before retrying Coordinator progress publication; default 5.
  ProgressReportIntervalSeconds?: number; // Minimum interval between progress reports; default 2.
  MaxAttempts?: number; // Maximum S3 upload attempts before final failure; default 3.
  RetryDelaySeconds?: number; // Delay before a failed S3 upload retries; default 10.
  DatabaseFilePath?: string; // Relative or absolute SQLite job-database path.
};

type S3Configuration = {
  AccessKeyId?: string; // S3 access key; GET returns this as an empty string.
  SecretAccessKey?: string; // S3 secret; GET returns this as an empty string.
  Region?: string; // S3 region, for example "eu-west-1".
  BucketName?: string; // Private bucket shared with the Coordinator.
  KeyPrefix?: string; // Shared File Sync S3 prefix, for example "files-sync/".
};

type LocalDashboardConfiguration = {
  Url?: string; // Local dashboard bind URL; default "http://localhost:5080".
};

type LocalConnectorConfiguration = {
  AgentConnection?: AgentConnectionConfiguration; // Outbound Coordinator connection settings.
  Inventory?: InventoryConfiguration; // NAS scan and filesystem watcher settings.
  Transfer?: TransferConfiguration; // SQLite queue and S3-delivery worker settings.
  S3?: S3Configuration; // S3 credentials and object-location settings.
  LocalDashboard?: LocalDashboardConfiguration; // Local dashboard bind setting.
};

type ConfigurationSaveResult = {
  message: string; // Confirmation message stating that an advanced-configuration restart is required.
};
```

### Details ###

###### Local setup and lifecycle #######

1. Start the connector. Its local dashboard uses `LocalDashboard:Url`; the default is `http://localhost:5080`.
2. Call `getSetup()` to render the setup form without exposing stored secrets.
3. Call `validateSetup(update)` before saving changes. A valid setup needs an absolute `http` or `https` Coordinator hub URL, an existing target folder, and a connector key. If any S3 value is supplied, access key, secret, region, and bucket must all be supplied.
4. Call `saveSetup(update)`. It writes `appsettings.Local.json`, reconnects to the Coordinator, and queues either a full scan or a catalog replacement when the target folder changed.
5. Poll `getStatus()`, `getInventoryStatus()`, and `getTransferStatus()` for the local dashboard.

`saveConfiguration` is for advanced settings that are not part of the setup form, including `storageNodeId`, worker counts, retry values, and the dashboard URL. It writes local overrides only; restart the connector for those advanced changes to take effect.

###### Coordinator link #######

The connector opens an outbound SignalR connection to `AgentConnection:CoordinatorHubUrl`, then invokes `RegisterAgent` with its configured storage node, name, shared connection key, and `browser-upload-s3-v1` capability. It re-registers after a SignalR reconnect.

The Coordinator can then invoke `QueueDownloadRequest`, `ReceiveBrowserUpload`, `CancelTransferJob`, and `ClearTransferQueue` on the connector. The connector sends inventory scan/change publications and download-progress updates back through the same hub. The exact shared SignalR payload types are in [File Sync Coordinator API specs](File%20Manager%20API%20specs.md).

###### Local safety boundaries #######

- The dashboard does not return the connector key, S3 access key, or S3 secret. Its configuration endpoint returns those fields as empty strings.
- The setup and configuration write endpoints alter the connector machine. Restrict dashboard access to the local operator.
- The target folder is resolved on the connector machine and must exist before setup can be saved.
- Browser users never access the connector dashboard; they communicate only with the Coordinator.
