using System.Globalization;
using System.Text;
using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyAppointmentUpdatedEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyAppointmentUpdated;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var serviceName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var farmName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.FarmName);
        var updateEventType = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.UpdateEventType);

        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var statusLabel = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.StatusLabel);
        var startRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.AppointmentStartAt);
        var endRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.AppointmentEndAt);
        var reason = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.Reason);
        var occurredRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.OccurredAt);

        var startDisplay = startRaw is null ? null : VietnameseEmailFormatting.FormatTimestampOrRaw(startRaw);
        var endDisplay = endRaw is null ? null : VietnameseEmailFormatting.FormatTimestampOrRaw(endRaw);
        var occurredDisplay = occurredRaw is null ? null : VietnameseEmailFormatting.FormatTimestampOrRaw(occurredRaw);

        var (subject, heading, leadMessage, accentColor, bgColor) = DescribeEvent(
            orderNumber,
            updateEventType,
            statusLabel);

        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var detailsHtml = new StringBuilder();
        detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>");
        detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>");
        detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>");
        if (statusLabel is not null)
        {
            detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Trạng thái hiện tại:</strong> {VietnameseEmailFormatting.EncodeHtml(statusLabel)}</div>");
        }
        if (startDisplay is not null)
        {
            detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Bắt đầu:</strong> {VietnameseEmailFormatting.EncodeHtml(startDisplay)}</div>");
        }
        if (endDisplay is not null)
        {
            detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Kết thúc:</strong> {VietnameseEmailFormatting.EncodeHtml(endDisplay)}</div>");
        }
        if (occurredDisplay is not null)
        {
            detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Thời điểm cập nhật:</strong> {VietnameseEmailFormatting.EncodeHtml(occurredDisplay)}</div>");
        }
        if (reason is not null)
        {
            detailsHtml.Append(CultureInfo.InvariantCulture, $"<div><strong>Chi tiết / Lý do:</strong> {VietnameseEmailFormatting.EncodeHtml(reason)}</div>");
        }

        var innerHtml = $"""
            {greetingHtml}
            <p>{VietnameseEmailFormatting.EncodeHtml(leadMessage)}</p>
            <div style="background-color:{bgColor};border-left:4px solid {accentColor};padding:12px 16px;margin:16px 0;border-radius:4px;">
                {detailsHtml}
            </div>
            <p>Vui lòng đăng nhập vào hệ thống AgriDrone để theo dõi trạng thái mới nhất của đơn hàng.</p>
            """;

        var text = new StringBuilder();
        text.AppendLine(applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},");
        text.AppendLine(leadMessage);
        text.AppendLine(CultureInfo.InvariantCulture, $"Mã đơn hàng: {orderNumber}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Trang trại: {farmName}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Dịch vụ: {serviceName}");
        if (statusLabel is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Trạng thái hiện tại: {statusLabel}");
        }
        if (startDisplay is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Bắt đầu: {startDisplay}");
        }
        if (endDisplay is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Kết thúc: {endDisplay}");
        }
        if (occurredDisplay is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Thời điểm cập nhật: {occurredDisplay}");
        }
        if (reason is not null)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Chi tiết / Lý do: {reason}");
        }
        text.Append("Vui lòng đăng nhập vào hệ thống AgriDrone để theo dõi trạng thái mới nhất của đơn hàng.");

        return new EmailMessage(
            To: recipients,
            Subject: EmailTemplateVariables.ForSubject(subject),
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(heading, innerHtml),
            TextBody: text.ToString(),
            MessageId: messageId);
    }

    private static (string Subject, string Heading, string LeadMessage, string AccentColor, string BgColor) DescribeEvent(
        string orderNumber,
        string updateEventType,
        string? statusLabel) =>
        updateEventType.Trim().ToUpperInvariant() switch
        {
            "CONFIRMED_AWAITING_DEPOSIT" => (
                $"[AgriDrone] Lịch bay đơn {orderNumber} đã xác nhận — chờ đặt cọc",
                "Lịch bay đã được xác nhận",
                $"Lịch bay cho đơn hàng {orderNumber} đã được xác nhận. Vui lòng hoàn tất thanh toán đặt cọc để hệ thống sẵn sàng triển khai bay.",
                "#2563eb",
                "#eff6ff"),
            "CONFIRMED_READY" => (
                $"[AgriDrone] Lịch bay đơn {orderNumber} đã xác nhận — sẵn sàng thực hiện",
                "Lịch bay đã được xác nhận",
                $"Lịch bay cho đơn hàng {orderNumber} đã được xác nhận và sẵn sàng triển khai thực hiện theo lịch.",
                "#16a34a",
                "#f0fdf4"),
            "POSTPONED_PREFLIGHT" => (
                $"[AgriDrone] Tạm hoãn lịch bay đơn {orderNumber}",
                "Thông báo tạm hoãn lịch bay",
                $"Lịch bay của đơn hàng {orderNumber} tạm thời được hoãn do điều kiện trước khi bay không đảm bảo. Quản lý vận hành sẽ đề xuất lịch bay mới cho bạn.",
                "#d97706",
                "#fffbeb"),
            "OWNER_NO_SHOW" => (
                $"[AgriDrone] Ghi nhận vắng mặt tại lịch bay đơn {orderNumber}",
                "Thông báo ghi nhận vắng mặt tại lịch bay",
                $"Đơn hàng {orderNumber} đã được ghi nhận tình trạng chủ trang trại vắng mặt theo lịch hẹn bay.",
                "#dc2626",
                "#fef2f2"),
            "DISEASE_CAPTURE_SCHEDULED" => (
                $"[AgriDrone] Đã lên lịch bay rà soát sâu bệnh cho đơn {orderNumber}",
                "Lịch bay rà soát sâu bệnh",
                $"Hệ thống đã sắp xếp lịch bay rà soát sâu bệnh bổ sung cho đơn hàng {orderNumber}.",
                "#16a34a",
                "#f0fdf4"),
            _ => (
                $"[AgriDrone] Cập nhật trạng thái lịch bay đơn {orderNumber}",
                "Cập nhật lịch bay đơn hàng",
                statusLabel is null
                    ? $"Đơn hàng {orderNumber} vừa có cập nhật về lịch bay."
                    : $"Đơn hàng {orderNumber} vừa chuyển sang trạng thái: {statusLabel}.",
                "#16a34a",
                "#f0fdf4")
        };
}
