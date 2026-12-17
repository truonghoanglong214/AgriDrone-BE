using System.Globalization;
using AgriDrone.SharedKernel.Application.Abstractions.Notifications;

namespace AgriDrone.Modules.Notifications.Application.EmailTemplates;

internal static class EmailTemplateVariables
{
    public static string Require(
        IReadOnlyDictionary<string, string> variables,
        string key)
    {
        if (!variables.TryGetValue(key, out var value) ||
            string.IsNullOrWhiteSpace(value))
        {
            throw new EmailTemplateException(
                "EMAIL_TEMPLATE_VARIABLE_MISSING",
                $"Email template variable '{key}' is required.");
        }

        return value.Trim();
    }

    public static string? Optional(
        IReadOnlyDictionary<string, string> variables,
        string key)
    {
        if (!variables.TryGetValue(key, out var value) ||
            string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }

    public static string ForSubject(string value) =>
        VietnameseEmailFormatting.SanitizeSubject(value);

    public static string FormatMoneyOrRaw(string raw) =>
        decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            ? VietnameseEmailFormatting.FormatVnd(amount)
            : raw.Trim();
}
