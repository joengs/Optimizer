namespace Optimizer.Core.Models;

public sealed class OptimizerSettings
{
    public bool AutoBoost { get; set; } = false;
    public bool PauseSearch { get; set; } = true;
    public bool PauseSysMain { get; set; } = true;
    public bool RestoreWhenGameExits { get; set; } = true;
    public bool PhysicalCoresOnly { get; set; }
    public bool OneCcdOnly { get; set; }
    public bool StartWithWindows { get; set; }
    public bool CheckForUpdates { get; set; } = true;
}
