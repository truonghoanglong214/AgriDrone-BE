using System.ComponentModel.DataAnnotations;

namespace AgriDrone.Api.Contracts.Surveys.V3;

public sealed record AcceptV3OrderAssignmentRequest(
    [param: Required] uint? ExpectedOrderVersion,
    [param: Required] Guid? OperationId,
    [param: StringLength(500)] string? Note);

public sealed record DeclineV3OrderAssignmentRequest(
    [param: Required] uint? ExpectedOrderVersion,
    [param: Required] Guid? OperationId,
    [param: Required, StringLength(500, MinimumLength = 1)] string Reason);

public sealed record CheckoutV3OrderAssignmentRequest(
    [param: Required] uint? ExpectedOrderVersion,
    [param: Required] Guid? OperationId,
    [param: StringLength(500)] string? Note);
