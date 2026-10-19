# Phase 2 API: inventory, suppliers + POs, labels

This follows the conventions in [phase1-api.md](phase1-api.md). The DTOs are in `src/Contracts/Inventory` and `src/Contracts/Catalog`. The math is in `src/Pricing`:

| Function | Used for |
|---|---|
| `CostMath` | Weighted average cost and stock value |
| `LotAllocator` | First-expiry-first-out lot deduction |
| `ReorderMath` | PO suggestions |
| `StockCountMath` | Count variance when sales happen during the count |
| `Ean13.Encode` | Label bars |

**Permissions:**
- `ManageStock` covers stock-in, adjustments, counts, lots and POs.
- `EditProducts` covers labels and bulk category changes.
- The Settings matrix defaults are Owner and Manager Allowed, Cashier Denied.

**Number formats:**

| Document | Format |
|---|---|
| Purchase order | `PO-0233` |
| Stock receipt | `RCV-0001` |
| Adjustment | `ADJ-0087` |
| Stock count | integer `#12` |

Numbers are allocated from a `document_sequences` row with `UPDATE … RETURNING` inside the transaction.

**Movement `RefNo` examples:**
- `SI 00000418` for a sale
- `PO-0229` for a receipt against a PO, or `RCV-0004` when there is no PO
- `ADJ-0087 found` (the reason in lower-case words)
- `COUNT #12`
- `OPENING`

## Suppliers
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/suppliers?includeInactive= | → SupplierDto[] | Sorted by name; includes OpenPoCount (Draft, Sent and PartlyReceived) |
| GET | /api/suppliers/{id} | → SupplierDto | |
| POST | /api/suppliers | SaveSupplierRequest → 201 SupplierDto | 409 if the name is already used |
| PUT | /api/suppliers/{id} | SaveSupplierRequest → SupplierDto | |

## Purchase orders
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/purchase-orders/summary | → PurchasingSummaryDto | On-order value is the sum over open POs of (ordered − received) × cost |
| GET | /api/purchase-orders?status=&supplierId=&page=&pageSize= | → PagedResult<PurchaseOrderListItemDto> | Newest first |
| GET | /api/purchase-orders/{id} | → PurchaseOrderDto | Lines include the current StockOnHand and ReorderLevel |
| GET | /api/purchase-orders/suggestions?supplierId= | → PoSuggestionDto[] | Products with PreferredSupplierId = the supplier and stock below ReorderLevel. Uses the largest unit (the base unit when there is none). Qty comes from `ReorderMath.SuggestPurchaseUnits`. CostPerUnit = CostPrice × QtyInBase |
| POST | /api/purchase-orders | SavePurchaseOrderRequest → 201 PurchaseOrderDto | Status Draft. UnitName must be the base unit or one of the product's units |
| PUT | /api/purchase-orders/{id} | SavePurchaseOrderRequest → PurchaseOrderDto | Draft only (otherwise 409) |
| POST | /api/purchase-orders/{id}/send | SendPurchaseOrderRequest → PurchaseOrderDto | Draft → Sent, sets SentAt. When Email is true and the supplier has an email address, one PO email is queued (sent in the background with Mailtrap; failures are logged and don't fail the request). 409 if the PO isn't Draft or has no lines. Sending a PO that is already Sent with Email = true resends the email |
| POST | /api/purchase-orders/{id}/cancel | → PurchaseOrderDto | Draft or Sent only |

## Stock receipts (Inventory › Stock in)
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/stock-receipts?status=&page=&pageSize= | → PagedResult<StockReceiptDto> | Newest first (the Lines list may be empty here) |
| GET | /api/stock-receipts/{id} | → StockReceiptDto | |
| POST | /api/stock-receipts | SaveStockReceiptRequest → 201 StockReceiptDto | Post = true posts it straight away |
| PUT | /api/stock-receipts/{id} | SaveStockReceiptRequest → StockReceiptDto | Draft only |
| POST | /api/stock-receipts/{id}/post | → StockReceiptDto | Draft only |

Posting a receipt, in one transaction, per line with ReceivedQty > 0:
1. Base qty = ReceivedQty × QtyInBase.
2. `CostPrice = CostMath.WeightedAverage(onHand, CostPrice, baseQty, CostPerUnit / QtyInBase)`.
3. StockOnHand += base qty, and a StockIn movement is written.
4. If the product has TrackExpiry, a Lot is created (ExpiryDate is required for those products; 400 if it's missing).
5. If the line is linked to a PO line, the PO line's ReceivedQty += ReceivedQty.

After the lines, the PO status becomes Received when every line is fully received, otherwise PartlyReceived. Lines received at 0 keep the PO open.

## Adjustments
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/stock-adjustments?productId=&page=&pageSize= | → PagedResult<StockAdjustmentDto> | Newest first |
| POST | /api/stock-adjustments | CreateAdjustmentRequest → 201 StockAdjustmentDto | See the rules below |

Adjustment rules:
- Damaged, Expired and LostStolen need Qty < 0. FoundCorrection may be either sign. Qty 0 returns 400.
- ValueAtCost = |Qty| × CostPrice.
- Cashier, or any role whose ManageStock permission is Pin: an ApprovalToken for action `StockAdjustment` is needed (403 without it).
- Manager or Owner with Allowed permission: no token, and ApprovedBy is the creator.
- Negative quantities are taken from LotId when it's given. Otherwise they come from lots first-expiry-first-out:
  - Reason Expired takes expired lots first.
  - Damaged, LostStolen and FoundCorrection use lots that haven't expired first, the same as sales (see Sales below).
- Positive quantities don't create lots.
- The movement type is Adjust.

## Stock counts
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/stock-counts?status= | → StockCountListItemDto[] | |
| GET | /api/stock-counts/{id} | → StockCountDto | Lines sorted by product name. ExpectedAtCount and Variance are calculated live for lines that have been counted |
| POST | /api/stock-counts | StartStockCountRequest → 201 StockCountDto | Snapshots SystemQtyAtStart and StartedAt. At most one InProgress count per product; overlapping products return 409 |
| PUT | /api/stock-counts/{id}/lines/{productId} | RecordCountRequest → StockCountLineDto | Sets CountedQty and CountedAt = now. Recounting overwrites both. 404 if the product isn't in the count |
| POST | /api/stock-counts/{id}/post | → StockCountDto | See below |
| POST | /api/stock-counts/{id}/cancel | → StockCountDto | |

Posting a count: for each counted line, variance = `StockCountMath.Variance(SystemQtyAtStart, Σ(in−out) of the product's movements with StartedAt < CreatedAt ≤ CountedAt, CountedQty)`. Each non-zero variance writes a CountVariance movement and adjusts StockOnHand. A negative variance is also taken from lots first-expiry-first-out. Lines that were never counted are skipped.

## Movements, lots, summary
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/stock-movements?productId=&type=&from=&to=&page=&pageSize= | → PagedResult<StockMovementDto> | Newest first; ByName is the user's display name |
| GET | /api/lots/expiry | → ExpirySummaryDto | See below |
| POST | /api/lots/{id}/write-off | LotWriteOffRequest → StockAdjustmentDto | Creates an Expired adjustment for the lot's remaining qty, with the same token rules as adjustments but action `LotWriteOff`. The movement type is WriteOff |
| PUT | /api/lots/{id}/flag | LotFlagRequest → LotDto | |
| GET | /api/inventory/summary | → InventorySummaryDto | Value = Σ `CostMath.StockValue` over active products. Low = 0 < stock < ReorderLevel; out = stock ≤ 0. Expired and expiring lot counts follow the expiry buckets |

Expiry summary:
- Buckets are Expired, Within7Days and Within30Days, always all three.
- Lots listed are those with QtyRemaining > 0 and an expiry date up to 30 days from today. "Today" is the store's date in Asia/Manila.
- Lots are sorted by expiry date.
- Lot ValueAtCost = QtyRemaining × the product's CostPrice.

## Products (additions)
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/products/by-ids?ids=a,b,c | → LabelProductDto[] | EditProducts or ManageStock; at most 200 ids |
| POST | /api/products/bulk/category | BulkCategoryRequest → BulkResultDto | EditProducts |
| — | ProductDto / SaveProductRequest | `PreferredSupplierId` (optional) | 400 if the supplier is unknown |

## Sales (changed behavior)
`POST /api/sales`: for products with TrackExpiry, the sold quantity is also taken from lots first-expiry-first-out with `LotAllocator`, with one exception. Lots that expired before today (Asia/Manila) are used **last**.

Expired stock should already be off the shelf, so a sale is assumed to come from good stock. The expired lot stays on the Expiry tab ("pull from shelf") until it is written off. A lot expiring today is still sellable.

Expired lots are used only when no good lot has stock left. Any remainder is untracked, and the sale is never blocked.

Only expiry write-offs, Expired adjustments and stock counts take expired lots first.
