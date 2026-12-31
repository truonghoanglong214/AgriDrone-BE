using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace AgriDrone.SharedKernel.Application.Abstractions.Notifications;

public static class VietnameseEmailFormatting
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private static readonly HtmlEncoder VietnameseHtmlEncoder = HtmlEncoder.Create(
        UnicodeRanges.BasicLatin,
        UnicodeRanges.Latin1Supplement,
        UnicodeRanges.LatinExtendedA,
        UnicodeRanges.LatinExtendedB,
        UnicodeRanges.LatinExtendedAdditional);

    private static readonly NumberFormatInfo VndNumberFormat = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalDigits = 0
    };

    public static string EncodeHtml(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return VietnameseHtmlEncoder
            .Encode(value)
            .Replace("&#x2B;", "+", StringComparison.Ordinal);
    }

    public static string FormatVietnamDateTime(DateTimeOffset utc)
    {
        var vietnamTime = utc.ToOffset(VietnamOffset);
        return vietnamTime.ToString("HH:mm 'ngày' dd/MM/yyyy '(GMT+7)'", CultureInfo.InvariantCulture);
    }

    public static string FormatVietnamDate(DateTimeOffset utc)
    {
        var vietnamTime = utc.ToOffset(VietnamOffset);
        return vietnamTime.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    }

    public static string FormatVnd(decimal amount) =>
        $"{Math.Round(amount, 0, MidpointRounding.AwayFromZero).ToString("N0", VndNumberFormat)} VNĐ";

    public static string SanitizeSubject(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
    }

    public static string FormatTimestampOrRaw(string value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? FormatVietnamDateTime(parsed)
            : value.Trim();

    public static string FormatSurveyOrderStatus(string status) =>
        status.Trim() switch
        {
            "AwaitingAppointment" => "Chờ chốt lịch bay",
            "AwaitingBaselineAppointment" => "Chờ chốt lịch bay lập bản đồ nền",
            "AwaitingBaselineDeposit" => "Chờ đặt cọc bản đồ nền",
            "AwaitingDeposit" => "Chờ thanh toán đặt cọc",
            "ReadyForCapture" => "Sẵn sàng bay khảo sát",
            "Capturing" => "Đang thực hiện bay khảo sát",
            "AwaitingCaptureUpload" => "Đang chờ tải dữ liệu bay",
            "AwaitingInputReview" => "Đang chờ kiểm tra dữ liệu bay",
            "AwaitingProcessing" or "Processing" => "Đang xử lý dữ liệu & nghiệm thu",
            "AwaitingSettlement" => "Chờ thanh toán tất toán",
            "AwaitingReflightDecision" => "Chờ quyết định bay lại",
            "AwaitingPaidAppointment" => "Chờ chốt lịch bay dịch vụ",
            "AwaitingPricing" => "Chờ xác nhận đơn giá",
            "AwaitingPayment" => "Chờ thanh toán",
            "ReadyForPaidService" => "Sẵn sàng thực hiện dịch vụ",
            "InProgress" => "Đang thực hiện",
            "PendingReview" => "Chờ nghiệm thu",
            "PendingBoundaryVerification" => "Chờ xác minh ranh giới trang trại",
            "Completed" => "Đã hoàn thành",
            "Cancelled" => "Đã hủy",
            _ => status.Trim()
        };

    public static string WrapHtmlLayout(string heading, string innerBodyHtml)
    {
        var encodedHeading = EncodeHtml(SanitizeSubject(heading));
        return $"""
            <!DOCTYPE html>
            <html lang="vi">
            <head>
                <meta charset="utf-8" />
                <meta name="viewport" content="width=device-width, initial-scale=1.0" />
            </head>
            <body style="margin:0;padding:24px;background-color:#f4f7f5;font-family:'Segoe UI',Arial,Helvetica,sans-serif;color:#1f2937;line-height:1.6;">
                <div style="max-width:640px;margin:0 auto;background-color:#ffffff;border:1px solid #e5e7eb;border-radius:10px;overflow:hidden;">
                    <div style="background-color:#15803d;color:#ffffff;padding:18px 24px;">
                        <div style="font-size:13px;letter-spacing:0.5px;text-transform:uppercase;opacity:0.9;">AgriDrone</div>
                        <h2 style="margin:4px 0 0 0;font-size:20px;font-weight:600;">{encodedHeading}</h2>
                    </div>
                    <div style="padding:24px;">
                        {innerBodyHtml}
                    </div>
                    <div style="background-color:#f9fafb;border-top:1px solid #e5e7eb;padding:14px 24px;font-size:12px;color:#6b7280;">
                        Email này được gửi tự động từ hệ thống AgriDrone. Vui lòng không trả lời trực tiếp email này.
                    </div>
                </div>
            </body>
            </html>
            """;
    }
}
