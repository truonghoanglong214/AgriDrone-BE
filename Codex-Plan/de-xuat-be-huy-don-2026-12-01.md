# Đề xuất BE: hủy đơn của Owner

Ngày 01/12/2026. Kế hoạch triển khai dựa trên BE `5d1f2054`.

## Quy tắc nghiệp vụ

- System Admin nhập số giờ báo trước khi phát hành chính sách hủy V3. Trường `ownerCancellationCutoffHours` nhận số nguyên từ 0 đến 168. Giá trị 0 tắt giới hạn theo giờ. Giá trị 24 chỉ là ví dụ cấu hình, không phải mặc định trong code.
- Khi duyệt đơn, backend lưu số giờ của chính sách đang áp dụng vào commercial snapshot. Việc Admin phát hành và kích hoạt phiên bản mới chỉ ảnh hưởng các đơn được duyệt với phiên bản đó. Migration đặt 0 cho chính sách và snapshot đã tồn tại.
- Owner được tự hủy khi đơn còn ở giai đoạn trước capture, chưa có lượt bay nào bắt đầu và chưa tới hạn. Đơn đã nhận cọc vẫn được tự hủy nếu đủ các điều kiện này. Việc hoàn tiền dùng chính sách và số tiền thực tế có thể hoàn theo luồng hiện hành.
- Hạn tự hủy bằng thời điểm bắt đầu khung lịch `CAPTURE` được Owner xác nhận gần nhất trừ số giờ trong snapshot. Lịch đề xuất đầu tiên chưa kích hoạt hạn. Sau khi đã xác nhận một lịch, việc xin đổi lịch và nhận lịch đề xuất mới vẫn giữ hạn cũ. Chỉ khi Owner xác nhận lịch thay thế thì hạn mới có hiệu lực.
- Từ đúng thời điểm hết hạn, API tự hủy trả `409 CANCELLATION_DEADLINE_PASSED`. Nếu khách từ chối cho bay tại vườn hoặc cần ngoại lệ, khách liên hệ đội vận hành để ghi nhận và xử lý theo lý do. Cutoff chỉ điều chỉnh quyền tự hủy. Các quy tắc hoàn tiền, bay lại, hoãn do vận hành và phí hiện hành vẫn áp dụng.
- Nếu bất kỳ lượt bay nào của đơn có `StartedAt`, Owner đã qua giai đoạn tự hủy, kể cả COMBO đang chờ chuyến bay bệnh hoặc đang chờ bay lại sau lỗi. Trong lúc đang bay, API trả `409 CAPTURE_IN_FLIGHT`. Với đơn còn mở sau bay, luồng hiện có có thể lưu yêu cầu xem xét và trả `202 Accepted`. Yêu cầu này chỉ báo Admin, không chuyển trạng thái đơn, không tạo nghĩa vụ hoàn và không tự dừng lượt bay kế tiếp.

## Luồng sau khi triển khai

| Bước | Hành động | Kết quả |
| --- | --- | --- |
| 1 | System Admin nhập 24 ở mục **Số giờ báo trước khi Owner tự hủy**, phát hành chính sách hủy, phát hành bundle tham chiếu chính sách mới rồi kích hoạt bundle | Đơn duyệt theo bundle mới chốt 24 giờ. Ví dụ Admin đổi thành 48 giờ ở bản sau, đơn đã chốt 24 vẫn dùng 24. |
| 2 | Manager đề xuất lịch bay ngày 10/12, khung lịch lưu bắt đầu lúc 00:00 ngày 10/12 giờ Việt Nam | Owner thấy hạn dự kiến là 00:00 ngày 09/12 trước khi xác nhận. Nếu đây là lịch đầu tiên, hạn chưa có hiệu lực. Với lịch trong ngày, dùng giờ bắt đầu thực tế do BE lưu, kể cả khi giờ đó đã được điều chỉnh khỏi 00:00. |
| 3 | Owner xác nhận lịch ngày 10/12 | BE lưu giờ bắt đầu của lịch đã xác nhận trong cùng giao dịch. Hạn chính thức là 00:00 ngày 09/12. Nếu lịch đặt sát ngày và đã qua hạn lúc xác nhận, web/app báo trước rằng xác nhận xong sẽ hết quyền tự hủy. |
| 4 | Owner tự hủy lúc 23:59 ngày 08/12, chưa từng bay | Nếu các điều kiện còn lại hợp lệ, API trả `200` và đóng đơn, lịch và lượt bay chuẩn bị nếu có. Nếu có tiền đủ điều kiện hoàn, hệ thống tạo nghĩa vụ hoàn. Việc chuyển tiền theo luồng hoàn hiện tại. |
| 5 | Owner tự hủy từ 00:00 ngày 09/12 hoặc khi đội tới vườn ngày 10/12 | API trả `409 CANCELLATION_DEADLINE_PASSED`. Không đổi trạng thái đơn, tạo yêu cầu duyệt hay phát sinh nghĩa vụ hoàn. |
| 6 | Owner xin đổi lịch và Manager đề xuất ngày 15/12 | Hạn cũ vẫn là 00:00 ngày 09/12 trong lúc chờ. Sau khi Owner thực sự xác nhận ngày 15/12, hạn mới là 00:00 ngày 14/12 nếu khung mới bắt đầu lúc 00:00 ngày 15/12. |
| 7 | COMBO đã bay bản đồ và Manager đặt lịch bay bệnh | Dù đơn quay về `ReadyForCapture`, BE thấy `StartedAt` của chuyến bản đồ. API chỉ nhận yêu cầu xem xét theo luồng sau bay nếu đơn còn hợp lệ. |

## Kế hoạch sửa theo thứ tự

### 1. Chặn tự hủy nếu đơn đã từng bắt đầu bay

- [ ] Sửa `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCaptureExecutionCoordinator.cs`, hàm `CancelOrderAsync`. Sau kiểm quyền, khóa Order, xử lý replay và kiểm version/trạng thái, giữ guard `CAPTURE_IN_FLIGHT`. Với Owner, kiểm tra `AnyAsync(a => a.OrderId == order.Id && a.StartedAt != null)` trên toàn bộ lịch sử. Nếu có lượt đã bắt đầu và đơn còn mở, trả `ADMIN_DECISION_REQUIRED` để controller dùng luồng 202 hiện có. Hoàn tất hoặc hủy rồi thì từ chối mutation mới theo quy tắc trạng thái.
- [ ] Đối chiếu với `StartFlightAsync` dùng cùng khóa Order. Hủy trực tiếp thắng thì lượt bay mới không thể bắt đầu. Bắt đầu bay thắng thì yêu cầu hủy không thể đóng đơn. Bổ sung ca COMBO, ca bay lỗi rồi lên lịch lại và ca hai thao tác chạy đồng thời vào các bộ nghiệm thu hủy và lịch V3.

### 2. Cho System Admin cấu hình số giờ theo phiên bản

- [ ] Sửa `CancellationPolicy.cs`, `CancellationPolicyConfiguration.cs`, `SurveyOrderCommercialSnapshot.cs` và `SurveyOrderCommercialSnapshotConfiguration.cs`. Thêm `OwnerCancellationCutoffHours` dạng `int`, kiểm tra 0–168 ở domain và thêm check constraint ở PostgreSQL. Cập nhật EF migration, Designer và model snapshot. Migration điền 0 cho dữ liệu cũ. Không cập nhật lại số giờ đã chốt khi Admin đổi chính sách.
- [ ] Nối trường qua `ResolvedSurveyCommercialSnapshot.cs` và `SurveyCommercialSnapshotResolver.cs`. Resolver lấy số giờ từ chính sách hủy mà bundle đang hiệu lực tham chiếu. Factory snapshot chép giá trị khi duyệt đơn. Mutation hủy đọc số giờ từ snapshot, không lấy từ cấu hình môi trường, request của Owner hay bản chính sách mới nhất.
- [ ] Sửa `CommercialPolicyApiRequests.cs`, `V3SystemAdminCommercialPoliciesController.cs` và command, validator, handler trong `PublishCancellationPolicy/`. Với `POST /api/v3/system-admin/commercial-policies/cancellation-policies`, nhận trường bắt buộc `int? OwnerCancellationCutoffHours` ở DTO để phân biệt bỏ trống với số 0, xác thực khoảng 0–168, truyền giá trị đã xác thực vào command kiểu `int`. Trả số giờ ở response phát hành và lưu trong audit. Đồng bộ form Admin với BE khi triển khai thay đổi contract này.
- [ ] Thêm trường vào `CommercialPolicyReadContracts.cs` và `CommercialPolicyQueries.cs` cho màn hình Admin. Nối qua `ISurveyCatalogueQueries.cs`, `SurveyCatalogueQueries.cs` và query/handler `GetPublicCatalogueV3` để khách thấy điều khoản của chính sách hiệu lực ở nơi catalogue được mở. Dùng các endpoint `bundle-versions` và `activations` hiện có để áp phiên bản mới. Việc kích hoạt bundle sử dụng các cờ vận hành hiện hành, theo điều kiện nghiệm thu của dự án.

### 3. Giữ mốc đã xác nhận và áp hạn trên backend

- [ ] Thêm `LastOwnerConfirmedCaptureStartAt` kiểu `DateTimeOffset?` vào `SurveyOrder.cs`, map cột nullable trong `SurveyOrderConfiguration.cs` và đưa vào migration của bước 2. Giá trị cũ để null vì các snapshot cũ mang cutoff 0. Dùng tên này nhất quán ở read model và mutation.
- [ ] Trong `ConfirmSurveyAppointmentCommandHandler.cs`, khi Owner xác nhận lịch `CAPTURE` V3, ghi mốc từ `appointment.ProposedStartAt` vào Order thông qua domain method trong cùng transaction đang khóa Order. Dùng đúng giờ đã lưu của lịch, kể cả lịch đặt trong ngày. Luồng xin đổi lịch, hoãn và đề xuất lịch mới không ghi đè mốc. Cách này bảo toàn mốc dù `SurveyAppointment.RequestReschedule` xóa `ConfirmedAt` và lịch cũ sau đó chuyển `Superseded`.
- [ ] Đặt phép tính dùng chung trong domain Surveys. Với số giờ dương và có mốc xác nhận, trả `LastOwnerConfirmedCaptureStartAt.Value.AddHours(-hours)`. Nếu số giờ bằng 0 hoặc đơn chưa có mốc xác nhận, trả null. Dùng cùng công thức cho write và read path. Với đơn cutoff dương có lịch `CAPTURE` đã xác nhận mà thiếu mốc, coi đây là dữ liệu không nhất quán và chặn tự hủy đến khi xử lý dữ liệu.
- [ ] Trong `CancelOrderAsync`, đọc snapshot và kiểm tra hạn sau khi giữ khóa Order, sau guard đã bay và trước mọi ghi thay đổi tài chính, lịch hay trạng thái. Dùng giờ UTC phía server tại thời điểm kiểm tra. Nếu `now >= deadline`, trả mã mới trong `CancellationDomainErrorCodes.cs`. Bổ sung `DateTimeOffset? CancellationDeadlineAt` vào `CancelCaptureOrderResult` trong `ISurveyCaptureExecutionCoordinator.cs` để truyền mốc dưới dạng dữ liệu. Tại `V3TenantOwnerSurveyOrdersController.cs`, map thành `409` cùng `cancellationDeadlineAt` trong ProblemDetails. Giữ `202` cho `ADMIN_DECISION_REQUIRED` và kiểm replay trước cutoff để retry của thao tác đã thành công nhận kết quả cũ.

### 4. Hiển thị hạn trên web và app

- [ ] Mở rộng `IV3TenantOwnerSurveyOrderQueries.cs` và `V3TenantOwnerSurveyOrderQueries.cs` cho cả danh sách và chi tiết đơn. Trả `cancellationDeadlineAt` cho lịch đã xác nhận gần nhất, `proposedAppointmentCancellationDeadlineAt` cho lịch đề xuất đang xem, và `canCancelDirectly` dựa trên trạng thái, lịch sử `StartedAt` và hạn hiện hành. Hạn dự kiến chỉ dùng để giải thích trước khi xác nhận lịch, kể cả khi đang hiển thị hạn cũ. Read API dùng thời gian phía server để tính quyền tại thời điểm đọc.
- [ ] Trong repo web, cập nhật type, payload và form Admin tại `commercialPoliciesApi.ts`, `commercialPolicyActions.ts` và `ServicesPage.tsx`. Yêu cầu Admin nhập số giờ, giải thích ý nghĩa của 0, hiển thị giá trị theo phiên bản đã lưu.
- [ ] Trong màn hình đơn của Owner trên web/app, hiển thị hạn theo giờ Việt Nam và cảnh báo khi lịch đề xuất đã qua hạn dự kiến. Hiện nút tự hủy theo thông tin BE và cập nhật khi tới hạn. Xử lý phản hồi `409` cả khi màn hình đã cũ. Hiển thị `202` của luồng sau bay là **Đã gửi yêu cầu xem xét**, khác với `200` đã hủy.

## Kiểm tra trước khi bàn giao

- [ ] Tại bước triển khai, bổ sung ca vào `VersionedCommercialPolicyTests.cs`, `AdminPublishCommercialPolicyTests.cs`, `PublicCatalogueV3Tests.cs`, `V303H2CancellationAcceptanceTests.cs` và `V303H2AppointmentRaceTests.cs` theo phạm vi từng bộ.
- [ ] Kiểm nhập 0, 24, 48, 168; từ chối thiếu trường, giá trị âm, số lẻ và lớn hơn 168. Kiểm chính sách mới chưa được áp khi chỉ phát hành chính sách hủy, và snapshot 24 giờ vẫn giữ nguyên sau khi bundle 48 giờ được kích hoạt. Kiểm migration gán 0 cho cả hai loại bản ghi cũ.
- [ ] Với cutoff 24, kiểm trước hạn, đúng hạn và sau hạn. Kiểm lịch đầu tiên mới đề xuất, lịch đặt trong ngày, đơn đã cọc và đơn chưa cọc. Kiểm `RESCHEDULE_REQUESTED`, lịch cũ `SUPERSEDED` với lịch mới `PROPOSED`, rồi xác nhận lịch thay thế. Với cutoff 0, vẫn kiểm guard đã bay.
- [ ] Kiểm đồng nhất giữa nút Owner, `cancellationDeadlineAt` và mutation khi cùng dữ liệu. Kiểm `409` và `202` không tạo quyết định hủy hay nghĩa vụ hoàn. Kiểm retry sau cutoff trả lại kết quả hủy đã commit và cuộc đua hủy với xác nhận lịch hoặc bắt đầu bay chỉ tạo kết quả hợp lệ.
- [ ] Chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo` sau các thay đổi BE. Chạy bộ nghiệm thu tích hợp ở Phase V3-10 theo quy định dự án.
