# Kế hoạch triển khai hạn tự hủy của Owner V3

> Dùng `superpowers:executing-plans` để thực hiện theo thứ tự. Các ô bên dưới theo dõi thay đổi khi triển khai.

**Mục tiêu**

Cho System Admin cấu hình số giờ báo trước khi Owner tự hủy. Backend áp hạn theo chính sách đã chốt trên từng đơn và chặn tự hủy nếu đơn đã từng bắt đầu bay.

**Kiến trúc**

`CancellationPolicy` là nguồn cấu hình theo phiên bản. `SurveyOrderCommercialSnapshot` giữ số giờ áp dụng cho từng đơn. `SurveyOrder` giữ giờ bắt đầu của lịch `CAPTURE` gần nhất do Owner xác nhận. Luồng xác nhận lịch, hủy và bắt đầu bay đồng bộ qua khóa Order hiện có.

**Nền tảng**

.NET 10, MediatR, EF Core, PostgreSQL, ProblemDetails và API V3.

**Quy tắc nghiệp vụ**

[Đề xuất BE về hủy đơn của Owner](../../../Codex-Plan/de-xuat-be-huy-don-2026-12-01.md) · [Quy tắc V3](../../../Codex-Plan/Business-Rules-v3.md#4-capture-hủy-và-re-flight) · [ADR 0020](../../adr/0020-v3-capture-execution-and-funding-boundaries.md)

## Phạm vi và điều kiện triển khai

- Áp dụng cho quyền tự hủy của Tenant Owner trên đơn V3 MAP và COMBO. Giữ độc lập quyền quyết định của Admin, điều kiện hoàn tiền, phí và luồng Legacy.
- Giá trị cấu hình là số nguyên 0–168. Số 0 tắt cutoff theo giờ. Các ví dụ 24 và 48 là dữ liệu sử dụng trong tài liệu và nghiệm thu.
- Trước hạn vẫn áp quyền, trạng thái, version, idempotency và kiểm tra tài chính hiện có. Sau hạn không chuyển yêu cầu sang Admin tự động. Hỗ trợ khách sau hạn đi qua đội vận hành.
- Giữ các cờ `PublicIntakeEnabled = false` và `SurveyPayments:Enabled = false` đến khi đủ điều kiện nghiệm thu V3-10.
- Khi viết code trong phase này, kiểm tra bằng `dotnet build backend/AgriDrone.sln --no-restore --nologo` với mục tiêu 0 cảnh báo, 0 lỗi. Tập trung chạy bộ test ở V3-10 theo AGENTS.md.

## 1. Vá đường tự hủy sau khi đã bắt đầu bay

**File**

`backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureExecutionCoordinator.cs`

`backend/tests/AgriDrone.IntegrationTests/V303H2CancellationAcceptanceTests.cs`

`backend/tests/AgriDrone.IntegrationTests/V303H2CaptureTransactionRaceTests.cs`

`backend/tests/AgriDrone.IntegrationTests/V303H2IntegrationTestBase.cs` cho dữ liệu fixture MAP và mã xung đột của ca cạnh tranh.

- [x] Xác định vị trí trong `CancelOrderAsync` sau kiểm quyền, khóa Order, kiểm replay và version. Từ chối đơn `Cancelled` hoặc `Completed` với operation mới. Giữ `CAPTURE_IN_FLIGHT` khi đang bay.
- [x] Trong nhánh Owner, giữ danh sách trạng thái tự hủy hiện có và thêm kiểm tra lịch sử. Với các trạng thái `AwaitingAppointment`, `AwaitingDeposit`, `ReadyForCapture`, truy vấn theo Order ID, không giới hạn ở lượt đang hoạt động.

  ```csharp
  var hasStartedCapture = await db.Set<CaptureAttempt>()
      .AsNoTracking()
      .AnyAsync(attempt => attempt.OrderId == order.Id && attempt.StartedAt != null, token);

  if (hasStartedCapture)
  {
      return CancelFailure(order.Id, "ADMIN_DECISION_REQUIRED",
          "A capture flight has started for this order.");
  }
  ```

- [x] Giữ luồng controller gửi yêu cầu xem xét đã có cho `ADMIN_DECISION_REQUIRED`. Bổ sung ca COMBO đã bay bản đồ, ca MAP từng bay lỗi rồi lên lịch lại, và ca MAP mới có lượt `Planned`. Hai ca đầu có thể trả `202` cho đơn còn hợp lệ, tạo tối đa một yêu cầu theo quy tắc replay, giữ nguyên đơn và không phát sinh nghĩa vụ hoàn. Ca MAP `Planned` vẫn đi tiếp qua các kiểm tra tự hủy.
- [x] Viết ca cạnh tranh theo probe có sẵn. Hủy commit trước thì Start từ chối. Start commit trước thì hủy mới bị chặn bởi version hoặc guard đang bay. Không có kết quả mà đơn đã hủy trực tiếp và lượt đó vẫn bắt đầu bay.

**Điểm bàn giao**

Có thể phát hành bản vá này độc lập trước khi cấu hình cutoff.

`dotnet build backend/AgriDrone.sln --no-restore --nologo` đạt 0 cảnh báo và 0 lỗi trong image .NET 10. Ca COMBO xác minh dữ liệu sau bay bằng fixture và gọi action tiếp nhận yêu cầu xem xét. Nghiệm thu HTTP và chạy các ca tích hợp ở V3-10.

## 2. Lưu cấu hình Admin và chốt vào đơn

**File trong `backend/src/Modules/AgriDrone.Modules.Surveys/`**

- `Domain/Policies/CancellationPolicy.cs`
- `Domain/Orders/SurveyOrderCommercialSnapshot.cs`
- `Application/Abstractions/Pricing/ResolvedSurveyCommercialSnapshot.cs`
- `Infrastructure/Persistence/Configurations/CancellationPolicyConfiguration.cs`
- `Infrastructure/Persistence/Configurations/SurveyOrderCommercialSnapshotConfiguration.cs`
- `Application/Features/Policies/PublishCancellationPolicy/PublishCancellationPolicyCommand.cs`, `PublishCancellationPolicyCommandValidator.cs` và `PublishCancellationPolicyCommandHandler.cs`
- `Application/Features/Policies/PublishBusinessPolicyVersion/PublishBusinessPolicyVersionCommandHandler.cs`
- `Application/Features/Policies/ReadCommercialPolicies/CommercialPolicyReadContracts.cs`
- `Infrastructure/Persistence/CommercialPolicyQueries.cs`
- `Application/Abstractions/Queries/ISurveyCatalogueQueries.cs`, `Infrastructure/Queries/SurveyCatalogueQueries.cs` và query/handler trong `Application/Features/Catalogue/GetPublicCatalogueV3/`

**File nối**

- `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCommercialSnapshotResolver.cs`
- `backend/src/AgriDrone.Api/Contracts/Surveys/V3/CommercialPolicyApiRequests.cs`
- `backend/src/AgriDrone.Api/Controllers/V3/V3SystemAdminCommercialPoliciesController.cs`
- Migration `V3OwnerCancellationCutoff`, Designer và `AgriDroneSchemaDbContextModelSnapshot.cs` trong `backend/src/BuildingBlocks/AgriDrone.Database/Migrations/`

- [x] Thêm `OwnerCancellationCutoffHours` kiểu `int` vào policy và snapshot. Kiểm khoảng 0–168 trong domain. Factory snapshot sao chép từ `ResolvedSurveyCommercialSnapshot`. Resolver lấy từ policy có ID được bundle hiệu lực tham chiếu. Kiểm cả ba đường approve trong `ApproveSurveyRequest/` vì chúng đều gọi factory snapshot. Rà lại call sites và fixture khi thay đổi chữ ký.
- [x] Thêm hai cột `owner_cancellation_cutoff_hours integer NOT NULL` vào `survey.cancellation_policies` và `survey.order_commercial_snapshots`. Migration gán 0 cho các hàng đã tồn tại và thêm check constraint `owner_cancellation_cutoff_hours BETWEEN 0 AND 168` cho từng bảng. Dữ liệu mới lấy giá trị tường minh từ policy đã phát hành. Cập nhật EF model và migration Designer cùng lúc.
- [x] Thêm trường bắt buộc vào `POST /api/v3/system-admin/commercial-policies/cancellation-policies`. Dùng nullable ở DTO để phân biệt bỏ trống với số 0, sau validation chuyển giá trị sang command kiểu `int`.

  ```csharp
  [param: Required, Range(0, 168)]
  [property: JsonNumberHandling(JsonNumberHandling.Strict)]
  int? OwnerCancellationCutoffHours
  ```

  JSON gửi thêm `"ownerCancellationCutoffHours": 24` bên cạnh các trường hiện có. Giữ `ExpectedLatestVersion` cho kiểm xung đột. Handler lưu số giờ trong policy mới, response `201` và audit. Endpoint Admin GET và catalogue V3 trả `ownerCancellationCutoffHours` từ đúng phiên bản.
- [x] Nối quy trình dùng `POST /api/v3/system-admin/commercial-policies/bundle-versions` với `cancellationPolicyId` mới rồi chuyển bundle qua `POST /api/v3/system-admin/commercial-policies/activations`. Khi phát hành cancellation policy hoặc bundle, bản trước giữ cửa sổ hiệu lực đã lưu. Catalogue và duyệt đơn lấy dữ liệu theo bundle được kích hoạt.
- [x] Bổ sung ca domain, Admin API, catalogue, duyệt đơn và backfill migration. Các ca bao phủ 0, 24, 48, 168, dữ liệu đầu vào không hợp lệ, giá trị 0 trên dữ liệu cũ và snapshot 24 giờ sau khi policy mới có giá trị 48.

`dotnet build backend/AgriDrone.sln --no-restore --nologo` đạt 0 cảnh báo và 0 lỗi trong image .NET 10. Designer khớp model snapshot. Chạy các ca kiểm thử và nghiệm thu migration ở V3-10.

## 3. Cập nhật mốc đã xác nhận và tính hạn trong transaction

**File**

- `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Orders/SurveyOrder.cs`
- `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Cancellations/CancellationDomainErrorCodes.cs`
- Tạo `backend/src/Modules/AgriDrone.Modules.Surveys/Domain/Cancellations/OwnerCancellationDeadline.cs`
- `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Persistence/Configurations/SurveyOrderConfiguration.cs`
- `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Appointments/ConfirmSurveyAppointment/ConfirmSurveyAppointmentCommandHandler.cs`
- `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureExecutionCoordinator.cs`
- `backend/src/BuildingBlocks/AgriDrone.IntegrationContracts/Surveys/ISurveyCaptureExecutionCoordinator.cs`
- `backend/src/AgriDrone.Api/Controllers/V3/V3TenantOwnerSurveyOrdersController.cs`
- Migration `20261201070000_V3OwnerConfirmedCaptureStart`, Designer và model snapshot.

- [x] Thêm `DateTimeOffset? LastOwnerConfirmedCaptureStartAt` map vào `survey.survey_orders.last_owner_confirmed_capture_start_at` kiểu `timestamp with time zone` nullable trong migration tiếp theo. Đơn cũ giữ null vì snapshot cutoff mặc định 0. Không suy diễn mốc từ trạng thái hiện tại hoặc audit cũ.
- [x] Trong handler xác nhận lịch, sau `appointment.Confirm(...)` thành công và trong nhánh `CAPTURE` V3 hợp lệ, gọi domain method `order.RecordOwnerConfirmedCaptureStart(appointment.ProposedStartAt)`. Method chỉ nhận Order V3 và thời điểm UTC. Ghi cùng giao dịch đã khóa Order và appointment, dùng transition hiện có để cập nhật version của Order. Đường đặt lịch bay bệnh, xin đổi lịch, hoãn do vận hành và gửi đề xuất mới không gọi method. Chỉ lần Owner xác nhận lịch `CAPTURE` thay thế mới cập nhật mốc.
- [x] Dùng một phép tính domain cho cả đọc và ghi, gọi với số giờ đã được xác thực. Dùng UTC phía server để so sánh.

  ```csharp
  public static DateTimeOffset? Calculate(DateTimeOffset? captureStartAt, int hours) =>
      hours > 0 ? captureStartAt?.AddHours(-hours) : null;
  ```

- [x] Trong `CancelOrderAsync`, thứ tự kiểm tra là quyền → khóa Order → replay → version và trạng thái → đang bay → quyền Owner và lịch sử đã bay → snapshot và lịch → hạn → funding và mutation. Dùng snapshot đã chốt và `LastOwnerConfirmedCaptureStartAt`. Đọc thời gian UTC ngay khi kiểm cutoff, sau khi đã lấy các khóa cần cho kiểm tra. Với cutoff dương và lịch `CAPTURE` đang xác nhận nhưng mốc null, trả `409 OWNER_CANCELLATION_SCHEDULE_INCONSISTENT` để xử lý dữ liệu. Lịch đề xuất đầu tiên với mốc null hợp lệ.
- [x] Thêm `DateTimeOffset? CancellationDeadlineAt = null` vào cuối `CancelCaptureOrderResult`. Khi `now >= deadline`, gán `ErrorCode` thành `CANCELLATION_DEADLINE_PASSED` và kèm timestamp. Controller trả HTTP `409` với `title` mang mã này và `cancellationDeadlineAt` ở phần mở rộng của ProblemDetails. Luồng `202` tiếp tục chỉ áp với `ADMIN_DECISION_REQUIRED`. Kiểm replay trước hạn để retry của lần hủy đã commit không bị biến thành lỗi khi hết giờ.
- [x] Trong `V303H2CancellationAcceptanceTests.cs` và `V303H2AppointmentRaceTests.cs`, thêm ca xác nhận lần đầu, hủy trước/đúng/sau hạn với đồng hồ giả, xin đổi lịch rồi đề xuất lịch mới, xác nhận lịch thay thế và cuộc đua xác nhận với hủy. Đối chiếu trạng thái, mốc lưu, số quyết định hủy và nghĩa vụ hoàn để bắt lỗi ghi dở.

`dotnet build backend/AgriDrone.sln --no-restore --nologo` đạt 0 cảnh báo và 0 lỗi trong image .NET 10. Designer khớp model snapshot. Các ca tích hợp và migration chờ nghiệm thu ở V3-10.

## 4. Đọc quyền tự hủy và nối web/app

**File BE**

- `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Abstractions/Queries/IV3TenantOwnerSurveyOrderQueries.cs`
- `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/V3TenantOwnerSurveyOrderQueries.cs`
- `docs/contracts/survey-business-v3.md` và `docs/testing/v3-business-acceptance.md`

- [x] Mở rộng DTO danh sách và chi tiết với `bool CanCancelDirectly`, `DateTimeOffset? CancellationDeadlineAt` và `DateTimeOffset? ProposedAppointmentCancellationDeadlineAt`. Projection lấy cutoff từ snapshot cùng Order, mốc trên Order, lịch `CAPTURE` đang `Proposed` nếu có, và cờ `EXISTS` mọi lượt đã bắt đầu. Giữ lọc tenant/V3 và quyền hiện có. Thiếu snapshot hoặc lịch xác nhận thiếu mốc trên đơn cutoff dương thì `canCancelDirectly = false`.
- [x] Phân trang trên DB trước khi tính các DTO bằng công thức dùng chung nếu helper C# không dịch sang SQL. Dùng projection lấy đủ dữ liệu trong truy vấn, tránh truy vấn mỗi đơn. `canCancelDirectly` phản ánh quyền theo trạng thái, lịch sử và hạn tại lúc đọc. POST vẫn là nơi xác nhận version, quyền và dữ liệu tài chính.
- [ ] Trong repo web, nối `commercialPoliciesApi.ts`, `commercialPolicyActions.ts` và `ServicesPage.tsx` với trường số giờ. Ô nhập yêu cầu giá trị tường minh, chấp nhận 0, hiển thị số giờ theo phiên bản và gửi đúng payload khi tạo policy. Đồng bộ phiên bản web Admin với thay đổi BE vì field mới bắt buộc khi publish.
- [ ] Trong web/app Owner, hiện hai mốc theo giờ Việt Nam và vô hiệu hóa tự hủy khi tới hạn. Nếu hạn dự kiến đã qua, báo trước khi Owner xác nhận lịch. Khi nhận `409 CANCELLATION_DEADLINE_PASSED`, cập nhật giờ và nút từ phản hồi. Hiện `202` là **Đã gửi yêu cầu xem xét**, `200` là **Đã hủy**. Repo BE chỉ chứa phần hợp đồng cho client. Đường dẫn màn hình Owner được xác định khi làm trên từng repo client.
- [x] Cập nhật tài liệu API với contract và ví dụ. Kiểm danh sách phân trang và chi tiết cùng trả đúng mốc với cùng dữ liệu. Thêm ca gọi thẳng POST khi client vẫn đang hiện nút vì dữ liệu cũ.

Phần nối web/app được bàn giao qua [hướng dẫn FE](../../operations/v3-owner-cancellation-fe-handoff.md). Build backend chuẩn đạt 0 cảnh báo và 0 lỗi. Các ca tích hợp chờ chạy ở V3-10.

## Nghiệm thu và thứ tự phát hành

| Ca | Kết quả phải thấy |
| --- | --- |
| Admin phát hành policy 24 giờ rồi kích hoạt bundle | Đơn mới theo bundle chốt 24. Kích hoạt bản 48 sau đó chỉ áp cho đơn mới theo bản 48. |
| Lịch xác nhận bay 10/12 lúc 00:00 giờ Việt Nam | 23:59 ngày 08/12 còn tự hủy nếu đủ điều kiện. Từ 00:00 ngày 09/12 trả 409, kể cả ngày đội tới vườn. |
| Lịch đầu tiên chưa xác nhận và chưa từng bay | Hạn chính thức null. Mốc dự kiến hiển thị nếu có lịch đề xuất và cutoff dương. |
| Xin đổi lịch sau hạn, lịch cũ bị supersede, lịch mới chưa xác nhận | Hạn cũ vẫn áp dụng. Khi Owner xác nhận lịch mới, mốc chuyển sang lịch mới. |
| Lịch đặt trong ngày | Hạn dùng `ProposedStartAt` đã lưu. UI hiện cảnh báo nếu hạn sẽ qua ngay khi xác nhận. |
| Đơn đã cọc trước hạn | Hủy trực tiếp nếu qua các guard. Nghĩa vụ hoàn phát sinh theo chính sách và funding hợp lệ. |
| Đơn đã cọc sau hạn | 409, không có quyết định hủy, yêu cầu xét duyệt hoặc nghĩa vụ hoàn do thao tác đó. |
| Đang bay hoặc đã từng bay | Không thể tự hủy. Đang bay bị chặn. Sau bay chỉ đi qua luồng xem xét hiện có nếu hợp lệ. |
| Retry của lần hủy đã commit hoặc race với Start/Confirm | Replay không ghi trùng. Transaction thắng xác lập version và trạng thái mà transaction sau phải kiểm lại. |

- [ ] Phát hành phần vá lịch sử bay trước nếu cần. Các mục 2–4 đi cùng đợt để migration, BE và web Admin đồng bộ. Phiên bản app Owner cũ vẫn bị backend chặn sau hạn nếu gọi thẳng API.
- [ ] Áp migration trước khi chạy BE mới. Sau khi backend và web Admin tương thích, System Admin phát hành policy và kích hoạt bundle theo quy trình hiện hành. Kiểm cả GET Admin, một đơn cũ và một đơn mới trong môi trường nghiệm thu.
- [ ] Tại mỗi mốc code chạy đúng lệnh build của dự án. Ghi kết quả build vào handoff. Chạy các ca tích hợp và acceptance nêu trên trong V3-10.
