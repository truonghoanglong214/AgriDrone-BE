# Mobile Field Check-in Evidence Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Triển khai hệ thống xác minh hiện trường bằng ảnh & GPS từ Mobile (`FieldCheckinPolicy`, Challenge Nonce, lưu trữ MinIO xác thực SHA-256/magic bytes, đối chiếu khoảng cách PostGIS và chốt chặn cứng `StartFlightAsync`) với toàn bộ ngưỡng do System Admin cấu hình theo phiên bản — không hard-code.

**Architecture:** Thiết kế theo Clean Architecture / Modular Monolith hiện có của `AgriDrone-BE`: Domain entities và Policy MediatR nằm trong `AgriDrone.Modules.Surveys`, abstraction MinIO nằm trong `AgriDrone.SharedKernel` với implementation ở `AgriDrone.Integrations.Media`, còn cross-module coordinator/queries (`CaptureFieldCheckinCoordinator`, `SurveyCaptureExecutionCoordinator`, `SurveyCaptureAttemptQueries`) và migration EF Core nằm trong `AgriDrone.Database`. Toàn bộ mutation tuân thủ nghiêm ngặt thứ tự khóa **ADR 0020** (`Rank 0 Policy` → `Rank 1 Manager/Identity` → `Rank 2 Order/Attempt/Challenge`), mô hình `Result<T>` / `AppError`, và nguyên tắc fail-closed khi chưa có policy hiệu lực.

**Tech Stack:** .NET 10, C# 14, EF Core + Npgsql + NetTopologySuite (`geography(Point, 4326)` / PostGIS `ST_Distance`), MediatR, FluentValidation, MinIO (`IObjectStorage` / `IObjectStorageWriter`), PostgreSQL `pg_notify` SSE, xUnit.

**Spec:** [BE_SPEC_MOBILE_FIELD_CHECKIN_EVIDENCE.md](../../../Codex-Plan/BE_SPEC_MOBILE_FIELD_CHECKIN_EVIDENCE.md)

---

## Global Constraints

1. **AGENTS.md Build Governance (CRITICAL):** TUYỆT ĐỐI KHÔNG chạy `dotnet test` trong các phase code. Chỉ xác minh bằng lệnh build Docker `.NET 10 SDK`:
   ```bash
   docker run --rm -v "$PWD":/src -v "$HOME/.nuget/packages":/nuget -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build backend/AgriDrone.sln --no-restore --nologo
   ```
   Yêu cầu kết quả **0 Warning(s), 0 Error(s)**. Toàn bộ Unit & Integration Tests chạy tập trung tại Phase **V3-10**.
2. **Zero Hard-Coded Business Thresholds (Fail-Closed):** Mọi tham số check-in đọc từ bản ghi `FieldCheckinPolicy` đang hiệu lực (`effective_to IS NULL`). Thiếu policy → trả `409 FIELD_CHECKIN_POLICY_NOT_CONFIGURED`. Không dùng fallback số mặc định trong handler/coordinator.
3. **4-Place PostgreSQL Enum Mapping:** Mọi enum PG mới trong schema `system` phải đăng ký bằng `UpperSnakeCaseNameTranslator.Instance` ở cả 4 nơi: `PostgreSqlEnumMappings.ConfigureModel`, `ConfigureDataSource`, `ConfigureOptions`, và `Modules.Surveys/DependencyInjection.cs` (`ConfigureSurveysNpgsql`).
4. **Module Isolation (`ArchitectureTests`):** `Modules.Surveys` không tham chiếu `Modules.Identity`, `Modules.Farms`, `AgriDrone.Database`, hay `AgriDrone.Api`. Toàn bộ FK chéo module đặt trong `CrossModuleRelationshipConfiguration.cs`.
5. **API Contract Conventions:** Enum JSON dùng `SNAKE_CASE_UPPER`; positional `*Request` records trong `AgriDrone.Api/Contracts` đặt DataAnnotations trên `[param: ...]`; link pre-signed MinIO trả kèm `[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]`.
6. **Immutability & Audit:** `FieldCheckinPolicy` và `CaptureFieldEvidence` là bất biến (append-only); mọi thao tác ban hành policy và ghi nhận check-in đều ghi `AuditLog`.
7. **Snapshot Safety:** Sinh file `.Designer.cs` và cập nhật `AgriDroneSchemaDbContextModelSnapshot.cs` bằng script Python có `assert` khớp anchor duy nhất (không dùng edit thủ công trên file 16k+ dòng).

---

## Review Focus

Năm nhóm tình huống biên dễ gây lỗi thực tế đã được gắn kiểm chứng cụ thể vào các Task sở hữu mã nguồn:

1. **Ảnh chụp trước khi xin Challenge Nonce (`FIELD_CHECKIN_CAPTURED_BEFORE_CHALLENGE`):** Khi `policy.EnforceCapturedAfterChallenge == true`, ảnh có `deviceCapturedAt < challenge.IssuedAt - MaxFutureSkewSeconds` phải bị từ chối `422`; khi Admin ban hành policy mới tắt cờ này (`false`), cùng logic đó cho qua nếu vẫn nằm trong `MaxCaptureAgeSeconds` → pinned in **Task 1** (`FieldCheckinPolicyTests`) & **Task 4** (`V3FieldCheckinIntegrationTests`).
2. **Nông trại thiếu cả `APPROVED_BOUNDARY` lẫn `center_point` (`FARM_LOCATION_NOT_CONFIGURED`):** Fallback theo thứ tự `farm.farm_boundaries (APPROVED)` → `farm.farms.boundary` → `farm.farms.center_point + area_hectares`; nếu cả 3 đều `NULL` trả `409 FARM_LOCATION_NOT_CONFIGURED` (không ném `NullReferenceException` / 500) → pinned in **Task 4** (`V3FieldCheckinIntegrationTests`).
3. **Race Condition 2 request dùng chung 1 Nonce hoặc lỗi DB sau khi đã upload MinIO:** Request thứ hai gặp `challenge.ConsumedAt != null` bên trong transaction (`FOR UPDATE`) phải trả `409 FIELD_CHECKIN_CHALLENGE_INVALID` **và** gọi `DeleteBestEffortAsync` xóa file mồ côi vừa upload trên MinIO; retry cùng `operationId` + cùng `sha256` phải trả `200 OK` (`isReplay = true`) mà không upload lại MinIO → pinned in **Task 3** (`CaptureFieldEvidenceStorageTests`) & **Task 4** (`V3FieldCheckinIntegrationTests`).
4. **Cố vượt chốt chặn bằng tệp giả định dạng / sai SHA-256 / vượt `MaxEvidencesPerStagePerAttempt` / truyền `stage = POST_FLIGHT`:** Tệp PDF hoặc file đổi đuôi `.jpg` bị chặn bằng magic bytes (`422 FIELD_CHECKIN_IMAGE_INVALID`), sai hash bị chặn trước khi upload MinIO (`422 FIELD_CHECKIN_HASH_MISMATCH`), ảnh thứ `N+1` vượt policy trả `409 FIELD_CHECKIN_LIMIT_REACHED`, và `stage != PRE_FLIGHT_CHECKIN` ở MVP trả `422 FIELD_CHECKIN_STAGE_UNSUPPORTED` → pinned in **Task 3** & **Task 4**.
5. **Không vỡ >10 Integration Tests `StartFlightAsync` hiện có & không lộ thiếu 3 field trên JSON API:** `V303H2IntegrationTestBase` & `ApiHttpTestBase` seed sẵn 1 `field_checkin_policies` mặc định (`require_for_start_flight = false`), đồng thời `V3CaptureAttemptApiResponse` + `V3SurveyResultAndInvoiceMapper` phải ánh xạ đủ 3 field `HasValidFieldCheckin`, `LatestFieldCheckinAt`, `LatestFieldCheckinStatus` → pinned in **Task 4** & **Task 5**.

---

## File Structure Map

| Hành động | Đường dẫn file | Trách nhiệm |
|---|---|---|
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/FieldCheckinEnums.cs` | 3 enums `FieldCheckinOutOfRangeMode`, `CaptureFieldEvidenceStage`, `CaptureFieldEvidenceVerificationStatus` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Policies/FieldCheckinPolicy.cs` | Entity chính sách phiên bản bất biến + validate bounds + `Create` / `Close` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/CaptureFieldCheckinChallenge.cs` | Entity Challenge Nonce + `Create`, `CanReuse`, `IsValidFor`, `Consume` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/CaptureFieldEvidence.cs` | Entity bằng chứng ảnh + GPS + PostGIS `Point` + `Create` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/FieldCheckinPolicyConfiguration.cs` | EF Core mapping `survey.field_checkin_policies` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/CaptureFieldCheckinChallengeConfiguration.cs` | EF Core mapping `survey.capture_field_checkin_challenges` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/CaptureFieldEvidenceConfiguration.cs` | EF Core mapping `survey.capture_field_evidences` (gồm `geography(Point, 4326)`) |
| Modify | `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/SurveysDbContext.cs` | Thêm 3 `DbSet` mới |
| Modify | `backend/src/Modules/AgriDrone.Modules.Surveys/DependencyInjection.cs` | Map 3 PG enums trong `ConfigureSurveysNpgsql` |
| Modify | `backend/src/BuildingBlocks/AgriDrone.Database/PostgreSqlEnumMappings.cs` | Map 3 PG enums ở `ConfigureModel`, `ConfigureDataSource`, `ConfigureOptions` |
| Modify | `backend/src/BuildingBlocks/AgriDrone.Database/CrossModuleRelationshipConfiguration.cs` | Khai báo FKs chéo module sang `users`, `tenants`, `farms(id, tenant_id)`, `system_manager_profiles` |
| Create | `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261212010000_CaptureFieldCheckinEvidences.cs` (+ `.Designer.cs`) | Migration tạo 3 PG enums và 3 bảng mới |
| Modify | `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/AgriDroneSchemaDbContextModelSnapshot.cs` | Cập nhật EF Model Snapshot đồng bộ với migration |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Errors/FieldCheckinErrors.cs` | 15 mã lỗi chuẩn hóa từ Mục 6 của Spec |
| Modify | `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Policies/IBusinessPolicyRepository.cs` | Thêm phương thức đọc/thêm `FieldCheckinPolicy` |
| Modify | `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Repositories/BusinessPolicyRepository.cs` | Cài đặt phương thức `FieldCheckinPolicy` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/FieldCheckinPolicies/FieldCheckinPolicyContracts.cs` | Commands, Queries, Response DTOs |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/FieldCheckinPolicies/PublishFieldCheckinPolicyCommandValidator.cs` | FluentValidation kiểm tra toàn bộ bounds của policy |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/FieldCheckinPolicies/PublishFieldCheckinPolicyCommandHandler.cs` | Ban hành version mới dưới `AcquireBusinessPolicyWriteLockAsync` + `AuditLog` |
| Modify | `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/CommercialPolicyQueries.cs` | Query lịch sử và active `FieldCheckinPolicy` (fail-closed `409`) |
| Create | `backend/src/AgriDrone.Api/Contracts/Surveys/V3/V3FieldCheckinContracts.cs` | Request/Response DTOs cho Admin Policy & Manager Multipart Check-in |
| Create | `backend/src/AgriDrone.Api/Controllers/V3/V3SystemAdminFieldCheckinPoliciesController.cs` | 3 endpoint Admin Policy (`/api/v3/system-admin/field-checkin-policies`) |
| Create | `backend/src/BuildingBlocks/AgriDrone.SharedKernel/Application/Abstractions/ICaptureFieldEvidenceStorage.cs` | Abstraction upload/verify SHA-256/exists/delete/presigned-url |
| Create | `backend/src/Integrations/AgriDrone.Integrations.Media/CaptureFieldEvidenceStorage.cs` | MinIO storage kiểm tra magic bytes JPEG/PNG + SHA-256 + `DeleteBestEffortAsync` |
| Modify | `backend/src/Integrations/AgriDrone.Integrations.Media/DependencyInjection.cs` | Đăng ký singleton `ICaptureFieldEvidenceStorage` |
| Create | `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Orders/ICaptureFieldCheckinCoordinator.cs` | Interface & views cho Challenge, Submit Check-in, List Evidences, Download URL |
| Create | `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/CaptureFieldCheckinCoordinator.cs` | Coordinator nghiệp vụ + PostGIS `ST_Distance` + ADR 0020 + SSE `pg_notify` |
| Modify | `backend/src/BuildingBlocks/AgriDrone.Database/DependencyInjection.cs` | Đăng ký scoped `ICaptureFieldCheckinCoordinator` |
| Modify | `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureExecutionCoordinator.cs` | Gắn Rank 0 `FieldCheckinPolicy` + guard `FIELD_CHECKIN_REQUIRED` trong `StartFlightAsync` |
| Modify | `backend/src/AgriDrone.Api/Controllers/V3/V3SystemManagerSurveyOrdersController.cs` | 4 endpoint Manager (`/challenge`, `/field-checkin`, `/field-evidences`, `/field-evidences/{id}/url`) |
| Modify | `backend/src/AgriDrone.Api/Controllers/V3/V3SystemAdminSurveyOrdersController.cs` | 2 endpoint Admin (`/field-evidences`, `/field-evidences/{id}/url`) |
| Modify | `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Orders/GetManagerSurveyOrderCaptureAttempts/GetManagerSurveyOrderCaptureAttemptsQuery.cs` | Thêm 3 field tóm tắt check-in (optional trailing) |
| Modify | `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureAttemptQueries.cs` | Populate 3 field tóm tắt từ `capture_field_evidences` |
| Modify | `backend/src/AgriDrone.Api/Contracts/Surveys/V3/V3SurveyResultAndInvoiceContracts.cs` | Thêm 3 field tóm tắt vào `V3CaptureAttemptApiResponse` |
| Modify | `backend/src/AgriDrone.Api/Mapping/V3SurveyResultAndInvoiceMapper.cs` | Ánh xạ 3 field tóm tắt sang `V3CaptureAttemptApiResponse` |
| Modify | `backend/tests/AgriDrone.IntegrationTests/V303H2IntegrationTestBase.cs` & `backend/tests/AgriDrone.IntegrationTests/HttpApi/ApiHttpTestBase.cs` | Seed 1 `field_checkin_policies` mặc định (`require_for_start_flight = false`) cho test cũ |
| Create | `backend/tests/AgriDrone.UnitTests/Domain/Surveys/FieldCheckinPolicyTests.cs` | Unit tests domain cho Policy, Challenge, Evidence |
| Create | `backend/tests/AgriDrone.UnitTests/Integrations/CaptureFieldEvidenceStorageTests.cs` | Unit tests magic bytes, SHA-256, giới hạn dung lượng, delete best-effort |
| Create | `backend/tests/AgriDrone.IntegrationTests/V3FieldCheckinIntegrationTests.cs` | Integration tests toàn luồng (sẵn sàng chạy tại V3-10) |
| Modify | `docs/contracts/survey-business-v3.md`, `docs/testing/v3-business-acceptance.md`, `PROJECT_MEMORY.md` | Cập nhật hợp đồng V3, ca nghiệm thu `V3-T71`–`V3-T76` và Memory Bank |

---

### Task 1: Domain Entities, PostgreSQL Enums, EF Core Configurations & Migration

**Files:**
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/FieldCheckinEnums.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Policies/FieldCheckinPolicy.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/CaptureFieldCheckinChallenge.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/CaptureFieldEvidence.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/FieldCheckinPolicyConfiguration.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/CaptureFieldCheckinChallengeConfiguration.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/CaptureFieldEvidenceConfiguration.cs`
- Modify: `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/SurveysDbContext.cs`
- Modify: `backend/src/Modules/AgriDrone.Modules.Surveys/DependencyInjection.cs`
- Modify: `backend/src/BuildingBlocks/AgriDrone.Database/PostgreSqlEnumMappings.cs`
- Modify: `backend/src/BuildingBlocks/AgriDrone.Database/CrossModuleRelationshipConfiguration.cs`
- Create: `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261212010000_CaptureFieldCheckinEvidences.cs`
- Create: `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261212010000_CaptureFieldCheckinEvidences.Designer.cs`
- Modify: `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/AgriDroneSchemaDbContextModelSnapshot.cs`
- Test: `backend/tests/AgriDrone.UnitTests/Domain/Surveys/FieldCheckinPolicyTests.cs`

**Interfaces:**
- Consumes: `Entity`, `DomainGuard`, `PolicyValidationGuard`, `SurveyDomainException` (từ `SharedKernel` & `Modules.Surveys.Domain`).
- Produces:
  - `FieldCheckinOutOfRangeMode { StrictReject, FlagForReview }`, `CaptureFieldEvidenceStage { PreFlightCheckin, PostFlight, Incident }`, `CaptureFieldEvidenceVerificationStatus { Verified, FlaggedOutOfRange, Rejected }`.
  - `FieldCheckinPolicy.Create(...)`, `FieldCheckinPolicy.Close(DateTimeOffset effectiveTo)`, `FieldCheckinPolicy.IsCapturedBeforeChallenge(DateTimeOffset deviceCapturedAt, DateTimeOffset challengeIssuedAt)`.
  - `CaptureFieldCheckinChallenge.Create(...)`, `CanReuse(DateTimeOffset nowUtc, int minRemainingSeconds)`, `Consume(Guid evidenceId, DateTimeOffset consumedAt)`.
  - `CaptureFieldEvidence.Create(...)` với thuộc tính PostGIS `Point Location` (SRID 4326).

- [ ] **Step 1: Tạo `FieldCheckinEnums.cs` trong `Modules.Surveys/Domain/Orders/`**
  - Khai báo đúng 3 enum trong namespace `AgriDrone.Modules.Surveys.Domain`:
    - `FieldCheckinOutOfRangeMode`: `StrictReject`, `FlagForReview`
    - `CaptureFieldEvidenceStage`: `PreFlightCheckin`, `PostFlight`, `Incident`
    - `CaptureFieldEvidenceVerificationStatus`: `Verified`, `FlaggedOutOfRange`, `Rejected`

- [ ] **Step 2: Tạo `FieldCheckinPolicy.cs` trong `Modules.Surveys/Domain/Policies/`**
  - Kế thừa `Entity`, theo đúng mẫu `ManagerFlightDeadlinePolicy.cs`.
  - Validate bounds chính xác theo Spec Mục 2.2:
    - `challengeTtlSeconds`: `60..1800`
    - `challengeReuseMinRemainingSeconds`: `0..challengeTtlSeconds`
    - `maxCaptureAgeSeconds`: `30..1800`
    - `maxFutureSkewSeconds`: `0..300`
    - `maxGpsAccuracyMeters`: `5..1000`
    - `farmBufferMeters`: `10..5000`
    - `maxEvidencesPerStagePerAttempt`: `1..20`
    - `maxFileSizeBytes`: `524288..10485760`
    - `PolicyValidationGuard.ValidateVersionAndPredecessor(...)`, `ValidateEffectiveWindow(...)`, `NormalizeRequired(reasonCode, 100)`, `NormalizeOptional(evidenceReference, 500)`.
  - Bổ sung helper domain thuần để đơn vị kiểm thử rõ ràng:
    - `public bool IsTimeSkewInvalid(DateTimeOffset deviceCapturedAtUtc, DateTimeOffset serverNowUtc)`
    - `public bool IsCapturedBeforeChallenge(DateTimeOffset deviceCapturedAtUtc, DateTimeOffset challengeIssuedAtUtc)` (trả `false` nếu `!EnforceCapturedAfterChallenge`, ngược lại kiểm `deviceCapturedAtUtc < challengeIssuedAtUtc.AddSeconds(-MaxFutureSkewSeconds)`).
    - `public void Close(DateTimeOffset effectiveTo)` (đóng bản cũ khi ban hành version mới).

- [ ] **Step 3: Tạo `CaptureFieldCheckinChallenge.cs` và `CaptureFieldEvidence.cs` trong `Modules.Surveys/Domain/Orders/`**
  - `CaptureFieldCheckinChallenge`:
    - Properties theo đúng Spec Mục 2.3 (`Id`, `PolicyVersionId`, `SurveyOrderId`, `CaptureAttemptId`, `SystemManagerProfileId`, `Nonce`, `IssuedAt`, `ExpiresAt`, `ConsumedAt`, `ConsumedEvidenceId`).
    - `Create(...)`: validate non-empty Guids, `nonce` 32..64 ký tự, `expiresAt > issuedAt`, UTC timestamps.
    - `CanReuse(DateTimeOffset nowUtc, int minRemainingSeconds)` → `ConsumedAt is null && minRemainingSeconds > 0 && (ExpiresAt - nowUtc).TotalSeconds > minRemainingSeconds`.
    - `Consume(Guid evidenceId, DateTimeOffset consumedAt)` → ném `SurveyDomainException("FIELD_CHECKIN_CHALLENGE_INVALID", ...)` nếu đã consumed hoặc quá hạn `consumedAt > ExpiresAt`.
  - `CaptureFieldEvidence`:
    - Properties theo đúng Spec Mục 2.4 (`Id`, `PolicyVersionId`, `SurveyOrderId`, `CaptureAttemptId`, `TenantId`, `FarmId`, `SystemManagerProfileId`, `Stage`, `ChallengeId`, `MinioObjectKey`, `ContentType`, `FileSizeBytes`, `Sha256`, `Latitude`, `Longitude`, `Point Location`, `HorizontalAccuracyMeters`, `DistanceToFarmMeters`, `AllowedRadiusMeters`, `DistanceReferenceSource`, `IsMockLocationDetected`, `DeviceCapturedAt`, `ExifCapturedAt`, `ServerReceivedAt`, `ClientPlatform`, `DeviceModel`, `Note`, `VerificationStatus`, `VerificationNote`, `OperationId`, `SubmittedBy`, `CreatedAt`).
    - `Create(...)`: khởi tạo `Location = new Point(longitude, latitude) { SRID = 4326 }`, validate `latitude ∈ [-90, 90]`, `longitude ∈ [-180, 180]`, `sha256` 64 hex lowercase, `fileSizeBytes ∈ (0, 10_485_760]`, `clientPlatform ∈ {"ANDROID", "IOS"}`, bắt buộc `challengeId.HasValue` khi `stage == PreFlightCheckin`.

- [ ] **Step 4: Tạo 3 EF Core Configurations & đăng ký DbSet / Enum / Cross-Module FKs**
  - Tạo `FieldCheckinPolicyConfiguration.cs`, `CaptureFieldCheckinChallengeConfiguration.cs`, `CaptureFieldEvidenceConfiguration.cs` (đặt `public sealed class`, `HasSentinel((Enum)(-1))` cho mọi cột enum PG, `HasColumnType("geography(Point,4326)")` cho `Location`, đầy đủ check constraints & indexes theo Spec Mục 2.2–2.4, chỉ cấu hình intra-module FKs trong `survey`).
  - Thêm 3 `DbSet` vào `SurveysDbContext.cs`.
  - Map 3 PG enums ở **cả 4 chỗ**: `PostgreSqlEnumMappings.cs` (`ConfigureModel`, `ConfigureDataSource`, `ConfigureOptions`) và `Modules.Surveys/DependencyInjection.cs` (`ConfigureSurveysNpgsql`).
  - Thêm toàn bộ cross-module FKs vào `CrossModuleRelationshipConfiguration.cs`:
    - `FieldCheckinPolicy.CreatedBy` → `User` (`fk_field_checkin_policies_created_by`)
    - `CaptureFieldCheckinChallenge.SystemManagerProfileId` → `SystemManagerProfile` (`fk_field_checkin_challenges_manager_profile`)
    - `CaptureFieldEvidence`: `TenantId` → `Tenant`, `(FarmId, TenantId)` → `Farm(Id, TenantId)`, `SystemManagerProfileId` → `SystemManagerProfile`, `SubmittedBy` → `User`.

- [ ] **Step 5: Tạo Migration `20261212010000_CaptureFieldCheckinEvidences` (+ `.Designer.cs` & Snapshot)**
  - Viết `20261212010000_CaptureFieldCheckinEvidences.cs` với đầy đủ `Up` (3 enum annotations + 3 `CreateTable` + check constraints + indexes + FKs) và `Down` (drop tables theo thứ tự ngược + `DROP TYPE IF EXISTS` 3 enum).
  - Chạy script Python có `assert` anchor duy nhất từ `20261209050000_ManagerFlightDeadlinePolicyAndOverruns.Designer.cs` để sinh `20261212010000_CaptureFieldCheckinEvidences.Designer.cs` và cập nhật `AgriDroneSchemaDbContextModelSnapshot.cs`.

- [ ] **Step 6: Viết Unit Tests `FieldCheckinPolicyTests.cs` (bao gồm Review Focus #1)**
  - Tạo `backend/tests/AgriDrone.UnitTests/Domain/Surveys/FieldCheckinPolicyTests.cs` (không dùng gạch dưới trong tên method để đạt rule `CA1707`):
    - `PolicyRejectsOutOfBoundsConfigurationValues` (kiểm biên `challengeTtlSeconds < 60`, `challengeReuseMinRemainingSeconds > challengeTtlSeconds`, `maxFileSizeBytes > 10MB`, `maxEvidencesPerStagePerAttempt == 0`).
    - `PolicyEnforceCapturedAfterChallengeToggleControlsPreChallengePhotos` (**Review Focus #1**: kiểm `EnforceCapturedAfterChallenge = true` chặn ảnh chụp trước `issuedAt - skew` nhưng cho qua trong biên `skew`; `EnforceCapturedAfterChallenge = false` cho qua ảnh chụp trước nonce).
    - `ChallengeCanReuseAndPreventsDoubleConsumeOrExpiredConsume`.
    - `EvidenceCreateNormalizesCoordinatesCreatesSrid4326PointAndRequiresChallengeForPreFlight`.

- [ ] **Step 7: Xác minh biên dịch Task 1**
  - Chạy `docker run --rm -v "$PWD":/src -v "$HOME/.nuget/packages":/nuget -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build backend/AgriDrone.sln --no-restore --nologo`.
  - Kết quả bắt buộc: `Build succeeded. 0 Warning(s), 0 Error(s)`.

---

### Task 2: Versioned Admin Policy API (`FieldCheckinPolicies`) & Error Catalog

**Files:**
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Errors/FieldCheckinErrors.cs`
- Modify: `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Policies/IBusinessPolicyRepository.cs`
- Modify: `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Repositories/BusinessPolicyRepository.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/FieldCheckinPolicies/FieldCheckinPolicyContracts.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/FieldCheckinPolicies/PublishFieldCheckinPolicyCommandValidator.cs`
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/FieldCheckinPolicies/PublishFieldCheckinPolicyCommandHandler.cs`
- Modify: `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/CommercialPolicyQueries.cs`
- Create: `backend/src/AgriDrone.Api/Contracts/Surveys/V3/V3FieldCheckinContracts.cs`
- Create: `backend/src/AgriDrone.Api/Controllers/V3/V3SystemAdminFieldCheckinPoliciesController.cs`

**Interfaces:**
- Consumes: `FieldCheckinPolicy` (Task 1), `IBusinessPolicyRepository`, `ISurveysUnitOfWork.AcquireBusinessPolicyWriteLockAsync`, `IAuditWriter`.
- Produces:
  - `FieldCheckinErrors` (tất cả 15 error codes chuẩn tại Spec Mục 6).
  - MediatR `PublishFieldCheckinPolicyCommand` → `Result<PublishFieldCheckinPolicyResponse>`, `GetFieldCheckinPoliciesQuery` → `FieldCheckinPolicyItem[]`, `GetActiveFieldCheckinPolicyQuery` → `Result<FieldCheckinPolicyItem>`.
  - HTTP routes: `POST /api/v3/system-admin/field-checkin-policies` (`201`), `GET /api/v3/system-admin/field-checkin-policies` (`200`), `GET /api/v3/system-admin/field-checkin-policies/active` (`200` / `409 FIELD_CHECKIN_POLICY_NOT_CONFIGURED`).

- [ ] **Step 1: Tạo `FieldCheckinErrors.cs`**
  - Định nghĩa đủ 15 hằng số mã lỗi & factory method trả đúng `AppError.Conflict` (`409`) hoặc `AppError.Validation` (`422`) khớp bảng Mục 6 của Spec (`PolicyNotConfigured`, `FieldCheckinRequired`, `ChallengeInvalid`, `LimitReached`, `FarmLocationNotConfigured`, `OperationConflict`, `CaptureGateClosed`, `StageUnsupported`, `ImageInvalid`, `HashMismatch`, `TimeSkew`, `CapturedBeforeChallenge`, `MockLocationRejected`, `GpsAccuracyTooLow`, `OutOfRange`).

- [ ] **Step 2: Mở rộng `IBusinessPolicyRepository` và `BusinessPolicyRepository`**
  - Thêm 4 phương thức (theo đúng mẫu `ManagerFlightDeadlinePolicy`):
    - `GetLatestFieldCheckinPolicyAsync`
    - `GetEffectiveFieldCheckinPolicyAsync(DateTimeOffset evaluatedAt, CancellationToken)`
    - `GetFieldCheckinPolicyByIdAsync(Guid id, CancellationToken)`
    - `AddFieldCheckinPolicy(FieldCheckinPolicy policy)`

- [ ] **Step 3: Triển khai MediatR Feature `FieldCheckinPolicies` & Queries trong `CommercialPolicyQueries.cs`**
  - `FieldCheckinPolicyContracts.cs`: `PublishFieldCheckinPolicyCommand`, `PublishFieldCheckinPolicyResponse`, `GetFieldCheckinPoliciesQuery`, `GetActiveFieldCheckinPolicyQuery`, `FieldCheckinPolicyItem`.
  - `PublishFieldCheckinPolicyCommandValidator.cs`: kiểm tra toàn bộ bounds của 11 cấu hình + `ReasonCode` + `ExpectedLatestVersion`.
  - `PublishFieldCheckinPolicyCommandHandler.cs`: chạy trong `unitOfWork.ExecuteInTransactionAsync` + `AcquireBusinessPolicyWriteLockAsync`, kiểm tra `ExpectedLatestVersion`, gọi `latestPolicy.Close(now)` nếu đang mở, thêm bản mới, ghi `auditWriter.AddSystemAdminAction(..., "FieldCheckinPolicy", newPolicy.Id, "PUBLISH_FIELD_CHECKIN_POLICY", oldData, newData, now)`.
  - `CommercialPolicyQueries.cs`: thêm handler cho `GetFieldCheckinPoliciesQuery` và `GetActiveFieldCheckinPolicyQuery` (trả `FieldCheckinErrors.PolicyNotConfigured()` nếu chưa có bản `EffectiveTo == null`).

- [ ] **Step 4: Tạo `V3FieldCheckinContracts.cs` & `V3SystemAdminFieldCheckinPoliciesController.cs`**
  - `V3FieldCheckinContracts.cs`:
    - `PublishFieldCheckinPolicyApiRequest` (mọi validation attribute đặt trên `[param: ...]`).
    - `SubmitCaptureFieldCheckinFormRequest` (class dùng `[FromForm]` cho multipart upload ở Task 5, gồm `IFormFile? File`, `string? Nonce`, `Guid? OperationId`, `string? Sha256`, `double? Latitude`, `double? Longitude`, `double? HorizontalAccuracyMeters`, `bool? IsMockLocationDetected`, `DateTimeOffset? DeviceCapturedAt`, `string? ClientPlatform`, `string? DeviceModel`, `string? Stage`, `string? Note`).
  - `V3SystemAdminFieldCheckinPoliciesController.cs`: `[Route("api/v3/system-admin/field-checkin-policies")]`, `[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]`, 3 action `PublishPolicy`, `ListPolicies`, `GetActivePolicy`.

- [ ] **Step 5: Xác minh biên dịch Task 2**
  - Chạy `docker run ... dotnet build backend/AgriDrone.sln --no-restore --nologo` → xác nhận `0 Warning(s), 0 Error(s)`.

---

### Task 3: MinIO Field Evidence Storage (`ICaptureFieldEvidenceStorage`)

**Files:**
- Create: `backend/src/BuildingBlocks/AgriDrone.SharedKernel/Application/Abstractions/ICaptureFieldEvidenceStorage.cs`
- Create: `backend/src/Integrations/AgriDrone.Integrations.Media/CaptureFieldEvidenceStorage.cs`
- Modify: `backend/src/Integrations/AgriDrone.Integrations.Media/DependencyInjection.cs`
- Test: `backend/tests/AgriDrone.UnitTests/Integrations/CaptureFieldEvidenceStorageTests.cs`

**Interfaces:**
- Consumes: `IObjectStorage`, `IObjectStorageWriter`, `MinioStorageOptions`, `ILogger<CaptureFieldEvidenceStorage>`.
- Produces:
  ```csharp
  public interface ICaptureFieldEvidenceStorage
  {
      Task<Result<CaptureFieldEvidenceUploadResult>> UploadAsync(
          Guid tenantId,
          Guid orderId,
          Guid attemptId,
          Stream content,
          string expectedSha256,
          int maxFileSizeBytes,
          CancellationToken cancellationToken = default);

      Task<bool> ExistsAsync(
          Guid tenantId,
          Guid orderId,
          Guid attemptId,
          string reference,
          int maxFileSizeBytes,
          CancellationToken cancellationToken = default);

      Task DeleteBestEffortAsync(
          string reference,
          CancellationToken cancellationToken = default);

      Task<Uri> GetDownloadUriAsync(
          string reference,
          CancellationToken cancellationToken = default);
  }
  ```

- [ ] **Step 1: Tạo `ICaptureFieldEvidenceStorage.cs` trong `SharedKernel/Application/Abstractions/`**
  - Trả về `Result<CaptureFieldEvidenceUploadResult>` (hoặc `CaptureFieldEvidenceUploadResult(string ObjectKey, string ContentType, long FileSizeBytes, string Sha256)`) để phân biệt rõ 2 lỗi nghiệp vụ mà không dùng exception control-flow:
    - `FIELD_CHECKIN_IMAGE_INVALID` (rỗng, > `maxFileSizeBytes`, không phải magic bytes JPEG/PNG)
    - `FIELD_CHECKIN_HASH_MISMATCH` (`expectedSha256` không khớp `Convert.ToHexStringLower(SHA256.HashData(bytes))`)

- [ ] **Step 2: Triển khai `CaptureFieldEvidenceStorage.cs` & đăng ký DI**
  - Đọc stream vào `MemoryStream` có kiểm tra giới hạn vượt `maxFileSizeBytes + 1` (tránh cấp phát RAM vô hạn nếu client đẩy file lớn).
  - Kiểm tra magic bytes thật: chỉ chấp nhận PNG (`89 50 4E 47 0D 0A 1A 0A` → `image/png`, `.png`) và JPEG (`FF D8 FF` → `image/jpeg`, `.jpg`). Từ chối PDF/mọi định dạng khác.
  - Tính `SHA256.HashData(bytes)` dạng lowercase hex 64 ký tự và so sánh hằng thời gian/chính xác với `expectedSha256.Trim().ToLowerInvariant()`. Fail trước khi gọi `writer.UploadAsync(...)`.
  - Prefix: `minio://{options.Value.Bucket}/capture-field-evidence/{tenantId:D}/{orderId:D}/{attemptId:D}/{Guid.NewGuid():N}{extension}`.
  - `ExistsAsync`: kiểm tra prefix + không chứa `..` + đuôi `.jpg`/`.png` + `storage.GetInfoAsync(...)` có `FileSizeBytes` trong `(0, maxFileSizeBytes]`.
  - `DeleteBestEffortAsync`: bọc `try/catch` gọi `storage.DeleteAsync(reference, cancellationToken)`, nếu lỗi chỉ `logger.LogWarning(...)` không ném exception ra ngoài.
  - `GetDownloadUriAsync`: gọi `storage.CreateDownloadUriAsync(reference, TimeSpan.FromMinutes(10), cancellationToken)`.
  - Đăng ký `services.AddSingleton<ICaptureFieldEvidenceStorage, CaptureFieldEvidenceStorage>();` trong `Integrations.Media/DependencyInjection.cs`.

- [ ] **Step 3: Viết Unit Tests `CaptureFieldEvidenceStorageTests.cs` (Review Focus #3 & #4)**
  - `UploadAcceptsValidJpegAndPngWithMatchingSha256`
  - `UploadRejectsPdfAndSpoofedBytesWithoutCallingObjectStorageWriter` (**Review Focus #4**)
  - `UploadRejectsOversizedPayloadBasedOnPolicyLimit` (**Review Focus #4**)
  - `UploadRejectsMismatchedSha256BeforeUploadingToMinio` (**Review Focus #4**)
  - `DeleteBestEffortSwallowsStorageExceptionAndLogsWarning` (**Review Focus #3**)

- [ ] **Step 4: Xác minh biên dịch Task 3**
  - Chạy `docker run ... dotnet build backend/AgriDrone.sln --no-restore --nologo` → xác nhận `0 Warning(s), 0 Error(s)`.

---

### Task 4: `CaptureFieldCheckinCoordinator`, `StartFlightAsync` Hard Gate & Test Harness Seeding

**Files:**
- Create: `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Orders/ICaptureFieldCheckinCoordinator.cs`
- Create: `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/CaptureFieldCheckinCoordinator.cs`
- Modify: `backend/src/BuildingBlocks/AgriDrone.Database/DependencyInjection.cs`
- Modify: `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureExecutionCoordinator.cs`
- Modify: `backend/tests/AgriDrone.IntegrationTests/V303H2IntegrationTestBase.cs`
- Modify: `backend/tests/AgriDrone.IntegrationTests/HttpApi/ApiHttpTestBase.cs`
- Test: `backend/tests/AgriDrone.IntegrationTests/V3FieldCheckinIntegrationTests.cs`

**Interfaces:**
- Consumes: `FieldCheckinPolicy`, `CaptureFieldCheckinChallenge`, `CaptureFieldEvidence` (Task 1), `FieldCheckinErrors` (Task 2), `ICaptureFieldEvidenceStorage` (Task 3).
- Produces:
  ```csharp
  public interface ICaptureFieldCheckinCoordinator
  {
      Task<Result<FieldCheckinChallengeView>> IssueChallengeAsync(
          Guid orderId,
          Guid attemptId,
          CancellationToken cancellationToken = default);

      Task<Result<CaptureFieldEvidenceView>> SubmitFieldCheckinAsync(
          SubmitFieldCheckinInput input,
          CancellationToken cancellationToken = default);

      Task<Result<IReadOnlyList<CaptureFieldEvidenceView>>> GetAttemptEvidencesAsync(
          Guid orderId,
          Guid attemptId,
          CancellationToken cancellationToken = default);

      Task<Result<IReadOnlyList<CaptureFieldEvidenceView>>> GetOrderEvidencesAsync(
          Guid orderId,
          CancellationToken cancellationToken = default);

      Task<Result<Uri>> GetEvidenceDownloadUriAsync(
          Guid orderId,
          Guid? attemptId,
          Guid evidenceId,
          CancellationToken cancellationToken = default);
  }
  ```

- [ ] **Step 1: Tạo `ICaptureFieldCheckinCoordinator.cs` trong `Modules.Surveys/Application/Abstractions/Orders/`**
  - Định nghĩa `SubmitFieldCheckinInput`, `FieldCheckinChallengeView` (khớp JSON Mục 5.2.1 của Spec), `CaptureFieldEvidenceView` (khớp JSON Mục 5.2.2 của Spec) và `ICaptureFieldCheckinCoordinator`.

- [ ] **Step 2: Triển khai `CaptureFieldCheckinCoordinator.cs` & đăng ký DI trong `AgriDrone.Database`**
  - **Helper giải quyết vị trí nông trại bằng PostGIS (`ResolveFarmDistanceReferenceAsync` & `ComputeDistanceToFarmAsync`)**:
    - Ưu tiên 1: `farm.farm_boundaries` (`farm_id = @farmId AND status = 'APPROVED'::system.farm_boundary_status`) → `APPROVED_BOUNDARY`, `allowedRadius = policy.FarmBufferMeters`.
    - Ưu tiên 2: `farm.farms.boundary IS NOT NULL` → `FARM_POLYGON`, `allowedRadius = policy.FarmBufferMeters`.
    - Ưu tiên 3: `farm.farms.center_point IS NOT NULL` → `FARM_CENTER_AREA`, `farmEquivalentRadius = areaHectares > 0 ? Math.Sqrt((double)areaHectares * 10000.0 / Math.PI) : 0`, `allowedRadius = Math.Max(policy.FarmBufferMeters, farmEquivalentRadius + policy.FarmBufferMeters)`.
    - Nếu cả 3 đều `NULL` → trả `FieldCheckinErrors.FarmLocationNotConfigured()` (`409`).
    - Tính khoảng cách trực tiếp bằng PostGIS `ST_Distance(ST_SetSRID(ST_MakePoint(@lng, @lat), 4326)::geography, target_geom::geography)`.
  - **`IssueChallengeAsync`**:
    - Mở TX theo thứ tự **ADR 0020**: **Rank 0** `field_checkin_policies FOR SHARE` → **Rank 1** `system_manager_profiles` / `farm_manager_assignments FOR SHARE` (kiểm tra active Manager được gán đơn & không có assignment `ASSIGNED` chưa accept) → **Rank 2** `survey_orders FOR SHARE` → `capture_attempts FOR SHARE`.
    - Kiểm tra `order.Scope == V3`, `order.Status == ReadyForCapture`, `attempt.Status ∈ {Planned, PreflightReady}`, `SurveyAppointment` (`DiseaseCapture` nếu `MappingSourceAttemptId.HasValue`, ngược lại `Capture`) đang `Confirmed` với `now >= ProposedStartAt && now < ProposedEndAt`, và `obligation.IsSatisfied == true`.
    - Kiểm tra farm location tồn tại (`ResolveFarmDistanceReferenceAsync`) & đếm `existingEvidenceCount`.
    - Nếu đã có challenge chưa dùng của `(attemptId, managerProfileId)` thỏa `challenge.CanReuse(now, policy.ChallengeReuseMinRemainingSeconds)` → trả `reused: true`; ngược lại tạo mới với 32 bytes random hex (`Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))`), `expiresAt = now.AddSeconds(policy.ChallengeTtlSeconds)`, lưu DB và trả `reused: false`.
  - **`SubmitFieldCheckinAsync`**:
    - Validate input sơ bộ (`stage` chỉ nhận `PRE_FLIGHT_CHECKIN` ở MVP → `422 FIELD_CHECKIN_STAGE_UNSUPPORTED`; `clientPlatform` normalize `ANDROID`/`IOS`; tọa độ, accuracy, `operationId`, `sha256`).
    - Pre-check ngoài TX (trước khi upload MinIO):
      1. Đọc active `FieldCheckinPolicy` (`409 FIELD_CHECKIN_POLICY_NOT_CONFIGURED`).
      2. Kiểm tra idempotency replay `(attemptId, operationId)` → nếu khớp `sha256` & `stage` trả `200 OK` (`isReplay = true`) không chạm MinIO; khác trả `409 OPERATION_CONFLICT`.
      3. Kiểm tra auth Manager, trạng thái đơn/attempt, ngày hẹn + tiền cọc (`409 CAPTURE_GATE_CLOSED`), giới hạn ảnh (`409 FIELD_CHECKIN_LIMIT_REACHED`), challenge hợp lệ (`409 FIELD_CHECKIN_CHALLENGE_INVALID`).
      4. Kiểm tra `IsTimeSkewInvalid` (`422 FIELD_CHECKIN_TIME_SKEW`) và `IsCapturedBeforeChallenge` (`422 FIELD_CHECKIN_CAPTURED_BEFORE_CHALLENGE`).
      5. Kiểm tra `isMockLocationDetected` (`422 FIELD_CHECKIN_MOCK_LOCATION_REJECTED`) và `horizontalAccuracyMeters > policy.MaxGpsAccuracyMeters` (`422 FIELD_CHECKIN_GPS_ACCURACY_TOO_LOW`).
      6. Tính khoảng cách PostGIS; nếu `distance > allowedRadius` và `policy.OutOfRangeMode == StrictReject` → trả `422 FIELD_CHECKIN_OUT_OF_RANGE` (không tiêu thụ nonce, không upload MinIO).
    - Gọi `evidenceStorage.UploadAsync(order.TenantId, orderId, attemptId, input.FileStream, input.Sha256, policy.MaxFileSizeBytes, ct)`.
    - Mở TX theo đúng thứ tự **ADR 0020** (`Rank 0 Policy FOR SHARE` → `Rank 1 Manager FOR SHARE` → `Rank 2 Order FOR UPDATE` → `Attempt FOR SHARE` → `Challenge FOR UPDATE`):
      - Re-check replay `(attemptId, operationId)`, re-check `challenge.ConsumedAt == null && now <= challenge.ExpiresAt`, re-check count `< policy.MaxEvidencesPerStagePerAttempt`, re-check order/attempt status & gate.
      - Nếu bất kỳ re-check nào fail hoặc xảy ra exception/conflict → rollback TX **và** gọi `await evidenceStorage.DeleteBestEffortAsync(uploaded.ObjectKey, CancellationToken.None)` trước khi trả Failure!
      - Ngược lại: tạo `CaptureFieldEvidence` (`ExifCapturedAt: null`, `PolicyVersionId: policy.Id`), gọi `challenge.Consume(evidence.Id, now)`, thêm `AuditLog.ForUserAction(..., "CAPTURE_FIELD_CHECKIN_RECORDED", ...)`, `SaveChangesAsync`.
      - Nếu `verificationStatus == FlaggedOutOfRange` → gọi `notification.publish_order_notice(orderId, 'CAPTURE_FIELD_CHECKIN_FLAGGED', ..., ARRAY['ADMIN'], ...)`.
      - Gọi `pg_notify('agridrone_survey_changed', 'SURVEY_ORDER:{orderId:D}')` (SSE realtime), `Commit`.
  - **Read & Download methods (`GetAttemptEvidencesAsync`, `GetOrderEvidencesAsync`, `GetEvidenceDownloadUriAsync`)**:
    - Active `SYSTEM_ADMIN` đọc mọi đơn V3; active `SYSTEM_MANAGER` chỉ đọc đơn mình được phân công (hiện tại hoặc lịch sử assignment).
    - `GetEvidenceDownloadUriAsync` xác thực `evidenceStorage.ExistsAsync(...)` trước khi trả `GetDownloadUriAsync(...)`.
  - Đăng ký `services.AddScoped<ICaptureFieldCheckinCoordinator, CaptureFieldCheckinCoordinator>();` trong `AgriDrone.Database/DependencyInjection.cs`.

- [ ] **Step 3: Gắn chốt chặn cứng trong `SurveyCaptureExecutionCoordinator.StartFlightAsync`**
  - Tại đầu `StartFlightAsync` (**Rank 0**, TRƯỚC `LockOrderAsync`):
    - Truy vấn `SELECT p.* FROM survey.field_checkin_policies p WHERE p.effective_to IS NULL ORDER BY p.version_number DESC LIMIT 1 FOR SHARE OF p`.
    - Nếu `null` → `return StartFailure("FIELD_CHECKIN_POLICY_NOT_CONFIGURED", "Chưa có chính sách xác minh hiện trường (FieldCheckinPolicy) đang hiệu lực.");`.
  - Ngay sau khối kiểm tra `PREFLIGHT_OR_DRONE_NOT_READY`:
    - Nếu `fieldCheckinPolicy.RequireForStartFlight` → kiểm tra tồn tại `CaptureFieldEvidence` với `CaptureAttemptId == attempt.Id && Stage == PreFlightCheckin && (Verified || FlaggedOutOfRange)`. Nếu không có → `return StartFailure("FIELD_CHECKIN_REQUIRED", "Cần hoàn tất check-in chụp ảnh hiện trường kèm vị trí GPS trên ứng dụng Mobile trước khi bắt đầu bay.");`.

- [ ] **Step 4: Cập nhật Test Harness Seeding & viết `V3FieldCheckinIntegrationTests.cs` (sẵn sàng cho V3-10)**
  - Cập nhật `V303H2IntegrationTestBase.SeedV3OrderGraphAsync` và `ApiHttpTestBase.SeedOrderGraphAsync` / `EnsureFullActivationBundleAsync`: seed 1 dòng `survey.field_checkin_policies` mặc định (`require_for_start_flight = FALSE`, các ngưỡng chuẩn 300/60/true/300/60/150/300/STRICT_REJECT/3/5242880) khi bảng chưa có bản active → bảo toàn 100% các bài test `StartFlightAsync` hiện hữu.
  - Tạo `backend/tests/AgriDrone.IntegrationTests/V3FieldCheckinIntegrationTests.cs` bao phủ đủ 5 mục **Review Focus**:
    1. Fail-closed khi chưa có `FieldCheckinPolicy`; Admin ban hành policy v1 (`RequireForStartFlight = true`) → `StartFlightAsync` bị chặn `FIELD_CHECKIN_REQUIRED`.
    2. Xin challenge (tái dùng khi còn hạn > 60s), chặn ảnh chụp trước `issuedAt` khi `EnforceCapturedAfterChallenge = true` (`FIELD_CHECKIN_CAPTURED_BEFORE_CHALLENGE`), và cho phép khi Admin ban hành v2 với `EnforceCapturedAfterChallenge = false`.
    3. Fallback tọa độ `APPROVED_BOUNDARY` → `FARM_POLYGON` → `FARM_CENTER_AREA` → `409 FARM_LOCATION_NOT_CONFIGURED`; `STRICT_REJECT` vs `FLAG_FOR_REVIEW`.
    4. Idempotent replay cùng `operationId` (`200 OK`, không upload lại MinIO), khác payload (`409 OPERATION_CONFLICT`), race 2 request cùng nonce (1 thành công, 1 trả `409` và gọi delete MinIO), đạt trần `MaxEvidencesPerStagePerAttempt` (`409 FIELD_CHECKIN_LIMIT_REACHED`), `stage = POST_FLIGHT` (`422 FIELD_CHECKIN_STAGE_UNSUPPORTED`).
    5. Sau khi check-in hợp lệ → `StartFlightAsync` chuyển `IN_FLIGHT` thành công.

- [ ] **Step 5: Xác minh biên dịch Task 4**
  - Chạy `docker run ... dotnet build backend/AgriDrone.sln --no-restore --nologo` → xác nhận `0 Warning(s), 0 Error(s)`.

---

### Task 5: Manager & Admin API Endpoints, Capture Attempts Enrichment & Documentation

**Files:**
- Modify: `backend/src/AgriDrone.Api/Controllers/V3/V3SystemManagerSurveyOrdersController.cs`
- Modify: `backend/src/AgriDrone.Api/Controllers/V3/V3SystemAdminSurveyOrdersController.cs`
- Modify: `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Orders/GetManagerSurveyOrderCaptureAttempts/GetManagerSurveyOrderCaptureAttemptsQuery.cs`
- Modify: `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureAttemptQueries.cs`
- Modify: `backend/src/AgriDrone.Api/Contracts/Surveys/V3/V3SurveyResultAndInvoiceContracts.cs`
- Modify: `backend/src/AgriDrone.Api/Mapping/V3SurveyResultAndInvoiceMapper.cs`
- Modify: `docs/contracts/survey-business-v3.md`
- Modify: `docs/testing/v3-business-acceptance.md`
- Modify: `PROJECT_MEMORY.md`

**Interfaces:**
- Consumes: `ICaptureFieldCheckinCoordinator` (Task 4), `SubmitCaptureFieldCheckinFormRequest` (Task 2).
- Produces:
  - Manager routes:
    - `POST /api/v3/system-manager/survey-orders/{orderId:guid}/capture-attempts/{attemptId:guid}/field-checkin/challenge` (`200`)
    - `POST /api/v3/system-manager/survey-orders/{orderId:guid}/capture-attempts/{attemptId:guid}/field-checkin` (`201` / `200` khi replay)
    - `GET /api/v3/system-manager/survey-orders/{orderId:guid}/capture-attempts/{attemptId:guid}/field-evidences` (`200`)
    - `GET /api/v3/system-manager/survey-orders/{orderId:guid}/capture-attempts/{attemptId:guid}/field-evidences/{evidenceId:guid}/url` (`200`, `no-store`)
  - Admin routes:
    - `GET /api/v3/system-admin/survey-orders/{orderId:guid}/field-evidences` (`200`)
    - `GET /api/v3/system-admin/survey-orders/{orderId:guid}/field-evidences/{evidenceId:guid}/url` (`200`, `no-store`)
  - Additive fields trên `GET /api/v3/system-manager/survey-orders/{orderId}/capture-attempts`: `hasValidFieldCheckin`, `latestFieldCheckinAt`, `latestFieldCheckinStatus`.

- [ ] **Step 1: Bổ sung 4 endpoint vào `V3SystemManagerSurveyOrdersController.cs`**
  - Tiêm `ICaptureFieldCheckinCoordinator fieldCheckinCoordinator` vào primary constructor (giữ nguyên class-level `[Authorize(Policy = AccessAuthorizationPolicies.SystemManager)]` để thỏa `V3RoleAndTenantIsolationApiTests`).
  - Tại `SubmitFieldCheckin` (`[Consumes("multipart/form-data")]`): kiểm tra trần vật lý `form.File is null || form.File.Length is <= 0 or > 10 * 1024 * 1024` và các field bắt buộc trước khi mở stream gọi coordinator; trả `201 Created` khi `!response.IsReplay` và `200 OK` khi `response.IsReplay`.
  - Tại `GetFieldEvidenceUrl`: gắn `[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]`, trả `{ url = uri.AbsoluteUri }`.

- [ ] **Step 2: Bổ sung 2 endpoint vào `V3SystemAdminSurveyOrdersController.cs`**
  - Tiêm `ICaptureFieldCheckinCoordinator fieldCheckinCoordinator` vào primary constructor.
  - Thêm `GetFieldEvidences` (`GET {orderId:guid}/field-evidences`) và `GetFieldEvidenceUrl` (`GET {orderId:guid}/field-evidences/{evidenceId:guid}/url`, `ResponseCache NoStore`).

- [ ] **Step 3: Bổ sung 3 field tóm tắt lên đủ 3 lớp của API `GET .../capture-attempts` (Review Focus #5)**
  - `ManagerSurveyOrderCaptureAttemptResponse`: thêm 3 trailing optional parameters `bool HasValidFieldCheckin = false`, `DateTimeOffset? LatestFieldCheckinAt = null`, `string? LatestFieldCheckinStatus = null`.
  - `SurveyCaptureAttemptQueries.cs`: batch-query `survey.capture_field_evidences` cho `attemptIds` (chỉ 1 query theo `attemptIds.Contains(...) && Stage == PreFlightCheckin`), nhóm theo `CaptureAttemptId` để lấy bản ghi mới nhất và cờ `HasValidFieldCheckin` (`Verified || FlaggedOutOfRange`).
  - `V3CaptureAttemptApiResponse` & `V3SurveyResultAndInvoiceMapper.ToResponse(...)`: bổ sung và ánh xạ chính xác cả 3 field ra JSON response.

- [ ] **Step 4: Cập nhật tài liệu hợp đồng, nghiệm thu & Memory Bank**
  - `docs/contracts/survey-business-v3.md`: bổ sung **Mục 13 — Xác minh hiện trường từ Mobile (`FieldCheckinPolicy` & `CaptureFieldEvidence`)**.
  - `docs/testing/v3-business-acceptance.md`: bổ sung ca nghiệm thu `V3-T71`–`V3-T76` (chính sách Admin không hard-code, chống ảnh trước nonce, fallback tọa độ nông trại, idempotency/race/MinIO cleanup, chốt chặn `StartFlightAsync`, và 3 field tóm tắt + SSE realtime) chờ chạy tập trung ở V3-10.
  - `PROJECT_MEMORY.md`: cập nhật trạng thái triển khai tính năng Field Check-in Evidence.

- [ ] **Step 5: Kiểm chứng Build tổng cuối cùng**
  - Chạy:
    ```bash
    docker run --rm -v "$PWD":/src -v "$HOME/.nuget/packages":/nuget -w /src mcr.microsoft.com/dotnet/sdk:10.0 dotnet build backend/AgriDrone.sln --no-restore --nologo
    ```
  - Kết quả bắt buộc: **`Build succeeded. 0 Warning(s), 0 Error(s)`** trên toàn bộ 18 project.
  - Lưu ý: không chạy `dotnet test` trong phase code theo `AGENTS.md`.
