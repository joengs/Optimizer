using Optimizer.Core;
using Optimizer.Core.Models;

namespace Optimizer.App;

public sealed class ProcessRow
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public string Description { get; init; } = "";
    public string Publisher { get; init; } = "";
    public ProcessClassification Classification { get; init; }
    public double WorkingSetMb { get; init; }
    public string Location => string.IsNullOrWhiteSpace(Path) ? "Unknown location" : Path;
    public string DisplayName => string.IsNullOrWhiteSpace(Description)
        ? $"{Name}  ({Id})"
        : $"{Name}  ({Id}) — {Description}";

    public static ProcessRow From(LiveProcess process)
    {
        var details = ProcessIdentity.Resolve(process.Path, process.Name);
        return new ProcessRow
        {
            Id = process.Id,
            Name = process.Name,
            Path = process.Path ?? details.Path,
            Description = details.Description,
            Publisher = string.IsNullOrWhiteSpace(details.Company) ? "Unknown publisher" : details.Company,
            Classification = process.Classification,
            WorkingSetMb = Math.Round(process.WorkingSetBytes / 1024d / 1024d, 1)
        };
    }
}
