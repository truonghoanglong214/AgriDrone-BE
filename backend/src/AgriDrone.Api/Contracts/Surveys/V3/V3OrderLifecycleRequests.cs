using System.ComponentModel.DataAnnotations;

namespace AgriDrone.Api.Contracts.Surveys.V3;

public sealed record AssignV3OrderManagerRequest(
    [Required] uint? ExpectedOrderVersion,
    Guid OperationId,
    Guid ManagerProfileId,
    [Required, StringLength(500)] string Reason,
    [param: Range(1, 180)] int? FlightDeadlineDays = null);

public sealed record RecordV3CancellationRefundTransferRequest(
    Guid OperationId,
    [Required, StringLength(150)] string TransferReference,
    decimal Amount);
