# V3-10 HTTP API 55 Integration Tests Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement full HTTP controller-level `WebApplicationFactory<Program>` integration tests covering all 55 pending committed `Integration` test cases (`TC-F01-A01..TC-F13-A02` and `TC-TR01..TC-TR29`) in `AgriDrone.IntegrationTests`, run them against Docker PostgreSQL 17 + PostGIS 3.5 + RabbitMQ 4.2.7 + Redis 8.8.1, and sync the Excel workbooks and Word reports.

**Architecture:** Expose `Program` partially in `AgriDrone.Api`, add `Microsoft.AspNetCore.Mvc.Testing` (`10.0.11`) and `AgriDrone.Api` reference to `AgriDrone.IntegrationTests`, build an isolated `AgriDroneApiWebFactory` + `ApiHttpTestBase` that boots the real ASP.NET Core pipeline (`Controllers`, `JwtBearer`, `AccessAuthorization`, `LegacyEndpointGateMiddleware`, `ResultMapper`, `ProblemDetails`, `RateLimiter`) against a per-class PostgreSQL/PostGIS database with EF Core migrations applied and lightweight in-memory doubles only for external I/O (`IObjectStorage*`, `IMetashapeService`, outbound `ISurveyPaymentGateway` checkout URL while preserving real `SePayPaymentService` IPN `X-Secret-Key` verification). Organize the 55 tests cleanly across 4 focused test classes mapped 1-to-1 to the 55 Excel Test Cases.

**Tech Stack:** .NET 10, xUnit 2.9.3, `Microsoft.AspNetCore.Mvc.Testing` 10.0.11, EF Core + Npgsql + NetTopologySuite, PostgreSQL 17 + PostGIS 3.5.

## Global Constraints
- Must preserve all existing `AgriDrone.ArchitectureTests` (112/112) and `AgriDrone.UnitTests` (1,071/1,071) and existing 88 `AgriDrone.IntegrationTests`.
- Keep `appsettings.json` fail-closed defaults intact (`PublicIntakeEnabled = false`, `SurveyPayments:Enabled = false`); only override test host settings inside `AgriDroneApiWebFactory`.
- Each HTTP test exercises the real API route, real JWT claims / `[AllowAnonymous]` / `X-Secret-Key`, real PostgreSQL/PostGIS persistence, and asserts real HTTP status codes and persisted DB state.

## Review Focus
- Cross-tenant data isolation must return HTTP 403/404 without leaking entity existence.
- Optimistic concurrency conflicts (`ExpectedVersion`, superseded appointments, duplicate active re-flight) must return HTTP 409 and leave state untouched.
- SePay IPN must reject bad `X-Secret-Key` (HTTP 401), reject malformed bodies (HTTP 400/401/422), and be idempotent on replays (HTTP 200 credited once).
- Release & quality refund RBAC/deadlines must enforce stored UTC+7 deadlines, Manager verification before Admin decision, and owner access revocation on transfer.
- `ArchitectureTests` assembly/reference checks must remain 112/112 passing.

---

### Task 1: Wire `Microsoft.AspNetCore.Mvc.Testing` and `AgriDroneApiWebFactory`
**Files:**
- Modify: `backend/Directory.Packages.props`
- Modify: `backend/tests/AgriDrone.IntegrationTests/AgriDrone.IntegrationTests.csproj`
- Modify: `backend/src/AgriDrone.Api/Program.cs`
- Create: `backend/tests/AgriDrone.IntegrationTests/HttpApi/AgriDroneApiWebFactory.cs`
- Create: `backend/tests/AgriDrone.IntegrationTests/HttpApi/ApiHttpTestBase.cs`

- [ ] Add `Microsoft.AspNetCore.Mvc.Testing` `10.0.11` to `Directory.Packages.props`.
- [ ] Add `AgriDrone.Api` project reference and `Microsoft.AspNetCore.Mvc.Testing` package reference to `AgriDrone.IntegrationTests.csproj`.
- [ ] Add `public partial class Program;` at end of `backend/src/AgriDrone.Api/Program.cs`.
- [ ] Implement `AgriDroneApiWebFactory` (isolated PostGIS DB lifecycle, config overrides, JWT generator, `FakeApiObjectStorage`, `FakeApiMetashapeService`, `FakeApiSePayCheckoutGateway`) and `ApiHttpTestBase` (fluent seeding & HTTP JSON helpers).
- [ ] Verify build (`0 Warning, 0 Error`) and `ArchitectureTests`.

### Task 2: Implement 14 Feature HTTP API Tests (`F-01` – `F-07`)
**Files:**
- Create: `backend/tests/AgriDrone.IntegrationTests/HttpApi/V3HttpApiFeatureTests_OnboardingAndExecution.cs`
- [ ] Implement `TC-F01-A01`, `TC-F01-A02`, `TC-F02-A01`, `TC-F02-A02`, `TC-F03-A01`, `TC-F03-A02`, `TC-F04-A01`, `TC-F04-A02`, `TC-F05-A01`, `TC-F05-A02`, `TC-F06-A01`, `TC-F06-A02`, `TC-F07-A01`, `TC-F07-A02`.

### Task 3: Implement 12 Feature HTTP API Tests (`F-08` – `F-13`)
**Files:**
- Create: `backend/tests/AgriDrone.IntegrationTests/HttpApi/V3HttpApiFeatureTests_SettlementClaimsAndPlant.cs`
- [ ] Implement `TC-F08-A01`, `TC-F08-A02`, `TC-F09-A01`, `TC-F09-A02`, `TC-F10-A01`, `TC-F10-A02`, `TC-F11-A01`, `TC-F11-A02`, `TC-F12-A01`, `TC-F12-A02`, `TC-F13-A01`, `TC-F13-A02`.

### Task 4: Implement 15 State Transition HTTP API Tests (`TR-01` – `TR-15`)
**Files:**
- Create: `backend/tests/AgriDrone.IntegrationTests/HttpApi/V3HttpApiStateTransitionTests_IntakeToFlight.cs`
- [ ] Implement `TC-TR01` through `TC-TR15` (including forbidden `TC-TR04`, `TC-TR09`, `TC-TR11`).

### Task 5: Implement 14 State Transition HTTP API Tests (`TR-16` – `TR-29`)
**Files:**
- Create: `backend/tests/AgriDrone.IntegrationTests/HttpApi/V3HttpApiStateTransitionTests_ProcessingToPlant.cs`
- [ ] Implement `TC-TR16` through `TC-TR29` (including forbidden `TC-TR19`, `TC-TR23`, `TC-TR26`, and exact `TC-TR24` retention + `TC-TR25` refund approval).

### Task 6: Build, Execute Full Suites, Save Logs & Sync Excel/Word Docs
- [ ] Build `AgriDrone.sln` (`0W/0E`), run `ArchitectureTests` + `UnitTests` + full `IntegrationTests` (88 + 55 = 143) against Docker PostGIS/RabbitMQ/Redis, save full log & `.trx` to `Downloads`.
- [ ] Update `FA26SE218_Test_Cases.xlsx` (`Round 2 = Passed` for the 55 Integration TCs, `RUN-08`), `FA26SE218_Unit_Test.xlsx`, `Report5_Test Documentation.docx`, and `Report7_Final Project Report.docx`.
