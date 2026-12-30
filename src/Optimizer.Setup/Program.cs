using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Optimizer.Core;

namespace Optimizer.Setup;

internal static class Program
{
    private const string TaskName = "O7OptimizerStartup";
    private const string RestoreTaskName = "WindowsGameOptimizerRestore";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\O7Optimizer";
    private const string SetupFileName = "O7OptimizerSetup.exe";

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Directory.SetCurrentDirectory(Environment.SystemDirectory);
        if (args.Any(arg => arg.Equals("/uninstall", StringComparison.OrdinalIgnoreCase) ||
                            arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            var quiet = args.Any(arg => arg.Equals("/quiet", StringComparison.OrdinalIgnoreCase) ||
                                        arg.Equals("/S", StringComparison.OrdinalIgnoreCase));
            try
            {
                if (TryRelaunchUninstallFromTemp(quiet, args))
                {
                    return;
                }

                Uninstall(quiet);
            }
            catch (Exception ex)
            {
                if (!quiet)
                {
                    MessageBox.Show(ex.Message, "O7 Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }

                Environment.ExitCode = 1;
            }

            return;
        }

        if (args.Any(arg => arg.Equals("/update", StringComparison.OrdinalIgnoreCase) ||
                            arg.Equals("--update", StringComparison.OrdinalIgnoreCase)))
        {
            ApplyUpdate();
            return;
        }

        Application.Run(new InstallForm());
    }

    internal static string InstallDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "O7 Optimizer");

    private static void ApplyUpdate()
    {
        try
        {
            var startWithWindows = ReadStartWithWindowsSetting();
            var desktopShortcut = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "O7 Optimizer.lnk"));
            var updateResult = Install(startWithWindows, desktopShortcut, launchAfterInstall: true, showUi: false);
            if (!string.IsNullOrWhiteSpace(updateResult.StartupWarning))
            {
                MessageBox.Show(updateResult.StartupWarning, "O7 Optimizer Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "O7 Optimizer Update", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static InstallResult Install(bool startWithWindows, bool desktopShortcut, bool launchAfterInstall = false, bool showUi = true)
    {
        var payload = ExtractPayload();
        try
        {
            CloseRunningOptimizer();
            Directory.CreateDirectory(InstallDirectory);
            CopyDirectory(payload, InstallDirectory);
            WriteEmbeddedFile("Uninstall-O7Optimizer.ps1", Path.Combine(InstallDirectory, "Uninstall-O7Optimizer.ps1"));
            CopySetupForUninstall();

            var exe = Path.Combine(InstallDirectory, "Optimizer.exe");
            if (!File.Exists(exe))
            {
                throw new InvalidOperationException("Optimizer.exe was missing from the installer payload.");
            }

            CreateShortcut(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs", "O7 Optimizer.lnk"),
                exe,
                InstallDirectory);

            var desktopLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "O7 Optimizer.lnk");
            if (desktopShortcut)
            {
                CreateShortcut(desktopLink, exe, InstallDirectory);
            }
            else if (File.Exists(desktopLink))
            {
                File.Delete(desktopLink);
            }

            WriteStartWithWindowsSetting(startWithWindows);
            WriteUninstallEntry(exe);
            var startupWarning = SetStartupTask(startWithWindows, exe);

            if (launchAfterInstall)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    WorkingDirectory = InstallDirectory,
                    UseShellExecute = true
                });
            }
            else if (!showUi)
            {
                MessageBox.Show("O7 Optimizer was updated.", "O7 Optimizer Update");
            }

            return new InstallResult(startupWarning);
        }
        finally
        {
            TryDeleteDirectory(payload);
        }
    }

    private static bool ReadStartWithWindowsSetting()
    {
        try
        {
            var profilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Optimizer", "profile.json");
            if (!File.Exists(profilePath))
            {
                return false;
            }

            var root = JsonNode.Parse(File.ReadAllText(profilePath));
            return root?["settings"]?["startWithWindows"]?.GetValue<bool>() == true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryRelaunchUninstallFromTemp(bool quiet, string[] args)
    {
        if (args.Any(arg => arg.Equals("/fromtemp", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var current = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(current) ||
            !current.StartsWith(InstallDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "O7OptimizerUninstall-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var tempExe = Path.Combine(tempDir, SetupFileName);
        File.Copy(current, tempExe, overwrite: true);
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = tempExe,
            Arguments = quiet
                ? $"/uninstall /fromtemp /quiet /waitpid {Environment.ProcessId}"
                : $"/uninstall /fromtemp /waitpid {Environment.ProcessId}",
            UseShellExecute = false
        });
        process?.WaitForExit();
        Environment.ExitCode = process?.ExitCode ?? 1;
        return true;
    }

    private static void Uninstall(bool quiet)
    {
        if (!quiet)
        {
            var confirm = MessageBox.Show("Uninstall O7 Optimizer?", "O7 Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes)
            {
                return;
            }
        }

        try
        {
            CloseRunningOptimizer();
            ScheduledTaskService.Delete(TaskName);
            ScheduledTaskService.Delete(RestoreTaskName);
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs", "O7 Optimizer.lnk"));
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "O7 Optimizer.lnk"));
            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
            }
            catch
            {
                // The uninstall entry may already be gone.
            }

            DeleteInstallDirectory();
            if (Directory.Exists(InstallDirectory))
            {
                ScheduleLeftoverCleanup();
            }

            if (!quiet)
            {
                MessageBox.Show("O7 Optimizer was uninstalled. Your allowlist and settings in AppData were left in place.", "O7 Optimizer");
            }
        }
        catch (Exception ex)
        {
            if (!quiet)
            {
                MessageBox.Show(ex.Message, "O7 Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            Environment.ExitCode = 1;
        }
    }

    private static string ExtractPayload()
    {
        using var stream = OpenEmbedded("payload.zip")
            ?? throw new InvalidOperationException("This setup file does not contain the O7 Optimizer payload. Rebuild it with installer\\build-installer.ps1.");
        var payload = Path.Combine(Path.GetTempPath(), "O7OptimizerPayload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(payload);
        var zipPath = Path.Combine(payload, "payload.zip");
        using (var file = File.Create(zipPath))
        {
            stream.CopyTo(file);
        }

        ZipFile.ExtractToDirectory(zipPath, payload, overwriteFiles: true);
        File.Delete(zipPath);
        return payload;
    }

    private static void WriteEmbeddedFile(string name, string destination)
    {
        using var stream = OpenEmbedded(name)
            ?? throw new InvalidOperationException($"The installer is missing {name}.");
        using var file = File.Create(destination);
        stream.CopyTo(file);
    }

    private static Stream? OpenEmbedded(string name)
    {
        var assembly = Assembly.GetExecutingAssembly();
        return assembly.GetManifestResourceStream(name)
            ?? assembly.GetManifestResourceNames()
                .Where(resource => resource.EndsWith(name, StringComparison.OrdinalIgnoreCase))
                .Select(assembly.GetManifestResourceStream)
                .FirstOrDefault(stream => stream is not null);
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static void CreateShortcut(string shortcutPath, string exe, string workingDirectory)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host is required to create shortcuts.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        var shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = exe;
        shortcut.WorkingDirectory = workingDirectory;
        shortcut.IconLocation = exe;
        shortcut.Save();
    }

    private static void WriteStartWithWindowsSetting(bool startWithWindows)
    {
        var profileDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Optimizer");
        var profilePath = Path.Combine(profileDir, "profile.json");
        Directory.CreateDirectory(profileDir);

        JsonNode root;
        if (File.Exists(profilePath))
        {
            root = JsonNode.Parse(File.ReadAllText(profilePath)) ?? new JsonObject();
        }
        else
        {
            root = new JsonObject
            {
                ["allowlist"] = new JsonArray(),
                ["games"] = new JsonArray(),
                ["settings"] = new JsonObject()
            };
        }

        if (root["settings"] is not JsonObject settings)
        {
            settings = new JsonObject();
            root["settings"] = settings;
        }

        settings["startWithWindows"] = startWithWindows;
        File.WriteAllText(profilePath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string? SetStartupTask(bool enabled, string exe)
    {
        try
        {
            if (enabled)
            {
                ScheduledTaskService.RegisterLogonTask(
                    TaskName,
                    exe,
                    "--startup",
                    "Starts O7 Optimizer when you sign in to Windows.");
                if (!ScheduledTaskService.Exists(TaskName))
                {
                    return "O7 Optimizer is installed, but Windows blocked the start-with-Windows task. You can turn that option on later in Settings.";
                }
            }
            else
            {
                ScheduledTaskService.Delete(TaskName);
            }

            return null;
        }
        catch (Exception ex)
        {
            return enabled
                ? $"O7 Optimizer is installed, but start with Windows could not be enabled. {ex.Message}"
                : null;
        }
    }

    private static void WriteUninstallEntry(string exe)
    {
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey)
            ?? throw new InvalidOperationException("Could not register O7 Optimizer with Windows uninstall.");
        key.SetValue("DisplayName", "O7 Optimizer");
        key.SetValue("DisplayVersion", typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.3.0");
        key.SetValue("Publisher", "O7 Optimizer");
        key.SetValue("DisplayIcon", exe);
        key.SetValue("InstallLocation", InstallDirectory);
        var setup = Path.Combine(InstallDirectory, SetupFileName);
        key.SetValue("UninstallString", $"\"{setup}\" /uninstall");
        key.SetValue("QuietUninstallString", $"\"{setup}\" /uninstall /quiet");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void CopySetupForUninstall()
    {
        var source = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
        {
            throw new InvalidOperationException("The setup file could not be copied for uninstall.");
        }

        var destination = Path.Combine(InstallDirectory, SetupFileName);
        if (!source.Equals(destination, StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(source, destination, overwrite: true);
        }
    }

    private static void DeleteInstallDirectory()
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            CloseRunningOptimizer();
            TryDeleteDirectory(InstallDirectory);
            if (!Directory.Exists(InstallDirectory))
            {
                return;
            }

            Thread.Sleep(500);
        }

        // The Settings uninstaller stays locked until this process exits, so leftover files are removed afterwards.
    }

    private static void ScheduleLeftoverCleanup()
    {
        var installDir = InstallDirectory.Replace("'", "''");
        var waitPid = TryGetWaitPid();
        var waitCommand = waitPid is int pid
            ? $"while (Get-Process -Id {pid} -ErrorAction SilentlyContinue) {{ Start-Sleep -Milliseconds 200 }}; "
            : "Start-Sleep -Seconds 2; ";
        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            Arguments = $"-NoProfile -WindowStyle Hidden -Command \"{waitCommand}Remove-Item -LiteralPath '{installDir}' -Recurse -Force -ErrorAction SilentlyContinue\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static int? TryGetWaitPid()
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("/waitpid", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], out var pid))
            {
                return pid;
            }
        }

        return null;
    }

    private static void CloseRunningOptimizer()
    {
        foreach (var process in Process.GetProcessesByName("Optimizer"))
        {
            try
            {
                process.CloseMainWindow();
                if (!process.WaitForExit(4000))
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(4000);
                }
            }
            catch
            {
                // A leftover process should not block the rest of setup if Windows already closed it.
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Shortcuts can be recreated later.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Temp payload cleanup is best-effort.
        }
    }

    internal readonly record struct InstallResult(string? StartupWarning);
}
