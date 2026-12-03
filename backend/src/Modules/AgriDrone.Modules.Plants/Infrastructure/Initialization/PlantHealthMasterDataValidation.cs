using AgriDrone.Modules.Plants.Domain.Conditions;
using AgriDrone.Modules.Plants.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgriDrone.Modules.Plants.Infrastructure.Initialization;

internal sealed record PlantHealthLabelSeedSnapshot(
    string Code,
    PlantHealthLabelKind? LabelKind,
    string? DatasetVersion,
    string? AnnotationRuleVersion,
    string? TeamLabelLimitation,
    bool IsActive);

internal sealed record PlantHealthMasterDataValidationResult(
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;

    public string ErrorMessage =>
        "Plant-health master-data validation failed: " +
        string.Join(" ", Errors);
}

internal static class PlantHealthMasterDataRules
{
    public static PlantHealthMasterDataValidationResult Validate(
        IReadOnlyCollection<PlantHealthLabelSeedSnapshot> actualLabels,
        RequiredPlantHealthLabels requiredLabels)
    {
        ArgumentNullException.ThrowIfNull(actualLabels);

        var errors = new List<string>();
        var activeLabels = actualLabels.Where(label => label.IsActive).ToArray();
        var activeCodes = activeLabels.Select(label => label.Code).ToHashSet(StringComparer.Ordinal);

        foreach (var code in requiredLabels.Codes.Except(activeCodes).Order(StringComparer.Ordinal))
        {
            errors.Add($"Required plant-health label '{code}' is missing or inactive.");
        }

        var duplicates = activeLabels
            .GroupBy(label => label.Code, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .OrderBy(code => code, StringComparer.Ordinal);

        foreach (var code in duplicates)
        {
            errors.Add($"Plant-health label '{code}' is duplicated.");
        }

        foreach (var label in activeLabels)
        {
            if (!label.LabelKind.HasValue || !Enum.IsDefined(label.LabelKind.Value) ||
                (PlantHealthLabelPolicy.BaselineSuspectedDiseaseCodes.Contains(label.Code) &&
                    label.LabelKind != PlantHealthLabelKind.SuspectedDisease) ||
                (PlantHealthLabelPolicy.BaselineConfusingNonDiseaseCodes.Contains(label.Code) &&
                    label.LabelKind != PlantHealthLabelKind.ConfusingNonDisease))
            {
                errors.Add($"Plant-health label '{label.Code}' has an invalid kind.");
            }

            if (string.IsNullOrWhiteSpace(label.DatasetVersion) ||
                string.IsNullOrWhiteSpace(label.AnnotationRuleVersion) ||
                string.IsNullOrWhiteSpace(label.TeamLabelLimitation))
            {
                errors.Add($"Plant-health label '{label.Code}' has invalid provenance metadata.");
            }
        }

        return new PlantHealthMasterDataValidationResult(errors);
    }
}

internal sealed class PlantHealthMasterDataValidator(
    PlantsDbContext dbContext,
    RequiredPlantHealthLabels requiredLabels)
{
    public async Task<PlantHealthMasterDataValidationResult> ValidateAsync(
        CancellationToken cancellationToken = default)
    {
        var targetLabels = await dbContext.PlantConditions
            .AsNoTracking()
            .Where(condition =>
                condition.PlantHealthLabelKind != null &&
                condition.IsActive)
            .Select(condition => new PlantHealthLabelSeedSnapshot(
                condition.Code,
                condition.PlantHealthLabelKind,
                condition.DatasetVersion,
                condition.AnnotationRuleVersion,
                condition.TeamLabelLimitation,
                condition.IsActive))
            .ToArrayAsync(cancellationToken);

        var result = PlantHealthMasterDataRules.Validate(targetLabels, requiredLabels);
        var hasUnknownHealthLevel = await dbContext.HealthLevels
            .AsNoTracking()
            .AnyAsync(level => level.Code == "UNKNOWN", cancellationToken);

        return hasUnknownHealthLevel
            ? result
            : new PlantHealthMasterDataValidationResult(
                [..result.Errors, "Required health level 'UNKNOWN' is missing."]);
    }
}
