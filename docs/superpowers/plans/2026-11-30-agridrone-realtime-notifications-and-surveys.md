# Kế hoạch triển khai realtime cho thông báo và khảo sát AgriDrone

> Thực thi từng nhóm công việc theo `superpowers:executing-plans`. Baseline backend là `3fdf130f` trên `LongTH`.

**Mục tiêu** — Một stream SSE cho mỗi tab, phục vụ chuông thông báo và các màn khảo sát V3 của Owner, System Manager và System Admin.

**Kiến trúc** — PostgreSQL phát tín hiệu trong giao dịch ghi dữ liệu. Mỗi instance API nghe tín hiệu, kiểm quyền hiện tại và chuyển tiếp cho phiên SSE của mình. Trình duyệt dùng API GET hiện có để lấy trạng thái sau commit và tải lại dữ liệu khi kết nối lại.

**Công nghệ** — ASP.NET Core .NET 10, Npgsql, PostgreSQL 17, EF Core migrations và Caddy.

**Đặc tả** — [Hợp đồng realtime](../../../Codex-Plan/realtime-notification-api.md) · [Hợp đồng API chuông](../../../Codex-Plan/web-notification-api.md) · [Nghiệm thu V3](../../testing/v3-business-acceptance.md).

## Phạm vi và quyết định kỹ thuật

- Giữ nguyên URL `GET /api/notifications/stream`, Bearer token, CORS của API, `Content-Type: text/event-stream` và `Cache-Control: private, no-store`. Frame `notifications.changed` có `data: {}`. Frame `survey.changed` chỉ có loại và các ID trong hợp đồng. Tiến độ upload, GPS, ghép bản đồ và YOLO nằm ngoài phạm vi này.
- Dùng `LISTEN/NOTIFY` cho tín hiệu làm mới có thể khôi phục bằng GET. Mỗi API có một kết nối `LISTEN` riêng cho tất cả tab. Tín hiệu chỉ mang loại và khóa nguồn cần đối chiếu. Sau gián đoạn, FE tải lại dữ liệu hiện tại, nên triển khai này dùng cơ chế nối lại theo hợp đồng và giữ polling foreground 30 giây của chuông. [PostgreSQL LISTEN](https://www.postgresql.org/docs/17/sql-listen.html) · [PostgreSQL NOTIFY](https://www.postgresql.org/docs/17/sql-notify.html) · [Npgsql Wait](https://www.npgsql.org/doc/wait.html).
- Phát tín hiệu trong transaction đã được luồng nghiệp vụ sở hữu. Trigger phù hợp với thay đổi có nguồn ghi cố định. Với mốc phải biết người nhận cũ hoặc kết quả của một quyết định, phát bằng lệnh SQL tham số hóa trên cùng connection và transaction. Giữ các bảng tài chính, lịch sử và quyết định theo cơ chế append-only hiện có.
- Hai đợt có thể review độc lập. Đợt 1 hoàn tất stream, quyền phiên và chuông. Đợt 2 bổ sung năm loại sự kiện khảo sát. Trong phase code, dùng `dotnet build backend/AgriDrone.sln --no-restore --nologo` và yêu cầu 0 warning, 0 error. Nghiệm thu tích hợp ở V3-10. Giữ `PublicIntakeEnabled = false` và `SurveyPayments:Enabled = false` theo cấu hình dev/production của dự án.

## Đợt 1 · SSE và chuông

**Trạng thái** — Backend đã triển khai trên `LongTH`. Build với .NET SDK 10.0.404 đạt 0 warning, 0 error. Các ca PostgreSQL mới và nghiệm thu trình duyệt qua proxy chờ V3-10.

**Bàn giao** — Áp migration `20261130130000_WebNotificationRealtimeSignals` bằng migrator hiện có trước khi mở stream. Frontend gửi Bearer token có `sid` được cấp khi đăng nhập/chọn tenant với `X-AgriDrone-Session: 1` hoặc sau lần refresh thành công. Khi nối lại, dùng API danh sách và số chưa đọc để đối soát. Token thiếu `sid` nhận `401` tại stream và vẫn sử dụng được ở API REST.

### 1. Kiểm quyền trên kết nối dài

**File sửa** — `backend/src/AgriDrone.Api/Controllers/NotificationsController.cs`, `backend/src/BuildingBlocks/AgriDrone.SharedInfrastructure/Authentication/AgriDroneClaimTypes.cs`. Trong `backend/src/Modules/AgriDrone.Modules.Identity`, sửa `Application/Contracts/Authentication/AccessTokenRequest.cs`, `Application/Features/LoginUser/AuthenticationSessionFactory.cs`, các handler `LoginUser`, `SelectTenant`, `RefreshSession` và `Infrastructure/Authentication/JwtTokenGenerator.cs`.

**File tạo** — `backend/src/BuildingBlocks/AgriDrone.Database/Notifications/RealtimeSessionReader.cs` để đọc quyền và trạng thái phiên từ DB. `IRealtimeSessionReader.cs` trong `Notifications/Application/Web` định nghĩa `RealtimeSessionScope` cho phiên đã xác thực.

- [ ] Dùng lại cách xác định `WebNotificationScope` của inbox cho stream. Lấy `UserId`, tenant, membership và role từ phiên đã xác thực. Đối chiếu tài khoản đang hoạt động, tenant/membership của Owner hoặc role hệ thống hiện hành của Manager/Admin.
- [ ] Với luồng dùng refresh session, thêm claim session ID ổn định vào access token. Login/chọn tenant lấy ID từ phiên vừa tạo trong transaction hiện có. Refresh giữ ID của phiên đang rotate token. So khớp session ID, user, tenant/membership và `AuthenticationVersion` với DB. Dùng lại quy tắc hết hạn và thu hồi của Identity.
- [ ] Trong giai đoạn chuyển tiếp, token cũ vẫn gọi được API REST. FE dùng refresh để nhận token có session ID, hoặc đăng nhập lại nếu không còn refresh session. Stream yêu cầu token đã gắn phiên để backend có thể thu hồi đúng kết nối. FE dùng polling trong lúc chưa có phiên tương thích. Kiểm thử luồng Owner chọn tenant và Manager/Admin đăng nhập trực tiếp trước khi bật SSE.
- [ ] Kiểm phiên lúc mở stream, trước khi gửi dữ liệu và theo chu kỳ heartbeat. Hẹn đóng tại `exp`. Khi refresh session bị thu hồi, phát tín hiệu theo session ID sau commit từ thay đổi `revoked_at`, đọc lại DB và đóng các stream thuộc đúng phiên. Nếu DB tạm thời không kiểm được quyền, đóng stream để FE nối lại. Dùng scope DI ngắn cho các truy vấn quyền.

### 2. Mở route và xử lý kết nối

**File sửa** — `backend/src/AgriDrone.Api/Controllers/NotificationsController.cs`, `backend/src/AgriDrone.Api/Program.cs`.

**File tạo** — `backend/src/AgriDrone.Api/Realtime/SseConnectionRegistry.cs`, `backend/src/AgriDrone.Api/Realtime/SseStreamWriter.cs`.

- [ ] Tạo action `[HttpGet("stream")]` có `[Authorize]`. Trả lỗi `401` hoặc `403` theo xác thực/phân quyền trước khi ghi headers SSE. Khi listener chưa sẵn sàng, trả `503` để FE dùng cơ chế reconnect và polling.
- [ ] Đăng ký kết nối, rồi kiểm lại phiên và trạng thái listener trước heartbeat đầu để khép khoảng trống giữa xác thực và đăng ký. Một writer cho mỗi stream ghi UTF-8, dùng LF và `FlushAsync` sau mỗi frame. Bắt đầu với heartbeat mỗi 15 giây và xác nhận khoảng này thấp hơn timeout giữa các gói trên đường triển khai. Hủy đăng ký trong `finally` khi client ngắt, JWT hết hạn, phiên mất quyền hoặc API dừng. Khi có nhiều tab, tách vòng đời từng kết nối và cùng phát đến các tab thuộc phạm vi hợp lệ.
- [ ] Giới hạn bộ đệm theo kết nối. Gộp tín hiệu chuông chưa gửi thành một lần làm mới. Nếu bộ đệm đầy đến mức có nguy cơ mất cập nhật khảo sát, đóng riêng stream chậm để FE đọc lại dữ liệu khi nối lại. Theo dõi số kết nối, lần listener kết nối lại và tín hiệu bị dồn bằng số liệu tổng hợp.
- [ ] Dùng `fetch` đọc stream phía FE nếu cần nối mới. API `EventSource` có sẵn của trình duyệt chỉ hỗ trợ tùy chọn credentials và không có tùy chọn truyền `Authorization` header. Kiểm FE đối soát các truy vấn đang mở sau khi stream sẵn sàng, kể cả lần kết nối đầu, để bao phủ thay đổi giữa lần GET trước đó và lúc đăng ký stream. Kiểm FE hủy stream cũ khi đổi tenant/đăng xuất và dùng access token mới sau refresh. [HTML Standard](https://html.spec.whatwg.org/multipage/server-sent-events.html#the-eventsource-interface).

```text
: heartbeat

event: notifications.changed
data: {}

```

### 3. Nối database và kiểm quyền inbox

**File sửa** — `backend/src/BuildingBlocks/AgriDrone.Database/DependencyInjection.cs` và `backend/src/BuildingBlocks/AgriDrone.Database/Notifications/WebNotificationStore.cs`.

**File tạo** — Migration `WebNotificationRealtimeSignals` trong `backend/src/BuildingBlocks/AgriDrone.Database/Migrations`, `backend/src/BuildingBlocks/AgriDrone.Database/Notifications/PostgresRealtimeListener.cs`, và interface nhận tín hiệu `IRealtimeSignalSink` trong `backend/src/Modules/AgriDrone.Modules.Notifications/Application/Web`. API triển khai sink bằng `SseConnectionRegistry`; nó nhận `WebNotificationScope` dùng chung với REST.

- [ ] Migration mới tạo trigger `AFTER INSERT` và `AFTER UPDATE OF is_read` có `WHEN (OLD.is_read IS DISTINCT FROM NEW.is_read)` trên `notification.notifications`. Function gửi `NEW.id`. Tạo trigger riêng cho chuyển `revoked_at` của refresh session. Viết `Down` gỡ trigger trước function và giữ dữ liệu. Đặt migration sau `20261129231000_V3OrderLifecycleActions` theo chain lúc triển khai.
- [ ] Listener mở một `NpgsqlConnection` dành riêng, đăng ký các kênh bằng `LISTEN`, rồi dùng `Notification` và `WaitAsync`. Callback đẩy ID đã parse vào hàng đợi hữu hạn. Worker lấy thông tin người nhận và kiểm quyền bằng scope EF ngắn, tránh để truy vấn hoặc client chậm chặn vòng lặp nhận tín hiệu.
- [ ] Dùng `VisibleTo` cho cả REST và kiểm tra ID thông báo khi phát SSE. Tra theo lô khi `read-all` cập nhật nhiều ID và gộp một lần làm mới mỗi kết nối trong cùng đợt xử lý. Một thao tác đánh dấu đã đọc lặp lại, insert `ON CONFLICT DO NOTHING` và rollback đều không có thay đổi để phát.
- [ ] Khi listener mất kết nối, đánh dấu chưa sẵn sàng và đóng các stream local. Đăng ký lại `LISTEN` với backoff, rồi cho phép kết nối mới. FE tải lại dữ liệu đang mở sau khi stream thiết lập lại. Khi hàng đợi bị tràn, dùng cùng đường phục hồi này để tránh tab giữ dữ liệu cũ.

```sql
PERFORM pg_notify('agridrone_notification_changed', NEW.id::text);
```

- [ ] Xác nhận hai mốc trực tiếp từ baseline trước khi lập fixture. `V3OrderLifecycleActions.RequestCancellationAsync` đã ghi notice cho Admin khi Owner gửi yêu cầu hủy. `AssignManagerAsync` đã ghi notice cho Manager mới khi người phụ trách thực sự đổi. Tín hiệu chuông tự bao phủ các notice này qua trigger insert. Giữ `target: null` cho thông báo hủy/đối soát của Admin theo hợp đồng hiện hành. [V3OrderLifecycleActions](../../../backend/src/BuildingBlocks/AgriDrone.Database/Surveys/V3OrderLifecycleActions.cs).
- [ ] Chạy build chuẩn. Tiêu chí nghiệm thu Đợt 1 được ghi ở cuối kế hoạch.

## Đợt 2 · Cập nhật màn khảo sát

**Bàn giao** — Áp `20261130140000_SurveyRealtimeSignals` sau migration Đợt 1. Stream hiện dùng thêm kênh PostgreSQL `agridrone_survey_changed` và vẫn phát hai loại frame theo hợp đồng. Khi Manager mất phân công, các tab của Manager đó tải lại dữ liệu qua cơ chế reconnect hiện có. Ca tích hợp và kiểm tra qua FE/proxy nằm ở V3-T51–T54.

### 4. Nối nguồn ghi và định tuyến theo quyền đọc

**File tạo** — `backend/src/BuildingBlocks/AgriDrone.IntegrationContracts/Surveys/SurveyRealtimeChange.cs`, `backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SurveyRealtimeAudienceReader.cs`, migration `SurveyRealtimeSignals` và SQL helper trong `backend/src/BuildingBlocks/AgriDrone.Database/Migrations`.

**File sửa** — `PostgresRealtimeListener.cs`, `SseConnectionRegistry.cs` và `SseStreamWriter.cs` của Đợt 1. Dùng các điểm ghi trong bảng bên dưới để kiểm chứng phạm vi trigger và bổ sung lệnh SQL cùng transaction ở các nhánh cần dữ liệu trước thay đổi.

- [ ] Dùng payload nội bộ gồm loại, khóa bản ghi nguồn và đối tượng đọc tương ứng. Xác định `tenantId`, `farmId`, `orderId` từ DB và kiểm sự nhất quán trước khi gửi. Chỉ ánh xạ sang một trong hai hình dạng công khai bên dưới. Dùng lại quy tắc đọc yêu cầu Admin, đọc đơn Owner, phân công Manager và quyền đọc hồ sơ tương ứng. Dùng quản trị hiện hành từ DB cho phiên Admin. Chỉ mở rộng danh sách người nhận của một sự kiện nếu API đọc tương ứng cho phép.
- [ ] Giữ khóa idempotency, version và audit hiện có của từng luồng. Phát theo `INSERT` thành công hoặc thay đổi nghiệp vụ có `OLD ... IS DISTINCT FROM NEW ...` trên cột liên quan. Với SQL gọi từ luồng nghiệp vụ, chỉ gọi sau khi đã qua nhánh replay và ghi thay đổi tương ứng trong cùng transaction. Hai lần đổi lịch có hai mốc riêng. Callback lặp và update không đổi giá trị không phát tín hiệu mới.
- [ ] Một commit có thể làm đổi nhiều tài nguyên. Duyệt yêu cầu và tạo đơn phát cả `SURVEY_REQUEST` và `SURVEY_ORDER`. Thanh toán phát `SURVEY_PAYMENT` tại mốc đã ghi nhận tiền. Chỉ phát `SURVEY_RESULT` tại mốc quyền đọc bản phát hành thay đổi. Khi hoàn tiền chất lượng làm thu hồi quyền xem bản phát hành, gửi `QUALITY_REFUND` và `SURVEY_RESULT` cho các phạm vi có liên quan.

```text
event: survey.changed
data: {"type":"SURVEY_REQUEST","requestId":"10000000-0000-4000-8000-000000000001"}

event: survey.changed
data: {"type":"SURVEY_PAYMENT","orderId":"10000000-0000-4000-8000-000000000002","farmId":"10000000-0000-4000-8000-000000000003"}

```

| Loại | Điểm ghi cần nối | Phạm vi tải lại |
| --- | --- | --- |
| `SURVEY_REQUEST` | `survey.request_quote_snapshots` khi tiếp nhận V3. `survey.survey_requests.status` khi `StartSurveyRequestReviewCommandHandler`, `ApproveSurveyRequestCommandHandler` hoặc `RejectSurveyRequestCommandHandler` làm đổi trạng thái. | Danh sách và chi tiết yêu cầu của Admin có quyền đọc. |
| `SURVEY_ORDER` | `survey.survey_orders` khi tạo hoặc chuyển trạng thái V3. `SurveyCaptureExecutionCoordinator` và bảng lịch/attempt history cho đề xuất lịch, xác nhận, yêu cầu đổi lịch và bay lại. Nối cả quyết định hủy của coordinator và yêu cầu hủy chờ Admin ở `V3OrderLifecycleActions`. Nối đổi Manager trực tiếp ở `V3OrderLifecycleActions` và thay đổi `identity.farm_manager_assignments` cho phân công theo nông trại. | Danh sách và chi tiết đơn theo vai trò, lịch và lịch sử lần bay của Manager. |
| `SURVEY_PAYMENT` | Tạo invoice revision từ `SurveyInvoiceTransaction`, kể cả `due_amount = 0`. Trạng thái checkout, callback và làm thay đổi funding từ `ProcessSurveyPaymentEventCommandHandler`, gồm cọc, số dư, receipt, reversal và đối soát. Nối các thay đổi được ghi bởi `V3FundingReconciliationTransaction` và `V3OrderLifecycleActions.RecordCancellationRefundTransferAsync`. | Đơn, hóa đơn, checkout và lịch sử thanh toán mà mỗi vai trò được đọc. |
| `SURVEY_RESULT` | Bản ghi phát hành trong `survey.v3_survey_releases` từ `SurveySettlementReleaseCoordinator`. Thu hồi theo `survey.quality_refund_cases` khi chuyển sang `Refunded` và trỏ đúng `v3_publication_id`, khớp cách `V3SurveyReleaseStore` và `V3OwnerSurveyResults` đọc quyền hiện tại. Nối tín hiệu thay thế tại transaction của writer thay thế khi nghiệp vụ đó sẵn sàng. Baseline đang ràng buộc một bản phát hành mỗi đơn. | Owner tải lại kết quả, lịch sử phiên bản bản đồ và trạng thái đơn. Với thu hồi, định tuyến đến Owner còn đọc được đơn, dù endpoint kết quả sẽ từ chối bản phát hành vừa thu hồi. |
| `QUALITY_REFUND` | Insert hồ sơ V3 và các lần đổi trạng thái phát sinh từ `QualityRefundWorkflow` khi gửi, xác minh, quyết định và ghi nhận chuyển khoản. Xác minh của Manager được nhận diện qua `manager_verified_at` vì trạng thái vẫn là `Submitted`. | Hồ sơ hoàn tiền của đúng đơn theo vai trò và hàng đợi Admin được phép đọc. |

- [ ] Với phân công trực tiếp, trigger dùng bản ghi `OLD` và `NEW` cùng `notification.survey_order_manager_id` để xác định Manager cũ và Manager mới trong transaction. Với đổi hoặc kết thúc phân công nông trại, đối chiếu Manager cũ từ assignment và chỉ tác động đến các đơn phụ thuộc assignment đó. Đơn có Manager được chỉ định trực tiếp vẫn theo quyền đọc của đơn. Gửi `SURVEY_ORDER` cho Manager mới đủ quyền. Đóng stream của Manager vừa mất quyền để FE reconnect và tải lại danh sách/chi tiết đang mở. [Quyền Manager đọc đơn](../../../backend/src/BuildingBlocks/AgriDrone.Database/Surveys/SystemManagerSurveyOrderQueries.cs).
- [ ] Kiểm lại phần thay thế kết quả khi writer thực tế được tích hợp. Schema hiện hành có `UNIQUE (survey_order_id)` nên việc thay thế cùng một đơn phụ thuộc vào workflow phát hành/thay thế và không được mô phỏng bằng sự kiện SSE. [Schema phát hành](../../../backend/src/BuildingBlocks/AgriDrone.Database/Migrations/20261126150000_AddV3SurveyReleases.cs).
- [ ] Chạy build chuẩn. Đối chiếu một lượt nguồn ghi thật trước khi ghi nhận từng mốc đã nối, đặc biệt callback tiền, request hủy chờ Admin, và kết quả thu hồi sau hoàn tiền.

## 5. Triển khai và nghiệm thu ở V3-10

**File kiểm tra** — `infrastructure/caddy/Caddyfile`, `backend/src/AgriDrone.Api/Program.cs`, `backend/tests/AgriDrone.IntegrationTests/WebNotificationStoreTests.cs`, `docs/testing/v3-business-acceptance.md`. Bổ sung `backend/tests/AgriDrone.IntegrationTests/RealtimeNotificationStreamTests.cs` để bắt các hồi quy commit, fan-out và thu hồi quyền mà suite inbox hiện tại không bao phủ.

- [ ] Áp migration bằng quy trình migrator hiện có rồi triển khai API. Xác nhận các instance đã đăng ký listener. Kiểm HTTPS qua URL FE sử dụng, gồm `OPTIONS` khi khác origin, Bearer header, heartbeat và thời điểm frame đến. Caddy có cơ chế flush tức thời cho `text/event-stream`. Kiểm cả lớp encode hiện có và cấu hình CloudFront nếu đường API thực sự đi qua CloudFront, gồm cache, chuyển tiếp `Authorization`, thời gian chờ giữa các gói và thời gian tối đa của response. [Caddy streaming](https://caddyserver.com/docs/caddyfile/directives/reverse_proxy#streaming) · [CloudFront origin timeouts](https://docs.aws.amazon.com/AmazonCloudFront/latest/DeveloperGuide/DownloadDistValuesOrigin.html#response-timeout).
- [ ] **Chuông** — Mở hai tab. Tạo yêu cầu Owner hoặc intake fixture V3 bằng cấu hình nghiệm thu được phép, xác nhận Admin đúng quyền nhận tín hiệu trước vòng polling kế tiếp. Kiểm insert, đọc một, đọc hết, đọc lặp, replay `Idempotency-Key`, dedup một bản ghi mỗi người nhận và rollback không phát. Xác minh Owner khác tenant và Manager chưa được phân công không nhận dữ liệu hay cập nhật được bản ghi. Kiểm riêng notice Admin chờ quyết định hủy.
- [ ] **Khảo sát** — Mở màn bằng nhiều vai trò. Kiểm gửi → bắt đầu duyệt → duyệt/từ chối, giao hoặc đổi Manager, lịch/đổi lịch, bay lại, hủy, cọc và số dư, invoice có và không có số tiền phải trả, đối soát, phát hành và thu hồi khi hoàn tiền, hồ sơ khiếu nại qua từng trạng thái. Với một callback lặp, xác nhận ledger và phát hành giữ một lần ghi nhận. Mở song song hai đơn, kiểm chỉ truy vấn đang mở của đơn bị đổi tải lại và nội dung form đang nhập được giữ. Ghi riêng kết quả nghiệm thu thay thế bản phát hành theo trạng thái thực tế của writer nghiệp vụ.
- [ ] **Phiên và phục hồi** — Kiểm JWT hết hạn, logout một phiên trong khi phiên khác của cùng tài khoản còn hiệu lực, đổi tenant, thu hồi membership/role và Manager bị gỡ. Chạy hai API cùng DB, giữ stream ở API B và ghi thay đổi qua API A. Ngắt riêng listener DB, ngắt mạng, khởi động lại API và mô phỏng tab đọc chậm. Sau reconnect, chuông, đơn và hồ sơ đang mở phải về trạng thái hiện tại qua GET.
- [ ] **Handoff FE** — Chạy chung với client đang dùng thực tế để kiểm frame, refresh token, vô hiệu cache đúng query và polling khi SSE tạm gián đoạn. Đường dẫn từ chuông Admin đến đúng đơn là hạng mục FE nếu cần thay `target: null` theo hợp đồng; nghiệm thu SSE giữ cách hiển thị hiện tại trong lúc route đó chưa được nối.
