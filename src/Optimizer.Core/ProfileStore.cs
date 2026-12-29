using System.Text.Json;
using Optimizer.Core.Models;

namespace Optimizer.Core;

public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _path;

    public ProfileStore(string? path = null)
    {
        _path = path ?? AppPaths.ProfilePath;
    }

    public OptimizerProfile Load()
    {
        if (!File.Exists(_path))
        {
            var created = new OptimizerProfile();
            Save(created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<OptimizerProfile>(json, JsonOptions) ?? new OptimizerProfile();
        }
        catch
        {
            return new OptimizerProfile();
        }
    }

    public void Save(OptimizerProfile profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(profile, JsonOptions));
    }

    public static bool Matches(AllowlistEntry entry, string processName, string? processPath)
    {
        var exe = ProtectedProcessCatalog.NormalizeName(processName);
        if (!string.IsNullOrWhiteSpace(entry.FullPath) &&
            !string.IsNullOrWhiteSpace(processPath) &&
            entry.FullPath.Equals(processPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ProtectedProcessCatalog.NormalizeName(entry.ExeName)
            .Equals(exe, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsListed(IEnumerable<AllowlistEntry> entries, string processName, string? processPath)
        => entries.Any(entry => Matches(entry, processName, processPath));
}
