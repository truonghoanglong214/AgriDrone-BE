using AgriDrone.SharedKernel.Domain;
using AgriDrone.Modules.Plants.Domain.Plants;
using NetTopologySuite.Geometries;

namespace AgriDrone.Modules.Plants.Domain.Mapping;

public sealed class PlantChangeEvent : Entity
{
    private PlantChangeEvent()
    {
    }

    private PlantChangeEvent(
        Guid id,
        Guid farmId,
        Guid? missionId,
        Guid plantId,
        PlantChangeType changeType,
        PlantChangeSource source,
        Point? oldLocation,
        Point newLocation,
        int? oldRowIndex,
        int? newRowIndex,
        int? oldColumnIndex,
        int? newColumnIndex,
        PlantLifecycleStatus? oldLifecycleStatus,
        Guid actorId,
        string? notes,
        DateTimeOffset createdAt)
    {
        Id = id;
        FarmId = farmId;
        MissionId = missionId;
        PlantId = plantId;
        ChangeType = changeType;
        Source = source;
        OldLocation = CopyPoint(oldLocation);
        NewLocation = CopyPoint(newLocation);
        OldRowIndex = oldRowIndex;
        NewRowIndex = newRowIndex;
        OldColumnIndex = oldColumnIndex;
        NewColumnIndex = newColumnIndex;
        OldLifecycleStatus = oldLifecycleStatus;
        NewLifecycleStatus = PlantLifecycleStatus.Active;
        CreatedBy = actorId;
        Status = ReviewStatus.Confirmed;
        Notes = notes;
        ReviewedBy = actorId;
        ReviewedAt = createdAt;
        CreatedAt = createdAt;
    }

    public Guid FarmId { get; private set; }

    public Guid? FarmBaseMapVersionId { get; private set; }

    public Guid? MissionId { get; private set; }

    public Guid? PlantId { get; private set; }

    public Guid? PlantProfileId { get; private set; }

    public Guid? SourceSurveyOrderId { get; private set; }

    public Guid? SpatialPolicyVersionId { get; private set; }

    public Guid? ManagerDecisionId { get; private set; }

    public PlantChangeType ChangeType { get; private set; }

    public PlantChangeSource Source { get; private set; }

    public Point? OldLocation { get; private set; }

    public Point? NewLocation { get; private set; }

    public int? OldRowIndex { get; private set; }

    public int? NewRowIndex { get; private set; }

    public int? OldColumnIndex { get; private set; }

    public int? NewColumnIndex { get; private set; }

    public PlantLifecycleStatus? OldLifecycleStatus { get; private set; }

    public PlantLifecycleStatus? NewLifecycleStatus { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public ReviewStatus Status { get; private set; }

    public string? Notes { get; private set; }

    public Guid? ReviewedBy { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Plant? Plant { get; private set; }

    public void SetLineageMetadata(
        Guid? plantProfileId,
        Guid? sourceSurveyOrderId,
        Guid? spatialPolicyVersionId,
        Guid? managerDecisionId)
    {
        if (plantProfileId.HasValue) DomainGuard.NotEmpty(plantProfileId.Value);
        if (sourceSurveyOrderId.HasValue) DomainGuard.NotEmpty(sourceSurveyOrderId.Value);
        if (spatialPolicyVersionId.HasValue) DomainGuard.NotEmpty(spatialPolicyVersionId.Value);
        if (managerDecisionId.HasValue) DomainGuard.NotEmpty(managerDecisionId.Value);

        PlantProfileId = plantProfileId;
        SourceSurveyOrderId = sourceSurveyOrderId;
        SpatialPolicyVersionId = spatialPolicyVersionId;
        ManagerDecisionId = managerDecisionId;
    }

    public static PlantChangeEvent BaseMapPlantCreated(
        Guid farmId,
        Guid farmBaseMapVersionId,
        Guid plantId,
        Point location,
        int rowIndex,
        int columnIndex,
        Guid actorId,
        string? reason,
        DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(plantId);
        DomainGuard.NotEmpty(actorId);
        EnsureLocation(location, nameof(location));
        ArgumentOutOfRangeException.ThrowIfLessThan(rowIndex, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(columnIndex, 1);
        DomainGuard.Utc(createdAt);

        return new PlantChangeEvent
        {
            Id = Guid.NewGuid(),
            FarmId = farmId,
            FarmBaseMapVersionId = farmBaseMapVersionId,
            MissionId = null,
            PlantId = plantId,
            ChangeType = PlantChangeType.NewPlant,
            Source = PlantChangeSource.Manual,
            OldLocation = null,
            NewLocation = CopyPoint(location),
            OldRowIndex = null,
            NewRowIndex = rowIndex,
            OldColumnIndex = null,
            NewColumnIndex = columnIndex,
            OldLifecycleStatus = null,
            NewLifecycleStatus = PlantLifecycleStatus.Active,
            CreatedBy = actorId,
            Status = ReviewStatus.Confirmed,
            Notes = reason?.Trim() ?? "Created manually on published base map.",
            ReviewedBy = actorId,
            ReviewedAt = createdAt,
            CreatedAt = createdAt
        };
    }

    public static PlantChangeEvent BaseMapPlantRelocated(
        Guid farmId,
        Guid farmBaseMapVersionId,
        Guid plantId,
        Point? oldLocation,
        Point newLocation,
        int? oldRowIndex,
        int newRowIndex,
        int? oldColumnIndex,
        int newColumnIndex,
        PlantLifecycleStatus lifecycleStatus,
        Guid actorId,
        string? reason,
        DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(plantId);
        DomainGuard.NotEmpty(actorId);
        EnsureLocation(newLocation, nameof(newLocation));
        ArgumentOutOfRangeException.ThrowIfLessThan(newRowIndex, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(newColumnIndex, 1);
        DomainGuard.Utc(createdAt);

        return new PlantChangeEvent
        {
            Id = Guid.NewGuid(),
            FarmId = farmId,
            FarmBaseMapVersionId = farmBaseMapVersionId,
            MissionId = null,
            PlantId = plantId,
            ChangeType = PlantChangeType.MappingDifference,
            Source = PlantChangeSource.Manual,
            OldLocation = CopyPoint(oldLocation),
            NewLocation = CopyPoint(newLocation),
            OldRowIndex = oldRowIndex,
            NewRowIndex = newRowIndex,
            OldColumnIndex = oldColumnIndex,
            NewColumnIndex = newColumnIndex,
            OldLifecycleStatus = lifecycleStatus,
            NewLifecycleStatus = lifecycleStatus,
            CreatedBy = actorId,
            Status = ReviewStatus.Confirmed,
            Notes = reason?.Trim() ?? "Relocated manually on published base map.",
            ReviewedBy = actorId,
            ReviewedAt = createdAt,
            CreatedAt = createdAt
        };
    }

    public static PlantChangeEvent BaseMapPlantRemoved(
        Guid farmId,
        Guid farmBaseMapVersionId,
        Guid plantId,
        Point? oldLocation,
        int? oldRowIndex,
        int? oldColumnIndex,
        PlantLifecycleStatus oldLifecycleStatus,
        Guid actorId,
        string? reason,
        DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(plantId);
        DomainGuard.NotEmpty(actorId);
        DomainGuard.Utc(createdAt);

        return new PlantChangeEvent
        {
            Id = Guid.NewGuid(),
            FarmId = farmId,
            FarmBaseMapVersionId = farmBaseMapVersionId,
            MissionId = null,
            PlantId = plantId,
            ChangeType = PlantChangeType.RemovedPlant,
            Source = PlantChangeSource.Manual,
            OldLocation = CopyPoint(oldLocation),
            NewLocation = CopyPoint(oldLocation),
            OldRowIndex = oldRowIndex,
            NewRowIndex = oldRowIndex,
            OldColumnIndex = oldColumnIndex,
            NewColumnIndex = oldColumnIndex,
            OldLifecycleStatus = oldLifecycleStatus,
            NewLifecycleStatus = PlantLifecycleStatus.Removed,
            CreatedBy = actorId,
            Status = ReviewStatus.Confirmed,
            Notes = reason?.Trim() ?? "Removed manually on published base map.",
            ReviewedBy = actorId,
            ReviewedAt = createdAt,
            CreatedAt = createdAt
        };
    }

    public static PlantChangeEvent MappingCreated(
        Guid farmId,
        Guid missionId,
        Guid plantId,
        Point location,
        int rowIndex,
        int columnIndex,
        Guid actorId,
        DateTimeOffset createdAt) =>
        Create(
            farmId,
            missionId,
            plantId,
            PlantChangeType.NewPlant,
            oldLocation: null,
            location,
            oldRowIndex: null,
            rowIndex,
            oldColumnIndex: null,
            columnIndex,
            oldLifecycleStatus: null,
            actorId,
            createdAt);

    public static PlantChangeEvent CreatedWithLineage(
        Guid farmId,
        Guid plantProfileId,
        Guid sourceSurveyOrderId,
        Guid? missionId,
        Guid plantId,
        Guid farmBaseMapVersionId,
        Guid spatialPolicyVersionId,
        Point location,
        int rowIndex,
        int columnIndex,
        Guid actorId,
        DateTimeOffset createdAt,
        string? notes = null)
    {
        DomainGuard.NotEmpty(plantProfileId);
        DomainGuard.NotEmpty(sourceSurveyOrderId);
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(spatialPolicyVersionId);

        var evt = Create(
            farmId,
            missionId,
            plantId,
            PlantChangeType.NewPlant,
            oldLocation: null,
            location,
            oldRowIndex: null,
            rowIndex,
            oldColumnIndex: null,
            columnIndex,
            oldLifecycleStatus: null,
            actorId,
            createdAt,
            notes);

        evt.FarmBaseMapVersionId = farmBaseMapVersionId;
        evt.PlantProfileId = plantProfileId;
        evt.SourceSurveyOrderId = sourceSurveyOrderId;
        evt.SpatialPolicyVersionId = spatialPolicyVersionId;
        return evt;
    }

    public static PlantChangeEvent Relocated(
        Guid farmId,
        Guid plantProfileId,
        Guid sourceSurveyOrderId,
        Guid? missionId,
        Guid plantId,
        Guid farmBaseMapVersionId,
        Guid spatialPolicyVersionId,
        Guid? managerDecisionId,
        Point? oldLocation,
        Point newLocation,
        int? oldRowIndex,
        int newRowIndex,
        int? oldColumnIndex,
        int newColumnIndex,
        PlantLifecycleStatus lifecycleStatus,
        Guid actorId,
        DateTimeOffset createdAt,
        string? notes = null)
    {
        DomainGuard.NotEmpty(plantProfileId);
        DomainGuard.NotEmpty(sourceSurveyOrderId);
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(spatialPolicyVersionId);

        var evt = Create(
            farmId,
            missionId,
            plantId,
            PlantChangeType.MappingDifference,
            oldLocation,
            newLocation,
            oldRowIndex,
            newRowIndex,
            oldColumnIndex,
            newColumnIndex,
            lifecycleStatus,
            actorId,
            createdAt,
            notes);

        evt.FarmBaseMapVersionId = farmBaseMapVersionId;
        evt.PlantProfileId = plantProfileId;
        evt.SourceSurveyOrderId = sourceSurveyOrderId;
        evt.SpatialPolicyVersionId = spatialPolicyVersionId;
        evt.ManagerDecisionId = managerDecisionId;
        return evt;
    }

    public static PlantChangeEvent Replaced(
        Guid farmId,
        Guid plantProfileId,
        Guid predecessorPlantProfileId,
        Guid sourceSurveyOrderId,
        Guid? missionId,
        Guid plantId,
        Guid farmBaseMapVersionId,
        Guid spatialPolicyVersionId,
        Guid managerDecisionId,
        Point? oldLocation,
        Point newLocation,
        int? oldRowIndex,
        int newRowIndex,
        int? oldColumnIndex,
        int newColumnIndex,
        Guid actorId,
        DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(plantProfileId);
        DomainGuard.NotEmpty(predecessorPlantProfileId);
        DomainGuard.NotEmpty(sourceSurveyOrderId);
        DomainGuard.NotEmpty(farmBaseMapVersionId);
        DomainGuard.NotEmpty(spatialPolicyVersionId);
        DomainGuard.NotEmpty(managerDecisionId);

        var evt = Create(
            farmId,
            missionId,
            plantId,
            PlantChangeType.MappingDifference,
            oldLocation,
            newLocation,
            oldRowIndex,
            newRowIndex,
            oldColumnIndex,
            newColumnIndex,
            PlantLifecycleStatus.Active,
            actorId,
            createdAt);

        evt.FarmBaseMapVersionId = farmBaseMapVersionId;
        evt.PlantProfileId = plantProfileId;
        evt.SourceSurveyOrderId = sourceSurveyOrderId;
        evt.SpatialPolicyVersionId = spatialPolicyVersionId;
        evt.ManagerDecisionId = managerDecisionId;
        return evt;
    }

    public static PlantChangeEvent MappingPositionChanged(
        Guid farmId,
        Guid missionId,
        Guid plantId,
        Point? oldLocation,
        Point newLocation,
        int? oldRowIndex,
        int newRowIndex,
        int? oldColumnIndex,
        int newColumnIndex,
        PlantLifecycleStatus lifecycleStatus,
        Guid actorId,
        DateTimeOffset createdAt) =>
        Create(
            farmId,
            missionId,
            plantId,
            PlantChangeType.MappingDifference,
            oldLocation,
            newLocation,
            oldRowIndex,
            newRowIndex,
            oldColumnIndex,
            newColumnIndex,
            lifecycleStatus,
            actorId,
            createdAt);

    public static PlantChangeEvent ManualRegistered(
        Guid farmId,
        Guid plantId,
        Point location,
        int? rowIndex,
        int? columnIndex,
        Guid actorId,
        string reason,
        DateTimeOffset createdAt)
    {
        DomainGuard.NotEmpty(farmId);
        DomainGuard.NotEmpty(plantId);
        DomainGuard.NotEmpty(actorId);
        EnsureLocation(location, nameof(location));
        EnsureOptionalGridPosition(rowIndex, columnIndex);

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException(
                "Manual plant registration reason is required.",
                nameof(reason));
        }

        DomainGuard.Utc(createdAt);

        return new PlantChangeEvent(
            Guid.NewGuid(),
            farmId,
            missionId: null,
            plantId,
            PlantChangeType.NewPlant,
            PlantChangeSource.Manual,
            oldLocation: null,
            location,
            oldRowIndex: null,
            rowIndex,
            oldColumnIndex: null,
            columnIndex,
            oldLifecycleStatus: null,
            actorId,
            reason.Trim(),
            createdAt);
    }

    private static PlantChangeEvent Create(
        Guid farmId,
        Guid? missionId,
        Guid plantId,
        PlantChangeType changeType,
        Point? oldLocation,
        Point newLocation,
        int? oldRowIndex,
        int newRowIndex,
        int? oldColumnIndex,
        int newColumnIndex,
        PlantLifecycleStatus? oldLifecycleStatus,
        Guid actorId,
        DateTimeOffset createdAt,
        string? notes = null)
    {
        DomainGuard.NotEmpty(farmId);
        if (missionId.HasValue) DomainGuard.NotEmpty(missionId.Value);
        DomainGuard.NotEmpty(plantId);
        DomainGuard.NotEmpty(actorId);
        EnsureLocation(newLocation, nameof(newLocation));
        ArgumentOutOfRangeException.ThrowIfLessThan(newRowIndex, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(newColumnIndex, 1);
        DomainGuard.Utc(createdAt);

        return new PlantChangeEvent(
            Guid.NewGuid(),
            farmId,
            missionId,
            plantId,
            changeType,
            PlantChangeSource.MissionAi,
            oldLocation,
            newLocation,
            oldRowIndex,
            newRowIndex,
            oldColumnIndex,
            newColumnIndex,
            oldLifecycleStatus,
            actorId,
            notes: string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            createdAt);
    }

    private static void EnsureOptionalGridPosition(
        int? rowIndex,
        int? columnIndex)
    {
        if (rowIndex.HasValue != columnIndex.HasValue)
        {
            throw new ArgumentException(
                "Row index and column index must either both be provided or both be omitted.",
                nameof(rowIndex));
        }

        if (!rowIndex.HasValue)
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(
            rowIndex.Value,
            1,
            nameof(rowIndex));
        ArgumentOutOfRangeException.ThrowIfLessThan(
            columnIndex!.Value,
            1,
            nameof(columnIndex));
    }

    private static void EnsureLocation(
        Point location,
        string parameterName)
    {
        if (location is null)
        {
            throw new ArgumentNullException(parameterName);
        }

        if (location.IsEmpty)
        {
            throw new ArgumentException(
                "Location cannot be empty.",
                parameterName);
        }

        if (location.SRID != 4326)
        {
            throw new ArgumentException(
                "Location must have SRID 4326.",
                parameterName);
        }

        if (!double.IsFinite(location.X) || !double.IsFinite(location.Y))
        {
            throw new ArgumentException(
                "Location coordinates must be finite numbers.",
                parameterName);
        }

        if (location.X is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                "Longitude must be between -180 and 180 degrees.");
        }

        if (location.Y is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                "Latitude must be between -90 and 90 degrees.");
        }
    }

    private static Point? CopyPoint(Point? point) =>
        point is null
            ? null
            : new Point(point.X, point.Y)
            {
                SRID = point.SRID
            };
}
