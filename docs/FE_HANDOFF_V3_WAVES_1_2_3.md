# AgriDrone V3 — Tài Liệu Bàn Giao Backend cho Frontend (Đầy Đủ 5 Waves)

> **Ngày cập nhật:** 2026-12-10  
> **Phạm vi bàn giao:** Hoàn tất **đầy đủ cả 5 Waves (Wave 1 → Wave 5)** trong kế hoạch chuẩn hóa 5 nhóm nghiệp vụ cốt lõi V3 (nhánh `LongTH`).  
> **Trạng thái Backend:** Biên dịch sạch `.NET 10` (`0 Warning, 0 Error` trên toàn bộ 18 project), sẵn sàng để FE tích hợp và kiểm thử toàn bộ luồng.

---

## 1. Tóm Tắt Nhanh & Checklist Việc Frontend Cần Làm

### 1.1. Tổng quan 5 nhóm thay đổi ở Backend

| Wave | Nội dung Backend đã hoàn thành | Tác động chính tới Frontend |
|---|---|---|
| **Wave 1** | Chuẩn hóa SĐT Việt Nam (`10–11` số, tự đổi `+84`/`84` → `0`, raw tối đa `15` ký tự); chuyển tiếp `applicantName` & `applicantPhone` từ đơn khách mới vào `TenantInvitation`; bắt buộc SĐT khi kích hoạt tài khoản chưa có SĐT; sửa validation `PUT /current/profile`; bổ sung `phone` vào hồ sơ System Manager. | Cập nhật màn **Kích hoạt lời mời Owner**, **Kích hoạt lời mời System Manager**, **Cập nhật hồ sơ**, **Danh sách/Chi tiết Manager** và rule validate input SĐT. |
| **Wave 2** | **Xóa `tenantCode`** khỏi Public Intake V3; cho phép bỏ trống `tenantCode` khi Admin tạo Tenant; Backend tự sinh mã `TEN-...`; chặn trùng email đã là Owner / đang có lời mời / đang có đơn mở (`409`); trả cảnh báo trùng tên công ty cho màn duyệt của System Admin. | **Breaking Change** ở form gửi đơn công khai (`POST /api/v3/public/survey-requests`), xử lý mã lỗi `409` mới, hiển thị badge/panel cảnh báo trùng công ty trên màn Admin, và đổi `tenantCode` thành tùy chọn khi Admin tạo doanh nghiệp. |
| **Wave 3** | Việt hóa 100% toàn bộ hệ thống email (8 email cũ + 9 email trạng thái mới = **17 loại email tiếng Việt**, múi giờ `GMT+7`, tiền `VNĐ`); tự động fallback gửi email cho `NewCustomer` chưa kích hoạt tài khoản; bổ sung web notification cho hoãn bay & vắng mặt. | **Không cần gọi API gửi email** (BE tự động chạy qua Outbox/RabbitMQ/SMTP). FE cập nhật render chuông thông báo cho các notice mới và xử lý an toàn khi `target === null`. |
| **Wave 4** | Thêm trạng thái **`BUSY`** cho System Manager (`Available` ↔ `Busy` quản lý tự động, khóa cứng **1 Manager tối đa 1 đơn bận chưa checkout**); Manager bắt buộc bấm **Nhận đơn (`accept`)** trước khi đề xuất lịch bay (hoặc **Từ chối `decline`** có lý do); bấm **Checkout (`checkout`)** sau khi hoàn tất bay & chốt dữ liệu đầu vào để giải phóng về `Available` nhận đơn mới mà vẫn giữ quyền review/chốt hóa đơn cho đơn cũ. | **Breaking Workflow** ở luồng Manager & Admin: thêm nút **Nhận đơn / Từ chối / Checkout**, xử lý `409 MANAGER_ACCEPTANCE_REQUIRED` khi chưa nhận đơn, hiển thị badge `BUSY`, chặn đặt `BUSY` thủ công ở màn Admin. |
| **Wave 5** | Chính sách **Deadline hoàn thành lịch bay** theo phiên bản do System Admin tự cấu hình (**fail-closed** nếu chưa cấu hình); tùy chọn `flightDeadlineDays` khi duyệt/gán đơn; kho bằng chứng **MinIO** (PNG/JPEG/PDF ≤ 5 MB, kiểm tra magic bytes thật); **2 chốt chặn cứng** khi đặt lịch vượt hạn (phải xin `EXTENSION_REQUEST` & Admin duyệt) và khi Checkout quá hạn (phải nộp `OVERRUN_EXPLANATION` kèm bằng chứng MinIO → Checkout ngay, đẩy Admin hậu kiểm); màn hình **Admin xem lịch Manager** & **Manager tự xem lịch**. | Thêm màn hình **Cấu hình chính sách hạn bay (Admin)**, **Bảng điều phối lịch Manager (Admin)**, **Lịch của tôi (Manager)**, form **Upload minh chứng & Xin gia hạn / Giải trình quá hạn**, và hàng đợi **Admin duyệt/hậu kiểm quá hạn**. |

### 1.2. Checklist hành động cho Frontend (theo mức độ ưu tiên)

- [ ] **[P0 — Breaking Change | Wave 2]** Xóa field `tenantCode` khỏi payload & UI form `POST /api/v3/public/survey-requests` và giới hạn input `applicantPhone` từ `10` đến `15` ký tự.
- [ ] **[P0 — Breaking Change | Wave 1]** Cập nhật màn **Accept Tenant Invitation** (`/accept-invitation`) đọc 4 field mới từ `POST /api/auth/invitations/preview`: `presetFullName`, `presetPhone`, `requiresFullName`, `requiresPhone` (khách từ đơn `NewCustomer` chỉ cần đặt Mật khẩu).
- [ ] **[P0 — Breaking Workflow | Wave 4]** Trên màn chi tiết đơn của **System Manager**, thêm bước bấm **Nhận đơn** (`POST .../accept`) hoặc **Từ chối** (`POST .../decline`) trước khi cho phép đề xuất lịch bay; thêm nút **Checkout giải phóng lịch** (`POST .../checkout`) theo cờ `canCheckout`.
- [ ] **[P0 — Fail-closed Prerequisite | Wave 5]** Thêm màn **Cấu hình Chính sách Hạn bay Manager** (`/api/v3/system-admin/manager-flight-deadline-policies`) cho System Admin — **bắt buộc ban hành ít nhất 1 phiên bản** trước khi duyệt hoặc gán đơn V3 (nếu chưa cấu hình, API duyệt/gán đơn trả `409 MANAGER_FLIGHT_DEADLINE_POLICY_NOT_CONFIGURED`).
- [ ] **[P1 | Wave 1]** Cập nhật màn **Accept System Manager Invitation** đọc `requiresPhone` từ preview và bắt nhập SĐT VN; hiển thị `phone` trên danh sách/chi tiết Manager; cập nhật validation SĐT ở `PUT /current/profile`.
- [ ] **[P1 | Wave 2]** Xử lý 3 mã lỗi `409` trùng email (Public Intake & Approval); hiển thị `hasPotentialDuplicateCompany` + `duplicateCompanyWarning` trên màn duyệt Admin; cho phép bỏ trống `tenantCode` ở `POST /api/system/tenants`.
- [ ] **[P1 | Wave 5]** Bổ sung ô tùy chọn `flightDeadlineDays` trên form **Duyệt đơn** (`POST .../approve`) và **Đổi Manager** (`PUT .../manager`); tích hợp bảng chọn Manager từ `GET /api/v3/system-admin/managers/availability`.
- [ ] **[P1 | Wave 5]** Làm luồng **Upload minh chứng MinIO + Gửi `EXTENSION_REQUEST` / `OVERRUN_EXPLANATION`** cho Manager, và màn **Duyệt gia hạn / Hậu kiểm quá hạn + Xem tệp minh chứng** cho Admin.
- [ ] **[P2 | Wave 3–5]** Cập nhật màn **Lịch của tôi** (`GET /api/v3/system-manager/survey-orders/my-schedule`), **Chi tiết lịch Manager** (`GET /api/v3/system-admin/managers/{profileId}/schedule`), và kiểm tra chuông thông báo xử lý an toàn khi `target === null`.

---

## 2. Chi Tiết Wave 1 — Chuẩn Hóa SĐT Việt Nam & Kích Hoạt Tài Khoản

### 2.1. Quy tắc chuẩn hóa SĐT Việt Nam (Áp dụng đồng nhất toàn hệ thống)

Backend dùng chung `PhoneNumberNormalizer` cho mọi luồng nhập SĐT (`SubmitNewCustomerSurveyRequestV3`, `AcceptTenantInvitation`, `AcceptSystemManagerInvitation`, `UpdateUserProfile`, `TenantOwnerApplicantProfile`):

- **Độ dài chuỗi thô (sau khi trim):** tối đa **15 ký tự** (`MaxRawLength = 15`).
- **Ký tự hợp lệ:** chữ số `0-9`, tùy chọn dấu `+` ở **vị trí đầu tiên**, và các ký tự phân cách `' '`, `'-'`, `'('`, `')'`, `'.'`.
- **Quy đổi mã quốc gia:** sau khi bỏ ký tự phân cách, nếu chuỗi bắt đầu bằng `+84` hoặc `84` và tổng độ dài sau khi bỏ `+` là `11` hoặc `12` chữ số (tức `9–10` chữ số sau `84`) → tự động đổi đầu `+84`/`84` thành `0`.
- **Chuẩn lưu DB & trả về API:** chuỗi sạch chỉ gồm chữ số, **bắt đầu bằng `0` và có đúng 10 hoặc 11 chữ số**.

| Input FE gửi lên | Hợp lệ? | Giá trị BE lưu vào DB |
|---|---|---|
| `0901234567` | Có | `0901234567` |
| `0901 234 567` hoặc `090-123-4567` | Có | `0901234567` |
| `+84901234567` hoặc `+84 901 234 567` | Có | `0901234567` |
| `84901234567` | Có | `0901234567` |
| `02838123456` hoặc `+842838123456` (số bàn 11 số) | Có | `02838123456` |
| `090123456` (9 số) / `090123456789` (12 số) | Không (`400`/`422`) | — |
| `+14155552671` (không phải đầu VN) | Không (`400`/`422`) | — |
| `+84 (090) 123-4567` (> 15 ký tự raw) | Không (`400`/`422`) | — |

### 2.2. Kích hoạt lời mời Chủ doanh nghiệp (Tenant Owner Invitation)

> **Deep-link mặc định trong email:** `{Identity:TenantInvitations:AcceptUrl}?token={rawToken}` (mặc định `https://agridrone.vn/accept-invitation?token=...`).

#### Bước 1 — Preview lời mời: `POST /api/auth/invitations/preview` (`AllowAnonymous`)

**Request:** `{ "token": "raw-invitation-token-from-email-query" }`

**Response `200 OK` (thêm 4 field mới ở cuối):**
```json
{
  "maskedEmail": "ng***@example.com",
  "tenantName": "Nông Trại Thanh Long Bình Thuận",
  "role": "OWNER",
  "expiresAt": "2026-12-10T10:00:00Z",
  "requiresAccountCreation": true,
  "presetFullName": "Nguyễn Văn An",
  "presetPhone": "0901234567",
  "requiresFullName": false,
  "requiresPhone": false
}
```

**Cách FE render form dựa trên response preview:**

| Tình huống | `requiresAccountCreation` | `requiresFullName` | `requiresPhone` | Hành vi UI đề xuất |
|---|---|---|---|---|
| **Khách mới từ đơn khảo sát (`NEW_CUSTOMER`)** | `true` | `false` | `false` | Hiện sẵn `presetFullName` & `presetPhone` (xem trước hoặc cho sửa nếu muốn); **chỉ bắt buộc nhập Mật khẩu (≥ 8 ký tự)**. |
| **Lời mời Owner thủ công (`ProvisionTenantOwner`)** (user mới) | `true` | `true` | `true` | Bắt buộc nhập đủ **Họ tên**, **SĐT (chuẩn VN)** và **Mật khẩu (≥ 8 ký tự)**. |
| **User đã có tài khoản và đã có SĐT** | `false` | `false` | `false` | Chỉ hiện nút **"Xác nhận tham gia doanh nghiệp"**. |
| **User đã có tài khoản nhưng thiếu SĐT** | `false` | `false` | `true` (hoặc `false` nếu có `presetPhone`) | Nếu `requiresPhone === true`: bắt nhập ô **SĐT** rồi xác nhận; nếu `false`: BE tự điền từ `presetPhone`. |

#### Bước 2 — Chấp nhận lời mời: `POST /invitations/accept` (`AllowAnonymous`)

> **Lưu ý route:** `[HttpPost("/invitations/accept")]` (không có prefix `/api/auth`).

**Request:** `{ "token": "...", "password": "StrongPassword@123", "fullName": null, "phone": null }`
- Khách đi từ đơn `NEW_CUSTOMER` chỉ cần gửi `{ token, password }` — BE tự lấy `presetFullName` & `presetPhone` (nếu FE gửi giá trị mới thì ưu tiên giá trị mới hợp lệ).

**Mã lỗi liên quan (Wave 1):**
- `400 validation_error`: `phone` (nếu có truyền) > 15 ký tự hoặc sai chuẩn VN; `password` < 8 ký tự.
- `422 TenantInvitation.RegistrationDetailsRequired`: Tài khoản mới thiếu mật khẩu (≥ 8 ký tự) hoặc thiếu cả `fullName` lẫn `presetFullName`.
- `422 TenantInvitation.PhoneNumberRequired`: Thiếu cả `phone` lẫn `presetPhone`.
- `422 TenantInvitation.InvalidPhoneNumber`: SĐT không hợp lệ chuẩn VN 10–11 chữ số.
- `422 TenantInvitation.InvalidOrExpired` / `409 TenantInvitation.UserInactive`.

### 2.3. Kích hoạt lời mời System Manager & Hồ sơ Manager

> **Deep-link mặc định trong email:** `{Identity:SystemManagerInvitations:AcceptUrl}?token={rawToken}` (mặc định `https://agridrone.vn/accept-system-manager-invitation?token=...`).

- **Preview:** `POST /api/auth/system-manager-invitations/preview` → trả thêm `requiresPhone: boolean` (`true` nếu user mới hoặc user cũ chưa có SĐT).
- **Accept:** `POST /api/auth/system-manager-invitations/accept` → bắt buộc `phone` chuẩn VN khi `requiresPhone === true`. Mã lỗi mới: `422 SystemManagerInvitation.PhoneNumberRequired`, `422 SystemManagerInvitation.InvalidPhoneNumber`.
- **Hồ sơ Manager (`GET /api/system/managers`, `GET /api/system/managers/{profileId}`):** thêm trường `phone: string | null`, và trường `availability` nay có thêm giá trị `"BUSY"` (bên cạnh `"AVAILABLE"`, `"UNAVAILABLE"`).

```json
{
  "id": "019...",
  "userId": "019...",
  "email": "manager@agridrone.vn",
  "fullName": "Trần Minh Quản Lý",
  "status": "ACTIVE",
  "availability": "BUSY",
  "version": 3,
  "phone": "0912345678"
}
```

### 2.4. Cập nhật hồ sơ người dùng (`PUT /current/profile`)

> **Route:** `PUT /current/profile` (`Authorize` — không có prefix `/api/users`).

**Request:** `{ "name": "Nguyễn Văn An", "phone": "+84 901 234 567" }`
- Bắt buộc `phone` không rỗng, tối đa 15 ký tự raw, hợp lệ chuẩn VN (`400 validation_error`), tự chuẩn hóa về `0xxxxxxxxx`/`0xxxxxxxxxx`.

---

## 3. Chi Tiết Wave 2 — Bỏ Nhập `tenantCode`, Tự Sinh `TEN-...` & Chống Trùng Công Ty

### 3.1. Form gửi yêu cầu khảo sát công khai (`POST /api/v3/public/survey-requests`) — BREAKING CHANGE

**Headers bắt buộc:** `Idempotency-Key` (1–100 ký tự; retry khi mạng lỗi phải gửi lại đúng key cũ).

**Request Body mới (ĐÃ XÓA `tenantCode`):**
```json
{
  "surveyServiceId": "019...",
  "tenantName": "HTX Thanh Long Hàm Thuận Nam",
  "applicantName": "Nguyễn Văn An",
  "applicantEmail": "an.nguyen@example.com",
  "applicantPhone": "0901234567",
  "farmName": "Vườn Thanh Long Khu A",
  "farmAddress": "Xã Hàm Mỹ, Huyện Hàm Thuận Nam, Bình Thuận",
  "approximateAreaHa": 12.5,
  "longitude": 108.012345,
  "latitude": 10.912345,
  "estimatedPoleCount": 2500,
  "preferredStartAt": "2026-12-15T01:00:00Z",
  "preferredEndAt": "2026-12-15T05:00:00Z",
  "notes": "Vườn có điện 3 pha gần cổng chính"
}
```
- **`applicantPhone`:** `StringLength(15, MinimumLength = 10)` + chuẩn SĐT Việt Nam.
- **Response `201 Created`:** `tenantCode` là `null` lúc mới tạo (chỉ sinh mã `TEN-...` sau khi Admin duyệt), `kind: "NEW_CUSTOMER"`, `status: "SUBMITTED"`, kèm `trackingToken: "trk_..."`.

**Mã lỗi chống trùng & idempotency:**

| HTTP | `errorCode` | Khi nào xảy ra | Gợi ý UI |
|---|---|---|---|
| `201` (replay) | — | Retry với **cùng `Idempotency-Key`** và **cùng dữ liệu** | Trả lại kết quả lần đầu (không báo lỗi trùng). |
| `409` | `SurveyRequest.IdempotencyPayloadMismatch` | Dùng lại `Idempotency-Key` nhưng đổi nội dung form | Sinh key mới nếu user sửa form. |
| `409` | `SurveyRequest.EmailAlreadyBelongsToActiveTenantOwner` | Email đã là active Owner hoặc đang có lời mời Owner chờ kích hoạt | Gợi ý kiểm tra Gmail kích hoạt hoặc nút **Đăng nhập**. |
| `409` | `SurveyRequest.OpenNewCustomerRequestAlreadyExists` | Email đang có đơn `NEW_CUSTOMER` mở (`SUBMITTED`/`UNDER_REVIEW`) | Gợi ý sang màn **Tra cứu tiến độ** (`POST /api/v3/public/survey-requests/track`). |
| `409` | `SurveyRequest.PublicIntakeDisabled` | Cờ `PublicIntakeEnabled` đang tắt | Thông báo cổng tiếp nhận đang tạm đóng. |

*(Đơn cũ đã `REJECTED` vẫn cho phép nộp lại đơn mới bằng email đó.)*

### 3.2. Cảnh báo trùng tên công ty trên màn duyệt của System Admin

- **Inbox (`GET /api/system-admin/survey-requests`):** mỗi item có thêm `hasPotentialDuplicateCompany: boolean` (hiện badge cảnh báo vàng cho đơn `NEW_CUSTOMER` đang `SUBMITTED`/`UNDER_REVIEW`). `tenantCode` là `null` trước khi duyệt.
- **Chi tiết (`GET /api/system-admin/survey-requests/{requestId}`):** thêm object `duplicateCompanyWarning`:
```json
{
  "duplicateCompanyWarning": {
    "hasPotentialDuplicate": true,
    "matchingTenants": [
      { "tenantId": "019...", "code": "TEN-019B0F3A12C44E8890AB", "name": "HTX Thanh Long Hàm Thuận Nam", "status": "ACTIVE" }
    ],
    "matchingRequests": [
      { "requestId": "019...", "requestNumber": "SRQ-20261208-0002", "tenantName": "HTX Thanh Long Hàm Thuận Nam", "applicantEmail": "other@example.com", "status": "APPROVED", "createdAt": "2026-12-08T08:15:00Z" }
    ]
  }
}
```
- **Soft warning:** Không khóa nút Duyệt — dùng để Admin đối chiếu gọi xác minh trước khi duyệt.
- **Duyệt đơn (`POST /api/v3/system-admin/survey-requests/{requestId}/approve`):** kiểm tra lại email lần cuối (nếu race trả `409 SurveyApproval.ApplicantEmailAlreadyOwnsTenant`), tự sinh mã `TEN-...`, chuyển tiếp `presetFullName`/`presetPhone` vào lời mời Owner, đồng thời áp dụng khóa `BUSY` (Wave 4) & chốt `flightDeadlineDays` (Wave 5).

### 3.3. Admin tạo doanh nghiệp thủ công (`POST /api/system/tenants`)

- `tenantCode` đổi sang **tùy chọn (`string | null`)**: bỏ trống/null → BE tự sinh `TEN-...` và trả về trong field `code` của `CreateTenantResponse` (`status: "ACTIVE"`).

---

## 4. Chi Tiết Wave 3 — Email Tiếng Việt 100% & Thông Báo Web (Chuông / SSE)

### 4.1. Hệ thống Email Tiếng Việt (BE gửi tự động — FE không cần gọi API riêng)

- Toàn bộ **17 loại email** (8 email cũ Việt hóa + 9 template trạng thái mới) xuất tiếng Việt có dấu UTF-8, múi giờ **`HH:mm ngày dd/MM/yyyy (GMT+7)`**, tiền **`#,##0 VNĐ`**.
- **Fallback không rớt email cho `NewCustomer` chưa kích hoạt tài khoản:** mọi email gắn đơn hàng tự fallback về `survey_requests.applicant_email` (và tiếp tới `tenant_invitations` `PENDING`) nếu Tenant chưa có Owner active.

**8 email hiện có đã Việt hóa:** `tenant-invitation`, `tenant-welcome` (vai trò *"Chủ doanh nghiệp"*), System Manager Invitation, Password Reset (`POST /api/auth/forgot-password`), `survey-request-acknowledgement`, `survey-request-rejected`, `v3-survey-result-released` (hỗ trợ cả biến cũ & mới).

**9 template email trạng thái mới:**

| # | `templateKey` | Sự kiện kích hoạt | Nội dung chính |
|---|---|---|---|
| 1 | `survey-request-approved` | Admin duyệt đơn | Mã đơn `ORD-...`, dịch vụ, vườn, tiền cọc; nhắc kiểm tra email kích hoạt nếu là `NEW_CUSTOMER`. |
| 2 | `survey-appointment-proposed` | Manager đề xuất lịch bay hoặc tạo bay lại miễn phí | Khung giờ dự kiến (GMT+7), đánh dấu bay lại miễn phí (nếu có). |
| 3 | `survey-appointment-updated` | Xác nhận lịch (`CONFIRMED_AWAITING_DEPOSIT`/`CONFIRMED_READY`), Hoãn preflight (`POSTPONED_PREFLIGHT`), Vắng mặt (`NO_SHOW_*`), Lịch bay bệnh / đổi lịch / bay lại bệnh (`DISEASE_CAPTURE_*`) | Trạng thái đơn tiếng Việt, khung giờ, lý do và bước tiếp theo. |
| 4 | `survey-deposit-paid` | Callback thanh toán hoàn tất nghĩa vụ đặt cọc (`DEPOSIT_OBLIGATION_SATISFIED` — **không gửi trùng** khi chuyển thừa) | Tổng tiền cọc đã ghi nhận (`VNĐ`), mã giao dịch, đơn chuyển sang *"Sẵn sàng bay khảo sát"*. |
| 5 | `survey-invoice-payment-due` | Phát hành hóa đơn quyết toán V3 còn số tiền cần trả | Số hóa đơn, số trụ, đơn giá, tổng tiền, tiền cọc đã trừ, số tiền còn lại. |
| 6 | `survey-order-cancelled` | Đơn khảo sát V3 bị hủy | Mã đơn, lý do hủy, thông tin hoàn cọc/giữ cọc. |
| 7 | `survey-cancellation-refunded` | Admin ghi nhận chuyển khoản hoàn tiền hủy đơn | Số tiền hoàn, mã tham chiếu chuyển khoản, thời điểm (GMT+7). |
| 8 | `quality-refund-decided` | Admin duyệt / từ chối khiếu nại hoàn tiền chất lượng | Mã hồ sơ, kết quả duyệt/từ chối, số tiền duyệt hoàn, lý do. |
| 9 | `quality-refund-transferred` | Admin ghi nhận chuyển khoản hoàn tiền khiếu nại | Mã hồ sơ, số tiền chuyển, mã giao dịch ngân hàng, thời điểm (GMT+7). |

### 4.2. Tổng hợp các Web Notification mới (Wave 3, Wave 4 & Wave 5)

API chuông & SSE giữ nguyên (`/api/notifications`, `/api/notifications/unread-count`, `/api/notifications/stream`, `PATCH /{id}/read`, `POST /read-all`).

| Wave | `notificationType` | Đối tượng nhận | Tiêu đề | `target` trả về cho FE |
|---|---|---|---|---|
| **Wave 3** | `SURVEY_APPOINTMENT_POSTPONED_PREFLIGHT` | `OWNER` | `"Lịch bay tạm hoãn trước khi bay"` | `{ "type": "SURVEY_ORDER", "orderId": "..." }` |
| **Wave 3** | `SURVEY_APPOINTMENT_NO_SHOW` | `OWNER` (+ `ADMIN` nếu `AdminReviewRequired`) | `"Ghi nhận vắng mặt tại lịch bay"` | `OWNER`: `{ "type": "SURVEY_ORDER", "orderId": "..." }`<br>`ADMIN`: **`null`** *(kiểm tra `target != null` trước khi navigate)* |
| **Wave 4** | `SURVEY_ORDER_MANAGER_ACCEPTED` | `ADMIN` | `"Manager đã nhận đơn khảo sát"` | `null` *(Admin xem trên màn quản lý đơn)* |
| **Wave 4** | `SURVEY_ORDER_MANAGER_DECLINED` | `ADMIN` | `"Manager từ chối nhận đơn khảo sát"` | `null` *(kèm lý do từ chối trong `message`)* |
| **Wave 4** | `MANAGER_CHECKED_OUT_AVAILABLE` | `ADMIN` | `"Manager đã checkout và sẵn sàng nhận đơn mới"` | `null` |
| **Wave 5** | `SURVEY_DEADLINE_OVERRUN_SUBMITTED` | `ADMIN` | `"Manager xin gia hạn hạn bay"` hoặc `"Manager gửi giải trình quá hạn bay"` | `null` |
| **Wave 5** | `SURVEY_DEADLINE_OVERRUN_DECIDED` | `MANAGER` | `"Yêu cầu gia hạn hạn bay đã được chấp thuận / đã bị từ chối"` hoặc `"Giải trình quá hạn bay ..."` | `{ "type": "SURVEY_ORDER", "orderId": "..." }` |

---

## 5. Chi Tiết Wave 4 — Manager Nhận/Từ Chối Đơn, Trạng Thái `BUSY`/`AVAILABLE` & Checkout

### 5.1. Quy tắc nghiệp vụ cốt lõi

1. **Khóa cứng 1 Manager = tối đa 1 đơn bận chưa checkout:**
   - Khi System Admin **duyệt đơn V3** hoặc **gán/đổi Manager** (`PUT /api/v3/system-admin/survey-orders/{orderId}/manager`), Backend tạo `SurveyOrderManagerAssignment` ở trạng thái `ASSIGNED` và tự động chuyển Manager từ `AVAILABLE` → **`BUSY`**.
   - Manager đang `BUSY` **không thể được gán thêm đơn mới** (`409 MANAGER_NOT_AVAILABLE_FOR_ASSIGNMENT` ở đổi Manager, `422 SurveyApproval.ManagerNotAssignable` ở duyệt đơn), nhưng **vẫn thao tác bình thường toàn bộ nghiệp vụ trên đơn đang giữ** (đề xuất lịch bay, đo ranh giới, bay, upload, review bệnh, chốt hóa đơn).
2. **Bắt buộc Nhận đơn (`accept`) trước khi đề xuất lịch bay:**
   - Khi mới được gán (`assignmentStatus == "ASSIGNED"`), Manager **chưa được phép** gọi `POST /api/v3/system-manager/survey-orders/{orderId}/capture-appointments` — BE trả **`409 MANAGER_ACCEPTANCE_REQUIRED`**.
   - Manager có 2 lựa chọn:
     - **Nhận đơn (`accept`)** → chuyển `ASSIGNED` → `ACCEPTED` (trạng thái profile vẫn `BUSY`).
     - **Từ chối nhận đơn (`decline`)** (chỉ được làm khi đang `ASSIGNED` và chưa có lịch bay/capture attempt) → chuyển `ASSIGNED` → `REJECTED`, xóa Manager khỏi đơn và tự giải phóng Manager về `AVAILABLE`, đồng thời báo chuông cho Admin gán người khác.
3. **Checkout giải phóng lịch (`checkout`) sau khi hoàn tất bay & chốt dữ liệu đầu vào:**
   - Điều kiện đủ để bấm **Checkout**:
     1. `assignmentStatus == "ACCEPTED"`.
     2. Không có `CaptureAttempt` hay `DroneMission` đang `IN_FLIGHT` (`order.status != CAPTURING`).
     3. Đơn đã sang giai đoạn hậu bay trở đi (`AWAITING_INPUT_REVIEW`, `AWAITING_PROCESSING`, `PROCESSING`, `AWAITING_SETTLEMENT`, `COMPLETED`, hoặc `CANCELLED`) và không còn `CaptureAttempt` chưa đóng (`PLANNED`, `PREFLIGHT_READY`, `IN_FLIGHT`, `AWAITING_UPLOAD`, `REFLIGHT_REQUIRED`, `FLIGHT_FAILED`).
     4. **(Wave 5 Gate)** Nếu đã quá `currentFlightDeadlineAt`, bắt buộc đã nộp `OVERRUN_EXPLANATION` kèm bằng chứng MinIO hợp lệ cho đúng mốc hạn hiện tại.
   - Sau khi Checkout thành công: `assignmentStatus` → `CHECKED_OUT`, Manager trở lại **`AVAILABLE`** để nhận lịch bay đơn mới, **NHƯNG vẫn giữ nguyên `assignedSystemManagerProfileId` trên đơn cũ** để tiếp tục review dữ liệu/chốt hóa đơn.
4. **Tự động giải phóng `BUSY`:** khi đơn bị hủy hoặc Admin đổi sang Manager khác, assignment cũ tự đóng (`CANCELLED`/`REASSIGNED`) và chỉ chuyển `BUSY` → `AVAILABLE` nếu profile đang `ACTIVE` (tuyệt đối không bật `AVAILABLE` nếu profile đang `UNAVAILABLE` hoặc `SUSPENDED`).
5. **Chặn đặt tay `BUSY` / ép `AVAILABLE` ở Admin (`PUT /api/system/managers/{profileId}/availability`):**
   - Gửi `availability: "BUSY"` → **`422 SystemManager.ManualBusyNotAllowed`**.
   - Gửi `availability: "AVAILABLE"` khi Manager còn đơn chưa checkout → **`409 MANAGER_HAS_ACTIVE_UNCHECKED_OUT_ORDER`**.

### 5.2. 3 API mới cho System Manager (Nhận đơn, Từ chối, Checkout)

Base route: `/api/v3/system-manager/survey-orders` (`Authorize(Policy = SystemManager)`).

| Endpoint | Request Body | Mô tả |
|---|---|---|
| `POST /{orderId}/accept` | `{ "expectedOrderVersion": 1, "operationId": "<uuid>", "note": "Tùy chọn <= 500 ký tự" }` | Xác nhận nhận đơn (`ASSIGNED` → `ACCEPTED`). Idempotent theo `operationId`. |
| `POST /{orderId}/decline` | `{ "expectedOrderVersion": 1, "operationId": "<uuid>", "reason": "Bắt buộc 1..500 ký tự" }` | Từ chối nhận đơn trước khi bắt đầu (`ASSIGNED` → `REJECTED`), giải phóng về `Available`. |
| `POST /{orderId}/checkout` | `{ "expectedOrderVersion": 5, "operationId": "<uuid>", "note": "Tùy chọn <= 500 ký tự" }` | Checkout sau khi hoàn tất bay & chốt manifest (`ACCEPTED` → `CHECKED_OUT`), giải phóng về `Available`. |

**Response `200 OK` (`ManagerOrderAssignmentActionView`):**
```json
{
  "assignmentId": "019...",
  "surveyOrderId": "019...",
  "orderVersion": 5,
  "orderStatus": "AwaitingInputReview",
  "systemManagerProfileId": "019...",
  "assignmentStatus": "CheckedOut",
  "managerAvailability": "Available",
  "acceptedAt": "2026-12-09T03:10:00Z",
  "rejectedAt": null,
  "checkedOutAt": "2026-12-10T08:00:00Z",
  "updatedAt": "2026-12-10T08:00:00Z",
  "isReplay": false
}
```
> **Lưu ý quan trọng về casing cho FE:** Trong `ManagerOrderAssignmentActionView` (và `profileStatus`/`availability` ở Board/Schedule), 3 trường `orderStatus`, `assignmentStatus`, `managerAvailability` là `string` nên trả về **PascalCase** (`"Accepted"`, `"Rejected"`, `"CheckedOut"`, `"Busy"`, `"Available"`). Ngược lại các trường kiểu Enum ở danh sách đơn, Overrun và `activeAssignment` trả về **`SNAKE_CASE_UPPER`** (`"ASSIGNED"`, `"ACCEPTED"`, `"CHECKED_OUT"`). Xem bảng tổng hợp ở mục 8.2.

### 5.3. Các trường mới trên API danh sách / chi tiết đơn hiện có

- **`GET /api/system-manager/survey-orders`** (`SystemManagerSurveyOrderItem` — thêm 7 trường ở cuối):
  - `assignmentStatus`: `"ASSIGNED" | "ACCEPTED" | "REJECTED" | "CHECKED_OUT" | "REASSIGNED" | "CANCELLED" | null`
  - `acceptedAt`: `string | null`
  - `checkedOutAt`: `string | null`
  - `flightDeadlineDays`: `number | null`
  - `currentFlightDeadlineAt`: `string | null`
  - `isDeadlineOverdue`: `boolean`
  - `canCheckout`: `boolean` *(khớp 1-1 với điều kiện server ở `POST .../checkout`, gồm cả kiểm tra `OVERRUN_EXPLANATION` khi quá hạn)*
- **`GET /api/v3/system-admin/survey-orders`** (`V3SystemAdminSurveyOrderItem` — thêm 5 trường): `currentManagerAssignmentId`, `assignmentStatus`, `flightDeadlineDays`, `currentFlightDeadlineAt`, `isDeadlineOverdue`.
- **`GET /api/v3/system-admin/survey-orders/{orderId}`** (`V3SystemAdminSurveyOrderDetail` — thêm 10 trường): `currentManagerAssignmentId`, `assignmentStatus`, `assignedAt`, `acceptedAt`, `checkedOutAt`, `flightDeadlineDays`, `initialFlightDeadlineAt`, `currentFlightDeadlineAt`, `deadlineLocalDate`, `deadlineTimeZoneId`, `isDeadlineOverdue`.

### 5.4. Bảng mã lỗi Wave 4

| HTTP | `errorCode` | Nguyên nhân |
|---|---|---|
| `409` | `MANAGER_ACCEPTANCE_REQUIRED` | Manager chưa bấm Nhận đơn (`accept`) mà đã gọi đề xuất lịch bay hoặc checkout. |
| `409` | `MANAGER_NOT_AVAILABLE_FOR_ASSIGNMENT` | Manager đang `BUSY`/`UNAVAILABLE`/`SUSPENDED` hoặc đang giữ đơn chưa checkout. |
| `409` | `MANAGER_ASSIGNMENT_ALREADY_ACCEPTED` | Đơn đã được accept trước đó. |
| `409` | `MANAGER_CANNOT_DECLINE_AFTER_ACCEPT` | Không thể từ chối đơn sau khi đã bấm nhận đơn. |
| `409` | `MANAGER_DECLINE_BLOCKED_BY_FLIGHT_WORKFLOW` | Đơn đã phát sinh lịch bay hoặc capture attempt nên không thể decline. |
| `409` | `MANAGER_CHECKOUT_NOT_ELIGIBLE` | Chưa xong bay / đang `IN_FLIGHT` / chưa chốt dữ liệu đầu vào. |
| `409` | `MANAGER_HAS_ACTIVE_UNCHECKED_OUT_ORDER` | Admin cố đổi Manager sang `AVAILABLE` thủ công khi Manager vẫn giữ đơn chưa checkout. |
| `422` | `SystemManager.ManualBusyNotAllowed` | Admin cố đặt thủ công trạng thái `BUSY`. |
| `409` | `ORDER_VERSION_CONFLICT` / `OPERATION_CONFLICT` | Sai `expectedOrderVersion` hoặc dùng lại `operationId` với payload khác. |

---

## 6. Chi Tiết Wave 5 — Cấu Hình Deadline Hoàn Thành Lịch Bay, Bằng Chứng MinIO & Xem Lịch Manager

### 6.1. Cấu hình Chính sách Hạn bay Manager (System Admin — BẮT BUỘC cấu hình trước)

> **Fail-closed:** Hệ thống **không hard-code số ngày mặc định**. Nếu chưa có bản `ManagerFlightDeadlinePolicy` nào đang hiệu lực (`effectiveTo == null`), mọi yêu cầu **duyệt đơn V3** và **gán Manager** đều trả **`409 MANAGER_FLIGHT_DEADLINE_POLICY_NOT_CONFIGURED`**.

Base route: `/api/v3/system-admin/manager-flight-deadline-policies` (`Authorize(Policy = SystemAdmin)`).

| Endpoint | Mô tả |
|---|---|
| `GET /?offset=0&limit=50` | Danh sách lịch sử các phiên bản chính sách (`ManagerFlightDeadlinePolicyItem[]`). |
| `GET /active` | Lấy phiên bản chính sách đang hiệu lực (`200 OK` hoặc `404` nếu chưa cấu hình). |
| `POST /` | Ban hành phiên bản chính sách mới (`201 Created`, tự đóng `effectiveTo = now` của phiên bản cũ trong transaction; đổi policy **không làm trôi deadline các đơn đã giao trước đó**). |

**Request `POST /api/v3/system-admin/manager-flight-deadline-policies`:**
```json
{
  "defaultDeadlineDays": 7,
  "minAllowedDeadlineDays": 2,
  "maxAllowedDeadlineDays": 30,
  "allowPerOrderOverride": true,
  "timeZoneId": "Asia/Ho_Chi_Minh",
  "expectedLatestVersion": 0,
  "reasonCode": "INITIAL_DEADLINE_POLICY",
  "evidenceReference": null
}
```
- **Ràng buộc:** `minAllowedDeadlineDays` ∈ `[1, 90]`, `maxAllowedDeadlineDays` ∈ `[min, 180]`, `defaultDeadlineDays` ∈ `[min, min(max, 90)]`, `expectedLatestVersion` dùng chống ghi đè đồng thời (`0` cho phiên bản đầu tiên hoặc `null`).
- Duyệt đơn chỉ chốt số ngày. Khi `currentFlightDeadlineAt` rỗng, hiển thị “Chờ khách xác nhận lịch”. Không tự cộng ngày từ `assignedAt` hoặc `acceptedAt`.
- Khi khách xác nhận lịch CAPTURE, hạn là ngày hẹn theo múi giờ chính sách cộng `flightDeadlineDays` ngày lịch, lúc 23:59:59.999999. Yêu cầu đổi lịch trước giờ bắt đầu xóa hạn đến khi khách xác nhận lại. Đổi lịch sau giờ bắt đầu giữ hạn hiện tại.
- Trong `activeAssignment` của lịch Manager và bảng điều phối, `flightDeadlineStartAt` là giờ bắt đầu. Trước giờ này `daysRemaining` rỗng. Chỉ bật nút xin gia hạn khi `canRequestExtension` là true. Tải lại lịch khi tới giờ, sau khi nhận đơn, đổi lịch hoặc có quyết định của Admin.
- Gửi sớm trả `409 MANAGER_FLIGHT_NOT_STARTED`. Nếu duyệt yêu cầu gửi sớm hoặc hạn đã thay đổi, API trả `409 MANAGER_EXTENSION_OUTDATED`. Phải hiển thị tệp bằng chứng cho Admin. Backend kiểm tra lại tệp trên MinIO trước khi duyệt.

### 6.2. Ghi đè `flightDeadlineDays` theo từng đơn khi Duyệt hoặc Gán Manager

- **`POST /api/v3/system-admin/survey-requests/{requestId}/approve`:**
  - Request thêm field tùy chọn: `"flightDeadlineDays": 10` (`1..180` hoặc `null` để lấy `defaultDeadlineDays`).
  - Response thêm 2 trường: `flightDeadlineAt` (`DateTimeOffset?`) và `flightDeadlineDays` (`int?`).
- **`PUT /api/v3/system-admin/survey-orders/{orderId}/manager`:**
  - Request thêm field tùy chọn: `"flightDeadlineDays": 10`.
  - Response `V3OrderManagerChangeView` thêm: `flightDeadlineAt`, `flightDeadlineDays`.
  - **Lưu ý:** Nếu gọi lại với **cùng Manager đang giữ đơn** nhưng truyền `flightDeadlineDays` khác → BE trả **`409 MANAGER_FLIGHT_DEADLINE_CHANGE_REQUIRES_EXTENSION`** (không đổi âm thầm — phải dùng luồng duyệt gia hạn).
- **Mã lỗi validate override:**
  - `422 MANAGER_FLIGHT_DEADLINE_OVERRIDE_NOT_ALLOWED`: Policy đang tắt `allowPerOrderOverride` nhưng truyền ngày khác mặc định.
  - `422 MANAGER_FLIGHT_DEADLINE_DAYS_OUT_OF_RANGE`: `flightDeadlineDays` nằm ngoài `[minAllowedDeadlineDays, maxAllowedDeadlineDays]`.

### 6.3. Hai chốt chặn cứng vượt Deadline & Luồng Bằng chứng MinIO

#### Hard Gate 1 — Đặt lịch bay / Đổi lịch / Bay lại vượt `currentFlightDeadlineAt`
- Áp dụng trên: đề xuất lịch bay (`ProposeSurveyAppointment`), lên lịch khảo sát bệnh (`ScheduleDiseaseCapture`), đổi lịch bệnh (`RescheduleDiseaseCapture`), và tạo bay lại (`CreateQualityReflight`).
- Nếu `now > currentFlightDeadlineAt` hoặc `proposedEndAt > currentFlightDeadlineAt` → **CHẶN CỨNG `409 MANAGER_FLIGHT_DEADLINE_EXCEEDED`**.
- **Cách xử lý:** Manager phải upload ảnh/PDF minh chứng lên MinIO → gửi **`EXTENSION_REQUEST`** → **chờ System Admin bấm Duyệt (`approved: true`)** để tịnh tiến `currentFlightDeadlineAt` (giữ nguyên bất biến `initialFlightDeadlineAt`), sau đó mới đặt được lịch bay.

#### Hard Gate 2 — Checkout khi đã quá `currentFlightDeadlineAt` (Cách 1: Hậu kiểm không kẹt lịch)
- Khi `now > currentFlightDeadlineAt`, nếu Manager chưa có bản ghi **`OVERRUN_EXPLANATION`** (kèm bằng chứng MinIO hợp lệ, `reviewStatus != REJECTED`, và **`deadlineAtSubmissionUtc == currentFlightDeadlineAt`**):
  - `POST .../checkout` trả **`409 MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED`**.
  - *(Chú ý: Một `EXTENSION_REQUEST` cũ trước đó — kể cả đã được Admin duyệt — **không** thay thế được `OVERRUN_EXPLANATION` nếu Manager tiếp tục trễ hạn mới. Đồng thời không thể nộp trước `OVERRUN_EXPLANATION` khi chưa quá hạn → trả `409 MANAGER_ORDER_NOT_OVERDUE`.)*
- Ngay khi Manager upload minh chứng MinIO & nộp `OVERRUN_EXPLANATION` (`reviewStatus: "PENDING_ADMIN_REVIEW"`) → Manager **được phép bấm `POST .../checkout` về `Available` ngay lập tức**, và hồ sơ quá hạn nằm trong hàng đợi để **Admin hậu kiểm** (`APPROVED` = lý do chính đáng, `REJECTED` = ghi nhận vi phạm KPI, không khóa lại trạng thái rảnh của Manager).

### 6.4. 6 API Minh chứng & Xử lý Quá hạn / Xin gia hạn

#### A. Phía System Manager (`/api/v3/system-manager/survey-orders`)

1. **Upload tệp minh chứng lên MinIO:** `POST /{orderId}/deadline-overrun-evidence` (`multipart/form-data`, field tên `file`)
   - Chỉ chấp nhận **PNG, JPEG, PDF** (kiểm tra magic bytes thật, tối đa **5 MB**). Sai định dạng/dung lượng trả `400` hoặc `422 MANAGER_DEADLINE_EVIDENCE_INVALID`.
   - **Response `200 OK`:**
     ```json
     {
       "evidenceReference": "minio://agridrone/deadline-overrun-evidence/{tenantId}/{orderId}/{uuid}.pdf",
       "contentType": "application/pdf",
       "sizeBytes": 245120
     }
     ```
2. **Nộp yêu cầu gia hạn / giải trình quá hạn:** `POST /{orderId}/deadline-overruns` (`201 Created`)
   ```json
   {
     "kind": "EXTENSION_REQUEST",
     "reasonCode": "WEATHER_ADVERSE",
     "reasonDescription": "Mưa lớn kéo dài 3 ngày liên tiếp tại khu vực vườn, gió vượt ngưỡng bay an toàn.",
     "evidenceReference": "minio://agridrone/deadline-overrun-evidence/{tenantId}/{orderId}/{uuid}.pdf",
     "evidenceSummary": "Bản tin cảnh báo thời tiết & ảnh chụp thực địa",
     "requestedExtensionDays": 3,
     "operationId": "019..."
   }
   ```
   - **`kind` (bắt buộc):** `"EXTENSION_REQUEST"` (xin gia hạn — bắt buộc `requestedExtensionDays` ∈ `1..90`) hoặc `"OVERRUN_EXPLANATION"` (giải trình sau khi đã quá hạn để mở khóa Checkout).
   - **`reasonCode` (bắt buộc — 6 mã chuẩn):**
     `WEATHER_ADVERSE` | `CUSTOMER_RESCHEDULE` | `EQUIPMENT_INCIDENT` | `AIRSPACE_RESTRICTION` | `SITE_ACCESS_BLOCKED` | `OTHER_VERIFIED`.
   - `reasonDescription`: `10..1000` ký tự; `evidenceSummary`: `5..300` ký tự; `evidenceReference` bắt buộc tồn tại thật trên MinIO và đúng prefix `tenantId/orderId` (giả mạo trả **`422 MANAGER_DEADLINE_EVIDENCE_INVALID`**).
3. **Xem lịch sử gia hạn/quá hạn của đơn:** `GET /{orderId}/deadline-overruns` → `ManagerDeadlineOverrunView[]`.

#### B. Phía System Admin (`/api/v3/system-admin/survey-orders`)

1. **Xem danh sách hồ sơ gia hạn/quá hạn của đơn:** `GET /{orderId}/deadline-overruns` → `ManagerDeadlineOverrunView[]`.
2. **Duyệt hoặc từ chối:** `POST /{orderId}/deadline-overruns/{overrunId}/decide` (`200 OK`)
   ```json
   {
     "approved": true,
     "reviewNote": "Đã xác minh cảnh báo thời tiết hợp lệ, đồng ý gia hạn thêm 3 ngày.",
     "approvedExtensionDays": 3
   }
   ```
   - `reviewNote`: bắt buộc `1..500` ký tự.
   - `approvedExtensionDays`: `1..180` (dùng khi `approved == true` trên `EXTENSION_REQUEST`; nếu bỏ trống sẽ lấy `requestedExtensionDays`; không dùng cho `OVERRUN_EXPLANATION`).
   - Nếu hồ sơ đã xử lý trước đó → trả `409 DEADLINE_OVERRUN_ALREADY_DECIDED`.
3. **Lấy pre-signed URL tạm thời xem tệp minh chứng (hết hạn 10 phút, `no-store`):** `GET /{orderId}/deadline-overruns/{overrunId}/evidence-url`
   - **Response `200 OK`:** `{ "url": "https://..." }`

### 6.5. 3 API Xem Lịch Manager (Admin điều phối & Manager tự xem)

#### 1) Bảng điều phối trạng thái & lịch Manager (System Admin)
`GET /api/v3/system-admin/managers/availability?pageNumber=1&pageSize=20&availability=BUSY&onlyAssignable=false&hasOverdueDeadline=true&search=...`

- **Query filters:** `availability` (`AVAILABLE` | `BUSY` | `UNAVAILABLE`), `onlyAssignable` (`bool`), `hasOverdueDeadline` (`bool`), `search` (tìm theo tên/email/SĐT).
- **Response `200 OK` (`PagedResult<ManagerAvailabilityBoardItem>`):**
```json
{
  "items": [
    {
      "managerProfileId": "019...",
      "userId": "019...",
      "fullName": "Trần Minh Quản Lý",
      "email": "manager@agridrone.vn",
      "phoneNumber": "0912345678",
      "profileStatus": "Active",
      "availability": "Busy",
      "canBeAssignedNewOrder": false,
      "assignmentBlockReason": "BUSY_WITH_OVERDUE_ORDER_PENDING_CHECKOUT",
      "activeAssignment": {
        "assignmentId": "019...",
        "orderId": "019...",
        "orderNumber": "ORD-20261209-001",
        "tenantName": "HTX Thanh Long Hàm Thuận Nam",
        "farmName": "Vườn Thanh Long Khu A",
        "serviceCode": "COMBO",
        "orderStatus": "AWAITING_INPUT_REVIEW",
        "assignmentStatus": "ACCEPTED",
        "assignedAt": "2026-12-09T03:00:00Z",
        "acceptedAt": "2026-12-09T03:15:00Z",
        "flightDeadlineDays": 3,
        "flightDeadlineStartAt": "2026-12-09T04:00:00Z",
        "canRequestExtension": true,
        "initialFlightDeadlineAt": "2026-12-12T16:59:59.999999Z",
        "currentFlightDeadlineAt": "2026-12-12T16:59:59.999999Z",
        "deadlineLocalDate": "2026-12-12",
        "deadlineTimeZoneId": "Asia/Ho_Chi_Minh",
        "daysRemaining": -1,
        "overdueDurationMinutes": 140,
        "isOverdue": true,
        "pendingOverrunRequestCount": 0,
        "approvedOverrunCount": 0,
        "canCheckout": false,
        "checkoutBlockReason": "MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED",
        "nextAppointmentStartAt": null,
        "nextAppointmentEndAt": null,
        "nextAppointmentStatus": null
      },
      "upcomingAppointments": []
    }
  ],
  "pageNumber": 1,
  "pageSize": 20,
  "totalCount": 1
}
```
- **Các giá trị chuẩn của `assignmentBlockReason`:**
  - `null` (khi `canBeAssignedNewOrder === true`)
  - `"PROFILE_SUSPENDED"`
  - `"PROFILE_UNAVAILABLE"`
  - `"BUSY_WITH_ACTIVE_ORDER_WITHIN_DEADLINE"`
  - `"BUSY_WITH_OVERDUE_ORDER_PENDING_CHECKOUT"`
- **Các giá trị chuẩn của `activeAssignment.checkoutBlockReason`:**
  - `null` (khi `canCheckout === true`)
  - `"MANAGER_ACCEPTANCE_REQUIRED"`
  - `"CAPTURE_IN_FLIGHT"`
  - `"ORDER_NOT_IN_POST_FLIGHT_STAGE"`
  - `"MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED"`

#### 2) Chi tiết lịch & lịch sử của 1 Manager (System Admin)
`GET /api/v3/system-admin/managers/{profileId}/schedule`
- Trả `ManagerScheduleDetail`: `{ summary, activeAssignmentOverruns, recentCompletedAssignments }` (tối đa 10 đơn đã checkout/đóng gần nhất kèm cờ `wasOverdue`).

#### 3) Lịch làm việc của bản thân Manager (System Manager)
`GET /api/v3/system-manager/survey-orders/my-schedule`
- Trả `MyManagerScheduleView`: `{ managerProfileId, profileStatus, availability, activeAssignment, upcomingAppointments, activeAssignmentOverruns, recentCompletedAssignments }`.

---

## 7. Sơ Đồ Luồng Chạy Tổng Thể (End-to-End Flows)

### 7.1. Luồng Khách Mới Gửi Đơn → Admin Duyệt → Kích Hoạt Tài Khoản (Waves 1–3)

```mermaid
sequenceDiagram
    actor Guest as Khách hàng mới
    participant FE as Frontend
    participant BE as Backend API
    actor Admin as System Admin

    Guest->>FE: Điền form yêu cầu khảo sát (KHÔNG nhập tenantCode, SĐT chuẩn VN)
    FE->>BE: POST /api/v3/public/survey-requests (Header: Idempotency-Key)
    alt Email đã là Owner / có lời mời chờ
        BE-->>FE: 409 SurveyRequest.EmailAlreadyBelongsToActiveTenantOwner
    else Email đang có đơn mở
        BE-->>FE: 409 SurveyRequest.OpenNewCustomerRequestAlreadyExists
    else Hợp lệ
        BE-->>FE: 201 Created (tenantCode: null, trackingToken: "trk_...")
        BE--)Guest: Email: Xác nhận tiếp nhận yêu cầu (Tiếng Việt)
    end

    Admin->>FE: Kiểm tra policy hạn bay + chọn Manager rảnh từ /managers/availability
    Admin->>FE: Xem chi tiết đơn (có duplicateCompanyWarning) & bấm Duyệt
    FE->>BE: POST /api/v3/system-admin/survey-requests/{id}/approve (kèm flightDeadlineDays tùy chọn)
    BE->>BE: Sinh TEN-... + Lưu presetFullName & presetPhone + Gán Manager sang BUSY + Lưu số ngày hạn bay
    BE-->>FE: 200 OK (surveyOrderId, orderNumber, flightDeadlineAt, flightDeadlineDays)
    BE--)Guest: Email: Yêu cầu được chấp nhận
    BE--)Guest: Email: Mời kích hoạt tài khoản Chủ doanh nghiệp

    Guest->>FE: Bấm link Gmail mở /accept-invitation?token=...
    FE->>BE: POST /api/auth/invitations/preview { token }
    BE-->>FE: presetFullName, presetPhone, requiresFullName=false, requiresPhone=false
    Guest->>FE: Chỉ cần nhập Mật khẩu & bấm Kích hoạt
    FE->>BE: POST /invitations/accept { token, password }
    BE-->>FE: 200 OK (Tạo tài khoản Owner với SĐT đã chuẩn hóa)
    BE--)Guest: Email: Chào mừng đến với AgriDrone
```

### 7.2. Bản Đồ Email & Thông Báo Web Xuyên Suốt Vòng Đời Đơn V3 (Wave 3)

```mermaid
flowchart TD
    A["1. Nộp yêu cầu khảo sát"] -->|"Email: survey-request-acknowledgement"| B{"2. Admin xét duyệt"}
    B -->|"Từ chối"| C["Email: survey-request-rejected"]
    B -->|"Chấp nhận"| D["Email: survey-request-approved (+ tenant-invitation nếu NewCustomer)"]
    D --> E["3. Manager Accept & đề xuất lịch bay"]
    E -->|"Email: survey-appointment-proposed (fallback applicant_email nếu chưa kích hoạt)"| F["4. Owner xác nhận lịch bay"]
    F -->|"Email: survey-appointment-updated (CONFIRMED_*)"| G["5. Thanh toán đặt cọc (SePay)"]
    G -->|"Đủ nghĩa vụ cọc (chỉ gửi 1 lần) - Email: survey-deposit-paid"| H["6. Thực hiện bay khảo sát"]
    H -->|"Hoãn preflight"| H1["Email: survey-appointment-updated (POSTPONED_PREFLIGHT) + Web Notice (OWNER)"]
    H -->|"Vắng mặt (No-show)"| H2["Email: survey-appointment-updated (NO_SHOW_*) + Web Notice (OWNER, + ADMIN nếu cần xem xét)"]
    H -->|"Lịch bay bệnh / Bay lại"| H3["Email: survey-appointment-proposed (bay lại miễn phí) hoặc survey-appointment-updated (DISEASE_CAPTURE_*)"]
    H -->|"Hoàn tất bay & duyệt kết quả"| I["7. Xuất hóa đơn quyết toán"]
    I -->|"Còn số tiền cần thanh toán - Email: survey-invoice-payment-due"| J["8. Thanh toán quyết toán & Mở khóa kết quả"]
    J -->|"Email: v3-survey-result-released + Web Notice (OWNER)"| K["9. Khiếu nại chất lượng (nếu có)"]
    K -->|"Admin duyệt / từ chối - Email: quality-refund-decided + Web Notice"| K1["Admin ghi nhận chuyển khoản hoàn tiền - Email: quality-refund-transferred + Web Notice"]
    D -.->|"Hủy đơn trước/sau bay"| X["Email: survey-order-cancelled"]
    X -.->|"Admin ghi nhận chuyển khoản hoàn cọc"| X1["Email: survey-cancellation-refunded"]
```

### 7.3. Vòng Đời Manager `BUSY`/`AVAILABLE`, Hard Gates Deadline & Checkout Hậu Kiểm (Waves 4–5)

```mermaid
flowchart TD
    S0["Admin cấu hình Policy hạn bay (POST /manager-flight-deadline-policies)"] --> S1["Admin duyệt đơn hoặc gán Manager AVAILABLE"]
    S1 -->|"Manager -> BUSY, Assignment -> ASSIGNED, chốt flightDeadlineDays"| S2{"Manager phản hồi đơn"}
    S2 -->|"POST .../decline (có lý do)"| S3["Assignment -> REJECTED, Manager -> AVAILABLE, Web Notice ADMIN"]
    S2 -->|"POST .../accept"| S4["Assignment -> ACCEPTED (Manager giữ BUSY)"]
    S4 --> C["Đề xuất lịch theo mùa vụ"]
    C --> D["Khách xác nhận lịch, tính hạn từ ngày hẹn"]
    D -->|"Đổi lịch trước giờ bắt đầu"| C
    D -->|"Đến giờ bắt đầu"| S5{"Đặt / đổi lịch bay / bay lại"}
    S5 -->|"Trong hạn (<= CurrentFlightDeadlineAt)"| S6["Cho phép đặt lịch & thực hiện bay"]
    S5 -->|"Vượt hạn -> 409 MANAGER_FLIGHT_DEADLINE_EXCEEDED"| S5A["Upload ảnh/PDF MinIO -> Gửi EXTENSION_REQUEST"]
    S5A -->|"Admin duyệt (POST .../decide)"| S5B["Tịnh tiến CurrentFlightDeadlineAt (giữ nguyên InitialFlightDeadlineAt)"]
    S5B --> S5
    S6 --> S7["Hoàn tất bay & chốt dữ liệu đầu vào (AWAITING_INPUT_REVIEW trở đi)"]
    S7 --> S8{"Manager bấm POST .../checkout"}
    S8 -->|"Chưa quá hạn"| S10["Assignment -> CHECKED_OUT, Manager -> AVAILABLE (giữ quyền review/hóa đơn đơn cũ)"]
    S8 -->|"Đã quá hạn & chưa có OVERRUN_EXPLANATION cho hạn hiện tại -> 409 MANAGER_DEADLINE_OVERRUN_EVIDENCE_REQUIRED"| S9["Upload minh chứng MinIO -> Gửi OVERRUN_EXPLANATION (PENDING_ADMIN_REVIEW)"]
    S9 --> S10
    S10 -.->|"Hồ sơ OVERRUN_EXPLANATION vào hàng đợi hậu kiểm"| S11["Admin hậu kiểm (APPROVED lý do chính đáng / REJECTED ghi nhận KPI - không khóa lại AVAILABLE)"]
```

---

## 8. Định Dạng Lỗi Chuẩn, Quy Ước JSON & Ghi Chú Triển Khai

### 8.1. Quy ước HTTP ProblemDetails

- **`400 Bad Request` (`errorCode: "validation_error"`)**: Lỗi validate dữ liệu đầu vào (DataAnnotation / FluentValidation), kèm dictionary `errors`.
- **`422 Unprocessable Entity`**: Lỗi quy tắc nghiệp vụ (`AppError.Validation`), đọc `errorCode` và `detail`.
- **`409 Conflict`**: Lỗi xung đột trạng thái, trùng dữ liệu, chưa cấu hình policy, vượt deadline hoặc stale `expectedOrderVersion` (`AppError.Conflict`), đọc `errorCode` và `detail`.

### 8.2. Lưu ý quy ước Serialization Enum vs String

- Mặc định toàn hệ thống dùng `JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false)` → mọi field kiểu Enum serialize/deserialize ở dạng **`SNAKE_CASE_UPPER`** (`"NEW_CUSTOMER"`, `"SUBMITTED"`, `"ASSIGNED"`, `"ACCEPTED"`, `"CHECKED_OUT"`, `"EXTENSION_REQUEST"`, `"OVERRUN_EXPLANATION"`, `"PENDING_ADMIN_REVIEW"`, `"APPROVED"`, `"REJECTED"`, `"AVAILABLE"`, `"BUSY"`, `"UNAVAILABLE"`).
- Ngoại lệ các DTO trả trường kiểu `string` từ `.ToString()`:
  - `ManagerOrderAssignmentActionView` (`/accept`, `/decline`, `/checkout`): `orderStatus`, `assignmentStatus`, `managerAvailability` trả **PascalCase** (`"Accepted"`, `"CheckedOut"`, `"Available"`, `"Busy"`).
  - `ManagerAvailabilityBoardItem` & `MyManagerScheduleView`: `profileStatus` (`"Active"`, `"Suspended"`) và `availability` (`"Available"`, `"Busy"`, `"Unavailable"`) trả **PascalCase**; còn các trường enum bên trong `activeAssignment`, `upcomingAppointments`, `activeAssignmentOverruns`, `recentCompletedAssignments` trả **`SNAKE_CASE_UPPER`**.
  - `SystemManagerProfileApiResponse` (`/api/system/managers*`): `status` và `availability` trả **`SNAKE_CASE_UPPER`** (`"ACTIVE"`, `"BUSY"`, `"AVAILABLE"`).

### 8.3. Chuỗi 5 Migration DB cần chạy trước khi FE kiểm thử

| Thứ tự | Tên Migration | Phạm vi |
|---|---|---|
| M1 | `20261209010000_IdentityTenantInvitationPresetContact` | Thêm `preset_full_name`, `preset_phone` trên `identity.tenant_invitations`. |
| M2 | `20261209020000_AutoGeneratedTenantCodeAndDuplicateGuards` | Thêm `normalized_name`, `normalized_tenant_name`, backfill tên chuẩn hóa, thêm unique index `ux_survey_requests_open_new_customer_email`. |
| M3 | `20261209030000_AddBusySystemManagerAvailabilityStatus` | Thêm giá trị `'BUSY'` vào PG enum `system.system_manager_availability_status` (chạy ngoài transaction). |
| M4 | `20261209040000_ManagerOrderAssignmentsAndCheckout` | Tạo bảng `survey.survey_order_manager_assignments` + 2 partial unique indexes khóa cứng 1 Manager = 1 đơn bận, thêm `current_manager_assignment_id`, backfill an toàn dữ liệu cũ. |
| M5 | `20261209050000_ManagerFlightDeadlinePolicyAndOverruns` | Tạo bảng `survey.manager_flight_deadline_policies` (unique `NULLS NOT DISTINCT` cho 1 bản active), `survey.manager_flight_deadline_overruns` và 6 cột deadline trên `survey_order_manager_assignments`. |

### 8.4. Cờ cấu hình môi trường (Fail-closed)

Trong `appsettings.json` gốc của repo, các cờ `PublicIntakeEnabled`, `SurveyPayments:Enabled`, `Email:Smtp:Enabled`, `RabbitMq:Enabled` vẫn giữ mặc định `false` và chỉ được bật qua biến môi trường trên server staging/demo cùng URL redirect `Identity:TenantInvitations:AcceptUrl`, `Identity:SystemManagerInvitations:AcceptUrl`, `Identity:PasswordReset:ResetUrl` trỏ đúng domain Frontend.
