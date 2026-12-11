using System.Text.Json;
using AgriDrone.Modules.Surveys.Application.Features.Requests.Common;

namespace AgriDrone.Api.Contracts.Surveys.Requests;

public sealed record SurveyRequestAcknowledgementApiResponse(
    Guid Id,
    string RequestNumber,
    string? TenantCode,
    string? TenantName,
    string Kind,
    string Status,
    DateTimeOffset CreatedAt);

public sealed record SurveyRequestInboxItemApiResponse(
    Guid Id,
    string RequestNumber,
    string Kind,
    string Status,
    Guid SurveyServiceId,
    string SurveyServiceCode,
    Guid? TenantId,
    string? TenantCode,
    string? TenantName,
    Guid? FarmId,
    string FarmName,
    decimal ApproximateAreaHa,
    int? EstimatedPoleCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    bool HasPotentialDuplicateCompany = false);

public sealed record SurveyRequestDetailApiResponse(
    Guid Id,
    string RequestNumber,
    string Kind,
    string Status,
    Guid? TenantId,
    Guid? FarmId,
    Guid? RequestedByUserId,
    string? TenantCode,
    string? TenantName,
    Guid SurveyServiceId,
    string SurveyServiceCode,
    string SurveyServiceName,
    string ApplicantName,
    string ApplicantEmail,
    string ApplicantPhone,
    string FarmName,
    string FarmAddress,
    decimal ApproximateAreaHa,
    SurveyRequestCandidateLocationApiResponse CandidateLocation,
    int? EstimatedPoleCount,
    DateTimeOffset? PreferredStartAt,
    DateTimeOffset? PreferredEndAt,
    string? Notes,
    uint Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string ChecklistVersion,
    IReadOnlyList<SurveyRequestChecklistItemApiResponse> ChecklistItems,
    IReadOnlyList<SurveyRequestReviewApiResponse> Reviews,
    SurveyRequestDuplicateCompanyWarningApiResponse? DuplicateCompanyWarning = null,
    SurveyRequestQuoteResponse? IndicativeQuote = null);

public sealed record SurveyRequestDuplicateCompanyWarningApiResponse(
    bool HasPotentialDuplicate,
    IReadOnlyList<DuplicateTenantMatchApiResponse> MatchingTenants,
    IReadOnlyList<DuplicateSurveyRequestMatchApiResponse> MatchingRequests);

public sealed record DuplicateTenantMatchApiResponse(
    Guid TenantId,
    string Code,
    string Name,
    string Status);

public sealed record DuplicateSurveyRequestMatchApiResponse(
    Guid RequestId,
    string RequestNumber,
    string TenantName,
    string ApplicantEmail,
    string Status,
    DateTimeOffset CreatedAt);

public sealed record SurveyRequestCandidateLocationApiResponse(
    double Longitude,
    double Latitude,
    int MapSrid,
    bool IsApprovedFarmBoundary);

public sealed record SurveyRequestChecklistItemApiResponse(
    string Code,
    string Description);

public sealed record SurveyRequestReviewApiResponse(
    Guid Id,
    string Decision,
    JsonElement ChecklistSnapshot,
    string Reason,
    Guid ReviewedBy,
    DateTimeOffset ReviewedAt);

public sealed record SurveyRequestReviewMutationApiResponse(
    Guid Id,
    string RequestNumber,
    string Status,
    uint Version,
    DateTimeOffset UpdatedAt);

public sealed record SurveyRequestRejectionApiResponse(
    Guid Id,
    string RequestNumber,
    string Status,
    uint Version,
    Guid ReviewId,
    DateTimeOffset ReviewedAt);
