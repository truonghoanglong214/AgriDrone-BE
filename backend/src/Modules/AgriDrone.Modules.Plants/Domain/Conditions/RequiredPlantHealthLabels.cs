using System.Collections.Frozen;

namespace AgriDrone.Modules.Plants.Domain.Conditions;

internal sealed class RequiredPlantHealthLabels(IEnumerable<string> codes)
{
    public IReadOnlySet<string> Codes { get; } = codes
        .Where(code => !string.IsNullOrWhiteSpace(code))
        .Select(code => code.Trim().ToUpperInvariant())
        .ToFrozenSet(StringComparer.Ordinal);
}
