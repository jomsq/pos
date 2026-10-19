---
name: email-mailtrap
description: How to send emails with the Mailtrap Email API in the .NET backend. Use when adding or changing any email feature (signup confirmation, password reset, notifications).
---
# Sending Email with Mailtrap

## Setup
- Package: `dotnet add src/Infrastructure package Mailtrap`
- Config keys: Mailtrap:ApiToken, Mailtrap:FromEmail, Mailtrap:FromName
  - Docker: set in .env (MAILTRAP_API_TOKEN etc.), passed in docker-compose.yml
  - Local runs: user-secrets
  - Never hardcode the token.
- The sender domain must be verified in Mailtrap.

## Environments
- Development: send to the Mailtrap Sandbox inbox so no real emails go out.
- Production: live sending with the verified domain.
- The switch is configuration only; code stays the same.

## Code rules
- All email goes through one interface: IEmailService (Application), implemented as MailtrapEmailService (Infrastructure).
- Controllers and services never call the Mailtrap SDK directly.
- Transactional sending for account emails (verify, reset); bulk only for newsletters/promotions.
- Prefer Mailtrap-hosted templates (by template UUID with variables) over building HTML in C#.
- Catch MailtrapException, log with ILogger (no token, no full body), and do not crash the request.
- Send important emails in the background (hosted service or queue) so the API responds fast.
- Links in emails (verify, reset) point to the web app URL. Desktop users complete these flows in the browser,
  then sign in to the desktop app normally.

## Testing
- Mock IEmailService in tests; never call Mailtrap from tests.
- Manual check: trigger the flow locally and confirm the email arrives in the Sandbox inbox.
