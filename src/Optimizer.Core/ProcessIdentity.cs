using System.Collections.Concurrent;
using System.Diagnostics;
using Optimizer.Core.Models;

namespace Optimizer.Core;

public sealed class ProcessDetails
{
    public string? Path { get; init; }
    public string Description { get; init; } = "Unknown background process";
    public string? Company { get; init; }
    public string? Product { get; init; }
}

public static class ProcessIdentity
{
    private static readonly ConcurrentDictionary<string, ProcessDetails> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> KnownProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AggregatorHost.exe"] = "Windows Aggregator Host",
        ["backgroundTaskHost.exe"] = "Windows background task host",
        ["SearchHost.exe"] = "Windows Search",
        ["SearchIndexer.exe"] = "Windows Search indexer",
        ["StartMenuExperienceHost.exe"] = "Windows Start menu",
        ["ShellExperienceHost.exe"] = "Windows shell experience",
        ["RuntimeBroker.exe"] = "Windows Runtime Broker",
        ["spoolsv.exe"] = "Print Spooler",
        ["PhoneExperienceHost.exe"] = "Phone Link",
        ["YourPhone.exe"] = "Phone Link",
        ["GameBar.exe"] = "Xbox Game Bar",
        ["GameBarFTServer.exe"] = "Xbox Game Bar",
        ["WidgetService.exe"] = "Windows Widgets",
        ["Widgets.exe"] = "Windows Widgets",
        ["OneDrive.exe"] = "Microsoft OneDrive",
        ["SecurityHealthSystray.exe"] = "Windows Security tray",
        ["SecurityHealthService.exe"] = "Windows Security service",
        ["MsMpEng.exe"] = "Microsoft Defender Antivirus",
        ["NisSrv.exe"] = "Microsoft Defender network inspection",
        ["CompatTelRunner.exe"] = "Windows compatibility telemetry",
        ["MoUsoCoreWorker.exe"] = "Windows Update worker",
        ["TiWorker.exe"] = "Windows Modules Installer Worker",
        ["TrustedInstaller.exe"] = "Windows Modules Installer",
        ["dllhost.exe"] = "COM Surrogate",
        ["conhost.exe"] = "Console Window Host",
        ["sihost.exe"] = "Shell Infrastructure Host",
        ["ctfmon.exe"] = "Text input / CTF loader",
        ["audiodg.exe"] = "Windows Audio Device Graph",
        ["NVDisplay.Container.exe"] = "NVIDIA Display Container",
        ["nvcontainer.exe"] = "NVIDIA Container",
        ["NVIDIA Overlay.exe"] = "NVIDIA Overlay"
    };

    public static ProcessDetails Resolve(string? path, string name)
    {
        var key = string.IsNullOrWhiteSpace(path) ? "name:" + name : path;
        return Cache.GetOrAdd(key, _ => Read(path, name));
    }

    public static void Enrich(SuspendedProcessRecord record)
    {
        var details = Resolve(record.Path, record.Name);
        record.Path ??= details.Path;
        if (string.IsNullOrWhiteSpace(record.Description))
        {
            record.Description = details.Description;
        }

        if (string.IsNullOrWhiteSpace(record.Company))
        {
            record.Company = details.Company;
        }

        if (string.IsNullOrWhiteSpace(record.Product))
        {
            record.Product = details.Product;
        }
    }

    private static ProcessDetails Read(string? path, string name)
    {
        string? description = null;
        string? company = null;
        string? product = null;

        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                description = FirstNonEmpty(info.FileDescription, info.ProductName);
                company = FirstNonEmpty(info.CompanyName);
                product = FirstNonEmpty(info.ProductName);
            }
            catch
            {
                // Version info is optional.
            }
        }

        description ??= KnownProcesses.GetValueOrDefault(Normalize(name));
        description ??= string.IsNullOrWhiteSpace(path)
            ? "Unknown background process"
            : $"Application from {Path.GetDirectoryName(path)}";

        return new ProcessDetails
        {
            Path = path,
            Description = description,
            Company = company,
            Product = product
        };
    }

    private static string Normalize(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
}
