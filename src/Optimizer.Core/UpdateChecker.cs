using System.Net.Http.Headers;
using System.Text.Json;

namespace Optimizer.Core;

public sealed class UpdateInfo
{
    public required Version Version { get; init; }
    public required string TagName { get; init; }
    public required string ReleaseName { get; init; }
    public required string Notes { get; init; }
    public required string DownloadUrl { get; init; }
    public required string FileName { get; init; }
}

public static class UpdateChecker
{
    private static readonly HttpClient Http = CreateClient();

    public static async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var response = await Http.GetAsync(AppVersion.LatestReleaseApiUrl, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        var tag = root.GetProperty("tag_name").GetString();
        if (!AppVersion.TryParse(tag, out var version) || !AppVersion.IsNewer(version, AppVersion.Current))
        {
            return null;
        }

        var downloadUrl = "";
        var fileName = "O7OptimizerSetup.exe";
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name.Equals("O7OptimizerSetup.exe", StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = asset.GetProperty("browser_download_url").GetString() ?? "";
                    fileName = name;
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            throw new InvalidOperationException("The latest GitHub release does not include O7OptimizerSetup.exe.");
        }

        return new UpdateInfo
        {
            Version = version,
            TagName = tag ?? version.ToString(3),
            ReleaseName = root.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? tag ?? "" : tag ?? "",
            Notes = root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "",
            DownloadUrl = downloadUrl,
            FileName = fileName
        };
    }

    public static async Task<string> DownloadAsync(UpdateInfo update, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "O7OptimizerUpdate");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, update.FileName);

        using var response = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? -1;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var output = File.Create(path);
        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            readTotal += read;
            if (total > 0)
            {
                progress?.Report(readTotal / (double)total);
            }
        }

        progress?.Report(1);
        return path;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("O7Optimizer", AppVersion.CurrentText));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
