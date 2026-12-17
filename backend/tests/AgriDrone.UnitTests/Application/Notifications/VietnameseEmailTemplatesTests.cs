using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.Modules.Notifications;
using AgriDrone.Modules.Notifications.Application.EmailTemplates;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AgriDrone.UnitTests.Application.Notifications;

public sealed class VietnameseEmailTemplatesTests
{
    private static readonly IReadOnlyCollection<EmailRecipient> Recipients =
        [new EmailRecipient("chu-trang-trai@example.vn", "Nguyễn Văn Đăk")];

    private static EmailTemplateRenderer CreateRenderer() =>
        new(
        [
            new TenantInvitationEmailTemplate(),
            new TenantWelcomeEmailTemplate(),
            new SurveyRequestAcknowledgementEmailTemplate(),
            new SurveyRequestRejectedEmailTemplate(),
            new SurveyRequestApprovedEmailTemplate(),
            new SurveyAppointmentProposedEmailTemplate(),
            new SurveyAppointmentUpdatedEmailTemplate(),
            new SurveyDepositPaidEmailTemplate(),
            new SurveyInvoicePaymentDueEmailTemplate(),
            new SurveyOrderCancelledEmailTemplate(),
            new SurveyCancellationRefundedEmailTemplate(),
            new QualityRefundDecidedEmailTemplate(),
            new QualityRefundTransferredEmailTemplate(),
            new V3SurveyResultReleasedEmailTemplate()
        ]);

    [Fact]
    public void FormattingHelpersPreserveVietnameseCharactersAndUseGmtPlus7AndVnd()
    {
        var encoded = VietnameseEmailFormatting.EncodeHtml("Nguyễn Văn Đạt & Nông trại Đăk Lăk <VIP>");
        Assert.Equal("Nguyễn Văn Đạt &amp; Nông trại Đăk Lăk &lt;VIP&gt;", encoded);

        var utc = new DateTimeOffset(2026, 9, 12, 0, 5, 0, TimeSpan.Zero);
        Assert.Equal("07:05 ngày 12/09/2026 (GMT+7)", VietnameseEmailFormatting.FormatVietnamDateTime(utc));
        Assert.Equal("12/09/2026", VietnameseEmailFormatting.FormatVietnamDate(utc));
        Assert.Equal("1.500.000 VNĐ", VietnameseEmailFormatting.FormatVnd(1_500_000m));
        Assert.Equal("0 VNĐ", VietnameseEmailFormatting.FormatVnd(0m));
    }

    [Fact]
    public void DependencyInjectionRegistersAll14EmailTemplates()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Host=localhost;Database=agridrone_test;Username=postgres;Password=postgres"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddNotificationsModule(config);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var templates = scope.ServiceProvider.GetServices<IEmailTemplate>().ToList();

        Assert.Equal(14, templates.Count);
        Assert.Equal(14, templates.Select(t => t.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [MemberData(nameof(AllTemplateCases))]
    public void All14TemplatesRenderCleanVietnameseHtmlAndText(
        string templateKey,
        Dictionary<string, string> variables,
        string expectedSubjectFragment,
        string expectedHtmlFragment,
        string expectedTextFragment)
    {
        var renderer = CreateRenderer();

        var message = renderer.Render(
            templateKey,
            Recipients,
            variables,
            $"msg-{templateKey}@test.local");

        Assert.StartsWith("[AgriDrone]", message.Subject, StringComparison.Ordinal);
        Assert.Contains(expectedSubjectFragment, message.Subject);
        Assert.Contains("lang=\"vi\"", message.HtmlBody);
        Assert.Contains(expectedHtmlFragment, message.HtmlBody);
        Assert.Contains(expectedTextFragment, message.TextBody);
        Assert.DoesNotContain("&#x", message.HtmlBody);
    }

    [Theory]
    [InlineData("CONFIRMED_AWAITING_DEPOSIT", "chờ đặt cọc")]
    [InlineData("CONFIRMED_READY", "sẵn sàng thực hiện")]
    [InlineData("POSTPONED_PREFLIGHT", "Tạm hoãn lịch bay")]
    [InlineData("OWNER_NO_SHOW", "Ghi nhận vắng mặt")]
    [InlineData("DISEASE_CAPTURE_SCHEDULED", "rà soát sâu bệnh")]
    public void AppointmentUpdatedTemplateRendersEveryEventTypeInVietnamese(
        string eventType,
        string expectedSubjectPart)
    {
        var renderer = CreateRenderer();

        var message = renderer.Render(
            EmailTemplateKeys.SurveyAppointmentUpdated,
            Recipients,
            new Dictionary<string, string>
            {
                [EmailTemplateVariableKeys.ApplicantName] = "Trần Thị Minh",
                [EmailTemplateVariableKeys.OrderNumber] = "ORD-2026-009",
                [EmailTemplateVariableKeys.FarmName] = "Nông trại Cao Nguyên",
                [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát sầu riêng",
                [EmailTemplateVariableKeys.UpdateEventType] = eventType,
                [EmailTemplateVariableKeys.StatusLabel] = "Đang xử lý",
                [EmailTemplateVariableKeys.AppointmentStartAt] = "2026-09-12T01:00:00Z",
                [EmailTemplateVariableKeys.AppointmentEndAt] = "2026-09-12T03:00:00Z",
                [EmailTemplateVariableKeys.Reason] = "Thời tiết mưa lớn",
                [EmailTemplateVariableKeys.OccurredAt] = "2026-09-12T00:00:00Z"
            },
            "appt-update@test.local");

        Assert.Contains(expectedSubjectPart, message.Subject);
        Assert.Contains("Trần Thị Minh", message.HtmlBody);
        Assert.Contains("08:00 ngày 12/09/2026 (GMT+7)", message.HtmlBody);
    }

    [Theory]
    [InlineData("APPROVED", "đã được duyệt", "Đã phê duyệt hoàn tiền")]
    [InlineData("REJECTED", "không được chấp thuận", "Không được chấp thuận")]
    public void QualityRefundDecidedTemplateHandlesBothApprovedAndRejected(
        string decisionStatus,
        string expectedSubjectPart,
        string expectedBodyPart)
    {
        var renderer = CreateRenderer();

        var message = renderer.Render(
            EmailTemplateKeys.QualityRefundDecided,
            Recipients,
            new Dictionary<string, string>
            {
                [EmailTemplateVariableKeys.OrderNumber] = "ORD-2026-011",
                [EmailTemplateVariableKeys.CaseId] = "case-001",
                [EmailTemplateVariableKeys.DecisionStatus] = decisionStatus,
                [EmailTemplateVariableKeys.RefundAmount] = "350000",
                [EmailTemplateVariableKeys.Reason] = "Xác minh đủ điều kiện"
            },
            "qr-decided@test.local");

        Assert.Contains(expectedSubjectPart, message.Subject);
        Assert.Contains(expectedBodyPart, message.HtmlBody);
    }

    [Fact]
    public void V3SurveyResultReleasedRemainsBackwardCompatibleWhenOptionalVariablesAreOmitted()
    {
        var renderer = CreateRenderer();

        var message = renderer.Render(
            EmailTemplateKeys.V3SurveyResultReleased,
            Recipients,
            new Dictionary<string, string>
            {
                [EmailTemplateVariableKeys.OrderNumber] = "ORD-2026-015"
            },
            "release-min@test.local");

        Assert.Equal("[AgriDrone] Đã phát hành kết quả đơn khảo sát ORD-2026-015", message.Subject);
        Assert.Contains("ORD-2026-015", message.HtmlBody);
        Assert.Contains("Xin chào quý khách", message.HtmlBody);
    }

    [Theory]
    [InlineData(EmailTemplateKeys.TenantInvitation)]
    [InlineData(EmailTemplateKeys.TenantWelcome)]
    [InlineData(EmailTemplateKeys.SurveyRequestAcknowledgement)]
    [InlineData(EmailTemplateKeys.SurveyRequestRejected)]
    [InlineData(EmailTemplateKeys.SurveyRequestApproved)]
    [InlineData(EmailTemplateKeys.SurveyAppointmentProposed)]
    [InlineData(EmailTemplateKeys.SurveyAppointmentUpdated)]
    [InlineData(EmailTemplateKeys.SurveyDepositPaid)]
    [InlineData(EmailTemplateKeys.SurveyInvoicePaymentDue)]
    [InlineData(EmailTemplateKeys.SurveyOrderCancelled)]
    [InlineData(EmailTemplateKeys.SurveyCancellationRefunded)]
    [InlineData(EmailTemplateKeys.QualityRefundDecided)]
    [InlineData(EmailTemplateKeys.QualityRefundTransferred)]
    [InlineData(EmailTemplateKeys.V3SurveyResultReleased)]
    public void MissingRequiredVariablesThrowsEmailTemplateException(string templateKey)
    {
        var renderer = CreateRenderer();

        var ex = Assert.Throws<EmailTemplateException>(() =>
            renderer.Render(
                templateKey,
                Recipients,
                new Dictionary<string, string>(),
                "missing@test.local"));

        Assert.Equal("EMAIL_TEMPLATE_VARIABLE_MISSING", ex.Code);
    }

    public static TheoryData<string, Dictionary<string, string>, string, string, string> AllTemplateCases() =>
        new()
        {
            {
                EmailTemplateKeys.TenantInvitation,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.TenantName] = "Hợp tác xã Đăk Lăk",
                    [EmailTemplateVariableKeys.RoleName] = "Chủ doanh nghiệp",
                    [EmailTemplateVariableKeys.ActionUrl] = "https://app.agridrone.vn/invite?t=1",
                    [EmailTemplateVariableKeys.ExpiresAt] = "2026-09-12T00:00:00Z"
                },
                "Lời mời tham gia Hợp tác xã Đăk Lăk",
                "07:00 ngày 12/09/2026 (GMT+7)",
                "Hợp tác xã Đăk Lăk"
            },
            {
                EmailTemplateKeys.TenantWelcome,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.UserName] = "Nguyễn Văn Đạt",
                    [EmailTemplateVariableKeys.TenantName] = "Nông trại Xanh",
                    [EmailTemplateVariableKeys.RoleName] = "Chủ doanh nghiệp"
                },
                "Chào mừng bạn đến với Nông trại Xanh",
                "Nguyễn Văn Đạt",
                "Chủ doanh nghiệp"
            },
            {
                EmailTemplateKeys.SurveyRequestAcknowledgement,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.ApplicantName] = "Lê Thị Hồng",
                    [EmailTemplateVariableKeys.RequestNumber] = "REQ-001",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Đo đạc bản đồ"
                },
                "Đã tiếp nhận yêu cầu khảo sát REQ-001",
                "Đo đạc bản đồ",
                "REQ-001"
            },
            {
                EmailTemplateKeys.SurveyRequestRejected,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.ApplicantName] = "Lê Thị Hồng",
                    [EmailTemplateVariableKeys.RequestNumber] = "REQ-002",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Đo đạc bản đồ",
                    [EmailTemplateVariableKeys.RejectionReason] = "Khu vực nằm ngoài phạm vi phục vụ"
                },
                "REQ-002 không được phê duyệt",
                "Khu vực nằm ngoài phạm vi phục vụ",
                "REQ-002"
            },
            {
                EmailTemplateKeys.SurveyRequestApproved,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.ApplicantName] = "Phạm Văn Bình",
                    [EmailTemplateVariableKeys.RequestNumber] = "REQ-003",
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-003",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát toàn diện",
                    [EmailTemplateVariableKeys.FarmName] = "Vườn Sầu Riêng Số 1",
                    [EmailTemplateVariableKeys.DepositAmount] = "1500000",
                    [EmailTemplateVariableKeys.IsNewCustomer] = "true"
                },
                "REQ-003 đã được chấp nhận (Đơn ORD-003)",
                "1.500.000 VNĐ",
                "Vườn Sầu Riêng Số 1"
            },
            {
                EmailTemplateKeys.SurveyAppointmentProposed,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.ApplicantName] = "Phạm Văn Bình",
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-003",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát toàn diện",
                    [EmailTemplateVariableKeys.FarmName] = "Vườn Sầu Riêng Số 1",
                    [EmailTemplateVariableKeys.AppointmentStartAt] = "2026-09-12T01:00:00Z",
                    [EmailTemplateVariableKeys.AppointmentEndAt] = "2026-09-12T03:00:00Z",
                    [EmailTemplateVariableKeys.IsFreeReflight] = "true",
                    [EmailTemplateVariableKeys.Reason] = "Bù vùng ảnh mờ"
                },
                "Đề xuất lịch bay mới cho đơn ORD-003",
                "Lịch bay lại miễn phí",
                "08:00 ngày 12/09/2026 (GMT+7)"
            },
            {
                EmailTemplateKeys.SurveyAppointmentUpdated,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-004",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát sâu bệnh",
                    [EmailTemplateVariableKeys.FarmName] = "Trang trại Tây Nguyên",
                    [EmailTemplateVariableKeys.UpdateEventType] = "CONFIRMED_AWAITING_DEPOSIT",
                    [EmailTemplateVariableKeys.StatusLabel] = "Chờ thanh toán đặt cọc"
                },
                "ORD-004 đã xác nhận — chờ đặt cọc",
                "Chờ thanh toán đặt cọc",
                "Trang trại Tây Nguyên"
            },
            {
                EmailTemplateKeys.SurveyDepositPaid,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-005",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát lập bản đồ",
                    [EmailTemplateVariableKeys.FarmName] = "Vườn Cà Phê",
                    [EmailTemplateVariableKeys.PaidAmount] = "2000000",
                    [EmailTemplateVariableKeys.StatusLabel] = "Sẵn sàng bay khảo sát",
                    [EmailTemplateVariableKeys.TransferReference] = "SEPAY-9988"
                },
                "nhận tiền đặt cọc đơn ORD-005",
                "2.000.000 VNĐ",
                "SEPAY-9988"
            },
            {
                EmailTemplateKeys.SurveyInvoicePaymentDue,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-006",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát lập bản đồ",
                    [EmailTemplateVariableKeys.FarmName] = "Vườn Điều",
                    [EmailTemplateVariableKeys.VerifiedPoleCount] = "120",
                    [EmailTemplateVariableKeys.PricePerPole] = "25000",
                    [EmailTemplateVariableKeys.TotalAmount] = "3000000",
                    [EmailTemplateVariableKeys.DepositAmount] = "1000000",
                    [EmailTemplateVariableKeys.DueAmount] = "2000000",
                    [EmailTemplateVariableKeys.InvoiceRevisionNumber] = "1"
                },
                "ORD-006 cần thanh toán 2.000.000 VNĐ",
                "120 trụ",
                "3.000.000 VNĐ"
            },
            {
                EmailTemplateKeys.SurveyOrderCancelled,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-007",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát sâu bệnh",
                    [EmailTemplateVariableKeys.FarmName] = "Vườn Tiêu",
                    [EmailTemplateVariableKeys.Reason] = "Khách hàng thay đổi kế hoạch",
                    [EmailTemplateVariableKeys.RetainedAmount] = "300000",
                    [EmailTemplateVariableKeys.RefundAmount] = "700000"
                },
                "Thông báo hủy đơn hàng ORD-007",
                "700.000 VNĐ",
                "300.000 VNĐ"
            },
            {
                EmailTemplateKeys.SurveyCancellationRefunded,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-008",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát sâu bệnh",
                    [EmailTemplateVariableKeys.FarmName] = "Vườn Tiêu",
                    [EmailTemplateVariableKeys.RefundAmount] = "700000",
                    [EmailTemplateVariableKeys.TransferReference] = "VCB-REF-2026",
                    [EmailTemplateVariableKeys.OccurredAt] = "2026-09-12T00:00:00Z"
                },
                "Đã hoàn tiền hủy đơn ORD-008",
                "VCB-REF-2026",
                "700.000 VNĐ"
            },
            {
                EmailTemplateKeys.QualityRefundDecided,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-009",
                    [EmailTemplateVariableKeys.CaseId] = "CASE-009",
                    [EmailTemplateVariableKeys.DecisionStatus] = "APPROVED",
                    [EmailTemplateVariableKeys.RefundAmount] = "500000",
                    [EmailTemplateVariableKeys.Reason] = "Thiếu ảnh 10 trụ khu B"
                },
                "ORD-009 đã được duyệt",
                "500.000 VNĐ",
                "Thiếu ảnh 10 trụ khu B"
            },
            {
                EmailTemplateKeys.QualityRefundTransferred,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-010",
                    [EmailTemplateVariableKeys.CaseId] = "CASE-010",
                    [EmailTemplateVariableKeys.RefundAmount] = "500000",
                    [EmailTemplateVariableKeys.TransferReference] = "BIDV-TX-7788",
                    [EmailTemplateVariableKeys.OccurredAt] = "2026-09-12T00:00:00Z"
                },
                "chuyển khoản hoàn tiền khiếu nại đơn ORD-010",
                "BIDV-TX-7788",
                "quyền truy cập bản kết quả khảo sát cũ"
            },
            {
                EmailTemplateKeys.V3SurveyResultReleased,
                new Dictionary<string, string>
                {
                    [EmailTemplateVariableKeys.OrderNumber] = "ORD-011",
                    [EmailTemplateVariableKeys.ApplicantName] = "Đoàn Văn Cường",
                    [EmailTemplateVariableKeys.FarmName] = "Trang trại Miền Tây",
                    [EmailTemplateVariableKeys.SurveyServiceName] = "Khảo sát toàn diện",
                    [EmailTemplateVariableKeys.ClaimDeadlineAt] = "2026-09-15T00:00:00Z"
                },
                "Đã phát hành kết quả đơn khảo sát ORD-011",
                "07:00 ngày 15/09/2026 (GMT+7)",
                "Trang trại Miền Tây"
            }
        };
}
