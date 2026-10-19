# Phase 3 API: reports, refunds, paid-outs, Z-reading, CSV, "Did you mean"

This phase follows the conventions in [phase1-api.md](phase1-api.md) and [phase2-api.md](phase2-api.md).

The DTOs are in:
- `src/Contracts/Sales/{RefundDtos,HistoryDtos}.cs`
- `src/Contracts/Shifts/{PaidOutDtos,ZReadingDtos}.cs`
- `src/Contracts/Reports/ReportDtos.cs`
- `src/Contracts/Catalog/ImportDtos.cs`

Refund amounts come from `src/Pricing/RefundCalculator.cs`. The counter uses it for display, and the server recomputes with it and has the final say.

**Dates:**
- Store dates are Asia/Manila (`StoreTime`).
- A date range `[from, to]` covers `[StartOfDayUtc(from), StartOfDayUtc(to + 1))`.

**Number formats:**
- SI numbers are 8 digits (`00000418`) and appear as `SI 00000418`.
- Refund numbers are per counter, 8 digits (`00000021`), and appear as `RF 00000021`. That is also the movement RefNo.
- Both are allocated gap-free with `UPDATE terminals SET … = … + 1 … RETURNING` inside the transaction, the same way as `si_counter`.

## Permissions (new keys, seeded automatically for existing databases)

| Key | Owner | Manager | Cashier | Approval action when Pin |
|---|---|---|---|---|
| `PaidOut` | Allowed | Allowed | Pin | `PaidOut` (bound to the amount) |
| `EndOfDay` | Allowed | Allowed | Pin | `EndOfDay` |
| `Refund` (existing) | Allowed | Allowed | Pin | `Refund` (bound to the sale and the amount) |

`PermissionService.ApprovalFor` must map these keys. Today it maps only four, so a Pin-mode key without a mapping always returns 403.

**Bound approvals.** `ApprovalService.ConsumeAsync` gains two optional checks:
- `expectedContext`: the event's `Context` must equal it exactly. For a refund it is the sale id string.
- `minAmount`: the event's `Amount` must be at least it, minus 0.01.

A token that fails either check returns 403. Every existing caller passes neither, so nothing changes for them.

## Sales history
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/sales?from=&to=&siNo=&terminalId=&cashierId=&page=&pageSize= | → PagedResult<SaleListItemDto> | See below |
| GET | /api/sales/{id} | → SaleDetailDto | Same access rules as the list |

Existing `GET /api/sales/{id}/receipt`, `/last` and `/reprint` are unchanged.

List behavior:
- Newest first.
- **Access:**
  - At a counter (the token has a terminal): the `Sell` permission, and the list is limited to that counter's sales (terminalId is ignored).
  - Back office (no terminal): needs `ViewReports`, and any terminal can be filtered.
- **SI search:** `siNo` accepts `418`, `00000418`, `SI 00000418` and the receipt barcode text `SI-00000418`. The digits are parsed and matched exactly.
- **`RefundedTotal`** is Σ of the sale's refunds.
- **`Methods`** are the distinct payment methods.

Detail behavior:
- **Refundable lines:** `QtyRefunded` is Σ of refund-line qty for that sale line.
- **`SaleTotals`** are the sale's stored Total, VATable, VAT, VAT-exempt, zero-rated, discount and less-VAT.
- **`RefundedSoFar`** is Σ of the stored totals of the earlier refunds.
- **`Methods`:** for each method used on the sale, `Paid` = Σ payment amounts (cash net of change) and `Refunded` = Σ refunds by that method.

## Refunds
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| POST | /api/refunds | CreateRefundRequest → 201 RefundDto | Idempotent on `Id`: a repeat returns 200 with the same refund |
| GET | /api/refunds/{id} | → RefundDto | |
| POST | /api/refunds/{id}/reprint | → RefundDto | Logged; the slip prints REPRINT |

Rules for `POST /api/refunds`. Everything happens in one transaction, and the sale row is locked `FOR UPDATE` so two refunds of the same sale queue up.
1. **Counter and shift:**
   - Refunds happen at a counter: no terminal returns 400 "Refunds are done at a counter".
   - The counter needs an open shift (409), and the shift row is taken `FOR SHARE` (see Concurrency).
   - The refund belongs to the current shift, not the sale's shift.
2. **Approval** uses the `Refund` permission:
   - Allowed: no token is needed, and ApprovedBy is the caller.
   - Pin: a token for action `Refund`, bound to the sale id (`expectedContext`) and to the refund total (`minAmount`).
   - Denied: 403.
3. **Lines:**
   - Each `SaleLineId` must belong to the sale (400, key `lines[i].saleLineId`).
   - No sale line may appear twice (400).
   - Qty must be > 0 and ≤ sold − already refunded (400, key `lines[i].qty`).
4. **Amounts:**
   - Totals come from `RefundCalculator.Calculate(lines, sale.DiscountKind, sale.DiscountRate, sale.VatRate, saleTotals, refundedSoFar)`.
   - `ExpectedTotal` must match within 0.01, otherwise 409 with the server total in the detail.
5. **Method:**
   - `Cash` is always allowed.
   - `GCash`, `Maya` and `Card` are allowed only when the sale had a payment by that method, and only while (paid by it − refunded by it) ≥ the refund total. Otherwise 400 with key `method`.
   - `ReferenceNo` is required for every non-cash method (400, key `referenceNo`): 13 digits for GCash and Maya, 4 to 40 characters for card.
6. **Numbering:** `terminals.refund_counter` + 1.
7. **Stock:** when `ReturnToStock` is true, each line writes `ledger.ChangeAsync(+qty, Return, StockRef("refund", id, "RF 00000021", user, now))`.
   - The stock goes back as untracked quantity (no lot), because sales don't record which lot they used.
   - When it's false (for example damaged goods), nothing changes in stock.
8. **Saved data:**
   - Each line keeps the original sale line's `UnitCost`, so the reports can reverse the cost of goods for returned items.
   - `RefundLineDto.Amount` = qty × the unit price paid, before the sale-level discount; the refund's discount share is in its totals.
   - The slip `Header` follows the same rules as the sale receipt.

## Paid-outs
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| POST | /api/paid-outs | CreatePaidOutRequest → 201 PaidOutDto | Idempotent on `Id` (200 on repeat). Needs a counter with an open shift (409); the shift is taken `FOR SHARE` |
| GET | /api/paid-outs?shiftId= | → PaidOutDto[] | Defaults to the caller's open shift; oldest first |

Paid-out approval uses the `PaidOut` permission:
- Pin: a token for action `PaidOut` with `minAmount` = the amount.
- Allowed: no token is needed.

The amount must be at most the shift's current expected cash, otherwise 400 with key `amount` ("Not enough cash in the drawer").

## X-reading (changed)
Per shift:
- `CashRefunds` = Σ of the shift's refunds with Method Cash.
- `PaidOuts` = Σ of the shift's paid-outs.
- `RefundCount` and `RefundTotal` cover all of the shift's refunds; `NonCashRefunds` is RefundTotal − CashRefunds.
- `ExpectedCash = CashMath.ExpectedCash(float, cashSales, CashRefunds, PaidOuts)`, which is unchanged.

**Access:** `GET /api/shifts/{id}/x-reading` is limited to:
- a counter whose terminal is the shift's terminal, or
- a back-office user with `ViewReports`.

Anyone else gets 403.

## Z-reading (end of day, BIR style)
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/z-readings/preview?terminalId= | → ZReadingDto (`IsPreview` true, not saved) | A counter previews its own terminal; the back office passes terminalId. Needs `EndOfDay` not Denied. A preview also works while a shift is open (to show the tab) |
| POST | /api/z-readings | RunZReadingRequest → 201 ZReadingDto | See the rules below |
| GET | /api/z-readings?terminalId=&page=&pageSize= | → PagedResult<ZReadingListItemDto> | `ViewReports`, or `EndOfDay` not Denied; newest first |
| GET | /api/z-readings/{id} | → ZReadingDto | The stored figures |
| POST | /api/z-readings/{id}/reprint | → ZReadingDto | ReprintCount + 1, logged |

Run rules, in one transaction with the terminal row locked `FOR UPDATE`:
- 409 if any shift on that terminal is open.
- `EndOfDay` permission:
  - Pin: a token for action `EndOfDay`.
  - Allowed: no token.
  - Denied: 403.
- 409 "Already run today and nothing has happened since" when the terminal's latest Z has today's business date and the period below has no sales, refunds, paid-outs or shifts.
- Every figure is saved in `z_readings`, together with a copy of the receipt header fields. A reprint never recomputes.
- On run, the terminal is updated: `z_counter` + 1, and `accumulated_sales` = Present accumulated sales.

**The period** is every transaction on the terminal with `created_at` after the previous Z's `EndAt`, or from the beginning when there is no earlier Z, up to now:
- **Sales `S`:** sales on the terminal created in the period.
- **Refunds `R`:** refunds made at this terminal, created in the period.
- **Paid-outs `P`:** created in the period on shifts of this terminal.
- **Shifts `H`:** shifts of this terminal closed in the period.

| Field | Formula |
|---|---|
| ZCounter | terminal.z_counter + 1 (a preview shows the next number) |
| ResetCounter | terminal.reset_counter (stays 0; there's no reset feature) |
| BusinessDate | store date of ReportAt |
| ReportAt / EndAt | now |
| StartAt | earliest of S, R and P `created_at` and H `opened_at`; null when the period is empty |
| BeginSiNo / EndSiNo | min / max S.si_number (8 digits); null when there are no sales |
| BeginReturnNo / EndReturnNo | min / max R.number (8 digits); null when there are no refunds |
| TransactionCount / ReturnCount / ShiftCount | \|S\| / \|R\| / \|H\| |
| GrossAmount | Σ S.(Total + DiscountAmount + LessVat), i.e. line totals at the price charged (tier price) |
| LessDiscount | Σ S.DiscountAmount |
| LessVatAdjustment | Σ S.LessVat (VAT removed for SC/PWD) |
| LessReturn | Σ R.Total |
| NetAmount | Gross − LessDiscount − LessVatAdjustment − LessReturn (= Σ S.Total − Σ R.Total) |
| SalesForTheDay | NetAmount |
| PreviousAccumulatedSales | terminal.accumulated_sales before this Z |
| PresentAccumulatedSales | Previous + SalesForTheDay |
| VatableSales | Σ S.VatableSales − Σ R.VatableSales |
| VatAmount | Σ S.VatAmount − Σ R.VatAmount |
| VatExemptSales | Σ S.VatExemptSales − Σ R.VatExemptSales |
| ZeroRatedSales | Σ S.ZeroRatedSales − Σ R.ZeroRatedSales |
| SeniorDiscount / PwdDiscount / ScPwdUnspecifiedDiscount | Σ S.DiscountAmount where kind ∈ {ScPwd, Bnpc} and id type = Senior / Pwd / not recorded |
| OtherDiscount | Σ S.DiscountAmount where kind = Manual |
| SeniorCount / PwdCount | number of S with kind ∈ {ScPwd, Bnpc} and id type Senior / Pwd |
| SeniorVatExemption / PwdVatExemption / ScPwdUnspecifiedVatExemption | Σ S.LessVat by the same id-type split (kind ScPwd) |
| VatOnReturns | Σ R.VatAmount |
| VoidedLineCount / VoidedLineTotal | lines voided before payment on S. Shown for information only, because they were never part of gross |
| Payments | per method (all four): count of S paid by it, Σ payment amounts (cash net of change) |
| Refunds | per method (all four): count and Σ R.Total |
| OpeningFund | Σ H.opening_float |
| PaidOuts | Σ P.amount |
| CashInDrawer | Σ H.counted_cash |
| ShortOver | Σ H.variance |

Confirm the field definitions and labels with the POS accreditation provider before applying for a Permit to Use.

## Reports
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/reports/sales?from=&to=&terminalId= | → SalesReportDto | `ViewReports`; no terminalId = every counter. 400 if from > to or the range is longer than 366 days |
| GET | /api/reports/sales-lines.csv?from=&to=&terminalId= | → text/csv | One row per sale line |
| GET | /api/reports/daily.csv?from=&to=&terminalId= | → text/csv | One row per day |

Sales report fields. Amounts are VAT-inclusive, the same basis as the product margin.

| Field | Formula |
|---|---|
| NetSales | Σ sales.Total in range − Σ refunds.Total in range (each dated by its own created_at) |
| Transactions | number of sales in range |
| AverageBasket | Σ sales.Total / Transactions (0 when there are none) |
| COGS | Σ sale_lines.qty × unit_cost − Σ refund_lines.qty × unit_cost for refunds with ReturnToStock |
| GrossProfit | NetSales − COGS |
| Margin | GrossProfit / NetSales (0 when NetSales = 0) |
| Comparison | from = to: the same weekday 7 days earlier. Otherwise the n days just before `from`, where n = days in range. Change = (value − previous) / previous, or null when previous = 0 |
| Daily | the 14 days ending at `to`: net sales (sales − refunds that day) and transactions, oldest first; every day listed |
| TopSellers | top 10 products by (Σ line totals − Σ refund-line amounts) in range; Qty is net of refunded qty |
| Categories | per category (uncategorised = null): Sales = Σ line totals − refund-line amounts; Cost = Σ qty × unit_cost − returned-to-stock qty × unit_cost; Margin = (Sales − Cost) / Sales. Sorted by margin, highest first |
| Shifts | shifts whose opened_at is in range (any terminal, or the filter): cashier, terminal, opened and closed times, sales count and Σ Total for the shift, variance, IsOpen |

Report CSV columns:
- **sales-lines.csv:** `si_no, date, time, terminal, cashier, customer_type, customer, product, sku, qty, unit, retail_price, unit_price, tier, line_total, discount_kind, sale_total, payment_methods`
- **daily.csv:** `date, transactions, gross, discounts, less_vat, refunds, net_sales, vatable_sales, vat, vat_exempt, zero_rated, cash, gcash, maya, card`

General CSV rules:
- UTF-8 with BOM, comma separator, a header row, and invariant numbers (`1234.50`).
- Every CSV response sets `Content-Disposition: attachment; filename="…"` (for example `sales-lines-2026-10-19.csv`).
- CORS exposes `Content-Disposition` (`WithExposedHeaders`).

## Products CSV import / export
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/products/import/template | → text/csv | The header, plus 2 example rows: pancit with tiers and a box unit, and rice per kg |
| GET | /api/products/export | → text/csv | `EditProducts`. Every product (active or not), sorted by name, in the template's columns |
| POST | /api/products/import/preview | multipart `file` → ImportPreviewDto | `EditProducts`. Nothing is saved |
| POST | /api/products/import | multipart `file` → ImportResultDto | `EditProducts`. Re-checks everything. All-or-nothing: any row error returns 400 ProblemDetails with errors keyed `line N` and saves nothing |

**Columns** are matched by header name, case-insensitively and in any order:
```
sku, name, barcode, category, base_unit, cost_price, retail_price, reorder_level, reorder_qty,
preferred_supplier, track_expiry, sc_pwd_eligible, basic_necessity, vat_exempt, active, opening_stock,
tier1_name, tier1_min_qty, tier1_price, … tier5_name, tier5_min_qty, tier5_price,
unit1_name, unit1_qty, unit1_barcode, unit1_sellable, … unit3_name, unit3_qty, unit3_barcode, unit3_sellable
```

### Whole-file rules
- An unknown column, or missing `sku`, `name` or `retail_price` columns, is a file error.
- More than 2 MB or 5,000 data rows is a file error.
- **Encoding:** UTF-8, with or without BOM. When the bytes aren't valid UTF-8, the file is read as Windows-1252, which is what Excel's plain "CSV" on Windows saves.

### Matching rows to products
- Rows are matched by `sku`, trimmed and exact.
  - A new SKU gives a **Create**.
  - An existing SKU gives an **Update**, or **Unchanged** when nothing differs.
- Duplicate SKUs within the file are an error on every copy.
- A barcode used by another product or unit, or twice in the file, is an error.

### Cell values
- **Blank cells:**
  - On an Update, a blank cell keeps the current value.
  - On a Create, it takes the default (base_unit `pc`, sc_pwd_eligible yes, active yes, the rest no or 0).
- **Booleans:** yes/no, y/n, true/false or 1/0, case-insensitive.
- **Numbers:** invariant. A leading `₱` and thousands commas are removed.
- **Text cells:** a leading `'` is removed. Export writes it in front of text that starts with `= + - @`, tab or CR, to stop spreadsheet formula injection.

### Related records
- **category:** matched by name, case-insensitively. A category that doesn't exist is created, and the preview lists it in `NewCategories`.
- **preferred_supplier:** matched by name. An unknown supplier is a row error.
- **Tiers:** a row with any tier cell filled replaces all of that product's tiers with the row's tiers. A blank `tierN_min_qty` with a name and price makes a Manual tier. A row with no tier cells keeps the current tiers.
- **Units:** the same rule as tiers.

### Stock and validation
- `opening_stock` applies to Creates only (an Opening movement). On an Update, a non-zero value adds the change note "opening stock ignored for existing products". Import never changes stock.
- Each row is validated with `SaveProductRequestValidator` plus the uniqueness checks used by ProductService. The private helpers are extracted so both share them.
- A row's `Changes` lists readable differences, e.g. `retail_price 16.00 → 17.00`.

## "Did you mean" and search fixes
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/products/suggest?q= | → CounterProductDto[] (up to 3) | See below |

Suggest behavior:
- `q` must be at least 3 characters (otherwise an empty list).
- Only active products are considered.
- They are ordered by trigram word similarity between `q` and the name (Postgres `pg_trgm`, `EF.Functions.TrigramsWordSimilarity`), highest first, keeping only those above a threshold. The threshold is tuned so `chilimansi 80g` returns "Pancit Canton Chilimansi 60g".
- The migration adds the extension (`HasPostgresExtension("pg_trgm")`) and a GIN `gin_trgm_ops` index on `products.name`.

Search fix: in the existing `ILike` searches (`/api/products` and `/api/products/lookup`), escape `\`, `%` and `_` in user input and pass the escape character.

## Other fixes in this phase
- **Concurrency:**
  - Shift close locks the shift row `FOR UPDATE` at the start of its transaction and computes the reading inside it.
  - Sales, held sales, refunds and paid-outs take the shift row `FOR SHARE` inside their transactions and re-check that it's open (409 if not).
  - So a sale either lands before the close and is counted, or is rejected.
- **Product saves:** an unknown `CategoryId` returns 400 `categoryId`, not 500.
- **Sales store new snapshots:**
  - `vat_rate` (the settings rate at the time).
  - `discount_id_type` (from `DiscountRequest.IdType`, for ScPwd and Bnpc). It's also returned as `ReceiptDto.DiscountIdType`.
  - `sale_lines.unit_cost` (the product's CostPrice at the time).
  - The migration backfills existing rows: `vat_rate` 0.12, `unit_cost` = the product's current cost.
