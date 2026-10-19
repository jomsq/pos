---
name: api-contract
description: Rules for how the Blazor web and desktop apps talk to the .NET API, and how src/Contracts is shared. Use when creating, changing, or calling any endpoint.
---
# API Contract

## Basics
- Base route: /api/{resource} using plural nouns (/api/orders)
- JSON uses camelCase (System.Text.Json web defaults on both sides).
- GET list supports ?page=&pageSize= and returns PagedResult<T> from Contracts:
  { "items": [], "totalCount": 0, "page": 1, "pageSize": 20 }
- Errors use ProblemDetails (RFC 7807):
  { "title": "...", "status": 400, "errors": { "field": ["message"] } }
- Status codes: 200 OK, 201 Created (with Location), 204 No Content,
  400 validation, 401 not logged in, 403 forbidden, 404 not found, 409 conflict.
- Dates: ISO 8601 in UTC (DateTimeOffset or UTC DateTime).

## Shared contracts
- Every request/response type lives in src/Contracts and is used by both the API and src/UI.
- Never duplicate a DTO in the UI or the API.
- Changing a Contracts type is an API change: apply the backward-compatibility rules below.

## Auth
- Header: `Authorization: Bearer <accessToken>`
- POST /api/auth/login   -> { "accessToken": "...", "refreshToken": "...", "expiresAt": "..." }
- POST /api/auth/refresh -> body { "refreshToken": "..." }, returns a new pair (old refresh token becomes invalid)
- POST /api/auth/logout  -> revokes the refresh token

## Backward compatibility (important because of the installed desktop app)
- Old desktop versions stay installed for months, so:
  - Never rename or remove fields or endpoints that clients use.
  - New response fields are fine; new request fields must be optional (nullable, with server defaults).
  - Breaking changes go in a new version: /api/v2/...
- Clients ignore unknown JSON fields (System.Text.Json default; don't enable strict unmapped-member handling).

## CORS
- Backend allows only the web origins from config, never "*" in production. The desktop app is not affected by CORS.
