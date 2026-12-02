# Bàn giao FE cho hạn tự hủy đơn khảo sát V3

## Web Admin

| Tệp trong `AgriDrone-FE` | Thay đổi |
| --- | --- |
| `src/features/surveys/commercialPoliciesApi.ts` | Thêm `ownerCancellationCutoffHours: number` vào type đọc và payload phát hành cancellation policy. |
| `src/features/surveys/commercialPolicyActions.ts` | Thêm trường bắt buộc, kiểm giá trị nguyên từ 0 đến 168 và gửi dưới dạng số JSON. Kiểm ô trống trước khi ép kiểu để giữ phân biệt giữa chưa nhập và `0`. |
| `src/features/surveys/ServicesPage.tsx` | Hiển thị số giờ theo từng phiên bản. Dùng nhãn **Số giờ báo trước khi tự hủy** và chú thích **0 giờ tắt giới hạn theo thời gian**. |

GET và POST dùng cùng đường dẫn `/api/v3/system-admin/commercial-policies/cancellation-policies`. Ví dụ payload phát hành policy 24 giờ khi phiên bản mới nhất là 1.

```json
{
  "refundableBeforeCapture": true,
  "retainDepositAfterCapture": true,
  "allowedFreeNoShowReschedules": 1,
  "ownerCancellationCutoffHours": 24,
  "operationalPostponementRefundable": true,
  "serviceFailureRefundable": true,
  "expectedLatestVersion": 1,
  "reasonCode": "OWNER_CANCELLATION_POLICY_UPDATED",
  "evidenceReference": null
}
```

POST trả `201` kèm `policyId`, `versionNumber` và số giờ đã lưu. Giữ hành vi tải lại phiên bản khi `expectedLatestVersion` xung đột. Dùng `policyId` mới làm `cancellationPolicyId` khi tạo bundle qua `POST /api/v3/system-admin/commercial-policies/bundle-versions`, sau đó kích hoạt bundle qua `POST /api/v3/system-admin/commercial-policies/activations` với `targetPolicyVersionId` của bundle. Khi bundle được kích hoạt, số giờ mới áp dụng cho các đơn duyệt tiếp theo. Đơn đã duyệt tiếp tục dùng số giờ đã chốt.

### Cấu hình số ngày khiếu nại hoàn tiền V3 (ClaimPolicy)

Trong `AgriDrone-FE` (`commercialPoliciesApi.ts`, `commercialPolicyActions.ts`, `ServicesPage.tsx`), System Admin cấu hình số ngày khiếu nại qua `GET` và `POST /api/v3/system-admin/commercial-policies/claim-policies`.

| Trường | Kiểu & Ràng buộc | Ý nghĩa |
| --- | --- | --- |
| `calendarWindowDays` | `number` (nguyên `1`–`365`) | Số ngày mở cửa sổ khiếu nại kể từ ngày thông báo phát hành kết quả. |
| `timeZoneId` | `string` (1–100 ký tự, ví dụ `"Asia/Ho_Chi_Minh"`) | Múi giờ dùng để tính mốc hết hạn `deadlineExclusive`. |
| `excludeNoticeDate` | `boolean` | `true` = bỏ qua ngày gửi thông báo khi đếm `calendarWindowDays` ngày lịch. |
| `expectedLatestVersion` | `number \| null` | Phiên bản mới nhất hiện tại để chống ghi đè đồng thời (`BusinessPolicy.PredecessorMismatch`). |
| `reasonCode` | `string` (1–100 ký tự) | Mã lý do phát hành phiên bản chính sách mới. |
| `evidenceReference` | `string \| null` (tối đa 500 ký tự) | Tham chiếu chứng từ đi kèm (nếu có). |

Ví dụ payload phát hành `ClaimPolicy` 14 ngày khi phiên bản mới nhất là 1:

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

- Phát hành `ClaimPolicy` mới **không** đóng hiệu lực phiên bản cũ đang được bundle kích hoạt tham chiếu.
- Sau khi `POST /claim-policies` trả `201` kèm `policyId`, lấy `policyId` gắn vào `claimPolicyId` khi gọi `POST /api/v3/system-admin/commercial-policies/bundle-versions` (sao chép các tham chiếu `depositPolicyId`, `cancellationPolicyId`, `serviceRevisions` từ bundle đang chạy và truyền `expectedLatestVersion` của bundle), rồi gọi `POST /api/v3/system-admin/commercial-policies/activations` với `targetPolicyVersionId` và `expectedLastDecisionId` hiện hành.
- Đơn đã duyệt trước khi chuyển activation giữ nguyên `calendarWindowDays`, `timeZoneId` và `excludeNoticeDate` đã chốt trong snapshot; đơn duyệt sau khi kích hoạt dùng chính sách mới. Chi tiết tra hạn `canReport`, `deadlineExclusive` và `v3PublicationId` ở phía Owner xem thêm tại [hợp đồng luồng hoàn tiền](./quality-refund-api-flow.md).

## Web và app Owner

| Client | Điểm nối |
| --- | --- |
| Web | `src/features/surveys/ownerOrderTypes.ts`, `ownerOrderApi.ts`, `OwnerPaymentsPage.tsx`, `OwnerAppointmentDialog.tsx` |
| Mobile | `src/surveys/ownerOrderTypes.ts`, `api.ts`, `ownerOrderWorkflow.ts`, `OrdersList.tsx`, `OwnerOrder.tsx` |

`GET /api/v3/tenant-owner/survey-orders?pageNumber=1&pageSize=20` trả đơn trong `items`. `GET /api/v3/tenant-owner/survey-orders/{orderId}` trả trực tiếp một đơn. Bổ sung ba trường sau vào type dùng cho cả hai.

```ts
type OwnerCancellationState = {
  canCancelDirectly: boolean
  cancellationDeadlineAt: string | null
  proposedAppointmentCancellationDeadlineAt: string | null
}
```

- Hiển thị **Hạn tự hủy hiện tại** từ `cancellationDeadlineAt`. Giữ mốc này khi Owner xin đổi lịch hoặc đang chờ xác nhận đề xuất thay thế.
- Hiển thị **Hạn tự hủy nếu xác nhận lịch này** từ `proposedAppointmentCancellationDeadlineAt` trong màn hình hoặc hộp thoại xác nhận lịch CAPTURE đang đề xuất. Nếu mốc đã tới, báo **Xác nhận lịch này sẽ đóng quyền tự hủy ngay** rồi để Owner quyết định xác nhận. Tải lại đơn sau khi xác nhận hoặc xin đổi lịch.
- Hiển thị cả hai mốc theo múi giờ `Asia/Ho_Chi_Minh`. Ví dụ API trả `2026-12-08T17:00:00Z` thì UI hiện **00:00 ngày 09/12/2026**.
- Cho phép tự hủy khi `canCancelDirectly === true`, có version hiện tại và, nếu có hạn chính thức, đồng hồ client còn trước hạn. Khi màn hình đang mở, cập nhật nút lúc chạm hạn và khi quay lại màn hình. Giá trị `null` biểu thị trường đó chưa có mốc. Quyền vẫn lấy từ `canCancelDirectly`.
- Khi dữ liệu cache hoặc backend cũ chưa trả cờ quyền, tải lại dữ liệu trước khi mở nút. POST là nơi xác nhận quyền, version, thời gian và tài chính.

### Xác nhận và xin đổi ngày/lịch bay (cập nhật hạn tự hủy)

- **Xác nhận lịch bay**: `POST /api/v3/tenant-owner/survey-orders/{orderId}/capture-appointments/{appointmentId}/confirm` với body `{ "expectedOrderVersion": number, "expectedAppointmentVersion": number }`. Thành công (`200`) sẽ cập nhật `cancellationDeadlineAt` theo lịch vừa xác nhận; FE tải lại đơn để lấy version và hạn mới.
- **Xin đổi lịch bay**: `POST /api/v3/tenant-owner/survey-orders/{orderId}/capture-appointments/{appointmentId}/request-reschedule` với body `{ "reason": string, "expectedOrderVersion": number, "expectedAppointmentVersion": number }`. Thành công (`200`) vẫn giữ nguyên `cancellationDeadlineAt` của lịch đã xác nhận trước đó cho tới khi Owner xác nhận lịch đề xuất mới.

### Gửi yêu cầu hủy

Gửi `POST /api/v3/tenant-owner/survey-orders/{orderId}/cancellation` với `expectedOrderVersion`, `operationId`, `payloadFingerprint`, `reasonCode` và `reasonDescription`. Giữ cùng operation ID và payload khi retry cùng lần gửi do lỗi mạng. Nếu Owner đổi nội dung sau khi đọc version mới, tạo thao tác mới.

| HTTP | Xử lý trên web/app |
| --- | --- |
| `200` | Hiển thị **Đã hủy**, tải lại danh sách, chi tiết và dữ liệu thanh toán liên quan. Replay thành công có cùng kết quả. |
| `202` | Hiển thị **Đã gửi yêu cầu xem xét**, tải lại đơn. Phản hồi có `requestId` và đơn vẫn chờ Admin xử lý. |
| `409 CANCELLATION_DEADLINE_PASSED` | Lấy `cancellationDeadlineAt` từ ProblemDetails, cập nhật hạn, vô hiệu hóa nút tự hủy và tải lại đơn. |
| `409 OWNER_CANCELLATION_SCHEDULE_INCONSISTENT` | Giữ nút tự hủy tắt, tải lại đơn và hiển thị rằng lịch đang thiếu dữ liệu xác nhận. |
| `409` xung đột version hoặc trạng thái | Tải lại chi tiết để Owner thấy version và quyền hiện hành trước khi thực hiện thao tác tiếp theo. |

Mã lỗi cutoff nằm ở `title` và `cancellationDeadlineAt` nằm ở cấp gốc của ProblemDetails. Hai client đang dùng `src/api/client.ts` để đọc lỗi. Giữ trường mở rộng này ở kiểu lỗi để màn hình dùng được. Luồng hủy cần giữ HTTP status hoặc chuyển hình dạng body sang kết quả phân biệt `200` với `202`. Kết quả `200` có `success: true`, còn `202` có `requestId`.

## Nghiệm thu

- Admin nhập trống, số âm, số lẻ và 169 đều bị chặn. Nhập 0, 24, 48 và 168 được chấp nhận. Giá trị hiển thị đúng theo phiên bản sau khi tải lại.
- Owner có lịch bay lúc 00:00 ngày 10/12 theo giờ Việt Nam và cutoff 24 giờ. Màn hình còn cho tự hủy trước 00:00 ngày 09/12 nếu đủ điều kiện. Từ đúng 00:00, nút tắt và POST dùng version đọc trước hạn vẫn trả `409`.
- Khi đề xuất lịch lần đầu, UI chỉ hiển thị hạn dự kiến. Sau khi xin đổi một lịch đã xác nhận, UI giữ hạn cũ và hiển thị thêm hạn dự kiến của đề xuất mới. Xác nhận đề xuất mới sẽ cập nhật hạn chính thức.
- Kiểm thông báo riêng cho `200` và `202`, và thao tác gửi lặp lại do mất mạng. Đơn đã bắt đầu bay, thiếu dữ liệu hoặc thuộc tenant khác phải tuân theo quyền backend trả về.
- Triển khai backend sau khi áp hai migration và đồng bộ bản web Admin trong cùng đợt vì trường số giờ là bắt buộc khi phát hành.

[Hợp đồng API V3](../contracts/survey-business-v3.md#11-hạn-tự-hủy-của-owner-v3) · [Ca nghiệm thu V3-T55 đến V3-T57](../testing/v3-business-acceptance.md)
