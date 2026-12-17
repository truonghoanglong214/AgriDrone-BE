using AgriDrone.IntegrationContracts.Health;
using AgriDrone.IntegrationContracts.Mapping;
using AgriDrone.IntegrationContracts.Surveys;

namespace AgriDrone.IntegrationContracts.Messaging.Validation;

public static class V3BusinessContractValidators
{
    private static readonly HashSet<string> CandidateBoundaryClassifications =
    [
        BoundaryClassificationsV3.InBoundary,
        BoundaryClassificationsV3.OutOfBoundary,
        BoundaryClassificationsV3.NeedsReview
    ];

    public static IReadOnlyList<string> Validate(MappingCandidatesReadyV4? payload)
    {
        var errors = RequiredIds(
            (payload?.SurveyOrderId, "SurveyOrderId"),
            (payload?.MissionId, "MissionId"),
            (payload?.CaptureAttemptId, "CaptureAttemptId"),
            (payload?.FarmId, "FarmId"),
            (payload?.FarmBoundaryVersionId, "FarmBoundaryVersionId"),
            (payload?.HandoffId, "HandoffId"),
            (payload?.JobId, "JobId"),
            (payload?.ModelVersionId, "ModelVersionId"));

        if (payload is null)
        {
            return errors;
        }

        if (!Enum.IsDefined(payload.MappingKind))
        {
            errors.Add("MappingKind is invalid.");
        }

        OptionalId(payload.CausationId, "CausationId", errors);
        OptionalId(payload.ExpectedCurrentFarmBaseMapVersionId,
            "ExpectedCurrentFarmBaseMapVersionId", errors);
        RequiredText(payload.ModelVersion, "ModelVersion", errors);
        RequiredText(payload.AlgorithmVersion, "AlgorithmVersion", errors);
        OptionalText(payload.BoundaryPolicyVersion, "BoundaryPolicyVersion", errors);
        Utc(payload.ProducedAt, "ProducedAt", errors);
        Bearing(payload.GridBearingDeg, "GridBearingDeg", errors);
        PositiveMeasurement(payload.RowSpacingM, "RowSpacingM", errors);
        PositiveMeasurement(payload.PlantSpacingM, "PlantSpacingM", errors);
        RequiredItems(payload.Candidates, "Candidates", errors);

        if (payload.Candidates is null)
        {
            return errors;
        }

        var providedCandidateIds = payload.Candidates
            .Where(candidate => candidate.CandidateId.HasValue && candidate.CandidateId.Value != Guid.Empty)
            .Select(candidate => candidate.CandidateId!.Value)
            .ToList();
        Unique(providedCandidateIds, "CandidateId", errors);

        var candidateCount = payload.Candidates.Count;
        Maximum(candidateCount, IntegrationContractLimits.MaximumMappingCandidateCount,
            "Mapping candidates", errors);

        foreach (var candidate in payload.Candidates)
        {
            OptionalId(candidate.CandidateId, "CandidateId", errors);
            OptionalId(candidate.SourceObservationId, "SourceObservationId", errors);
            if (candidate.EvidenceMediaAssetIds is not null)
            {
                foreach (var mediaAssetId in candidate.EvidenceMediaAssetIds)
                {
                    RequiredId(mediaAssetId, "EvidenceMediaAssetId", errors);
                }

                Unique(candidate.EvidenceMediaAssetIds,
                    "EvidenceMediaAssetId within a candidate", errors);
            }

            if (candidate.OriginalPosition is not null)
            {
                Point(candidate.OriginalPosition, "OriginalPosition", errors);
            }
            else
            {
                if (candidate.Longitude is < -180 or > 180)
                {
                    errors.Add("Longitude must be in the range [-180, 180].");
                }
                if (candidate.Latitude is < -90 or > 90)
                {
                    errors.Add("Latitude must be in the range [-90, 90].");
                }
                if (candidate.Longitude == 0 && candidate.Latitude == 0)
                {
                    errors.Add("Mapping candidate coordinates (Longitude, Latitude) must be provided.");
                }
            }

            GridPosition(candidate.ProposedRowIndex, candidate.ProposedColumnIndex,
                errors);
            Range(candidate.PositionConfidence, 0, 1,
                "PositionConfidence", errors);

            if (!string.IsNullOrWhiteSpace(candidate.BoundaryClassification))
            {
                Allowed(candidate.BoundaryClassification,
                    CandidateBoundaryClassifications, "BoundaryClassification", errors);
            }

            if (candidate.MeasuredBoundaryDistanceM.HasValue)
            {
                NonNegative(candidate.MeasuredBoundaryDistanceM.Value,
                    "MeasuredBoundaryDistanceM", errors);
            }

            if (candidate.BoundaryThresholdM.HasValue)
            {
                Positive(candidate.BoundaryThresholdM.Value, "BoundaryThresholdM", errors);
            }

            OptionalId(candidate.MatchedPlantId, "MatchedPlantId", errors);
            if (candidate.MatchConfidence.HasValue)
            {
                Range(candidate.MatchConfidence.Value, 0, 1,
                    "MatchConfidence", errors);
            }

            if (candidate.Status is not null &&
                candidate.Status is not ("DETECTED" or "MISSING"))
            {
                errors.Add("Status must be DETECTED or MISSING when provided.");
            }

            if (candidate.Source is { Length: > 100 })
            {
                errors.Add("Source cannot exceed 100 characters.");
            }
        }

        return errors;
    }

    public static IReadOnlyList<string> Validate(FarmBaseMapInternallyApprovedV1? payload)
    {
        var errors = RequiredIds(
            (payload?.ApprovalId, "ApprovalId"),
            (payload?.CausationId, "CausationId"),
            (payload?.SurveyOrderId, "SurveyOrderId"),
            (payload?.SourceMissionId, "SourceMissionId"),
            (payload?.CaptureAttemptId, "CaptureAttemptId"),
            (payload?.FarmId, "FarmId"),
            (payload?.FarmBoundaryVersionId, "FarmBoundaryVersionId"),
            (payload?.FarmBaseMapVersionId, "FarmBaseMapVersionId"),
            (payload?.BaselineMapVersionId, "BaselineMapVersionId"),
            (payload?.MappingCandidateBatchId, "MappingCandidateBatchId"),
            (payload?.PoleCountSnapshotId, "PoleCountSnapshotId"),
            (payload?.ApprovedBy, "ApprovedBy"));

        if (payload is null)
        {
            return errors;
        }

        if (!Enum.IsDefined(payload.MappingKind))
        {
            errors.Add("MappingKind is invalid.");
        }

        RequiredText(payload.EvidenceFingerprint, "EvidenceFingerprint", errors);
        Utc(payload.ApprovedAt, "ApprovedAt", errors);

        if (payload.VerifiedBillablePoleCount < 0)
        {
            errors.Add("VerifiedBillablePoleCount cannot be negative.");
        }

        return errors;
    }

    private static List<string> RequiredIds(params (Guid? Value, string Name)[] values)
    {
        var errors = new List<string>();
        foreach (var (value, name) in values)
        {
            if (!value.HasValue || value.Value == Guid.Empty)
            {
                errors.Add($"{name} is required.");
            }
        }

        return errors;
    }

    private static void Point(GeoJsonPointV3? point, string name,
        List<string> errors)
    {
        if (point is null || !string.Equals(point.Type, "Point",
                StringComparison.Ordinal) || point.Coordinates is null ||
            point.Coordinates.Count != 2)
        {
            errors.Add($"{name} must be an RFC 7946 GeoJSON Point.");
            return;
        }

        var longitude = point.Coordinates[0];
        var latitude = point.Coordinates[1];
        if (!double.IsFinite(longitude) || longitude is < -180 or > 180 ||
            !double.IsFinite(latitude) || latitude is < -90 or > 90)
        {
            errors.Add($"{name} coordinates are outside WGS84 ranges.");
        }
    }

    private static void GridPosition(int? row, int? column, List<string> errors)
    {
        if (row.HasValue != column.HasValue)
        {
            errors.Add("ProposedRowIndex and ProposedColumnIndex must be provided together.");
        }

        if (row.HasValue)
        {
            Positive(row.Value, "ProposedRowIndex", errors);
            Positive(column!.Value, "ProposedColumnIndex", errors);
        }
    }

    private static void Bearing(double value, string name, List<string> errors)
    {
        if (!double.IsFinite(value) || value is < 0 or >= 360)
        {
            errors.Add($"{name} must be in the range [0, 360).");
        }
    }

    private static void PositiveMeasurement(double value, string name,
        List<string> errors)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            errors.Add($"{name} must be a finite value greater than zero.");
        }
    }

    private static void Allowed(string? value, HashSet<string> values,
        string name, List<string> errors)
    {
        if (value is null || !values.Contains(value))
        {
            errors.Add($"{name} has an unsupported value.");
        }
    }

    private static void RequiredId(Guid value, string name, List<string> errors)
    {
        if (value == Guid.Empty)
        {
            errors.Add($"{name} is required.");
        }
    }

    private static void OptionalId(Guid? value, string name, List<string> errors)
    {
        if (value == Guid.Empty)
        {
            errors.Add($"{name} cannot be an empty GUID when provided.");
        }
    }

    private static void RequiredText(string? value, string name,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{name} is required.");
        }
    }

    public static IReadOnlyList<string> Validate(
        SurveyReleaseEvaluationRequestedV1? payload)
    {
        var errors = RequiredIds(
            (payload?.OrderId, "OrderId"),
            (payload?.TenantId, "TenantId"),
            (payload?.FarmId, "FarmId"),
            (payload?.OperationId, "OperationId"));

        if (payload is null)
        {
            return errors;
        }

        if (!Enum.TryParse<SurveyReleaseTriggerSource>(payload.TriggerSource, out var triggerSource) ||
            !Enum.IsDefined(triggerSource) || payload.TriggerSource != triggerSource.ToString())
        {
            errors.Add("TriggerSource must be a supported settlement release trigger.");
        }

        if ((triggerSource is SurveyReleaseTriggerSource.InvoiceFinalization or
            SurveyReleaseTriggerSource.PreReleaseCorrection or SurveyReleaseTriggerSource.AdminReconciliation) &&
            !payload.TriggerActorId.HasValue)
        {
            errors.Add("TriggerActorId is required for a Manager or SystemAdmin trigger.");
        }
        RequiredText(payload.PayloadFingerprint, "PayloadFingerprint", errors);
        Utc(payload.RequestedAt, "RequestedAt", errors);
        OptionalId(payload.ExpectedApprovedResultRevisionId, "ExpectedApprovedResultRevisionId", errors);
        OptionalId(payload.ExpectedCountSnapshotId, "ExpectedCountSnapshotId", errors);
        OptionalId(payload.ExpectedInvoiceRevisionId, "ExpectedInvoiceRevisionId", errors);
        OptionalId(payload.ExpectedCommercialPolicyVersionId, "ExpectedCommercialPolicyVersionId", errors);
        OptionalId(payload.ExpectedSurveyServicePriceId, "ExpectedSurveyServicePriceId", errors);
        OptionalId(payload.TriggerActorId, "TriggerActorId", errors);
        OptionalId(payload.TriggerPaymentId, "TriggerPaymentId", errors);
        OptionalId(payload.TriggerFundingReceiptId, "TriggerFundingReceiptId", errors);
        return errors;
    }

    private static void OptionalText(string? value, string name,
        List<string> errors)
    {
        if (value is not null && string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{name} cannot be whitespace when provided.");
        }
    }

    private static void RequiredItems<T>(IReadOnlyCollection<T>? values,
        string name, List<string> errors)
    {
        if (values is null || values.Count == 0)
        {
            errors.Add($"{name} must contain at least one item.");
        }
    }

    private static void Positive(decimal value, string name, List<string> errors)
    {
        if (value <= 0)
        {
            errors.Add($"{name} must be greater than zero.");
        }
    }

    private static void NonNegative(decimal value, string name,
        List<string> errors)
    {
        if (value < 0)
        {
            errors.Add($"{name} cannot be negative.");
        }
    }

    private static void Range(decimal value, decimal minimum, decimal maximum,
        string name, List<string> errors)
    {
        if (value < minimum || value > maximum)
        {
            errors.Add($"{name} must be in the range [{minimum}, {maximum}].");
        }
    }

    private static void Maximum(int count, int maximum, string name,
        List<string> errors)
    {
        if (count > maximum)
        {
            errors.Add($"{name} cannot exceed {maximum} items.");
        }
    }

    private static void Unique<T>(IEnumerable<T> values, string name,
        List<string> errors) where T : notnull
    {
        var items = values.ToArray();
        if (items.Distinct().Count() != items.Length)
        {
            errors.Add($"{name} values must be unique.");
        }
    }

    private static void Utc(DateTimeOffset value, string name,
        List<string> errors)
    {
        if (value == default || value.Offset != TimeSpan.Zero)
        {
            errors.Add($"{name} must be a non-default UTC timestamp.");
        }
    }
}
