# Large-Catalog Readiness Plan

## Purpose

Prepare the current File Sync application to browse and maintain a NAS catalog that may contain up to one million files and folders.

This is a scale-readiness plan, not a security project. Authentication, authorization, encryption hardening, and rate limiting remain deliberately outside this work. The existing SignalR connection, inventory watching, S3 delivery, cache reuse, cancellation, and concurrent uploads must continue to work while the catalog changes are introduced.

## Current baseline

The current implementation is intentionally simple:

- The web backend stores the current inventory in SQLite, in the `Files` table.
- A full scan sends one complete snapshot and replaces all rows for a storage node in one transaction.
- Watcher events upsert, delete, or rename individual rows after the scan.
- `GET /api/files` returns every current entry for a node.
- React downloads that complete list and refreshes it every two seconds, then calculates folder children in the browser.

This is appropriate for the current small catalog, but it does not scale to a million entries. The database can hold that number of rows; the full-snapshot message, Entity Framework tracking, all-row replacement, full JSON response, browser memory use, and repeated polling are the limiting parts.

## Desired outcome

For a large catalog, the system should have these properties:

1. Opening a folder reads only that folder's direct children, in pages.
2. A web request never serializes or sends an entire storage node's catalog to the browser.
3. A full NAS scan is processed in bounded batches rather than held as one large message or one large in-memory object graph.
4. A failed or interrupted scan does not mark otherwise valid files as missing.
5. Watcher updates and completed scans converge on the same current table of contents.
6. Memory use is proportional to a page or scan batch, not to the complete catalog.
7. Existing file requests and S3 cache-version checks continue to resolve files by `StorageNodeId` and `RelativePath`.

The first target is one web-backend instance and one active NAS connector. A later database-provider change can support multiple backend instances if measurements show that it is needed.

## Boundaries and non-goals

This plan does not add:

- Thumbnail generation or the future Interactive job lane.
- Direct NAS-to-browser streaming.
- Multi-file download bundles.
- Full-text search across every file name in the first slice.
- S3-object lifecycle cleanup.
- Security features.

Those features can build on the scalable catalog read/write paths later.

## Target catalog model

The existing `Files` records remain the source of the user-visible table of contents. The model should be extended rather than replaced with a second unrelated catalog.

Required additions:

| Field / index | Purpose |
| --- | --- |
| `ParentRelativePath` | Lets the backend select only direct children of a folder. The root folder is an empty string. |
| `NameSortKey` | A stable normalized sort value for cursor paging, independent of the database's default text collation. |
| `LastSeenScanId` (or generation) | Marks records observed by one successful full scan without deleting or recreating the entire node. |
| Browse index | `(StorageNodeId, Exists, ParentRelativePath, IsDirectory, NameSortKey, RelativePath)` supports a paged folder listing. |
| Existing unique index | Keep `(StorageNodeId, RelativePath)` as the identity of a current source path. |

`RelativePath` remains the value exchanged with the NAS connector and used for S3 keys. The application must not publish an absolute NAS path.

## Target read API

Replace the whole-node catalog endpoint with a folder-listing endpoint. Breaking the old API is acceptable once the React client is changed in the same slice.

Example shape:

```text
GET /api/folders?storageNodeId=nas-dev-01&parentPath=Projects&cursor=...&pageSize=100
```

The response should include:

- The requested storage node and parent path.
- Up to the capped page size of direct children only.
- A stable `nextCursor` when more entries are available.
- `hasMore` and the current folder's basic metadata where useful.

The ordering must be deterministic. A suitable initial order is folders first, then `NameSortKey`, then `RelativePath` as a tie-breaker. The cursor represents that ordering tuple, not an offset. Cursor paging avoids the increasing cost and skipped/duplicated rows that offset paging can produce while a folder changes.

The backend must reject unreasonably large page sizes. The initial implementation can use a default of 100 items and a modest maximum such as 500; exact values should be measured with the real browser and NAS data.

## Target React behavior

The React file browser should hold only the current folder page(s), breadcrumbs, and explicit user navigation state.

1. Opening a folder calls the folder-listing endpoint for that parent path.
2. **Load more** obtains the next cursor page only when the user requests it.
3. Refreshing updates the currently open folder, not the entire storage node.
4. A node or folder change clears only the affected loaded page cache.
5. The browser keeps the existing Download and cache-status controls for each loaded file.

The diagnostics and delivery-request refreshes can remain independent of catalog paging.

## Target inventory publication protocol

The current one-message `PublishInventorySnapshot` flow cannot carry a million rows reliably. Replace it with an explicit scan session protocol:

1. The connector starts a scan and receives a `ScanId` / generation value from the backend.
2. The connector enumerates the NAS folder and publishes bounded batches, for example 500 to 1,000 entries at a time.
3. The backend validates and upserts each batch. It sets `Exists = true` and `LastSeenScanId` for every observed entry.
4. The connector sends `CompleteInventoryScan` only after all batches are acknowledged.
5. In one final database operation, the backend marks entries not seen in that completed scan as `Exists = false`.

If the connector disconnects, cancels, or fails before completion, the backend must abandon that scan session without marking unseen files as deleted.

The connector should stream enumeration into batches. It must not first build a `List` containing every catalog entry. The inventory lane remains serialized so the scan, periodic reconciliation, and watcher updates keep a clear order.

Watcher operations remain the fast path. The scan/session design must explicitly test watcher events occurring around scan start and completion so a final scan operation never overwrites a newer change.

## Database write strategy

For large batches, avoid loading every existing row into an Entity Framework change tracker.

The implementation slice should:

- Use batched inserts/upserts with bounded transaction sizes.
- Use set-based updates for final scan reconciliation.
- Add schema changes through an explicit migration path rather than relying only on `EnsureCreated`.
- Preserve a development reset/rebuild command for stale databases after a contract change.

SQLite remains acceptable for the first benchmark on one backend process, with WAL and busy-timeout behavior evaluated during testing. If a single writer becomes the measured bottleneck, move the same schema and query contract to PostgreSQL before adding more catalog features. The REST and SignalR contracts should not expose SQLite-specific behavior.

## Delivery and cache compatibility

No file-delivery contract should change solely because catalog paging changes.

- A delivery request continues to identify a file with `StorageNodeId` and `RelativePath`.
- The source-version cache check continues to compare relative path, S3 key, size, and last-modified time.
- A folder listing should calculate `isCached` only for the page returned, using a database-side query rather than per-item API calls.
- Concurrent transfer workers remain separate from inventory scan processing.

## Implementation slices

### Slice 1 - Baseline measurements and fixture

Create a repeatable development fixture that can populate a large catalog without creating one million real files first. Record:

- Database file size and query time for a root folder and a deep folder.
- JSON response size and browser render time for representative page sizes.
- Full scan, batch-write, and watcher-update throughput.
- SQLite write contention while two uploads publish progress.

This establishes a comparison point before changing behavior.

### Slice 2 - Schema and paged read path

Add `ParentRelativePath`, `NameSortKey`, scan-generation data, and browse indexes. Backfill/rebuild the development catalog through an explicit reset command. Implement the new paged folder endpoint and test it against a seeded large catalog.

At the end of this slice, the old whole-node API can be removed if all callers have moved.

### Slice 3 - React folder paging

Replace the current full-catalog polling with folder-scoped loading, cursor paging, and **Load more**. Keep downloads, cache indicators, connection status, request history, and diagnostics functional.

At the end of this slice, a browser must not retain unrelated folders in memory merely because they belong to the same NAS node.

### Slice 4 - Batched scan publication

Replace complete snapshot publication with scan start, batch, and completion messages. Update the connector scanner to enumerate and publish bounded batches. Update the backend to upsert batches and perform final generation reconciliation only after a successful completion message.

At the end of this slice, an interrupted scan leaves the prior published inventory safe, and a successful scan does not require loading or replacing the whole table at once.

### Slice 5 - Load, recovery, and regression testing

Exercise large seeded catalogs and real NAS folders where practical. Test:

- Connector restart during a scan.
- Backend restart during batch publication.
- Watcher create/change/delete/rename activity during a scan.
- Two active S3 uploads while scan batches are being written.
- Paging a folder while a child is renamed or deleted.
- Database reset/rebuild after a schema change.

Use the results to decide whether SQLite remains sufficient for the intended deployment or whether the next slice is a PostgreSQL migration.

## Acceptance checks

The scale-readiness work is complete only when all of the following are true:

- The normal browser path never asks for an entire node's catalog.
- The connector never holds a complete large scan in memory before publication.
- All catalog list APIs have a bounded result size.
- An incomplete scan cannot incorrectly hide files.
- Folder browsing, watcher updates, downloads, cancellation, cache reuse, and transfer progress still work together.
- A documented fixture and repeatable benchmark demonstrate behavior at the chosen large-catalog size.

## Recommended next implementation step

Start with **Slice 2: schema and paged read path**. It removes the largest user-facing bottleneck without touching the reliable current scanner or S3 delivery flow. Once the web app can browse paged folders, implement batched scan publication in Slice 4.
