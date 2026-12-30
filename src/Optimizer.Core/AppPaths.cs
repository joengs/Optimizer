namespace Optimizer.Core;

public static class AppPaths
{
    public static string RootDirectory
    {
        get
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Optimizer");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public static string ProfilePath => Path.Combine(RootDirectory, "profile.json");
    public static string SnapshotPath => Path.Combine(RootDirectory, "boost-snapshot.json");
    public static string HistoryPath => Path.Combine(RootDirectory, "session-history.json");
    public static string BenchmarkPath => Path.Combine(RootDirectory, "benchmarks.json");
    public static string LogPath => Path.Combine(RootDirectory, "optimizer.log");
}
