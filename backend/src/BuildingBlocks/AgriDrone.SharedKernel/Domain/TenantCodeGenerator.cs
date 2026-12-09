namespace AgriDrone.SharedKernel.Domain;

/// <summary>
/// Generates unique backend-assigned tenant/enterprise codes (e.g. TEN-...).
/// </summary>
public static class TenantCodeGenerator
{
    public static string Generate() =>
        $"TEN-{Guid.CreateVersion7().ToString("N")[..20].ToUpperInvariant()}";
}
