namespace AgriDrone.SharedKernel.Domain;

/// <summary>
/// Validates and normalizes Vietnamese phone numbers (10 to 11 digits) into canonical local format starting with '0'.
/// </summary>
public static class PhoneNumberNormalizer
{
    public const int MaxRawLength = 15;
    public const int MinDigits = 10;
    public const int MaxDigits = 11;

    /// <summary>
    /// Attempts to validate and normalize a raw Vietnamese phone number to canonical local digits ('0xxxxxxxxx' or '0xxxxxxxxxx').
    /// </summary>
    public static bool TryNormalize(string? rawPhone, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPhone))
        {
            return false;
        }

        var trimmed = rawPhone.Trim();
        if (trimmed.Length > MaxRawLength)
        {
            return false;
        }

        Span<char> digitsBuffer = stackalloc char[MaxRawLength];
        var digitCount = 0;
        var hasLeadingPlus = false;

        for (var index = 0; index < trimmed.Length; index++)
        {
            var character = trimmed[index];
            if (character is >= '0' and <= '9')
            {
                digitsBuffer[digitCount++] = character;
                continue;
            }

            if (character == '+' && index == 0)
            {
                hasLeadingPlus = true;
                continue;
            }

            if (character is ' ' or '-' or '(' or ')' or '.')
            {
                continue;
            }

            return false;
        }

        if (digitCount == 0)
        {
            return false;
        }

        var digits = digitsBuffer[..digitCount];

        if (digits.Length is 11 or 12 && digits[0] == '8' && digits[1] == '4')
        {
            // Convert +84xxxxxxxxx / 84xxxxxxxxx -> 0xxxxxxxxx
            digitsBuffer[1] = '0';
            digits = digitsBuffer[1..digitCount];
        }
        else if (hasLeadingPlus)
        {
            return false;
        }

        if (digits.Length is < MinDigits or > MaxDigits ||
            digits[0] != '0' ||
            digits[1] == '0')
        {
            return false;
        }

        normalized = new string(digits);
        return true;
    }

    /// <summary>
    /// Returns true if the supplied raw string is a valid Vietnamese phone number.
    /// </summary>
    public static bool IsValid(string? rawPhone) => TryNormalize(rawPhone, out _);

    /// <summary>
    /// Validates and normalizes a required Vietnamese phone number, throwing <see cref="ArgumentException"/> when invalid.
    /// </summary>
    public static string NormalizeRequired(string? rawPhone, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawPhone, paramName);

        var trimmed = rawPhone.Trim();
        if (trimmed.Length > MaxRawLength)
        {
            throw new ArgumentException(
                $"Phone number cannot exceed {MaxRawLength} characters.",
                paramName);
        }

        if (!TryNormalize(trimmed, out var normalized))
        {
            throw new ArgumentException(
                "Phone number must be a valid Vietnamese number (10 to 11 digits starting with '0', '+84', or '84').",
                paramName);
        }

        return normalized;
    }
}
