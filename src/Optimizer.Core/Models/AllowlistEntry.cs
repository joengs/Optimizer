namespace Optimizer.Core.Models;

public sealed class AllowlistEntry
{
    public string ExeName { get; set; } = "";
    public string? FullPath { get; set; }
    public string DisplayName { get; set; } = "";
    public bool? PhysicalCoresOnly { get; set; }
    public bool? OneCcdOnly { get; set; }

    public override string ToString() => string.IsNullOrWhiteSpace(DisplayName) ? ExeName : DisplayName;

    public static AllowlistEntry FromPath(string path)
    {
        var exe = Path.GetFileName(path);
        return new AllowlistEntry
        {
            ExeName = exe,
            FullPath = path,
            DisplayName = Path.GetFileNameWithoutExtension(path)
        };
    }

    public static AllowlistEntry FromProcess(string exeName, string? fullPath)
    {
        var name = exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exeName : exeName + ".exe";
        return new AllowlistEntry
        {
            ExeName = name,
            FullPath = fullPath,
            DisplayName = Path.GetFileNameWithoutExtension(name)
        };
    }
}
