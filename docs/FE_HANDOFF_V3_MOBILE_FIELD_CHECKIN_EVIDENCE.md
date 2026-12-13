# AgriDrone V3 — Kế Hoạch Bàn Giao Frontend (Web) & Mobile: Xác Minh Hiện Trường (Field Check-in Evidence)

> **Ngày cập nhật:** 2026-12-12  
> **Phạm vi bàn giao:** Tính năng **Xác minh hiện trường bằng ảnh & GPS từ Mobile** (`FieldCheckinPolicy`, Challenge Nonce, lưu trữ MinIO + SHA-256, đối chiếu khoảng cách PostGIS và chốt chặn `StartFlight`).  
> **Trạng thái Backend:** Đã hoàn tất 100% và biên dịch sạch `.NET 10` (`0 Warning, 0 Error` trên 18/18 project, nhánh `LongTH`).

---

## 1. Tóm Tắt Tác Động Tới Từng Client

| Ứng dụng | Phạm vi thay đổi | Loại thay đổi |
|---|---|---|
| **Web Admin** | Màn hình cấu hình **Chính sách xác minh hiện trường (`FieldCheckinPolicy`)** theo phiên bản; tab/khối xem **Bằng chứng check-in hiện trường** (ảnh + GPS + khoảng cách + cảnh báo ngoài phạm vi) trong chi tiết đơn V3; nhận Web Notification khi có `CAPTURE_FIELD_CHECKIN_FLAGGED`. | **Mới (Bắt buộc cấu hình v1 trước khi bay)** |
| **Web Manager** | Đọc 3 trường mới trên `GET .../capture-attempts` (`hasValidFieldCheckin`, `latestFieldCheckinAt`, `latestFieldCheckinStatus`); hiển thị trạng thái đã/chưa check-in trước nút **Bắt đầu bay (`StartFlight`)**; xem lại ảnh check-in của từng lần bay; tự động mở khóa nút `StartFlight` qua SSE `agridrone_survey_changed` sau khi Mobile check-in xong. | **Additive + Guard mới ở `StartFlight`** |
| **Mobile App (System Manager)** | Luồng check-in hiện trường trên từng `CaptureAttempt`: Xin Challenge Nonce → Chụp ảnh trực tiếp từ camera (không chọn thư viện) → Lấy GPS (`expo-location`) → Băm SHA-256 → Gửi `multipart/form-data` (có retry giữ nguyên `operationId`) → Xem lại ảnh đã nộp. | **Mới** |

> **QUAN TRỌNG KHI KHỞI CHẠY MÔI TRƯỜNG:**  
> Hệ thống chạy **fail-closed** — không hard-code ngưỡng mặc định. Ngay sau khi chạy migration `20261212010000_CaptureFieldCheckinEvidences`, **System Admin bắt buộc phải ban hành phiên bản 1** qua `POST /api/v3/system-admin/field-checkin-policies`; nếu chưa ban hành, cả `POST .../field-checkin/challenge`, `POST .../field-checkin` và `POST .../start` sẽ trả `409 FIELD_CHECKIN_POLICY_NOT_CONFIGURED`.

---

## 2. Quy Ước Chung API

- **Enum Casing:** Mọi enum JSON dùng **`SNAKE_CASE_UPPER`**:
  - `FieldCheckinOutOfRangeMode`: `"STRICT_REJECT"` | `"FLAG_FOR_REVIEW"`
  - `CaptureFieldEvidenceStage`: `"PRE_FLIGHT_CHECKIN"` | `"POST_FLIGHT"` | `"INCIDENT"` *(MVP chỉ chấp nhận `"PRE_FLIGHT_CHECKIN"`)*
  - `CaptureFieldEvidenceVerificationStatus`: `"VERIFIED"` | `"FLAGGED_OUT_OF_RANGE"` | `"REJECTED"`
- **Múi giờ hiển thị:** Backend trả ISO-8601 UTC (`...Z`), FE/Mobile quy đổi hiển thị theo `Asia/Ho_Chi_Minh` (`GMT+7`).
- **Pre-signed URL xem ảnh MinIO:** Trả kèm header `Cache-Control: no-store`, hiệu lực **10 phút** — **không cache lâu dài**; khi ảnh hết hạn thì gọi lại endpoint `/url`.

---

## 3. Kế Hoạch Triển Khai Cho Web Admin

### 3.1. Màn hình quản trị `FieldCheckinPolicy`
Đặt cùng nhóm cấu hình chính sách hệ thống (cạnh `ManagerFlightDeadlinePolicy`).

- **Endpoints:**
  - `GET /api/v3/system-admin/field-checkin-policies/active` → `200 OK` (`FieldCheckinPolicyItem`) hoặc `409 FIELD_CHECKIN_POLICY_NOT_CONFIGURED` (hiển thị banner cảnh báo đỏ yêu cầu tạo policy đầu tiên).
  - `GET /api/v3/system-admin/field-checkin-policies?offset=0&limit=50` → `200 OK` (`FieldCheckinPolicyItem[]`, lịch sử các phiên bản).
  - `POST /api/v3/system-admin/field-checkin-policies` → `201 Created` (`PublishFieldCheckinPolicyResponse`).

- **Payload `POST /api/v3/system-admin/field-checkin-policies` & Validation Form:**

| Trường JSON | Kiểu | Giới hạn hợp lệ | Gợi ý giá trị mặc định form | Ý nghĩa |
|---|---|---|---|---|
| `requireForStartFlight` | `boolean` | Bắt buộc | `true` | Bật/tắt chặn `StartFlight` khi chưa có check-in |
| `challengeTtlSeconds` | `int` | `60 .. 1800` | `300` | Thời hạn hiệu lực mã Nonce (giây) |
| `challengeReuseMinRemainingSeconds` | `int` | `0 .. challengeTtlSeconds` | `60` | Ngưỡng còn lại để tái dùng Nonce chưa tiêu thụ (`0` = luôn cấp mới) |
| `enforceCapturedAfterChallenge` | `boolean` | Bắt buộc | `true` | Bật/tắt chống dùng ảnh chụp trước khi xin Nonce |
| `maxCaptureAgeSeconds` | `int` | `30 .. 1800` | `300` | Tuổi ảnh tối đa tính từ lúc chụp (giây) |
| `maxFutureSkewSeconds` | `int` | `0 .. 300` | `60` | Dung sai lệch đồng hồ thiết bị (giây) |
| `maxGpsAccuracyMeters` | `number` | `5 .. 1000` | `150` | Sai số GPS tối đa cho phép (m) |
| `farmBufferMeters` | `number` | `10 .. 5000` | `300` | Bán kính đệm quanh ranh giới/tâm vườn (m) |
| `outOfRangeMode` | `enum` | `"STRICT_REJECT"` \| `"FLAG_FOR_REVIEW"` | `"STRICT_REJECT"` | Chặn cứng hoặc lưu kèm cảnh báo Admin khi đứng xa vườn |
| `maxEvidencesPerStagePerAttempt` | `int` | `1 .. 20` | `3` | Số ảnh tối đa mỗi lần bay |
| `maxFileSizeBytes` | `int` | `524288 .. 10485760` | `5242880` (5 MB) | Trần dung lượng ảnh JPEG/PNG |
| `expectedLatestVersion` | `int \| null` | `>= 0` | Version hiện tại (`0` nếu chưa có) | Chống ghi đè đồng thời |
| `reasonCode` | `string` | `1 .. 100` ký tự | `"INITIAL_FIELD_CHECKIN_POLICY"` | Mã lý do ban hành |
| `evidenceReference` | `string \| null` | `<= 500` ký tự | `null` | Tài liệu tham chiếu tùy chọn |

> **Mẹo vận hành cho demo/staging:** Admin có thể chỉnh ngay trên Web sang `outOfRangeMode = "FLAG_FOR_REVIEW"` hoặc tăng `farmBufferMeters` (hoặc tắt `enforceCapturedAfterChallenge` / `requireForStartFlight`) mà không cần sửa code hay restart server.

### 3.2. Xem bằng chứng hiện trường trên Chi tiết Đơn V3 (Web Admin)
- **Endpoints:**
  - `GET /api/v3/system-admin/survey-orders/{orderId}/field-evidences` → `200 OK` (`CaptureFieldEvidenceView[]`, gồm toàn bộ ảnh của mọi lần bay thuộc đơn).
  - `GET /api/v3/system-admin/survey-orders/{orderId}/field-evidences/{evidenceId}/url` → `200 OK` (`{ "url": "https://..." }`).
- **UI cần hiển thị:**
  - Nhóm hoặc gắn nhãn theo `captureAttemptId`, badge trạng thái (`VERIFIED` xanh / `FLAGGED_OUT_OF_RANGE` vàng cảnh báo / `REJECTED` đỏ).
  - Overlay/bảng metadata dưới ảnh: tọa độ (`latitude`, `longitude` + nút mở Google Maps), khoảng cách thực tế vs cho phép (`distanceToFarmMeters` / `allowedRadiusMeters`), nguồn đối chiếu (`distanceReferenceSource`), sai số GPS (`horizontalAccuracyMeters`), thời gian máy chủ (`serverReceivedAt`), thiết bị (`clientPlatform`, `deviceModel`), `sha256` rút gọn + nút copy, và `verificationNote` nếu bị gắn cờ.
  - Chuông thông báo Web Admin: map thêm loại notice `CAPTURE_FIELD_CHECKIN_FLAGGED` trỏ thẳng tới trang chi tiết đơn hàng.

---

## 4. Kế Hoạch Triển Khai Cho Web Manager

### 4.1. Đọc trạng thái check-in trên danh sách lần bay
- Endpoint hiện có `GET /api/v3/system-manager/survey-orders/{orderId}/capture-attempts` đã trả thêm 3 trường optional trên mỗi phần tử `V3CaptureAttemptApiResponse`:
  ```ts
  export interface V3CaptureAttemptApiResponse {
    // ...các trường cũ giữ nguyên
    hasValidFieldCheckin: boolean;
    latestFieldCheckinAt?: string | null;
    latestFieldCheckinStatus?: 'VERIFIED' | 'FLAGGED_OUT_OF_RANGE' | 'REJECTED' | null;
  }
  ```
- **Hành vi UI trên nút `Bắt đầu bay (StartFlight)`:**
  - Nếu `hasValidFieldCheckin === false`: hiển thị badge **"Chưa check-in hiện trường trên Mobile"** kèm gợi ý Manager mở app Mobile thực hiện check-in trước khi cất cánh.
  - Nếu gọi `POST .../start` khi chưa check-in, BE trả `409 FIELD_CHECKIN_REQUIRED` (hiển thị toast tiếng Việt rõ ràng) hoặc `409 FIELD_CHECKIN_POLICY_NOT_CONFIGURED` (báo liên hệ System Admin).
  - Khi nhận sự kiện SSE `SURVEY_ORDER:{orderId}` từ `GET /api/notifications/stream`, tự động refetch `GET .../capture-attempts` để mở khóa trạng thái check-in ngay lập tức không cần F5.

### 4.2. Xem lại ảnh check-in của lần bay
- `GET /api/v3/system-manager/survey-orders/{orderId}/capture-attempts/{attemptId}/field-evidences` → `200 OK` (`CaptureFieldEvidenceView[]`).
- `GET /api/v3/system-manager/survey-orders/{orderId}/capture-attempts/{attemptId}/field-evidences/{evidenceId}/url` → `200 OK` (`{ "url": "https://..." }`).

---

## 5. Kế Hoạch Triển Khai Cho Mobile App (React Native / Expo)

### 5.1. Luồng màn hình Check-in Hiện Trường (5 bước)
1. **Bước 1 — Xin Challenge Nonce** (khi Manager bấm nút *"Check-in hiện trường"* trên màn chi tiết lần bay ở trạng thái `PLANNED` / `PREFLIGHT_READY`):
   - Gọi `POST /api/v3/system-manager/survey-orders/{orderId}/capture-attempts/{attemptId}/field-checkin/challenge` (body `{}`).
   - Nhận `FieldCheckinChallengeView`: lưu `nonce`, `expiresAt`, `maxFileSizeBytes`, `maxGpsAccuracyMeters`, `allowedRadiusMeters`, `existingEvidenceCount`, `maxEvidencesPerStagePerAttempt`.
   - Hiển thị đồng hồ đếm ngược theo `expiresAt` và số lượt ảnh còn lại (`existingEvidenceCount / maxEvidencesPerStagePerAttempt`). Nếu `existingEvidenceCount >= maxEvidencesPerStagePerAttempt`, khóa nút chụp mới.
2. **Bước 2 — Chụp ảnh trực tiếp từ Camera**:
   - **BẮT BUỘC mở camera trực tiếp** (`expo-camera` / `launchCameraAsync`), **không** hiển thị nút chọn ảnh từ thư viện.
   - Ghi nhận `deviceCapturedAt = new Date().toISOString()` ngay thời điểm chụp thành công.
   - Nén ảnh JPEG nếu kích thước vượt `maxFileSizeBytes` nhận từ Challenge (giữ chất lượng đủ đọc khung cảnh vườn + drone).
3. **Bước 3 — Lấy vị trí GPS & phát hiện Mock GPS**:
   - Gọi `Location.getCurrentPositionAsync({ accuracy: Location.Accuracy.Highest })`.
   - Đọc `latitude`, `longitude`, `horizontalAccuracyMeters = coords.accuracy ?? 0`, `isMockLocationDetected = Boolean(location.mocked)`.
   - Nếu `isMockLocationDetected === true` → báo lỗi ngay trên máy và yêu cầu tắt ứng dụng giả lập GPS.
   - Nếu `horizontalAccuracyMeters > maxGpsAccuracyMeters` → nhắc Manager di chuyển ra chỗ thoáng và bấm *"Lấy lại GPS"*.
4. **Bước 4 — Tính SHA-256 & sinh `operationId`**:
   - Tính SHA-256 hex 64 ký tự lowercase của file JPEG/PNG chuẩn bị upload (trên đúng file sau nén).
   - Sinh 1 UUID `operationId` duy nhất cho tấm ảnh này và **giữ nguyên `operationId` khi retry** nếu mất mạng/timeout.
5. **Bước 5 — Upload `multipart/form-data`**:
   - Gọi `POST /api/v3/system-manager/survey-orders/{orderId}/capture-attempts/{attemptId}/field-checkin`:
     - `file`: ảnh JPEG/PNG (`uri`, `name`, `type`)
     - `nonce`, `operationId`, `sha256`, `latitude`, `longitude`, `horizontalAccuracyMeters`, `isMockLocationDetected`, `deviceCapturedAt`, `clientPlatform` (`"ANDROID"` hoặc `"IOS"`), `deviceModel` (tùy chọn), `stage` (`"PRE_FLIGHT_CHECKIN"`), `note` (tùy chọn).
   - Nhận `201 Created` (hoặc `200 OK` khi retry replay với `isReplay: true`) → hiển thị kết quả `VERIFIED` / `FLAGGED_OUT_OF_RANGE`, cập nhật trạng thái lần bay và mở nút **Bắt đầu bay**.
   - Nếu nhận `409 FIELD_CHECKIN_CHALLENGE_INVALID` hoặc `422 FIELD_CHECKIN_CAPTURED_BEFORE_CHALLENGE` → tự động gọi lại `/challenge` để mở phiên mới và yêu cầu chụp lại.

---

## 6. TypeScript Interfaces Chuẩn (Copy-paste cho FE & Mobile)

```ts
export type FieldCheckinOutOfRangeMode = 'STRICT_REJECT' | 'FLAG_FOR_REVIEW';
export type CaptureFieldEvidenceStage = 'PRE_FLIGHT_CHECKIN' | 'POST_FLIGHT' | 'INCIDENT';
export type CaptureFieldEvidenceVerificationStatus = 'VERIFIED' | 'FLAGGED_OUT_OF_RANGE' | 'REJECTED';

export interface FieldCheckinPolicyItem {
  id: string;
  versionNumber: number;
  predecessorVersionId: string | null;
  requireForStartFlight: boolean;
  challengeTtlSeconds: number;
  challengeReuseMinRemainingSeconds: number;
  enforceCapturedAfterChallenge: boolean;
  maxCaptureAgeSeconds: number;
  maxFutureSkewSeconds: number;
  maxGpsAccuracyMeters: number;
  farmBufferMeters: number;
  outOfRangeMode: FieldCheckinOutOfRangeMode;
  maxEvidencesPerStagePerAttempt: number;
  maxFileSizeBytes: number;
  effectiveFrom: string;
  effectiveTo: string | null;
  createdBy: string;
  createdAt: string;
  reasonCode: string;
  evidenceReference: string | null;
}

export interface FieldCheckinChallengeView {
  challengeId: string;
  policyVersionId: string;
  policyVersionNumber: number;
  nonce: string;
  issuedAt: string;
  expiresAt: string;
  enforceCapturedAfterChallenge: boolean;
  maxCaptureAgeSeconds: number;
  maxFutureSkewSeconds: number;
  allowedRadiusMeters: number;
  distanceReferenceSource: 'APPROVED_BOUNDARY' | 'FARM_POLYGON' | 'FARM_CENTER_AREA';
  maxGpsAccuracyMeters: number;
  maxFileSizeBytes: number;
  maxEvidencesPerStagePerAttempt: number;
  existingEvidenceCount: number;
  reused: boolean;
}

export interface CaptureFieldEvidenceView {
  evidenceId: string;
  policyVersionId: string;
  surveyOrderId: string;
  captureAttemptId: string;
  stage: CaptureFieldEvidenceStage;
  verificationStatus: CaptureFieldEvidenceVerificationStatus;
  verificationNote: string | null;
  latitude: number;
  longitude: number;
  horizontalAccuracyMeters: number;
  distanceToFarmMeters: number;
  allowedRadiusMeters: number;
  distanceReferenceSource: 'APPROVED_BOUNDARY' | 'FARM_POLYGON' | 'FARM_CENTER_AREA';
  isMockLocationDetected: boolean;
  deviceCapturedAt: string;
  serverReceivedAt: string;
  clientPlatform: 'ANDROID' | 'IOS';
  deviceModel: string | null;
  sha256: string;
  contentType: 'image/jpeg' | 'image/png';
  fileSizeBytes: number;
  note: string | null;
  isReplay: boolean;
}
```

---

## 7. Bảng Map Mã Lỗi Tiếng Việt Cho FE & Mobile

| HTTP | Error Code | Thông điệp gợi ý cho người dùng | Hành động UI khuyến nghị |
|---|---|---|---|
| `409` | `FIELD_CHECKIN_POLICY_NOT_CONFIGURED` | Hệ thống chưa cấu hình chính sách xác minh hiện trường. | Báo liên hệ System Admin ban hành policy v1. |
| `409` | `FIELD_CHECKIN_REQUIRED` | Cần check-in ảnh hiện trường trên Mobile trước khi bắt đầu bay. | Mở hướng dẫn / điều hướng sang màn Check-in trên Mobile. |
| `409` | `FIELD_CHECKIN_CHALLENGE_INVALID` | Phiên chụp ảnh đã hết hạn hoặc đã dùng. | Gọi lại `/challenge` để cấp mã mới và chụp lại. |
| `409` | `FIELD_CHECKIN_LIMIT_REACHED` | Đã đạt số ảnh check-in tối đa cho lần bay này. | Ẩn nút chụp thêm, hiển thị danh sách ảnh đã nộp. |
| `409` | `FARM_LOCATION_NOT_CONFIGURED` | Nông trại chưa có ranh giới duyệt hoặc tọa độ tâm. | Báo Admin cập nhật vị trí nông trại. |
| `409` | `OPERATION_CONFLICT` | Mã thao tác đã dùng cho ảnh khác. | Sinh `operationId` mới nếu chụp ảnh mới. |
| `409` | `CAPTURE_GATE_CLOSED` | Chưa tới ngày hẹn bay đã xác nhận hoặc đơn chưa đủ điều kiện cọc. | Hiển thị ngày hẹn hiện tại & trạng thái cọc. |
| `422` | `FIELD_CHECKIN_STAGE_UNSUPPORTED` | Giai đoạn check-in chưa được hỗ trợ. | Luôn gửi `stage = "PRE_FLIGHT_CHECKIN"`. |
| `422` | `FIELD_CHECKIN_IMAGE_INVALID` | Ảnh rỗng, sai định dạng JPEG/PNG hoặc vượt dung lượng cho phép. | Nén lại ảnh dưới `maxFileSizeBytes` và chụp lại. |
| `422` | `FIELD_CHECKIN_HASH_MISMATCH` | Dữ liệu ảnh bị lỗi trong quá trình tải lên (sai SHA-256). | Tính lại SHA-256 và gửi lại. |
| `422` | `FIELD_CHECKIN_TIME_SKEW` | Thời gian thiết bị lệch quá mức cho phép so với máy chủ. | Nhắc bật *Tự động cập nhật ngày giờ* trên điện thoại. |
| `422` | `FIELD_CHECKIN_CAPTURED_BEFORE_CHALLENGE` | Ảnh được chụp trước khi mở phiên check-in. | Gọi lại `/challenge` và chụp ảnh mới trực tiếp từ camera. |
| `422` | `FIELD_CHECKIN_MOCK_LOCATION_REJECTED` | Phát hiện thiết bị đang bật vị trí giả lập (Mock GPS). | Yêu cầu tắt ứng dụng giả lập GPS rồi thử lại. |
| `422` | `FIELD_CHECKIN_GPS_ACCURACY_TOO_LOW` | Tín hiệu GPS quá yếu. | Nhắc di chuyển ra khu vực thoáng và lấy lại GPS. |
| `422` | `FIELD_CHECKIN_OUT_OF_RANGE` | Vị trí chụp nằm ngoài bán kính cho phép so với nông trại. | Hiển thị `detail` từ BE (khoảng cách thực tế vs cho phép). |

---

## 8. Checklist Kiểm Thử Tích Hợp Cho Team FE & Mobile

- [ ] **Admin Policy:** Chưa có policy → màn hình hiển thị cảnh báo `409`; tạo v1 → `GET /active` trả v1; tạo v2 → bản v1 đóng `effectiveTo` và lịch sử hiển thị đủ 2 bản.
- [ ] **StartFlight Gate:** Khi `requireForStartFlight = true` và chưa check-in → nút `StartFlight` nhận `409 FIELD_CHECKIN_REQUIRED`; sau khi Mobile check-in xong → Web nhận SSE tự mở khóa và `StartFlight` thành công (`IN_FLIGHT`).
- [ ] **Mobile Check-in & Retry:** Mở camera xin `/challenge` (thoát ra vào lại trong lúc còn hạn > 60s nhận `reused: true`), chụp ảnh + GPS hợp lệ → `201 Created`; tắt/bật mạng retry cùng `operationId` + cùng file → `200 OK` (`isReplay: true`).
- [ ] **Chống gian lận:** Mock GPS (`422`), sai số GPS > ngưỡng (`422`), chụp ảnh trước khi xin nonce khi `enforceCapturedAfterChallenge = true` (`422`), đứng ngoài bán kính (`422` với `STRICT_REJECT`, lưu + báo chuông Admin với `FLAG_FOR_REVIEW`).
- [ ] **Xem ảnh MinIO:** Cả Manager và Admin mở được ảnh qua pre-signed URL (`/url`), có đủ metadata vị trí/thời gian/khoảng cách/SHA-256.
