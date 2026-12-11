using AgriDrone.Modules.Surveys.Application.Abstractions.Requests;
using AgriDrone.Modules.Surveys.Domain;

namespace AgriDrone.Modules.Surveys.Application.Abstractions.Queries;

/// <summary>
/// Reads the authoritative cross-module references required by survey approval.
/// Every method must use the active <see cref="Persistence.ISurveyApprovalUnitOfWork"/>
/// connection and transaction. Every mutable row that influences the approval
/// decision must be protected from concurrent changes until that transaction
/// completes; independent module DbContexts and eventually-consistent replicas
/// are not valid implementations.
/// </summary>
public interface ISurveyApprovalReferenceQueries
{
    Task<SurveyApprovalServiceReference?> GetServiceForApprovalAsync(
        Guid surveyServiceId,
        CancellationToken cancellationToken = default);

    Task<SurveyApprovalTenantOwnerReference?> GetTenantOwnerForApprovalAsync(
        Guid tenantId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<SurveyApprovalFarmReference?> GetFarmForApprovalAsync(
        Guid tenantId,
        Guid farmId,
        CancellationToken cancellationToken = default);

    Task<SurveyApprovalManagerReference?> GetManagerForApprovalAsync(
        Guid systemManagerProfileId,
        CancellationToken cancellationToken = default);

    Task<SurveyApprovalPrimaryAssignmentReference?>
        GetActivePrimaryAssignmentForApprovalAsync(
            Guid tenantId,
            Guid farmId,
            CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the current published Farm base map and its authoritative confirmed
    /// active-pole count from that map's source SurveyOrder. Raw/candidate Plant
    /// counts and Mission detected counts are not authoritative. No published map
    /// is represented by both nullable fields being null; it is not a not-found
    /// error.
    /// </summary>
    Task<SurveyApprovalFarmBaselineReference> GetFarmBaselineForApprovalAsync(
        Guid tenantId,
        Guid farmId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the current published Farm base map and its authoritative confirmed
    /// active-pole count for V3 follow-up orders only with durable release proof
    /// for the exact Tenant/Farm/baseline/source Order, financially settled at
    /// release and not withdrawn. Completed/Published statuses alone are not
    /// delivery proof. Missing/unavailable proof returns null baseline fields.
    /// All approval evidence must be read and locked in the active transaction.
    /// </summary>
    Task<SurveyApprovalFarmBaselineReference> GetV3FollowUpBaselineForApprovalAsync(
        Guid tenantId,
        Guid farmId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the most recently published candidate whose order is Completed
    /// and belongs to the same Tenant, Farm and SurveyService. The caller must
    /// still apply the versioned compatibility policy; same service alone does
    /// not prove Plant identity or label/annotation semantic compatibility.
    /// Ordering is PublishedAt descending, then OrderId descending.
    /// </summary>
    Task<SurveyApprovalPreviousOrderReference?>
        GetPreviousOrderCandidateForApprovalAsync(
            Guid tenantId,
            Guid farmId,
            Guid surveyServiceId,
            CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks inside the active approval transaction whether the applicant email
    /// already belongs to an active Tenant Owner or has an active pending Owner
    /// invitation, locking any matching rows with FOR SHARE.
    /// </summary>
    Task<NewCustomerEmailCheckResult> CheckNewCustomerEmailConflictForApprovalAsync(
        string applicantEmail,
        DateTimeOffset evaluatedAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads and shares-locks the active ManagerFlightDeadlinePolicy (Rank 0).
    /// Returns null if none is configured so approval fails closed.
    /// </summary>
    Task<SurveyApprovalFlightDeadlinePolicyReference?>
        GetActiveManagerFlightDeadlinePolicyForApprovalAsync(
            CancellationToken cancellationToken = default);
}

public sealed record SurveyApprovalServiceReference(
    Guid SurveyServiceId,
    SurveyServiceType? ServiceType,
    SurveyServiceStatus Status,
    uint Version,
    ContractScope Scope = ContractScope.Legacy,
    Guid? PriceId = null,
    decimal? PricePerPole = null,
    decimal? MappingPricePerPole = null,
    decimal? PlantHealthPricePerPole = null);

public sealed record SurveyApprovalTenantOwnerReference(
    Guid TenantId,
    Guid UserId,
    bool IsOwner,
    bool IsMembershipActive,
    bool IsTenantActive,
    bool IsUserActive,
    uint MembershipVersion);

public sealed record SurveyApprovalFarmReference(
    Guid TenantId,
    Guid FarmId,
    bool IsActive,
    long Version);

public sealed record SurveyApprovalManagerReference(
    Guid SystemManagerProfileId,
    Guid UserId,
    bool IsUserActive,
    bool IsProfileActive,
    bool IsAvailable,
    long Version);

public sealed record SurveyApprovalPrimaryAssignmentReference(
    Guid AssignmentId,
    Guid TenantId,
    Guid FarmId,
    Guid SystemManagerProfileId,
    long Version);

public sealed record SurveyApprovalFarmBaselineReference(
    Guid TenantId,
    Guid FarmId,
    Guid? CurrentPublishedBaseMapVersionId,
    int? ConfirmedActivePoleCount,
    Guid? V3BaselineMapVersionId = null,
    Guid? FarmBoundaryVersionId = null);

public sealed record SurveyApprovalPreviousOrderReference(
    Guid SurveyOrderId,
    DateTimeOffset PublishedAt,
    Guid? FarmBaseMapVersionId,
    string? LabelDatasetVersion,
    string? AnnotationRuleVersion);

public sealed record SurveyApprovalFlightDeadlinePolicyReference(
    Guid PolicyId,
    int VersionNumber,
    int DefaultDeadlineDays,
    int MinAllowedDeadlineDays,
    int MaxAllowedDeadlineDays,
    bool AllowPerOrderOverride,
    string TimeZoneId);
