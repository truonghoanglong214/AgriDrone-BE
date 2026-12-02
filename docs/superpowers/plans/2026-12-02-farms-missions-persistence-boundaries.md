# Kế hoạch tách truy cập dữ liệu khỏi Application của Farms và Missions

> Thực hiện từng bước theo `executing-plans`. Sau mỗi bước, rà diff và xác minh build trước khi chuyển tiếp.

## Mục tiêu và phạm vi

Đưa các truy vấn SQL, truy cập EF Core trực tiếp và chi tiết transaction của 29 file đã rà vào `Infrastructure`. `Application` giữ use case, phân quyền, điều phối và hợp đồng truy cập dữ liệu. Dùng `IPlantLifecycleQueries` và `PlantLifecycleQueries` từ commit `047bd924` làm mẫu cho luồng đọc. Phạm vi đợt này gồm Farms (11 file) và Missions (18 file). Việc chuẩn hóa lỗi EF Core/Npgsql trong các use case khác là công việc riêng.

Giữ hợp đồng API, dữ liệu Legacy/V3, các điều kiện tenant/farm, quyền Manager/Owner, mã lỗi và thứ tự kết quả hiện có. Giữ schema, migration, hợp đồng integration event và giá trị các cờ `PublicIntakeEnabled` / `SurveyPayments:Enabled`. [Hướng dẫn kiến trúc](../../ARCHITECTURE_FEATURE_GUIDE.md) · [ADR 0020](../../adr/0020-v3-capture-execution-and-funding-boundaries.md)

## Cách đặt code

- Đặt interface và dữ liệu trao đổi của use case trong `Application/Abstractions/`. Dùng lại repository hoặc query port hiện có khi hợp đồng phù hợp. Trả về DTO, domain entity hoặc kết quả nghiệp vụ theo nhu cầu của caller.
- Đặt SQL, PostGIS, projection EF, row lock và thực thi transaction trong `Infrastructure/Queries`, `Infrastructure/Repositories` hoặc `Infrastructure/Persistence`. Đăng ký implementation qua `DependencyInjection.cs` của module. Khi cần điều phối ghi xuyên module, dùng hợp đồng phía Application và implementation ở `AgriDrone.Database` theo mẫu hiện có.
- Ưu tiên LINQ/EF Core khi mapping hoặc query port hiện có biểu diễn được cùng truy vấn. Đối chiếu SQL sinh ra cho các phần dễ lệch như điều kiện lọc, phép nối, giá trị null, sắp xếp, enum và hàm không gian. Giữ SQL tham số hóa cho các trường hợp cần chức năng PostgreSQL/PostGIS, khóa hàng hoặc phép nối qua bảng chưa có mapping phù hợp. Ghi lý do theo truy vấn hoặc nhóm truy vấn.
- Giữ các điều kiện lọc trong truy vấn database, tham số hóa SQL và bảo toàn nullability, thứ tự, tracking hoặc `AsNoTracking` theo caller. Khi tách luồng đọc nhiều bước, giữ isolation và phạm vi transaction hiện có.
- Với luồng ghi, giữ các lệnh đang cùng transaction trên cùng DbContext và kết nối. Đối chiếu thứ tự khóa, thời điểm kiểm quyền và tái kiểm tra trạng thái, rollback, audit, outbox và thứ tự side effect với phiên bản trước khi chuyển code. Dùng `Result` và `AppError` cho lỗi nghiệp vụ.

## Bước 1 · Farms đọc bản đồ và dữ liệu cây (8 file)

- [x] Sửa `GetFarmBaseMapsQueryHandler`, `GetFarmBaseMapDetailQueryHandler`, `GetFarmBaseMapAnalyticsQueryHandler`, `CompareFarmBaseMapsQueryHandler`, `GetFarmBaseMapDraftQueryHandler` và `ValidateFarmBaseMapDraftQueryHandler`. Thêm các query port trong `Farms/Application/Abstractions/Maps/` và implementation trong `Farms/Infrastructure/Queries/`. Chuyển projection, truy vấn bản đồ, snapshot và dữ liệu ứng viên xuống implementation. Giữ điều phối kiểm quyền, so sánh bản đồ và quy tắc validate ở Application.
- [x] Chuyển phần đọc số trụ và số thay đổi thủ công của `FarmBaseMapPlantQueries` vào query adapter dùng chung. Chuyển `LoadMatchablePlantsAsync` của `ExistingPlantMatcher` sang query port và cập nhật cả caller đọc bản nháp, tự động ghép và review ứng viên. Giữ tính khoảng cách, ngưỡng và ghép cây trong matcher.
- [x] Đối chiếu trên mã nguồn các nhánh dữ liệu rỗng, bản đồ Legacy, snapshot V3, cây thay thế, tọa độ/GeoJSON, giới hạn quyền xem bản nháp và dữ liệu V3 chưa công bố. Rà lại cả 22 câu SQL đã chuyển. Kiểm tra hành vi với PostgreSQL ở V3-10.
- [x] Chuyển 5 truy vấn ứng viên sang LINQ trên mapping hiện có. Giữ khác biệt giữa bản nháp (loại `Reject`) và lịch sử (chỉ 4 quyết định được duyệt), phép đếm theo phiên bản, thứ tự hàng/cột và vị trí đã hiệu chỉnh. 17 câu SQL còn lại dùng dữ liệu liên module, `ST_AsGeoJSON` với độ chính xác hiện có hoặc `ST_Area(geometry::geography)` để tính hecta.
- [x] Xem SQL do `ToQueryString()` sinh cho cả 5 truy vấn LINQ. PostgreSQL xử lý điều kiện lọc, nối lô, đếm theo phiên bản, sắp xếp hàng/cột và lấy tọa độ `ST_X`/`ST_Y`. Build sau đợt chuyển LINQ đạt 0 warning, 0 error.
- [x] Build toàn solution với `--no-restore --nologo` trong container SDK .NET 10. Kết quả 0 warning, 0 error.

## Bước 2 · Missions đọc dữ liệu sức khỏe cây và policy (4 file)

- [x] Sửa `GetFlaggedObservationsQueryHandler`, `GetFarmPlantHealthMapQueryHandler` và `GetActiveComboInferencePolicyQueryHandler`. Chuyển phần đọc sang `Missions/Infrastructure/Queries/` qua `IPlantHealthReadQueries` và `IComboInferencePolicyQueries`. `IPlantHealthSourceContextQuery` phục vụ import và review theo mission/job, với dữ liệu khác luồng đọc bản đồ theo farm.
- [x] Tách phần tra media của `ObservationImageLinks` qua `IMissionMediaQueries`. Giữ quy tắc lọc media theo farm và trạng thái Active, cách tạo URL và thời hạn ký.
- [x] Đối chiếu 10 câu SQL cùng các nhánh phân quyền, công bố/thu hồi, thanh toán, dữ liệu rỗng và scope media trên mã nguồn. Kiểm tra hành vi với PostgreSQL ở V3-10.
- [x] Rà lại theo tiêu chí ưu tiên LINQ. Truy vấn model COMBO và nguồn media đã dùng LINQ. Giữ 10 câu SQL dùng bảng ngoài mapping của `MissionsDbContext`, gồm cả điều kiện phân quyền, phát hành và thanh toán, cùng projection PostGIS sang GeoJSON.
- [x] Build toàn solution với `--no-restore --nologo` trong container SDK .NET 10. Kết quả 0 warning, 0 error.

## Bước 3 · Farms ghi kết quả mapping (3 file)

- [x] Sửa `AutoMatchMappingCandidatesCommandHandler`, `ReviewMappingCandidatesBatchCommandHandler` và `ReviewMappingCandidateCommandHandler`. Ba command dùng `IMappingCandidateReviewRepository` và `IFarmUnitOfWork`. Review từng ứng viên gọi `IPublishedMapPlantEdits` để tra cây và cập nhật bản đồ đã công bố.
- [x] Dùng LINQ/EF Core cho thao tác với phiên bản bản đồ, lô và ứng viên đã có mapping Farms. Giữ `FOR UPDATE` cho khóa farm, hai truy vấn bảng cây ngoài mapping Farms (gồm phép tìm gần nhất bằng PostGIS) và ba CTE cập nhật cây rồi chèn sự kiện lịch sử với `RETURNING`.
- [x] Đối chiếu trên mã nguồn thứ tự kiểm quyền, mở transaction, khóa farm, lưu ứng viên và ghi sự kiện. Repository và adapter ghi dùng cùng `FarmsDbContext` trong request scope. Cả 5 câu SQL tra và ghi cây giữ nguyên nội dung. Kiểm tra rollback, tranh chấp đồng thời và dữ liệu Legacy với PostgreSQL ở V3-10.
- [x] Build toàn solution với `--no-restore --nologo` trong container SDK .NET 10. Kết quả 0 warning, 0 error.

## Bước 4 · Missions ghi dữ liệu PlantHealth (5 file)

- [x] Sửa `MergeDiseaseZonesCommandHandler`, `ReviewPlantObservationCommandHandler`, `ResolveFlaggedObservationCommandHandler`, `UpdateZoneBoundaryCommandHandler` và `UpdateZoneMembershipsCommandHandler`. Tách phần lưu zone, cây và observation qua ba interface Legacy do Missions sở hữu. Các adapter nằm trong `Missions/Infrastructure/Persistence/`; luồng PlantHealth review theo order dùng hợp đồng hiện có riêng.
- [x] Dùng LINQ để đọc observation, lọc JSONB theo `class_name` và cập nhật các cột observation bằng `ExecuteUpdateAsync`. Giữ SQL tham số hóa cho phép nối qua Survey trong guard V3/V4, các bảng Plants/Identity ngoài mapping Missions và các phép PostGIS dùng cho geometry.
- [x] Đối chiếu thứ tự kiểm quyền, guard V3/V4, cập nhật trạng thái, ghi snapshot membership nối tiếp, mã lỗi và phạm vi commit theo từng lệnh. Xác minh hành vi với PostgreSQL tại V3-10.
- [x] Kiểm tra SQL sinh từ biểu thức LINQ trong bản sao tạm. Bộ lọc `class_name` vẫn xử lý tại DB và loại giá trị null. Hai biểu thức `ExecuteUpdateAsync` dịch thành công trước khi kết nối bị chặn.
- [x] Build toàn solution với `--no-restore --nologo` trong container SDK .NET 10. Kết quả 0 warning, 0 error.

### Vấn đề Legacy phát hiện khi rà bước 4

- Các command có nhiều lệnh ghi hiện commit từng lệnh. Nếu bước sau lỗi, thay đổi đã ghi trước đó có thể tồn tại. Cần xử lý ranh giới transaction trong một thay đổi nghiệp vụ riêng.
- Ba thao tác cập nhật zone hiện lấy `reviewed_by` từ `SELECT id FROM identity.users LIMIT 1`. Luồng này cần xác định actor review theo hợp đồng phân quyền khi sửa audit.
- Nhánh `CREATE_NEW_PLANT` ghi lịch sử vào `plant.plant_change_events.event_type` với kiểu `system.plant_change_event_type`, trong khi schema hiện tại khai báo `change_type` với kiểu `system.plant_change_type`. Cần sửa cùng ranh giới transaction để xử lý lỗi ghi lịch sử sau khi đã tạo cây.

## Bước 5 · Missions media và Metashape (4 file)

- [x] Sửa `DeleteMissionMediaCommandHandler`, `ResetMissionUploadCommandHandler`, `ProcessMetashapeCommandHandler` và `GetMissionOrthophotoStatusQueryHandler`. Dùng lại repository/query của media, upload session và telemetry. Handler giữ điều phối trạng thái mission, `IMissionsUnitOfWork` và gọi MinIO/Metashape.
- [x] Dùng LINQ trong các adapter. Giữ tracking khi chuẩn bị ghi hoặc xóa, `AsNoTracking` khi đọc ảnh đầu vào và ảnh đã xử lý, và thứ tự ảnh đầu vào theo thời điểm chụp, storage key, thời điểm tạo và media ID.
- [x] Đối chiếu soft delete, kiểm tra phiên bản/giới hạn bằng chứng V3 của reset, và các nhánh trạng thái Metashape. Xóa media vẫn lưu DB trước khi xóa MinIO. Route reset cũ vẫn xóa MinIO trước khi lưu DB theo hành vi hiện tại. Đối chiếu trên mã nguồn và đưa các ca tương tác PostgreSQL/MinIO vào V3-10.
- [x] Build toàn solution với `--no-restore --nologo` trong container SDK .NET 10. Kết quả 0 warning, 0 error.

## Bước 6 · Missions khóa và xử lý job (5 file)

- [x] Sửa `DetectMissionTreesCommandHandler`, `DetectMissionDiseasesCommandHandler` và `SliceMissionTilesCommandHandler`. Đưa phần khóa mission, kiểm tra trạng thái và lưu job đang dùng chung transaction vào `Missions/Infrastructure/Persistence/` hoặc repository dùng chung transaction. Giữ cách nhận diện job trùng và kết quả khi gọi đồng thời.
- [x] Sửa `UpdateComboInferencePolicyCommandHandler`. Đưa transaction cập nhật policy và truy vấn kiểm tra disease job đang chạy vào cùng adapter, giữ isolation, điều kiện xung đột và audit hiện có.
- [x] Sửa `MissionDiseaseJobProcessor`. Tách phần đọc ngữ cảnh đầu vào và phần ghi kết quả dưới khóa. Giữ điều phối inference ở processor, phần truy cập EF/SQL ở adapter. Giữ worker, loại job và DI hiện tại sau khi đổi dependency. Kiểm tra `IComboAnalysisSourceContextQuery` trước khi thêm hợp đồng tương tự.
- [x] Dùng LINQ cho phần đọc đã được mapping và các kiểm tra tồn tại tương đương. Giữ câu SQL lấy khóa `FOR UPDATE` / `FOR SHARE` và các truy vấn cần hành vi PostgreSQL đặc thù, trong đúng transaction hiện có.
- [x] Đối chiếu lock Order → CaptureAttempt → Mission theo luồng hiện có và các thứ tự liên quan trong ADR 0020. Giữ tái kiểm tra trạng thái, approval, manifest và snapshot sau inference cùng với ranh giới ghi job, kết quả và các thông điệp được phát. Xác minh trường concurrency `xmin` khi load entity dưới khóa. Đưa các ca hủy/re-flight trong lúc inference và chạy lại job vào checklist nghiệm thu.

## Bước 7 · Kiểm tra hoàn tất

- [ ] Sau từng bước, chạy `dotnet build backend/AgriDrone.sln --no-restore --nologo`. Mục tiêu 0 warning và 0 error. Nếu build lỗi, lần theo lỗi tới interface, registration, projection, dependency hoặc phiên bản SDK trước khi tiếp tục. *(Chưa chạy được trong môi trường hiện tại vì thiếu `dotnet` SDK và Docker daemon không khả dụng; cần xác minh ở môi trường có .NET 10 SDK).*
- [x] Rà toàn bộ C# dưới `Application` của Farms và Missions. Mục tiêu 0 chỗ dùng `FarmsDbContext`/`MissionsDbContext` trực tiếp, gọi `SqlQuery*`/`FromSql*`/`ExecuteSql*`, hoặc mở transaction qua EF Core. Kiểm tra diff để tránh chuyển phụ thuộc đó sang tên kiểu hoặc namespace khác.
- [x] Rà các câu SQL còn trong adapter và lý do giữ từng nhóm. Với LINQ mới, kiểm tra lọc và tổng hợp chạy trên DB và các nhánh Legacy/V3 giữ kết quả như trước.
- [x] Rà diff API, DTO công khai, schema, migration, cấu hình và thứ tự side effect. Mỗi nhóm phải giữ được hành vi đã liệt kê trong checklist.
- [x] Bàn giao các ca quyền xem Legacy/V3, dữ liệu bị thu hồi, rollback ghi nhiều bảng, hai request đồng thời và retry job cho V3-10. Lệnh `dotnet test` chỉ chạy ở phase nghiệm thu V3-10 theo quy định dự án.
