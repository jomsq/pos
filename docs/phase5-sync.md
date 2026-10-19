# Phase 5: offline selling and the sync protocol

Follows the conventions in the Phase 1–4 API docs. Contracts are in `src/Contracts/Sync/SyncDtos.cs` plus additive fields on `CreateSaleRequest`, `OpenShiftRequest`, `CloseShiftRequest`, `DiscountRequest`, `VoidedLineRequest` and `TerminalDto`.

## The model
The **Windows desktop counter is local-first**. Every sale, hold, void and shift op is written to a local SQLite store, assigned its final numbers there, printed from that local data at once, and drained to the server in the background. "Online" just means the queue drains immediately. The **web host is unchanged**: always online, server-allocated numbers.

A terminal is **offline-capable** when `Terminal.OwnsSequence` is true. Such a terminal is the authority for its own gap-free SI, shift and (later) refund numbers. The server records what the terminal reports and validates contiguity. A terminal with `OwnsSequence = false` keeps the current server-allocated path exactly (`UPDATE terminals SET si_counter+1 … RETURNING`).

The dev seed keeps **T-01 server-allocated** (the web app and the existing e2e are untouched) and adds **T-02 as offline-capable** with a fixed dev terminal key for desktop and sync testing.

## Numbering rules (owned-sequence terminals)
- The terminal seeds its local SI counter from the server's current `si_counter` for that terminal the first time it registers/syncs, then owns it.
- Each sale carries `SiNumber` (and `ShiftNumber`, `ClientCreatedAt`). The terminal increments its local counter once per completed sale, gap-free, before printing.
- Shift numbers work the same way (`OpenShiftRequest.Number`, `ClientOpenedAt`).
- The server, on receiving an owned-sequence sale:
  - **Duplicate `Id`** → idempotent: return the stored receipt (`AlreadyApplied`).
  - **`SiNumber` already used by that terminal for a different `Id`** → `Rejected` ("SI number already used").
  - **`SiNumber` not equal to the terminal's recorded max + 1** (a gap, or out of order) → `Rejected` ("SI number out of sequence; expected N"). The terminal must not skip numbers.
  - Otherwise record it with the client's number and time, and advance the server's `si_counter` high-water mark.
- A `Rejected` op never retries; it is surfaced to the owner.

## Catalog snapshot
`GET /api/sync/catalog?since={version}` → `CatalogSnapshotDto`. Needs the terminal key (anonymous) or a counter token.
- `since` omitted or 0 → a full snapshot (`Full = true`).
- `since` set → a delta: products changed since that version, plus `RemovedProductIds` for ones deactivated. When a delta would be as large as a full snapshot, the server may return `Full = true` instead.
- `Version` is a monotonic store-wide counter bumped whenever a product, customer, setting, permission or terminal changes. The client stores it and passes it back next time.
- `Approvers` holds the PIN hashes of manager and owner users, so the terminal can verify an approval PIN offline. The hash is from the server's Identity hasher. It is sensitive: it only goes to a registered offline terminal over TLS, and the local store lives in the app's private data. (Hardening — an encrypted local store — is a follow-up noted below.)

## Batch sync
`POST /api/sync/operations` with `SyncBatchRequest` → `SyncBatchResultDto`. Needs an owned-sequence terminal (key or token).
- Operations are applied **in `Seq` order**, each idempotent on its `ClientId`, reusing `SaleService`, `ShiftService` and `HeldSaleService`.
- Because a terminal's queue is drained in order, a `CloseShift` op always arrives after the sales of that shift, so the Phase 3 close invariant (no in-flight sales after close) holds.
- Each op returns `Accepted`, `AlreadyApplied` or `Rejected(message)`, plus the final `SiNo` for a sale. The client marks Accepted/AlreadyApplied ops done and stops sending them; it surfaces Rejected ops and does not retry them.
- The whole batch is **not** one transaction: each op commits on its own so one bad op doesn't block the rest, and a partial batch is safe to resend (idempotent).

## Offline approvals
Offline, a manager PIN is verified locally against the cached hash. The captured approval travels as an id, not a token:
- `DiscountRequest.OfflineApproverId`, `VoidedLineRequest.OfflineApproverId`, `CloseShiftRequest.OfflineApproverId`.
- When the terminal owns its sequence and an `OfflineApproverId` is present, the server trusts it: it checks the user is an active manager/owner, records an `ApprovalEvent` marked offline (no live token consumed), and links it. A live `ApprovalToken` is still accepted for online sales.
- The server still enforces the permission matrix (the role must be allowed to approve), so an offline approval can't grant something the role can't do.

## Conflict policy
- An **offline sale is authoritative for the price the customer paid.** The terminal computed the line prices and totals with `src/Pricing` from its cached rates, and the server records them. For an owned-sequence sale the server still recomputes and logs any mismatch over ₱0.01 for the owner to review, but it does **not** reject the sale (the customer already has the receipt).
- **Catalog price changes** are pulled on the next snapshot. The engine diffs the old and new prices and raises `PriceChangeDto` entries. The counter shows "N prices changed while this counter was offline — sales made offline keep the price the customer paid; new sales use the updated prices" with "print new shelf labels" (from `States.dc.html`). Only new sales use the new prices.

## Shift close while sales are pending
A shift can be closed offline (it is just another queued op). The counter must not let the user **clear the app's data** while ops are pending, and shows "N sales waiting to sync" until the queue drains. The X/Z readings for a shift are correct once its ops have synced.

## What stays online-only
Refunds, e-services, reports, Z-readings and the whole back office need the server. Offline, the counter disables them with a clear message. They are not queued.

## Follow-ups (not in this phase)
- Encrypt the local store (SQLCipher) so cached PIN hashes are protected at rest.
- Offline refunds and e-services.
- A real code-signing certificate for the MSIX.
