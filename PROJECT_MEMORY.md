# AgriDrone Project Memory Bank & Status Tracker

**Repository**: `D:\Project\ProjectMonHoc\DoAn\AgriDrone`  
**Current Active Branch**: `LongTH`  
**Last Updated**: 2027-01-01
**Tech Stack**: .NET 10, C# 14, Clean Architecture, Entity Framework Core, PostgreSQL 17 + PostGIS 3.5, NetTopologySuite, RabbitMQ 4.2.7, Redis 8.8.1, MinIO.

---

## 1. Project Overview & Architecture
AgriDrone là hệ thống quản lý và điều phối dịch vụ khảo sát bay drone cho cây trồng (thanh long, cây ăn trái).
- **Kiến trúc**: Modular Monolith + Clean Architecture + Domain-Driven Design (DDD).
- **Modules cốt lõi**:
  - `AgriDrone.Modules.Surveys`: Quản lý yêu cầu, báo giá, chính sách giá, cọc, lịch hẹn, hợp đồng khảo sát, kết quả và hủy đơn.
  - `AgriDrone.Modules.Missions`: Quản lý drone, phi vụ bay (`DroneMission`), checklist kiểm tra an toàn (`Preflight`), tải media và xử lý AI.
  - `AgriDrone.Modules.Farms`: Quản lý ranh giới trang trại, các phiên bản bản đồ số (`FarmBaseMapVersion`).
  - `AgriDrone.Modules.Plants`: Quản lý định danh cây trồng (`PlantProfile`), biến động cây trồng (`PlantChangeEvent`), phát hiện bệnh (`DiseaseObservation`).
  - `AgriDrone.Modules.Identity`: Quản lý phân quyền, phân công quản lý trang trại (`FarmManagerAssignment`).
  - `AgriDrone.Database`: Shared DbContext (`AgriDroneSchemaDbContext`), điều phối viên nghiệp vụ (`SurveyCaptureExecutionCoordinator`), migrations, outbox processor.

---

## 2. Master Plan Phase Tracker (BE1)

| Phase | Phạm vi nghiệp vụ | Trạng thái | Ghi chú & Exit Gate |
|---|---|---|---|
| **V3-00** | Business rules, traceability, documentation | **[x] Done** | Design locked, ADR 0019/0020 |
| **V3-01** | Policy model, contracts, scope separation | **[x] Done** | Tách MAP/COMBO, First/Follow-up |
| **V3-02** | Catalogue, shared deposit, approval snapshots | **[x] Done** | Published price revisions, deposit policies |
| **V3-03** | Capture execution, funding, re-flight, cancellation | **[x] Done (Code)** | Hoàn thành `03A` → `03H-2` (Commit `16210b3`), `03H-3` handoff |
| **V3-04** | **Mapping, Plant Identity & Spatial Lineage** | **[x] Done (Remediated)** | **G0–G18 closed; E1/S1 migration chain sạch; build 0W/0E; tests deferred to V3-10** |
| **V3-05** | **Combo review, invoice finalization, pole count** | **[x] Done (Code)** | Build 0W/0E tại checkpoint V3-05F. Nghiệm thu runtime ở V3-10. |
| **Identity** | Refresh token, logout và khôi phục phiên frontend | **[>] Backend code** | Đã sửa RT-03/04 sau review, build 0W/0E. Tiếp theo nối FE ở RT-06 và kiểm cookie trên domain đích. Nghiệm thu V3-T44–T48 ở V3-10. |
| **V3-06** | Settlement, atomic release, customer notice | **[>] In Progress (A2.1 Code)** | A2.1 có checkout idempotent, reference SePay lưu trước HTTP, trigger từ invoice và funding cọc. **[→] NEXT** A2.2. |
| **V3-07** | Owner portal, media viewer, comparison | **[ ] Planned** | Historical comparison UI |
| **V3-08** | Claims, refund execution, post-release correction | **[>] In Progress (Admin Claim Window Code)** | Đã xong tách publish/activation `ClaimPolicy`, verify snapshot/release/deadline & docs `V3-T58`–`V3-T60`; còn transfer proofs & V3-10 |
| **V3-09** | Financial reporting, revenue dashboard, Excel | **[>] In Progress** | Có API Admin + Excel/query tháng. Còn nối facts V3-06/08, cutoff và đối soát. |
| **Manager deadline** | Hạn thực hiện theo lịch CAPTURE | **[>] Code** | Build 0W/0E. Đã áp dụng migration local, chờ nghiệm thu V3-10. |
| **V3-10** | **Comprehensive Acceptance, Cutover & Release** | **[ ] Final Gate** | **Toàn bộ Integration Test Suite chạy tập trung tại đây** |

---

## 3. Tóm tắt kết quả Phase V3-03 vừa hoàn thành (Commit `16210b3`)
- **Điều phối viên bay (`SurveyCaptureExecutionCoordinator`)**:
  - Quản lý vòng đời `CaptureAttempt`: `Planned` → `InFlight` → `AwaitingUpload` → `Processing` → `Accepted` / `ReflightRequired`.
  - Checksum & Media thật: `FreezeInputManifestAsync` đọc trực tiếp `MissionMedia`, kiểm tra SHA-256 (64 hex), dung lượng > 0, xác thực với `IObjectStorage.GetInfoAsync`.
  - Bay lại chất lượng (Quality Re-flight): Tạo successor attempt cùng order, không thu thêm cọc.
  - Khi checklist `CAPTURE` không đạt, Manager gọi `POST .../capture-attempts/{attemptId}/preflight-failed` để đóng attempt/Mission chưa bay, đưa lịch về `RESCHEDULE_REQUESTED` và đơn về `AWAITING_APPOINTMENT` trong cùng giao dịch. Giữ cọc và checklist cũ. Lịch đề xuất phải muộn hơn ngày bị hoãn. Sau khi Owner xác nhận, Prepare cấp attempt index và Mission code mới. Build đạt 0 warning, 0 error với SDK 10.0.404. Ca tích hợp chờ V3-10. [Hợp đồng API, mục 3.1](docs/contracts/survey-business-v3.md)
- **Quy trình Thanh toán & Đảo cọc (`ProcessSurveyPaymentEventCommandHandler`)**:
  - Hỗ trợ First vs Follow-up × MAP vs COMBO.
  - Xử lý hoàn trả/chargeback (`SurveyFundingReversal`): ghi nhận fact đảo tiền bất biến, giảm cọc trên `SurveyDepositObligation`, thu hồi readiness về `AwaitingDeposit` nếu chưa bay.
- **Hủy đơn & Hoàn cọc (Cancellation & Refund Cap)**:
  - Phân loại: CustomerBeforeCapture, CustomerAfterAcceptableCapture (yêu cầu Admin + bằng chứng kỹ thuật), OperationalPostponement, ServiceFailure (hoàn 100%).
  - Refund Cap: Khấu trừ `completedRefunds` và `activeReservations`, chặn khi vượt tổng receipt (`REFUND_RECONCILIATION_HOLD`). Review phát hiện cap hủy còn thiếu `SurveyFundingReversal`. Sửa ở A2.2.
  - No-Show: Đối chiếu hạn mức `AllowedFreeNoShowReschedules` (dưới hạn mức -> FreeReschedule, vượt hạn mức -> AdminReviewRequired).
- **Chống xung đột đa luồng & TOCTOU**:
  - Row lock PostgreSQL `FOR SHARE` cho assignment, `FOR UPDATE` cho cancel và revoke handler.
  - Chặn hủy phân công khi có chuyến bay đang thực hiện (`ACTIVE_CAPTURE_IN_FLIGHT`).

---

## 4. Tiến độ Phase V3-04 (Canonical Remediation V2 — Done 2026-11-18)
> **Trạng thái**: Hoàn thành G0–G18. Chủ dự án xác nhận local là database duy nhất; lịch sử migration và backlog local đã đủ để chốt Nhánh A. Migration canonical mới không lẫn phase khác.
> **Nguyên tắc**: Tests NOT RUN (dành tập trung cho V3-10); `dotnet build backend/AgriDrone.sln --no-restore --nologo` đạt 0 Warning, 0 Error.

Các hạng mục đã hoàn thành toàn diện:
1. **Migration Gate M0 — Đã đóng theo Nhánh A**:
   - Chủ dự án xác nhận không có database nào khác ngoài local. Local preflight lúc 11:05 ngày 2026-11-18 (Asia/Bangkok) cho thấy các migration V3-04 cũ chưa từng apply; migration mới nhất local là `20261109071540_Step7EPlantHealthCompletionOutput`.
   - Local V3 backlog: outbox chưa xử lý = 0, inbox chưa hoàn tất = 0; RabbitMQ main/retry/dead queues của `be1-baseline-mapping-candidates-ready-v3` đều 0.
   - Đã loại hai remediation migration cũ `20261116145210` và `20261117050302`. Chain canonical: `20261116131222_V3_04MappingAndPlantIdentity` → `20261118040000_V3_04AddInternalApprovedMapStatus` → `20261118042702_V3_04CanonicalMappingRemediation`.
   - E1 thêm enum ngoài transaction và có `Down` no-op. S1 chỉ chứa scope V3-04, backfill provenance theo expand → exact join → validate → constrain; không có pricing/appointment/post-flight.
   - Generated SQL đã được inspect nhưng không apply database; script preflight read-only giữ tại `docs/operations/v3-04-remediation-preflight.sql`.
2. **Provenance & Metadata Thật**:
   - `MissionPlantGpsPublisher` đọc metadata từ `AiProcessingJob` hoàn thành, sinh deterministic candidate UUIDs v5 từ `jobId + treeId`, loại bỏ mọi GUID / timestamp ngẫu nhiên (`Guid.NewGuid()`, `UtcNow`).
3. **CaptureAttemptId Xuyên suốt**:
   - Lưu `CaptureAttemptId` trong `MappingCandidateBatch`, xác thực đúng order/mission/boundary, truyền sang `SurveyOrderPoleCountSnapshot`, `FarmBaseMapInternallyApprovedV1`, và `FarmBaseMapInternallyApprovedV1Handler`.
4. **Phân định rõ `PlantId` và `PlantProfileId`**:
   - `FarmBaseMapInternalApprovalOrchestrator` tra cứu đúng thứ tự: `targetPlantId` → `Plant` → `targetProfileId` → `PlantProfile`. Không nhầm ID giữa 2 aggregate.
5. **Spatial Policy & True Geodesic Boundary**:
   - `GeodesicSpatialCalculator` và PostGIS geography tính toán mét thực, initial bearing degrees. Tiêu thụ đủ 4 trường tolerances; fails closed nếu thiếu policy hoặc tolerance <= 0.
6. **Xóa Pipeline V3 Khỏi Runtime**:
   - Xóa bỏ hoàn toàn `BaselineMappingCandidatesReadyV3Handler` và `BaselineMappingCandidatesReadyV3Processor` khỏi DI và codebase.
7. **Khóa DB Invariants & Restrict FKs**:
   - Check constraint `ck_farm_base_map_versions_lineage`, `ck_survey_order_pole_count_snapshot_items_acceptance`.
   - Unique filtered index `(tenant_id, farm_id)` cho baseline (`is_baseline=true`) và draft (`status='DRAFT'`).
   - Unique filtered index `uq_plants_farm_plant_profile` trên `(farm_id, plant_profile_id)`.
   - Restrict toàn bộ FK snapshot evidence (`MappingCandidateBatch`, `PlantProfile`, `MappingCandidate`).
8. **Bảo toàn Semantics Nội bộ (Zero Published Trong V3-04)**:
   - `FarmBaseMapInternalApprovalOrchestrator` chỉ phê duyệt nội bộ (`InternalApproved`), không gán các trường mang nghĩa Published.
   - `DroneMission` ghi nhận `InternallyApprovedMapVersionId` và `MapInternallyApprovedAt` với outcome-based method (`DroneMissionApprovalOutcome`), không chạm `PublishedMapVersionId`/`MapPublishedAt`.
9. **Verification cuối**:
   - Sửa ba filtered index baseline/draft/published thành ba EF model-index name riêng, tránh EF ghi đè metadata khi cùng dùng `(TenantId, FarmId)`.
   - `SurveyPayments:Enabled` ở Development đã trả về `false`, giữ fail-closed đến V3-10.
   - Static scans đạt; `dotnet build backend/AgriDrone.sln --no-restore --nologo` đạt 0 Warning, 0 Error.
   - **TESTS NOT RUN — deferred to V3-10**.

---

## 5. Tiến độ Phase V3-05 (Combo Review, Invoice Finalization, Pole Count — In Progress 2026-11-23)
> **Trạng thái**: Đã hoàn thành và gia cố toàn diện **V3-05A** và **V3-05B** (giải quyết triệt để 9 vấn đề kiến trúc/database review và hoàn tất 8 mục trong Checklist sửa và xác nhận cuối cùng C1–C8). Source Verified / Build Clean, DB Acceptance Pending (deferred to V3-10).

Các hạng mục cốt lõi đã hoàn thành trong V3-05A & V3-05B:
1. **Phân tách hoàn toàn MAP/COMBO V3 khỏi Enum Legacy**:
   - Thay thế việc dùng sai `SurveyServiceType` bằng `ServiceCode` (`"MAP"`, `"COMBO"`) và capability `ScreensDisease` boolean trong `SurveyInternalApprovedResultRevision`.
   - Loại bỏ mọi câu cast PostgreSQL enum `system.survey_service_type` trong check constraint và migration.
2. **Khóa quan hệ cùng Order & Lineage tại Database & Aggregate**:
   - Bổ sung composite alternate keys `(Id, SurveyOrderId, TenantId, FarmId)` và `(Id, SurveyOrderId)` cho `SurveyOrderPoleCountSnapshot`, `SurveyInternalApprovedResultRevision`, và `SurveyInvoiceRevision`.
   - Ràng buộc composite foreign keys chặt chẽ giữa Invoice, Result, Snapshot và Order, ngăn chặn triệt để liên kết chéo Order (cross-order reference).
   - Kiểm tra lineage bằng revision tiền nhiệm thật (`currentRevision`, `currentInvoiceRevision`): revision 1 bắt buộc predecessor null, revision > 1 bắt buộc khớp ID tiền nhiệm hiện hành, tăng đúng +1, xử lý giới hạn `int.MaxValue`.
   - Check constraints lineage: `revision_number = 1` bắt buộc `predecessor IS NULL`; `revision_number > 1` bắt buộc có predecessor hợp lệ và khác chính record hiện tại.
3. **Đối chiếu Approved Result với Count Snapshot cụ thể**:
   - `RecordInternalApprovedResult` đối chiếu toàn diện 9 trường context: `OrderId`, `TenantId`, `FarmId`, `MissionId`, `CaptureAttemptId`, `FarmBaseMapVersionId`, `FarmBoundaryVersionId`, `MappingCandidateBatchId`, `PoleCountSnapshotId`.
   - Tự động cập nhật `VerifiedPoleCountSnapshotId` và `VerifiedBillablePoleCount` từ snapshot vào aggregate root `SurveyOrder`.
4. **Bảo vệ toàn diện Provenance GUIDs liên module & Pre-release Correction**:
   - Cấu hình composite foreign keys trong `CrossModuleRelationshipConfiguration` cho `CaptureAttempt`, `DroneMission`, `MappingCandidateBatch`, `FarmBaseMapVersion` (base & baseline), `FarmBoundary`, và `User`.
   - Hỗ trợ mô hình correction nguyên tử trong 1 physical transaction thay cả approval và invoice (bàn giao chi tiết cho V3-05D/E).
5. **Giới hạn tiền tệ & Xử lý Zero-Pole**:
   - Định nghĩa `MaxPersistableAmount = 9_999_999_999_999_999m` (numeric(18,2) VND nguyên).
   - Kiểm tra độc lập: `PricePerPole > 0`, nguyên VND và `<= MaxPersistableAmount` (áp dụng ngay cả khi count = 0); `ValidAllocatedDepositNet >= 0`, nguyên và `<= MaxPersistableAmount`.
   - Guard tràn số `TotalAmount.Overflow` trước khi nhân.
   - Zero-Pole ngoại lệ bắt buộc phải có `ZeroPoleApprovedBy`, `ZeroPoleReasonCode` (1..64 ký tự), và `ZeroPoleEvidenceReference` (1..500 ký tự).
6. **Canonicalization dùng chung cho Fingerprint, Factory và Replay**:
   - Sử dụng `Utf8JsonWriter` để tuần tự hóa SHA-256 evidence fingerprint có cấu trúc, loại bỏ nguy cơ injection dấu phân cách `|`.
   - Ép kiểu số nguyên VND sang `(long)` khi ghi JSON để đảm bảo token thống nhất (`1000m` và `1000.00m` sinh cùng bytes).
   - Chuẩn hóa timestamp UTC về microsecond precision (`(ticks / 10L) * 10L`) định dạng `"yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'"` cho `ReviewedAt`, `FinalizedAt`, `SupersededAt` và lưu chính giá trị đã chuẩn hóa.
7. **Đồng bộ toàn diện Persistence, Migrations & Designer Model**:
   - Migration `20261122150000_V3_05ComboReviewAndInvoiceRevisions.cs` bổ sung đầy đủ 20 indexes FK và check constraints, hỗ trợ `Down()` an toàn.
   - Tạo file migration model target `20261122150000_V3_05ComboReviewAndInvoiceRevisions.Designer.cs` chuẩn EF Core convention.
   - `AgriDroneSchemaDbContextModelSnapshot.cs` đồng bộ 100% metadata.
8. **Các hạng mục hoàn thành và remediated trong V3-05C (Nhận COMBO pending — 2026-11-24)**:
   - **Hoàn thành toàn diện 12 tiêu chí V01–V12 (Source verified)**:
     - **V01 / R2 (Nhánh V3 COMBO & Chốt Nguồn Map)**: Tách rẽ nhánh V3 (`mission.Purpose == MissionPurpose.Capture`) trước guard legacy trong `DetectMissionDiseasesCommandHandler`. Chốt capture map qua `bm.id = {mapId}` (bỏ fallback `OR mapId IS NULL`), kiểm tra map `INTERNALLY_APPROVED` hoặc `PUBLISHED` mà không bắt buộc `published_at IS NOT NULL`. MAP và legacy sai scope bị từ chối sạch sẽ.
     - **V02 / R2 (Nguồn Batch Chuẩn Xác)**: Truy vấn mapping batch từ `farm.mapping_candidate_batches` (bỏ schema sai `mapping.` và bỏ fallback `OR mission_id`). Tra cứu exact từ `SurveyOrderPoleCountSnapshot` hoặc `farm.mapping_candidate_batches` theo `survey_order_id` và `capture_attempt_id`.
     - **V03 / R2 (Approved Job Reference Binding)**: Dùng `ApprovedJobReference` định danh đợt xử lý đã duyệt. Bind `approval.ProcessingJobId` từ `survey.capture_input_approvals` vào snapshot `ComboAnalysisProcessingSnapshot`, đối chiếu chặt chẽ `source.ApprovedJobReference == attempt.ProcessingJobReference` tại `ComboAnalysisPendingImport`.
     - **V04 / R2 (Snapshot & Coverage Thật)**: `DetectMissionDiseasesCommandHandler` resolve approval trước inference; đọc exact raw images active (`MediaRole == RawImage && StorageStatus == Active && DeletedAt == null`); lưu `AiProcessingJob.Id` riêng với `ApprovedJobReference`, exact manifest binding, metadata tọa độ/nhãn/confidence và `plant_profile_id`.
     - **V05 / R3 (Replay với Serializer & Deterministic Handoff)**: `MissionComboAnalysisPublisher` inject `IIntegrationMessageSerializer`, deserialize `existing.Body` (`byte[]`) để kiểm tra actor, jobId, sourceRevision, mission, farm, order, schema version và trả `HandoffId` gốc; so sánh revision khớp snapshot; sinh `HandoffId` tất định qua RFC 4122 UUIDv5; dùng `job.CompletedAt` bất biến cho `ProducedAt`.
     - **V06 / R4 (Replay First & Active Attempt theo Filter Index)**: Di chuyển dedup replay lên đầu dưới Order lock (Rank 2); loại bỏ hoàn toàn `CurrentCaptureAttemptId`; resolve active attempt bằng filter `status IN ('PLANNED', 'PREFLIGHT_READY', 'IN_FLIGHT', 'AWAITING_UPLOAD', 'UPLOADED', 'PROCESSING')` của index `uq_capture_attempts_active_order`; yêu cầu Order và active attempt cùng `Processing`, recheck `attempt.MissionId`.
     - **V07 / R4 (FindingId trong Membership, Pairing & Spatial Boundary)**: Bổ sung `FindingId` vào `ProposedDiseaseZoneMembershipV1` và `ComboPendingZoneMembershipDto`; cập nhật validator, fingerprint và importer; kiểm tra zone membership trỏ tới finding trong batch; validate polygon closed; xác thực candidate-profile pairs qua snapshot items; blocking count và reasons suy ra từ cùng danh sách.
     - **V08 / R2–R5 (Lineage Bất Biến)**: Lineage chốt theo active attempt; root revision 1 không predecessor; successor có supersedesHandoffId và revision tăng; từ chối fork (`LineageForkConflict`).
     - **V09 / R1, R4 (Strict JSON & Canonical Fingerprint)**: `ComboAnalysisReadyV1Processor` kiểm tra strict root object, từ chối duplicate properties mọi cấp; `ComboAnalysisV1Fingerprint` chuẩn hóa canonical UTF-8 JSON deterministic; handler kiểm tra tenant context và fingerprint trước ACK.
     - **V10 / R5 (Composite Alternate Key & FK 4 Cột)**: Alternate key `(id, survey_order_id, tenant_id, farm_id)` trên `SurveyComboImportBatch`; FK 4 cột từ `SurveyInternalApprovedResultRevision` tới batch với `Restrict`; migration `20261123140000_V3_05CComboAnalysisPendingImport` và `AgriDroneSchemaDbContextModelSnapshot` đồng bộ 100%.
     - **V11 / R6 (Read Port Handoff V3-05D)**: `SurveyComboPendingReadPort` lọc pending batch theo active attempt (`uq_capture_attempts_active_order`), loại bỏ batch mồ côi của attempt cũ sau re-flight; tìm single lineage head; map đầy đủ `Geometry`, `GuidanceCandidates`, `Memberships` (kèm `FindingId`), và `BlockingReasons`; scoped `GetBatchByIdAsync` theo orderId.
     - **V12 / R7 (Docs & Memory Gate Closed)**: Cập nhật kế hoạch và tài liệu; source gate đóng với `Source verified`; runtime/acceptance tests được bảo lưu tại V3-10 theo quy định dự án.
   - **Hoàn thành 100% bốn điều kiện remediation M1–M4 và Checklist sửa bản hiện tại (F01–F06)**:
     - **M1 / F01 / F03 (Persist Manifest Files & Exact Input Subset)**: `CaptureInputManifestFile` lưu bất biến `(manifest_id, media_asset_id, sha256, size_bytes, media_role)` trong `FreezeInputManifestAsync`. `ComboAnalysisPendingImport` sửa compile pattern `source.InputMediaIds is not { Count: > 0 } inputIds`, kiểm tra manifest status `Approved`, bắt buộc có frozen files, loại bỏ ID trùng lặp, dùng `inputSet.SetEquals(frozenSet)` để bắt cả thiếu và thừa input media. `DetectMissionDiseasesCommandHandler` dựng danh sách ảnh phân tích chính xác từ subset `RawImage` của manifest files đã freeze, kiểm tra tính đầy đủ, SHA-256 và size trước khi inference.
     - **M2 / F03 (Consumer Binding Chặt Chẽ & Context Bất Biến)**: `ComboAnalysisPendingImport` bắt buộc có `InputApprovalId`, `InputManifestId`, `InputManifestHash`; load exact approval/manifest; đối chiếu `attempt.InputApprovalReference`, `attempt.ProcessingJobReference`, `source.ApprovedJobReference` và tập file input với approved manifest files. `DetectMissionDiseasesCommandHandler` giữ một immutable record `V3ComboInferenceContext`, bỏ subquery raw SQL `ORDER BY approved_at DESC LIMIT 1`, commit revalidate đúng snapshot ID và approval ban đầu.
     - **M3 / F02 / F04 (Khóa Nguồn Mapping Snapshot, NTS Topology Zones & Schema Chuẩn)**: Xóa hoàn toàn fallback sang `farm.mapping_candidate_batches`. Trong `DetectMissionDiseasesCommandHandler`, xóa bỏ `mapping_kind` và `status = 'APPROVED'` khỏi bảng `survey.survey_order_pole_count_snapshots` (đúng 100% schema entity). Query `MappingKind` và `Status` từ bảng `farm.mapping_candidate_batches` dựa trên `snapshot.MappingCandidateBatchId`, yêu cầu status `Approved` và parse typed enum. Bỏ `?? []` tại publisher, yêu cầu `comboSnapshot.DiseaseZones is not null`; writer xác nhận collection `DiseaseZones: []`. Importer kiểm tra topology polygon bằng NetTopologySuite (`zonePolygon.IsValid`) và kiểm `zonePolygon.Covers(findingPoint)`.
     - **M4 / F05 / F06 (Persist Structured Blocking Items JSONB & Read Port Validation)**: `ComboAnalysisPendingImport` tạo tập `ComboPendingBlockingItem` ổn định có type, id, code, description; lưu trường JSONB `blocking_items` vào `SurveyComboImportBatch`; `SurveyComboPendingReadPort` map trực tiếp count và reasons từ `batch.BlockingItems` đã persist, bắt buộc `persistedItems.Count == batch.BlockingCount` và validate JSON shape, xóa bỏ fallback tự dựng lại từ `RawPayload`. Migration `20261123140000_V3_05CComboAnalysisPendingImport.cs`, designer và snapshot đã đồng bộ hoàn hảo. Trace First COMBO và Follow-up COMBO khép kín từ route → frozen input → AI inference → Outbox → Inbox → pending batch → read DTO.
   - **Giải quyết triệt để 3 vấn đề Review P1 (2026-11-24)**:
     - **P1 · F03 (Per-Image Coverage Proof & Phân biệt SKIPPED / SUCCESS)**: FastAPI detector (`models.py`, `main.py`) trả về `image_outcomes: List[ImageInferenceOutcome]` chi tiết `SUCCESS`/`SKIPPED`/`FAILED` cho từng ảnh đầu vào (ảnh ngoài polygon gán `SKIPPED`). .NET Integration (`MetashapeService.cs`) xóa bỏ hoàn toàn fallback tự sinh `SUCCESS` khi thiếu outcome. Handler (`DetectMissionDiseasesCommandHandler.cs`) kiểm tra hai ca riêng trước khi ghi run Completed: (1) response thiếu outcomes hoặc thiếu ảnh; (2) toàn bộ ảnh bị polygon lọc bỏ (all SKIPPED hoặc không có ảnh nào SUCCESS trong ranh giới). Cả hai đều bị chặn với lỗi `DetectDiseases.IncompleteImageCoverage` hoặc `DetectDiseases.ZeroInferenceCoverage`. Lưu `image_outcomes` vào `job.Parameters` JSON để kiểm toán.
     - **P1 · F03 (ADR 0020 Lock Serialization)**: Áp dụng thứ tự khóa nghiêm ngặt: Order (Rank 2 `FOR UPDATE`, kiểm tra status `Processing`) → CaptureAttempt (Rank 7 `FOR UPDATE`, kiểm tra status `PROCESSING`, recheck input approval và job reference) → DroneMission (Rank 8 `FOR UPDATE`) → Approval (Rank 10) → Snapshot (Rank 6). Nếu Order bị hủy (Cancel) hoặc chuyển bay lại (Re-flight) khi detector đang chạy, transaction commit rollback an toàn và ném exception / trả conflict, loại bỏ hoàn toàn TOCTOU.
     - **P1 · F04 (Writer Sinh Proposal Zones Thật Với Phân Cụm Không Gian)**: Writer chỉ đưa findings đủ điều kiện (`isDisease && detection.Confidence >= request.ConfidenceThreshold`) vào danh sách đề xuất zones, loại bỏ hoàn toàn các detection `Healthy`. Helper `BuildProposedDiseaseZones` áp dụng Spatial Clustering (BFS Connected Components với `ClusterMaxDistanceM = 15.0m`) để tách các cụm bệnh cùng nhãn ở xa nhau thành các zones riêng biệt, tính bounding box buffer 3m khép kín 5 điểm cho từng cụm. Tạo `ProposedComboDiseaseZoneV1` với deterministic UUIDv5 `SourceProposalId`, liên kết `Memberships` (finding_id, plant_profile_id, confidence) và `EvidenceMedia` của đúng cụm đó. Gán danh sách proposals thật vào `comboSnapshot.DiseaseZones` (hoặc `[]` khi 0 detections / toàn healthy - confirmed empty).
9. **Các hạng mục đã triển khai trong V3-05D (Manager review và freeze — 2026-11-25)**:
   - **D01 Application Contracts & Handlers** (`Modules/AgriDrone.Modules.Surveys/Application/Features/Results/`): Tạo `GetSurveyResultReviewQuery`, `RecordSurveyComboReviewCommand`, `FreezeSurveyInternalResultCommand`, validators FluentValidation và MediatR handlers lấy actor từ `IExecutionContext`.
   - **D02 Domain & Persistence** (`SurveyComboReviewRevision`, `SurveyResultReviewOperation`, cập nhật `SurveyInternalApprovedResultRevision`): Bổ sung `ComboReviewRevisionId`/`ComboReviewFingerprint` + composite FK 5 cột với check constraint MAP/COMBO; bảng `survey_combo_review_revisions` (append-only, canonical decision fingerprint, unique one-current + predecessor lineage anti-fork) và `survey_result_review_operations` (actor/action/version/operationId replay); migration `20261125000000_V3_05DComboReviewAndInternalFreeze.cs`, Designer và `AgriDroneSchemaDbContextModelSnapshot.cs`.
   - **D03 Read Port & Validation**: Mở rộng `ISurveyComboPendingReadPort`/`SurveyComboPendingReadPort` với `GetPendingBatchForReviewAsync(tenantId, farmId, orderId)` và `GetComboReviewContextAsync` kèm `SurveyExpectedFreezeTokensDto`; validate geometry NTS, PostGIS `ST_Covers` trong `FarmBoundary`, accepted finding memberships covered bởi zone polygon, `SourcedGuidance` hiệu lực theo version & `GuidanceCandidates`, exact blocker keys `(SourceType, SourceId, ReasonCode)`, evidence media thuộc Mission/Tenant/Farm, và negative coverage proof (`HasCompleteComboInputCoverage`).
   - **D04 Transaction Coordinator & DI**: Tạo `ISurveyResultReviewTransaction` & `SurveyResultReviewTransaction` trong `AgriDrone.Database/Surveys/` tuân thủ ADR 0020 (Rank 1 Assignment `FOR SHARE` -> Rank 2 Order `FOR UPDATE` -> Rank 3 Receipt -> Rank 6 Snapshot/Map/Boundary/Batch -> Rank 7 Attempt `FOR UPDATE` -> Rank 8 Mission/Job -> Rank 10 InputApproval/Manifest), gọi `SurveyOrder.RecordInternalApprovedResult` + `CaptureAttempt.AcceptProcessing` nguyên tử trong cùng Serializable transaction (giữ Order ở `Processing` tới V3-05E). Cập nhật `docs/contracts/survey-business-v3.md` mục 6.1. Build `.NET 10` trên container Linux chưa xác minh được do thiếu `dotnet` SDK trong môi trường này (chờ kiểm tra tại môi trường có SDK 10 và V3-10 integration suite).
10. **Các hạng mục đã triển khai & rà soát sau review trong V3-05E (`R05E-01` -> `R05E-05`, 2026-11-25)**:
   - **Domain & Enum (`Surveys.Domain`)**: Bổ sung `SurveyPaymentStatus.Invalidated`, `SurveyPayment.InvalidateForInvoiceCorrection(...)` / `BindInvoiceRevision(...)`; mở rộng `SurveyFundingReceipt` với `SurveyPaymentId`, `InvoiceRevisionId`, `RequiresReconciliation`, `ReconciliationReason` (+ guard bất biến); bổ sung lineage validation cho `SurveyOrderPoleCountSnapshot.Create`; mở rộng `SurveyResultReviewOperation` (`ActionFinalizeInvoice`, `ActionCorrectPreReleaseInvoice`, `InvoiceRevisionId`).
   - **Application (`Surveys/Application/Features/Invoices/` & `Payments/`)**: Tạo `ISurveyInvoiceTransaction`, `FinalizeSurveyOrderInvoiceCommand` & `CorrectSurveyOrderPreReleaseInvoiceCommand` (server-derived `ZeroPoleApprovedBy`, `ExpectedPlantProfileId`, trả thêm `ConfirmedNetReceipts`); cập nhật `ProcessSurveyPaymentEventCommandHandler` (dedup & reference checks trước scope branch, xử lý V3 `Invalidated` `FinalBalance` late receipts ghi immutable `SurveyFundingReceipt` cần đối soát không auto-credit invoice thay thế); writer `FinalBalance` V3 có dependency `BindInvoiceRevision` được bàn giao V3-06.
   - **Persistence & Migration (`AgriDrone.Database` & `Surveys.Infrastructure`)**: Cập nhật `SurveyPaymentConfiguration` (`uq_survey_payments_id_order`), `SurveyFundingReceiptConfiguration` (`ck_survey_funding_receipts_reconciliation`, `ck_survey_funding_receipts_invoice_requires_payment`, composite FKs/indexes), `SurveyResultReviewOperationConfiguration`, `SurveyOrderPoleCountSnapshotConfiguration`, `CrossModuleRelationshipConfiguration`; cập nhật migration `20261125120000_V3_05EInvoiceFinalizationAndCorrection.cs`, `.Designer.cs` và `AgriDroneSchemaDbContextModelSnapshot.cs`.
   - **Transaction & Repository (`SurveyInvoiceTransaction`, `SurveyPaymentProcessingRepository`)**: Sửa lock order đúng ADR 0020 (Rank 1 Actor/Assignment -> Rank 2 Order -> Rank 3 Replay -> Rank 5 Funding/Checkout -> Rank 6 Approval/Count/Invoice/Boundary/Combo -> Rank 7/8 Attempt/Mission, và Order -> DepositObligation -> Payment trong callback repo); tính `ValidAllocatedDepositNet` từ `SurveyFundingAllocation` tách biệt với `ConfirmedNetReceipts` (fail-closed `RefundReconciliationHold` khi thiếu linkage hoặc âm sau reservation); ràng buộc correction với mapping provenance & COMBO review evidence. Cập nhật `docs/contracts/survey-business-v3.md` mục 6.2. Build chuẩn với SDK 10.0.404 đạt 0 warning, 0 error. Runtime integration tests và migration acceptance ở V3-10.
   - **Sửa vòng review tiếp theo** — Correction giữ item `Reject` ngoài yêu cầu và có thể ghi replacement COMBO review, approval và invoice atomically. Reversal mới lưu cash và allocation delta riêng, nối exact funding receipt khi xác định được và giữ fact cần đối soát khi thiếu linkage. Migration tiếp nối `20261125123000_V3_05EFundingReversalReceiptLinkage` giữ dữ liệu cũ. Tạo balance checkout V3 thuộc V3-06.
11. **Các hạng mục đã triển khai trong V3-05F (API, xác minh và bàn giao — 2026-11-25)**:
   - **Application & Read Adapters (`Surveys.Application` & `AgriDrone.Database`)**: Mở rộng `SurveyResultReviewResponse` với `CurrentApprovedResultFingerprint` và cập nhật `SurveyResultReviewTransaction.GetReviewAsync` để đọc lại được review/freeze tokens sau khi `CaptureAttempt` chuyển `Accepted`; thêm `ISurveyInvoiceQueries` / `SurveyInvoiceQueries` (DI `AddAgriDroneDatabase`), `GetManagerSurveyOrderInvoiceQuery` (tokens + funding + open checkouts, trả `409 Invoice.NotFinalized` nếu chưa chốt), và `GetTenantOwnerSurveyOrderInvoiceQuery` (allowlist tối giản, trả `404` khi không khả kiến/chưa chốt, `403` nếu revoked Owner).
   - **API Contracts, Mappers & Controllers (`AgriDrone.Api`)**: Tạo `V3SurveyResultAndInvoiceContracts.cs` & `V3SurveyResultAndInvoiceMapper.cs`; nối 6 route Manager trên `V3SystemManagerSurveyOrdersController` (`GET/POST /result-review*`, `GET/POST /invoice*`) và `GET /invoice` tối giản trên `V3TenantOwnerSurveyOrdersController` (`201 Created` cho revision mới, `200 OK` cho GET và replay `isReplay = true`, ProblemDetails chuẩn).
   - **Owner Security & Legacy Writer Audit**: Đóng rò rỉ dữ liệu V3 chưa phát hành trong `CompareFarmBaseMapsQueryHandler`, `GetFarmBaseMapAnalyticsQueryHandler` (`FarmBaseMapReadAccess` + `CanOwnerReadAsync`) và `GetFarmPlantHealthMapQueryHandler`; bổ sung guard `order.Scope != ContractScope.Legacy` trong `PlantHealthReviewService.AuthorizeAsync`.
   - **Handoff & Acceptance Docs**: Cập nhật `docs/contracts/survey-business-v3.md` (mục 6.3), `docs/plans/v3-07-to-v3-10-owner-claims-reporting-plan.md` (A1->B1/B3 inventory & field contract), và `docs/testing/v3-business-acceptance.md` (`V3-T36`–`V3-T43`).
   - **Sau review V3-05F** — Kiểm quyền GET invoice trên các hàng thực tế. GET Manager và writer dùng chung `SurveyInvoiceFunding` để chặn funding chưa đối soát. Lifecycle kiểm quyền farm và chặn dữ liệu Tenant của trụ V3 hoặc trụ Legacy bị V3 sửa/thay thế trước release. Build chuẩn SDK 10.0.404 đạt 0 warning, 0 error. Nghiệm thu PostgreSQL ở V3-10.
12. **Tiến độ V3-06 & Identity Refresh Token (Plan 1)**:
   - **Identity Refresh Token (`RT-01` → `RT-05` code/build done — 2026-11-25)**: Bổ sung `User.AuthenticationVersion`, `RefreshSession`/`RefreshSessionToken`, `RefreshTokenService` (32B base64url + SHA-256), `RefreshSessionRepository`, migration `20261125170000_IdentityRefreshSessions` + Designer/ModelSnapshot; nối `LoginUser`/`SelectTenant` (`X-AgriDrone-Session: 1`, `auth_version` trong selection token), `RefreshSessionCommandHandler` (lock order `tenant -> user -> membership/roles -> session -> token`, `409 RefreshConflict` khi thua race song song, `401 InvalidRefreshSession` + commit revoke khi token reuse), `LogoutSessionCommandHandler`, thu hồi session khi đổi/reset mật khẩu (`UpdateUserPasswordCommandHandler`, `ResetPasswordCommandHandler`), routes `POST /api/auth/refresh` và `POST /api/auth/logout` kèm CORS/Origin allowlist (`Program.cs`, `appsettings*.json`). Còn bước xác minh origin trên môi trường deploy thực tế và runtime tests tại V3-10.
   - **A2.1 (Code — 2026-11-25)**: Checkout ba bước lưu reference trước HTTP và lưu fingerprint/outcome vào operation receipt bất biến. Migration `20261125124500_V3_06BalanceCheckoutOperations` mở rộng action constraint. Trigger đánh giá release commit cùng chốt/sửa invoice và callback cọc có receipt/reversal hợp lệ trên Order chờ quyết toán. Handler kiểm trigger source và tenant/farm. Coordinator xác minh vai trò `SYSTEM_ADMIN` cho Admin reconciliation. Handoff Plan 2 có `IV3ResultReleaseProofReader` và `IV3FinancialLedgerFactsReader` mặc định fail-closed tới A2.4/A2.5. Nghiệm thu runtime ở V3-10.
   - **V3 Bugfix Hotfixes (2026-11-29)**:
     - **MediaAsset.MarkDeleted**: Thêm `DeletionRequestedAt ??= deletedAt;` để thỏa mãn DB check constraint `ck_media_storage_status`. Chuyển việc xóa MinIO sang chạy sau khi commit DB transaction thành công trong `DeleteMissionMediaCommandHandler` và `SurveyCaptureExecutionCoordinator`.
     - **V3 Enum Mapping in SurveysDbContext (Quality Refund 500 Fix)**: Đăng ký `NpgsqlDataSource` từ DI container vào `SurveysDbContext` (thay vì chỉ dùng `connectionString`), đồng thời khai báo đầy đủ 6 V3 PostgreSQL enums (`SurveyDepositObligationStatus`, `CancellationDecisionKind`, `SurveyRefundOriginKind`, `SurveyRefundObligationStatus`, `CaptureAttemptStatus`, `CaptureInputManifestStatus`) trong `ConfigureSurveysNpgsql`. Khắc phục triệt để lỗi HTTP 500 tại `V3QualityRefundFundingReader.cs:24` khi Owner gửi khiếu nại chất lượng kết quả COMBO (`POST /api/tenant-owner/survey-orders/{orderId}/quality-refunds`). Build kiểm tra 0 Warning, 0 Error.
      - **Manager Reject Capture Quality Endpoint**: Bổ sung endpoint `POST /api/v3/system-manager/survey-orders/{orderId}/capture-attempts/{attemptId}/reject-quality` cho Manager từ chối chất lượng chụp sau khi ghép bản đồ (bước Ranh giới & YOLO). Chuyển `attempt.Status` sang `ReflightRequired` và `order.Status` sang `AwaitingReflightDecision` trong cùng transaction, hủy AI job queued nếu có, bảo toàn toàn bộ ảnh/telemetry/file map cũ làm bằng chứng audit trail. Cho phép FE hiển thị nút "Tạo yêu cầu bay lại" và gọi tiếp `POST /api/v3/system-manager/survey-orders/{orderId}/capture-attempts/{parentAttemptId}/quality-reflights`. Build kiểm tra 0 Warning, 0 Error.
      - **Unique Media Storage Key Isolation (`uq_media_assets_provider_storage_key` Fix)**: Cập nhật `MinioObjectStorage.CreateUploadSessionAsync` để luôn bao gồm `assets/{MediaAssetId}` khi `UploadRevisionId == Guid.Empty` (`tenants/{tenantId}/media/{missionId}/assets/{mediaAssetId}/{fileName}`). Khắc phục triệt để lỗi HTTP 500 (trùng khóa `uq_media_assets_provider_storage_key`, PostgreSQL 23505) khi xóa ảnh hoặc mở lại upload rồi tải lại tệp cùng tên. Giữ nguyên toàn bộ lịch sử bản ghi cũ (soft-deleted) và đảm bảo các tệp mới luôn có khóa lưu trữ độc lập. Build kiểm tra 0 Warning, 0 Error.
   - **Tiếp theo (A2.2 -> A2.6)**: Dùng chung cap hoàn sau reversal trong `SurveyInvoiceFunding.cs` và `SurveyCaptureExecutionCoordinator.cs` (A2.2), route/checkout/callback `FinalBalance` V3 (A2.3), schema & atomic release/notice/window/recognition (A2.4), release-proof/reporting SQL adapters (A2.5).
13. **Cập nhật Chính sách Hủy đơn & Hạn Khiếu nại V3 (2026-12-01 — Ready for `main` / V3-10)**:
   - **Hạn tự hủy của Owner V3 & Vá đường tự hủy sau bay** (`docs/superpowers/plans/2026-12-01-v3-owner-cancellation-cutoff.md`):
     - **Chặn tự hủy sau khi đã bắt đầu bay**: `SurveyCaptureExecutionCoordinator.CancelOrderAsync` kiểm tra lịch sử `CaptureAttempt` có `StartedAt != null` theo `OrderId` (bao gồm COMBO đã bay bản đồ và MAP từng bay lỗi rồi lên lịch lại); trả `ADMIN_DECISION_REQUIRED` để đi luồng xem xét (`202`), giữ `CAPTURE_IN_FLIGHT` khi đang bay.
     - **Cấu hình `OwnerCancellationCutoffHours` (0–168)**: Thêm vào `CancellationPolicy`, `SurveyOrderCommercialSnapshot`, `ResolvedSurveyCommercialSnapshot`, `SurveyCommercialSnapshotResolver`, API Admin (`POST/GET /api/v3/system-admin/commercial-policies/cancellation-policies`, bắt buộc `ownerCancellationCutoffHours` 0–168), và Catalogue V3 (`GetPublicCatalogueV3Query`).
     - **Mốc lịch xác nhận & Tính hạn trong Transaction**: Thêm `SurveyOrder.LastOwnerConfirmedCaptureStartAt` (cập nhật trong `ConfirmSurveyAppointmentCommandHandler` khi Owner xác nhận lịch `CAPTURE` V3) và `OwnerCancellationDeadline.Calculate`. `CancelOrderAsync` trả `409 CANCELLATION_DEADLINE_PASSED` (kèm `cancellationDeadlineAt` trong ProblemDetails) hoặc `409 OWNER_CANCELLATION_SCHEDULE_INCONSISTENT`; `V3TenantOwnerSurveyOrderQueries` trả thêm `CanCancelDirectly`, `CancellationDeadlineAt`, `ProposedAppointmentCancellationDeadlineAt` ở cả danh sách và chi tiết.
     - **Migrations & Handoff**: `20261201060000_V3OwnerCancellationCutoff` (backfill `0`, check `0..168`) và `20261201070000_V3OwnerConfirmedCaptureStart` + `AgriDroneSchemaDbContextModelSnapshot.cs`. Cập nhật `docs/contracts/survey-business-v3.md`, `docs/testing/v3-business-acceptance.md` (`V3-T55`–`V3-T57`), `docs/operations/v3-owner-cancellation-fe-handoff.md`, cùng unit/integration tests (`V3OwnerCancellationCutoffIntegrationTests.cs`, `V303H2CancellationAcceptanceTests.cs`, `V303H2AppointmentRaceTests.cs`, `V303H2CaptureTransactionRaceTests.cs`). Phần nối Web Admin / Owner App bàn giao sang repo client.
   - **Cấu hình hạn khiếu nại hoàn tiền V3 cho System Admin** (`docs/superpowers/plans/2026-12-01-v3-admin-claim-window.md`):
     - **Tách phát hành `ClaimPolicy` khỏi kích hoạt**: `PublishClaimPolicyCommandHandler` bỏ `latestPolicy.CloseAt(now)` khi publish bản mới để bundle đang kích hoạt vẫn tham chiếu được policy cũ trong lúc Admin chuẩn bị bundle mới; nối quy trình publish bundle + activation.
     - **Hợp đồng tra hạn & Kiểm thử**: Cập nhật `TenantOwnerSurveyOrdersController` và `docs/operations/quality-refund-api-flow.md` (`canReport`, `deadlineExclusive`, `v3PublicationId`, quy tắc 7 ngày Legacy); bổ sung unit/architecture/integration tests (`AdminPublishCommercialPolicyTests.cs`, `PublicCatalogueV3Tests.cs`, `SurveyApprovalV3Tests.cs`, `VersionedCommercialPolicyTests.cs`, `SurveyV3ApiEndpointTests.cs`, `V3QualityRefundAndSettlementIntegrationTests.cs`) và bàn giao ca `V3-T58`–`V3-T60` trong `docs/testing/v3-business-acceptance.md`.
   - **Kiểm chứng**: Theo ghi nhận kế hoạch, build `dotnet build backend/AgriDrone.sln --no-restore --nologo` trong image `.NET 10` đạt 0 Warning, 0 Error; toàn bộ ca tích hợp/nghiệm thu (`V3-T55`–`V3-T60`) và áp migration chạy tập trung tại **V3-10**.
14. **Tinh chỉnh 5 nhóm nghiệp vụ V3 cốt lõi (Waves 1–5 — 2026-12-09 — Code Done, Deferred Test to V3-10)**:
   - **Kế hoạch triển khai**: `docs/superpowers/plans/2026-12-09-business-workflows-refinement-plan.md`.
   - **Wave 1 (VN Phone & Activation Auto-Fill)**: Chuẩn hóa SĐT Việt Nam (10–11 chữ số, raw `<= 15`, quy đổi `+84`/`84` -> `0`); bổ sung `PresetFullName` & `PresetPhone` trên `TenantInvitation` (Migration `20261209010000`) để khách `NewCustomer` chỉ cần đặt mật khẩu khi kích hoạt.
   - **Wave 2 (Auto-Gen `TEN-...` & Anti-Duplicate)**: Bỏ bắt buộc nhập `tenantCode` khi submit public survey request; tự sinh mã doanh nghiệp duy nhất khi duyệt đơn; chặn trùng email (`409`) và gắn cảnh báo trùng tên công ty chuẩn hóa cho Admin (Migration `20261209020000`).
   - **Wave 3 (100% Vietnamese Emails)**: 14/14 email templates xuất tiếng Việt UTF-8 theo múi giờ `Asia/Ho_Chi_Minh` (`GMT+7`); bổ sung 9 templates mới & nối Outbox trên 11 điểm phát sự kiện, có fallback người nhận từ `survey_requests`.
   - **Wave 4 (Manager Availability & Checkout Flow)**: Mở rộng `SystemManagerAvailabilityStatus.Busy` (`20261209030000`), vá các truy vấn từng lọc cứng `'AVAILABLE'`; tạo bảng `survey_order_manager_assignments` (`20261209040000`) với các thao tác `Accept`, `Decline`, `Checkout` dưới khóa ADR 0020 Rank 1 -> Rank 2; giải phóng về `Available` khi `Checkout`, `Decline`, `Reassign` hoặc hủy đơn.
   - **Wave 5 (Manager Flight Deadline Policy, Overruns MinIO & Schedule Board)**: Thêm `ManagerFlightDeadlinePolicy` & `ManagerFlightDeadlineOverrun` (Migration `20261209050000`); fail-closed `409 MANAGER_FLIGHT_DEADLINE_POLICY_NOT_CONFIGURED` khi duyệt/gán đơn nếu chưa cấu hình policy; tích hợp kho minh chứng MinIO `ManagerDeadlineEvidenceStorage` (`<= 5 MB`, PNG/JPEG/PDF), chặn cứng hẹn bay/re-flight/màn bệnh vượt hạn (`409 MANAGER_FLIGHT_DEADLINE_EXCEEDED`), chặn checkout quá hạn chưa có giải trình MinIO (`409 MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED`) nhưng cho phép checkout hậu kiểm sau khi đã nộp `OverrunExplanation`; bổ sung API Admin Policy, Admin Availability Board (`GET /api/v3/system-admin/managers/availability`, `/{profileId}/schedule`), Manager Schedule (`GET /api/v3/system-manager/survey-orders/my-schedule`), unit tests (`ManagerFlightDeadlineTests.cs`), và ca nghiệm thu `V3-T61`–`V3-T70` chờ chạy tại **V3-10**.
15. **Xác minh hiện trường từ Mobile — Field Check-in Evidence (2026-12-12 — Code Done, Deferred Test to V3-10)**:
   - **Kế hoạch & Đặc tả**: `docs/superpowers/plans/2026-12-12-mobile-field-checkin-evidence-plan.md`, `Codex-Plan/BE_SPEC_MOBILE_FIELD_CHECKIN_EVIDENCE.md`.
   - **Schema, Domain & Policy bất biến**: Bổ sung 3 enums (`FieldCheckinOutOfRangeMode`, `CaptureFieldEvidenceStage`, `CaptureFieldEvidenceVerificationStatus`) map đủ 4 vị trí (`PostgreSqlEnumMappings` ×3 + `ConfigureSurveysNpgsql`), 3 bảng (`survey.field_checkin_policies`, `survey.capture_field_checkin_challenges`, `survey.capture_field_evidences` với `geography(Point,4326)`), cross-module FKs trong `CrossModuleRelationshipConfiguration.cs`, Migration `20261212010000_CaptureFieldCheckinEvidences` + `.Designer.cs` + Snapshot, và API Admin Policy (`V3SystemAdminFieldCheckinPoliciesController` tại `/api/v3/system-admin/field-checkin-policies`).
   - **MinIO & Coordinator ADR 0020**: `ICaptureFieldEvidenceStorage` / `CaptureFieldEvidenceStorage` kiểm tra magic bytes JPEG/PNG, dung lượng theo policy, SHA-256 trước upload và `DeleteBestEffortAsync` dọn file mồ côi; `CaptureFieldCheckinCoordinator` xử lý cấp/tái dùng nonce, chống ảnh trước nonce/mock GPS/lệch giờ, tính khoảng cách PostGIS `ST_Distance` theo fallback `APPROVED_BOUNDARY` → `FARM_POLYGON` → `FARM_CENTER_AREA`, idempotent replay, `AuditLog`, web notice `ADMIN`, SSE `pg_notify`, và chốt chặn cứng `FIELD_CHECKIN_REQUIRED` / `FIELD_CHECKIN_POLICY_NOT_CONFIGURED` trong `SurveyCaptureExecutionCoordinator.StartFlightAsync`.
   - **API & Kiểm thử**: Bổ sung 4 endpoint Manager trên `V3SystemManagerSurveyOrdersController`, 2 endpoint Admin trên `V3SystemAdminSurveyOrdersController`, 3 trường tóm tắt (`HasValidFieldCheckin`, `LatestFieldCheckinAt`, `LatestFieldCheckinStatus`) trên `capture-attempts`, seed policy mặc định trong `V303H2IntegrationTestBase` / `ApiHttpTestBase`, unit tests (`FieldCheckinPolicyTests.cs`, `CaptureFieldEvidenceStorageTests.cs`), integration tests (`V3FieldCheckinIntegrationTests.cs`), và ca nghiệm thu `V3-T71`–`V3-T76` chờ chạy tại **V3-10**.

---

### Hạn bay theo lịch khách xác nhận (2027-01-01)

Thay quy tắc Wave 5 tính từ phân công. Chỉ lưu số ngày và chính sách khi duyệt, tính hạn từ lịch CAPTURE khách xác nhận. Đổi lịch trước giờ bắt đầu xóa hạn đến khi xác nhận lại. Gia hạn cần Accepted, đến giờ bắt đầu và bằng chứng MinIO. Lịch trả `flightDeadlineStartAt` và `canRequestExtension`. Giữ quy tắc Busy hiện có.

Migration `20270101090000_AnchorManagerDeadlineToCapture` tính lại hạn cho phân công đang mở có chính sách, giữ nguyên lịch sử đã đóng. Đã áp dụng đủ 148 migration trên DB local mới agridrone (127.0.0.1:5433), EF còn 0 pending. Đã xác nhận cột và ràng buộc mới. Chưa có dữ liệu phân công cũ để kiểm tra chuyển đổi, chưa có chính sách hạn bay hoạt động. Đã cài SDK .NET 10.0.405, restore 18 project và build solution thành công với 0 cảnh báo, 0 lỗi. Test dành cho V3-10. Xem `docs/superpowers/plans/2027-01-01-manager-flight-deadline.md`.

## 6. Nguyên tắc Vận hành Bắt buộc cho AI Agent
1. **KHÔNG CHẠY TEST TÍCH HỢP TRONG CÁC PHASE CODE (V3-01 -> V3-09)**:
   - Nghiêm cấm chạy `dotnet test` với PostgreSQL container / integration test suites vì gây treo máy và tốn thời gian.
   - Toàn bộ test nghiệm thu tích hợp sẽ chạy tập trung ở **Phase V3-10**.
   - Chỉ được phép chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` để kiểm tra biên dịch (thời gian ~5–8s).
2. **KẾ HOẠCH TRƯỚC KHI CODE (Superpowers: writing-plans)**:
   - Luôn lập checklist và xác định rõ file cần sửa/tạo mới trước khi chạm vào mã nguồn.
3. **BẢO TỒN DỮ LIỆU & BẤT BIẾN (Immutability)**:
   - Không UPDATE đè lên các bản ghi lịch sử, receipt, snapshot hoặc sự kiện domain.
   - Dùng Result pattern (`Result<T>`), không throw exception để điều khiển luồng nghiệp vụ.

---

## 7. AWS Lightsail Demo Deployment Readiness (Phases P0–P5 Completed 2026-11-19)
> **Trạng thái**: Toàn bộ codebase packaging, proxy safety, compose architecture, scripts và CI/CD đã hoàn tất 100%. Sẵn sàng deploy lên AWS Lightsail (Singapore).
- **Packaging & Containerization**:
  - `backend/src/AgriDrone.Api/Dockerfile`: Multi-stage .NET 10 SDK -> ASP.NET 10 Runtime non-root (`$APP_UID`), build sẵn `efbundle` self-contained Linux-x64, healthcheck nhẹ.
  - `backend/src/AgriDrone.Api/Dockerfile.migrator`: Dedicated migrator image chạy one-shot migration.
  - `backend/services/metashape-service/Dockerfile`: PyTorch / Torchvision CPU-only từ official wheel index, pinned packages, non-root user `appuser`.
- **Proxy Safety & Configuration**:
  - `Program.cs`: `ForwardedHeadersOptions` cấu hình `KnownIPNetworks` cho các dải subnet Docker container bridge (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`), `ForwardLimit = 1`.
  - `Program.cs` & `appsettings.json`: Dynamic CORS fail-closed đọc từ `Cors:AllowedOrigins` (mặc định rỗng, không wildcard credentials khi production).
  - `appsettings.json`: `DatabaseInitialization:ApplyMigrationsOnStartup = false` (tách migration ra khỏi API startup).
- **MinIO Public/Internal Split**:
  - `MinioStorageOptions.cs` thêm `PublicEndpoint` (URL presigned dành cho browser bên ngoài `https://media.domain.com`), trong khi `Endpoint` giữ `http://minio:9000` cho internal calls trong Docker bridge.
- **Production Compose & Edge Caddy**:
  - `compose.production.yaml`: Hai profiles: `core` (Caddy, API, Postgres 17, RabbitMQ, Redis, MinIO, one-shot Migrator) và `processing` (FastAPI, NodeODM concurrency=1).
  - `infrastructure/caddy/Caddyfile`: Tự động Let's Encrypt HTTPS cho `api.domain` và `media.domain`; chỉ publish duy nhất port 80/443; chặn console 9001 và Caddy admin.
- **Operations & CI/CD**:
  - `infrastructure/scripts/`: `bootstrap-lightsail.sh` (cài Docker, 16GB Swapfile, folder `/opt/agridrone`), `deploy.sh` (flock lock, pre-deploy backup, one-shot migration, smoke test, automatic rollback), `backup.sh` (`pg_dump -Fc` nén + sha256), `restore.sh` (diễn tập an toàn), `smoke-test.sh`.
  - `.github/workflows/`: `ci.yml` (build check .NET 10 0W/0E, compose config validation; không chạy test) và `deploy-lightsail.yml` (GHCR push immutable tags, SSH deploy).
- **Verification Evidence**:
  - `dotnet build backend/AgriDrone.sln --no-restore --nologo`: **0 Warning, 0 Error**.
  - `docker compose config`: 100% Valid, Published ports: 80 & 443 ONLY.
  - Integration Tests: Deferred to V3-10 per project governance.
