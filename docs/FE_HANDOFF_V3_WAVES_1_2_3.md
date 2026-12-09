# AgriDrone V3 — Tài Liệu Bàn Giao Backend cho Frontend (Waves 1, 2 & 3)

> **Ngày cập nhật:** 2026-12-09  
> **Phạm vi bàn giao:** Hoàn tất **Wave 1, Wave 2 và Wave 3** trong kế hoạch chuẩn hóa nghiệp vụ V3 (nhánh `LongTH`).  
> **Trạng thái Backend:** Biên dịch sạch `.NET 10` (`0 Warning, 0 Error`), sẵn sàng để FE tích hợp và kiểm thử UI/API.  
> **Phạm vi chưa bàn giao ở tài liệu này:** **Wave 4** (Manager nhận/từ chối đơn, trạng thái `Busy`/`Available`, Checkout) và **Wave 5** (Cấu hình Deadline & bằng chứng vượt hạn) sẽ có tài liệu bàn giao riêng sau khi triển khai xong.

---

## 1. Tóm Tắt Nhanh & Checklist Việc Frontend Cần Làm

### 1.1. Ba nhóm thay đổi chính ở Backend

| Wave | Nội dung Backend đã hoàn thành | Tác động chính tới Frontend |
|---|---|---|
| **Wave 1** | Chuẩn hóa SĐT Việt Nam (`10–11` số, tự đổi `+84`/`84` → `0`, raw tối đa `15` ký tự); chuyển tiếp `applicantName` & `applicantPhone` từ đơn khách mới vào `TenantInvitation`; bắt buộc SĐT khi kích hoạt tài khoản chưa có SĐT; sửa validation `PUT /current/profile`; bổ sung `phone` vào hồ sơ System Manager. | Cập nhật màn **Kích hoạt lời mời Owner**, **Kích hoạt lời mời System Manager**, **Cập nhật hồ sơ**, **Danh sách/Chi tiết Manager** và rule validate input SĐT. |
| **Wave 2** | **Xóa `tenantCode`** khỏi form Public Intake V3; cho phép bỏ trống `tenantCode` khi Admin tạo Tenant; Backend tự sinh mã `TEN-...`; chặn trùng email đã là Owner / đang có lời mời / đang có đơn mở (`409`); trả cảnh báo trùng tên công ty cho màn duyệt của System Admin. | **Breaking Change** ở form gửi đơn công khai (`POST /api/v3/public/survey-requests`), xử lý mã lỗi `409` mới, hiển thị badge/panel cảnh báo trùng công ty trên màn Admin, và đổi ô `tenantCode` thành tùy chọn ở màn Admin tạo doanh nghiệp. |
| **Wave 3** | Việt hóa 100% toàn bộ hệ thống email (8 email cũ + 9 email trạng thái mới = **17 loại email tiếng Việt**, múi giờ `GMT+7`, định dạng `VNĐ`); tự động fallback gửi email cho khách `NewCustomer` ngay cả khi chưa kích hoạt tài khoản; bổ sung **2 web notification mới** (`SURVEY_APPOINTMENT_POSTPONED_PREFLIGHT`, `SURVEY_APPOINTMENT_NO_SHOW`). | **Không cần gọi API gửi email** (BE tự động chạy qua Outbox/RabbitMQ/SMTP). FE chỉ cần kiểm tra render chuông thông báo với 2 loại notice mới và xử lý an toàn khi `target === null`. |

### 1.2. Checklist hành động cho Frontend (theo mức độ ưu tiên)

- [ ] **[P0 — Breaking Change]** Xóa field `tenantCode` khỏi payload & UI form gửi yêu cầu khảo sát công khai (`POST /api/v3/public/survey-requests`) và giới hạn input `applicantPhone` từ `10` đến `15` ký tự.
- [ ] **[P0 — Breaking Change]** Cập nhật màn **Accept Tenant Invitation** (`/accept-invitation`) đọc 4 field mới từ `POST /api/auth/invitations/preview`: `presetFullName`, `presetPhone`, `requiresFullName`, `requiresPhone`. Nếu khách đi từ đơn `NewCustomer`, chỉ cần nhập **Mật khẩu** (có thể prefill sẵn Họ tên & SĐT cho khách xem/chỉnh nếu muốn).
- [ ] **[P0]** Cập nhật màn **Accept System Manager Invitation** (`/accept-system-manager-invitation`) đọc thêm `requiresPhone` từ `POST /api/auth/system-manager-invitations/preview` và bắt nhập SĐT chuẩn Việt Nam khi `requiresPhone === true`.
- [ ] **[P1]** Bổ sung xử lý 2 mã lỗi `409` mới trên form Public Intake (`SurveyRequest.EmailAlreadyBelongsToActiveTenantOwner` → gợi ý đăng nhập; `SurveyRequest.OpenNewCustomerRequestAlreadyExists` → gợi ý tra cứu tiến độ bằng mã `trk_...`) và 1 mã lỗi `409` lúc Admin duyệt (`SurveyApproval.ApplicantEmailAlreadyOwnsTenant`).
- [ ] **[P1]** Cập nhật màn hình Inbox & Chi tiết duyệt đơn của System Admin hiển thị cảnh báo trùng công ty từ `hasPotentialDuplicateCompany` và `duplicateCompanyWarning`.
- [ ] **[P1]** Cập nhật màn Admin tạo Tenant (`POST /api/system/tenants`): bỏ bắt buộc nhập `tenantCode` (gợi ý *"Để trống để hệ thống tự sinh mã TEN-..."*).
- [ ] **[P2]** Cập nhật màn Danh sách/Chi tiết System Manager hiển thị thêm trường `phone`; chuẩn hóa thông báo lỗi SĐT ở màn `PUT /current/profile`.
- [ ] **[P2]** Kiểm tra chuông thông báo (`GET /api/notifications`) xử lý an toàn trường hợp `target: null` (với thông báo `SURVEY_APPOINTMENT_NO_SHOW` gửi cho System Admin).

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

**Request:**
```json
{
  "token": "raw-invitation-token-from-email-query"
}
```

**Response `200 OK` (đã thêm 4 field mới ở cuối):**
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
| **Khách mới từ đơn khảo sát (`NewCustomer`)** | `true` | `false` | `false` | Hiện sẵn `presetFullName` & `presetPhone` (read-only hoặc cho phép chỉnh sửa nếu muốn); **chỉ bắt buộc nhập Mật khẩu (≥ 8 ký tự)**. |
| **Lời mời Owner thủ công từ Admin (`ProvisionTenantOwner`)** (user chưa có tài khoản) | `true` | `true` | `true` | Bắt buộc nhập đủ **Họ tên**, **SĐT (chuẩn VN)** và **Mật khẩu (≥ 8 ký tự)**. |
| **User đã có tài khoản và đã có SĐT** | `false` | `false` | `false` | Không cần nhập mật khẩu/họ tên/SĐT — chỉ hiện nút **"Xác nhận tham gia doanh nghiệp"**. |
| **User đã có tài khoản nhưng bị thiếu SĐT** | `false` | `false` | `true` (hoặc `false` nếu có `presetPhone`) | Nếu `requiresPhone === true`: bắt buộc nhập thêm ô **SĐT** rồi bấm xác nhận. Nếu `requiresPhone === false`: BE tự điền `presetPhone` vào hồ sơ. |

*(Lưu ý edge case dữ liệu cũ: nếu một đơn `NewCustomer` cũ trong DB có SĐT quốc tế không thuộc chuẩn VN, lúc Admin duyệt BE sẽ bỏ qua `presetPhone` thành `null` để không crash duyệt đơn; khi đó preview trả `requiresPhone: true` để khách tự nhập lại SĐT VN hợp lệ lúc kích hoạt.)*

#### Bước 2 — Chấp nhận lời mời: `POST /invitations/accept` (`AllowAnonymous`)

> **Lưu ý route:** Controller đặt `[HttpPost("/invitations/accept")]` (không có prefix `/api/auth`), giữ nguyên như trước.

**Request:**
```json
{
  "token": "raw-invitation-token",
  "password": "StrongPassword@123",
  "fullName": null,
  "phone": null
}
```
- Khi khách đi từ đơn `NewCustomer`, gửi `{ "token": "...", "password": "..." }` (để `fullName` & `phone` là `null` hoặc omit) sẽ tự động lấy `presetFullName` và `presetPhone` đã lưu trong lời mời.
- Nếu khách có nhập `fullName` hoặc `phone` mới trong form, BE sẽ ưu tiên giá trị mới (sau khi kiểm tra hợp lệ & chuẩn hóa SĐT VN).

**Mã lỗi liên quan (Wave 1):**

| HTTP | `errorCode` | Nguyên nhân |
|---|---|---|
| `400` | `validation_error` | `phone` (nếu có truyền) vượt 15 ký tự hoặc không đúng định dạng SĐT VN; `password` < 8 ký tự; `fullName` > 150 ký tự. |
| `422` | `TenantInvitation.RegistrationDetailsRequired` | Tài khoản mới nhưng thiếu `password` (≥ 8 ký tự) hoặc thiếu cả `fullName` lẫn `presetFullName`. |
| `422` | `TenantInvitation.PhoneNumberRequired` | Thiếu cả `phone` lẫn `presetPhone` (hoặc user cũ chưa có SĐT). |
| `422` | `TenantInvitation.InvalidPhoneNumber` | SĐT không hợp lệ theo chuẩn VN 10–11 chữ số. |
| `422` | `TenantInvitation.InvalidOrExpired` | Token không hợp lệ, hết hạn hoặc đã dùng. |
| `409` | `TenantInvitation.UserInactive` | Tài khoản tương ứng đang bị khóa/vô hiệu hóa. |

### 2.3. Kích hoạt lời mời System Manager & Hồ sơ Manager

> **Deep-link mặc định trong email:** `{Identity:SystemManagerInvitations:AcceptUrl}?token={rawToken}` (mặc định `https://agridrone.vn/accept-system-manager-invitation?token=...`).

#### Bước 1 — Preview: `POST /api/auth/system-manager-invitations/preview` (`AllowAnonymous`)

**Response `200 OK` (đã thêm `requiresPhone`):**
```json
{
  "maskedEmail": "mg***@agridrone.vn",
  "role": "SYSTEM_MANAGER",
  "expiresAt": "2026-12-10T10:00:00Z",
  "requiresAccountCreation": true,
  "requiresPhone": true
}
```
- `requiresPhone` là `true` khi `user == null` hoặc user đã tồn tại nhưng `user.Phone` đang trống.

#### Bước 2 — Chấp nhận: `POST /api/auth/system-manager-invitations/accept` (`AllowAnonymous`)

**Request:**
```json
{
  "token": "raw-manager-invitation-token",
  "password": "ManagerPassword@123",
  "fullName": "Trần Minh Quản Lý",
  "phone": "0912345678"
}
```
- Bắt buộc `phone` chuẩn VN khi `requiresPhone === true`.

**Mã lỗi mới:**
- `400 validation_error`: `phone` vượt 15 ký tự hoặc sai chuẩn VN.
- `422 SystemManagerInvitation.PhoneNumberRequired`: Thiếu SĐT khi kích hoạt.
- `422 SystemManagerInvitation.InvalidPhoneNumber`: SĐT không hợp lệ chuẩn VN 10–11 chữ số.

#### Hiển thị thêm `phone` trên danh sách & chi tiết System Manager

Các endpoint của System Admin:
- `GET /api/system/managers`
- `GET /api/system/managers/{profileId}`

**Item `SystemManagerProfileApiResponse` (đã thêm `phone`):**
```json
{
  "id": "019...",
  "userId": "019...",
  "email": "manager@agridrone.vn",
  "fullName": "Trần Minh Quản Lý",
  "status": "ACTIVE",
  "availability": "AVAILABLE",
  "version": 1,
  "phone": "0912345678"
}
```
*(Ghi chú: `phone` là `string | null` để tương thích với các tài khoản cũ trước khi nâng cấp.)*

### 2.4. Cập nhật hồ sơ người dùng (`PUT /current/profile`)

> **Route:** `PUT /current/profile` (`Authorize` — không có prefix `/api/users`).

**Request:**
```json
{
  "name": "Nguyễn Văn An",
  "phone": "+84 901 234 567"
}
```
- Đã sửa bug validator cũ (message báo lỗi nhầm và không kiểm tra định dạng SĐT): nay bắt buộc `phone` không rỗng, tối đa 15 ký tự raw, hợp lệ theo chuẩn VN (`400 validation_error`), và tự động chuẩn hóa về dạng `0xxxxxxxxx` / `0xxxxxxxxxx` trước khi lưu DB.

---

## 3. Chi Tiết Wave 2 — Bỏ Nhập `tenantCode`, Tự Sinh `TEN-...` & Chống Trùng Công Ty

### 3.1. Form gửi yêu cầu khảo sát công khai (`POST /api/v3/public/survey-requests`) — BREAKING CHANGE

**Headers bắt buộc:**
- `Idempotency-Key`: chuỗi không rỗng, tối đa 100 ký tự (FE nên sinh UUID v4 theo phiên submit; nếu mạng lỗi/timeout và user bấm thử lại cho cùng form thì **gửi lại đúng `Idempotency-Key` cũ**).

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

**Thay đổi validation & response:**
- **Bỏ hoàn toàn `tenantCode`** khỏi request body (nếu FE cũ còn gửi thừa, trường đó bị bỏ qua và không còn nằm trong fingerprint idempotency).
- **`applicantPhone`:** `StringLength(15, MinimumLength = 10)` và bắt buộc đúng chuẩn SĐT Việt Nam (`PhoneNumberNormalizer`).
- **Response `201 Created`:** trường `tenantCode` nay là `string | null` và luôn trả **`null`** ở bước mới tiếp nhận (chỉ được gán mã `TEN-...` sau khi System Admin duyệt yêu cầu):

```json
{
  "id": "019...",
  "requestNumber": "SRQ-20261209-...",
  "tenantCode": null,
  "tenantName": "HTX Thanh Long Hàm Thuận Nam",
  "kind": "NEW_CUSTOMER",
  "status": "SUBMITTED",
  "trackingToken": "trk_...",
  "indicativeQuote": {
    "...": "..."
  },
  "createdAt": "2026-12-09T10:30:00Z"
}
```

**Hành vi Idempotency & Mã lỗi chống trùng mới:**

| HTTP | `errorCode` | Khi nào xảy ra | Gợi ý xử lý trên FE |
|---|---|---|---|
| `201` (replay) | — | Retry với **cùng `Idempotency-Key`** và **cùng dữ liệu** | Trả về đúng kết quả lần đầu (kèm `trackingToken`), không báo lỗi trùng email. |
| `409` | `SurveyRequest.IdempotencyPayloadMismatch` | Dùng lại `Idempotency-Key` cũ nhưng đã sửa nội dung form | Sinh `Idempotency-Key` mới mỗi khi user sửa lại form sau khi đã gửi thành công, hoặc thông báo tải lại trang. |
| `409` | `SurveyRequest.EmailAlreadyBelongsToActiveTenantOwner` | Email đã là **Chủ doanh nghiệp đang hoạt động** hoặc **đang có lời mời Owner chờ kích hoạt** | Hiển thị thông báo: *"Email này đã thuộc một doanh nghiệp trên hệ thống hoặc đang chờ kích hoạt tài khoản. Vui lòng kiểm tra email kích hoạt hoặc đăng nhập để gửi yêu cầu cho vườn mới."* kèm nút **Đăng nhập**. |
| `409` | `SurveyRequest.OpenNewCustomerRequestAlreadyExists` | Email đang có một đơn `NEW_CUSTOMER` khác đang mở (`SUBMITTED` hoặc `UNDER_REVIEW`) | Hiển thị thông báo: *"Email này hiện đang có một yêu cầu khảo sát chờ xét duyệt."* kèm nút dẫn sang màn **Tra cứu tiến độ (`POST /api/v3/public/survey-requests/track`)**. |
| `409` | `SurveyRequest.PublicIntakeDisabled` | Cờ `PublicIntakeEnabled` đang tắt trên cấu hình server | Thông báo cổng tiếp nhận công khai đang tạm đóng. |

*(Lưu ý: nếu đơn cũ của email đó đã bị **Từ chối (`REJECTED`)**, khách hàng được phép nộp lại đơn mới bằng email đó bình thường.)*

### 3.2. Cảnh báo trùng tên công ty & Tự sinh `TEN-...` trên màn duyệt của System Admin

Để hỗ trợ System Admin phát hiện trường hợp một doanh nghiệp nộp nhiều đơn với các email khác nhau (cùng tên công ty, bỏ qua sự khác biệt hoa/thường, khoảng trắng thừa, chuẩn Unicode NFC), Backend bổ sung thông tin cảnh báo ở 2 API đọc của Admin:

#### 1) Danh sách yêu cầu khảo sát: `GET /api/system-admin/survey-requests`

Mỗi item (`SurveyRequestInboxItemApiResponse`) có thêm 1 cờ mới:
```json
{
  "id": "019...",
  "requestNumber": "SRQ-20261209-...",
  "kind": "NEW_CUSTOMER",
  "status": "SUBMITTED",
  "tenantId": null,
  "tenantCode": null,
  "tenantName": "HTX Thanh Long Hàm Thuận Nam",
  "farmName": "Vườn Thanh Long Khu A",
  "hasPotentialDuplicateCompany": true
}
```
- FE hiển thị badge cảnh báo màu vàng (vd: *"Có thể trùng công ty"*) khi `hasPotentialDuplicateCompany === true` (chỉ bật đối với các đơn `NEW_CUSTOMER` đang ở trạng thái `SUBMITTED` hoặc `UNDER_REVIEW`).
- Với các đơn `NEW_CUSTOMER` chưa duyệt, `tenantCode` là `null` → FE hiển thị `"-"` hoặc *"Tự sinh khi duyệt"* thay vì chuỗi rỗng.

#### 2) Chi tiết yêu cầu khảo sát: `GET /api/system-admin/survey-requests/{requestId}`

Response (`SurveyRequestDetailApiResponse`) có thêm trường `duplicateCompanyWarning` (có giá trị cho `NEW_CUSTOMER` đang `SUBMITTED`/`UNDER_REVIEW`; là `null` hoặc `hasPotentialDuplicate: false` ở các trường hợp khác):
```json
{
  "id": "019...",
  "requestNumber": "SRQ-20261209-...",
  "kind": "NEW_CUSTOMER",
  "status": "UNDER_REVIEW",
  "tenantCode": null,
  "tenantName": "HTX Thanh Long Hàm Thuận Nam",
  "applicantName": "Nguyễn Văn An",
  "applicantEmail": "an.nguyen@example.com",
  "applicantPhone": "0901234567",
  "duplicateCompanyWarning": {
    "hasPotentialDuplicate": true,
    "matchingTenants": [
      {
        "tenantId": "019...",
        "code": "TEN-019B0F3A12C44E8890AB",
        "name": "HTX Thanh Long Hàm Thuận Nam",
        "status": "ACTIVE"
      }
    ],
    "matchingRequests": [
      {
        "requestId": "019...",
        "requestNumber": "SRQ-20261208-0002",
        "tenantName": "  HTX  Thanh Long  Hàm Thuận Nam ",
        "applicantEmail": "other@example.com",
        "status": "APPROVED",
        "createdAt": "2026-12-08T08:15:00Z"
      }
    ]
  }
}
```
- **Lưu ý UX:** `duplicateCompanyWarning` là **cảnh báo tham khảo (soft warning)** — không khóa cứng nút Duyệt vì có thể có 2 hộ/HTX trùng tên ở hai nơi khác nhau. FE nên hiển thị một banner cảnh báo rõ ràng liệt kê `matchingTenants` và `matchingRequests` để Admin gọi xác minh trước khi bấm Duyệt hoặc Từ chối.

#### 3) Duyệt yêu cầu khảo sát V3: `POST /api/v3/system-admin/survey-requests/{requestId}/approve`

- Khi Admin duyệt đơn `NewCustomer`:
  1. BE kiểm tra lại lần cuối email người nộp đơn (chống race condition nếu email vừa trở thành Owner trong lúc chờ duyệt). Nếu trùng → trả **`409 SurveyApproval.ApplicantEmailAlreadyOwnsTenant`**.
  2. BE tự sinh mã doanh nghiệp dạng `TEN-<20 ký tự hex viết hoa>` (tổng 24 ký tự), tạo Tenant mới và ghi ngược `tenantCode` vào `survey_requests`.
  3. BE tự tạo lời mời Owner mang sẵn `presetFullName = applicantName` & `presetPhone = applicantPhone` (nếu hợp lệ chuẩn VN).
  4. BE đồng thời phát **2 email tiếng Việt**: email **Chấp nhận yêu cầu khảo sát** (`survey-request-approved`) và email **Mời kích hoạt tài khoản Chủ doanh nghiệp** (`tenant-invitation`).

### 3.3. Admin tạo doanh nghiệp thủ công (`POST /api/system/tenants`)

**Request (`CreateTenantRequest`):**
```json
{
  "tenantCode": null,
  "tenantName": "Công ty TNHH Nông Nghiệp Xanh"
}
```
- `tenantCode` nay là **không bắt buộc (`string | null`)**.
  - Nếu bỏ trống hoặc `null`: BE tự sinh mã `TEN-...` (tự retry tối đa 3 lần nếu va chạm).
  - Nếu có truyền: tối đa 50 ký tự, BE giữ mã Admin nhập.
- **Response `201 Created` (`CreateTenantResponse`):** luôn trả mã thực tế trong trường `code`:
```json
{
  "tenantId": "019...",
  "code": "TEN-019B0F3A12C44E8890AB",
  "name": "Công ty TNHH Nông Nghiệp Xanh",
  "status": "ACTIVE",
  "createdAt": "2026-12-09T11:00:00Z"
}
```

---

## 4. Chi Tiết Wave 3 — Email Tiếng Việt 100% & Thông Báo Web (Chuông / SSE)

### 4.1. Nguyên tắc hoạt động của hệ thống Email (FE không cần gọi API riêng)

- Toàn bộ email đều được Backend đẩy vào **Outbox** trong cùng transaction nghiệp vụ → RabbitMQ worker xử lý → gửi qua SMTP (MailKit).
- **100% nội dung là tiếng Việt có dấu chuẩn**, dùng layout HTML thống nhất (kèm bản Plain Text), định dạng:
  - Thời gian: **`HH:mm ngày dd/MM/yyyy (GMT+7)`** (múi giờ `Asia/Ho_Chi_Minh`).
  - Tiền tệ: **`#,##0 VNĐ`** (dấu `.` phân tách hàng nghìn, ví dụ `500.000 VNĐ`).
- **Đảm bảo không rớt email cho khách hàng mới chưa kích hoạt tài khoản:** Với mọi email phát sinh theo đơn hàng (`SurveyOrder`), nếu Tenant chưa có Owner active (khách `NewCustomer` chưa bấm link kích hoạt), Backend tự động fallback gửi về `survey_requests.applicant_email` (và nếu vẫn trống thì fallback sang `tenant_invitations` đang `PENDING`).

### 4.2. Danh sách đầy đủ 17 loại Email tiếng Việt đang hoạt động

#### A. 8 email hiện có đã được Việt hóa 100%

| # | Template / Loại | Thời điểm kích hoạt (Backend) | Người nhận |
|---|---|---|---|
| 1 | `tenant-invitation` | Admin duyệt đơn `NewCustomer` hoặc Admin gọi `POST /api/system/tenants/{tenantId}/owner-provisionings` | Email được mời làm **Chủ doanh nghiệp** (kèm link `/accept-invitation?token=...`) |
| 2 | `tenant-welcome` | Khách hoàn tất `POST /invitations/accept` | Chủ doanh nghiệp vừa kích hoạt tài khoản (hiển thị vai trò *"Chủ doanh nghiệp"*) |
| 3 | System Manager Invitation | Admin gọi `POST /api/system/managers/invitations` | Email được mời làm **Quản lý hệ thống** (kèm link `/accept-system-manager-invitation?token=...`) |
| 4 | Password Reset | Người dùng gọi quên mật khẩu (`POST /api/auth/forgot-password`) | Người dùng yêu cầu đặt lại mật khẩu (kèm link `/reset-password?token=...`) |
| 5 | `survey-request-acknowledgement` | Khách gửi đơn khảo sát thành công (`NewCustomer`, `ExistingTenantNewFarm`, `ExistingFarmSurvey`) | Người nộp đơn (kèm mã đơn, loại dịch vụ, tên vườn) |
| 6 | `survey-request-rejected` | Admin gọi `POST /api/system-admin/survey-requests/{requestId}/reject` | Người nộp đơn (kèm lý do từ chối) |
| 7 | `v3-survey-result-released` | Hệ thống mở khóa / phát hành kết quả khảo sát V3 sau khi thanh toán quyết toán đủ | Chủ doanh nghiệp (kèm thông tin phạm vi kết quả, thời hạn khiếu nại) |
| 8 | *(Tương thích mở rộng)* | `v3-survey-result-released` hỗ trợ cả bản ghi cũ lẫn biến mới (tên vườn, dịch vụ, số đơn) | Chủ doanh nghiệp |

#### B. 9 template email trạng thái mới (Wave 3)

| # | `templateKey` | Sự kiện kích hoạt | Nội dung chính khách nhận được |
|---|---|---|---|
| 1 | `survey-request-approved` | Admin duyệt đơn (`POST /api/v3/system-admin/survey-requests/{requestId}/approve`) | Xác nhận yêu cầu đã được duyệt, mã đơn hàng `ORD-...`, dịch vụ, tên vườn, mức tiền đặt cọc; nếu là `NewCustomer` có nhắc kiểm tra thêm email kích hoạt tài khoản. |
| 2 | `survey-appointment-proposed` | Manager đề xuất lịch bay (`POST .../capture-appointments`) hoặc tạo lịch **bay lại miễn phí** do lỗi chất lượng | Khung giờ dự kiến (GMT+7), đánh dấu rõ nếu là bay lại miễn phí, hướng dẫn khách vào hệ thống xác nhận lịch. |
| 3 | `survey-appointment-updated` | 5 mốc cập nhật lịch bay:<br>• Khách xác nhận lịch (`CONFIRMED_AWAITING_DEPOSIT` / `CONFIRMED_READY`)<br>• Hoãn bay do preflight (`POSTPONED_PREFLIGHT`)<br>• Ghi nhận vắng mặt (`NO_SHOW_RESCHEDULE` / `NO_SHOW_ADMIN_REVIEW`)<br>• Lên lịch / đổi lịch / bay lại khảo sát bệnh (`DISEASE_CAPTURE_SCHEDULED`, `DISEASE_CAPTURE_RESCHEDULED`) | Trạng thái đơn hiện tại (tiếng Việt), khung giờ lịch bay (GMT+7), lý do (nếu có) và bước tiếp theo (đặt cọc / chờ lên lịch mới / chuẩn bị đón đội bay). |
| 4 | `survey-deposit-paid` | Callback thanh toán hoàn tất nghĩa vụ đặt cọc (`DEPOSIT_OBLIGATION_SATISFIED` — không gửi trùng nếu có chuyển thừa) | Xác nhận đã ghi nhận đủ tổng tiền đặt cọc (`VNĐ`), mã tham chiếu giao dịch, trạng thái đơn chuyển sang *"Sẵn sàng bay khảo sát"*. |
| 5 | `survey-invoice-payment-due` | Phát hành hóa đơn quyết toán V3 còn số tiền cần thanh toán (`remainingAmount > 0`) | Số hóa đơn, số trụ đã xác minh, đơn giá, tổng tiền, số tiền đã đặt cọc, **số tiền còn lại cần thanh toán** để mở khóa kết quả. |
| 6 | `survey-order-cancelled` | Đơn khảo sát V3 bị hủy (do Chủ doanh nghiệp hủy hoặc System Admin hủy/quyết định hủy) | Mã đơn, lý do hủy, số tiền hoàn lại (nếu được hoàn) hoặc thông báo giữ cọc theo chính sách. |
| 7 | `survey-cancellation-refunded` | System Admin ghi nhận đã chuyển khoản hoàn tiền hủy đơn | Số tiền đã hoàn (`VNĐ`), mã tham chiếu chuyển khoản ngân hàng, thời điểm ghi nhận (GMT+7). |
| 8 | `quality-refund-decided` | System Admin duyệt (`APPROVED`) hoặc từ chối (`REJECTED`) hồ sơ khiếu nại hoàn tiền chất lượng | Mã hồ sơ khiếu nại, kết quả quyết định, số tiền duyệt hoàn (nếu duyệt) và lý do quyết định. |
| 9 | `quality-refund-transferred` | System Admin ghi nhận đã chuyển khoản hoàn tiền khiếu nại chất lượng | Mã hồ sơ khiếu nại, số tiền đã chuyển (`VNĐ`), mã giao dịch ngân hàng, thời điểm chuyển (GMT+7). |

### 4.3. Cập nhật Thông báo Web (Chuông & SSE)

Các API thông báo giữ nguyên đường dẫn và cấu trúc:
- `GET /api/notifications?pageSize=20&unreadOnly=false&cursor=...`
- `GET /api/notifications/unread-count`
- `GET /api/notifications/stream` (SSE báo tín hiệu làm mới inbox)
- `PATCH /api/notifications/{notificationId}/read`
- `POST /api/notifications/read-all`

**Cấu trúc item `WebNotificationItem`:**
```json
{
  "id": "019...",
  "title": "Lịch bay tạm hoãn trước khi bay",
  "message": "Lịch bay được hoãn do điều kiện trước khi bay chưa đảm bảo. Lý do: Gió giật cấp 6.",
  "farmName": "Vườn Thanh Long Khu A",
  "createdAt": "2026-12-09T10:15:00Z",
  "isRead": false,
  "target": {
    "type": "SURVEY_ORDER",
    "orderId": "019..."
  }
}
```

**2 loại thông báo web mới được bổ sung ở Wave 3:**

| Sự kiện | Đối tượng nhận | Tiêu đề (Tiếng Việt) | `target` trả về cho FE |
|---|---|---|---|
| **Manager hoãn bay do kiểm tra preflight không đạt** (`SURVEY_APPOINTMENT_POSTPONED_PREFLIGHT`) | `OWNER` (Chủ doanh nghiệp) | `"Lịch bay tạm hoãn trước khi bay"` | `{ "type": "SURVEY_ORDER", "orderId": "<uuid>" }` → Điều hướng sang trang chi tiết đơn khảo sát của Owner. |
| **Ghi nhận khách vắng mặt — được dời lịch** (`SURVEY_APPOINTMENT_NO_SHOW`, `FreeReschedule`) | `OWNER` | `"Ghi nhận vắng mặt tại lịch bay"` | `{ "type": "SURVEY_ORDER", "orderId": "<uuid>" }` |
| **Ghi nhận khách vắng mặt — cần Admin xem xét** (`SURVEY_APPOINTMENT_NO_SHOW`, `AdminReviewRequired`) | `OWNER` **và** `ADMIN` | `"Ghi nhận vắng mặt tại lịch bay"` | • Với `OWNER`: `{ "type": "SURVEY_ORDER", "orderId": "<uuid>" }`<br>• Với `ADMIN`: **`null`** *(FE lưu ý kiểm tra `item.target != null` trước khi gắn sự kiện click điều hướng, đồng nhất với thông báo `SURVEY_CANCELLATION_DECISION_REQUIRED` hiện có)*. |

---

## 5. Sơ Đồ Luồng Chạy Tổng Thể (End-to-End Flows)

### 5.1. Luồng Khách Hàng Mới Gửi Đơn → Admin Duyệt → Kích Hoạt Tài Khoản (Wave 1 + Wave 2 + Wave 3)

```mermaid
sequenceDiagram
    actor Guest as Khách hàng mới (Web)
    participant FE as Frontend
    participant BE as Backend API
    actor Admin as System Admin

    Guest->>FE: Điền form yêu cầu khảo sát (KHÔNG nhập tenantCode, nhập SĐT VN)
    FE->>BE: POST /api/v3/public/survey-requests (Header: Idempotency-Key)
    alt Email đã là Owner / có lời mời chờ
        BE-->>FE: 409 SurveyRequest.EmailAlreadyBelongsToActiveTenantOwner
        FE-->>Guest: Gợi ý kiểm tra email kích hoạt hoặc Đăng nhập
    else Email đang có đơn mở
        BE-->>FE: 409 SurveyRequest.OpenNewCustomerRequestAlreadyExists
        FE-->>Guest: Gợi ý tra cứu tiến độ bằng mã trk_...
    else Hợp lệ
        BE-->>FE: 201 Created (tenantCode: null, trackingToken: "trk_...")
        BE--)Guest: Email 1: Xác nhận tiếp nhận yêu cầu (Tiếng Việt)
    end

    Admin->>FE: Mở danh sách yêu cầu khảo sát
    FE->>BE: GET /api/system-admin/survey-requests
    BE-->>FE: Danh sách kèm cờ hasPotentialDuplicateCompany
    Admin->>FE: Xem chi tiết đơn
    FE->>BE: GET /api/system-admin/survey-requests/{id}
    BE-->>FE: Chi tiết kèm duplicateCompanyWarning (matchingTenants & matchingRequests)
    Admin->>FE: Chuyển UnderReview & bấm Duyệt đơn
    FE->>BE: POST /api/v3/system-admin/survey-requests/{id}/approve
    BE->>BE: Check lại email + Tự sinh TEN-... + Lưu presetFullName & presetPhone vào Invitation
    BE-->>FE: 200 OK (surveyOrderId, orderNumber, tenantId, ownerInvitationId)
    BE--)Guest: Email 2: Yêu cầu khảo sát đã được chấp nhận (kèm mã đơn & mức cọc)
    BE--)Guest: Email 3: Mời kích hoạt tài khoản Chủ doanh nghiệp (link /accept-invitation?token=...)

    Guest->>FE: Bấm link trong Gmail mở /accept-invitation?token=...
    FE->>BE: POST /api/auth/invitations/preview { token }
    BE-->>FE: presetFullName, presetPhone, requiresFullName=false, requiresPhone=false
    FE-->>Guest: Hiển thị sẵn Họ tên & SĐT, chỉ yêu cầu đặt Mật khẩu
    Guest->>FE: Nhập Mật khẩu & bấm Kích hoạt
    FE->>BE: POST /invitations/accept { token, password }
    BE-->>FE: 200 OK (Tạo User + Membership Owner với SĐT đã chuẩn hóa)
    BE--)Guest: Email 4: Chào mừng đến với AgriDrone (vai trò Chủ doanh nghiệp)
```

### 5.2. Bản Đồ Email & Thông Báo Web Xuyên Suốt Vòng Đời Đơn V3 (Wave 3)

```mermaid
flowchart TD
    A["1. Nộp yêu cầu khảo sát"] -->|"Email: survey-request-acknowledgement"| B{"2. Admin xét duyệt"}
    B -->|"Từ chối"| C["Email: survey-request-rejected"]
    B -->|"Chấp nhận"| D["Email: survey-request-approved (+ tenant-invitation nếu NewCustomer)"]
    D --> E["3. Manager đề xuất lịch bay"]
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

---

## 6. Định Dạng Lỗi Chuẩn & Ghi Chú Triển Khai

### 6.1. Quy ước mã HTTP lỗi từ Backend

Mọi API đều trả `application/problem+json` theo chuẩn ProblemDetails:

- **`400 Bad Request` (`errorCode: "validation_error"`)**: Lỗi validate dữ liệu đầu vào (DataAnnotation / FluentValidation), có kèm object `errors` theo từng field:
  ```json
  {
    "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
    "title": "Validation error",
    "status": 400,
    "detail": "One or more validation errors occurred.",
    "errorCode": "validation_error",
    "errors": {
      "phone": ["Phone number must be a valid Vietnamese number (10 to 11 digits)."]
    },
    "traceId": "..."
  }
  ```
- **`422 Unprocessable Entity`**: Lỗi quy tắc nghiệp vụ (`AppError.Validation`), đọc `errorCode` và `detail` (ví dụ `TenantInvitation.PhoneNumberRequired`, `SystemManagerInvitation.InvalidPhoneNumber`).
- **`409 Conflict`**: Lỗi xung đột trạng thái / trùng dữ liệu / version cũ (`AppError.Conflict`), đọc `errorCode` và `detail` (ví dụ `SurveyRequest.EmailAlreadyBelongsToActiveTenantOwner`, `SurveyRequest.OpenNewCustomerRequestAlreadyExists`, `SurveyApproval.ApplicantEmailAlreadyOwnsTenant`).

### 6.2. Ghi chú hạ tầng / cấu hình môi trường

- **Migrations mới cần áp dụng trên DB trước khi FE test:**
  1. `20261209010000_IdentityTenantInvitationPresetContact` (thêm `preset_full_name`, `preset_phone` trên `identity.tenant_invitations`).
  2. `20261209020000_AutoGeneratedTenantCodeAndDuplicateGuards` (thêm `normalized_name`, `normalized_tenant_name`, backfill dữ liệu cũ, thêm unique index `ux_survey_requests_open_new_customer_email`).
- **Cờ an toàn mặc định (`appsettings.json`):** Trong cấu hình gốc của repo, các cờ `PublicIntakeEnabled`, `SurveyPayments:Enabled`, `Email:Smtp:Enabled`, `RabbitMq:Enabled` vẫn giữ mặc định `false` (fail-closed) và chỉ được bật qua biến môi trường trên server staging/demo (`docker-compose` / `.env` server) cùng URL redirect `Identity:TenantInvitations:AcceptUrl`, `Identity:SystemManagerInvitations:AcceptUrl`, `Identity:PasswordReset:ResetUrl` trỏ đúng domain Frontend.
