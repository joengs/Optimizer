namespace Optimizer.Core.Models;

public sealed class GameCompanion
{
    public string ExeName { get; set; } = "";
    public string? FullPath { get; set; }
    public string DisplayName { get; set; } = "";
    public string GameName { get; set; } = "";
    public string Reason { get; set; } = "";

    public AllowlistEntry ToAllowlistEntry() => AllowlistEntry.FromProcess(ExeName, FullPath);
}
