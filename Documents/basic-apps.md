# Basic Apps: Connection Proof

## Goal

Build the smallest two applications that prove a NAS-local .NET application can establish and maintain an outbound persistent connection to a web application over the internet.

At this stage, do **not** implement folder scans, filesystem watching, a database, jobs, thumbnails, file requests, S3, file transfer, caching, or security. The only useful outcome is a visible, well-logged connected/disconnected state at both ends.

## Repository boundary

The two applications are maintained in separate repositories:

| Repository | Location | Contains |
| --- | --- | --- |
| Web application | `D:\Libraries\Work\Dev\Web Development\file-sync` | ASP.NET Core web backend, SignalR hub, React frontend, and web documentation. |
| NAS connector | `D:\Libraries\Work\Dev\Web Development\file-sync-connector` | The local .NET NAS application, its local dashboard, configuration, and connector tests. |

The NAS connector must not reference the web application's project files. The two repositories communicate only through the documented SignalR/HTTP message contract. During this initial phase, that contract is kept as small and manually mirrored data types in each repository; contract packaging or generated clients can be considered later.

## The two applications

### 1. Local NAS App

A .NET Worker Service runs locally on the NAS or on a development machine acting as the NAS.

It must:

1. Start and write startup information to the console.
2. Read a configured `StorageNodeId` and web-app hub URL.
3. Initiate an outbound SignalR/WebSocket connection to the web app.
4. Identify itself to the web app immediately after connecting.
5. Remain connected while healthy.
6. Detect a lost connection, log it, and repeatedly reconnect with a short retry delay.
7. Show its current connection state and recent logs in a minimal local UI.

The local app always initiates the connection. The web app never makes an inbound connection to the NAS.

### 2. Web App

The web app has two parts:

- An ASP.NET Core backend that hosts a SignalR hub and waits for NAS-local connection requests.
- A minimal React frontend that shows whether a local app is connected.

It must:

1. Start and write startup information to its server console.
2. Host an `AgentHub` endpoint, for example `/hubs/agent`.
3. Accept connections initiated by local NAS Apps.
4. Receive each local app's `StorageNodeId` after connection.
5. Keep an in-memory list of currently connected local apps.
6. Mark an app disconnected when its SignalR connection closes.
7. Expose the current connection state to the React frontend.
8. Show connection/disconnection events in both the backend console and the React diagnostics screen.

The web app does not need a database for this proof. Its connection list is intentionally in memory and will be empty after a backend restart.

## Connection flow

```text
Local NAS App                         Web App Backend
-------------                         ---------------
Start
  |
  |--- connect to /hubs/agent -------> Hub accepts connection
  |                                    |
  |--- RegisterAgent(StorageNodeId) -> Record connected node
  |                                    |
  |<-- Connected acknowledgement -----|
  |
  |     connection stays open          |
  |                                    |
  X--- network/app interruption -----> Hub marks node disconnected
  |
  |--- retry connection -------------> Hub records node connected again
```

## Minimal message contract

Use a tiny, explicit contract for this proof.

### Local app to hub

`RegisterAgent`

```json
{
  "storageNodeId": "nas-dev-01",
  "agentName": "Development NAS Agent"
}
```

### Hub response to local app

`AgentRegistered`

```json
{
  "storageNodeId": "nas-dev-01",
  "connectionId": "server-assigned-connection-id",
  "connectedUtc": "2026-08-15T12:00:00Z"
}
```

No other commands or messages are necessary yet. A periodic SignalR keep-alive is sufficient for the first proof; do not add a custom heartbeat until it is shown to be needed.

## Minimal project structure

```text
D:\Libraries\Work\Dev\Web Development\
  file-sync/                         # web application repository
    Documents/
      architecture.md
      basic-apps.md
    src/
      FileSync.Web/
        Program.cs
        Hubs/
          AgentHub.cs
        Services/
          ConnectedAgentRegistry.cs
        Controllers/
          AgentsController.cs
        ClientApp/                   # minimal React app
          src/
            App.tsx
            ConnectionStatus.tsx
            DiagnosticsLog.tsx
  file-sync-connector/               # NAS connector repository
    src/
      FileSync.NasAgent/
        Program.cs
        appsettings.json
        Services/
          AgentConnectionService.cs
          AgentStatusService.cs
          LocalDashboardService.cs
        Pages/                       # minimal local status/log page
```

Both structures are intentionally smaller than the eventual architecture. Add persistence, jobs, and file-related features only after this connection proof works.

## Local NAS App function flow

`Program.cs` configures console logging, registers the three services, and starts the worker host. It must not contain connection-loop logic.

`AgentConnectionService` owns the connection lifecycle:

1. Read current configuration.
2. Set status to `Connecting` and log the attempt.
3. Create/start the SignalR connection.
4. Call `RegisterAgent`.
5. Set status to `Connected` when the hub acknowledges registration.
6. Wait until the connection closes or the service stops.
7. Set status to `Disconnected`, log the reason, wait the configured retry delay, and repeat from step 2.

`AgentStatusService` stores the current state, last connection time, last disconnect reason, and a bounded in-memory list of recent structured log entries.

`LocalDashboardService` hosts a local page, for example at `http://localhost:5080`, that displays the state and recent logs. Its only interactive control in this phase is **Reconnect now**, which tells `AgentConnectionService` to restart its current connection attempt.

## Web App function flow

`Program.cs` configures console logging, SignalR, `ConnectedAgentRegistry`, API routes, and the React static app. It must not contain connection bookkeeping.

`AgentHub` owns hub lifecycle events:

1. When a connection arrives, write a console log entry.
2. When the client calls `RegisterAgent`, create or update its record in `ConnectedAgentRegistry` and log the connected state.
3. Send `AgentRegistered` to that caller.
4. When the connection closes, remove or mark the associated record disconnected and log the reason.

`ConnectedAgentRegistry` is the only component allowed to mutate the in-memory connection list. It provides read-only snapshots to the API and React status updates.

`AgentsController` exposes a simple `GET /api/agents` endpoint returning the current connection list. The React frontend polls this endpoint initially; live browser updates can be added after the basic connection has proven stable.

## Required console logs

Log only meaningful events, using UTC timestamps and clear component names.

Local NAS App:

- App starting/stopping.
- Connection attempt number and hub URL.
- Successful hub connection and agent registration.
- Connection closure reason.
- Reconnect delay and next attempt.
- Manual **Reconnect now** action.

Web App backend:

- Backend starting/stopping.
- Incoming hub connection.
- `RegisterAgent` received, including `StorageNodeId`.
- Agent registered/updated.
- Agent disconnected and reason.

React app:

- Status-list load success/failure.
- Any frontend error visible to the user and logged to the browser console.

## Manual proof checklist

1. Start the web backend and React app; the status screen says no agents are connected.
2. Start the local NAS App; its console and local dashboard show `Connecting`, then `Connected`.
3. Confirm the web backend logs the registration and the React screen shows `nas-dev-01` as connected.
4. Stop the local app; confirm the backend and React screen show it as disconnected.
5. Restart the local app; confirm the web app shows it connected again.
6. While the local app runs, stop and restart the web backend; confirm the local app logs the disconnect and reconnects automatically.
7. Use **Reconnect now** in the local dashboard; confirm the connection is re-established and both applications log the transition.

When all seven checks work reliably, the next feature is the initial folder scan and publication of the table of contents.

## Initial inventory slice

After the connection proof, the basic applications gain one narrowly scoped inventory capability:

1. The NAS connector scans its configured `Inventory:TargetFolder` once at startup.
2. It creates a complete snapshot using relative paths, entry names, directory/file type, file sizes, and last-modified UTC times.
3. It waits for a registered hub connection, then calls `PublishInventorySnapshot` through that connection.
4. The web backend replaces the current inventory for that `StorageNodeId` in its web database.
5. The backend returns an acknowledgement containing the saved entry count.
6. `GET /api/files?storageNodeId=<node-id>` returns the published table of contents.

The initial development database is SQLite, stored with the web backend. It is only a convenient local web-database implementation for proving the scan flow; the connection and inventory contracts are kept separate from the provider so it can be replaced later.

The NAS connector's safe development default is its `SampleFiles` folder. Change `Inventory:TargetFolder` to the real NAS folder only when ready. This slice intentionally performs one full scan and full snapshot replacement; periodic scans and Windows filesystem events are the next inventory feature.

### Local connector setup screen

The local connector dashboard includes a setup form for the Coordinator hub URL and target folder. It validates that the URL is an absolute HTTP/HTTPS URL and that the target folder exists before allowing the update.

**Save and apply** writes these two values to `appsettings.Local.json` beside the connector application. This local override file is ignored by source control. Saving applies the values immediately: it closes the current connection so the agent reconnects to the new URL, then queues a fresh inventory scan using the new target folder.

The form uses direct path entry rather than a native folder picker because it is served as a local browser page. The resolved absolute path is shown before the user saves it.

### Development inventory reset

`POST /api/development/reset-database` explicitly clears the current development inventory. It exists so cached development data cannot obscure a changed implementation. Each use is written to backend console and diagnostics logs.
