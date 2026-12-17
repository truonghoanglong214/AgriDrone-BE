# Kế Hoạch Chỉnh Sửa 5 Nhóm Nghiệp Vụ Cốt Lõi AgriDrone (V3)

> **Dành cho Agentic Workers / Kỹ sư triển khai**: Dùng skill `superpowers:executing-plans` (hoặc `superpowers:subagent-driven-development`) để triển khai tuần tự từng Wave/Task. Đánh dấu hộp kiểm (`- [ ]`) khi hoàn tất từng bước.
> **Baseline mã nguồn**: Nhánh `LongTH`, sau commit `8c9bcd5b` (`refactor(surveys): remove legacy v1/v2 APIs...`) và migration cuối `20261208150000_V3CleanupDropLegacySurveyTables`.

**Mục tiêu:** Chuẩn hóa đồng bộ 5 nhóm nghiệp vụ cốt lõi trên backend AgriDrone (.NET 10): (1) bắt buộc & chuẩn hóa SĐT khi tạo tài khoản mới, (2) bỏ nhập mã doanh nghiệp và tự sinh mã `TEN-...` kèm chống tạo trùng công ty, (3) Việt hóa 100% email và bổ sung đầy đủ email chấp nhận/từ chối/cập nhật trạng thái, (4) tinh chỉnh luồng Manager nhận đơn – trạng thái `Busy`/`Available` – Checkout giải phóng lịch, và (5) cơ chế cấu hình Deadline hoàn thành lịch bay bởi System Admin (không hard-code), bắt buộc lý do & bằng chứng MinIO khi vượt deadline, cùng màn hình Admin xem lịch Manager.

**Kiến trúc:** Tuân thủ tuyệt đối Clean Architecture + Modular Monolith (`Identity`, `Surveys`, `Notifications`, `Missions`, `Farms`). Mọi giao dịch và truy vấn chéo module (đụng `SystemManagerProfile`, `SurveyOrder`, `SurveyAppointment`, `CaptureAttempt`, `DroneMission`, `OutboxMessage`) đặt tập trung trong `BuildingBlocks/AgriDrone.Database/Surveys/` thông qua interface ports. Toàn bộ lịch sử phân công, policy deadline theo phiên bản, giải trình/bằng chứng vượt hạn và audit đều thiết kế **append-only (bất biến)**.

**Nền tảng:** .NET 10, C# 14, MediatR, FluentValidation, EF Core, PostgreSQL 17 + PostGIS, RabbitMQ Outbox/Inbox, MailKit/MimeKit, MinIO, SSE Realtime (`LISTEN/NOTIFY`).

---

## Quyết định nghiệp vụ đã chốt với chủ dự án

1. **SĐT & Họ tên trong luồng đăng ký tài khoản mới**: Bắt buộc SĐT chuẩn Việt Nam (**10–11 chữ số**, bắt đầu bằng `0`, tự quy đổi `+84`/`84` → `0`, chuỗi nhập thô tối đa **15 ký tự**) khi tạo tài khoản mới; riêng khách mới đi từ đơn khảo sát (`NewCustomer`) đã nhập sẵn SĐT và Họ tên trong đơn nên backend tự động chuyển tiếp **`ApplicantName` → `TenantInvitation.PresetFullName`** (`varchar(150)`) và **`ApplicantPhone` → `TenantInvitation.PresetPhone`** (`varchar(15)`) — khi bấm link trong Gmail kích hoạt, **khách chỉ cần đặt Mật khẩu là xong (không cần nhập lại SĐT và Họ tên**, vẫn cho sửa nếu truyền lên); còn lời mời Admin gửi thủ công (`ProvisionTenantOwner`, `InviteSystemManager`) chưa có sẵn SĐT/Họ tên thì bắt buộc nhập đủ; dùng chung `PhoneNumberNormalizer` trong `SharedKernel`; sửa 3 bug ở `UpdateUserCommandValidator`; giữ `identity.users.phone` nullable ở DB cho `BootstrapSystemAdmin`.
2. **Bỏ nhập mã doanh nghiệp & chống trùng công ty**: Bỏ `TenantCode` khỏi Public Intake V3 (cho phép bỏ trống ở Admin `CreateTenant`), tự sinh mã `TEN-...` ở backend; chặn email đã là active Owner / đang có lời mời Owner hoặc đang có yêu cầu `NEW_CUSTOMER` mở (`SUBMITTED`/`UNDER_REVIEW`); đồng thời cảnh báo trùng tên công ty chuẩn hóa (`NormalizedName`) trên màn duyệt của System Admin.
3. **Email tiếng Việt & bổ sung trạng thái**: Việt hóa 100% 8 email hiện có (format giờ `Asia/Ho_Chi_Minh`) và bổ sung 9 template email mới cho các mốc chính: duyệt yêu cầu, từ chối/duyệt/hoàn tiền khiếu nại, đề xuất/xác nhận/hoãn/no-show/lịch bay bệnh, xác nhận cọc, hóa đơn cần thanh toán, hủy đơn & hoàn tiền hủy đơn.
4. **Manager nhận đơn, Bận/Rảnh & Checkout**: 1 Manager chỉ giữ tối đa **1 đơn bận** chưa checkout tại một thời điểm (`Available` → `Busy` ngay khi Admin gán đơn, khóa cứng bằng partial unique index ở DB); Manager phải bấm **Nhận đơn (`accept`)** trước khi đề xuất lịch bay (có thể `decline` có lý do trước khi nhận); Manager được bấm **Checkout (`checkout`)** về `Available` sau khi hoàn tất bay & chốt dữ liệu đầu vào (`FreezeInputManifest` / `AwaitingInputReview` trở đi, không còn `InFlight`), hoặc tự động giải phóng khi đơn bị hủy/Admin đổi Manager.
5. **Deadline hoàn thành lịch bay & bắt buộc lý do + bằng chứng khi vượt hạn**: System Admin **tự cấu hình** chính sách ngày deadline theo phiên bản (không hard-code fallback trong code) và được ghi đè số ngày trên từng đơn trong khung `[Min, Max]` cho phép. Mọi ca vượt deadline đều bị chặn nếu thiếu lý do & bằng chứng ảnh/PDF thật trên MinIO:
   - **Đặt lịch bay vượt mốc `CurrentFlightDeadlineAt`**: chặn cứng `409` → Manager gửi `ExtensionRequest` kèm lý do + bằng chứng MinIO → **bắt buộc Admin duyệt gia hạn** rồi mới được đặt lịch.
   - **Checkout khi đã quá hạn thực tế (Cách 1 — không làm kẹt lịch bay mới)**: chặn cứng `409` nếu chưa giải trình → Manager nộp `OverrunExplanation` kèm lý do + bằng chứng MinIO xác thực → **được bấm Checkout về `Available` ngay**, đồng thời hồ sơ vượt hạn tự đẩy vào hàng đợi **Admin hậu kiểm** (chấp nhận lý do hoặc ghi nhận vi phạm KPI).

---

## Global Constraints (Bắt buộc áp dụng cho mọi Task)

- **Kiểm chứng build & quy định test (`AGENTS.md`)**: Trong toàn bộ quá trình triển khai Wave 1–5, **CHỈ chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo`** (bắt buộc `0 Warning, 0 Error`). **TUYỆT ĐỐI KHÔNG chạy `dotnet test`** trước Phase V3-10; mọi test trong kế hoạch được viết sẵn và gom chạy nghiệm thu tập trung tại Phase V3-10.
- **Fail-closed Config**: Giữ nguyên `PublicIntakeEnabled = false`, `SurveyPayments:Enabled = false`, `Email:Smtp:Enabled = false`, `RabbitMq:Enabled = false` trong cấu hình dev/production.
- **ADR 0020 Total Lock Order**: Bắt buộc lock tăng dần theo Rank và theo UUID tăng dần trong cùng bảng:
  - Rank 0 (`ManagerFlightDeadlinePolicy` / `BusinessPolicyActivation` `FOR SHARE` cho reader, `FOR UPDATE` cho publisher)
  - → Rank 1 (`Tenant` → `User` → `TenantMembership` → `SystemManagerProfile` → `Farm` → `FarmManagerAssignment`)
  - → Rank 2 (`SurveyOrder`)
  - → Rank 3 (Operation / Idempotency receipt)
  - → Rank 4 (`SurveyAppointment`)
  - → Rank 5 (Funding)
  - → Rank 7 (`CaptureAttempt`) → Rank 8 (`DroneMission`) → Rank 9 (`Drone`).
  - Luôn lấy `var now = timeProvider.GetUtcNow();` **SAU** khi giữ đủ lock.
- **Ranh giới Module**: `Modules.Surveys` và `Modules.Identity` không tham chiếu lẫn nhau và không tham chiếu `AgriDrone.Database`/`AgriDrone.Api`. Mọi phối hợp liên module viết tại `AgriDrone.Database/Surveys/`.
- **Error Handling**: Chỉ dùng `Result` / `Result<T>` + `AppError` (HTTP `400`/`403`/`404`/`409`/`422` qua `ResultMapper`), không throw exception điều khiển luồng nghiệp vụ.
- **PostgreSQL Enum Migration**: Mọi migration thêm giá trị mới vào PG enum phải chạy ngoài transaction (`suppressTransaction: true`, `Down` no-op) và đăng ký đồng bộ ở cả 3 nơi: `Modules.Identity/DependencyInjection.cs`, `Modules.Surveys/DependencyInjection.cs`, `AgriDrone.Database/PostgreSqlEnumMappings.cs`.
- **EF Core Snapshot Sync**: Mỗi migration mới bắt buộc cập nhật đồng thời 3 file: `<Timestamp>_<Name>.cs`, `<Timestamp>_<Name>.Designer.cs`, và `AgriDroneSchemaDbContextModelSnapshot.cs`.
- **Múi giờ chuẩn**: Mọi tính toán ngày lịch deadline và hiển thị ngày giờ trong email dùng `Asia/Ho_Chi_Minh` (`SurveyAppointmentWindow.OperationsTimeZone`), lưu DB dạng UTC `timestamptz`.

---

## Review Focus (5 nhóm rủi ro / ca biên bắt buộc khóa bằng test)

1. **Retry Idempotency sau khi bỏ `TenantCode` (Wave 2 — Task 2.3)**: Client retry `POST /api/v3/public/survey-requests` với cùng `Idempotency-Key` không được báo `IdempotencyPayloadMismatch` và không tự đụng unique index `ux_survey_requests_open_new_customer_email`.
2. **Gửi email cho đơn `NewCustomer` trước khi khách kích hoạt tài khoản (Wave 3 — Task 3.3)**: Admin duyệt yêu cầu `NewCustomer`, sau đó Manager đề xuất lịch bay hoặc đơn bị hủy khi khách **chưa** bấm link `AcceptTenantInvitation` (`identity.tenant_memberships` có 0 dòng) → `SurveyCustomerEmailRecipientResolver` phải fallback sang `survey_requests.applicant_email`/`applicant_name` để không mất email.
3. **Manager trạng thái `Busy` vẫn thao tác được trên đơn đang giữ (Wave 4 — Task 4.1 & 4.3)**: Khi Manager đã ở trạng thái `Busy`, gọi `POST .../capture-appointments` trên chính đơn của mình phải thành công (`201`) nhờ sửa `ReadManagerAccessAsync:212`, trong khi 2 Admin gán đồng thời 2 đơn cho cùng 1 Manager phải chỉ cho 1 đơn thành công và đơn kia trả `409 MANAGER_NOT_AVAILABLE_FOR_ASSIGNMENT`.
4. **Deadlock / Sai trạng thái `Availability` khi Hủy đơn, Đổi Manager và Checkout đua nhau (Wave 4 — Task 4.3 & 4.4)**: Các luồng `CancelOrderAsync`, `AssignManagerAsync` và `CheckoutOrderAsync` phải khóa Rank 1 (`SystemManagerProfile FOR UPDATE`, sắp UUID tăng dần nếu có cả Manager cũ & mới) trước Rank 2 (`SurveyOrder FOR UPDATE`), và `ReleaseBusyToAvailable` tuyệt đối không được bật `Available` nếu Profile đang `Unavailable` hoặc `Suspended`.
5. **Giả mạo `evidenceReference` hoặc vượt ranh giới 23:59:59 GMT+7 của Deadline (Wave 5 — Task 5.3)**: Manager nộp `evidenceReference` không tồn tại trên MinIO / thuộc prefix đơn khác phải bị từ chối `422`; Manager bấm Checkout sau mốc `CurrentFlightDeadlineAt` (dù chỉ 1 giây) khi chưa có bản ghi `ManagerFlightDeadlineOverrun` hợp lệ phải bị chặn cứng `409 MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED`.

---

## Chuỗi Migration EF Core Dự Kiến (Nối tiếp `20261208150000_V3CleanupDropLegacySurveyTables`)

| Thứ tự | Tên Migration | Phạm vi | Transaction |
|---|---|---|---|
| M1 | `20261209010000_IdentityTenantInvitationPresetContact` | Thêm `identity.tenant_invitations.preset_full_name varchar(150) NULL` và `preset_phone varchar(15) NULL` | Normal |
| M2 | `20261209020000_AutoGeneratedTenantCodeAndDuplicateGuards` | Thêm `identity.tenants.normalized_name`, `survey.survey_requests.normalized_tenant_name`; nới `ck_survey_requests_kind_context`; drop `ux_survey_requests_active_tenant_code`; thêm `ux_survey_requests_open_new_customer_email`; backfill tên chuẩn hóa | Normal |
| M3 | `20261209030000_AddBusySystemManagerAvailabilityStatus` | Thêm giá trị `'BUSY'` vào PG enum `system.system_manager_availability_status` (`Down` no-op) | **`suppressTransaction: true`** |
| M4 | `20261209040000_ManagerOrderAssignmentsAndCheckout` | Tạo enum `system.survey_order_manager_assignment_status`, bảng `survey.survey_order_manager_assignments` (+ 2 partial unique indexes active per order / active per manager), thêm `current_manager_assignment_id` trên `survey.survey_orders`, cập nhật triggers thông báo/SSE | Normal |
| M5 | `20261209050000_ManagerFlightDeadlinePolicyAndOverruns` | Tạo bảng `survey.manager_flight_deadline_policies`, enum `system.manager_deadline_overrun_kind` & `system.manager_deadline_overrun_review_status`, bảng `survey.manager_flight_deadline_overruns`, thêm cột deadline + FK trên `survey.survey_order_manager_assignments` | Normal |

---

## Wave 1: Chuẩn hóa & Bắt buộc SĐT trong Luồng Đăng Ký Tài Khoản Mới

### Bản đồ File Wave 1
- **Tạo mới**:
  - `backend/src/BuildingBlocks/AgriDrone.SharedKernel/Domain/PhoneNumberNormalizer.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261209010000_IdentityTenantInvitationPresetContact.cs` (+ `.Designer.cs`)
  - `backend/tests/AgriDrone.UnitTests/Domain/SharedKernel/PhoneNumberNormalizerTests.cs`
- **Chỉnh sửa**:
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Requests/SurveyRequest.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Requests/SubmitNewCustomerSurveyRequestV3/SubmitNewCustomerSurveyRequestV3CommandValidator.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Requests/SurveyRequestSubmissionSnapshot.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Requests/Common/TenantOwnerApplicantProfileValidator.cs`
  - `backend/src/AgriDrone.Api/Contracts/Surveys/V3/SubmitNewCustomerSurveyRequestV3ApiRequest.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Domain/TenantInvitations/TenantInvitation.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Infrastructure/Persistence/Configurations/TenantInvitationConfiguration.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Approvals/ISurveyApprovalProvisioningPort.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Approvals/ApproveSurveyRequest/NewCustomerApprovalOrchestrator.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyApprovalProvisioningPort.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/PreviewTenantInvitation/PreviewTenantInvitationResponse.cs` & `PreviewTenantInvitationQueryHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/AcceptTenantInvitation/AcceptTenantInvitationCommandValidator.cs` & `AcceptTenantInvitationCommandHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Errors/TenantInvitationError.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/AcceptSystemManagerInvitation/AcceptSystemManagerInvitationCommandValidator.cs` & `AcceptSystemManagerInvitationCommandHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Errors/SystemManagerInvitationError.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/UpdateUser/UpdateUserCommandValidator.cs` & `UpdateUserCommandHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/SystemManagers/Common/SystemManagerProfileResponse.cs`, `Infrastructure/Queries/SystemManagerProfileQueries.cs`, `AgriDrone.Api/Contracts/SystemManagers/SystemManagerProfileApiResponse.cs`, `AgriDrone.Api/Mapping/SystemManagerProfileResponseMapper.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/AgriDroneSchemaDbContextModelSnapshot.cs`

---

### Task 1.1: Tạo `PhoneNumberNormalizer` dùng chung & Sửa 3 bug ở `UpdateUser`

**Interfaces:**
- **Produces** (`AgriDrone.SharedKernel.Domain.PhoneNumberNormalizer`):
  - `public const int MaxRawLength = 15;`
  - `public const int MinDigits = 10;`
  - `public const int MaxDigits = 11;`
  - `public static bool TryNormalize(string? rawPhone, out string normalized)`
  - `public static bool IsValid(string? rawPhone)`
  - `public static string NormalizeRequired(string? rawPhone, string paramName)`

- [x] **Step 1**: Tạo `PhoneNumberNormalizer.cs` trong `AgriDrone.SharedKernel/Domain/`:
  - Chuỗi trim tối đa **15 ký tự** (`MaxRawLength = 15`), chỉ cho phép `0-9`, tùy chọn dấu `+` ở vị trí đầu tiên và các ký tự phân cách `' '`, `'-'`, `'('`, `')'`, `'.'`.
  - Loại bỏ ký tự phân cách; nếu bắt đầu bằng `+84` hoặc `84` (sau khi bỏ phân cách gồm 11–12 chữ số, vd `+84901234567` hoặc `+842838123456`) thì quy đổi đầu `+84`/`84` thành `0`.
  - Kết quả chuẩn hóa cuối cùng **bắt buộc bắt đầu bằng `0` và có đúng 10 hoặc 11 chữ số** (`0xxxxxxxxx` cho di động 10 số, `0xxxxxxxxxx` cho số bàn 11 số; trả chuỗi sạch 10–11 ký tự).
- [x] **Step 2**: Thay thế 4 bản logic lặp lại trong `SurveyRequest.cs:496-536`, `SubmitNewCustomerSurveyRequestV3CommandValidator.cs:80-108`, `SurveyRequestSubmissionSnapshot.cs:167-207`, và `TenantOwnerApplicantProfileValidator.cs:8-48` để gọi `PhoneNumberNormalizer`.
- [x] **Step 3**: Sửa `SubmitNewCustomerSurveyRequestV3ApiRequest.cs:16` từ `StringLength(50, MinimumLength = 1)` thành `StringLength(15, MinimumLength = 10)` (khớp chuẩn VN raw ≤ 15 ký tự; giữ nguyên độ dài cột DB cũ `varchar(30)` để không gây rủi ro `ALTER COLUMN` dữ liệu cũ).
- [x] **Step 4**: Sửa 3 bug trong `UpdateUserCommandValidator.cs:14-19`:
  - Sửa message lỗi copy-paste của `phone` thành `"Phone number is required."`.
  - Thêm `.MaximumLength(PhoneNumberNormalizer.MaxRawLength)` (`15`).
  - Thêm `.Must(PhoneNumberNormalizer.IsValid).WithMessage("Phone number must be a valid Vietnamese number (10 to 11 digits).")`.
  - Trong `UpdateUserCommandHandler.cs:30`, chuẩn hóa `PhoneNumberNormalizer.NormalizeRequired(request.phone, nameof(request.phone))` trước khi gọi `user.UpdateProfile(...)`.
- [x] **Step 5**: Viết unit tests trong `PhoneNumberNormalizerTests.cs` bao phủ: số di động VN 10 số (`0901234567`, `0901 234 567`, `+84 901-234-567` → `"0901234567"`), số bàn VN 11 số (`02838123456`, `+842838123456` → `"02838123456"`), chuỗi rỗng/null, ký tự chữ (`"090-abc"`), `< 10` số (`"090123456"`), `> 11` số (`"090123456789"`), `> 15` ký tự raw, không bắt đầu bằng `0`/`+84`/`84`, dấu `+` ở giữa chuỗi.
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 1.2: Chuyển tiếp `ApplicantName` & `ApplicantPhone` vào `TenantInvitation` và Bắt buộc SĐT cho luồng chưa có sẵn

**Interfaces:**
- **Consumes**: `PhoneNumberNormalizer` (Task 1.1).
- **Produces**:
  - `TenantInvitation.PresetFullName` (`string?`, max 150, DB column `preset_full_name`) và `TenantInvitation.PresetPhone` (`string?`, max 15, DB column `preset_phone`).
  - `StageSurveyApprovalOwnerInvitation(Guid TenantId, Guid InvitedByUserId, string Email, DateTimeOffset CreatedAt, string? PresetFullName = null, string? PresetPhone = null)`.
  - `PreviewTenantInvitationResponse(..., string? PresetFullName, string? PresetPhone, bool RequiresFullName, bool RequiresPhone)`.
  - `TenantInvitationError.PhoneNumberRequired()` (`422`), `TenantInvitationError.InvalidPhoneNumber()` (`422`).
  - `SystemManagerInvitationError.PhoneNumberRequired()` (`422`), `SystemManagerInvitationError.InvalidPhoneNumber()` (`422`).
  - `SystemManagerProfileResponse.Phone` (`string?`) & `SystemManagerProfileApiResponse.Phone` (`string?`).

- [x] **Step 1**: Cập nhật `TenantInvitation.cs` (thêm `public string? PresetFullName { get; private set; }` và `public string? PresetPhone { get; private set; }`, tham số optional `string? presetFullName = null, string? presetPhone = null` trong `TenantInvitation.Create`), cập nhật `TenantInvitationConfiguration.cs` (`preset_full_name varchar(150) NULL`, `preset_phone varchar(15) NULL`), tạo migration `20261209010000_IdentityTenantInvitationPresetContact` (+ `.Designer.cs` + `AgriDroneSchemaDbContextModelSnapshot.cs`).
- [x] **Step 2**: Cập nhật `ISurveyApprovalProvisioningPort.cs`, `NewCustomerApprovalOrchestrator.cs:159-165` (truyền `request.ApplicantName` và `request.ApplicantPhone`) và `SurveyApprovalProvisioningPort.StageOwnerInvitationAsync` để lưu `PresetFullName` & `PresetPhone` khi tạo lời mời Owner từ đơn `NewCustomer`. Cập nhật `PreviewTenantInvitationQueryHandler.cs` & `PreviewTenantInvitationResponse.cs` trả `PresetFullName`, `PresetPhone`, `RequiresFullName` (`user is null && string.IsNullOrWhiteSpace(invitation.PresetFullName)`), `RequiresPhone` (`(user is null || string.IsNullOrWhiteSpace(user.Phone)) && string.IsNullOrWhiteSpace(invitation.PresetPhone)`) để FE biết chính xác khách từ đơn chỉ cần đặt mật khẩu mà không phải nhập lại SĐT/Họ tên.
- [x] **Step 3**: Cập nhật `AcceptTenantInvitationCommandValidator.cs` & `AcceptTenantInvitationCommandHandler.cs:108-128`:
  - Validator: khi `!string.IsNullOrWhiteSpace(command.Phone)`, kiểm tra `MaximumLength(PhoneNumberNormalizer.MaxRawLength)` (`15`) và `PhoneNumberNormalizer.IsValid`.
  - Handler nhánh `user is null` (tạo tài khoản mới):
    - Lấy `resolvedFullName = string.IsNullOrWhiteSpace(request.FullName) ? invitation.PresetFullName : request.FullName.Trim()`.
    - Lấy `candidatePhone = string.IsNullOrWhiteSpace(request.Phone) ? invitation.PresetPhone : request.Phone`.
    - Kiểm tra `Password` (≥ 8 ký tự) và `resolvedFullName` không rỗng (nếu thiếu → `TenantInvitationError.RegistrationDetailsRequired()`).
    - Kiểm tra `candidatePhone`: nếu thiếu → `TenantInvitationError.PhoneNumberRequired()`; nếu sai chuẩn VN 10–11 số → `TenantInvitationError.InvalidPhoneNumber()`. Truyền giá trị đã chuẩn hóa vào `User.Create(...)`.
    - Kết quả: khách kích hoạt từ đơn `NewCustomer` chỉ cần gửi `{ token, password }` là tạo tài khoản thành công với đúng Họ tên & SĐT đã khai báo trong đơn (nếu gửi `fullName`/`phone` mới thì ưu tiên giá trị mới hợp lệ).
  - Handler nhánh `user is not null` (tài khoản đã tồn tại): nếu `string.IsNullOrWhiteSpace(user.Phone)`, lấy `candidatePhone = string.IsNullOrWhiteSpace(request.Phone) ? invitation.PresetPhone : request.Phone`; bắt buộc hợp lệ và gọi `user.UpdateProfile(user.FullName, normalizedPhone, now)` để tránh kẹt `ApplicantProfileIncomplete`.
- [x] **Step 4**: Cập nhật `AcceptSystemManagerInvitationCommandValidator.cs` & `AcceptSystemManagerInvitationCommandHandler.cs:68-90`:
  - Validator: khi `!string.IsNullOrWhiteSpace(command.Phone)`, kiểm tra `MaximumLength(PhoneNumberNormalizer.MaxRawLength)` (`15`) và `PhoneNumberNormalizer.IsValid`.
  - Handler nhánh `user is null`: bắt buộc `request.Phone` có và hợp lệ qua `PhoneNumberNormalizer.TryNormalize`; nếu thiếu/sai trả `SystemManagerInvitationError.PhoneNumberRequired()` / `InvalidPhoneNumber()`.
  - Handler nhánh `user is not null`: nếu `string.IsNullOrWhiteSpace(user.Phone)`, bắt buộc bổ sung `request.Phone` hợp lệ và gọi `user.UpdateProfile(...)`.
- [x] **Step 5**: Bổ sung trường `Phone` vào `SystemManagerProfileResponse`, `SystemManagerProfileQueries.cs`, `SystemManagerProfileApiResponse` và `SystemManagerProfileResponseMapper.cs` (giữ `identity.users.phone` nullable ở DB để không ảnh hưởng `BootstrapSystemAdmin`).
- [x] **Step 6**: Cập nhật unit tests (`AcceptTenantInvitationCommandHandlerTests`, `AcceptSystemManagerInvitationCommandHandlerTests`, `UpdateUserCommandValidatorTests`) với các ca: khách `NewCustomer` chỉ gửi `{ token, password }` tự nhận đúng `PresetFullName` & `PresetPhone` thành công; lời mời Owner thủ công (`PresetPhone == null`) thiếu SĐT bị chặn `422`; SĐT sai chuẩn VN bị chặn `422`; lời mời Manager thiếu SĐT bị chặn `422`; user cũ thiếu SĐT được bổ sung tự động từ `PresetPhone` hoặc bắt nhập.
- [x] **Step 7**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

## Wave 2: Bỏ Nhập Mã Doanh Nghiệp, Tự Sinh Mã `TEN-...` & Chống Tạo Trùng Công Ty

### Bản đồ File Wave 2
- **Tạo mới**:
  - `backend/src/BuildingBlocks/AgriDrone.SharedKernel/Domain/TenantNameNormalizer.cs`
  - `backend/src/BuildingBlocks/AgriDrone.SharedKernel/Domain/TenantCodeGenerator.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Requests/INewCustomerDuplicateCheckQuery.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Queries/ISurveyRequestDuplicateWarningQuery.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/NewCustomerDuplicateCheckQuery.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyRequestDuplicateWarningQuery.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261209020000_AutoGeneratedTenantCodeAndDuplicateGuards.cs` (+ `.Designer.cs`)
  - `backend/tests/AgriDrone.UnitTests/Domain/SharedKernel/TenantCodeAndNameTests.cs`
- **Chỉnh sửa**:
  - `backend/src/Modules/AgriDrone.Modules.Identity/Domain/Tenants/Tenant.cs` & `Infrastructure/Persistence/Configurations/TenantConfiguration.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/CreateTenant/CreateTenantCommand.cs`, `CreateTenantCommandValidator.cs`, `CreateTenantCommandHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Provisioning/TenantProvisioningPorts.cs`
  - `backend/src/AgriDrone.Api/Contracts/Tenants/CreateTenantRequest.cs` & `Controllers/SystemTenantsController.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Requests/SurveyRequest.cs` & `Infrastructure/Persistence/Configurations/SurveyRequestConfiguration.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/SurveyRequestPersistenceConstraints.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Requests/SurveyRequestSubmissionSnapshot.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Errors/SurveyRequestError.cs`
  - `backend/src/AgriDrone.Api/Contracts/Surveys/V3/SubmitNewCustomerSurveyRequestV3ApiRequest.cs` & `Controllers/V3/V3PublicSurveyRequestsController.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Requests/SubmitNewCustomerSurveyRequestV3/SubmitNewCustomerSurveyRequestV3Command.cs`, `SubmitNewCustomerSurveyRequestV3CommandValidator.cs`, `SubmitNewCustomerSurveyRequestV3CommandHandler.cs`, `SubmitNewCustomerSurveyRequestV3Response.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Approvals/ISurveyApprovalNumberGenerator.cs`, `Infrastructure/Approvals/SurveyApprovalNumberGenerator.cs`, `Application/Features/Approvals/ApproveSurveyRequest/NewCustomerApprovalOrchestrator.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Requests/GetSurveyRequestDetail/SurveyRequestDetailResponse.cs` & `GetSurveyRequestDetailQueryHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Requests/GetSurveyRequests/SurveyRequestInboxItemResponse.cs` & `GetSurveyRequestsQueryHandler.cs`
  - `backend/src/AgriDrone.Api/Contracts/Surveys/Requests/SurveyRequestApiResponses.cs` & `Mapping/SurveyRequestResponseMapper.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/DependencyInjection.cs` & `Migrations/AgriDroneSchemaDbContextModelSnapshot.cs`

---

### Task 2.1: Tạo `TenantNameNormalizer`, `TenantCodeGenerator` & Cập nhật Schema DB (Migration M2)

**Interfaces:**
- **Produces**:
  - `TenantNameNormalizer.Normalize(string name) -> string` (trim, gộp mọi whitespace thành 1 dấu cách, `Normalize(NormalizationForm.FormC)`, `ToLowerInvariant()`, max 150).
  - `TenantCodeGenerator.Generate() -> string` (`"TEN-" + Guid.CreateVersion7().ToString("N")[..20].ToUpperInvariant()`, dài 24 ký tự ≤ 50).
  - `ISurveyApprovalNumberGenerator.CreateTenantCode() -> string`.
  - `Tenant.NormalizedName` (`string`, `varchar(150) NOT NULL`, index `ix_tenants_normalized_name_active` trên `normalized_name WHERE deleted_at IS NULL`).
  - `SurveyRequest.NormalizedTenantName` (`string?`, `varchar(150) NULL`, index `ix_survey_requests_normalized_tenant_name`) & `SurveyRequest.AssignProvisionedTenantCode(string tenantCode, DateTimeOffset updatedAt)`.
  - DB index mới: `ux_survey_requests_open_new_customer_email` (UNIQUE trên `lower(applicant_email)` WHERE `kind = 'NEW_CUSTOMER' AND status IN ('SUBMITTED', 'UNDER_REVIEW')`).

- [x] **Step 1**: Tạo `TenantNameNormalizer.cs` và `TenantCodeGenerator.cs` trong `AgriDrone.SharedKernel/Domain/`; thêm `CreateTenantCode()` vào `ISurveyApprovalNumberGenerator` & `SurveyApprovalNumberGenerator.cs`.
- [x] **Step 2**: Cập nhật `Tenant.cs` & `TenantConfiguration.cs`: tự tính `NormalizedName = TenantNameNormalizer.Normalize(name)` trong `Tenant.Create(...)`, map cột `normalized_name varchar(150) NOT NULL`, tạo index thường `ix_tenants_normalized_name_active` (`deleted_at IS NULL`).
- [x] **Step 3**: Cập nhật `SurveyRequest.cs`:
  - Sửa `CreateNewCustomer(...)` bỏ tham số `string tenantCode` (gán `tenantCode: null`), gán `NormalizedTenantName = TenantNameNormalizer.Normalize(tenantName)`.
  - Nới guard `CreateProposedFarmRequest` cho `SurveyRequestKind.NewCustomer`: chỉ bắt buộc `!string.IsNullOrWhiteSpace(tenantName)`, cho phép `tenantCode` null; 2 kind còn lại vẫn yêu cầu `tenantCode is null && tenantName is null && normalizedTenantName is null`.
  - Thêm `AssignProvisionedTenantCode(string tenantCode, DateTimeOffset updatedAt)`: chỉ hợp lệ cho `NewCustomer`, chuẩn hóa uppercase ≤ 50 ký tự, gán `TenantCode` và `UpdatedAt`.
- [x] **Step 4**: Cập nhật `SurveyRequestConfiguration.cs` & `SurveyRequestPersistenceConstraints.cs`:
  - Sửa check constraint `ck_survey_requests_kind_context`: bỏ `AND tenant_code IS NOT NULL` ở nhánh `NEW_CUSTOMER`, thêm `AND normalized_tenant_name IS NOT NULL` ở nhánh `NEW_CUSTOMER` và `normalized_tenant_name IS NULL` ở 2 nhánh còn lại.
  - Drop index cũ `ux_survey_requests_active_tenant_code`; thêm `ux_survey_requests_open_new_customer_email` (`UNIQUE` trên `lower(applicant_email)` WHERE `kind = 'NEW_CUSTOMER'::system.survey_request_kind AND status IN ('SUBMITTED'::system.survey_request_status, 'UNDER_REVIEW'::system.survey_request_status)`).
  - Thêm constant `OpenNewCustomerEmail = "ux_survey_requests_open_new_customer_email"`.
- [x] **Step 5**: Tạo migration `20261209020000_AutoGeneratedTenantCodeAndDuplicateGuards` (kèm SQL backfill `normalized_name` trên `identity.tenants` và `normalized_tenant_name` trên `survey.survey_requests` trước khi đặt `NOT NULL` / check constraint) + `.Designer.cs` + `AgriDroneSchemaDbContextModelSnapshot.cs`.
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 2.2: Bỏ `TenantCode` khỏi Public Intake V3, Chặn trùng Email & Fix Idempotency Fingerprint

**Interfaces:**
- **Consumes**: `SurveyRequest.CreateNewCustomer` (Task 2.1), `TenantNameNormalizer` (Task 2.1).
- **Produces**:
  - `INewCustomerDuplicateCheckQuery.CheckEmailAsync(string normalizedEmail, DateTimeOffset evaluatedAt, CancellationToken) -> Task<NewCustomerEmailCheckResult>` (`HasActiveTenantOwner`, `HasPendingOwnerInvitation`).
  - `SurveyRequestError.EmailAlreadyBelongsToActiveTenantOwner()` (`409`), `SurveyRequestError.OpenNewCustomerRequestAlreadyExists()` (`409`).
  - `SubmitNewCustomerSurveyRequestV3Response(..., string? TenantCode, ...)` (trả `null` lúc mới tiếp nhận).

- [x] **Step 1**: Tạo `INewCustomerDuplicateCheckQuery` trong `Modules.Surveys/Application/Abstractions/Requests/` và implement `NewCustomerDuplicateCheckQuery` trong `AgriDrone.Database/Surveys/` (đăng ký DI tại `AgriDrone.Database/DependencyInjection.cs`):
  - Kiểm tra email (case-insensitive `citext`) đã có `identity.tenant_memberships` (`role = 'OWNER' AND status = 'ACTIVE'`) gắn `identity.tenants` (`status = 'ACTIVE' AND deleted_at IS NULL`) và `identity.users` (`status = 'ACTIVE' AND deleted_at IS NULL`) chưa.
  - Kiểm tra email đang có `identity.tenant_invitations` (`role = 'OWNER' AND status = 'PENDING' AND expires_at > evaluatedAt`) gắn tenant active chưa.
- [x] **Step 2**: Xóa `TenantCode` khỏi `SubmitNewCustomerSurveyRequestV3ApiRequest.cs`, `V3PublicSurveyRequestsController.cs:58`, `SubmitNewCustomerSurveyRequestV3Command.cs`, và `SubmitNewCustomerSurveyRequestV3CommandValidator.cs`.
- [x] **Step 3**: Cập nhật `SurveyRequestSubmissionSnapshot.cs`:
  - Bỏ bắt buộc `TenantCode` cho `NewCustomer` và **loại `TenantCode` khỏi `CanonicalFingerprintPayload`** (Review Focus #1: đảm bảo retry cùng `Idempotency-Key` luôn khớp SHA-256).
- [x] **Step 4**: Cập nhật `SubmitNewCustomerSurveyRequestV3CommandHandler.cs`:
  - Giữ bước kiểm tra idempotency replay lên đầu (trả lại request đã tồn tại nếu trùng key + khớp fingerprint).
  - Trước khi tạo request mới: gọi `INewCustomerDuplicateCheckQuery.CheckEmailAsync(...)` → nếu `HasActiveTenantOwner` hoặc `HasPendingOwnerInvitation`, trả `409 SurveyRequest.EmailAlreadyBelongsToActiveTenantOwner`.
  - Bắt `DbUpdateException` cho `SurveyRequestPersistenceConstraints.OpenNewCustomerEmail` (`ux_survey_requests_open_new_customer_email`) → trả `409 SurveyRequest.OpenNewCustomerRequestAlreadyExists`.
  - Đổi `SubmitNewCustomerSurveyRequestV3Response.TenantCode` sang `string?` (null lúc mới tiếp nhận).
- [x] **Step 5**: Viết/cập nhật test cho Review Focus #1: retry cùng `Idempotency-Key` trả replay thành công; gửi 2 request khác `Idempotency-Key` cùng `ApplicantEmail` bị chặn `409`; email đã là active Owner bị chặn `409`.
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 2.3: Tự sinh `TEN-...` tại Approval & Admin `CreateTenant` + Cảnh báo Trùng Tên Công Ty cho Admin

**Interfaces:**
- **Consumes**: `ISurveyApprovalNumberGenerator.CreateTenantCode()`, `TenantCodeGenerator.Generate()`, `INewCustomerDuplicateCheckQuery`.
- **Produces**:
  - `ISurveyRequestDuplicateWarningQuery.GetWarningsForRequestAsync(Guid requestId, string normalizedTenantName, CancellationToken) -> Task<SurveyRequestDuplicateCompanyWarning>`
  - `ISurveyRequestDuplicateWarningQuery.GetDuplicateFlagsByRequestIdsAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken) -> Task<IReadOnlyDictionary<Guid, bool>>`
  - `SurveyRequestDetailApiResponse.DuplicateCompanyWarning` (`HasPotentialDuplicate`, `MatchingTenants[]`, `MatchingRequests[]`)
  - `SurveyRequestInboxItemApiResponse.HasPotentialDuplicateCompany` (`bool`)

- [x] **Step 1**: Cập nhật `NewCustomerApprovalOrchestrator.cs`:
  - Xóa guard `string.IsNullOrWhiteSpace(request.TenantCode)` tại dòng 28.
  - Gọi `INewCustomerDuplicateCheckQuery.CheckEmailAsync(...)` trong transaction duyệt (chặn race condition nếu email đã thành Owner trong lúc chờ duyệt → trả `409 SurveyApproval.ApplicantEmailAlreadyOwnsTenant`).
  - Sinh mã bằng `var tenantCode = numberGenerator.CreateTenantCode();`, truyền vào `StageTenantAsync`, rồi gọi `request.AssignProvisionedTenantCode(tenant.Code, context.ApprovedAt)`.
- [x] **Step 2**: Cập nhật Admin `POST /api/system/tenants`:
  - `CreateTenantRequest.cs`: đổi `TenantCode` thành `string? TenantCode` (không còn `[Required]`).
  - `CreateTenantCommand.cs` & `CreateTenantCommandValidator.cs`: bỏ `.NotEmpty()` trên `Code`, chỉ giữ `.MaximumLength(50)` khi có truyền.
  - `TenantProvisioningPorts.cs`: nếu `string.IsNullOrWhiteSpace(request.Code)` thì tự sinh bằng `TenantCodeGenerator.Generate()` (retry tối đa 3 lần nếu va chạm `ux_tenants_code_active`), vẫn trả `CreateTenantResponse.Code`.
- [x] **Step 3**: Tạo `ISurveyRequestDuplicateWarningQuery` (trong `Modules.Surveys/Application/Abstractions/Queries/`) & implement `SurveyRequestDuplicateWarningQuery` (trong `AgriDrone.Database/Surveys/`, đăng ký DI):
  - Tìm toàn bộ `identity.tenants` đang hoạt động (`deleted_at IS NULL`) có cùng `normalized_name` (hoặc tên chuẩn hóa trùng nhau).
  - Tìm toàn bộ `survey.survey_requests` khác (`id != requestId`, `kind = 'NEW_CUSTOMER'`, `status IN ('SUBMITTED', 'UNDER_REVIEW', 'APPROVED')`) có cùng `normalized_tenant_name`.
- [x] **Step 4**: Gắn cảnh báo vào `GetSurveyRequestDetailQueryHandler` (`SurveyRequestDetailResponse`, `SurveyRequestDetailApiResponse`, `SurveyRequestResponseMapper`) và gắn cờ `HasPotentialDuplicateCompany` vào `GetSurveyRequestsQueryHandler` (`SurveyRequestInboxItemResponse`, `SurveyRequestInboxItemApiResponse`).
- [x] **Step 5**: Cập nhật các test cũ đang truyền `TenantCode` trong `SurveyRequestPersistenceModelTests.cs`, `SurveyStateMachineTests.cs`, `SurveyV3ApiEndpointTests.cs`, `V3HttpApiFeatureTestsOnboardingAndExecution.cs`, `V3HttpApiStateTransitionTestsIntakeToFlight.cs`, `RealtimeNotificationStreamTests.cs`, `WebNotificationStoreTests.cs`.
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

## Wave 3: Việt Hóa 100% Email & Bổ Sung Hệ Thống Email Chấp Nhận, Từ Chối, Cập Nhật Trạng Thái

### Bản đồ File Wave 3
- **Tạo mới**:
  - `backend/src/BuildingBlocks/AgriDrone.SharedKernel/Application/Abstractions/Notifications/VietnameseEmailFormatting.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Notifications/ISurveyCustomerEmailRecipientResolver.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Notifications/IQualityRefundEmailOutboxWriter.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCustomerEmailRecipientResolver.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Notifications/QualityRefundEmailOutboxWriter.cs`
  - 9 Email Template mới trong `backend/src/Modules/AgriDrone.Modules.Notifications/Application/EmailTemplates/`:
    - `SurveyRequestApprovedEmailTemplate.cs`
    - `SurveyAppointmentProposedEmailTemplate.cs`
    - `SurveyAppointmentUpdatedEmailTemplate.cs`
    - `SurveyDepositPaidEmailTemplate.cs`
    - `SurveyInvoicePaymentDueEmailTemplate.cs`
    - `SurveyOrderCancelledEmailTemplate.cs`
    - `SurveyCancellationRefundedEmailTemplate.cs`
    - `QualityRefundDecidedEmailTemplate.cs`
    - `QualityRefundTransferredEmailTemplate.cs`
  - `backend/tests/AgriDrone.UnitTests/Application/Notifications/VietnameseEmailTemplatesTests.cs`
- **Chỉnh sửa**:
  - `backend/src/BuildingBlocks/AgriDrone.IntegrationContracts/Notifications/EmailTemplateKeys.cs` & `EmailTemplateVariableKeys.cs`
  - 5 Template hiện có trong `Modules.Notifications/Application/EmailTemplates/` (`SurveyRequestAcknowledgement*`, `SurveyRequestRejected*`, `TenantWelcome*`, `TenantInvitation*`, `V3SurveyResultReleased*`)
  - `backend/src/Modules/AgriDrone.Modules.Notifications/DependencyInjection.cs`
  - 3 EmailDelivery trong `Modules.Identity`: `TenantInvitationEmailDelivery.cs`, `SystemManagerInvitationEmailDelivery.cs`, `PasswordResetEmailDelivery.cs`, và `AcceptTenantInvitationCommandHandler.cs` (dịch `RoleName`)
  - Các điểm phát email Outbox:
    - `ApproveSurveyRequestCommandHandler.cs`
    - `ProposeSurveyAppointmentCommandHandler.cs`
    - `ConfirmSurveyAppointmentCommandHandler.cs`
    - `ProcessSurveyPaymentEventCommandHandler.cs`
    - `SurveyCaptureExecutionCoordinator.cs` (`PostponeAfterPreflightFailureAsync`, `RecordNoShowAsync`, `ScheduleDiseaseCaptureAsync`, `RescheduleDiseaseCaptureAsync`, `CreateQualityReflightAsync`, `CancelOrderAsync`)
    - `SurveyInvoiceTransaction.cs` (`FinalizeSurveyOrderInvoiceCommand`, `CorrectSurveyOrderPreReleaseInvoiceCommand`)
    - `V3OrderLifecycleActions.cs` (`RecordCancellationRefundTransferAsync`)
    - `QualityRefundWorkflow.cs` (`DecideAsync`, `RecordTransferAsync`)
    - `SurveySettlementReleaseCoordinator.cs` (bổ sung `DisplayName`, `farmName`, `serviceName`, `claimDeadlineAt` vào email `v3-survey-result-released`)
  - `backend/src/BuildingBlocks/AgriDrone.Database/DependencyInjection.cs`

---

### Task 3.1: Hạ tầng Format Tiếng Việt & Việt hóa 100% 8 Email Hiện Có

**Interfaces:**
- **Produces** (`AgriDrone.SharedKernel.Application.Abstractions.Notifications.VietnameseEmailFormatting`):
  - `public static string EncodeHtml(string value)` (dùng `HtmlEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement, UnicodeRanges.LatinExtendedA, UnicodeRanges.LatinExtendedB, UnicodeRanges.LatinExtendedAdditional)` để giữ nguyên dấu tiếng Việt sạch).
  - `public static string FormatVietnamDateTime(DateTimeOffset utc)` → `"HH:mm 'ngày' dd/MM/yyyy '(GMT+7)'"`.
  - `public static string FormatVietnamDate(DateTimeOffset utc)` → `"dd/MM/yyyy"`.
  - `public static string FormatVnd(decimal amount)` → `"#,##0 VNĐ"` (dấu chấm ngăn cách hàng nghìn kiểu VN).
  - `public static string SanitizeSubject(string value)` (loại `\r`, `\n`, trim).
  - `public static string WrapHtmlLayout(string heading, string innerBodyHtml)` (khung HTML chuẩn UTF-8 tiếng Việt đồng nhất cho mọi email AgriDrone).

- [x] **Step 1**: Tạo `VietnameseEmailFormatting.cs` trong `SharedKernel/Application/Abstractions/Notifications/`.
- [x] **Step 2**: Việt hóa 5 template trong `Modules.Notifications/Application/EmailTemplates/` (cả `Subject`, `HtmlBody` dùng `WrapHtmlLayout`, và `TextBody`):
  - `SurveyRequestAcknowledgementEmailTemplate`: Tiêu đề `[AgriDrone] Đã tiếp nhận yêu cầu khảo sát {RequestNumber}`.
  - `SurveyRequestRejectedEmailTemplate`: Tiêu đề `[AgriDrone] Yêu cầu khảo sát {RequestNumber} không được phê duyệt` (in nổi bật lý do từ chối).
  - `TenantWelcomeEmailTemplate`: Tiêu đề `[AgriDrone] Chào mừng bạn đến với {TenantName}` (cập nhật `AcceptTenantInvitationCommandHandler.cs:199-205` truyền `RoleName = "Chủ doanh nghiệp"` thay vì `"Tenant Owner"`).
  - `TenantInvitationEmailTemplate`: Tiêu đề `[AgriDrone] Lời mời tham gia {TenantName} với vai trò {RoleName}`.
  - `V3SurveyResultReleasedEmailTemplate`: Nâng cấp layout tiếng Việt, hỗ trợ biến tùy chọn `applicantName`, `farmName`, `surveyServiceName`, `claimDeadlineAt` (nếu thiếu vẫn render bình thường để backward-compatible).
- [x] **Step 3**: Việt hóa 3 `EmailDelivery` trong `Modules.Identity`:
  - `TenantInvitationEmailDelivery.cs`: Tiêu đề `[AgriDrone] Lời mời kích hoạt tài khoản doanh nghiệp {TenantName}`; đổi `"Tenant Owner"` → `"Chủ doanh nghiệp"`; format hạn bằng `FormatVietnamDateTime(expiresAt)` thay `{expiresAt:O}`; dùng `SanitizeSubject` và gán `MessageId: $"tenant-invitation-{invitationId:D}@identity.agridrone"`.
  - `SystemManagerInvitationEmailDelivery.cs`: Tiêu đề `[AgriDrone] Lời mời tham gia vai trò Quản lý vận hành`; format hạn giờ VN.
  - `PasswordResetEmailDelivery.cs`: Tiêu đề `[AgriDrone] Yêu cầu đặt lại mật khẩu tài khoản AgriDrone`; format hạn giờ VN; thêm `MessageId`.
- [x] **Step 4**: Cập nhật `EmailTemplateRendererTests.cs` để khớp nội dung tiếng Việt mới; xác minh không còn chuỗi tiếng Anh nào trong subject/body email.
- [x] **Step 5**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 3.2: Cross-Module Customer Email Resolver (An toàn cho `NewCustomer` chưa kích hoạt)

**Interfaces:**
- **Produces** (`ISurveyCustomerEmailRecipientResolver`):
  - `public sealed record SurveyCustomerEmailContext(string Email, string DisplayName, string OrderNumber, string FarmName, string ServiceName, Guid? TenantId);`
  - `Task<SurveyCustomerEmailContext?> ResolveForOrderAsync(Guid orderId, CancellationToken cancellationToken);`
  - `Task<SurveyCustomerEmailContext?> ResolveForQualityRefundAsync(Guid refundCaseId, CancellationToken cancellationToken);`

- [x] **Step 1**: Tạo `ISurveyCustomerEmailRecipientResolver` (trong `Modules.Surveys/Application/Abstractions/Notifications/`) và implement `SurveyCustomerEmailRecipientResolver` (trong `AgriDrone.Database/Surveys/`, đăng ký DI tại `AgriDrone.Database/DependencyInjection.cs`):
  - Với `ResolveForOrderAsync(orderId)`:
    1. Đọc `order` (`OrderNumber`, `TenantId`, `FarmId`, `SurveyRequestId`, `SurveyServiceId`) + `Farm.Name` + `SurveyService.Name`.
    2. Tìm active Owner trong `identity.tenant_memberships` (`role='OWNER'`, `status='ACTIVE'`) join `identity.users` (`status='ACTIVE'`, `deleted_at IS NULL`) join `identity.tenants` (`status='ACTIVE'`, `deleted_at IS NULL`).
    3. **Fallback bắt buộc (Review Focus #2)**: Nếu có 0 Owner active (khách `NewCustomer` chưa kịp bấm `AcceptTenantInvitation`), đọc `ApplicantEmail` & `ApplicantName` trực tiếp từ `survey.survey_requests` theo `order.SurveyRequestId`.
  - Với `ResolveForQualityRefundAsync(refundCaseId)`: đọc `ReportedBy` từ `survey.quality_refund_cases` → tra `identity.users` (`status='ACTIVE'`, `deleted_at IS NULL`), fallback sang `ResolveForOrderAsync(case.SurveyOrderId)`.
- [x] **Step 2**: Tạo `IQualityRefundEmailOutboxWriter` & `QualityRefundEmailOutboxWriter` (trong `AgriDrone.Database/Notifications/`, chạy chung `DbTransaction` như `QualityRefundNotificationWriter.cs`) để `QualityRefundWorkflow` ghi `OutboxMessage` (`EmailNotificationRequestedV1`) nguyên tử cùng lúc commit DB.
- [x] **Step 3**: Cập nhật `SurveySettlementReleaseCoordinator.cs:580-592` dùng `FullName`, `FarmName`, `ServiceName` và `FormatVietnamDateTime(deadlineExclusive)` khi phát email `v3-survey-result-released`.
- [x] **Step 4**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 3.3: Tạo 9 Template Email Mới & Nối Outbox vào 10 Điểm Nghiệp Vụ Chính

**Interfaces:**
- **Produces** (`EmailTemplateKeys.cs`):
  - `SurveyRequestApproved = "survey-request-approved"`
  - `SurveyAppointmentProposed = "survey-appointment-proposed"`
  - `SurveyAppointmentUpdated = "survey-appointment-updated"`
  - `SurveyDepositPaid = "survey-deposit-paid"`
  - `SurveyInvoicePaymentDue = "survey-invoice-payment-due"`
  - `SurveyOrderCancelled = "survey-order-cancelled"`
  - `SurveyCancellationRefunded = "survey-cancellation-refunded"`
  - `QualityRefundDecided = "quality-refund-decided"`
  - `QualityRefundTransferred = "quality-refund-transferred"`
- **Produces** (`EmailTemplateVariableKeys.cs`): thêm `FarmName`, `DepositAmount`, `TotalAmount`, `DueAmount`, `RefundAmount`, `RetainedAmount`, `PaidAmount`, `VerifiedPoleCount`, `PricePerPole`, `InvoiceRevisionNumber`, `AppointmentStartAt`, `AppointmentEndAt`, `UpdateEventType`, `StatusLabel`, `Reason`, `TransferReference`, `OccurredAt`, `ClaimDeadlineAt`, `CaseId`, `DecisionStatus`, `IsNewCustomer`, `IsFreeReflight`, `FlightDeadlineAt`.

- [x] **Step 1**: Khai báo các hằng số trong `EmailTemplateKeys.cs` và `EmailTemplateVariableKeys.cs`.
- [x] **Step 2**: Tạo đủ 9 lớp `IEmailTemplate` tiếng Việt trong `Modules.Notifications/Application/EmailTemplates/` (đều dùng `VietnameseEmailFormatting.WrapHtmlLayout`, `EncodeHtml`, `SanitizeSubject`, có cả `HtmlBody` và `TextBody`) và đăng ký trong `Modules.Notifications/DependencyInjection.cs`:
  1. `SurveyRequestApprovedEmailTemplate`: Thông báo yêu cầu đã được phê duyệt, mã đơn mới, trang trại, dịch vụ, tiền cọc dự kiến (và ghi chú hướng dẫn kiểm tra email kích hoạt tài khoản nếu là khách mới).
  2. `SurveyAppointmentProposedEmailTemplate`: Thông báo có lịch bay đề xuất mới (ngày giờ VN, ghi chú bay lại miễn phí nếu có), nhắc Owner đăng nhập xác nhận lịch.
  3. `SurveyAppointmentUpdatedEmailTemplate`: Xử lý rõ theo `updateEventType` (`CONFIRMED_AWAITING_DEPOSIT`, `CONFIRMED_READY`, `POSTPONED_PREFLIGHT`, `OWNER_NO_SHOW`, `DISEASE_CAPTURE_SCHEDULED`) với tiêu đề & nội dung tiếng Việt tương ứng từng trường hợp.
  4. `SurveyDepositPaidEmailTemplate`: Biên nhận ghi nhận tiền đặt cọc thành công (số tiền VNĐ, mã đơn, trạng thái đơn mới).
  5. `SurveyInvoicePaymentDueEmailTemplate`: Thông báo hóa đơn cần thanh toán (số trụ nghiệm thu, đơn giá, tổng tiền, tiền cọc đã trừ, số tiền còn lại phải trả, số phiên bản hóa đơn).
  6. `SurveyOrderCancelledEmailTemplate`: Thông báo đơn đã hủy (lý do, tiền cọc giữ lại / số tiền hoàn dự kiến).
  7. `SurveyCancellationRefundedEmailTemplate`: Thông báo đã hoàn tiền hủy đơn (số tiền, mã tham chiếu chuyển khoản, thời gian VN).
  8. `QualityRefundDecidedEmailTemplate`: Thông báo quyết định khiếu nại hoàn tiền (`APPROVED` kèm số tiền duyệt hoàn, hoặc `REJECTED` kèm lý do từ chối).
  9. `QualityRefundTransferredEmailTemplate`: Thông báo đã chuyển khoản hoàn tiền khiếu nại (số tiền, mã tham chiếu, thời gian VN, lưu ý thu hồi quyền truy cập bản kết quả cũ).
- [x] **Step 3**: Nối phát `EmailNotificationRequestedV1` vào **cùng DB transaction Outbox** tại các handler/coordinator sau (luôn bỏ qua nhánh replay để không gửi trùng):
  1. `ApproveSurveyRequestCommandHandler.cs` → `survey-request-approved` (dùng trực tiếp `surveyRequest.ApplicantEmail`/`ApplicantName` cho cả 3 `SurveyRequestKind`).
  2. `ProposeSurveyAppointmentCommandHandler.cs` (nhánh V3 `Capture`) & `SurveyCaptureExecutionCoordinator.CreateQualityReflightAsync` (nhánh tạo lịch `Proposed`) → `survey-appointment-proposed`.
  3. `ConfirmSurveyAppointmentCommandHandler.cs` (nhánh V3 `Capture`) → `survey-appointment-updated` (`CONFIRMED_AWAITING_DEPOSIT` hoặc `CONFIRMED_READY`).
  4. `SurveyCaptureExecutionCoordinator.PostponeAfterPreflightFailureAsync` → `survey-appointment-updated` (`POSTPONED_PREFLIGHT`) **+ bổ sung gọi `notification.publish_order_notice` cho `OWNER` (vá khoảng trống in-app notice)**.
  5. `SurveyCaptureExecutionCoordinator.RecordNoShowAsync` → `survey-appointment-updated` (`OWNER_NO_SHOW`) **+ bổ sung `notification.publish_order_notice` cho `OWNER` (và `ADMIN` nếu `AdminReviewRequired`)**.
  6. `SurveyCaptureExecutionCoordinator.ScheduleDiseaseCaptureAsync` / `RescheduleDiseaseCaptureAsync` → `survey-appointment-updated` (`DISEASE_CAPTURE_SCHEDULED`).
  7. `ProcessSurveyPaymentEventCommandHandler.cs` (`ApplyOrderDepositReceipt` khi deposit `Satisfied`) → `survey-deposit-paid`.
  8. `SurveyInvoiceTransaction.cs` (`FinalizeSurveyOrderInvoiceCommand` & `CorrectSurveyOrderPreReleaseInvoiceCommand` khi `DueAmount > 0`) → `survey-invoice-payment-due`.
  9. `SurveyCaptureExecutionCoordinator.CancelOrderAsync` → `survey-order-cancelled`.
  10. `V3OrderLifecycleActions.RecordCancellationRefundTransferAsync` → `survey-cancellation-refunded`.
  11. `QualityRefundWorkflow.DecideAsync` → `quality-refund-decided`; `QualityRefundWorkflow.RecordTransferAsync` → `quality-refund-transferred` (qua `IQualityRefundEmailOutboxWriter`).
- [x] **Step 4**: Viết unit tests trong `VietnameseEmailTemplatesTests.cs` kiểm tra đủ 14 template: render đúng tiếng Việt có dấu, không HTML-encode hỏng dấu, format giờ GMT+7, format VNĐ, báo `EmailTemplateException` khi thiếu biến bắt buộc, và ca Review Focus #2 (fallback `NewCustomer` chưa kích hoạt).
- [x] **Step 5**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

## Wave 4: Tinh Chỉnh Nghiệp Vụ Manager Nhận Đơn, Trạng Thái `Busy`/`Available` & Checkout

### Bản đồ File Wave 4
- **Tạo mới**:
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/SurveyOrderManagerAssignmentStatus.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/SurveyOrderManagerAssignment.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/SurveyOrderManagerAssignmentConfiguration.cs`
  - `backend/src/BuildingBlocks/AgriDrone.IntegrationContracts/Surveys/IManagerOrderAssignmentCoordinator.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/ManagerOrderAssignmentCoordinator.cs`
  - `backend/src/AgriDrone.Api/Contracts/Surveys/V3/V3ManagerAssignmentRequests.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261209030000_AddBusySystemManagerAvailabilityStatus.cs` (+ `.Designer.cs`)
  - `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261209040000_ManagerOrderAssignmentsAndCheckout.cs` (+ `.Designer.cs`)
  - `backend/tests/AgriDrone.UnitTests/Domain/Surveys/SurveyOrderManagerAssignmentTests.cs`
- **Chỉnh sửa**:
  - `backend/src/Modules/AgriDrone.Modules.Identity/Domain/SystemManagers/SystemManagerAvailabilityStatus.cs` & `SystemManagerProfile.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/DependencyInjection.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/SystemManagers/UpdateSystemManagerAvailability/UpdateSystemManagerAvailabilityCommandHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/SystemManagers/AssignPrimaryFarmManager/AssignPrimaryFarmManagerCommandHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Identity/Application/Features/SystemManagers/SuspendSystemManagerProfile/SuspendSystemManagerProfileCommandHandler.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/SurveyOrder.cs` & `Infrastructure/Persistence/Configurations/SurveyOrderConfiguration.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/DependencyInjection.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Approvals/ApproveSurveyRequest/NewCustomerApprovalOrchestrator.cs`, `ExistingTenantNewFarmApprovalOrchestrator.cs`, `ExistingFarmSurveyApprovalOrchestrator.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Appointments/ProposeSurveyAppointment/ProposeSurveyAppointmentCommandHandler.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/PostgreSqlEnumMappings.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyAppointmentSchedulingRepository.cs` (**vá bẫy dòng 212!**)
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/V3OrderLifecycleActions.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureExecutionCoordinator.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyApprovalProvisioningPort.cs` & `SurveyApprovalReferenceQueries.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/SurveyLifecycleNotificationSql.cs` & `SurveyRealtimeSql.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/DependencyInjection.cs` & `Migrations/AgriDroneSchemaDbContextModelSnapshot.cs`
  - `backend/src/AgriDrone.Api/Controllers/V3/V3SystemManagerSurveyOrdersController.cs`

---

### Task 4.1: Mở rộng `SystemManagerAvailabilityStatus` thêm `Busy` (Migration M3) & Vá Bẫy Availability

**Interfaces:**
- **Produces**:
  - `SystemManagerAvailabilityStatus`: `Available`, `Busy`, `Unavailable`.
  - `SystemManagerProfile.MarkBusy(DateTimeOffset updatedAt)` (`Available` → `Busy`, yêu cầu `Status == Active`).
  - `SystemManagerProfile.ReleaseBusyToAvailable(DateTimeOffset updatedAt)` (chỉ đổi `Busy` → `Available`; giữ nguyên nếu `Unavailable`/`Suspended`).
  - `SystemManagerProfile.CanBeAssigned(DateTimeOffset now)` = `Status == Active && Availability == Available`.
  - `SystemManagerProfile.CanOperate(DateTimeOffset now)` = `Status == Active` (giữ nguyên).

- [x] **Step 1**: Thêm `Busy` vào `SystemManagerAvailabilityStatus.cs`, thêm `MarkBusy` và `ReleaseBusyToAvailable` vào `SystemManagerProfile.cs`.
- [x] **Step 2**: Đăng ký mapping PG enum mới đồng bộ tại `Modules.Identity/DependencyInjection.cs`, `Modules.Surveys/DependencyInjection.cs`, và `AgriDrone.Database/PostgreSqlEnumMappings.cs`.
- [x] **Step 3**: Tạo migration `20261209030000_AddBusySystemManagerAvailabilityStatus.cs` với `migrationBuilder.Sql("ALTER TYPE system.system_manager_availability_status ADD VALUE IF NOT EXISTS 'BUSY';", suppressTransaction: true);` và `Down` no-op + cập nhật `.Designer.cs` + `AgriDroneSchemaDbContextModelSnapshot.cs`.
- [x] **Step 4**: **Vá bẫy nghiêm trọng tại `SurveyAppointmentSchedulingRepository.cs:212`** (Review Focus #3): đổi điều kiện `AND profile.availability = 'AVAILABLE'` thành `AND profile.status = 'ACTIVE'` để Manager đang `Busy` vẫn đề xuất được lịch bay cho chính đơn đang giữ.
- [x] **Step 5**: Cập nhật `UpdateSystemManagerAvailabilityCommandHandler.cs`: không cho Admin set trực tiếp `Availability = Busy` bằng tay và chặn chuyển `Busy` → `Available` nếu Manager đang có bản ghi `SurveyOrderManagerAssignment` ở trạng thái `Assigned`/`Accepted` (kiểm tra qua port `IActiveManagerAssignmentGuard`, trả `409 MANAGER_HAS_ACTIVE_UNCHECKED_OUT_ORDER`). Bổ sung guard `IActiveCaptureAssignmentGuard` cho `AssignPrimaryFarmManagerCommandHandler.cs` và `SuspendSystemManagerProfileCommandHandler.cs`.
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 4.2: Aggregate/Entity `SurveyOrderManagerAssignment` & Schema Khóa Cứng 1 Manager = 1 Đơn Bận (Migration M4)

**Interfaces:**
- **Produces**:
  - Enum `SurveyOrderManagerAssignmentStatus`: `Assigned`, `Accepted`, `Rejected`, `CheckedOut`, `Reassigned`, `Cancelled` (kèm `public static bool CanTransition(...)` thỏa Architecture Tests!).
  - Entity `SurveyOrderManagerAssignment`:
    - `Id`, `SurveyOrderId`, `TenantId`, `FarmId`, `SystemManagerProfileId`, `Status`, `AssignedBy`, `AssignedAt`, `AssignmentReason`, `OperationId`, `AcceptedAt`, `AcceptOperationId`, `AcceptNote`, `RejectedAt`, `RejectOperationId`, `RejectionReason`, `CheckedOutAt`, `CheckoutOperationId`, `CheckoutNote`, `ReleasedAt`, `ReleaseReason`, `CreatedAt`, `UpdatedAt`.
    - Domain methods: `CreateAssigned(...)`, `Accept(Guid operationId, string? note, DateTimeOffset acceptedAt)`, `Decline(Guid operationId, string reason, DateTimeOffset rejectedAt)`, `CheckOut(Guid operationId, string? note, DateTimeOffset checkedOutAt)`, `MarkReassigned(string reason, DateTimeOffset releasedAt)`, `MarkCancelled(string reason, DateTimeOffset releasedAt)`.
  - `SurveyOrder.CurrentManagerAssignmentId` (`Guid?`) & `SurveyOrder.ClearAssignedManager()`.

- [x] **Step 1**: Tạo `SurveyOrderManagerAssignmentStatus.cs` và `SurveyOrderManagerAssignment.cs` trong `Modules.Surveys/Domain/Orders/` với state machine chuẩn (`Assigned -> Accepted | Rejected | Reassigned | Cancelled`; `Accepted -> CheckedOut | Reassigned | Cancelled`).
- [x] **Step 2**: Cập nhật `SurveyOrder.cs`: thêm `CurrentManagerAssignmentId`, cập nhật `AssignManager(Guid profileId, Guid? assignmentId = null)`, thêm `ClearAssignedManager()`.
- [x] **Step 3**: Tạo `SurveyOrderManagerAssignmentConfiguration.cs`:
  - Bảng `survey.survey_order_manager_assignments`.
  - Unique index `uq_order_mgr_assignments_one_active_per_order` trên `(survey_order_id)` WHERE `status IN ('ASSIGNED', 'ACCEPTED')`.
  - Unique index `uq_order_mgr_assignments_one_active_per_manager` trên `(system_manager_profile_id)` WHERE `status IN ('ASSIGNED', 'ACCEPTED')` (**khóa cứng 1 Manager tối đa 1 đơn bận chưa checkout ở DB!**).
  - Unique index `uq_order_mgr_assignments_operation` trên `(survey_order_id, operation_id)`.
  - FK `Restrict` tới `survey.survey_orders(id)` và `identity.system_manager_profiles(id)` (trong `CrossModuleRelationshipConfiguration.cs`).
- [x] **Step 4**: Tạo migration `20261209040000_ManagerOrderAssignmentsAndCheckout` (+ `.Designer.cs` + `AgriDroneSchemaDbContextModelSnapshot.cs`).
  - *Chiến lược dữ liệu cũ an toàn*: Không tạo active assignment hàng loạt cho các đơn `Completed`/`Cancelled`; với các đơn V3 cũ chưa hoàn tất, chỉ tạo `ACCEPTED` assignment cho đơn mới nhất của mỗi Manager (tránh lỗi unique index nếu dữ liệu test cũ có 1 Manager gắn nhiều đơn) và cập nhật `Availability = 'BUSY'` tương ứng.
- [x] **Step 5**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 4.3: Coordinator Nhận Đơn, Từ Chối Nhận Đơn, Checkout & Đồng Bộ Lock Rank 1 → Rank 2

**Interfaces:**
- **Consumes**: `SystemManagerProfile.MarkBusy/ReleaseBusyToAvailable` (Task 4.1), `SurveyOrderManagerAssignment` (Task 4.2).
- **Produces** (`IManagerOrderAssignmentCoordinator` trong `AgriDrone.IntegrationContracts/Surveys/`):
  - `Task<Result<ManagerOrderAssignmentActionView>> AcceptOrderAsync(Guid orderId, uint expectedOrderVersion, Guid operationId, string? note, CancellationToken)`
  - `Task<Result<ManagerOrderAssignmentActionView>> DeclineOrderAsync(Guid orderId, uint expectedOrderVersion, Guid operationId, string reason, CancellationToken)`
  - `Task<Result<ManagerOrderAssignmentActionView>> CheckoutOrderAsync(Guid orderId, uint expectedOrderVersion, Guid operationId, string? note, CancellationToken)`

- [x] **Step 1**: Tạo `IManagerOrderAssignmentCoordinator` và implement `ManagerOrderAssignmentCoordinator` trong `AgriDrone.Database/Surveys/` (đăng ký DI tại `AgriDrone.Database/DependencyInjection.cs`):
  - **`AcceptOrderAsync`**:
    - Lock ADR 0020: Rank 1 (`SystemManagerProfile FOR SHARE`) → Rank 2 (`SurveyOrder FOR UPDATE`) → active `SurveyOrderManagerAssignment FOR UPDATE`.
    - Kiểm tra replay idempotency theo `AcceptOperationId` (khớp payload trả `IsReplay = true`, khác trả `409`).
    - Kiểm tra `order.Version == expectedOrderVersion`, `order.Status` chưa `Cancelled`/`Completed`, `assignment.Status == Assigned` và thuộc caller.
    - Gọi `assignment.Accept(operationId, note, now)`, ghi `AuditLog` (`MANAGER_ACCEPT_ORDER`), phát notice cho `ADMIN` (`SURVEY_ORDER_MANAGER_ACCEPTED`) + SSE `SURVEY_ORDER`.
  - **`DeclineOrderAsync`**:
    - Lock ADR 0020: Rank 1 (`SystemManagerProfile FOR UPDATE`) → Rank 2 (`SurveyOrder FOR UPDATE`) → active `SurveyOrderManagerAssignment FOR UPDATE`.
    - Kiểm tra replay theo `RejectOperationId`; chỉ cho phép khi `assignment.Status == Assigned` (chưa nhận, chưa có `SurveyAppointment` active, chưa có `CaptureAttempt`).
    - Gọi `assignment.Decline(operationId, reason, now)`, `order.ClearAssignedManager()`, `profile.ReleaseBusyToAvailable(now)`, ghi `AuditLog` (`MANAGER_DECLINE_ORDER`), phát notice cho `ADMIN` (`SURVEY_ORDER_MANAGER_DECLINED`) + SSE `SURVEY_ORDER`.
  - **`CheckoutOrderAsync`**:
    - Lock ADR 0020: Rank 1 (`SystemManagerProfile FOR UPDATE`) → Rank 2 (`SurveyOrder FOR UPDATE`) → active `SurveyOrderManagerAssignment FOR UPDATE` → Rank 7/8 (`CaptureAttempt` & `DroneMission`).
    - Kiểm tra replay theo `CheckoutOperationId`.
    - **Chốt chặn điều kiện Checkout (theo A3)**:
      1. Caller là Manager của active assignment và `assignment.Status == Accepted`.
      2. Không có `CaptureAttempt.Status == InFlight` hoặc `DroneMission.Status == InFlight` (`order.Status != Capturing`).
      3. Đơn phải ở trạng thái đã hoàn tất bay & chốt dữ liệu đầu vào: `order.Status is AwaitingInputReview or AwaitingProcessing or Processing or AwaitingSettlement or Completed or Cancelled` (và không có `CaptureAttempt` đang ở `Planned`/`PreflightReady`/`InFlight`/`AwaitingUpload`/`ReflightRequired`/`FlightFailed` chưa xử lý). Nếu chưa đạt → trả `409 MANAGER_CHECKOUT_NOT_ELIGIBLE` (nêu rõ trạng thái hiện tại).
      4. *(Móc nối sang Wave 5)*: Nếu `CurrentFlightDeadlineAt` có giá trị và `now > CurrentFlightDeadlineAt` mà chưa có bản ghi giải trình + bằng chứng MinIO hợp lệ → trả `409 MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED`.
    - Gọi `assignment.CheckOut(operationId, note, now)`, `profile.ReleaseBusyToAvailable(now)` (giữ nguyên `order.AssignedSystemManagerProfileId` để Manager tiếp tục làm bước review/chốt hóa đơn cho đơn cũ trong khi đã rảnh nhận lịch bay mới!), ghi `AuditLog` (`MANAGER_CHECKOUT_ORDER`), phát notice cho `ADMIN` (`MANAGER_CHECKED_OUT_AVAILABLE`) + SSE `SURVEY_ORDER`.
- [x] **Step 2**: Chặn đề xuất lịch bay khi chưa bấm Nhận đơn:
  - Trong `SurveyAppointmentSchedulingRepository.GetForManagerProposalAsync` & `ProposeSurveyAppointmentCommandHandler` (nhánh V3 `CAPTURE`): kiểm tra nếu đơn có `CurrentManagerAssignmentId` với trạng thái `Assigned` (chưa `Accepted`) → trả `409 MANAGER_ACCEPTANCE_REQUIRED` (`"Manager must accept the assigned order before proposing a flight appointment."`).
- [x] **Step 3**: Đồng bộ khóa `Busy` & tự giải phóng tại **3 luồng tạo/đổi/hủy đơn** (Review Focus #4 — giữ chặt ADR 0020 Rank 1 → Rank 2):
  1. **Approve Request (`ApproveSurveyRequest` + 3 Orchestrators + `SurveyApprovalProvisioningPort`)**:
     - Lock `SystemManagerProfile` được chọn (`FOR UPDATE` tại Rank 1), kiểm tra `Status == Active && Availability == Available` và không có active `SurveyOrderManagerAssignment`.
     - Luôn gọi `order.AssignManager(managerId, assignment.Id)`, tạo `SurveyOrderManagerAssignment.CreateAssigned(...)`, và gọi `profile.MarkBusy(approvedAt)`.
  2. **Admin Reassign Order Manager (`V3OrderLifecycleActions.AssignManagerAsync`)**:
     - Discovery Manager cũ của đơn trước khi lock; sau đó khóa **cả Manager cũ (nếu có) và Manager mới theo thứ tự `ProfileId` tăng dần (`FOR UPDATE` Rank 1)** TRƯỚC khi khóa `SurveyOrder` (`FOR UPDATE` Rank 2)!
     - Kiểm tra Manager mới `Status == Active && Availability == Available` và không có active assignment khác (nếu đang bận → trả `409 MANAGER_NOT_AVAILABLE_FOR_ASSIGNMENT`).
     - Nếu có assignment cũ đang `Assigned`/`Accepted`: gọi `oldAssignment.MarkReassigned(reason, now)` và giải phóng Manager cũ bằng `oldProfile.ReleaseBusyToAvailable(now)`.
     - Tạo assignment mới `CreateAssigned(...)`, gọi `order.AssignManager(managerProfileId, newAssignment.Id)` và `newProfile.MarkBusy(now)`.
  3. **Cancel Order (`SurveyCaptureExecutionCoordinator.CancelOrderAsync`)**:
     - Discovery active assignment's `SystemManagerProfileId` (nếu có) để khóa `SystemManagerProfile` ở Rank 1 (`FOR UPDATE`) TRƯỚC Rank 2 (`SurveyOrder FOR UPDATE`).
     - Khi hủy thành công: chuyển active assignment sang `Cancelled` (`MarkCancelled`) và gọi `profile.ReleaseBusyToAvailable(now)`.
- [x] **Step 4**: Expose 3 endpoint trên `V3SystemManagerSurveyOrdersController.cs` (policy `SystemManager`):
  - `POST /api/v3/system-manager/survey-orders/{orderId:guid}/accept`
  - `POST /api/v3/system-manager/survey-orders/{orderId:guid}/decline`
  - `POST /api/v3/system-manager/survey-orders/{orderId:guid}/checkout`
- [x] **Step 5**: Viết unit tests (`SurveyOrderManagerAssignmentTests.cs`) & đặc tả ca tích hợp V3-10 cho Review Focus #3 & #4 (concurrent assign race, accept -> propose -> freeze -> checkout -> available, cancel releases busy, unavailable not flipped to available).
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

## Wave 5: Cấu Hình Deadline Hoàn Thành Lịch Bay (Admin Config), Giải Trình & Bằng Chứng Vượt Hạn, và Xem Lịch Manager

### Bản đồ File Wave 5
- **Tạo mới**:
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Policies/ManagerFlightDeadlinePolicy.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/ManagerFlightDeadlineCalculator.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/ManagerDeadlineOverrunEnums.cs` (`ManagerDeadlineOverrunKind`, `ManagerDeadlineOverrunReviewStatus`, `ManagerDeadlineOverrunReasonCodes`)
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/ManagerFlightDeadlineOverrun.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/ManagerFlightDeadlinePolicyConfiguration.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/ManagerFlightDeadlineOverrunConfiguration.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Orders/IManagerDeadlineEvidenceStorage.cs`
  - `backend/src/Integrations/AgriDrone.Integrations.Media/ManagerDeadlineEvidenceStorage.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/ManagerFlightDeadlinePolicies/` (Commands/Queries/Validators/Handlers: `PublishManagerFlightDeadlinePolicy`, `GetManagerFlightDeadlinePolicies`, `GetActiveManagerFlightDeadlinePolicy`)
  - `backend/src/BuildingBlocks/AgriDrone.IntegrationContracts/Surveys/IManagerFlightDeadlineOverrunCoordinator.cs`
  - `backend/src/BuildingBlocks/AgriDrone.IntegrationContracts/Surveys/ISystemManagerScheduleQueries.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/ManagerFlightDeadlineOverrunCoordinator.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SystemManagerScheduleQueries.cs`
  - `backend/src/AgriDrone.Api/Contracts/Surveys/V3/V3ManagerFlightDeadlineContracts.cs`
  - `backend/src/AgriDrone.Api/Controllers/V3/V3SystemAdminManagerDeadlinePoliciesController.cs`
  - `backend/src/AgriDrone.Api/Controllers/V3/V3SystemAdminManagerSchedulesController.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261209050000_ManagerFlightDeadlinePolicyAndOverruns.cs` (+ `.Designer.cs`)
  - `backend/tests/AgriDrone.UnitTests/Domain/Surveys/ManagerFlightDeadlineTests.cs`
- **Chỉnh sửa**:
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/SurveyOrderManagerAssignment.cs` & `SurveyOrderManagerAssignmentConfiguration.cs`
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Approvals/ApproveSurveyRequest/ApproveSurveyRequestCommand.cs` & `ApproveSurveyRequestCommandHandler.cs`
  - `backend/src/AgriDrone.Api/Contracts/Surveys/Approvals/ApproveSurveyRequest.cs` & `Controllers/V3/V3SystemAdminSurveyRequestsController.cs`
  - `backend/src/AgriDrone.Api/Contracts/Surveys/V3/V3OrderLifecycleContracts.cs` (thêm `int? FlightDeadlineDays` vào `AssignV3OrderManagerRequest`) & `Controllers/V3/V3SystemAdminSurveyOrdersController.cs`
  - `backend/src/AgriDrone.Api/Controllers/V3/V3SystemManagerSurveyOrdersController.cs` (thêm upload bằng chứng, nộp overrun/extension, và `GET /api/v3/system-manager/my-schedule` hoặc trên `SystemManagerWorkController`)
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/V3OrderLifecycleActions.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/ManagerOrderAssignmentCoordinator.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureExecutionCoordinator.cs` (`CreateQualityReflightAsync`, `ScheduleDiseaseCaptureAsync`, `RescheduleDiseaseCaptureAsync`)
  - `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Appointments/ProposeSurveyAppointment/ProposeSurveyAppointmentCommandHandler.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SystemManagerSurveyOrderQueries.cs` & `V3SystemAdminSurveyOrderQueries.cs`
  - `backend/src/Integrations/AgriDrone.Integrations.Media/DependencyInjection.cs`
  - `backend/src/BuildingBlocks/AgriDrone.Database/PostgreSqlEnumMappings.cs`, `DependencyInjection.cs`, `Migrations/AgriDroneSchemaDbContextModelSnapshot.cs`

---

### Task 5.1: Chính Sách Deadline Do Admin Cấu Hình (Versioned Policy — Không Hard-Code) & Migration M5

**Interfaces:**
- **Produces**:
  - Entity `ManagerFlightDeadlinePolicy` (`survey.manager_flight_deadline_policies`):
    - `Id`, `VersionNumber` (unique), `PredecessorVersionId`, `DefaultDeadlineDays` (`1..90`), `MinAllowedDeadlineDays` (`1..90`), `MaxAllowedDeadlineDays` (`1..180`, `>= MinAllowedDeadlineDays`, `DefaultDeadlineDays` nằm trong `[Min, Max]`), `AllowPerOrderOverride` (`bool`), `TimeZoneId` (`"Asia/Ho_Chi_Minh"`), `EffectiveFrom`, `EffectiveTo`, `CreatedBy`, `CreatedAt`, `ReasonCode` (`1..100`), `EvidenceReference` (`?500`).
  - `ManagerFlightDeadlineCalculator.Calculate(DateTimeOffset assignedAtUtc, int deadlineDays, string timeZoneId) -> ManagerFlightDeadlineResult(DateOnly DeadlineLocalDate, DateTimeOffset DeadlineAtUtc, string TimeZoneId)`:
    - Quy đổi `assignedAtUtc` sang múi giờ `Asia/Ho_Chi_Minh`, cộng `deadlineDays` ngày lịch, chốt `DeadlineAtUtc` là cuối ngày `DeadlineLocalDate` (`23:59:59.999999` giờ VN, quy về UTC).
  - Admin API (`/api/v3/system-admin/manager-flight-deadline-policies`, policy `SystemAdmin`):
    - `GET /` (danh sách phiên bản), `GET /active` (chính sách đang hiệu lực), `POST /` (ban hành phiên bản mới với `ExpectedLatestVersion`, tự đóng `EffectiveTo = now` của bản cũ trong transaction, ghi `AuditLog`).

- [x] **Step 1**: Tạo `ManagerFlightDeadlinePolicy.cs`, `ManagerFlightDeadlineCalculator.cs`, `ManagerDeadlineOverrunEnums.cs`, và `ManagerFlightDeadlineOverrun.cs` trong `Modules.Surveys/Domain/`.
- [x] **Step 2**: Mở rộng `SurveyOrderManagerAssignment.cs` với các trường deadline bất biến theo lịch sử:
  - `FlightDeadlinePolicyVersionId` (`Guid?`), `FlightDeadlineDays` (`int?`), `InitialFlightDeadlineAt` (`DateTimeOffset?`), `CurrentFlightDeadlineAt` (`DateTimeOffset?`), `DeadlineLocalDate` (`DateOnly?`), `DeadlineTimeZoneId` (`string?`) — đặt check constraint **all-or-none** (hoặc tất cả non-null, hoặc tất cả null cho các bản ghi backfill trước Wave 5), trong khi factory `CreateAssigned(...)` bắt buộc đủ 6 giá trị non-null cho mọi lượt giao mới.
  - Bổ sung method `ApplyApprovedDeadlineExtension(DateTimeOffset newDeadlineAtUtc, DateOnly newLocalDate, int addedDays, DateTimeOffset updatedAt)` (giữ nguyên `InitialFlightDeadlineAt`, chỉ tịnh tiến `CurrentFlightDeadlineAt`).
- [x] **Step 3**: Cấu hình EF Core (`ManagerFlightDeadlinePolicyConfiguration.cs`, `ManagerFlightDeadlineOverrunConfiguration.cs`, cập nhật `SurveyOrderManagerAssignmentConfiguration.cs`), đăng ký PG enums mới (`manager_deadline_overrun_kind`, `manager_deadline_overrun_review_status`) tại cả 3 chỗ mapping, tạo migration `20261209050000_ManagerFlightDeadlinePolicyAndOverruns` (+ `.Designer.cs` + `AgriDroneSchemaDbContextModelSnapshot.cs`).
- [x] **Step 4**: Viết Commands/Queries/Validators/Handlers cho `ManagerFlightDeadlinePolicies` và controller `V3SystemAdminManagerDeadlinePoliciesController.cs`.
- [x] **Step 5**: Nối resolve deadline (dưới lock Rank 0 `FOR SHARE` trên `ManagerFlightDeadlinePolicy` đang hiệu lực — **fail-closed `409 MANAGER_FLIGHT_DEADLINE_POLICY_NOT_CONFIGURED` nếu Admin chưa cấu hình, tuyệt đối không hard-code số ngày mặc định!**) vào:
  - `ApproveSurveyRequest`: thêm `int? FlightDeadlineDays` tùy chọn trên `ApproveSurveyRequest` DTO & `ApproveSurveyRequestCommand`, bổ sung vào `SurveyApprovalCommandFingerprint.Create(command)` để idempotency phát hiện sai khác payload, kiểm tra `AllowPerOrderOverride` và khoảng `[Min, Max]`, và truyền biến `FlightDeadlineAt` vào email `survey-request-approved` (Wave 3).
  - `V3OrderLifecycleActions.AssignManagerAsync`: thêm `int? flightDeadlineDays` tùy chọn trên `AssignV3OrderManagerRequest`; khi đổi Manager mới sẽ tính mốc deadline mới theo policy/override của lượt giao mới.
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 5.2: Kho Bằng Chứng MinIO, Luồng Nộp Giải Trình/Gia Hạn Vượt Deadline & Chốt Chặn Cứng

**Interfaces:**
- **Produces**:
  - `IManagerDeadlineEvidenceStorage` (`UploadAsync(Guid tenantId, Guid orderId, Stream content, CancellationToken) -> Task<DeadlineEvidenceUploadResult>`, `ExistsAsync(Guid tenantId, Guid orderId, string reference, CancellationToken) -> Task<bool>`, `GetDownloadUriAsync(string reference, CancellationToken) -> Task<Uri>`).
  - `IManagerFlightDeadlineOverrunCoordinator`:
    - `SubmitOverrunAsync(Guid orderId, Guid operationId, ManagerDeadlineOverrunKind kind, string reasonCode, string reasonDescription, string evidenceReference, string evidenceSummary, int? requestedExtensionDays, CancellationToken) -> Task<Result<ManagerDeadlineOverrunView>>`
    - `DecideOverrunAsync(Guid orderId, Guid overrunId, Guid operationId, bool approve, string adminNote, int? approvedExtensionDays, CancellationToken) -> Task<Result<ManagerDeadlineOverrunView>>`
    - `GetOrderOverrunsAsync(Guid orderId, CancellationToken) -> Task<Result<IReadOnlyList<ManagerDeadlineOverrunView>>>`
    - `GetEvidenceDownloadUriAsync(Guid orderId, Guid overrunId, CancellationToken) -> Task<Result<Uri>>`

- [x] **Step 1**: Tạo `ManagerDeadlineEvidenceStorage.cs` trong `Integrations/AgriDrone.Integrations.Media/` (theo đúng mẫu `RefundEvidenceStorage.cs`, đăng ký DI tại `DependencyInjection.cs`):
  - Prefix riêng: `minio://{bucket}/deadline-overrun-evidence/{tenantId:D}/{orderId:D}/`.
  - Giới hạn ≤ 5 MB; xác thực magic bytes thật cho **PNG**, **JPEG**, và **PDF** (`%PDF-`); `ExistsAsync` kiểm tra đúng prefix + UUID filename + `IObjectStorage.GetInfoAsync`.
- [x] **Step 2**: Implement `ManagerFlightDeadlineOverrunCoordinator` trong `AgriDrone.Database/Surveys/`:
  - **`SubmitOverrunAsync`**:
    - Kiểm tra `reasonCode` thuộc danh mục chuẩn (`WEATHER_ADVERSE`, `CUSTOMER_RESCHEDULE`, `EQUIPMENT_INCIDENT`, `AIRSPACE_RESTRICTION`, `SITE_ACCESS_BLOCKED`, `OTHER_VERIFIED`), `reasonDescription` dài `10..1000` ký tự, `evidenceSummary` dài `5..300` ký tự.
    - **Gọi `IManagerDeadlineEvidenceStorage.ExistsAsync(order.TenantId, order.Id, evidenceReference)` bên ngoài SQL transaction (hoặc trước khi ghi DB)** — nếu không tồn tại/sai prefix/rỗng → trả **`422 MANAGER_DEADLINE_EVIDENCE_INVALID`** (Review Focus #5).
    - Lock ADR 0020 Rank 1 (`SystemManagerProfile FOR SHARE`) → Rank 2 (`SurveyOrder FOR UPDATE`) → active `SurveyOrderManagerAssignment FOR UPDATE`.
    - Kiểm tra replay `OperationId`, thêm bản ghi bất biến `ManagerFlightDeadlineOverrun` (`ReviewStatus = PendingAdminReview`), ghi `AuditLog`, phát thông báo chuông + SSE cho `SYSTEM_ADMIN` (`MANAGER_DEADLINE_OVERRUN_SUBMITTED`).
  - **`DecideOverrunAsync` (System Admin)**:
    - Lock ADR 0020 Rank 0 (`ManagerFlightDeadlinePolicy FOR SHARE`) → Rank 1 (`Admin FOR SHARE`) → Rank 2 (`SurveyOrder FOR UPDATE`) → `SurveyOrderManagerAssignment FOR UPDATE` (hỗ trợ cả `Accepted` cho `ExtensionRequest` lẫn `CheckedOut` cho hậu kiểm `OverrunExplanation`) → `ManagerFlightDeadlineOverrun FOR UPDATE`.
    - Nếu `approve == true` và `kind == ExtensionRequest` (hoặc có `approvedExtensionDays > 0`): tính `newDeadlineAt` theo `ManagerFlightDeadlineCalculator`, gọi `assignment.ApplyApprovedDeadlineExtension(...)` (giữ nguyên `InitialFlightDeadlineAt`, cập nhật `CurrentFlightDeadlineAt`), ghi `AuditLog`, phát notice + SSE cho `MANAGER` (`MANAGER_DEADLINE_EXTENSION_DECIDED`).
    - Nếu `kind == OverrunExplanation` (hậu kiểm sau Checkout — Cách 1): `approve == true` ghi nhận lý do chính đáng (`Approved`); `approve == false` ghi nhận vi phạm KPI (`Rejected`, bắt buộc `adminNote`), **không** khóa lại trạng thái `Available` của Manager nếu đã checkout.
    - Nếu `approve == false` ở `ExtensionRequest`: lưu `ReviewStatus = Rejected`, bắt buộc `adminNote`, giữ nguyên `CurrentFlightDeadlineAt`, phát notice cho `MANAGER`.
- [x] **Step 3**: Gắn **2 chốt chặn cứng vượt deadline (Hard Gates)** (Review Focus #5):
  1. **Khi đề xuất / đổi lịch bay / bay lại** (`ProposeSurveyAppointmentCommandHandler`, `SurveyCaptureExecutionCoordinator.CreateQualityReflightAsync`, `ScheduleDiseaseCaptureAsync`, `RescheduleDiseaseCaptureAsync`):
     - Nếu `proposedEndAt > assignment.CurrentFlightDeadlineAt` (hoặc `now > assignment.CurrentFlightDeadlineAt`) → **CHẶN CỨNG** trả `409 MANAGER_FLIGHT_DEADLINE_EXCEEDED` kèm `extensions: { currentFlightDeadlineAt, deadlineLocalDate }` (Manager bắt buộc gửi `ExtensionRequest` kèm lý do + bằng chứng ảnh/PDF MinIO và được **Admin duyệt gia hạn** trước khi đặt lịch vượt hạn!).
  2. **Khi Manager Checkout (`ManagerOrderAssignmentCoordinator.CheckoutOrderAsync`) — Cách 1 (Hậu kiểm)**:
     - Nếu `now > assignment.CurrentFlightDeadlineAt`: kiểm tra đã tồn tại ít nhất 1 `ManagerFlightDeadlineOverrun` thuộc `assignment.Id` có `EvidenceReference` hợp lệ trên MinIO và `ReviewStatus != Rejected` chưa; nếu chưa → **CHẶN CỨNG** trả `409 MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED` kèm `extensions: { currentFlightDeadlineAt, overdueHours }`.
     - Ngay khi Manager đã nộp `OverrunExplanation` (lý do + bằng chứng MinIO xác thực, `ReviewStatus = PendingAdminReview`) → cho phép bấm **Checkout về `Available` ngay**, đồng thời giữ bản ghi đó trong hàng đợi **Admin hậu kiểm** (`GET /api/v3/system-admin/survey-orders/{orderId}/deadline-overruns`).
- [x] **Step 4**: Expose endpoints:
  - Trên `V3SystemManagerSurveyOrdersController` (policy `SystemManager`):
    - `POST /api/v3/system-manager/survey-orders/{orderId:guid}/deadline-overrun-evidence` (`multipart/form-data`)
    - `POST /api/v3/system-manager/survey-orders/{orderId:guid}/deadline-overruns`
    - `GET /api/v3/system-manager/survey-orders/{orderId:guid}/deadline-overruns`
  - Trên `V3SystemAdminSurveyOrdersController` (policy `SystemAdmin`):
    - `GET /api/v3/system-admin/survey-orders/{orderId:guid}/deadline-overruns`
    - `POST /api/v3/system-admin/survey-orders/{orderId:guid}/deadline-overruns/{overrunId:guid}/decide`
    - `GET /api/v3/system-admin/survey-orders/{orderId:guid}/deadline-overruns/{overrunId:guid}/evidence-url`
- [x] **Step 5**: Viết unit tests (`ManagerFlightDeadlineTests.cs`) cho `ManagerFlightDeadlinePolicy`, `ManagerFlightDeadlineCalculator` (biên `23:59:59 GMT+7`), và Review Focus #5.
- [x] **Step 6**: Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` → Xác nhận `0 Warning, 0 Error`.

---

### Task 5.3: Màn Hình Admin Xem Lịch Manager Đang Gán, Trạng Thái Khóa Deadline & API Tự Xem Lịch Của Manager

**Interfaces:**
- **Produces** (`ISystemManagerScheduleQueries`):
  - `GetManagerAvailabilityBoardAsync(SystemManagerAvailabilityFilter filter, PagedRequest page, CancellationToken) -> Task<PagedResult<SystemManagerAvailabilityBoardItem>>`
  - `GetManagerScheduleDetailAsync(Guid managerProfileId, CancellationToken) -> Task<SystemManagerScheduleDetailView?>`
  - `GetMyScheduleAsync(Guid actorUserId, CancellationToken) -> Task<SystemManagerScheduleDetailView?>`

- [x] **Step 1**: Tạo `ISystemManagerScheduleQueries` (trong `IntegrationContracts/Surveys/`) và implement `SystemManagerScheduleQueries` (trong `AgriDrone.Database/Surveys/`, đăng ký DI):
  - **`GetManagerAvailabilityBoardAsync`**:
    - Hỗ trợ lọc theo `Availability` (`AVAILABLE`/`BUSY`/`UNAVAILABLE`), `OnlyAssignable` (`bool?`), `HasOverdueDeadline` (`bool?`), `Search` (tên/email/SĐT).
    - Trả đầy đủ: `ProfileId`, `UserId`, `FullName`, `Email`, `Phone`, `ProfileStatus`, `Availability`, `CanBeAssignedNewOrder` (`bool`), `AssignmentBlockReason` (`null` | `PROFILE_SUSPENDED` | `PROFILE_UNAVAILABLE` | `BUSY_WITH_ACTIVE_ORDER_WITHIN_DEADLINE` | `BUSY_WITH_OVERDUE_ORDER_PENDING_CHECKOUT`), và `ActiveAssignmentSummary` (`OrderId`, `OrderNumber`, `TenantName`, `FarmName`, `OrderStatus`, `AssignmentStatus`, `AcceptedAt`, `FlightDeadlineDays`, `CurrentFlightDeadlineAt`, `DeadlineLocalDate`, `IsOverdue`, `HasPendingOverrunReview`, `CurrentAppointmentStartAt`, `CurrentAppointmentEndAt`, `CurrentAppointmentStatus`).
  - **`GetManagerScheduleDetailAsync` & `GetMyScheduleAsync`**:
    - Trả thông tin hồ sơ, `Availability`, `CanBeAssignedNewOrder`, `AssignmentBlockReason`, chi tiết đầy đủ đơn đang giữ chưa checkout (gồm lịch bay hiện tại `SurveyAppointment`, `CaptureAttempt`/`DroneMission`/`DroneCode`, toàn bộ mốc deadline `InitialFlightDeadlineAt`/`CurrentFlightDeadlineAt`, `IsOverdue`, cờ `CanCheckout` + `CheckoutBlockReason`, danh sách `DeadlineOverruns`), và tối đa 10 đơn đã checkout gần nhất để Admin theo dõi lịch sử đúng hạn.
- [x] **Step 2**: Tạo controller mới `V3SystemAdminManagerSchedulesController.cs` (`[Route("api/v3/system-admin/managers")]`, `[Authorize(Policy = AccessAuthorizationPolicies.SystemAdmin)]`):
  - `GET /api/v3/system-admin/managers/availability`
  - `GET /api/v3/system-admin/managers/{profileId:guid}/schedule`
- [x] **Step 3**: Thêm `GET /api/v3/system-manager/survey-orders/my-schedule` (hoặc trên `SystemManagerWorkController` tại `GET /api/system-manager/schedule`, policy `SystemManager`) để Manager xem trạng thái `Busy`/`Available`, deadline đơn đang giữ và điều kiện Checkout.
- [x] **Step 4**: Bổ sung các trường `AssignmentStatus`, `AcceptedAt`, `CheckedOutAt`, `FlightDeadlineDays`, `CurrentFlightDeadlineAt`, `IsDeadlineOverdue`, `CanCheckout` vào `SystemManagerSurveyOrderQueries.cs` (`GET /api/system-manager/survey-orders`) và `V3SystemAdminSurveyOrderQueries.cs` (`GET /api/v3/system-admin/survey-orders/{orderId}`).
- [x] **Step 5**: Cập nhật `docs/contracts/survey-business-v3.md`, `docs/testing/v3-business-acceptance.md` (bổ sung ca nghiệm thu `V3-T61`–`V3-T70` cho 5 nhóm nghiệp vụ này để chạy ở V3-10), và `PROJECT_MEMORY.md`.
- [x] **Step 6**: Chạy build tổng cuối cùng:
  ```bash
  dotnet build backend/AgriDrone.sln --no-restore --nologo
  ```
  Kết quả bắt buộc: **0 Warning, 0 Error**.

---

## Tóm Tắt Bàn Giao Frontend / Mobile (Breaking & Additive Changes)

| Hạng mục | Loại thay đổi | Tác động FE / Mobile |
|---|---|---|
| `POST /api/v3/public/survey-requests` | **Breaking** | Bỏ ô nhập `tenantCode` khỏi form gửi yêu cầu khách mới; hiển thị thông báo rõ khi nhận `409` (email đã có tài khoản Owner hoặc đang có yêu cầu chờ duyệt). |
| `POST /invitations/accept` & `POST /api/auth/system-manager-invitations/accept` | **Breaking (Validation)** | Màn Owner đọc `presetFullName`, `presetPhone`, `requiresFullName`, `requiresPhone` từ `POST /api/auth/invitations/preview`: nếu khách kích hoạt từ đơn `NewCustomer` (`requiresPhone = false`, `requiresFullName = false`) thì **chỉ cần đặt Mật khẩu**, không phải nhập lại SĐT/Họ tên (vẫn cho sửa nếu muốn); nếu mời thủ công (`ProvisionTenantOwner` / `InviteSystemManager`) thì bắt buộc nhập SĐT chuẩn VN (10–11 số, raw ≤ 15 ký tự). |
| `GET /api/system-admin/survey-requests*` | Additive | Hiển thị badge cảnh báo `hasPotentialDuplicateCompany` ở danh sách và panel `duplicateCompanyWarning` (tenant/request trùng tên) ở chi tiết yêu cầu duyệt. |
| `POST /api/v3/system-admin/manager-flight-deadline-policies` | Mới | Thêm màn hình cấu hình chính sách ngày deadline (mặc định, min/max, cho phép ghi đè theo đơn) cho System Admin — bắt buộc cấu hình trước khi duyệt đơn V3. |
| `POST .../approve` & `PUT .../orders/{id}/manager` | Additive | Cho phép Admin nhập thêm `flightDeadlineDays` (tùy chọn) và chọn Manager từ API mới `GET /api/v3/system-admin/managers/availability` (hiển thị trạng thái Rảnh/Bận, lịch đang giữ & lý do bị khóa gán mới). |
| Manager Order Flow (`/accept`, `/decline`, `/checkout`, `/deadline-overrun*`) | Mới | Thêm bước bấm **Nhận đơn** trước khi tạo lịch bay; nút **Checkout (Xác nhận rảnh)** sau khi xong bay & chốt dữ liệu đầu vào; form **Giải trình + Upload bằng chứng MinIO** khi vượt deadline hoặc xin gia hạn. |
| Email hệ thống | Không đổi API | 100% email gửi ra bằng tiếng Việt theo giờ `GMT+7`; bổ sung đầy đủ email duyệt/từ chối/lịch bay/cọc/hóa đơn/hủy/hoàn tiền/khiếu nại. |

---

## Checklist Nghiệm Thu Tập Trung Tại Phase V3-10 (Chưa chạy ở Phase Code)

- `V3-T61`: Khách `NewCustomer` kích hoạt tài khoản từ Gmail chỉ cần gửi `{ token, password }` — hệ thống tự đổ `PresetFullName` & `PresetPhone` từ `SurveyRequest` sang `User`; lời mời Owner thủ công và lời mời Manager mới bắt buộc SĐT chuẩn Việt Nam (10–11 chữ số, raw ≤ 15 ký tự, quy đổi `+84`/`84` → `0`); `PUT /current/profile` chặn chuỗi sai format / <10 số / >11 số / >15 ký tự raw.
- `V3-T62`: Public intake không cần `tenantCode`; retry cùng `Idempotency-Key` trả replay; cùng email không thể tạo 2 yêu cầu `NEW_CUSTOMER` mở hoặc tạo khi đã là Owner; duyệt đơn tự sinh mã `TEN-...`; Admin thấy cảnh báo trùng tên công ty chuẩn hóa.
- `V3-T63`: 14/14 template & delivery email xuất tiếng Việt có dấu chuẩn UTF-8, múi giờ `GMT+7`; đơn `NewCustomer` chưa kích hoạt tài khoản vẫn nhận đủ email phê duyệt/đề xuất lịch/hủy qua fallback `survey_requests`.
- `V3-T64`: Gán đơn khóa Manager sang `Busy` dưới Rank 1 → Rank 2; 2 Admin gán đồng thời 2 đơn cho cùng 1 Manager → đúng 1 thành công, 1 trả `409`; Manager chưa `accept` bị chặn đề xuất lịch; Manager `Busy` vẫn đề xuất lịch cho đơn của mình thành công.
- `V3-T65`: Manager `checkout` bị chặn nếu đang `InFlight` hoặc chưa chốt manifest; sau khi chốt manifest và chưa quá hạn → `checkout` thành công trả Manager về `Available` và giữ nguyên quyền review/chốt hóa đơn trên đơn cũ; hủy đơn hoặc Admin đổi Manager tự giải phóng `Busy` (không bật `Available` nếu Profile đang `Unavailable`/`Suspended`).
- `V3-T66`: Fail-closed khi chưa cấu hình `ManagerFlightDeadlinePolicy`; ban hành policy mới không làm trôi deadline đơn cũ; đề xuất lịch vượt `CurrentFlightDeadlineAt` bị chặn cứng `409`; nộp bằng chứng giả bị chặn `422`; Checkout quá hạn bắt buộc có `ManagerFlightDeadlineOverrun` có bằng chứng MinIO xác thực; Admin duyệt gia hạn cập nhật `CurrentFlightDeadlineAt` và giữ nguyên `InitialFlightDeadlineAt`.
- `V3-T67`: `GET /api/v3/system-admin/managers/availability` và `GET /api/v3/system-admin/managers/{profileId}/schedule` phản ánh chính xác trạng thái `AVAILABLE`/`BUSY`/`UNAVAILABLE`, đơn đang khóa, khung giờ bay, deadline, quá hạn và `assignmentBlockReason`.
