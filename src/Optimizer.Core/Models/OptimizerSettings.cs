namespace Optimizer.Core.Models;

public sealed class OptimizerSettings
{
    public bool AutoBoost { get; set; } = false;
    public bool PauseSearch { get; set; } = true;
    public bool PauseSysMain { get; set; } = true;
    public bool RestoreWhenGameExits { get; set; } = true;
    public bool PhysicalCoresOnly { get; set; }
    public bool OneCcdOnly { get; set; }
    public bool IsolateBackgroundCores { get; set; }
    public bool DisableCoreParking { get; set; }
    public bool UseHighTimerResolution { get; set; }
    public bool KeepGameInRam { get; set; }
    public bool RetrimSuspended { get; set; }
    public bool PreferHighPerformanceGpu { get; set; }
    public bool NvidiaMaxPerformance { get; set; }
    public bool DisableFullscreenOptimizations { get; set; }
    public bool StartWithWindows { get; set; }
    public bool CheckForUpdates { get; set; } = true;
}
