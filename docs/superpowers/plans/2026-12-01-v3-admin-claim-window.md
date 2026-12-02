# Kế hoạch cho System Admin cấu hình hạn khiếu nại hoàn tiền V3

> Triển khai theo thứ tự bằng `superpowers:executing-plans`. Các ca kiểm thử chạy tập trung ở V3-10 theo AGENTS.md.

**Mục tiêu**  
System Admin có thể phát hành và kích hoạt chính sách số ngày khiếu nại cho đơn V3. Đơn được duyệt trước và sau khi chuyển bundle giữ thời hạn theo policy đã chốt trên từng đơn.

**Phạm vi**  
Luồng V3 dùng `ClaimPolicy`, `BusinessPolicyVersion`, commercial snapshot và mốc thông báo phát hành hiện có. Luồng Plant Health Legacy tiếp tục dùng 7 ngày lịch theo giờ Việt Nam, bỏ qua ngày thông báo. Nếu cần cấu hình cho Legacy, lập kế hoạch riêng về lúc chốt policy và cách xử lý publication lịch sử.

**Nền tảng**  
.NET 10, MediatR, EF Core, PostgreSQL và form chính sách thương mại hiện có trên Web Admin.

## Quy tắc

- `calendarWindowDays` nhận số nguyên từ 1 đến 365 tại API Admin hiện có. Giữ `timeZoneId` và `excludeNoticeDate` trong cùng một phiên bản.
- Phát hành ClaimPolicy và bundle tạo phiên bản mới. Activation chọn bundle dùng cho catalogue và duyệt đơn. Policy được bundle đang chạy tham chiếu vẫn sử dụng được trong lúc Admin chuẩn bị bản mới.
- Lúc duyệt đơn, snapshot chốt policy ID, số phiên bản, số ngày, múi giờ và quy tắc tính ngày thông báo. Lúc phát hành kết quả, backend đối chiếu snapshot với đúng bản policy và lưu `deadlineExclusive` từ thời điểm tạo thông báo phát hành.
- Owner có thể gửi từ lúc mở cửa sổ đến trước `deadlineExclusive`, nếu đạt các điều kiện còn lại. Ở đúng mốc này, GET trả `canReport: false` và POST từ chối. Hồ sơ đã nhận đúng hạn tiếp tục được xử lý sau hạn.
- Giữ `PublicIntakeEnabled = false` và `SurveyPayments:Enabled = false` theo cổng nghiệm thu của dự án. Kiểm biên dịch bằng `dotnet build backend/AgriDrone.sln --no-restore --nologo`.

## 1. Tách phát hành ClaimPolicy khỏi kích hoạt

**Tệp**

- `backend/src/Modules/AgriDrone.Modules.Surveys/Application/Features/Policies/PublishClaimPolicy/PublishClaimPolicyCommandHandler.cs`
- `backend/tests/AgriDrone.UnitTests/Application/Surveys/AdminPublishCommercialPolicyTests.cs`
- `backend/tests/AgriDrone.UnitTests/Application/Surveys/PublicCatalogueV3Tests.cs`

- [x] Bổ sung test phát hành policy 14 ngày khi bundle đang kích hoạt tham chiếu bản 7 ngày. So sánh `EffectiveTo` của bản 7 ngày trước và sau publish. Kiểm policy mới có số phiên bản kế tiếp, có predecessor đúng và được trả về qua API đọc theo phiên bản. Gửi lại với `expectedLatestVersion` cũ và kiểm lỗi `BusinessPolicy.PredecessorMismatch`.
- [x] Bỏ nhánh gọi `latestPolicy.CloseAt(now)` khi publish. Giữ khóa ghi chính sách, kiểm version, đường tạo phiên bản và audit hiện có. Dùng chung cơ chế phát hành bundle và chuyển activation đang có trong repo.
- [x] Thêm test catalogue có bundle A trỏ policy 7 ngày và bundle B trỏ policy 14 ngày. Sau khi publish B, catalogue vẫn trả A và 7 ngày. Sau khi chuyển activation sang B, catalogue trả B và 14 ngày. Kiểm policy đã hết hiệu lực do dữ liệu có sẵn vẫn đi qua kiểm tra hiệu lực hiện hành.
- [x] Chạy build chuẩn và ghi kết quả.

Build chuẩn đạt 0 cảnh báo, 0 lỗi trong image .NET 10. Các ca hồi quy đã biên dịch và chờ chạy tại V3-10.

## 2. Xác minh snapshot, phát hành kết quả và kiểm hạn

**Tệp kiểm tra**

- `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyCommercialSnapshotResolver.cs`
- `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveySettlementReleaseCoordinator.cs`
- `backend/src/Modules/AgriDrone.Modules.Surveys/Infrastructure/Payments/QualityRefundWorkflow.cs`
- `backend/tests/AgriDrone.UnitTests/Application/Surveys/SurveyApprovalV3Tests.cs`
- `backend/tests/AgriDrone.UnitTests/Domain/Surveys/VersionedCommercialPolicyTests.cs`
- `backend/tests/AgriDrone.IntegrationTests/V3QualityRefundAndSettlementIntegrationTests.cs`

- [x] Kiểm resolver đọc policy theo ID của bundle đang kích hoạt. Bổ sung ca hai lần duyệt với policy 7 và 14 ngày, đối chiếu policy ID, số phiên bản, số ngày, múi giờ và cờ bỏ qua ngày thông báo trong hai snapshot.
- [x] Kiểm transaction release của đơn cũ sau khi kích hoạt bản 14 ngày. Release dùng bản 7 ngày được ghi trong snapshot. Đơn mới dùng bản 14 ngày. Xác minh mốc tính theo giờ tạo thông báo, kể cả khi Owner mở màn hình vào ngày khác.
- [x] Bổ sung ca biên với thông báo lúc 14:00 ngày 10/11/2026 tại `Asia/Ho_Chi_Minh`. Với 7 ngày và bỏ qua ngày thông báo, hạn là 00:00 ngày 18/11. Với 14 ngày và cùng quy tắc, hạn là 00:00 ngày 25/11. So sánh GET và POST ngay trước hạn, đúng hạn và sau hạn. Dùng fixture riêng, hồ sơ và funding hợp lệ cùng `publicationId` hiện hành cho mỗi ca để đo đúng điều kiện thời gian. Ca ở đúng hạn kiểm POST trả `409 QualityRefund.ClaimWindowClosed` và số hồ sơ hoàn tiền giữ nguyên.
- [x] Kiểm cửa sổ đã lưu giữ nguyên khi Admin phát hành policy tiếp theo hoặc Owner gửi lại hồ sơ bị từ chối. Kiểm Legacy vẫn tính 7 ngày. Ghi riêng bằng chứng từ transaction release và bằng chứng từ fixture release proof của workflow khiếu nại.
- [x] Chạy build chuẩn. Các bảng chính sách, snapshot và release proof hiện có đủ trường cho V3.

Build chuẩn đạt 0 cảnh báo, 0 lỗi trong image .NET 10. Đã rà nguồn resolver, release và workflow khiếu nại. Phần này bổ sung kiểm thử cho các đường chạy hiện có.

- Ca resolver và release dùng PostgreSQL, coordinator và store thật. Dữ liệu chuẩn bị gồm đơn, bản đồ, snapshot đếm trụ, kết quả duyệt nội bộ và hóa đơn từ fixture. Ca kiểm mốc thông báo trên bản ghi release và replay sau khi đổi policy.
- Ca biên GET/POST dùng release proof và funding fixture để cô lập điều kiện thời gian. Ca chạy cho 7 và 14 ngày, có kiểm hồ sơ bị từ chối rồi gửi lại vào đúng thời điểm hết hạn. Ca Legacy kiểm mốc 7 ngày.
- Các ca đã biên dịch. Chạy trên PostgreSQL ở V3-10.

## 3. Cập nhật hợp đồng và nghiệm thu luồng Admin

**Tệp**

- `backend/src/AgriDrone.Api/Controllers/TenantOwnerSurveyOrdersController.cs`
- `backend/tests/AgriDrone.ArchitectureTests/SurveyV3ApiEndpointTests.cs`
- `backend/tests/AgriDrone.UnitTests/Application/Surveys/PublicCatalogueV3Tests.cs`
- `docs/operations/quality-refund-api-flow.md`
- `docs/testing/v3-business-acceptance.md`

- [x] Cập nhật mô tả và kiểu phản hồi của endpoint tra hạn. Ghi cách dùng `canReport`, `deadlineExclusive` và `v3PublicationId`, cùng quy tắc 7 ngày dành cho Legacy trong [hợp đồng luồng hoàn tiền](../../operations/quality-refund-api-flow.md).
- [x] Rà mã form **Khiếu nại** trong `AgriDrone-FE`. Form gửi ngày lịch, múi giờ, cờ bỏ ngày thông báo và version kỳ vọng. Web Owner đọc `canReport` và hiển thị `deadlineExclusive`. Bản mã `AgriDrone-Mobile` đã rà chưa có màn hình gửi khiếu nại Owner. Quy trình Admin dùng các route hiện có dưới prefix `/api/v3/system-admin/commercial-policies`.

  | Bước | Thao tác |
  | --- | --- |
  | Đọc dữ liệu hiện hành | GET `/claim-policies`, `/bundle-versions` và `/activations`. Ghi ID và version đang dùng trước khi publish. |
  | Phát hành policy | POST `/claim-policies` với payload mẫu bên dưới. Lấy `policyId` từ phản hồi `201`. |
  | Phát hành bundle | POST `/bundle-versions` với `claimPolicyId` mới. Sao chép các tham chiếu deposit, cancellation và service revisions từ bundle đang dùng. Gửi version kỳ vọng của stream bundle. |
  | Kích hoạt bundle | POST `/activations` với `targetPolicyVersionId` là `policyVersionId` của bundle và `expectedLastDecisionId` hiện hành. Giữ các cờ vận hành theo môi trường. |

  ```json
  {
    "calendarWindowDays": 14,
    "timeZoneId": "Asia/Ho_Chi_Minh",
    "excludeNoticeDate": true,
    "expectedLatestVersion": 1,
    "reasonCode": "CLAIM_WINDOW_UPDATED",
    "evidenceReference": null
  }
  ```

- [x] Bổ sung ca contract cho miền ngày 1–365, số lẻ và chuỗi ID từ policy đến bundle rồi activation. Bổ sung ca catalogue khôi phục khi kích hoạt lại một bundle còn đủ điều kiện. Bàn giao ca V3-T58 đến V3-T60 cho nghiệm thu.
- [x] Build chuẩn đạt 0 cảnh báo, 0 lỗi trong image .NET 10.
- [ ] Chạy V3-T58 đến V3-T60 với PostgreSQL, Web Admin và Owner ở V3-10. Khi dữ liệu nghiệm thu có bundle hoạt động trỏ tới policy đã hết hiệu lực, đối chiếu qua GET và dùng quy trình khôi phục trong tài liệu.
