using AgriDrone.Modules.Missions.Domain.Missions;
using AgriDrone.SharedKernel.Application;

namespace AgriDrone.Modules.Missions.Application.Features.Media.DeleteMissionMedia;

internal static class DeleteMissionMediaError
{
    public static AppError MediaNotFound() =>
        AppError.NotFound(
            "MediaDelete.NotFound",
            "No matching media assets were found for this mission.");

    public static AppError MissionStatusNotAllowed(MissionStatus status) =>
        AppError.Conflict(
            "MediaDelete.MissionStatusNotAllowed",
            $"Media cannot be deleted when mission is in status '{status}'. Only Uploading, UploadFailed, or FlightCompleted are allowed.");

    public static AppError EmptyMediaIds() =>
        AppError.Validation(
            "MediaDelete.EmptyMediaIds",
            "At least one media asset ID must be provided for deletion.");
}
