# Bàn giao FE · Realtime thông báo và khảo sát AgriDrone

Owner, System Manager và System Admin dùng chung một kết nối SSE trong mỗi tab. Khi backend báo dữ liệu đã đổi, FE gọi các API GET hiện có để lấy trạng thái mới nhất. Các bảng dưới đây dùng `API_ORIGIN` làm origin của backend, gồm scheme và hostname, ví dụ `https://api.example.com`.

## 1. Mở kết nối

```http
GET /api/notifications/stream
Authorization: Bearer <accessToken>
Accept: text/event-stream
```

- Mở bằng `fetch` và đọc `response.body` theo luồng. `EventSource` của trình duyệt không có tham số để gắn header `Authorization`. Giữ access token trong luồng xác thực hiện tại của ứng dụng.
- Access token cho SSE phải có claim `sid` do backend cấp. Khi gọi `POST /api/auth/login` hoặc `POST /api/auth/select-tenant`, gửi `X-AgriDrone-Session: 1` và `credentials: 'include'` để nhận cookie phiên web. Sau khi khôi phục phiên, dùng `session.accessToken` do `POST /api/auth/refresh` trả về. Token cũ thiếu `sid` vẫn dùng được với REST. [Khôi phục phiên web](v3-fe-mobile-handoff.md#9-khôi-phục-phiên-đăng-nhập)
- Refresh và logout dùng cookie `HttpOnly`, header `X-AgriDrone-Session: 1` và `credentials: 'include'`. Browser gửi `Origin` do trình duyệt quản lý. Origin FE cần nằm trong allowlist của API thông báo và allowlist Auth tương ứng.
- Stream thành công trả `200`, `Content-Type: text/event-stream` và `Cache-Control: private, no-store`. Frame dùng UTF-8 và kết thúc bằng một dòng trống. Backend gửi `: heartbeat` ngay khi mở và sau khoảng 15 giây nhàn rỗi. Heartbeat giữ kết nối và có thể bỏ qua khi cập nhật giao diện.

## 2. Xử lý sự kiện

```text
: heartbeat

event: notifications.changed
data: {}

event: survey.changed
data: {"type":"SURVEY_REQUEST","requestId":"10000000-0000-4000-8000-000000000001"}

event: survey.changed
data: {"type":"SURVEY_PAYMENT","orderId":"10000000-0000-4000-8000-000000000002","farmId":"10000000-0000-4000-8000-000000000003"}

```

| Sự kiện | FE làm mới |
| --- | --- |
| `notifications.changed` | Gọi lại số chưa đọc và danh sách chuông nếu đang mở. Dùng giá trị server trả về để cập nhật badge. |
| `survey.changed` · `SURVEY_REQUEST` | Danh sách yêu cầu Admin và chi tiết có cùng `requestId`. |
| `survey.changed` · `SURVEY_ORDER` | Danh sách đơn theo vai trò. Chi tiết, lịch và lịch sử lần bay đang mở của đúng `orderId`. |
| `survey.changed` · `SURVEY_PAYMENT` | Hóa đơn, lịch sử thanh toán và trạng thái đơn của đúng `orderId`. Admin và Manager làm mới truy vấn đơn đang hiển thị. |
| `survey.changed` · `SURVEY_RESULT` | Owner đọc lại kết quả của `orderId` và lịch sử kết quả của `farmId`. Nếu API trả `404` hoặc `403` sau khi quyền xem thay đổi, bỏ kết quả cũ khỏi màn hình và cache của truy vấn đó. |
| `survey.changed` · `QUALITY_REFUND` | Hồ sơ khiếu nại và cửa sổ khiếu nại của đúng `orderId` theo quyền đọc. Admin cũng làm mới hàng đợi hoàn tiền đang mở. |

`SURVEY_REQUEST` có `requestId`. Bốn loại khảo sát còn lại có `orderId` và `farmId`. Tất cả ID là UUID khác rỗng. `QUALITY_REFUND` trên SSE dùng `orderId` để tải lại danh sách hồ sơ. `caseId` có trong `target` của mục thông báo khiếu nại lấy qua REST.

- Dùng khóa cache gồm phạm vi đăng nhập và ID tài nguyên. Đánh dấu dữ liệu tương ứng cần cập nhật và tải ngay các truy vấn đang mở. Các truy vấn chưa mở tải lại khi người dùng quay về màn đó. Nhiều frame liên tiếp có thể dẫn đến cùng một lần refetch.
- Giữ nội dung đang nhập và phiên bản mà người dùng bắt đầu chỉnh sửa. Khi lưu gặp xung đột phiên bản, dùng luồng xử lý xung đột của màn hiện tại.
- Khi Manager bị gỡ phân công, backend đóng stream của Manager đó. FE nối lại bằng phiên còn hiệu lực, tải lại danh sách đơn và bỏ dữ liệu chi tiết đã mất quyền đọc khi API trả `403` hoặc `404`.
- Backend đã có tín hiệu phát hành và thu hồi kết quả sau hoàn tiền chất lượng. Thay thế bản phát hành trên cùng một đơn sẽ được nối khi backend có luồng nghiệp vụ thay thế.

## 3. REST cho chuông

| Method và URL | Xử lý |
| --- | --- |
| `GET /api/notifications?pageSize=20&unreadOnly=false` | Nhận `{ items, nextCursor }`, mới nhất trước. `pageSize` từ 1 đến 100. Gửi lại `nextCursor` nguyên dạng qua tham số `cursor`. Giá trị `null` nghĩa là hết trang. |
| `GET /api/notifications/unread-count` | Nhận `{ "unreadCount": 3 }`. |
| `PATCH /api/notifications/{notificationId}/read` | `204` khi đã đánh dấu đọc hoặc mục đã đọc. `404` với mục ngoài phạm vi. |
| `POST /api/notifications/read-all` | `204`. Chỉ những mục chưa đọc trong phạm vi phiên hiện tại ở thời điểm thao tác được đánh dấu. |

Một mục có `id`, `title`, `message`, `farmName`, `createdAt`, `isRead` và `target`. Hiển thị `title` và `message` dưới dạng văn bản. `farmName` và `target` có thể là `null`. Chọn route FE từ `target.type`, ID và vai trò theo bảng điều hướng trong hợp đồng. Với `target: null`, hiển thị mục và thao tác đọc. Thông báo Admin về hủy và đối soát đang dùng cách này. Sau mutation thành công, đối soát số chưa đọc và danh sách đang mở qua REST để giao diện chính xác cả khi stream gián đoạn. [Hợp đồng thông báo và điều hướng](../../Codex-Plan/realtime-notification-api.md#api-thông-báo)

## 4. Vòng đời trên FE

1. Gắn kết nối vào lớp quản lý phiên của ứng dụng. Mở sau khi có access token và phạm vi Owner, Manager hoặc Admin. Khi mở thành công lần đầu hoặc nối lại, đối soát chuông và các truy vấn khảo sát đang mở. Backend gửi trạng thái thay đổi cho các phiên đang kết nối; việc đọc lại qua GET bù các thay đổi xảy ra khi tab mất kết nối.
2. Dùng `AbortController` để dừng khi logout, đổi tenant hoặc khi thay kết nối. Bỏ qua kết quả GET và callback còn dở từ phạm vi đăng nhập cũ. Mỗi lần kết nối đọc access token mới nhất từ trình quản lý phiên.
3. Khi stream lỗi hoặc kết thúc, dùng quy tắc bên dưới. Trong lúc tab đang hoạt động, đối soát chuông qua REST mỗi 30 giây và giữ cơ chế tải lại hiện có của màn khảo sát.

| Trạng thái stream | FE xử lý |
| --- | --- |
| `401` khi mở | Dùng một lần refresh qua trình quản lý phiên dùng chung rồi thử lại bằng token mới. Nếu refresh trả `401`, đi theo luồng đăng nhập lại. Nếu refresh trả `409`, phối hợp với lần refresh đang chạy theo hợp đồng Auth. |
| `403` khi mở | Dừng SSE của phạm vi hiện tại và xử lý quyền. Mở lại khi phạm vi đăng nhập thay đổi. |
| `404` hoặc phản hồi thành công có loại nội dung khác SSE | Giữ polling REST. Kiểm tra API origin, proxy và phiên bản backend đã triển khai. |
| `503`, lỗi tạm thời, mất mạng hoặc stream kết thúc | Kết nối lại với backoff. Sau khi nối thành công, tải lại dữ liệu đang mở. |
| FE chủ động abort | Kết thúc lần kết nối đó. Chỉ mở lại nếu trình quản lý phiên bắt đầu một kết nối mới. |

## 5. Mẫu JavaScript mở một lần kết nối

Gọi hàm dưới đây từ trình quản lý phiên. `onOpen` lên lịch đối soát dữ liệu. `onEvent` xử lý theo tên sự kiện và bảng ở mục 2. Vòng lặp reconnect và refresh nằm ở trình quản lý phiên để các tab và các request dùng chung cơ chế Auth hiện có.

```js
export async function openAgriDroneRealtime({
  apiOrigin, accessToken, signal, onOpen, onEvent,
}) {
  const url = new URL('/api/notifications/stream', apiOrigin);
  const response = await fetch(url, {
    headers: {
      Authorization: `Bearer ${accessToken}`,
      Accept: 'text/event-stream',
    },
    credentials: 'omit',
    cache: 'no-store',
    signal,
  });

  const contentType = response.headers.get('content-type')
    ?.split(';', 1)[0].trim().toLowerCase();
  if (response.status !== 200 || contentType !== 'text/event-stream' || !response.body) {
    await response.body?.cancel().catch(() => {});
    return { kind: 'http', status: response.status, contentType };
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffered = '';

  try {
    signal.throwIfAborted();
    onOpen();

    for (;;) {
      const { value, done } = await reader.read();
      if (done) return { kind: 'closed' };
      buffered += decoder.decode(value, { stream: true });

      let boundary;
      while ((boundary = buffered.indexOf('\n\n')) !== -1) {
        const frame = buffered.slice(0, boundary);
        buffered = buffered.slice(boundary + 2);
        signal.throwIfAborted();

        const lines = frame.split('\n');
        const name = lines.find(line => line.startsWith('event:'))?.slice(6).trim();
        if (name !== 'notifications.changed' && name !== 'survey.changed') continue;

        const data = lines.filter(line => line.startsWith('data:'))
          .map(line => line.slice(5).replace(/^ /, '')).join('\n');
        let payload;
        try {
          payload = JSON.parse(data);
        } catch {
          continue;
        }
        onEvent(name, payload);
      }
    }
  } finally {
    await reader.cancel().catch(() => {});
    reader.releaseLock();
  }
}
```

Trước khi gọi refetch từ `onEvent`, kiểm tra `type` thuộc danh sách đã hỗ trợ và có đúng các ID bắt buộc. Khi hàm kết thúc hoặc ném lỗi, áp quy tắc reconnect ở mục 4. Với `AbortError` do `signal` đã bị hủy, bỏ kết quả của lần kết nối đó.

## 6. Kiểm tra tích hợp

Backend trên môi trường kiểm tra cần có hai migration `20261130130000_WebNotificationRealtimeSignals` và `20261130140000_SurveyRealtimeSignals`. Dùng access token của phiên web trên chính môi trường đó, rồi mở stream qua URL FE sẽ gọi.

```bash
curl -iN --max-time 35 \
  -H "Authorization: Bearer $ACCESS_TOKEN" \
  -H 'Accept: text/event-stream' \
  "$API_ORIGIN/api/notifications/stream"
```

1. Xác nhận `200`, header SSE và heartbeat đầu. Giữ cửa sổ mở để quan sát frame sau khi một phiên có quyền khác làm thay đổi dữ liệu. `curl` tự dừng sau 35 giây trong ví dụ này.
2. Mở hai tab cùng phiên. Đánh dấu một mục đã đọc ở tab A, kiểm badge và danh sách đang mở ở tab B cập nhật trước vòng polling 30 giây.
3. Mở hai đơn khác nhau. Đổi lịch hoặc thanh toán một đơn và xác nhận chỉ chi tiết đúng đơn được tải lại, cùng các danh sách đang mở có liên quan. Dữ liệu đang nhập trong form vẫn còn.
4. Thử đổi tenant, logout một phiên, gỡ phân công Manager và ngắt mạng. Sau reconnect xác nhận dữ liệu mới nhất được đọc qua REST và phạm vi cũ đã được dọn khỏi giao diện.
5. Trong DevTools của trình duyệt, kiểm tra `OPTIONS` nếu FE khác origin, khả năng gửi cookie ở các route Auth và việc frame đến theo thời gian thực qua proxy. [Ca nghiệm thu V3-T49 đến V3-T54](../testing/v3-business-acceptance.md#acceptance-scenarios)
