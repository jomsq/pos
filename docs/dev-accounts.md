# Development accounts (seeded)

Seeded automatically when the API starts in `Development` (or with `Seed:Enabled=true`). The seed is idempotent.
These are **development-only** credentials. Never use them in production.

## Users
| Name | Role | Email login | Password | PIN |
|---|---|---|---|---|
| Owner | Owner | owner@minigrocery.local | `Owner#2026pos` | 1111 |
| Liza M. | Manager | liza@minigrocery.local | `Manager#2026pos` | 2222 |
| Ana R. | Cashier | (PIN only) | | 1234 |
| Ben T. | Cashier | (PIN only) | | 5678 |

Email/password login (`POST /api/auth/login`) is for Owner and Manager only; cashiers get 403.
Five wrong PINs lock a user for 5 minutes (423).

## Counter
| Code | Name | Terminal key (`X-Terminal-Key`) |
|---|---|---|
| T-01 | Counter 1 | `dev-terminal-key-T01` |

The fixed key is set only in the `Development` environment, and only if T-01 has no key yet.
`POST /api/terminals/{id}/register` (Owner) issues a new random key and replaces it.

## Sample data
- Store settings: store name "Mini Grocery", placeholder BIR fields (`[OPERATOR NAME]`, `[VAT REG TIN]`...).
- Permission matrix: Owner all Allowed; Manager all Allowed except ManageSettings (Denied);
  Cashier Sell, ScPwdDiscount, OverrideTier Allowed; ManualDiscount, VoidLine, Refund, NoSaleDrawer need a manager PIN;
  EditProducts, ManageStock, ViewReports, ManageSettings Denied.
- Customers: Aling Nena Store (Wholesale), RJ Trading (Dealer). Walk-in is no customer (`customerId: null`).

| Product | SKU | Barcode | Unit barcode | Retail | Stock |
|---|---|---|---|---|---|
| Pancit Canton Original 60g | NDL-0060 | 4800016644290 | box (72): 4800016644368 | 16.00 | 342 |
| 3-in-1 Coffee Twin Pack | BEV-0220 | 4800361405126 | | 14.00 | 120 |
| Sardines in Tomato Sauce 155g | CAN-0155 | 4800115000157 | | 27.00 | 210 |
| Corned Beef 150g | CAN-0150 | 4800047010125 | | 56.00 | 40 |
| Rice, Well-milled | RCE-0001 | 2000000000015 (in-store) | | 52.00 / kg | 500 |
| Softdrink 1.5L | BEV-1500 | 4801989111154 | case (12): 4801989111222 | 75.00 | 9 |

The checkout design cart (12 pancit, 4 coffee, 6 sardines, 2 corned beef, 5 kg rice, 1 softdrink) totals **836.00**.
Stock figures above are the Phase 1 opening stock; the Phase 2 seed receipt RCV-0001 adds to them (see below).

## Inventory sample data (Phase 2)
- Suppliers: Luzon Grocery Distributors (has an email, 30-day terms), Baguio Dry Goods Trading,
  Northern Beverage Supply (delivers Tue + Fri), La Trinidad Farm Fresh (cash on delivery), Cordillera Personal Care.
- Preferred suppliers: beverages (coffee, softdrink) → Northern Beverage Supply; everything else → Luzon.
- PO-0232 (Luzon) is **Partly received**: pancit 4/4 box, sardines 48/100, corned beef 0/48.
  Its posted receipt RCV-0001 added 288 pcs of pancit (4 boxes) and 48 cans of sardines (as a lot expiring in 180 days).
- PO-0233 (Luzon) is a **Draft** with 3 lines, expected in 2 days.
- Sardines and Corned Beef track expiry. Their stock is split into lots expiring 3 days ago (expired),
  in 5 days, in 20 days and in 180 days, so every Expiry bucket has data.
- Next numbers: PO-0234, RCV-0002.

PO emails are queued and sent through the Mailtrap Email API. Without `MAILTRAP_API_TOKEN` the API logs the email and skips sending.
For the sandbox, set `MAILTRAP_USE_SANDBOX=true` and `MAILTRAP_INBOX_ID` in `.env`.

## Running
- Docker: `cp .env.example .env`, set `JWT_KEY` (32+ chars), then `docker compose up -d --build db api`.
  On macOS, port 5000 is taken by AirPlay Receiver. Turn it off (System Settings > General > AirDrop & Handoff)
  or set `API_PORT` (and `API_URL`) in `.env`.
- Local: `dotnet user-secrets set "Jwt:Key" "<32+ chars>" --project src/Api` and
  `dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=appdb;Username=postgres;Password=dev" --project src/Api`,
  then `dotnet run --project src/Api` (http://localhost:5000).
