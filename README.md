# File Sync Web App

The backend and browser application that accepts NAS connector connections and displays their status.

## Current scope

The basic web backend hosts the SignalR hub at `http://localhost:5000/hubs/agent`. It keeps connected NAS Agents in memory and exposes them through `GET /api/agents`.

The first inventory slice persists complete scan snapshots to the local development SQLite database and exposes them through `GET /api/files?storageNodeId=<node-id>`. Clear development inventory with `POST /api/development/reset-database`.

The React frontend is in `src/FileSync.Web/ClientApp` and displays connected agents plus backend diagnostics.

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
