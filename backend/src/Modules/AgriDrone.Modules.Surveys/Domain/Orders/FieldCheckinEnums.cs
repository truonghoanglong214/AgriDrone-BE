namespace AgriDrone.Modules.Surveys.Domain;

public enum FieldCheckinOutOfRangeMode
{
    StrictReject,
    FlagForReview
}

public enum CaptureFieldEvidenceStage
{
    PreFlightCheckin,
    PostFlight,
    Incident
}

public enum CaptureFieldEvidenceVerificationStatus
{
    Verified,
    FlaggedOutOfRange,
    Rejected
}
