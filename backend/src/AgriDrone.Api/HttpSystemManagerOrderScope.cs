using AgriDrone.SharedKernel.Application.Abstractions.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace AgriDrone.Api;

// The scope is selected from matched manager actions and their resource IDs.
// Ordinary Farm actions never use a supplied Order or Mission ID for authorization.
internal sealed class HttpSystemManagerOrderScope(IHttpContextAccessor accessor) : ISystemManagerOrderScope
{
    public SystemManagerOrderResource? GetResource()
    {
        var context = accessor.HttpContext;
        var action = context?.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (context is null || action is null)
            return null;

        return action.ControllerName switch
        {
            "SystemManagerMissions" or "MissionMedia" or "MissionUpload" or "MissionOrthophoto" or
            "MissionTelemetry" or "MissionTelemetryNormalization" =>
                FromRoute(context, "missionId", SystemManagerOrderResourceKind.Mission),
            "V3SystemManagerSurveyOrders" => FromRoute(context, "orderId", SystemManagerOrderResourceKind.Order),
            "SystemManagerWork" => FromRoute(context, "surveyOrderId", SystemManagerOrderResourceKind.Order),
            "SystemManagerFarmBaseMaps" => FromRoute(context, "draftId", SystemManagerOrderResourceKind.MapDraft) ??
                FromId(context.Request.Query["surveyOrderId"].ToString(), SystemManagerOrderResourceKind.Order),
            "PlantHealthReview" =>
                FromRoute(context, "observationId", SystemManagerOrderResourceKind.Observation),
            _ => null
        };
    }

    private static SystemManagerOrderResource? FromRoute(
        HttpContext context, string key, SystemManagerOrderResourceKind kind) =>
        FromId(context.Request.RouteValues[key]?.ToString(), kind);

    private static SystemManagerOrderResource? FromId(string? value, SystemManagerOrderResourceKind kind) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? new SystemManagerOrderResource(kind, id) : null;
}
