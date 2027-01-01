# Hạn thực hiện theo lịch khách xác nhận

Kế hoạch thực hiện tuần tự bằng executing-plans. .NET 10, EF Core và PostgreSQL.

- [x] Sửa ManagerFlightDeadlineTests, SurveyOrderManagerAssignmentTests và V3ManagerAssignmentAndDeadlineIntegrationTests. Kiểm tra lịch cách ba tháng, đổi trước giờ, biên bắt đầu và gia hạn có chứng cứ.
- [x] SurveyOrderManagerAssignment.CreateAssigned chỉ lưu chính sách. Bỏ ngày dự tính ở SurveyApprovalPrerequisiteResolver, ba orchestrator, email và V3OrderLifecycleActions. Khi đổi Manager dùng lịch đã xác nhận.
- [x] Trong transaction của SurveyAppointmentSchedulingRepository khóa phân công theo đơn. ConfirmSurveyAppointment tính cuối ngày địa phương cộng N ngày. RequestSurveyAppointmentReschedule xóa mốc chưa bắt đầu. Giữ hạn khi đã bắt đầu.
- [x] ManagerFlightDeadlineOverrunCoordinator kiểm tra Accepted và giờ bắt đầu khi gửi và duyệt. Xác thực lại bằng chứng khi duyệt.
- [x] Cập nhật cấu hình EF, snapshot và migration cho phân công đang mở. Giữ lịch sử đã đóng.
- [x] Soát diff, cập nhật tài liệu và chạy dotnet build backend/AgriDrone.sln --no-restore --nologo. Test dành cho V3-10.

Build với SDK .NET 10.0.405 thành công, 0 cảnh báo và 0 lỗi. Đã áp dụng đủ 148 migration trên DB local mới. EF còn 0 pending. Cột và ràng buộc mới hợp lệ, chưa có phân công cũ để kiểm tra chuyển đổi.
