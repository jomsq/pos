# Phase 1 API (Mini Grocery POS)

All DTOs are in `src/Contracts`. Routes follow the api-contract skill: camelCase JSON, enums as strings, ProblemDetails errors, ISO 8601 UTC dates. Every endpoint needs `[Authorize]` unless it is marked anon.

Totals are calculated with `src/Pricing` on both sides. The client uses it for instant display. The server recomputes and is the authority.

## Auth
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| POST | /api/auth/login | LoginRequest → AuthResponse | anon. Email and password; Owner and Manager only (403 for a Cashier) |
| POST | /api/auth/pin-login | PinLoginRequest → AuthResponse | anon, needs the `X-Terminal-Key` header. Locked for 5 minutes after 5 bad PINs (423 with ProblemDetails) |
| POST | /api/auth/refresh | RefreshRequest → AuthResponse | anon. Rotates the token; the old one is invalidated |
| POST | /api/auth/logout | LogoutRequest → 204 | revokes the refresh token |
| GET | /api/auth/me | → UserInfo | |

JWT claims: `sub` (user id), `name` (display name), `role` (Owner, Manager or Cashier), plus `terminal_id` when the user signed in with a PIN.

## Terminals (counters)
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/terminals | → TerminalDto[] | Owner |
| POST | /api/terminals/{id}/register | → RegisterTerminalResponse | Owner. Issues a new terminal key (stored hashed) |
| GET | /api/terminals/current | → TerminalDto | anon, needs `X-Terminal-Key` |
| GET | /api/terminals/current/users | → CounterUserDto[] | anon, needs `X-Terminal-Key`. Active users who have a PIN |
| PUT | /api/terminals/{id} | UpdateTerminalRequest → TerminalDto | Owner |

## Approvals (manager PIN)
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/approvals/approvers | → CounterUserDto[] | Managers and owners |
| POST | /api/approvals | ApprovalRequest → ApprovalResponse | Checks the approver's PIN and role. Writes an ApprovalEvent. The token is single use and valid for 2 minutes |

## Catalog
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/categories | → CategoryDto[] | |
| POST | /api/categories | SaveCategoryRequest → 201 CategoryDto | EditProducts |
| GET | /api/products?search=&categoryId=&lowStockOnly=&page=&pageSize= | → PagedResult<ProductListItemDto> | ILike on name, sku and barcode; sorted by name |
| GET | /api/products/{id} | → ProductDto | |
| POST | /api/products | SaveProductRequest → 201 ProductDto | EditProducts. Rejects an invalid EAN-13, a duplicate barcode across products and units (409), a duplicate sku (409), or more than 5 tiers |
| PUT | /api/products/{id} | SaveProductRequest → ProductDto | EditProducts. Replaces the units and tiers |
| GET | /api/products/lookup?q= | → CounterProductDto[] | Counter search, at most 20 results |
| GET | /api/products/by-barcode/{code} | → BarcodeLookupDto, or 404 | Matches the product barcode or a unit barcode |
| GET | /api/products/barcodes/generate | → GeneratedBarcodeDto | Next unused in-store code starting with `200` |
| GET | /api/customers?type= | → CustomerDto[] | |

## Shifts
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/shifts/current | → ShiftDto, or 204 | Open shift on the caller's terminal |
| GET | /api/shifts/last-close | → LastCloseDto, or 204 | For this terminal |
| POST | /api/shifts | OpenShiftRequest → 201 ShiftDto | 409 if a shift is already open on the terminal |
| GET | /api/shifts/{id}/x-reading | → XReadingDto | |
| POST | /api/shifts/{id}/close | CloseShiftRequest → CloseShiftResponse | A shortage above the threshold needs an ApprovalToken (action ShiftCloseShortage). Clears held sales |

## Sales
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| POST | /api/sales | CreateSaleRequest → 201 ReceiptDto | Idempotent on `id`: a repeat returns 200 with the same receipt. Needs an open shift. 409 if the server total differs from `ExpectedTotal` by more than 0.01. Payments must cover the total, and only cash may exceed it. A manual discount needs an approval token unless the role is allowed, and the rate must be at or below the cap (managers) or anything (owner). The SI number is per terminal and gap-free. Writes stock movements |
| GET | /api/sales/{id}/receipt | → ReceiptDto | |
| GET | /api/sales/last | → ReceiptDto, or 204 | Last sale on this terminal |
| POST | /api/sales/{id}/reprint | → ReceiptDto | Increments ReprintCount and is logged |

## Held sales
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/held-sales | → HeldSaleDto[] | Current shift |
| POST | /api/held-sales | HoldSaleRequest → 201 HeldSaleDto | Code is H-01, H-02 and so on per shift |
| DELETE | /api/held-sales/{id} | → 204 | Called when a held sale is resumed |

## Settings and people (Owner unless noted)
| Method | Route | Body → Result | Notes |
|---|---|---|---|
| GET | /api/settings/store | → StoreSettingsDto | any signed-in user (the counter needs the rates and receipt header) |
| PUT | /api/settings/store | StoreSettingsDto → StoreSettingsDto | |
| GET | /api/settings/permissions | → PermissionDto[] | any signed-in user |
| PUT | /api/settings/permissions | UpdatePermissionsRequest → PermissionDto[] | Owner rows cannot be lowered |
| GET | /api/users | → UserDto[] | |
| POST | /api/users | CreateUserRequest → 201 UserDto | |
| PUT | /api/users/{id} | UpdateUserRequest → UserDto | |
| POST | /api/users/{id}/reset-pin | ResetPinRequest → 204 | |

## Meta
| GET | /api/meta/client-version | → ClientVersionDto | anon |
|---|---|---|---|
