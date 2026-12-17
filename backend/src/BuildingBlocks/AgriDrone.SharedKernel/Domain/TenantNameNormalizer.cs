using System.Text;

namespace AgriDrone.SharedKernel.Domain;

/// <summary>
/// Normalizes company/tenant display names for duplicate-company detection across requests and tenants.
/// </summary>
public static class TenantNameNormalizer
{
    public const int MaxLength = 150;

    /// <summary>
    /// Normalizes a required tenant name (trims, collapses whitespace runs, Unicode FormC, lowercase).
    /// </summary>
    public static string Normalize(string? name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(name));

        if (!TryNormalize(name, out var normalized))
        {
            throw new ArgumentException(
                $"Normalized tenant name cannot exceed {MaxLength} characters.",
                nameof(name));
        }

        return normalized;
    }

    /// <summary>
    /// Attempts to normalize a tenant name; returns false when null/whitespace or exceeding <see cref="MaxLength"/>.
    /// </summary>
    public static bool TryNormalize(string? name, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var formC = name.Trim().Normalize(NormalizationForm.FormC);
        var builder = new StringBuilder(formC.Length);
        var previousWasWhitespace = false;

        foreach (var ch in formC)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!previousWasWhitespace && builder.Length > 0)
                {
                    builder.Append(' ');
                    previousWasWhitespace = true;
                }

                continue;
            }

            builder.Append(char.ToLowerInvariant(ch));
            previousWasWhitespace = false;
        }

        if (builder.Length == 0 || builder.Length > MaxLength)
        {
            return false;
        }

        normalized = builder.ToString();
        return true;
    }
}
