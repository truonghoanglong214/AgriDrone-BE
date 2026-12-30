# AgriDrone — Hướng dẫn Triển khai (Deploy) & CI/CD

> **Phạm vi:** Hướng dẫn đầy đủ từ chạy Local Development đến triển khai Demo lên **AWS Lightsail** và vận hành **CI/CD trên GitHub Actions**.  
> **Tech Stack:** .NET 10 (ASP.NET Core), PostgreSQL 17 + PostGIS 3.5, RabbitMQ 4.2.7, Redis 8.8.1, MinIO, Caddy 2.9 (Auto HTTPS), FastAPI AI/Imagery Worker (tùy chọn).

---

## 1. Tổng quan Kiến trúc Triển khai

Toàn bộ hệ thống Production Demo chạy bằng Docker Compose ([compose.production.yaml](../compose.production.yaml)) với **2 network tách biệt** (`edge` và `internal`) và **2 profile**:

```mermaid
flowchart LR
    User["Web / Mobile / SePay"] -->|HTTPS 80/443| Caddy["Caddy 2.9\n(Auto Let's Encrypt)"]
    Caddy -->|api.domain -> :8080| API["AgriDrone API\n(.NET 10)"]
    Caddy -->|media.domain -> :9000| MinIO["MinIO S3\n(Private Bucket)"]

    subgraph Internal["Docker Internal Network (Không mở port ra ngoài)"]
        API --> PG["PostgreSQL 17\n+ PostGIS 3.5"]
        API --> RMQ["RabbitMQ 4.2.7"]
        API --> Redis["Redis 8.8.1"]
        API --> MinIO
        Migrate["One-shot Migrator\n(efbundle)"] --> PG
        API -.->|Optional / Tailscale| AI["FastAPI AI Worker\n(metashape-service)"]
        AI -.-> NodeODM["NodeODM"]
    end
```

### Nguyên tắc an toàn cốt lõi
1. **Chỉ Caddy mở cổng `80`, `443/tcp`, `443/udp`** ra Internet. PostgreSQL, RabbitMQ, Redis, MinIO Console (`9001`), AI service hoàn toàn kín trong mạng nội bộ.
2. **Tách biệt Migration khỏi API Startup**: `DatabaseInitialization__ApplyMigrationsOnStartup=false`. Khi deploy, `deploy.sh` luôn backup DB trước -> chạy container one-shot `migrate` (`efbundle`) -> thành công mới khởi động `api`.
3. **Không clone source code lên server**: Server chỉ giữ file cấu hình tối thiểu (`compose.production.yaml`, `Caddyfile`, `scripts/*.sh`) và secret runtime tại `/opt/agridrone/secrets/.env.production` (`chmod 600`).
4. **2 Profile để bảo vệ RAM**:
   - **Core (mặc định)**: `caddy`, `api`, `migrate`, `postgres`, `rabbitmq`, `redis`, `minio`, `minio-init` — chạy mượt trên Lightsail 2–4 GB RAM (có Swap 8 GB).
   - **Processing (tùy chọn `--profile processing`)**: `metashape-service` + `nodeodm` — chỉ bật trên máy >= 16 GB RAM, hoặc chạy AI worker ở máy riêng và nối qua Tailscale VPN (`Metashape__Endpoint=http://100.x.y.z:8000`).

---

## 2. Chạy Môi trường Local Development

### Yêu cầu
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Docker Desktop / Docker Engine (có `docker compose`)

### Các bước chạy nhanh
1. **Tạo file môi trường local** từ mẫu:
   ```bash
   cp .env.example .env
   ```
   Mở `.env` và đổi các mật khẩu `replace-with-local-password`.

2. **Khởi chạy hạ tầng local** (PostgreSQL/PostGIS, RabbitMQ, Redis, MinIO):
   ```bash
   docker compose up -d postgres rabbitmq redis minio
   ```
   *(Nếu cần chạy luôn AI/NodeODM ở máy local có đủ RAM, chạy `docker compose up -d`.)*

3. **Restore tools & build backend**:
   ```bash
   cd backend
   dotnet tool restore
   dotnet restore AgriDrone.sln
   dotnet build AgriDrone.sln --no-restore --nologo
   ```

4. **Chạy Migration vào DB local** (PostgreSQL ở cổng `127.0.0.1:5433`):
   ```bash
   dotnet ef database update \
     --project src/BuildingBlocks/AgriDrone.Database/AgriDrone.Database.csproj \
     --startup-project src/AgriDrone.Api/AgriDrone.Api.csproj \
     --context AgriDroneSchemaDbContext
   ```

5. **Khởi động API**:
   ```bash
   dotnet run --project src/AgriDrone.Api/AgriDrone.Api.csproj
   ```
   Mở Swagger tại `http://localhost:<port>/swagger` (chỉ bật trong môi trường `Development`).

---

## 3. Triển khai Demo lên AWS Lightsail (Từ con số 0)

### Bước 1: Tạo Server AWS Lightsail & Mở Firewall
1. Vào **AWS Lightsail** -> chọn Region **Singapore (`ap-southeast-1`)**.
2. Tạo Instance:
   - Platform: **Linux/Unix** -> OS Only: **Ubuntu 24.04 LTS** (`x86_64`).
   - Plan: tối thiểu **2 GB RAM / 2 vCPU / 60 GB SSD** cho profile `core` (hoặc **16 GB RAM** nếu muốn chạy cả NodeODM trên cùng máy).
3. Vào tab **Networking** của Instance:
   - Tạo và gắn **Static IP** (ví dụ `13.229.94.2`) để IP không bị đổi khi restart.
   - Cấu hình **IPv4 Firewall** chỉ mở:
     - `SSH (22/TCP)` — khuyến nghị giới hạn IP quản trị hoặc mở khi dùng GitHub Actions.
     - `HTTP (80/TCP)` — bắt buộc cho Let's Encrypt ACME HTTP-01 & redirect HTTPS.
     - `HTTPS (443/TCP)` và `Custom (443/UDP)` — truy cập API/Media HTTPS & HTTP/3.

### Bước 2: Trỏ DNS về Static IP
Cần 2 bản ghi `A` (dùng tên miền riêng hoặc miễn phí như **DuckDNS**) trỏ về Static IP của Lightsail:

| Biến môi trường | Ví dụ Domain riêng | Ví dụ DuckDNS (Demo) | Trỏ về |
|---|---|---|---|
| `APP_DOMAIN` | `app.agridrone.vn` | `agridrone.cloud` | Host Frontend (Vercel/Cloudflare/...) |
| `API_DOMAIN` | `api.agridrone.vn` | `agridrone-api.duckdns.org` | Static IP Lightsail (`A` record) |
| `MEDIA_DOMAIN` | `media.agridrone.vn` | `agridrone-media.duckdns.org` | Static IP Lightsail (`A` record) |

Kiểm tra DNS đã trỏ đúng trước khi deploy:
```bash
dig +short api.agridrone.vn
dig +short media.agridrone.vn
```

### Bước 3: Khởi tạo Server (`bootstrap-lightsail.sh`)
SSH vào server Lightsail (user mặc định `ubuntu`), tải hoặc copy script `infrastructure/scripts/bootstrap-lightsail.sh` lên server rồi chạy:

```bash
chmod +x bootstrap-lightsail.sh
sudo ./bootstrap-lightsail.sh
```

Script này tự động thực hiện 5 việc:
1. Cài các gói hệ thống cần thiết (`curl`, `jq`, `git`, `fail2ban`, `ufw`) và đặt múi giờ `Asia/Bangkok` (`GMT+7`).
2. Tạo **8 GB Swapfile** (`/swapfile`) với `vm.swappiness=15` để bảo vệ server RAM nhỏ không bị OOM.
3. Cài **Docker Engine** + **Docker Compose plugin**.
4. Tạo cấu trúc thư mục chuẩn tại `/opt/agridrone/{secrets,backups,releases,scripts,infrastructure/caddy}` và thêm user `deploy` / `ubuntu` vào nhóm `docker`.
5. Bật tường lửa `ufw` chỉ cho phép `22/tcp`, `80/tcp`, `443/tcp`, `443/udp`.

### Bước 4: Đăng nhập GHCR trên Server (Bắt buộc nếu Package/Repo là Private)
Vì `deploy.sh` chạy dưới quyền `sudo`, cần đăng nhập Docker vào `ghcr.io` bằng quyền `root` với GitHub Personal Access Token (Classic) có quyền `read:packages`:

```bash
echo "<GITHUB_PAT_WITH_READ_PACKAGES>" | sudo docker login ghcr.io -u <GITHUB_USERNAME> --password-stdin
```
*(Nếu GHCR packages `agridrone-api` và `agridrone-migrator` được đặt ở chế độ **Public** trong GitHub Package Settings thì có thể bỏ qua bước này.)*

### Bước 5: Tạo File Cấu hình Bí mật `/opt/agridrone/secrets/.env.production`
Copy nội dung mẫu từ [infrastructure/env/.env.production.example](../infrastructure/env/.env.production.example) vào `/opt/agridrone/secrets/.env.production`:

```bash
sudo nano /opt/agridrone/secrets/.env.production
sudo chmod 600 /opt/agridrone/secrets/.env.production
```

Gợi ý lệnh sinh mật khẩu / JWT key mạnh ngay trên server:
```bash
openssl rand -base64 32   # Dùng cho DB / RabbitMQ / Redis / MinIO / SePay IPN
openssl rand -base64 48   # Dùng cho Jwt__Secret (>= 32 ký tự)
```

#### Checklist các biến quan trọng cần kiểm tra kỹ
| Nhóm | Biến cần chú ý | Lưu ý tránh lỗi |
|---|---|---|
| **Domain** | `APP_DOMAIN`, `API_DOMAIN`, `MEDIA_DOMAIN`, `ACME_EMAIL` | `APP_DOMAIN` là domain **Frontend** (KHÔNG điền domain API); `API_DOMAIN` và `MEDIA_DOMAIN` phải trỏ về IP Lightsail. |
| **Database** | `POSTGRES_PASSWORD`, `ConnectionStrings__AgriDrone` | Mật khẩu trong `ConnectionStrings__AgriDrone` phải khớp tuyệt đối `POSTGRES_PASSWORD`. |
| **Redis** | `REDIS_PASSWORD`, `Redis__ConnectionString` | Mật khẩu trong `Redis__ConnectionString` phải khớp `REDIS_PASSWORD`. |
| **CORS & Cookie** | `Cors__AllowedOrigins__0`, `RefreshSession__AllowedOrigins__0` | Điền đúng `https://<domain-frontend>` (không có dấu `/` ở cuối). Có thể thêm `__1`, `__2` nếu có nhiều origin. |
| **MinIO** | `ObjectStorage__Endpoint=http://minio:9000`, `ObjectStorage__PublicEndpoint=https://<MEDIA_DOMAIN>` | Endpoint nội bộ dùng HTTP trong Docker; PublicEndpoint dùng HTTPS qua Caddy để tạo presigned URL cho trình duyệt. |
| **Email** | `Email__Smtp__*` | Demo nhanh có thể dùng Gmail (`smtp.gmail.com`, port `587`, `StartTls` + App Password 16 ký tự) hoặc Amazon SES. |
| **Thanh toán & Smoke Test** | `SurveyPayments__Enabled`, `SMOKE_EXPECTED_SURVEY_PAYMENTS_ENABLED` | **Hai biến này BẮT BUỘC phải giống nhau** (`false`/`false` hoặc `true`/`true`). Nếu lệch, `smoke-test.sh` sẽ báo lỗi và tự rollback! |
| **Admin khởi tạo** | `Identity__SystemAdminBootstrap__Enabled` | Đặt `true` ở lần deploy đầu tiên để tạo tài khoản Admin. Sau khi login thành công, sửa thành `false` và restart API. |

### Bước 6: Cấu hình GitHub Repository Secrets cho CD
Vào GitHub Repository -> **Settings** -> **Secrets and variables** -> **Actions** -> **New repository secret**:

| Secret Name | Bắt buộc | Giá trị |
|---|---|---|
| `LIGHTSAIL_HOST` | Có | Static IPv4 của Lightsail (ví dụ: `13.229.94.2`) |
| `LIGHTSAIL_USER` | Tùy chọn | SSH username trên Lightsail (mặc định trong workflow là `ubuntu`) |
| `LIGHTSAIL_SSH_KEY` | Có | Nội dung Private Key `.pem` tải từ AWS Lightsail (nguyên văn từ `-----BEGIN ...` đến `-----END ...`) |

*(Lưu ý: `GITHUB_TOKEN` có sẵn tự động để push image lên GHCR, không cần tạo thêm.)*

### Bước 7: Chạy Deploy Lần Đầu & Hoàn tất Khởi tạo
1. Vào tab **Actions** trên GitHub -> chọn workflow **AgriDrone Lightsail CD Pipeline** -> bấm **Run workflow** trên nhánh `main` (hoặc push/merge PR vào `main`).
2. Workflow sẽ tự động:
   - Chạy toàn bộ CI (Build + Unit Tests + Architecture Tests + Validate Infra).
   - Build & Push 2 image `agridrone-api` và `agridrone-migrator` lên GHCR.
   - Upload release bundle (`compose.production.yaml`, `Caddyfile`, `scripts/*.sh`) lên `/opt/agridrone/`.
   - Chạy `deploy.sh`: pull image -> bật Postgres/RabbitMQ/Redis/MinIO -> khởi tạo bucket MinIO -> chạy one-shot `migrate` -> bật `api` & `caddy` -> chạy `smoke-test.sh`.
3. Xác minh các endpoint sức khỏe:
   ```bash
   curl -i https://<API_DOMAIN>/health/live
   curl -i https://<API_DOMAIN>/health/ready
   curl -i https://<API_DOMAIN>/health/minio
   ```
4. **Sau khi đăng nhập tài khoản System Admin đầu tiên thành công**, tắt bootstrap admin trong `/opt/agridrone/secrets/.env.production`:
   ```ini
   Identity__SystemAdminBootstrap__Enabled=false
   ```
   Sau đó cập nhật lại container `api`:
   ```bash
   cd /opt/agridrone
   sudo docker compose --env-file secrets/.env.production -f compose.production.yaml up -d --no-deps api
   ```

### Bước 8: Bật Cron Job Backup Database Tự động Hằng ngày
Chạy 1 lần trên server Lightsail để tự động `pg_dump` vào lúc **01:00 mỗi ngày** (và tự xóa bản cũ hơn 7 ngày):
```bash
echo '0 1 * * * root /opt/agridrone/scripts/backup.sh >> /var/log/agridrone-backup.log 2>&1' | sudo tee /etc/cron.d/agridrone-backup
sudo chmod 644 /etc/cron.d/agridrone-backup
```

---

## 4. Kiến trúc CI/CD (GitHub Actions)

Dự án sử dụng 2 workflow tách biệt rõ ràng giữa **CI (Kiểm chứng chất lượng)** và **CD (Đóng gói & Triển khai)** ở mức chuẩn dự án thực tế nhưng gọn nhẹ cho môi trường Demo:

```mermaid
flowchart TD
    PR["Push / Pull Request\n(LongTH, main)"] --> CI_Build["CI Job 1: build-and-test\n.NET 10 Release Build (0W/0E)\n+ UnitTests + ArchitectureTests"]
    PR --> CI_Infra["CI Job 2: validate-infra\nCompose (Prod/Local) + Caddyfile\n+ shellcheck scripts/*.sh"]
    CI_Build --> CI_Docker["CI Job 3: docker-build-verify\nVerify Dockerfile runtime & migrator (no push)"]
    CI_Infra --> CI_Docker

    Main["Push main / Tag demo-v*\nhoặc Manual workflow_dispatch"] --> CD_Gate["CD Stage 1: ci-gate\nGọi lại ci.yml (Build + Unit/Arch Tests + Infra)"]
    CD_Gate --> CD_Push["CD Stage 2: build-and-push\nPush GHCR immutable tag + latest"]
    CD_Push --> CD_Deploy["CD Stage 3: deploy\nSCP bundle -> deploy.sh -> Backup -> Migrate\n-> Up API/Caddy -> Smoke Test / Auto-Rollback"]
```

### 4.1. CI Pipeline ([.github/workflows/ci.yml](../.github/workflows/ci.yml))
Tự động chạy trên mọi `push` và `pull_request` vào nhánh `main`, `LongTH` (và có thể chạy tay qua `workflow_dispatch`):

1. **`build-and-test`**:
   - Khôi phục local tools (`dotnet-ef`) và cache NuGet packages theo `Directory.Packages.props` + `.csproj`.
   - `dotnet build backend/AgriDrone.sln --no-restore --nologo -c Release` — bắt buộc **0 Warning, 0 Error** (`TreatWarningsAsErrors=true`).
   - Chạy **`AgriDrone.UnitTests`** (in-memory, nhanh, không cần DB ngoài).
   - Chạy **`AgriDrone.ArchitectureTests`** (kiểm tra ranh giới module, quyền truy cập, hợp đồng API V3).
   - Xuất bảng thống kê pass/fail trực tiếp lên **GitHub Actions Step Summary** và upload artifact `.trx` lưu 14 ngày.
   - *Ghi chú phạm vi demo:* Bộ **`AgriDrone.IntegrationTests`** cần cụm Docker PostgreSQL/PostGIS + RabbitMQ + MinIO nặng nên không chạy trên mỗi PR demo; bộ này được tách riêng cho mốc nghiệm thu **V3-10**.
2. **`validate-infra`**:
   - Kiểm tra cú pháp `compose.production.yaml` (cả profile `core` và `processing`) và `compose.yaml`.
   - Kiểm tra cú pháp `infrastructure/caddy/Caddyfile` bằng container `caddy:2.9-alpine`.
   - Quét lỗi shell script bằng `shellcheck -S warning infrastructure/scripts/*.sh`.
3. **`docker-build-verify`**:
   - Build thử cả 2 target `runtime` và `migrator` của `backend/src/AgriDrone.Api/Dockerfile` (không push) để phát hiện sớm lỗi Dockerfile ngay trên Pull Request.

### 4.2. CD Pipeline ([.github/workflows/deploy-lightsail.yml](../.github/workflows/deploy-lightsail.yml))
Kích hoạt khi push lên `main`, tạo tag `demo-v*`, hoặc chạy thủ công bằng **Run workflow**:

- **Stage 1 (`ci-gate`)**: Gọi lại `ci.yml` (bắt buộc Build + Unit Tests + Architecture Tests + Validate Infra đều **PASS** mới cho phép build image và deploy).
- **Stage 2 (`build-and-push`)**: Build và push `agridrone-api` + `agridrone-migrator` lên `ghcr.io/<owner>/<repo>/...` với tag bất biến (`<git-sha>` hoặc `<demo-v*>`) và `latest`.
- **Stage 3 (`deploy`)**:
  - Tự động đồng bộ release bundle (`compose.production.yaml`, `Caddyfile`, `scripts/*.sh`) lên server mà **không chạm vào** `/opt/agridrone/secrets/.env.production`.
  - Chạy `sudo /opt/agridrone/scripts/deploy.sh <RELEASE_TAG> <REPO_LOWER>`.
  - Nếu muốn chỉ build & push image mà **chưa deploy**, tích chọn `skip_deploy = true` khi chạy `workflow_dispatch`.

---

## 5. Tùy chọn Bật AI / Xử lý Ảnh (`metashape-service`)

- **Cách 1 (Khuyên dùng cho Demo tiết kiệm RAM — đang áp dụng):**
  Chạy `metashape-service` + `nodeodm` trên một máy worker riêng (máy cá nhân hoặc VPS GPU/RAM cao), kết nối với Lightsail qua **Tailscale VPN**, rồi đặt trong `/opt/agridrone/secrets/.env.production`:
  ```ini
  Metashape__Endpoint=http://<TAILSCALE_WORKER_IP>:8000
  ```
- **Cách 2 (Chạy chung trên cùng server Lightsail >= 16 GB RAM):**
  Đặt `Metashape__Endpoint=http://metashape-service:8000` trong `.env.production` và bật profile `processing`:
  ```bash
  cd /opt/agridrone
  sudo docker compose --env-file secrets/.env.production -f compose.production.yaml --profile processing up -d metashape-service nodeodm
  ```

---

## 6. Sổ tay Vận hành & Xử lý Sự cố (Operations Runbook)

### Lệnh kiểm tra hằng ngày (trên server Lightsail tại `/opt/agridrone`)
```bash
# 1. Xem trạng thái các container
sudo docker compose --env-file secrets/.env.production -f compose.production.yaml ps

# 2. Xem log API hoặc Caddy realtime
sudo docker compose --env-file secrets/.env.production -f compose.production.yaml logs -f --tail=100 api
sudo docker compose --env-file secrets/.env.production -f compose.production.yaml logs -f --tail=100 caddy

# 3. Chạy lại smoke test thủ công
sudo /opt/agridrone/scripts/smoke-test.sh

# 4. Xem phiên bản release đang chạy & phiên bản trước đó
cat /opt/agridrone/releases/current_release.txt
cat /opt/agridrone/releases/previous_release.txt
```

### Backup, Diễn tập Restore & Rollback thủ công
```bash
# Backup DB thủ công (xuất ra /opt/agridrone/backups/*.dump + *.sha256)
sudo /opt/agridrone/scripts/backup.sh

# Diễn tập Restore vào một database tạm (AN TOÀN — không ghi đè DB thật)
sudo /opt/agridrone/scripts/restore.sh /opt/agridrone/backups/<ten_file>.dump agridrone_drill

# Rollback thủ công về release trước đó
PREV_TAG="$(cat /opt/agridrone/releases/previous_release.txt)"
sudo /opt/agridrone/scripts/deploy.sh "${PREV_TAG}"
```

### Các lỗi hay gặp & Cách xử lý nhanh

| Triệu chứng | Nguyên nhân phổ biến | Cách khắc phục |
|---|---|---|
| `docker pull` lỗi `denied / unauthorized` | Package trên GHCR là Private và server chưa `docker login` bằng quyền `root` | Chạy `echo "<PAT>" \| sudo docker login ghcr.io -u <user> --password-stdin` |
| Caddy không cấp được SSL (`HTTP 000` / TLS error) | DNS chưa trỏ đúng IP hoặc cổng `80`/`443` bị chặn trên Lightsail Firewall | Kiểm tra `dig +short <API_DOMAIN>`, mở cổng `80/443` trên Lightsail Networking, xem `docker compose logs caddy` |
| Smoke test fail bước `[4/4] SurveyPayments` | `SurveyPayments__Enabled` và `SMOKE_EXPECTED_SURVEY_PAYMENTS_ENABLED` không khớp | Đặt cả 2 cùng `true` hoặc cùng `false` trong `/opt/agridrone/secrets/.env.production` |
| Trình duyệt báo lỗi CORS hoặc `/api/auth/refresh` trả `403` | Domain Frontend chưa có trong `Cors__AllowedOrigins__*` hoặc `RefreshSession__AllowedOrigins__*` | Thêm origin vào `.env.production` (không có `/` cuối) rồi chạy `docker compose ... up -d --no-deps api` |
| `deploy.sh` báo `Another deployment is currently in progress` | Một phiên deploy trước đó vẫn đang chạy (lock `/tmp/agridrone-deploy.lock`) | Đợi phiên cũ hoàn tất; chỉ xóa lock khi chắc chắn không còn tiến trình `deploy.sh` (`ps aux \| grep deploy.sh`) |
| `deploy.sh` pull image chậm hoặc timeout | CDN GHCR từ US về Singapore đôi lúc nghẽn layer mới | Script tự retry 3 lần x 10 phút và dọn pull treo; kiểm tra thêm dung lượng đĩa `df -h /` |
| Thay đổi `.env.production` nhưng API chưa nhận | Container chưa được recreate | Chạy `sudo docker compose --env-file secrets/.env.production -f compose.production.yaml up -d --no-deps api` |

---

## 7. Tài liệu Liên quan
- [Hướng dẫn Tích hợp API Backend cho Frontend](DEPLOYED_API_FRONTEND_GUIDE.md)
- [Kế hoạch Kiến trúc Triển khai AWS Lightsail (ADR/Design Baseline)](../Codex-Plan/AWS-Lightsail-Deployment-Plan.md)
- [Mẫu cấu hình môi trường Production](../infrastructure/env/.env.production.example)
