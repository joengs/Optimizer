using System.Text.Json;
using Optimizer.Core.Models;

namespace Optimizer.Core;

public sealed class BenchmarkStore
{
    private const int MaxComparisons = 20;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _path;

    public BenchmarkStore(string? path = null)
    {
        _path = path ?? AppPaths.BenchmarkPath;
    }

    public IReadOnlyList<BenchmarkComparison> Load()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<BenchmarkComparison>>(File.ReadAllText(_path), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public void Save(BenchmarkComparison comparison)
    {
        var items = Load().Where(item => item.Id != comparison.Id).ToList();
        items.Insert(0, comparison);
        if (items.Count > MaxComparisons)
        {
            items = items.Take(MaxComparisons).ToList();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(items, JsonOptions));
        File.Copy(temp, _path, overwrite: true);
        File.Delete(temp);
    }
}
