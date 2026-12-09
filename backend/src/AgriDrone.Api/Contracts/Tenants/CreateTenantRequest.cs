namespace AgriDrone.Api.Contracts.Tenants
{
    public sealed record CreateTenantRequest
    {
        public string? TenantCode { get; init; }
        public string TenantName { get; init; } = null!;
    }
}
