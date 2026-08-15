# NAS File Delivery: Initial Architecture

## Purpose

Build two cooperating applications that let a user browse files held on a NAS and request selected files over the internet.

This document describes the first working architecture only. It intentionally excludes authentication, authorization, encryption, validation hardening, rate limiting, and all other security measures. Those will be added later, after the basic flows are stable and tested.

## Implementation principles

### Human-readable code

All applications must favor clear, maintainable code over compact or clever code. Each function should have one clear responsibility and a readable top-to-bottom flow. Complex operations should be split into named functions that describe their intent, such as `ScanTargetFolderAsync`, `ProcessInventoryChangeAsync`, `EnqueueDeliveryJob`, and `UploadFileToS3Async`.

Comments are required where intent, ordering, or a non-obvious implementation decision cannot be understood directly from the code. Comments should explain *why* a decision exists, not restate what an obvious line of code does. Public types, job types, configuration options, and non-trivial functions should have concise documentation comments.

### Clean rewrites and compatibility

During this build phase, a code or function rewrite may change contracts, data shapes, queue behavior, or configuration when that produces a clearer and more reliable design. Backward compatibility with earlier prototypes is not required. The implementation should not preserve an older flow merely because it already exists.

When a change invalidates derived data, the relevant caches and local state must be reset or rebuilt rather than being allowed to interfere with the new behavior. Reset mechanisms are a normal development tool and must be easy to invoke and visible in the relevant user interface.

### Console logging

Every application must write diagnostic progress to its console while it is running. This is a development and debugging requirement for the initial system; logs should make it possible to follow one inventory change or file request across all components.

Use .NET's `ILogger` abstraction in the NAS Agent and coordination service, with a console logging provider. The web app should log client-side actions and failures through its browser console; its server-side backend should use the same console logger as the coordination service.

Every log record should include a UTC timestamp, log level, application/component name, and relevant correlation identifiers when available (`StorageNodeId`, `RequestId`, `JobId`, or relative path). The request ID is the primary identifier for following one requested file end to end.

The initial log levels are:

| Level | Use |
| --- | --- |
| `Information` | Normal lifecycle and progress events. |
| `Warning` | Recoverable or unexpected conditions, such as a watcher event for a file no longer present. |
| `Error` | A failed job, database update, upload, or connection operation. Include the exception details. |
| `Debug` | Optional detailed diagnostics, such as each scanned path or transferred chunk. Disabled by default to avoid noisy output. |

At minimum, log these events:

- Agent/service/application startup and shutdown.
- WebSocket connection, disconnect, and reconnection attempts.
- Start, completion, and failure of every scan and reconciliation scan, including file counts and duration.
- Received filesystem events and their final inventory-update result.
- Job enqueue, start, completion, and failure, including the selected job lane.
- File-request creation, status transitions, delivery progress, and final S3 object key.
- Thumbnail cache hit, generation start, completion, and failure.
- Database operations that fail or require retrying.

Do not emit periodic "still alive" messages for every worker loop; log meaningful state transitions and work milestones instead.

### Cache reset and diagnostic controls

The initial system has derived data that can become stale while the design evolves. These items must be resettable independently:

| Cache or state | Reset behavior |
| --- | --- |
| NAS thumbnail cache | Delete cached thumbnail files and thumbnail database records; future requests regenerate them. |
| NAS in-memory job queues | Clear pending jobs and request cancellation of the active job during an explicit queue reset. |
| NAS inventory publication | Mark the published inventory stale and run a full reconciliation scan. |
| Web-app client cache | Clear local browser/app state and reload current data from the backend. |
| Development database data | Provide an explicit development-only reset that clears test inventory, requests, and related derived records. |

Each reset action must write a console log entry describing who/what initiated it, which state was cleared, and whether the required rebuild completed.

## Components

### 1. NAS Agent (.NET)

The NAS Agent is a long-running .NET application installed on, or with direct filesystem access to, the NAS.

Its responsibilities are:

- Scan a configured target folder and its subfolders.
- Subscribe to Windows filesystem change events for that target folder.
- Build and maintain the file table of contents.
- Store that table of contents in a web-accessible database.
- Maintain an outbound WebSocket connection to the web application/backend.
- Receive file requests over that connection.
- Turn accepted requests into local delivery jobs.
- Process queued jobs by locating the requested file and delivering it either through S3 or directly to the requesting user.

The agent should treat its local scan state as the source of truth for the NAS contents. The database is the published, queryable view of that state.

### NAS Agent local UI

The NAS Agent includes a local operator UI for status and diagnostics. It may be a lightweight local web page hosted by the agent or a small desktop window; the implementation choice can be made later. It must show:

- Agent status, configured target folder, storage node ID, and WebSocket connection state.
- Queue depths and currently running jobs for the Interactive, Transfer, and Inventory lanes.
- The most recent scan and reconciliation results.
- A live, filterable view of the agent's console log entries.
- Controls to start a scan, trigger a reconciliation scan, and reset the NAS thumbnail cache or inventory publication state.

The UI is an operator/debugging surface. It must use the same underlying job, status, and log data as the agent itself, rather than maintaining a separate view of the system.

### NAS Agent job queue

File delivery must run independently from the WebSocket receive loop. The agent therefore has a local job queue and one or more background job workers.

When the agent receives a file request, it creates a `FileDeliveryJob` and adds it to a transfer queue. A dedicated transfer worker removes jobs from that queue, performs the delivery, and updates the related request state in the web database.

Suggested `FileDeliveryJob` fields:

- `JobId` — local job identifier.
- `RequestId` — ID of the related `FileRequests` record.
- `StorageNodeId` — the NAS source expected to process the job.
- `RelativePath` — file location relative to the configured target folder.
- `DeliveryMode` — `S3` or `Direct`.
- `Status` — `Queued`, `Running`, `Succeeded`, or `Failed`.
- `QueuedUtc`, `StartedUtc`, `FinishedUtc`.
- `AttemptCount` and `FailureMessage`.

#### Concurrent job lanes

The agent must not use one shared worker queue for every operation. A large file upload can take minutes or hours, while an interactive operation such as generating an image thumbnail should complete promptly. The initial job system therefore uses separate bounded queues and worker pools (job lanes):

| Lane | Example jobs | Initial concurrency | Reason |
| --- | --- | --- | --- |
| Interactive | Thumbnail generation, file metadata lookup, folder refresh | 2 workers | Keeps UI-triggered, short work responsive. |
| Transfer | S3 upload, direct file streaming | 2 workers by default, configurable | Lets one large upload run alongside another request while keeping a deliberate NAS/internet limit. |
| Inventory | Initial scan, periodic reconciliation, filesystem-change processing | 1 worker | Serializes inventory updates and keeps scans separate from user requests. |

Each lane can be implemented with its own bounded .NET `Channel<TJob>` and a fixed number of long-running background workers. The queue capacity should be configurable and finite, so the agent does not keep accepting unlimited work into memory.

Jobs should include a `JobType` and `Priority` field. An interactive thumbnail job has higher priority than a normal transfer job, but priority must apply within its own lane: it must not cancel or interrupt an upload already in progress. This gives predictable behavior while keeping the initial implementation straightforward.

The initial queues may be in-memory. This is sufficient for proving the flow, but jobs waiting in memory are lost if the agent restarts. Once the basic transfer flow is stable, the next robustness step should be persistent local queues (for example, SQLite on the NAS) that reload unfinished jobs after restart.

#### Thumbnail jobs

A thumbnail request is an `Interactive` lane job, not a file-delivery job. The worker reads the source image, produces a small thumbnail, stores it in a configured local thumbnail cache, and publishes the cache location or thumbnail record to the web database. The web app can then request and display the cached thumbnail.

The first version should generate a thumbnail on request. Caching prevents repeated generation for the same source version; the cache key should incorporate the file's relative path and last-modified timestamp. Bulk thumbnail pre-generation can be added later as a low-priority background task.

### 2. Web Database

The database stores the current table of contents and the state of file-delivery requests. It is accessible to the web application and to the NAS Agent.

Initial tables:

| Table | Purpose |
| --- | --- |
| `StorageNodes` | One record for each NAS Agent / NAS folder source. |
| `Files` | The published inventory of folders and files for a storage node. |
| `FileRequests` | Requests made by users and their current delivery status. |

The initial `Files` record should include at least:

- `Id`
- `StorageNodeId`
- `RelativePath`
- `Name`
- `IsDirectory`
- `SizeBytes` (files only)
- `LastModifiedUtc`
- `LastScannedUtc`
- `Exists`

`RelativePath`, rather than an absolute NAS path, is published to the web app. The NAS Agent resolves it against its configured target folder when it must access a file.

### 3. Web Application

The web application provides the user-facing browser and download experience.

Its responsibilities are:

- Read the table of contents from the web database.
- Display folders and files.
- Let a user request one or more files.
- Create and track `FileRequests` records.
- Send a request to the correct NAS Agent through the WebSocket service.
- Present delivery progress and the final download location to the user.

The web application frontend will probably use React. Alongside the file browser and request UI, it includes a diagnostics view that displays relevant frontend and backend request logs, filters them by request or storage-node ID, and provides a control to clear the web app's client-side cache. The frontend should subscribe to live status/log updates where practical, while retaining a recent log history for troubleshooting.

### 4. Connection / Coordination Service

A web-hosted backend coordinates WebSocket sessions between the web app and NAS Agents.

For the initial version, the NAS Agent opens and keeps an outbound connection to this service. This avoids requiring an inbound internet connection to the NAS.

The service tracks which storage nodes are connected and routes a request to the appropriate agent. SignalR is a natural .NET-friendly implementation option, although a plain WebSocket protocol is also viable.

### 5. Delivery Target

The NAS Agent supports two delivery modes:

1. **S3 delivery:** the agent uploads a requested file to an S3 bucket. The web backend records the resulting object location, and the web app gives that location to the user.
2. **Direct delivery:** the agent streams the requested file over its existing outbound connection to the coordination service, which relays it to the user’s browser.

S3 delivery should be the primary first implementation because it separates long-running file transfers from the interactive WebSocket session. Direct delivery remains a supported architecture path for later testing.

## Data and Control Flow

```text
NAS folder
    |
    v
NAS Agent (.NET) ---- publishes inventory ----> Web Database
    |                                              ^
    | outbound persistent WebSocket                  |
    v                                              reads/writes
Connection / Coordination Service <----------> Web Application
    |
    | file request
    v
NAS Agent
    |
    +---- upload requested file ----> S3 bucket ----> User download
    |
    +---- stream file (later path) ---> Coordination Service ---> User browser
```

## Initial Flows

### A. Inventory scan and publication

1. The NAS Agent starts and recursively scans the configured target folder.
2. It converts every folder and file into an inventory record using a relative path.
3. It upserts those records into `Files` in the web database.
4. Files no longer found during a completed scan are marked `Exists = false` (rather than immediately deleted).
5. The agent subscribes to Windows folder and file change events for the target folder and all subfolders.
6. The web application reads this inventory and displays only records where `Exists = true`.

### A1. Filesystem-change processing

The NAS Agent uses the Windows filesystem event API, through .NET's `FileSystemWatcher`, to receive creation, modification, deletion, and rename events under the configured target folder.

1. The watcher receives a filesystem event.
2. It creates a small inventory-change job and adds it to the `Inventory` lane.
3. The inventory worker resolves the affected path, checks its current filesystem state, and upserts the resulting file or folder record in `Files`.
4. For a deletion, the worker marks the corresponding record `Exists = false`.
5. For a rename, the worker updates the relative path and name; if a folder is renamed, it updates the relative paths of its descendants.
6. The web app reads the changed table-of-contents data on its next refresh or receives a later database-change notification.

Events may arrive more than once, out of order, or before a file write has finished. They are therefore signals to reconcile the affected path, not instructions to blindly apply a change. Processing each job by checking the current filesystem state makes repeated events safe and keeps the database aligned with the NAS.

### A2. Periodic reconciliation scan

The watcher is the normal, fast update path, but it is not the only inventory mechanism. The NAS Agent also schedules a full recursive reconciliation scan at a configurable interval.

This scan detects changes that may not have produced a usable watcher event, including events dropped when the watcher's internal buffer overflows or changes made while the agent was stopped. The reconciliation scan runs in the same single-worker `Inventory` lane as individual change jobs, so an inventory write for one path cannot race against a full scan.

### B. Agent connection

1. The NAS Agent starts an outbound WebSocket connection to the coordination service.
2. It identifies the `StorageNodeId` it represents.
3. The coordination service marks that node as connected.
4. If the connection drops, the agent reconnects and the service updates the node’s availability.

### C. S3 file request and delivery

1. The user selects a file in the web app.
2. The web app creates a `FileRequests` record with status `Requested`.
3. The backend sends the request, containing the request ID and relative file path, to the connected NAS Agent.
4. The agent acknowledges the request, creates a `FileDeliveryJob`, and enqueues it locally. The request changes to `Accepted`.
5. A job worker removes the job from the queue, resolves the relative path within its target folder, and verifies that the file currently exists.
6. The worker changes the request status to `Uploading` and uploads the file to the configured S3 bucket.
7. On completion, it records the bucket object key, marks the job `Succeeded`, and changes the request status to `Ready`.
8. The web app observes the status change and presents the resulting download location to the user.
9. If the file is missing or transfer fails, the job and request are changed to `Failed` with a diagnostic message.

### D. Thumbnail request

1. The user opens a folder or selects an image in the web app.
2. If the current thumbnail is not already cached, the backend sends a thumbnail request to the NAS Agent.
3. The agent adds a thumbnail job to the `Interactive` queue.
4. An interactive worker generates and caches the thumbnail without waiting for transfer workers to finish large uploads.
5. The thumbnail record is published, and the web app displays it.

### E. Direct file request and delivery (later)

1. The user creates a file request as above.
2. The NAS Agent receives it over the persistent WebSocket and places a direct-delivery job in the transfer queue.
3. A job worker reads the file in chunks and sends the chunks through the coordination service.
4. The service relays the chunks to the requesting browser and reports progress.
5. The job and request finish as `Succeeded` / `Ready` / `Completed`, or `Failed` if streaming is interrupted.

This path requires deliberate handling of reconnects, chunk ordering, backpressure, and large files. It is therefore not the first delivery flow to implement.

## Request State Model

```text
Requested -> Accepted -> Uploading -> Ready -> Completed
                     \-> Failed
Requested -> Failed
```

- `Requested`: the web app has created the request.
- `Accepted`: the NAS Agent has received and acknowledged it.
- `Uploading`: bytes are being delivered to S3 or streamed directly.
- `Ready`: the requested file is available for the user to retrieve.
- `Completed`: the user has finished the delivery flow.
- `Failed`: a required step could not complete.

## Suggested First Technology Shape

- NAS Agent: .NET worker service or console-hosted background service.
- Coordination service: ASP.NET Core web API with SignalR.
- Web app: a separate web frontend backed by the ASP.NET Core service.
- Database: a managed relational database such as PostgreSQL or SQL Server.
- Object delivery: S3-compatible object storage.

The exact frontend framework and database provider can be chosen in the implementation phase; they do not change the core contract above.

## Bare-bones application structure

The web application and NAS connector are separate repositories, since the connector is deployed on a NAS and must evolve independently from the web system. The repositories communicate through explicit HTTP and SignalR message contracts, rather than through shared project references.

```text
D:\Libraries\Work\Dev\Web Development\
  file-sync/                      # web application repository
    Documents/
    src/
      FileSync.Coordinator.Api/   # ASP.NET Core API, SignalR hub, database access
      file-sync-web/              # React frontend
    tests/
      FileSync.Coordinator.Api.Tests/
  file-sync-connector/            # local NAS connector repository
    src/
      FileSync.NasAgent/          # .NET worker service + local operator UI
    tests/
      FileSync.NasAgent.Tests/
```

The Coordinator API exposes an OpenAPI description; the React app generates or maintains matching TypeScript API types from that contract. NAS connector message records are local to the connector repository and mirrored as transport DTOs in the web backend. SignalR message names and payload shapes are documented in the integration documentation and kept intentionally small.

### Connector/web integration contract

The connector/web contract consists of plain request and response records only. It must not contain database access, filesystem access, web hosting, background workers, or business logic. Each repository has its own matching transport DTOs; this avoids making either repository depend on the other's build output.

Initial contracts:

| Contract | Purpose |
| --- | --- |
| `StorageNodeStatus` | Availability, last connection time, and scan status of a NAS Agent. |
| `FileEntry` | A published file/folder table-of-contents record. |
| `CreateFileRequest` / `FileRequestStatus` | A requested file and its delivery state. |
| `AgentFileRequestMessage` | Command sent from the backend to the correct NAS Agent. |
| `AgentRequestAcceptedMessage` | Agent acknowledgement that it has queued a delivery job. |
| `AgentJobProgressMessage` | Progress or terminal job status sent by the agent. |
| `InventoryChangeMessage` | Optional explicit status message for a filesystem change. |
| `LogEntry` | A structured log record for operator diagnostic views. |

### FileSync.NasAgent

The NAS Agent is a .NET Worker Service. Its `Program.cs` is limited to configuration, dependency registration, console logging setup, and host startup. It registers these focused services:

| Service | First responsibility |
| --- | --- |
| `AgentConnectionService` | Connect/reconnect to the Coordinator SignalR hub and receive commands. |
| `InventoryService` | Perform the initial and reconciliation folder scans, then publish inventory records. |
| `FolderWatcherService` | Subscribe to `FileSystemWatcher` events and enqueue inventory-change jobs. |
| `JobQueueService` | Own the Interactive, Transfer, and Inventory bounded channels. |
| `JobWorkerService` | Run the lane workers and dispatch each job to its handler. |
| `ThumbnailService` | Generate and cache requested thumbnails. |
| `FileDeliveryService` | Resolve requested files and, in the next slice, upload them to S3. |
| `LocalDashboardService` | Host the local status/log/queue dashboard. |

The first running agent needs only a small configuration file containing its storage-node ID, target folder, Coordinator URL, scan interval, queue capacities, worker counts, and local dashboard port. S3 settings are added only when the upload slice begins.

### FileSync.Coordinator.Api

The Coordinator is an ASP.NET Core application that exposes HTTP APIs and a SignalR hub. Its `Program.cs` is likewise limited to configuration, dependency registration, console logging, middleware, route mapping, and host startup.

Initial internal areas:

| Area | First responsibility |
| --- | --- |
| `Hubs/AgentHub` | Keep the mapping between a connected agent and its `StorageNodeId`; route commands and acknowledgements. |
| `Controllers/FilesController` | Return published files and folders to the React app. |
| `Controllers/FileRequestsController` | Create a request, route it to an agent, and return its latest status. |
| `Controllers/StorageNodesController` | Return NAS Agent connection and scan status. |
| `Controllers/LogsController` | Return recent structured diagnostic logs for the operator views. |
| `Services/RequestDispatchService` | Create and dispatch an agent request without placing hub code inside controllers. |
| `Data/` | Database entities, mappings, and repositories. |

The bare-bones Coordinator uses the chosen web database from the start for `StorageNodes`, `Files`, and `FileRequests`. A temporary in-memory log buffer is acceptable for the log screen; persistent logs can be introduced after the core request flow works.

### file-sync-web

The web frontend is a React application. Start with a deliberately small route/component structure:

```text
src/
  api/                 # HTTP and SignalR clients
  components/
    FileBrowser/
    RequestStatus/
    DiagnosticsLog/
  pages/
    FilesPage.tsx
    DiagnosticsPage.tsx
  state/               # focused client state and cache-reset action
  App.tsx
```

The first visible screen is `FilesPage`: it lists published files, shows whether the NAS Agent is connected, and exposes a **Request** action. `DiagnosticsPage` shows recent frontend/backend logs and a **Clear web cache** control. The initial UI is functional rather than polished.

### NAS Agent local dashboard

To keep the first local UI simple, the NAS Agent hosts a small dashboard on `localhost` rather than starting with a separate desktop application. It uses the agent's own in-memory status and log services, and provides:

- Current target folder, connection state, scan state, and recent scan result.
- Queue depths and current job per lane.
- Recent structured logs, with simple level/text filtering.
- Buttons to trigger a scan and reset thumbnails or published inventory.

This dashboard can later be replaced or supplemented by a desktop UI without changing the agent's internal services.

## First vertical slices

Build and verify the bare-bones system in these order-dependent slices. Each slice is small enough to run manually before the next one begins.

| Slice | What must work | Explicitly not required yet |
| --- | --- | --- |
| 1. Agent connection | Agent starts, logs to console, connects to the hub, and appears as connected in the API and local dashboard. | Folder scanning, React UI, transfers. |
| 2. Inventory | Agent completes an initial scan; the API returns the records stored in the web database. | Watcher updates, thumbnails, requests. |
| 3. Live inventory | Create/change/rename/delete operations on the NAS folder update the table of contents; a reconciliation scan corrects deliberate missed changes. | File delivery. |
| 4. Web browse | React `FilesPage` shows database inventory and live agent status. | Request dispatch and upload. |
| 5. Request dispatch | A React request creates `FileRequest`, reaches the correct agent, becomes a transfer job, and is acknowledged back to the API. | Actual file bytes or S3 upload. |
| 6. S3 delivery | A transfer worker uploads an existing requested file and the React UI displays `Ready` with its object location. | Direct browser streaming. |
| 7. Thumbnail responsiveness | A thumbnail job completes from the Interactive lane while a deliberately slow transfer occupies the Transfer lane. | Thumbnail pre-generation. |

At the end of every slice, exercise the relevant reset controls and confirm the required data rebuilds correctly. A later redesign may replace any part of this structure without compatibility shims when doing so improves clarity or reliability.

## First Implementation Milestone

The first end-to-end proof should implement only this path:

1. Scan one configured NAS folder and publish the table of contents to the database.
2. Create, change, rename, and delete test files, then confirm watcher events update the published table of contents.
3. Run a periodic reconciliation scan and confirm it restores any deliberately missed inventory change.
4. Keep the NAS Agent connected through the coordination service.
5. Confirm the local agent UI shows status, queue activity, and live logs.
6. Request a thumbnail and confirm it completes while a large transfer is running.
7. Request one file from the React web page and verify that the NAS Agent queues a delivery job.
8. Have the transfer worker upload it to S3.
9. Show the completed request, S3 object location, and correlated diagnostic logs in the web page.
10. Reset the thumbnail and web-app caches, then confirm their next use rebuilds correct data.

Direct browser streaming, incremental filesystem updates, multi-file requests, retries, persistent queues, cleanup policies, and security are deliberately deferred until this milestone is dependable.
