using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyRequestApprovedEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyRequestApproved;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var applicantName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.ApplicantName);
        var requestNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.RequestNumber);
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var serviceName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var farmName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.FarmName);
        var depositDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.DepositAmount));
        var isNewCustomer = string.Equals(
            EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.IsNewCustomer),
            "true",
            StringComparison.OrdinalIgnoreCase);
        var flightDeadlineRaw = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.FlightDeadlineAt);
        var flightDeadlineDisplay = flightDeadlineRaw is null
            ? null
            : VietnameseEmailFormatting.FormatTimestampOrRaw(flightDeadlineRaw);

        var flightDeadlineHtml = flightDeadlineDisplay is null
            ? string.Empty
            : $"<div><strong>Hạn hoàn thành lịch bay dự kiến:</strong> {VietnameseEmailFormatting.EncodeHtml(flightDeadlineDisplay)}</div>";

        var flightDeadlineText = flightDeadlineDisplay is null
            ? string.Empty
            : $"{Environment.NewLine}Hạn hoàn thành lịch bay dự kiến: {flightDeadlineDisplay}";

        var activationNoteHtml = isNewCustomer
            ? """
              <div style="background-color:#eff6ff;border-left:4px solid #2563eb;padding:12px 16px;margin:16px 0;border-radius:4px;">
                  <strong>Lưu ý dành cho khách hàng mới:</strong> Hệ thống đã gửi kèm email mời kích hoạt tài khoản doanh nghiệp. Vui lòng kiểm tra hộp thư (kể cả mục Spam/Quảng cáo) và kích hoạt tài khoản để xác nhận lịch bay và theo dõi đơn hàng.
              </div>
              """
            : string.Empty;

        var activationNoteText = isNewCustomer
            ? $"{Environment.NewLine}Lưu ý: Hệ thống đã gửi kèm email mời kích hoạt tài khoản doanh nghiệp. Vui lòng kiểm tra hộp thư để kích hoạt tài khoản."
            : string.Empty;

        var innerHtml = $"""
            <p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>
            <p>
                Yêu cầu khảo sát <strong>{VietnameseEmailFormatting.EncodeHtml(requestNumber)}</strong> của bạn đã được
                <strong>phê duyệt</strong> và tạo thành đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong>.
            </p>
            <div style="background-color:#f0fdf4;border-left:4px solid #16a34a;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>
                <div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>
                <div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>
                <div><strong>Tiền đặt cọc dự kiến:</strong> {VietnameseEmailFormatting.EncodeHtml(depositDisplay)}</div>
                {flightDeadlineHtml}
            </div>
            {activationNoteHtml}
            <p>Quản lý vận hành sẽ sớm đề xuất lịch bay khảo sát phù hợp để bạn xác nhận trên hệ thống AgriDrone.</p>
            """;

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Yêu cầu {EmailTemplateVariables.ForSubject(requestNumber)} đã được chấp nhận (Đơn {EmailTemplateVariables.ForSubject(orderNumber)})",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Yêu cầu khảo sát đã được phê duyệt",
                innerHtml),
            TextBody:
                $"Xin chào {applicantName},{Environment.NewLine}" +
                $"Yêu cầu khảo sát {requestNumber} đã được phê duyệt và tạo thành đơn hàng {orderNumber}.{Environment.NewLine}" +
                $"Trang trại: {farmName}{Environment.NewLine}" +
                $"Dịch vụ: {serviceName}{Environment.NewLine}" +
                $"Tiền đặt cọc dự kiến: {depositDisplay}{flightDeadlineText}{activationNoteText}{Environment.NewLine}" +
                "Quản lý vận hành sẽ sớm đề xuất lịch bay khảo sát để bạn xác nhận trên hệ thống AgriDrone.",
            MessageId: messageId);
    }
}
