---
name: testing-guide
description: How to write and run tests for the backend (xUnit) and Blazor components (bUnit). Use when writing, fixing, or reviewing tests.
---
# Testing Guide

## Projects
- tests/Application.Tests  unit tests for services and validators
- tests/Api.Tests          integration tests for endpoints
- tests/UI.Tests           bUnit tests for components and pages in src/UI

## Backend
- xUnit + FluentAssertions. Mock with NSubstitute.
- Integration tests use WebApplicationFactory and a real Postgres via Testcontainers (Testcontainers.PostgreSql),
  not the in-memory provider. Docker must be running.
- Always mock IEmailService; tests must never call Mailtrap.

## UI (bUnit)
- Package: bunit. Render components with BunitContext (or TestContext on older bUnit versions).
- Mock client services (IOrdersClient etc.) and Platform interfaces with NSubstitute; never call the real API.
- Test loading, error, empty, and data states, and form validation messages.
- Use bUnit's fake authorization to test AuthorizeView / [Authorize] behavior.
- Find elements by role, label, or text, not by CSS class.

## Naming and running
- Test names: MethodName_Scenario_ExpectedResult (UI: Component_Scenario_ExpectedResult)
- Run all: `dotnet test`
- Run one project: `dotnet test tests/UI.Tests`
