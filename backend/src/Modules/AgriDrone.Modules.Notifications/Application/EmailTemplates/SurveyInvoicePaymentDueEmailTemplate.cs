using AgriDrone.IntegrationContracts.Notifications;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal sealed class SurveyInvoicePaymentDueEmailTemplate : IEmailTemplate
{
    public string Key => EmailTemplateKeys.SurveyInvoicePaymentDue;

    public EmailMessage Render(
        IReadOnlyCollection<EmailRecipient> recipients,
        IReadOnlyDictionary<string, string> variables,
        string messageId)
    {
        var orderNumber = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.OrderNumber);
        var serviceName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.SurveyServiceName);
        var farmName = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.FarmName);
        var verifiedPoleCount = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.VerifiedPoleCount);
        var pricePerPoleDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.PricePerPole));
        var totalAmountDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.TotalAmount));
        var depositAmountDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.DepositAmount));
        var dueAmountDisplay = EmailTemplateVariables.FormatMoneyOrRaw(
            EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.DueAmount));
        var invoiceRevision = EmailTemplateVariables.Require(variables, EmailTemplateVariableKeys.InvoiceRevisionNumber);

        var applicantName = EmailTemplateVariables.Optional(variables, EmailTemplateVariableKeys.ApplicantName);
        var greetingHtml = applicantName is null
            ? "<p>Xin chào quý khách,</p>"
            : $"<p>Xin chào <strong>{VietnameseEmailFormatting.EncodeHtml(applicantName)}</strong>,</p>";

        var innerHtml = $"""
            {greetingHtml}
            <p>
                Hóa đơn thanh toán (phiên bản <strong>#{VietnameseEmailFormatting.EncodeHtml(invoiceRevision)}</strong>)
                cho đơn hàng <strong>{VietnameseEmailFormatting.EncodeHtml(orderNumber)}</strong> đã được chốt sau khi nghiệm thu số lượng trụ.
            </p>
            <div style="background-color:#eff6ff;border-left:4px solid #2563eb;padding:12px 16px;margin:16px 0;border-radius:4px;">
                <div><strong>Mã đơn hàng:</strong> {VietnameseEmailFormatting.EncodeHtml(orderNumber)}</div>
                <div><strong>Trang trại:</strong> {VietnameseEmailFormatting.EncodeHtml(farmName)}</div>
                <div><strong>Dịch vụ:</strong> {VietnameseEmailFormatting.EncodeHtml(serviceName)}</div>
                <div><strong>Số trụ nghiệm thu:</strong> {VietnameseEmailFormatting.EncodeHtml(verifiedPoleCount)} trụ</div>
                <div><strong>Đơn giá áp dụng:</strong> {VietnameseEmailFormatting.EncodeHtml(pricePerPoleDisplay)} / trụ</div>
                <div><strong>Tổng giá trị hóa đơn:</strong> {VietnameseEmailFormatting.EncodeHtml(totalAmountDisplay)}</div>
                <div><strong>Tiền đặt cọc đã khấu trừ:</strong> {VietnameseEmailFormatting.EncodeHtml(depositAmountDisplay)}</div>
                <div style="margin-top:8px;font-size:16px;color:#1d4ed8;"><strong>Số tiền còn lại cần thanh toán: {VietnameseEmailFormatting.EncodeHtml(dueAmountDisplay)}</strong></div>
            </div>
            <p>Vui lòng đăng nhập vào hệ thống AgriDrone để thực hiện thanh toán phần chi phí còn lại và nhận bản kết quả khảo sát chính thức.</p>
            """;

        var greetingText = applicantName is null ? "Xin chào quý khách," : $"Xin chào {applicantName},";

        return new EmailMessage(
            To: recipients,
            Subject: $"[AgriDrone] Hóa đơn đơn {EmailTemplateVariables.ForSubject(orderNumber)} cần thanh toán {EmailTemplateVariables.ForSubject(dueAmountDisplay)}",
            HtmlBody: VietnameseEmailFormatting.WrapHtmlLayout(
                "Thông báo hóa đơn cần thanh toán",
                innerHtml),
            TextBody:
                $"{greetingText}{Environment.NewLine}" +
                $"Hóa đơn #{invoiceRevision} cho đơn hàng {orderNumber} ({serviceName} - {farmName}) đã được chốt.{Environment.NewLine}" +
                $"Số trụ nghiệm thu: {verifiedPoleCount} trụ | Đơn giá: {pricePerPoleDisplay}/trụ{Environment.NewLine}" +
                $"Tổng tiền: {totalAmountDisplay} | Đã khấu trừ đặt cọc: {depositAmountDisplay}{Environment.NewLine}" +
                $"Số tiền còn lại cần thanh toán: {dueAmountDisplay}{Environment.NewLine}" +
                "Vui lòng đăng nhập AgriDrone để thanh toán và mở khóa kết quả khảo sát.",
            MessageId: messageId);
    }
}
