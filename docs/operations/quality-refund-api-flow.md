# Luồng API báo sai kết quả cây và hoàn tiền

Owner báo sai dữ liệu từng trụ trong kết quả đã phát hành. Manager xác minh từng trụ. System Admin quyết định và ghi nhận khoản hoàn đã chuyển qua ứng dụng ngân hàng.

## Điều kiện trước khi thử

- Survey Order thuộc tenant của Owner, có trạng thái `COMPLETED`.
- Đơn V3 có publication hiện hành, còn cửa sổ khiếu nại, có số dư hoàn khả dụng và đã đối soát funding. Đơn Legacy có kết quả `PLANT_HEALTH` đã `PUBLISHED`, còn hiệu lực và có khoản tiền đã thu.
- Chưa có hồ sơ hoàn tiền đang hoạt động hoặc đã hoàn cho đơn. Sau khi hồ sơ chuyển `REJECTED`, Owner có thể gửi hồ sơ mới trong thời hạn ban đầu.
- BE đã chạy phiên bản chứa endpoint `GET /api/farms/{farmId}/plants` và các migration của luồng hoàn tiền đã được áp dụng trên môi trường thử nghiệm.

Trong các URL bên dưới, thay `{orderId}`, `{farmId}`, `{caseId}` bằng ID thực tế. Mỗi request dùng `Authorization: Bearer <token>` của đúng vai trò; các request có JSON dùng thêm `Content-Type: application/json`.

## 1. Owner lấy ngữ cảnh của đơn

Đơn V3 dùng `GET /api/v3/tenant-owner/survey-orders/{orderId}` để đọc đơn và `GET /api/v3/tenant-owner/survey-orders/{orderId}/published-result` để lấy `summary.publicationId` và danh sách trụ đúng với kết quả. Sau đó đến bước 3.

Đơn Plant Health Legacy đọc đơn theo route sau.

```http
GET /api/tenant-owner/survey-orders/{orderId}
```

Lấy `farmId`, `serviceType` và `status` từ response. Chỉ đi tiếp khi `serviceType` là `PLANT_HEALTH` và đơn đủ điều kiện báo sai.

## 2. Owner lấy cây theo farm cho luồng Legacy

```http
GET /api/farms/{farmId}/plants
```

Endpoint này yêu cầu token Owner và chỉ trả cây khi farm thuộc tenant hiện tại. Response là một mảng lấy từ `plant.plants`; ví dụ rút gọn:

```json
[
  {
    "id": "11111111-1111-1111-1111-111111111111",
    "plantCode": "P-001",
    "zoneId": "22222222-2222-2222-2222-222222222222",
    "row": 1,
    "col": 1,
    "lat": 10.123456,
    "lon": 106.123456,
    "lifecycleStatus": "ACTIVE"
  }
]
```

FE đặt điểm cây theo `lat/lon`; cây thiếu tọa độ vẫn có thể hiện trong danh sách bằng `plantCode`. Khi Owner chọn cây, dùng **`plantCode` làm `issues[].poleCode`** ở bước 3. `id` là Plant ID, không phải mã gửi trong báo cáo hoàn tiền.

Nếu FE cần ảnh nền và trạng thái sức khỏe để hiển thị bản đồ, có thể gọi thêm `GET /api/farms/{farmId}/plant-health-map`. API này tổng hợp dữ liệu của cả farm, không giới hạn theo Survey Order. Sau khi Admin duyệt hoàn tiền và kết quả bị vô hiệu hóa, API bản đồ có thể trả `409` cho kết quả đã rút; API danh sách cây ở trên vẫn là endpoint riêng.

## 3. Owner gửi một báo cáo cho nhiều cây

Trước khi mở form, FE gọi:

```http
GET /api/tenant-owner/survey-orders/{orderId}/quality-refunds/claim-window
```

Response gồm `serverTime`, `noticeCreatedAt`, `deadlineExclusive`, `canReport`, `reason` và `v3PublicationId`. Client hiển thị `deadlineExclusive` theo giờ Việt Nam và mở form khi `canReport === true`. Với V3, `v3PublicationId` phải khớp publication mà Owner đang xem.

| Luồng | Cách xác định hạn |
| --- | --- |
| V3 | Dùng `deadlineExclusive` đã lưu khi phát hành kết quả. Backend tính từ thông báo phát hành theo số ngày, múi giờ và quy tắc tính ngày thông báo đã chốt khi duyệt đơn. |
| Legacy | Dùng 7 ngày lịch theo `Asia/Ho_Chi_Minh`, bỏ qua ngày gửi. Mốc là thông báo `PLANT_HEALTH_PUBLISHED` sớm nhất khớp với tenant, farm, kết quả, batch đã duyệt và fingerprint. |

Ví dụ cùng gửi lúc 14:00 ngày 10/11/2026 tại Việt Nam và đều bỏ qua ngày thông báo. Đơn Legacy hết hạn lúc 00:00 ngày 18/11. Đơn V3 đã chốt 14 ngày hết hạn lúc 00:00 ngày 25/11. Giá trị tương ứng trong API lần lượt là `2026-11-17T17:00:00Z` và `2026-11-24T17:00:00Z`.

Backend đối chiếu thời điểm nhận POST với hạn đã xác định. Nếu đã qua các kiểm tra về đơn, hồ sơ, kết quả và funding, POST từ đúng `deadlineExclusive` trả `409 QualityRefund.ClaimWindowClosed`. Hồ sơ đã gửi đúng hạn vẫn được xử lý sau hạn và việc gửi lại hồ sơ đã bị từ chối vẫn dùng hạn ban đầu.


```http
POST /api/tenant-owner/survey-orders/{orderId}/quality-refunds
Content-Type: application/json
```

```json
{
  "issues": [
    {
      "poleCode": "P-001",
      "issueType": "FALSE_POSITIVE",
      "details": "Kết quả báo cây bệnh nhưng cây thực tế khỏe."
    },
    {
      "poleCode": "P-002",
      "issueType": "FALSE_NEGATIVE",
      "details": "Kết quả báo cây khỏe nhưng cây thực tế bệnh."
    }
  ],
  "description": "Hai cây có kết quả không đúng với tình trạng tại vườn.",
  "recipientBankName": "Vietcombank",
  "recipientAccountNumber": "0123456789",
  "recipientAccountName": "NGUYEN VAN A"
}
```

Ví dụ trên dùng cho báo cáo Plant Health Legacy. Với V3, thêm `publicationId` bằng `v3PublicationId` nhận từ GET ở trên. Nếu publication đã thay đổi, POST trả `409 QualityRefund.PublicationChanged` và client tải lại kết quả cùng cửa sổ khiếu nại.

`issueType` nhận `FALSE_POSITIVE`, `FALSE_NEGATIVE` hoặc `WRONG_POLE`. Đơn V3 MAP chỉ nhận `WRONG_POLE`. Mỗi cây có một `poleCode` và `details`. Mã trong cùng báo cáo phải duy nhất khi đối chiếu không phân biệt chữ hoa/thường. BE yêu cầu ít nhất một cây. `description` là mô tả chung và `evidenceReference` là trường tùy chọn.

Response `201 Created` chứa hồ sơ có `id` (`caseId`), `status: "SUBMITTED"` và `version`. Lưu `caseId`; các bước sau luôn lấy `version` mới nhất từ response hoặc API GET, không dùng lại phiên bản cũ.

```http
GET /api/tenant-owner/survey-orders/{orderId}/quality-refunds
```

Owner dùng GET này để xem báo cáo và trạng thái xử lý. Backend đối chiếu `poleCode` với trụ thuộc kết quả đã phát hành. Mã nằm ngoài kết quả trả `QualityRefund.PoleOutsideReleasedResult`.

## 4. Manager xác minh từng cây

```http
GET /api/system-manager/survey-orders/{orderId}/quality-refunds
```

Manager đang phụ trách farm lấy `caseId`, toàn bộ `issues` và `version`. Response dành cho Manager không chứa tài khoản ngân hàng nhận hoàn. Sau khi đối chiếu kết quả đã công bố với thực tế, Manager gửi **một finding cho mỗi `poleCode` đã báo**, không thiếu và không trùng:

```http
POST /api/system-manager/survey-orders/{orderId}/quality-refunds/{caseId}/verify
Content-Type: application/json
```

```json
{
  "findings": [
    {
      "poleCode": "P-001",
      "confirmedError": true,
      "reason": "Đối chiếu hiện trường: cây khỏe, kết quả đã công bố báo bệnh."
    },
    {
      "poleCode": "P-002",
      "confirmedError": false,
      "reason": "Đối chiếu hiện trường: kết quả của cây này phù hợp."
    }
  ],
  "reason": "Đã kiểm tra đầy đủ hai cây Owner báo.",
  "expectedVersion": 1
}
```

`expectedVersion: 1` chỉ là ví dụ. Dùng giá trị `version` thực tế vừa lấy. Manager chỉ xác minh; Manager không có quyền duyệt hoặc ghi nhận chuyển khoản.

## 5. Admin quyết định

```http
GET /api/system-admin/survey-orders/{orderId}/quality-refunds
```

Response có `cases[]`, `grossPaid`, `refunded`, `netCollected` và `currency`. Admin lấy `version` mới của hồ sơ sau bước xác minh. Có thể xem hàng đợi qua `GET /api/system-admin/survey-orders/quality-refunds?pageNumber=1&pageSize=20`.

```http
POST /api/system-admin/survey-orders/{orderId}/quality-refunds/{caseId}/decision
Content-Type: application/json
```

Ví dụ duyệt:

```json
{
  "approve": true,
  "reason": "Manager đã xác nhận ít nhất một cây có kết quả sai.",
  "expectedVersion": 2
}
```

Ví dụ từ chối: gửi cùng endpoint với `"approve": false`, lý do từ chối và `expectedVersion` hiện tại. Admin chỉ được quyết định sau khi Manager đã xác minh. Muốn duyệt, ít nhất một finding phải có `confirmedError: true`.

Khi duyệt, BE tự tính `approvedAmount = grossPaid - refunded` từ các khoản thanh toán đã xác nhận và các khoản đã hoàn; client **không gửi số tiền**. Hồ sơ chuyển sang `APPROVED`. Kết quả Plant Health liên quan bị vô hiệu hóa ngay lúc duyệt, trước bước chuyển khoản. Khi từ chối, hồ sơ chuyển sang `REJECTED` và không ghi nhận tiền hoàn.

## 6. Admin chuyển tiền và ghi nhận giao dịch

Admin chuyển số tiền `approvedAmount` cho tài khoản nhận hoàn bằng ứng dụng ngân hàng. Sau khi ngân hàng xác nhận giao dịch thành công, Admin upload ảnh biên lai PNG/JPEG tối đa 5 MB:

```http
POST /api/system-admin/survey-orders/{orderId}/quality-refunds/{caseId}/transfer-evidence
Content-Type: multipart/form-data
```

Gửi file ở field `file`. Backend kiểm tra chữ ký PNG/JPEG, lưu ảnh qua hạ tầng MinIO và trả `{ "transferEvidenceReference": "minio://..." }`. Chỉ hồ sơ `APPROVED` được upload; upload không đổi trạng thái hoàn tiền. Sau đó Admin gửi mã giao dịch và tham chiếu ảnh vừa nhận:

```http
POST /api/system-admin/survey-orders/{orderId}/quality-refunds/{caseId}/record-transfer
Content-Type: application/json
```

```json
{
  "bankTransferReference": "1029TC3478192301",
  "transferEvidenceReference": "minio://your-bucket/refund-evidence/tenant-id/case-id/generated-file.png",
  "expectedVersion": 3
}
```

Tham chiếu ảnh trong ví dụ chỉ minh họa; phải dùng nguyên giá trị từ API upload. Backend kiểm tra ảnh tồn tại và đúng tenant/hồ sơ trước khi xác nhận. Lấy `expectedVersion` từ response duyệt hoặc GET Admin mới nhất. Không gửi `approvedAmount`, `evidenceReference` hay `transferredAt` trong request này. BE tự lưu thời điểm xác nhận làm `transferredAt` và đổi hồ sơ thành `REFUNDED`.

### Owner và Admin xem biên lai

```http
GET /api/tenant-owner/survey-orders/{orderId}/quality-refunds/{caseId}/transfer-evidence
GET /api/system-admin/survey-orders/{orderId}/quality-refunds/{caseId}/transfer-evidence
```

Chỉ hồ sơ `REFUNDED` có bằng chứng mới cấp URL. Owner phải thuộc đúng tenant của đơn. Response `{ "url": "https://..." }` chứa URL MinIO tạm thời, thời hạn theo `ObjectStorage:PresignedUrlExpiryMinutes`; response không được cache. FE hiển thị ảnh trong hộp xem trước và gọi lại endpoint khi cần URL mới. DB giữ storage reference, không lưu URL tạm. Hồ sơ cũ chưa có biên lai không hiện nút xem.

## 7. Kiểm tra hoàn tất và doanh thu thực thu

```http
GET /api/system-admin/survey-orders/{orderId}/quality-refunds
```

Kiểm tra `cases[].status = "REFUNDED"`, `cases[].approvedAmount`, `cases[].bankTransferReference`, `cases[].transferredAt` và ba số tiền cấp đơn:

```text
grossPaid    = tổng thanh toán PAID đã xác nhận của Survey Order
refunded     = tổng approvedAmount của các hồ sơ REFUNDED
netCollected = grossPaid - refunded
```

Hồ sơ mới `APPROVED` nhưng chưa ghi nhận chuyển khoản **chưa được cộng vào `refunded`**.

## System Admin thay đổi thời hạn V3

Trong web Admin, mở trang **Dịch vụ khảo sát**, tìm hàng **Khiếu nại** và chọn **Ban hành phiên bản**. Form gửi số ngày lịch, múi giờ, cờ bỏ qua ngày gửi thông báo, version kỳ vọng và lý do. Cột **Phiên bản mới nhất** hiển thị bản được phát hành gần nhất. Để xác định bản đang áp dụng, xem bundle đang kích hoạt và `claimPolicyId` mà bundle đó tham chiếu.

Mọi route dưới đây dùng prefix `/api/v3/system-admin/commercial-policies`.

| Bước | Route và dữ liệu |
| --- | --- |
| Đọc phiên bản hiện hành | GET `/claim-policies`, `/bundle-versions` và `/activations`. Lấy policy và bundle mới nhất theo stream, cùng `lastDecisionId` và các cờ của activation hiện tại. |
| Phát hành policy | POST `/claim-policies`. Nhập `calendarWindowDays` từ 1 đến 365, `timeZoneId`, `excludeNoticeDate`, `expectedLatestVersion` và `reasonCode`. Đọc `policyId` từ phản hồi `201`. Catalogue vẫn áp dụng policy mà bundle hiện tại tham chiếu. |
| Phát hành bundle | POST `/bundle-versions`. Gửi `claimPolicyId` mới, `streamKey`, `depositPolicyId`, `cancellationPolicyId`, `serviceRevisionIds`, `pricingCurrency`, `expectedLatestVersion` và `reasonCode`. Nếu chỉ đổi hạn khiếu nại, lấy các tham chiếu khác từ bundle đang dùng và kiểm lại trước khi gửi. |
| Kích hoạt bundle | POST `/activations`. Gửi `targetPolicyVersionId` bằng `policyVersionId` trả từ bước trước, `expectedLastDecisionId`, `decisionReasonCode` và các cờ vận hành hiện hành. Giữ `publicIntakeEnabled: false` và cấu hình thanh toán theo cổng nghiệm thu. |

Ví dụ phát hành bản 14 ngày khi policy mới nhất là phiên bản 1.

```json
{
  "calendarWindowDays": 14,
  "timeZoneId": "Asia/Ho_Chi_Minh",
  "excludeNoticeDate": true,
  "expectedLatestVersion": 1,
  "reasonCode": "CLAIM_WINDOW_UPDATED"
}
```

Đối soát bằng `GET /api/v3/catalog/survey-services`. Sau publish, `policySummary.claimWindowDays` vẫn theo bundle cũ. Sau activate, catalogue và các đơn duyệt mới nhận số ngày mới. Đơn đã duyệt giữ policy chốt trên đơn, kể cả khi phát hành kết quả sau ngày chuyển bundle.

Nếu bundle đang chạy trỏ tới một policy đã hết hiệu lực từ dữ liệu trước bản vá, đối chiếu `activeBusinessPolicyVersionId`, `claimPolicyId` và `effectiveTo` qua GET. Sau đó phát hành hoặc chọn một bundle có đầy đủ policy và dịch vụ còn hiệu lực rồi kích hoạt để khôi phục catalogue và duyệt đơn. Giữ nguyên snapshot, thông báo và hạn đã lưu.

## Lưu ý khi nối FE và thử API

- FE dùng `poles[].plantCode` từ kết quả V3 hoặc `plants[].plantCode` từ API cây của luồng Legacy để điền `issues[].poleCode`.
- BE không còn giới hạn 50 cây trong một báo cáo. Form FE hiện tại vẫn khóa nút thêm cây ở 50; thay đổi FE là bước riêng.
- Danh sách cây là dữ liệu hiện tại của farm, chưa phải snapshot riêng của kết quả theo `orderId`. Khi một farm có nhiều đợt khảo sát, FE cần hiển thị đúng kết quả mà Owner đang khiếu nại.
- Mỗi request thay đổi trạng thái phải dùng `expectedVersion` mới nhất; phiên bản cũ sẽ gây xung đột.
- Nếu API trả `401/403`, kiểm tra token và vai trò. Nếu trả `404` ở API cây, kiểm tra `farmId` và tenant. Nếu trả `409` ở luồng hoàn tiền, kiểm tra trạng thái đơn, kết quả, hồ sơ và `version` trước khi thử lại.
- Sau khi cập nhật BE trên máy đang chạy, khởi động lại API để route lấy cây mới có hiệu lực. Tài liệu này không thực thi migration hay giao dịch ngân hàng.
