# File Sync Web App

The backend and browser application that accepts NAS connector connections and displays their status.

## API documentation

- [File Sync Coordinator API specs](<Documents/File Manager API specs.md>) documents the browser file-manager API, Coordinator startup requirements, SignalR connector protocol, and operational endpoints.
- [Local Connector API specs](<Documents/Local Connector API specs.md>) documents the sibling NAS connector's loopback dashboard, setup/configuration API, local status models, and outbound Coordinator connection.

## Current scope

The basic web backend hosts the SignalR hub at `http://localhost:5000/hubs/agent`. It keeps connected NAS Agents in memory and exposes them through `GET /api/agents`.

Set `NAS_EXPLORER_CONNECTOR_KEY` in the backend `.env` to a long, static secret. The connector must use the same value when it registers a new SignalR connection; it is not sent with later hub calls.

Set `FIREBASE_PROJECT_ID` to the Firebase project used by Adimari. Every `/api/*` endpoint requires a valid Firebase ID token; the NAS connector hub at `/hubs/agent` remains authenticated only by its existing connector registration key. `FILE_SYNC_ALLOWED_ORIGINS` is a comma-separated allow-list for browsers that call the API from another origin. A reverse proxy may instead serve File Sync under the same Adimari origin.

For a Windows deployment package, run:

```powershell
& .\scripts\Publish-FileSyncWeb.ps1
```

The versioned output in `artifacts\FileSync.Web-<timestamp>` is self-contained and includes `release-manifest.json`. It deliberately excludes `appsettings.Local.json`; copy the included `appsettings.Local.example.json` to that filename on the target host and fill its S3 settings. The `null` S3 values intentionally allow matching `NAS_EXPLORER_*` environment values to be used instead. Keep `FIREBASE_PROJECT_ID` and `NAS_EXPLORER_CONNECTOR_KEY` as host environment variables.

To enable public links from the explorer, set `NAS_EXPLORER_SHARE_API_BASE_URL` to the share-service backend origin (for local development, `http://localhost:5001`).

The inventory slice persists bounded full-scan batches and incremental watcher changes to the local development SQLite database. A scan is reconciled only after the connector explicitly completes it, so an interrupted scan never hides unseen files. Read the current table of contents through `GET /api/files?storageNodeId=<node-id>`. Clear development inventory with `POST /api/development/reset-database`. The catalog-paging schema now uses EF migrations; after updating from the earlier development schema, call `POST /api/development/reset-database?rebuildSchema=true` once, then reseed or let the connector publish a fresh inventory.

## Folder paging API

`GET /api/folders` returns only direct children of one folder. It accepts `storageNodeId`, optional `parentPath` (the root is an empty string), optional opaque `cursor`, and `pageSize` from 1 to 500 (default 100). Results are folders first, then a stable normalized name key and relative path. The response includes `entries`, `hasMore`, and `nextCursor`; pass that cursor unchanged to load the next page.

```text
GET /api/folders?storageNodeId=seed-catalog&parentPath=Catalog-0000/Section-00/Batch-000000&pageSize=100
```

The React browser uses this endpoint for the selected folder and exposes **Load more** when a cursor is available. `GET /api/storage-nodes` lists persisted catalog nodes so a synthetic fixture can be browsed without a connected NAS Agent. `GET /api/files` remains only for the baseline comparison and will be removed later.

## Large-catalog development fixture

Seed a deterministic, synthetic catalog directly into SQLite without creating files on a NAS or using SignalR. The endpoint is available only when ASP.NET Core runs in the `Development` environment. It inserts in batches of 1,000 and generates a three-level hierarchy (`Catalog` / `Section` / `Batch`) so root and deep-folder queries can be measured later. A 100,000-file seed produces about 100 top-level catalogs and 400 leaf batches, each containing up to 250 files.

```powershell
$seed = @{
  storageNodeId = 'seed-catalog'
  fileCount = 100000
  filesPerLeafFolder = 250
  replaceExisting = $true
} | ConvertTo-Json

Invoke-RestMethod -Method Post `
  -Uri 'http://localhost:5000/api/development/seed-catalog' `
  -ContentType 'application/json' `
  -Body $seed
```

`fileCount` may be between 1 and 1,000,000. A second request for the same node is rejected unless `replaceExisting` is explicitly `true`; replacement also clears that node's development download requests. Use `POST /api/development/reset-database` to clear all development inventory and requests.

The React frontend is in `src/FileSync.Web/ClientApp`. It displays connected agents, backend diagnostics, a simple folder browser, **Upload files to this folder**, and **Download** actions. Upload accepts multiple selected files, including gallery photos and videos on phones. Each browser file is uploaded to a temporary private S3 object; the connected NAS agent downloads that object, verifies its byte count, saves it to the currently open folder, and the Coordinator immediately updates the file table. Existing NAS files are never overwritten: duplicate names receive a numeric suffix. Download creates a persisted request, and the connector uploads the file to S3. The request list shows `Uploading`, `Ready`, or `Failed`, along with the final object key or configured public URL.

The diagnostics UI footer identifies its compiled build with a build ID and UTC
timestamp. Release automation can set `FILE_SYNC_BUILD_ID` (or
`FILE_SYNC_BUILD_VERSION`) and `FILE_SYNC_BUILD_TIMESTAMP_UTC`; otherwise the
Vite build uses the package version, current Git revision, and build time.

## S3 reuse and browser download

The **Download** action compares the current inventory file size and last-modified timestamp with a previously completed S3 delivery. A matching object is downloaded immediately; a changed or never-uploaded file is uploaded first, then downloaded when the connector reports completion. The web backend streams the completed object from S3 as an attachment, so the browser does not receive or open a public S3 URL.

## Coordinated transfer reset

The web app's **Clear queue and request history** control works for the selected connected NAS node. It asks the connector to cancel its active upload and remove pending local jobs, then removes that node's persisted request records. It deliberately does not delete an S3 object that was already uploaded.

## Run the backend

```powershell
dotnet run --project .\src\FileSync.Web
```

## Run the React frontend

```powershell
Set-Location .\src\FileSync.Web\ClientApp
npm install
npm run dev
```

## Start all development applications

From the web repository root, the launcher starts the backend, React development server, and sibling NAS connector repository. It uses their usual ports (`5000`, `5173`, and `5080`), skips a process when its port is already in use, and writes console output to `scripts/.logs`.

```powershell
Set-Location 'D:\Libraries\Work\Dev\Web Development\file-sync'
& '.\scripts\Start-FileSyncDevelopment.ps1'
```

Add `-OpenBrowser` to open the React frontend after launching:

```powershell
& '.\scripts\Start-FileSyncDevelopment.ps1' -OpenBrowser
```

Stop the three development services with the matching script:

```powershell
& '.\scripts\Stop-FileSyncDevelopment.ps1'
```

It only stops listeners on the normal File Sync ports when their process command line looks like the expected backend, Vite frontend, or NAS connector. Use `-WhatIf` to preview the result. `-Force` overrides that command-line check and should only be used after you have confirmed the process ID.

## Start Adimari and File Sync together

When `adimari-project` and `file-sync-connector` are sibling folders of this repository, start the full local environment with:

```powershell
& '.\scripts\Start-AdimariFileSyncDevelopment.ps1'
```

It starts Adimari on ports `5001` (backend) and `5173` (frontend), File Sync on ports `5000` (API) and `5174` (diagnostics), and the NAS connector dashboard on `5080`. The Adimari frontend proxies `/file-sync-api/*` to the File Sync API during development. Stop only these combined services with:

```powershell
& '.\scripts\Stop-AdimariFileSyncDevelopment.ps1'
```

Both scripts protect unexpected listeners by checking their command line first; use `-WhatIf` on the stop script to preview its action.
