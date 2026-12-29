namespace Optimizer.Core;

public static class ProtectedProcessCatalog
{
    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle.exe", "System.exe", "Registry.exe", "Memory Compression.exe", "Secure System.exe",
        "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe",
        "lsaiso.exe", "LsaIso.exe", "svchost.exe", "fontdrvhost.exe", "dwm.exe", "explorer.exe",
        "LogonUI.exe", "WUDFHost.exe"
    };

    public static IReadOnlyCollection<string> Names => ProtectedNames;

    public static bool IsProtected(int processId, string name, string? path, int sessionId)
    {
        if (processId is 0 or 4)
        {
            return true;
        }

        var exeName = NormalizeName(name);
        if (ProtectedNames.Contains(exeName))
        {
            return true;
        }

        if (string.Equals(exeName, Path.GetFileName(Environment.ProcessPath) ?? "Optimizer.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("Optimizer.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("Optimizer.App.exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // If the image path cannot be read, leave the process running rather than guess.
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        return false;
    }

    public static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "";
        }

        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
    }
}
