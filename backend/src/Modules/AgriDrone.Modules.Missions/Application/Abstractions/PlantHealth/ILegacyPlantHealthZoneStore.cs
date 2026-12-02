namespace AgriDrone.Modules.Missions.Application.Abstractions.PlantHealth;

internal interface ILegacyPlantHealthZoneStore
{
    Task<MergeZoneData?> FindMergeSourceAsync(Guid zoneId, Guid farmId, CancellationToken cancellationToken);

    Task<List<MergeZoneMember>> ListMergeMembersAsync(Guid zoneId, CancellationToken cancellationToken);

    Task AddMergedZoneAsync(
        Guid newZoneId, Guid newZoneKey, MergeZoneData baseZone, Guid farmId, string mergedProposalId,
        string geometryWkt, string recommendationDoc, string evidenceDoc, CancellationToken cancellationToken);

    Task AddMembershipAsync(Guid zoneId, Guid farmId, Guid plantId, int version, double confidence, CancellationToken cancellationToken);

    Task RejectMergedSourceAsync(Guid zoneId, Guid newZoneId, CancellationToken cancellationToken);

    Task<ZoneReviewState?> FindZoneStatusAsync(Guid zoneId, Guid farmId, CancellationToken cancellationToken);

    Task ApplyReshapedBoundaryAsync(Guid zoneId, string geometryWkt, int newMembershipVersion, CancellationToken cancellationToken);

    Task<string?> FindProposedGeoJsonAsync(Guid zoneId, CancellationToken cancellationToken);

    Task<List<Guid>> ListCurrentMemberIdsAsync(Guid zoneId, int version, CancellationToken cancellationToken);

    Task ApplyMembershipVersionAsync(Guid zoneId, int version, CancellationToken cancellationToken);

    Task<int> CountMembersAsync(Guid zoneId, int version, CancellationToken cancellationToken);
}

internal sealed record MergeZoneData(
    Guid Id,
    Guid FarmId,
    Guid SurveyOrderId,
    Guid SurveyResultId,
    Guid FarmBoundaryVersionId,
    Guid FarmBaseMapVersionId,
    Guid TenantId,
    Guid PlantConditionId,
    Guid HealthLevelId,
    Guid SourceHandoffId,
    string SourceProposalId,
    string Status);

internal sealed record MergeZoneMember(Guid PlantId, double Confidence);
internal sealed record ZoneReviewState(Guid Id, string Status, int CurrentMembershipVersion);
