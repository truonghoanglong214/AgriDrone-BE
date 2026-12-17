# AgriDrone — Tài liệu Tích hợp API Backend dành cho Frontend (Web / Mobile)

> **Môi trường:** Live AWS Lightsail Demo (Singapore `ap-southeast-1`, Public IP: `13.229.94.2`)  
> **Phiên bản Backend:** .NET 10, Clean Architecture, PostgreSQL 17 + PostGIS 3.5  
> **Cập nhật lần cuối:** 2026-12-03  
> **Trạng thái:** Production stack (`caddy`, `api`, `postgres`, `rabbitmq`, `redis`, `minio`, `metashape-service`) đang UP & HEALTHY; SePay Payment & Gmail SMTP đã bật.

---

## 1. Thông tin Kết nối & Base URLs

Toàn bộ dịch vụ Backend chạy sau Caddy Reverse Proxy với chứng chỉ **HTTPS SSL hợp lệ tự động**:

| Mục đích | URL | Ghi chú |
|---|---|---|
| **Frontend Domain** | `https://agridrone.cloud` | Domain Frontend đang được mở CORS & cấu hình SePay/Email redirect |
| **API Base URL** | `https://agridrone-api.duckdns.org` | Điểm truy cập chính cho mọi API RESTful (qua Caddy -> `api:8080`) |
| **Media / S3 Storage URL** | `https://agridrone-media.duckdns.org` | Máy chủ lưu trữ ảnh flycam, bản đồ trắc địa (qua Caddy -> `minio:9000`, chặn `/minio/ui*` và `/minio/admin*`) |
| **Health Check (Liveness)** | `https://agridrone-api.duckdns.org/health/live` | Trả về `Healthy` (HTTP 200) |
| **Health Check (Readiness)** | `https://agridrone-api.duckdns.org/health/ready` | Kiểm tra kết nối DB, RabbitMQ, Redis |
| **Health Check (Storage)** | `https://agridrone-api.duckdns.org/health/minio` | Kiểm tra MinIO Object Storage |

---

## 2. File Cấu hình Môi trường Frontend (`.env`)

Tùy vào công nghệ Frontend mà bạn đang sử dụng, hãy copy cấu hình tương ứng vào thư mục root của dự án FE:

### Dành cho React (Vite): `.env.production` hoặc `.env.local`
```ini
VITE_API_BASE_URL=https://agridrone-api.duckdns.org
VITE_MEDIA_BASE_URL=https://agridrone-media.duckdns.org
VITE_APP_ENV=production
```

### Dành cho Next.js: `.env.production` hoặc `.env.local`
```ini
NEXT_PUBLIC_API_BASE_URL=https://agridrone-api.duckdns.org
NEXT_PUBLIC_MEDIA_BASE_URL=https://agridrone-media.duckdns.org
NEXT_PUBLIC_APP_ENV=production
```

### Dành cho Flutter / React Native:
```dart
const String apiBaseUrl = "https://agridrone-api.duckdns.org";
const String mediaBaseUrl = "https://agridrone-media.duckdns.org";
```

---

## 3. Cấu hình CORS (BẮT BUỘC KHI GHÉP NỐI)

Backend áp dụng chính sách bảo mật CORS nghiêm ngặt trong môi trường Production:
- Chỉ các domain nằm trong danh sách trắng (`Cors:AllowedOrigins`) mới được phép gửi request kèm Cookie/Header.
- Trên server hiện tại đang cấu hình: `https://agridrone.cloud` (`Cors__AllowedOrigins__0=https://agridrone.cloud`). Các origin local (`http://localhost:5173`, `http://localhost:3000`) **không** được mở sẵn trên Production.

> [!IMPORTANT]
> **Khi bạn cần thêm domain Frontend** (ví dụ môi trường preview/local `http://localhost:5173` hoặc domain khác):
> Mở file `/opt/agridrone/secrets/.env.production` trên server Lightsail và thêm index tiếp theo (giữ nguyên `Cors__AllowedOrigins__0`):
> ```ini
> Cors__AllowedOrigins__0=https://agridrone.cloud
> Cors__AllowedOrigins__1=http://localhost:5173
> ```
> Sau đó khởi động lại API tại `/opt/agridrone`: `sudo docker compose --env-file secrets/.env.production -f compose.production.yaml up -d --no-deps api`

---

## 4. Chuẩn Xác thực (Authentication & Authorization)

Hệ thống sử dụng **JWT Bearer Token**. Mọi API yêu cầu đăng nhập cần đính kèm Header:
```http
Authorization: Bearer <access_token>
Content-Type: application/json
Accept: application/json
```

### 4.1. Các vai trò (Roles) trong hệ thống
- `SystemAdmin`: Quản trị viên hệ thống (quản lý người dùng, cấu hình giá thương mại, phê duyệt hoàn tiền).
- `SystemManager`: Quản lý vận hành (điều phối phi vụ bay, checklist an toàn drone, review kết quả AI).
- `TenantOwner`: Chủ sở hữu trang trại (khách hàng nông dân/doanh nghiệp đặt khảo sát, xem bản đồ số, theo dõi cây trồng).
- `FarmManager`: Quản lý khu đất/vườn cây được chủ trang trại ủy quyền.

---

### 4.2. Luồng Đăng nhập & Khôi phục phiên (Multi-Tenant Login & Refresh Cookie Flow)

Backend hỗ trợ cấp access JWT (mặc định 15 phút) kèm cookie refresh `agridrone_refresh` (`HttpOnly`, `SameSite=Lax`, `Path=/api/auth`, `Secure` trên HTTPS; thời hạn mặc định 7 ngày không hoạt động, tối đa 30 ngày) cho web frontend khi gửi header `X-AgriDrone-Session: 1`. Client mobile/API không gửi header này vẫn nhận `LoginUserResponse` chứa access JWT như trước.

> [!IMPORTANT]
> Với môi trường deploy thực tế, các route cookie `/api/auth/*` dùng allowlist `RefreshSession:AllowedOrigins` (hoặc fallback `Cors:AllowedOrigins` nếu chưa tách riêng). Nếu Frontend và Backend thuộc hai site khác nhau (tránh bị chặn bởi trình duyệt / WebKit ITP), cần đặt API qua reverse proxy cùng site hoặc cùng domain/subdomain với Frontend.

```mermaid
sequenceDiagram
    autonumber
    actor User as Người dùng
    participant FE as Frontend App
    participant BE as Backend API

    User->>FE: Nhập Email & Mật khẩu
    FE->>BE: POST /api/auth/login (Header X-AgriDrone-Session: 1)
    alt Tài khoản hệ thống hoặc thuộc một tenant
        BE-->>FE: 200 OK (LoginUserResponse + Set-Cookie: agridrone_refresh)
        FE->>FE: Lưu session.accessToken trong memory
    else Tài khoản thuộc nhiều Tenant
        BE-->>FE: 200 OK (tenantSelection, session = null)
        FE->>User: Hiển thị màn hình chọn Nông trại/Doanh nghiệp làm việc
        User->>FE: Chọn Tenant
        FE->>BE: POST /api/auth/select-tenant (X-AgriDrone-Session: 1)
        BE-->>FE: 200 OK (LoginUserResponse + Set-Cookie: agridrone_refresh)
    end
    Note over FE,BE: Khi tải lại trang hoặc access JWT hết hạn
    FE->>BE: POST /api/auth/refresh (credentials: include, Header X-AgriDrone-Session: 1)
    BE-->>FE: 200 OK (LoginUserResponse mới + rotate cookie agridrone_refresh)
```

#### API 1: Đăng nhập
- **Method**: `POST`
- **Endpoint**: `/api/auth/login`
- **Headers (tùy chọn cho web cookie session)**: `X-AgriDrone-Session: 1` (kèm `credentials: 'include'` ở browser).
- **Request Body**:
  ```json
  {
    "email": "owner@example.com",
    "password": "Password123!"
  }
  ```
- **Response (Trường hợp 1 Tenant hoặc Hệ thống)**:
  ```json
  {
    "email": "owner@example.com",
    "fullName": "Chủ nông trại",
    "phone": null,
    "session": {
      "accessToken": "eyJhbGciOiJIUzI1NiIsIn...",
      "expiresAt": "2026-11-25T15:15:00Z",
      "tenant": {
        "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
        "code": "FARM-01",
        "name": "Nông trại Thanh Long Hoàng Long 1",
        "role": "OWNER"
      }
    },
    "tenantSelection": null
  }
  ```
- **Response (Trường hợp nhiều Tenant)**:
  ```json
  {
    "email": "owner@example.com",
    "fullName": "Chủ nông trại",
    "phone": null,
    "session": null,
    "tenantSelection": {
      "selectionToken": "eyJhbGciOiJIUzI1NiIsIn...",
      "expiresAt": "2026-11-25T15:05:00Z",
      "tenants": [
        {
          "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
          "code": "FARM-01",
          "name": "Nông trại Thanh Long Hoàng Long 1",
          "role": "OWNER"
        }
      ]
    }
  }
  ```

#### API 2: Chọn Tenant (Nếu cần)
- **Method**: `POST`
- **Endpoint**: `/api/auth/select-tenant`
- **Headers (web cookie session)**: `X-AgriDrone-Session: 1`
- **Request Body**:
  ```json
  {
    "selectionToken": "eyJhbGciOiJIUzI1NiIsIn...",
    "tenantId": "3fa85f64-5717-4562-b3fc-2c963f66afa6"
  }
  ```
- **Response**: Trả về `LoginUserResponse` với `session` theo tenant đã chọn (`tenantSelection: null`) và `Set-Cookie: agridrone_refresh=...` nếu có `X-AgriDrone-Session: 1`. Đăng nhập hệ thống trả `session.tenant: null`.

#### API 3: Khôi phục phiên / Làm mới Access JWT
- **Method**: `POST`
- **Endpoint**: `/api/auth/refresh`
- **Yêu cầu bắt buộc**: Cookie `agridrone_refresh`, header `X-AgriDrone-Session: 1`, `Origin` hợp lệ trong allowlist auth (`credentials: 'include'`). Không yêu cầu access JWT còn hạn.
- **Response `200 OK`**: Cùng JSON `LoginUserResponse` (`email`, `fullName`, `phone`, `session`, `tenantSelection: null`), `Cache-Control: no-store` và cookie `agridrone_refresh` đã rotate.
- **Lỗi chuẩn**:
  - `401 Unauthorized` (`Authentication.InvalidRefreshSession`): thiếu cookie, hết hạn, thu hồi hoặc tái sử dụng token.
  - `403 Forbidden` (`Authentication.InvalidOrigin` / `Authentication.SessionHeaderRequired`): sai `Origin` hoặc thiếu `X-AgriDrone-Session: 1`.
  - `409 Conflict` (`Authentication.RefreshConflict`): request song song rotate thua (cookie hiện tại giữ nguyên, FE có thể retry với cookie mới).

#### API 4: Đăng xuất
- **Method**: `POST`
- **Endpoint**: `/api/auth/logout`
- **Yêu cầu bắt buộc**: Header `X-AgriDrone-Session: 1`, `Origin` hợp lệ trong allowlist auth (`credentials: 'include'`).
- **Response `204 No Content`**: Thu hồi phiên trên server (nếu tìm thấy) và xóa cookie `agridrone_refresh`.

#### API 5: Quên mật khẩu & Đặt lại mật khẩu
- **Quên mật khẩu**: `POST /api/auth/forgot-password`  
  `Body: { "email": "user@example.com" }` -> Trả về HTTP 202 Accepted.
- **Đặt lại mật khẩu**: `POST /api/auth/reset-password`  
  `Body: { "token": "...", "newPassword": "...", "confirmPassword": "..." }` -> Trả về HTTP 200 OK và thu hồi các refresh session hiện có.

---

## 5. Danh mục API Nghiệp vụ Cốt lõi (Core Business Endpoints)

### 5.1. Khảo sát Công khai (Public Survey Booking — Không cần đăng nhập)
Dành cho khách hàng vãng lai vào website đặt lịch khảo sát:

| Endpoint | Method | Mô tả |
|---|---|---|
| `/api/v3/public/survey-services` | `GET` | Lấy danh mục dịch vụ (gói `MAP` tạo bản đồ, gói `COMBO` bản đồ + phát hiện bệnh, đơn giá trụ, mức cọc) |
| `/api/v3/public/survey-requests` | `POST` | Gửi yêu cầu đặt lịch khảo sát mới (trả về `trackingCode`) |
| `/api/v3/public/survey-requests/{trackingCode}` | `GET` | Tra cứu tiến độ đơn khảo sát theo mã tracking |

---

### 5.2. Chủ vườn / Khách hàng (Tenant Owner Portal)
Yêu cầu header: `Authorization: Bearer <TOKEN>` (Role: `TenantOwner`)

| Endpoint | Method | Mô tả |
|---|---|---|
| `/api/v3/tenant-owner/survey-orders` | `GET` | Danh sách đơn khảo sát của mình |
| `/api/v3/tenant-owner/survey-orders/{id}` | `GET` | Chi tiết đơn: trạng thái, số trụ thanh toán tạm tính, cọc đã trả |
| `/api/farms` | `GET` | Danh sách trang trại / vườn cây của tôi |
| `/api/farms/{farmId}/base-maps` | `GET` | Lấy danh sách các phiên bản bản đồ số trang trại (`FarmBaseMapVersion`) |
| `/api/farms/{farmId}/plants` | `GET` | Danh sách hồ sơ cây trồng / trụ thanh long (`PlantProfile`) |
| `/api/farms/{farmId}/plant-health` | `GET` | Dữ liệu sức khỏe cây trồng, mật độ sâu bệnh, khuyến nghị xử lý |

---

### 5.3. Điều hành & Phi vụ bay (System Manager / Field Team)
Yêu cầu header: `Authorization: Bearer <TOKEN>` (Role: `SystemManager` hoặc `SystemAdmin`)

| Endpoint | Method | Mô tả |
|---|---|---|
| `/api/v3/system-manager/survey-orders` | `GET` | Danh sách đơn đặt lịch cần xếp lịch bay & xử lý |
| `/api/v3/system-manager/survey-orders/{id}/appointment` | `POST` | Xếp lịch hẹn khảo sát thực địa |
| `/api/system/drones` | `GET` | Danh sách drone của hệ thống |
| `/api/system/missions` | `GET` | Danh sách phi vụ bay khảo sát |
| `/api/system/missions/{id}/preflight` | `POST` | Gửi checklist an toàn trước khi cất cánh |
| `/api/system/missions/{id}/media` | `GET` | Danh sách ảnh flycam chụp được |
| `/api/plant-health-review` | `GET` | Danh sách kết quả AI cần chuyên gia nông nghiệp đánh giá/review |
| `/api/system-manager/farm-base-maps/{id}/internal-approval` | `POST` | Duyệt nội bộ phiên bản bản đồ số |

---

## 6. Hiển thị Ảnh & Bản đồ Trực giao (Media & Presigned S3 URLs)

- Toàn bộ media flycam, ảnh trực giao Orthophoto GeoTIFF, ảnh bệnh cây trồng được quản lý trên MinIO với cơ chế bảo mật Private.
- **Cách hiển thị**: Backend sinh sẵn **Presigned URL** có chữ ký bảo mật SigV4 trỏ qua domain `https://agridrone-media.duckdns.org/...`.
- **Frontend chỉ cần**:
  - Gán trực tiếp link này vào thẻ `<img>` trong HTML/React/Vue.
  - Hoặc truyền link GeoTIFF/PNG vào các thư viện bản đồ như **Leaflet**, **OpenLayers**, **MapLibre GL** để hiển thị lớp bản đồ trực giao nông trại.
  - Link Presigned có thời hạn hiệu lực **15 phút** (`ObjectStorage__PresignedUrlExpiryMinutes=15`), bucket `agridrone-media` (`us-east-1`).

---

## 7. Định dạng Chuẩn Response & Xử lý Lỗi (Result Pattern)

Backend không dùng HTTP 500 thông thường để báo lỗi nghiệp vụ mà trả về chuẩn **RFC 7807 Problem Details**:

### Khi thành công (HTTP 200 / 201)
```json
{
  "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "status": "AwaitingDeposit",
  "totalAmount": 1500000,
  "depositAmount": 100000
}
```

### Khi có lỗi nghiệp vụ (HTTP 400 / 404 / 422)
```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.1",
  "title": "Invalid Operation",
  "status": 400,
  "detail": "Đơn hàng đang ở trạng thái InFlight, không thể hủy trước khi có báo cáo kỹ thuật.",
  "code": "ORDER_CANNOT_BE_CANCELLED"
}
```
> [!TIP]
> Frontend nên đọc trường `detail` để hiển thị Toast thông báo lỗi tiếng Việt thân thiện cho người dùng, và đọc trường `code` nếu cần phân nhánh logic hiển thị trên UI.

---

## 8. Hướng dẫn Test nhanh Kết nối từ Frontend

Bạn có thể viết một đoạn mã nhỏ để test kết nối từ console của trình duyệt hoặc file test Axios / Fetch:

```javascript
// Test kết nối backend từ Frontend
async function checkBackendConnection() {
  const API_URL = "https://agridrone-api.duckdns.org";
  
  try {
    const res = await fetch(`${API_URL}/health/live`);
    const status = await res.text();
    console.log("Trạng thái Backend:", status); // Kỳ vọng: "Healthy"
    
    const servicesRes = await fetch(`${API_URL}/api/v3/public/survey-services`);
    const services = await servicesRes.json();
    console.log("Danh mục gói dịch vụ khảo sát:", services);
  } catch (error) {
    console.error("Lỗi kết nối Backend:", error);
  }
}

checkBackendConnection();
```

---

## 9. Chi tiết Hạ tầng & Cấu trúc thực tế trên Server

### 9.1. Thông số Server & Mạng
- **Nhà cung cấp / Region:** AWS Lightsail — Singapore (`ap-southeast-1`)
- **Public IPv4:** `13.229.94.2` (SSH user: `ubuntu`)
- **Hệ điều hành:** Ubuntu 24.04 LTS (`x86_64`)
- **Tài nguyên:** 2 vCPU, 1.9 GiB RAM + 8.0 GiB Swap, 58 GB SSD
- **Tailscale Mesh VPN:** Node `ip-172-26-14-210` (`100.74.122.71`), kết nối tới AI worker node `thanh` qua `Metashape__Endpoint=http://100.85.28.11:8000`
- **Firewall / Exposure:** Chỉ Caddy mở cổng `80/tcp`, `443/tcp`, `443/udp` ra Internet; toàn bộ PostgreSQL, RabbitMQ, Redis, MinIO và `metashape-service` nằm trong Docker network nội bộ (`edge`, `internal`).

### 9.2. Cấu trúc thư mục `/opt/agridrone`
```text
/opt/agridrone/
├── compose.production.yaml          # File Docker Compose chính (project: agridrone-production)
├── compose.blackbox.yaml            # Override mount blackbox_decode vào container api
├── compose.metashape.override.yaml  # Override biến môi trường MinIO cho metashape-service
├── infrastructure/
│   └── caddy/
│       └── Caddyfile                # Reverse proxy & Auto HTTPS cho API_DOMAIN và MEDIA_DOMAIN
├── scripts/
│   ├── deploy.sh                    # Script CD: lock -> backup -> pull -> migrate -> up -> smoke-test/rollback
│   ├── backup.sh                    # Dump PostgreSQL pre-deploy kèm checksum .sha256
│   ├── restore.sh                   # Khôi phục PostgreSQL từ file dump
│   ├── smoke-test.sh                # Kiểm tra container health, HTTPS endpoints, port isolation, safety flags
│   └── bootstrap-lightsail.sh       # Script khởi tạo server ban đầu
├── secrets/
│   └── .env.production              # Biến môi trường Production (mode 0600, không commit Git)
├── releases/
│   ├── current_release.txt          # Git SHA của release đang chạy
│   └── previous_release.txt         # Git SHA của release trước đó (dùng để rollback)
├── backups/                         # Chứa các bản dump PostgreSQL pre-deploy (*.dump & *.sha256)
└── tools/
    └── blackbox_decode              # Binary giải mã log blackbox telemetry
```

### 9.3. Các Container đang chạy (`agridrone-production`)
| Service | Image | Vai trò & Trạng thái |
|---|---|---|
| `caddy` | `caddy:2.9-alpine` | Reverse proxy cổng `80/443`, cấp SSL tự động; tắt nén (`zstd`/`gzip`) cho SSE `/api/notifications/stream` |
| `api` | `ghcr.io/truonghoanglong214/agridrone-be/agridrone-api:<git-sha>` | ASP.NET Core .NET 10 API (port nội bộ `8080`, healthcheck `/health/live`) |
| `migrate` | `ghcr.io/truonghoanglong214/agridrone-be/agridrone-migrator:<git-sha>` | One-shot EF Core `efbundle`, chạy khi deploy rồi tự thoát (`restart: "no"`) |
| `postgres` | `postgis/postgis:17-3.5` | Database chính PostgreSQL 17 + PostGIS 3.5 |
| `rabbitmq` | `rabbitmq:4.2.7-management-alpine` | Message broker cho Outbox/Inbox |
| `redis` | `redis:8.8.1-alpine` | Cache & trạng thái realtime |
| `minio` | `cgr.dev/chainguard/minio:latest` | Object Storage S3 (bucket `agridrone-media` private, `MINIO_BROWSER=off`) |
| `metashape-service` | `ghcr.io/truonghoanglong214/agridrone-be/agridrone-ai:18ea162` | FastAPI xử lý ảnh/AI nội bộ (port nội bộ `8000`) |

### 9.4. Cấu hình Production đang kích hoạt (`.env.production`)
- **Domains:** `APP_DOMAIN=agridrone.cloud`, `API_DOMAIN=agridrone-api.duckdns.org`, `MEDIA_DOMAIN=agridrone-media.duckdns.org`
- **Database Migration:** `DatabaseInitialization__ApplyMigrationsOnStartup=false`, `DatabaseInitialization__ValidateCoreMasterDataOnStartup=true` (migration chỉ chạy qua job `migrate` trong `deploy.sh`)
- **JWT:** `Jwt__Issuer=https://agridrone-api.duckdns.org`, `Jwt__Audience=agridrone-clients`, Access Token `15` phút, Tenant Selection Token `5` phút
- **Object Storage:** `ObjectStorage__Enabled=true`, `ObjectStorage__Bucket=agridrone-media`, `ObjectStorage__Region=us-east-1`, `ObjectStorage__PresignedUrlExpiryMinutes=15`
- **Email SMTP:** `Email__Smtp__Enabled=true` (`smtp.gmail.com:587`, `StartTls`)
- **Thanh toán SePay:** `SurveyPayments__Enabled=true`, `SurveyPayments__Provider=sepay`, `SePay__Environment=Production`, Redirect URLs (`SuccessUrl`, `ErrorUrl`, `CancelUrl`) trỏ về `https://agridrone.cloud/survey-payments/return`
- **Feature Flags:** `LegacyFeatures__EnableDeprecatedEndpoints=false`, `RabbitMq__Enabled=true`, `Redis__Enabled=true`

### 9.5. Quy trình CD tự động (`.github/workflows/deploy-lightsail.yml`)
1. Khi push lên nhánh `main` (hoặc tag `demo-v*`), GitHub Actions build và push 2 image `agridrone-api` và `agridrone-migrator` lên GHCR theo `github.sha`.
2. Workflow SSH vào `13.229.94.2` và thực thi: `sudo /opt/agridrone/scripts/deploy.sh <git-sha> truonghoanglong214/agridrone-be`.
3. `deploy.sh` chạy tuần tự theo lock `/tmp/agridrone-deploy.lock`: backup DB pre-deploy -> pull image -> đảm bảo `postgres`, `rabbitmq`, `redis`, `minio` & `minio-init` -> chạy one-shot `migrate` -> cập nhật `api` & `caddy` -> chạy `smoke-test.sh` (tự rollback về `previous_release.txt` nếu fail) -> ghi `current_release.txt` và prune image cũ hơn 24h.

---

## 10. Liên hệ Hỗ trợ Backend
- **Nhánh triển khai chính:** `main` (tự động cập nhật qua GitHub Actions CD).
- **Nhánh phát triển tính năng:** `LongTH`.
- **Người phụ trách Backend:** @LongTH.
