# File Sync Web App

The backend and browser application that accepts NAS connector connections and displays their status.

## Current scope

The basic web backend hosts the SignalR hub at `http://localhost:5000/hubs/agent`. It keeps connected NAS Agents in memory and exposes them through `GET /api/agents`.

The inventory slice persists complete scan snapshots and incremental watcher changes to the local development SQLite database. Read the current table of contents through `GET /api/files?storageNodeId=<node-id>`. Clear development inventory with `POST /api/development/reset-database`.

The React frontend is in `src/FileSync.Web/ClientApp`. It displays connected agents, backend diagnostics, a simple folder browser, and **Download** actions. Download creates a persisted request, and the connector uploads the file to S3. The request list shows `Uploading`, `Ready`, or `Failed`, along with the final object key or configured public URL.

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
