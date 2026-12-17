using AgriDrone.Api.Contracts.Surveys.Requests;
using AgriDrone.Api.Contracts.Surveys.Approvals;
using AgriDrone.Modules.Surveys.Application.Features.Approvals.ApproveSurveyRequest;
using AgriDrone.Modules.Surveys.Application.Features.Requests.GetSurveyRequestDetail;
using AgriDrone.Modules.Surveys.Application.Features.Requests.GetSurveyRequestInbox;
using AgriDrone.Modules.Surveys.Application.Features.Requests.RejectSurveyRequest;
using AgriDrone.Modules.Surveys.Application.Features.Requests.StartSurveyRequestReview;
using AgriDrone.Modules.Surveys.Domain;
using AgriDrone.SharedKernel.Application.Pagination;

namespace AgriDrone.Api.Mapping;

internal static class SurveyRequestResponseMapper
{
    public static PagedResult<SurveyRequestInboxItemApiResponse> ToResponse(
        PagedResult<SurveyRequestInboxItemResponse> page) =>
        new(
            page.Items.Select(ToResponse).ToArray(),
            page.PageNumber,
            page.PageSize,
            page.TotalCount);

    public static SurveyRequestDetailApiResponse ToResponse(
        SurveyRequestDetailResponse response) =>
        new(
            response.Id,
            response.RequestNumber,
            MapKind(response.Kind),
            MapStatus(response.Status),
            response.TenantId,
            response.FarmId,
            response.RequestedByUserId,
            response.TenantCode,
            response.TenantName,
            response.SurveyServiceId,
            response.SurveyServiceCode,
            response.SurveyServiceName,
            response.ApplicantName,
            response.ApplicantEmail,
            response.ApplicantPhone,
            response.FarmName,
            response.FarmAddress,
            response.ApproximateAreaHa,
            new SurveyRequestCandidateLocationApiResponse(
                response.CandidateLocation.Longitude,
                response.CandidateLocation.Latitude,
                response.CandidateLocation.MapSrid,
                response.CandidateLocation.IsApprovedFarmBoundary),
            response.EstimatedPoleCount,
            response.PreferredStartAt,
            response.PreferredEndAt,
            response.Notes,
            response.Version,
            response.CreatedAt,
            response.UpdatedAt,
            response.ChecklistVersion,
            response.ChecklistItems.Select(item =>
                    new SurveyRequestChecklistItemApiResponse(
                        item.Code,
                        item.Description))
                .ToArray(),
            response.Reviews.Select(review =>
                    new SurveyRequestReviewApiResponse(
                        review.Id,
                        MapDecision(review.Decision),
                        review.ChecklistSnapshot,
                        review.Reason,
                        review.ReviewedBy,
                        review.ReviewedAt))
                .ToArray(),
            response.DuplicateCompanyWarning is null
                ? null
                : new SurveyRequestDuplicateCompanyWarningApiResponse(
                    response.DuplicateCompanyWarning.HasPotentialDuplicate,
                    response.DuplicateCompanyWarning.MatchingTenants
                        .Select(item => new DuplicateTenantMatchApiResponse(
                            item.TenantId,
                            item.Code,
                            item.Name,
                            item.Status))
                        .ToArray(),
                    response.DuplicateCompanyWarning.MatchingRequests
                        .Select(item => new DuplicateSurveyRequestMatchApiResponse(
                            item.RequestId,
                            item.RequestNumber,
                            item.TenantName,
                            item.ApplicantEmail,
                            item.Status,
                            item.CreatedAt))
                        .ToArray()),
            response.IndicativeQuote);

    public static SurveyRequestReviewMutationApiResponse ToResponse(
        StartSurveyRequestReviewResponse response) =>
        new(
            response.Id,
            response.RequestNumber,
            MapStatus(response.Status),
            response.Version,
            response.UpdatedAt);

    public static SurveyRequestRejectionApiResponse ToResponse(
        RejectSurveyRequestResponse response) =>
        new(
            response.Id,
            response.RequestNumber,
            MapStatus(response.Status),
            response.Version,
            response.ReviewId,
            response.ReviewedAt);

    public static ApproveSurveyRequestApiResponse ToResponse(
        ApproveSurveyRequestResponse response) =>
        new(
            response.SurveyRequestId,
            response.RequestNumber,
            MapStatus(response.RequestStatus),
            response.RequestVersion,
            response.ApprovalReviewId,
            response.SurveyOrderId,
            response.OrderNumber,
            SurveyOrderResponseMapper.MapStatus(response.OrderStatus),
            response.TenantId,
            response.FarmId,
            response.SystemManagerProfileId,
            response.PrimaryManagerAssignmentId,
            response.OwnerInvitationId,
            response.RequiresBaselineMapping,
            response.PreviousCompatibleOrderId,
            response.PreviousOrderCompatibilityPolicyVersion,
            response.PreviousOrderCompatibilityReason,
            response.ApprovedAt,
            response.FlightDeadlineAt,
            response.FlightDeadlineDays);

    private static SurveyRequestInboxItemApiResponse ToResponse(
        SurveyRequestInboxItemResponse response) =>
        new(
            response.Id,
            response.RequestNumber,
            MapKind(response.Kind),
            MapStatus(response.Status),
            response.SurveyServiceId,
            response.SurveyServiceCode,
            response.TenantId,
            response.TenantCode,
            response.TenantName,
            response.FarmId,
            response.FarmName,
            response.ApproximateAreaHa,
            response.EstimatedPoleCount,
            response.CreatedAt,
            response.UpdatedAt,
            response.Version,
            response.HasPotentialDuplicateCompany);

    private static string MapKind(SurveyRequestKind kind) =>
        kind switch
        {
            SurveyRequestKind.NewCustomer => "NEW_CUSTOMER",
            SurveyRequestKind.ExistingTenantNewFarm =>
                "EXISTING_TENANT_NEW_FARM",
            SurveyRequestKind.ExistingFarmSurvey => "EXISTING_FARM_SURVEY",
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Unsupported survey request kind.")
        };

    private static string MapStatus(SurveyRequestStatus status) =>
        status switch
        {
            SurveyRequestStatus.Submitted => "SUBMITTED",
            SurveyRequestStatus.UnderReview => "UNDER_REVIEW",
            SurveyRequestStatus.Approved => "APPROVED",
            SurveyRequestStatus.Rejected => "REJECTED",
            SurveyRequestStatus.Withdrawn => "WITHDRAWN",
            _ => throw new ArgumentOutOfRangeException(
                nameof(status),
                status,
                "Unsupported survey request status.")
        };

    private static string MapDecision(SurveyReviewDecision decision) =>
        decision switch
        {
            SurveyReviewDecision.Approved => "APPROVED",
            SurveyReviewDecision.Rejected => "REJECTED",
            _ => throw new ArgumentOutOfRangeException(
                nameof(decision),
                decision,
                "Unsupported survey review decision.")
        };
}
