# Phase 4 API: e-services (GCash cash in/out, prepaid load, bills)

This phase follows the conventions in the [Phase 1](phase1-api.md), [Phase 2](phase2-api.md) and [Phase 3](phase3-api.md) API docs.

- **Contracts:** `src/Contracts/EServices/EServiceDtos.cs`.
- **Math:** `src/Pricing/EServiceMath.cs`. The counter uses it for display; the server recomputes and has the final say.

E-services are **record only**. The cashier does the transfer, load or bill payment on the store phone or provider app, then records it here. They are not sales: they get no SI number, are not part of the sales invoice, and are not in gross or net. They do move drawer cash and wallet balances.

## Permissions
| Key | Owner | Manager | Cashier | Pin action |
|---|---|---|---|---|
| `EServices` | Allowed | Allowed | Allowed | — |
| `ManageWallets` | Allowed | Allowed | Denied | `WalletAdjust` (bound to the amount) |

Add both keys to the defaults; the seeder adds the rows. Settings, billers and promos need `ManageSettings` (owner).

## Settings
`EServiceSettingsDto` is a single stored row:
- Fee per ₱500 (default 10).
- Load margin (default 0.03).
- Low thresholds: GCash 5000, load 500, bills 1000.
- Store GCash number (shown as "0917 *** 4821").

| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/eservices/settings | → EServiceSettingsDto | any signed-in user |
| PUT | /api/eservices/settings | EServiceSettingsDto → EServiceSettingsDto | owner only |

## Wallets
The three wallets are StoreGCash, Load and Bills. They are seeded at the design's balances: ₱18,420, ₱2,150 and ₱9,800.

| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/wallets | → WalletDto[] | any signed-in user |
| POST | /api/wallets/{kind}/changes | WalletChangeRequest → WalletMovementDto | Needs `ManageWallets` (see the rules below) |
| GET | /api/wallets/{kind}/movements?page=&pageSize= | → PagedResult<WalletMovementDto> | `ManageWallets` not Denied; newest first |

Rules for `POST /api/wallets/{kind}/changes`:
- **TopUp:** balance + Amount.
- **Withdraw:** balance − Amount. 400 if it would go below 0.
- **Correction:** the balance becomes Amount, and Delta = Amount − old balance.
- **Note:** always required.
- **Lock:** the wallet row is locked `FOR UPDATE`.
- **Permission:** `ManageWallets`. With Pin, the token is action `WalletAdjust` with `minAmount` = |Delta|.

## E-service transactions
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| POST | /api/eservices | CreateEServiceRequest → 201 EServiceDto | Idempotent on Id (200 on repeat). Needs a counter with an open shift (409) |
| GET | /api/eservices?from=&to=&type=&shiftId=&page=&pageSize= | → PagedResult<EServiceDto> | A counter sees its own; the back office needs `ViewReports` |
| GET | /api/eservices/today | → EServiceTodayDto | The counter's current shift: wallets, drawer cash (the X-reading's expected cash), lines per type, count, and income |
| GET/POST/PUT | /api/billers, /api/billers/{id} | SaveBillerRequest → BillerDto | GET for any signed-in user (active only unless `includeInactive=true`); writes owner only |
| GET/POST/PUT | /api/load-promos, /api/load-promos/{id} | SaveLoadPromoRequest → LoadPromoDto | Same rules as billers |

### Creating a transaction
**Locking.** The shift is taken `FOR SHARE`, and the wallet is locked `FOR UPDATE`. Lock order: terminal, then shift, then wallet.

**Figures.** They come from `EServiceMath.Calculate(type, amount, settings.CashInOutFeePer500, settings.LoadMargin, feeMode, biller.Fee)`:

| Type | Collect | Give | Wallet |
|---|---|---|---|
| CashIn | amount + fee | 0 | StoreGCash −amount |
| CashOut, Deduct | 0 | amount − fee | StoreGCash +amount |
| CashOut, OnTop | fee | amount | StoreGCash +amount |
| Load | price | 0 | Load −round(price × (1 − margin)); margin = the difference |
| Bills | amount + biller fee | 0 | Bills −amount |

If `ExpectedCollect` or `ExpectedGive` differs from the server's figure by more than 0.01, the request returns 409.

**Blocks:**
- A wallet balance after the transaction below 0 → 409, e.g. "Not enough GCash balance (₱X)." The low-threshold warnings are shown on the counter only.
- Cash out: drawer cash after (the X-reading's expected cash + DrawerDelta) below 0 → 409 "Not enough cash in drawer."

**Required fields** (400 with the field key):
- CashIn and CashOut: `customerNumber` (11 digits starting 09) and `referenceNo`.
- Load: `customerNumber`, and `network` (defaults to `EServiceMath.NetworkFromNumber`; 400 if unknown and not given). Either a regular amount from `EServiceMath.RegularLoadAmounts`, or `loadPromoId`, whose price becomes the amount.
- Bills: `billerId` (active), `accountNo`, `accountName` and `referenceNo`.

**Reference numbers:**
- A reference is unique per type, so a duplicate returns 409 "That reference no. was already used." This is enforced with a unique index on (type, reference_no) where reference_no is not null.
- For load, the reference is optional.

**Saved data.** Each transaction is saved with:
- its shift, terminal and cashier
- every figure
- the wallet balance after
- a wallet movement of type Transaction, with RefNo = the reference

## Shift and day readings
- **X-reading:**
  - `EServicesDrawerNet` = Σ DrawerDelta of the shift's e-services.
  - `EServicesIncome` = Σ (fee + margin).
  - `EServicesCount` is the number of e-services.
  - **ExpectedCash** = float + cash sales − cash refunds − paid-outs + EServicesDrawerNet. Extend `CashMath.ExpectedCash` with an optional `eServicesNet` parameter (default 0).
- **Z-reading:** `EServices` lists one `EServiceSummaryLineDto` per type for the period. It is information only: e-services are not part of gross or net. CashInDrawer and ShortOver already come from the shifts.
- **Reports:** `SalesReportDto.EServicesIncome` = Σ fees + margin in the range.

## Seed (Development)
- **Wallets:** the balances above.
- **Settings:** the defaults, with GCash number "09170004821".
- **Billers:** Meralco (Electricity, CAN, ₱15), Water district (Water, Account no., ₱15), PLDT (Internet + cable, Account no., ₱10), Converge (Internet + cable, Account no., ₱10), SSS (Government, SS number, ₱15), Pag-IBIG (Government, MID, ₱15), PhilHealth (Government, PIN, ₱15).
- **Load promos:**
  - Data 1GB, 3 days, ₱50
  - Call + text, 7 days, ₱99
  - Data 5GB, 7 days, ₱149
  - All-net, 30 days, ₱299

## Design check numbers
| Case | Result |
|---|---|
| Cash in ₱1,000 | fee ₱20, collect ₱1,020 |
| Cash out ₱2,000, Deduct | give ₱1,960 |
| Cash out ₱2,000, OnTop | give ₱2,000, collect a ₱40 fee |
| Load ₱100 | wallet −₱97, margin ₱3 |
| Meralco ₱2,486.40 | collect ₱2,501.40 |
