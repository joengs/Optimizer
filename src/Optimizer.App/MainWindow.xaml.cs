using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Optimizer.Core;
using Optimizer.Core.Models;
using Optimizer.Native;
using Forms = System.Windows.Forms;

namespace Optimizer.App;

public partial class MainWindow : Window
{
    private readonly OptimizationEngine _engine;
    private readonly GameWatcher _watcher;
    private readonly SystemMetricsNative _metrics = new();
    private readonly ProcessorTimesNative _processorTimes = new();
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _cpuTimer;
    private readonly byte[] _cpuUsage = new byte[64];
    private bool _cpuTracking;
    private readonly Forms.NotifyIcon _tray;
    private readonly System.Drawing.Icon _trayIcon;
    private bool _settingsReady;
    private bool _gameCpuReady;
    private bool _modeBusy;
    private bool? _shownBoosted;
    private int _shownSuspendedCount = -1;
    private bool _companionPromptOpen;
    private readonly HashSet<string> _promptedCompanions = new(StringComparer.OrdinalIgnoreCase);
    private readonly BenchmarkStore _benchmarks = new();
    private CancellationTokenSource? _benchmarkCancel;
    private bool _benchmarkBusy;

    public MainWindow(OptimizationEngine engine, GameWatcher watcher, string startupMessage)
    {
        InitializeComponent();
        _engine = engine;
        _watcher = watcher;
        HeaderStatus.Text = startupMessage;

        ProtectedBox.ItemsSource = ProtectedProcessCatalog.Names.OrderBy(n => n).ToList();
        LoadProfileIntoUi();
        Loaded += async (_, _) => await CheckForUpdatesAsync(manual: false);

        _engine.StateChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            RefreshDashboard();
            if (SuspendedPage.Visibility == Visibility.Visible)
            {
                RefreshSuspendedList();
            }
        });
        _watcher.Changed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            RefreshDashboard();
            MaybePromptGameCompanions();
        });

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refreshTimer.Tick += (_, _) =>
        {
            RefreshDashboard();
            MaybePromptGameCompanions();
            if (SuspendedPage.Visibility == Visibility.Visible)
            {
                RefreshSuspendedList();
            }
        };
        _refreshTimer.Start();

        _cpuTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _cpuTimer.Tick += (_, _) => SampleCpuChart();
        var topology = CpuTopologyNative.Read();
        CpuChart.SetProcessors(Math.Max(topology.LogicalProcessorCount, Environment.ProcessorCount), topology.Processors);

        _trayIcon = LoadTrayIcon();
        _tray = new Forms.NotifyIcon
        {
            Text = "O7 Optimizer",
            Visible = true,
            Icon = _trayIcon
        };
        _tray.DoubleClick += (_, _) => RestoreFromTray();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Switch to Idle", null, (_, _) => Dispatcher.Invoke(RestoreNow));
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(() =>
        {
            Close();
            System.Windows.Application.Current.Shutdown();
        }));
        _tray.ContextMenuStrip = menu;

        RefreshDashboard();
        RefreshProcessGrid();
        RefreshSuspendedList();
        RefreshHistory();
        RefreshBenchmarkHistory();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HotkeyNative.RegisterRestoreHotkey(handle);
            HwndSource.FromHwnd(handle)?.AddHook(WndProc);
        };
        Closed += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
            {
                HotkeyNative.UnregisterRestoreHotkey(handle);
            }

            System.Windows.Application.Current.Shutdown();
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == HotkeyNative.WmHotkey && wParam.ToInt32() == HotkeyNative.RestoreHotkeyId)
        {
            RestoreNow();
            handled = true;
        }

        return IntPtr.Zero;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            Hide();
        }

        UpdateCpuTimer();
        base.OnStateChanged(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _benchmarkCancel?.Cancel();
        _cpuTimer.Stop();
        _refreshTimer.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        if (!ReferenceEquals(_trayIcon, System.Drawing.SystemIcons.Application))
        {
            _trayIcon.Dispose();
        }
        if (_engine.IsBoosted)
        {
            _engine.Restore();
        }

        _metrics.Dispose();
        _processorTimes.Dispose();
        base.OnClosing(e);
    }

    private void ShowDashboard_Click(object sender, RoutedEventArgs e) => ShowPage(DashboardPage);
    private void ShowPerformance_Click(object sender, RoutedEventArgs e) => ShowPage(PerformancePage);
    private void ShowAllowlist_Click(object sender, RoutedEventArgs e) => ShowPage(AllowlistPage);
    private void ShowGames_Click(object sender, RoutedEventArgs e) => ShowPage(GamesPage);
    private void ShowProcesses_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(ProcessesPage);
        RefreshProcessGrid();
    }
    private void ShowSuspended_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(SuspendedPage);
        RefreshSuspendedList();
    }
    private void ShowHistory_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(HistoryPage);
        RefreshHistory();
    }
    private void ShowBenchmark_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(BenchmarkPage);
        RefreshBenchmarkHistory();
    }
    private void ShowSettings_Click(object sender, RoutedEventArgs e) => ShowPage(SettingsPage);

    private void ModeToggle_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_modeBusy || _benchmarkBusy)
        {
            return;
        }

        _modeBusy = true;
        ModeToggle.IsHitTestVisible = false;
        try
        {
            if (_engine.IsBoosted)
            {
                RestoreNow();
            }
            else
            {
                var game = _engine.FindRunningGame();
                var result = _engine.Boost(game);
                HeaderStatus.Text = result.Message;
                NotesList.ItemsSource = result.Notes;
                RefreshDashboard();
                RefreshProcessGrid();
                RefreshSuspendedList();
                RefreshHistory();
            }
        }
        finally
        {
            ModeToggle.IsHitTestVisible = true;
            _modeBusy = false;
        }
    }

    private void RefreshProcesses_Click(object sender, RoutedEventArgs e) => RefreshProcessGrid();
    private void RefreshSuspended_Click(object sender, RoutedEventArgs e) => RefreshSuspendedList();
    private void RefreshHistory_Click(object sender, RoutedEventArgs e) => RefreshHistory();

    private void HistorySessionsBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => ShowSelectedHistorySession();

    private void AddAllowlist_Click(object sender, RoutedEventArgs e)
    {
        var entry = PickEntry();
        if (entry is null) return;
        var profile = _engine.Profile;
        if (!ProfileStore.IsListed(profile.Allowlist, entry.ExeName, entry.FullPath))
        {
            profile.Allowlist.Add(entry);
            _engine.SaveProfile(profile);
            LoadProfileIntoUi();
        }
    }

    private void RemoveAllowlist_Click(object sender, RoutedEventArgs e)
    {
        if (AllowlistBox.SelectedItem is not AllowlistEntry entry) return;
        var profile = _engine.Profile;
        profile.Allowlist.RemoveAll(item => item.ExeName.Equals(entry.ExeName, StringComparison.OrdinalIgnoreCase));
        _engine.SaveProfile(profile);
        LoadProfileIntoUi();
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var entry = PickEntry();
        if (entry is null) return;
        var profile = _engine.Profile;
        if (!ProfileStore.IsListed(profile.Games, entry.ExeName, entry.FullPath))
        {
            profile.Games.Add(entry);
        }

        if (!ProfileStore.IsListed(profile.Allowlist, entry.ExeName, entry.FullPath))
        {
            profile.Allowlist.Add(entry);
        }

        _engine.SaveProfile(profile);
        LoadProfileIntoUi();
    }

    private void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        if (GamesBox.SelectedItem is not AllowlistEntry entry) return;
        var profile = _engine.Profile;
        profile.Games.RemoveAll(item => item.ExeName.Equals(entry.ExeName, StringComparison.OrdinalIgnoreCase));
        _engine.SaveProfile(profile);
        LoadProfileIntoUi();
    }

    private void SettingsChanged(object sender, RoutedEventArgs e)
    {
        if (!_settingsReady) return;
        var profile = _engine.Profile;
        profile.Settings.AutoBoost = AutoBoostBox.IsChecked == true;
        profile.Settings.RestoreWhenGameExits = RestoreOnExitBox.IsChecked == true;
        profile.Settings.PauseSearch = PauseSearchBox.IsChecked == true;
        profile.Settings.PauseSysMain = PauseSysMainBox.IsChecked == true;
        profile.Settings.PhysicalCoresOnly = PhysicalCoresBox.IsChecked == true;
        profile.Settings.OneCcdOnly = OneCcdBox.IsChecked == true;
        profile.Settings.IsolateBackgroundCores = IsolateBackgroundBox.IsChecked == true;
        profile.Settings.DisableCoreParking = DisableCoreParkingBox.IsChecked == true;
        profile.Settings.UseHighTimerResolution = HighTimerBox.IsChecked == true;
        profile.Settings.KeepGameInRam = KeepGameInRamBox.IsChecked == true;
        profile.Settings.RetrimSuspended = RetrimSuspendedBox.IsChecked == true;
        profile.Settings.PreferHighPerformanceGpu = PreferGpuBox.IsChecked == true;
        profile.Settings.NvidiaMaxPerformance = NvidiaMaxBox.IsChecked == true;
        profile.Settings.DisableFullscreenOptimizations = FullscreenOptBox.IsChecked == true;
        profile.Settings.CheckForUpdates = CheckForUpdatesBox.IsChecked == true;
        var startWithWindows = StartWithWindowsBox.IsChecked == true;
        if (profile.Settings.StartWithWindows != startWithWindows)
        {
            if (!StartupTask.TrySetEnabled(startWithWindows, out var startupError))
            {
                _settingsReady = false;
                StartWithWindowsBox.IsChecked = profile.Settings.StartWithWindows;
                _settingsReady = true;
                HeaderStatus.Text = startupError ?? "Could not update the Windows startup setting.";
                return;
            }

            profile.Settings.StartWithWindows = startWithWindows;
        }

        _engine.SaveProfile(profile);
    }

    private void GamesBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => ShowSelectedGameCpuSettings();

    private void GameCpuOverrideChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_gameCpuReady || GamesBox.SelectedItem is not AllowlistEntry selected)
        {
            return;
        }

        var profile = _engine.Profile;
        var game = profile.Games.FirstOrDefault(item => item.ExeName.Equals(selected.ExeName, StringComparison.OrdinalIgnoreCase));
        if (game is null)
        {
            return;
        }

        game.PhysicalCoresOnly = ReadOverride(GamePhysicalCoresBox);
        game.OneCcdOnly = ReadOverride(GameOneCcdBox);
        _engine.SaveProfile(profile);
        ShowSelectedGameCpuSettings();
    }

    private void ShowSelectedGameCpuSettings()
    {
        _gameCpuReady = false;
        if (GamesBox.SelectedItem is not AllowlistEntry selected)
        {
            GameCpuTitle.Text = "Game CPU settings";
            GameCpuHint.Text = "Select a game to override the general physical-cores and one-CCD settings.";
            GamePhysicalCoresBox.IsEnabled = false;
            GameOneCcdBox.IsEnabled = false;
            GamePhysicalCoresBox.SelectedIndex = 0;
            GameOneCcdBox.SelectedIndex = 0;
            _gameCpuReady = true;
            return;
        }

        var profile = _engine.Profile;
        var game = profile.Games.FirstOrDefault(item => item.ExeName.Equals(selected.ExeName, StringComparison.OrdinalIgnoreCase)) ?? selected;
        GameCpuTitle.Text = game.DisplayName;
        GameCpuHint.Text = "Use general setting follows the Settings page. On or Off overrides that choice for this game only.";
        GamePhysicalCoresBox.IsEnabled = true;
        GameOneCcdBox.IsEnabled = true;
        GamePhysicalCoresBox.SelectedIndex = OverrideIndex(game.PhysicalCoresOnly);
        GameOneCcdBox.SelectedIndex = OverrideIndex(game.OneCcdOnly);
        _gameCpuReady = true;
    }

    private static int OverrideIndex(bool? value) => value switch
    {
        true => 1,
        false => 2,
        _ => 0
    };

    private static bool? ReadOverride(System.Windows.Controls.ComboBox box)
    {
        var tag = (box.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string;
        return tag switch
        {
            "on" => true,
            "off" => false,
            _ => null
        };
    }

    private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
        => await CheckForUpdatesAsync(manual: true);

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (!manual && !_engine.Profile.Settings.CheckForUpdates)
        {
            return;
        }

        if (!manual && _engine.IsBoosted)
        {
            return;
        }

        try
        {
            HeaderStatus.Text = manual ? "Checking GitHub for updates..." : HeaderStatus.Text;
            var update = await UpdateChecker.CheckAsync();
            if (update is null)
            {
                if (manual)
                {
                    HeaderStatus.Text = $"O7 Optimizer {AppVersion.CurrentText} is up to date.";
                }

                return;
            }

            if (!IsVisible)
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }

            var dialog = new UpdateWindow(update) { Owner = this };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            if (manual)
            {
                HeaderStatus.Text = "Could not check for updates: " + ex.Message;
            }
        }
    }

    private void MaybePromptGameCompanions()
    {
        if (_companionPromptOpen)
        {
            return;
        }

        if (_engine.FindRunningGame() is null)
        {
            _promptedCompanions.Clear();
            return;
        }

        var companions = _engine.FindGameCompanions()
            .Where(companion => !_promptedCompanions.Contains(companion.ExeName))
            .ToList();
        if (companions.Count == 0)
        {
            return;
        }

        foreach (var companion in companions)
        {
            _promptedCompanions.Add(companion.ExeName);
        }

        _companionPromptOpen = true;
        try
        {
            if (!IsVisible)
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }

            var dialog = new GameCompanionWindow(companions) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                var profile = _engine.Profile;
                foreach (var companion in dialog.SelectedCompanions)
                {
                    if (!ProfileStore.IsListed(profile.Allowlist, companion.ExeName, companion.FullPath))
                    {
                        profile.Allowlist.Add(companion.ToAllowlistEntry());
                    }
                }

                _engine.SaveProfile(profile);
                LoadProfileIntoUi();
                HeaderStatus.Text = "Added the selected game processes to the allowlist.";
            }
        }
        finally
        {
            _companionPromptOpen = false;
        }
    }

    private AllowlistEntry? PickEntry()
    {
        var picker = new ProcessPickerWindow(_engine.GetLiveProcesses()) { Owner = this };
        return picker.ShowDialog() == true ? picker.SelectedEntry : null;
    }

    private void LoadProfileIntoUi()
    {
        var profile = _engine.Profile;
        AllowlistBox.ItemsSource = null;
        AllowlistBox.ItemsSource = profile.Allowlist.OrderBy(a => a.DisplayName).ToList();
        var selectedGame = (GamesBox.SelectedItem as AllowlistEntry)?.ExeName;
        var games = profile.Games.OrderBy(a => a.DisplayName).ToList();
        GamesBox.ItemsSource = null;
        GamesBox.ItemsSource = games;
        if (!string.IsNullOrWhiteSpace(selectedGame))
        {
            GamesBox.SelectedItem = games.FirstOrDefault(game => game.ExeName.Equals(selectedGame, StringComparison.OrdinalIgnoreCase));
        }

        ShowSelectedGameCpuSettings();

        _settingsReady = false;
        AutoBoostBox.IsChecked = profile.Settings.AutoBoost;
        RestoreOnExitBox.IsChecked = profile.Settings.RestoreWhenGameExits;
        PauseSearchBox.IsChecked = profile.Settings.PauseSearch;
        PauseSysMainBox.IsChecked = profile.Settings.PauseSysMain;
        PhysicalCoresBox.IsChecked = profile.Settings.PhysicalCoresOnly;
        OneCcdBox.IsChecked = profile.Settings.OneCcdOnly;
        IsolateBackgroundBox.IsChecked = profile.Settings.IsolateBackgroundCores;
        DisableCoreParkingBox.IsChecked = profile.Settings.DisableCoreParking;
        HighTimerBox.IsChecked = profile.Settings.UseHighTimerResolution;
        KeepGameInRamBox.IsChecked = profile.Settings.KeepGameInRam;
        RetrimSuspendedBox.IsChecked = profile.Settings.RetrimSuspended;
        PreferGpuBox.IsChecked = profile.Settings.PreferHighPerformanceGpu;
        NvidiaMaxBox.IsChecked = profile.Settings.NvidiaMaxPerformance;
        FullscreenOptBox.IsChecked = profile.Settings.DisableFullscreenOptimizations;
        StartWithWindowsBox.IsChecked = profile.Settings.StartWithWindows || StartupTask.IsEnabled();
        CheckForUpdatesBox.IsChecked = profile.Settings.CheckForUpdates;
        VersionLabel.Text = $"Version {AppVersion.CurrentText}";
        _settingsReady = true;
    }

    private void RefreshDashboard()
    {
        var sample = _metrics.Sample();
        CpuValue.Text = $"{sample.CpuPercent:0}%";
        var ramUsed = sample.TotalMemoryBytes - sample.AvailableMemoryBytes;
        MemoryValue.Text = $"{FormatGigabytes(ramUsed)} / {FormatGigabytes(sample.TotalMemoryBytes)} GB";
        VramValue.Text = sample.DedicatedVideoTotalBytes == 0
            ? "Unavailable"
            : $"{FormatGigabytes(sample.DedicatedVideoUsedBytes)} / {FormatGigabytes(sample.DedicatedVideoTotalBytes)} GB";
        ModeValue.Text = _engine.IsBoosted ? "Game Mode" : "Idle";
        SuspendedValue.Text = _engine.SuspendedIds.Count.ToString();
        if (_shownSuspendedCount != _engine.SuspendedIds.Count)
        {
            RefreshSuspendedList();
        }
        ApplyModeVisual(_engine.IsBoosted);
        HeaderStatus.Text = _engine.IsBoosted
            ? $"Game Mode on{(_engine.ActiveGameName is null ? "" : " for " + _engine.ActiveGameName)}. Switch back to Idle when you are done."
            : "Ready. Add allowed apps, then switch to Game Mode.";
        SessionText.Text = _engine.IsBoosted
            ? "Background apps that are not allowlisted are suspended. Windows, audio, graphics, and your allowed apps stay running."
            : "Add the apps you want to keep, then switch to Game Mode. Everything else that is not required by Windows is suspended until Idle.";
        _tray.Text = _engine.IsBoosted ? "O7 Optimizer: Game Mode on" : "O7 Optimizer: idle";

    }

    private void RefreshProcessGrid()
    {
        var rows = _engine.GetLiveProcesses().Select(ProcessRow.From).ToList();
        ProcessGrid.ItemsSource = rows;
        ProcessSummary.Text =
            $"{rows.Count} processes · {rows.Count(r => r.Classification == ProcessClassification.Protected)} protected · " +
            $"{rows.Count(r => r.Classification == ProcessClassification.Allowed)} allowed · " +
            $"{rows.Count(r => r.Classification == ProcessClassification.Game)} games · " +
            $"{rows.Count(r => r.Classification == ProcessClassification.Suspended)} suspended · " +
            $"{rows.Count(r => r.Classification == ProcessClassification.Background)} background";
    }

    private void RefreshSuspendedList()
    {
        var rows = _engine.GetSuspendedProcesses().Select(ProcessRow.From).ToList();
        SuspendedGrid.ItemsSource = rows;
        DashboardSuspendedList.ItemsSource = rows;
        DashboardSuspendedEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardSuspendedList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SuspendedSummary.Text = rows.Count == 0
            ? "No processes are suspended. Switch to Game Mode to suspend background apps."
            : $"{rows.Count} processes are suspended. They resume when you switch back to Idle.";
        _shownSuspendedCount = rows.Count;
    }

    private void RefreshHistory()
    {
        var sessions = _engine.GetSessionHistory().ToList();
        var selectedId = (HistorySessionsBox.SelectedItem as SuspendedSessionRecord)?.Id;
        HistorySessionsBox.ItemsSource = sessions;
        HistorySummary.Text = sessions.Count == 0
            ? "No Game Mode sessions have been saved yet."
            : $"{sessions.Count} saved Game Mode sessions. Select one to see the apps that were suspended.";
        if (selectedId is Guid id)
        {
            HistorySessionsBox.SelectedItem = sessions.FirstOrDefault(session => session.Id == id);
        }

        if (HistorySessionsBox.SelectedItem is null && sessions.Count > 0)
        {
            HistorySessionsBox.SelectedIndex = 0;
        }

        ShowSelectedHistorySession();
    }

    private void ShowSelectedHistorySession()
    {
        if (HistorySessionsBox.SelectedItem is not SuspendedSessionRecord session)
        {
            HistoryGrid.ItemsSource = null;
            HistorySessionTitle.Text = "Suspended apps";
            return;
        }

        HistorySessionTitle.Text = session.DisplayName;
        HistoryGrid.ItemsSource = session.Suspended;
    }

    private void ShowPage(UIElement page)
    {
        DashboardPage.Visibility = Visibility.Collapsed;
        PerformancePage.Visibility = Visibility.Collapsed;
        AllowlistPage.Visibility = Visibility.Collapsed;
        GamesPage.Visibility = Visibility.Collapsed;
        ProcessesPage.Visibility = Visibility.Collapsed;
        SuspendedPage.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        BenchmarkPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
        UpdateCpuTimer();
    }

    private void CpuTracking_Click(object sender, RoutedEventArgs e)
    {
        _cpuTracking = !_cpuTracking;
        CpuChart.SetTracking(_cpuTracking);
        CpuTrackingButton.Content = _cpuTracking ? "Stop tracking" : "Start tracking";
        PerformanceStatus.Text = _cpuTracking
            ? "Tracking each logical processor once a second. Cyan is a physical-core thread. Grey is the SMT sibling."
            : "Tracking is off. Start it to draw each logical processor once a second, like Task Manager. Cyan is a physical-core thread. Grey is the SMT sibling.";
        if (_cpuTracking)
        {
            _processorTimes.Reset();
            SampleCpuChart();
        }

        UpdateCpuTimer();
    }

    private void UpdateCpuTimer()
    {
        var shouldRun = _cpuTracking &&
                        PerformancePage.Visibility == Visibility.Visible &&
                        WindowState != WindowState.Minimized &&
                        IsVisible;
        if (shouldRun)
        {
            if (!_cpuTimer.IsEnabled)
            {
                _cpuTimer.Start();
            }
        }
        else
        {
            _cpuTimer.Stop();
        }
    }

    private void SampleCpuChart()
    {
        if (!_cpuTracking || !_processorTimes.TrySample(_cpuUsage))
        {
            return;
        }

        CpuChart.AddSample(_cpuUsage.AsSpan(0, _processorTimes.ProcessorCount));
    }

    private void RestoreNow()
    {
        if (_benchmarkBusy)
        {
            _benchmarkCancel?.Cancel();
        }

        var result = _engine.Restore();
        HeaderStatus.Text = result.Message;
        NotesList.ItemsSource = result.Notes;
        RefreshDashboard();
        RefreshProcessGrid();
        RefreshSuspendedList();
        RefreshHistory();
    }

    private void ApplyModeVisual(bool boosted)
    {
        if (_shownBoosted == boosted)
        {
            return;
        }

        _shownBoosted = boosted;
        var slide = new DoubleAnimation
        {
            To = boosted ? 110 : 0,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ModeThumbTransform.BeginAnimation(TranslateTransform.XProperty, slide);

        ModeThumb.Background = boosted
            ? (System.Windows.Media.Brush)FindResource("AccentBrush")
            : (System.Windows.Media.Brush)FindResource("IdleThumbBrush");
        ModeToggle.BorderBrush = boosted
            ? (System.Windows.Media.Brush)FindResource("AccentBrush")
            : (System.Windows.Media.Brush)FindResource("LineBrush");
        ModeIdleLabel.Opacity = boosted ? 0.45 : 1;
        ModeActiveLabel.Opacity = boosted ? 1 : 0.45;
        ModeIdleLabel.Foreground = boosted
            ? (System.Windows.Media.Brush)FindResource("MutedBrush")
            : (System.Windows.Media.Brush)FindResource("TextBrush");
        ModeActiveLabel.Foreground = boosted
            ? (System.Windows.Media.Brush)FindResource("TextBrush")
            : (System.Windows.Media.Brush)FindResource("MutedBrush");

        SetPulse(ModePulse, boosted);
        SetPulse(DashboardPulse, boosted);
    }

    private static void SetPulse(System.Windows.Shapes.Ellipse pulse, bool boosted)
    {
        pulse.BeginAnimation(OpacityProperty, null);
        pulse.Fill = boosted
            ? (System.Windows.Media.Brush)pulse.FindResource("AccentBrush")
            : (System.Windows.Media.Brush)pulse.FindResource("MutedBrush");
        pulse.Opacity = 1;
        if (!boosted)
        {
            return;
        }

        pulse.BeginAnimation(OpacityProperty, new DoubleAnimation
        {
            From = 1,
            To = 0.25,
            Duration = TimeSpan.FromMilliseconds(700),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        });
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/o7.ico", UriKind.Absolute));
        if (info?.Stream is null)
        {
            return System.Drawing.SystemIcons.Application;
        }

        using var bytes = new System.IO.MemoryStream();
        info.Stream.CopyTo(bytes);
        bytes.Position = 0;
        using var icon = new System.Drawing.Icon(bytes);
        return (System.Drawing.Icon)icon.Clone();
    }

    private static string FormatGigabytes(ulong bytes) => $"{bytes / (1024d * 1024 * 1024):0.0}";

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        UpdateCpuTimer();
    }

    private async void StartBenchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_benchmarkBusy)
        {
            return;
        }

        var game = _engine.FindRunningGame();
        if (game is null)
        {
            BenchmarkStatus.Text = "Start a listed game before running the benchmark.";
            return;
        }

        if (!_engine.GameHasVisibleWindow(game))
        {
            BenchmarkStatus.Text = "Wait until the game window is open, then start the benchmark.";
            return;
        }

        _benchmarkBusy = true;
        _benchmarkCancel = new CancellationTokenSource();
        StartBenchmarkButton.IsEnabled = false;
        CancelBenchmarkButton.IsEnabled = true;
        StayInGameModeBox.IsEnabled = false;
        ModeToggle.IsHitTestVisible = false;
        BenchmarkNotes.Text = "";
        try
        {
            var runner = new BenchmarkRunner(_engine, _benchmarks);
            var progress = new Progress<BenchmarkProgress>(update =>
            {
                BenchmarkStatus.Text = update.SecondsRemaining > 0
                    ? $"{update.Phase}: {update.SecondsRemaining}s remaining"
                    : update.Phase;
                BenchmarkDetail.Text = update.Detail;
                HeaderStatus.Text = BenchmarkStatus.Text;
            });
            var stayInGameMode = StayInGameModeBox.IsChecked == true;
            var comparison = await runner.RunAsync(stayInGameMode, progress, _benchmarkCancel.Token);
            ShowBenchmarkComparison(comparison);
            RefreshBenchmarkHistory(comparison.Id);
            RefreshDashboard();
            RefreshSuspendedList();
            RefreshHistory();
        }
        catch (OperationCanceledException)
        {
            BenchmarkStatus.Text = "Benchmark cancelled.";
            BenchmarkDetail.Text = "The unfinished run was not saved.";
        }
        catch (Exception ex)
        {
            BenchmarkStatus.Text = "Benchmark stopped.";
            BenchmarkDetail.Text = ex.Message;
        }
        finally
        {
            _benchmarkCancel.Dispose();
            _benchmarkCancel = null;
            _benchmarkBusy = false;
            StartBenchmarkButton.IsEnabled = true;
            CancelBenchmarkButton.IsEnabled = false;
            StayInGameModeBox.IsEnabled = true;
            ModeToggle.IsHitTestVisible = true;
            RefreshDashboard();
        }
    }

    private void CancelBenchmark_Click(object sender, RoutedEventArgs e) => _benchmarkCancel?.Cancel();

    private void BenchmarkHistoryBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (BenchmarkHistoryBox.SelectedItem is BenchmarkComparison comparison)
        {
            ShowBenchmarkComparison(comparison);
        }
    }

    private void RefreshBenchmarkHistory(Guid? selectedId = null)
    {
        var items = _benchmarks.Load();
        BenchmarkHistoryBox.ItemsSource = items;
        if (items.Count == 0)
        {
            BenchmarkGrid.ItemsSource = null;
            BenchmarkNotes.Text = "";
            BenchmarkResultTitle.Text = "Off vs On";
            return;
        }

        var selected = selectedId is Guid id
            ? items.FirstOrDefault(item => item.Id == id) ?? items[0]
            : items[0];
        BenchmarkHistoryBox.SelectedItem = selected;
        ShowBenchmarkComparison(selected);
    }

    private void ShowBenchmarkComparison(BenchmarkComparison comparison)
    {
        BenchmarkResultTitle.Text = comparison.DisplayName;
        BenchmarkNotes.Text = comparison.Notes ?? "Stay in the same scene for a fair comparison. Results stay on this PC.";
        BenchmarkGrid.ItemsSource = new[]
        {
            FpsRow("Average FPS", comparison.Off.FpsAvailable, comparison.On.FpsAvailable, comparison.Off.AverageFps, comparison.On.AverageFps, higherIsBetter: true),
            FpsRow("1% low FPS", comparison.Off.FpsAvailable, comparison.On.FpsAvailable, comparison.Off.Low1PercentFps, comparison.On.Low1PercentFps, higherIsBetter: true),
            FpsRow("0.1% low FPS", comparison.Off.FpsAvailable, comparison.On.FpsAvailable, comparison.Off.Low01PercentFps, comparison.On.Low01PercentFps, higherIsBetter: true),
            FpsRow("Average frame time", comparison.Off.FpsAvailable, comparison.On.FpsAvailable, comparison.Off.AverageFrameTimeMs, comparison.On.AverageFrameTimeMs, higherIsBetter: false, " ms"),
            StutterRow(comparison),
            NumberRow("CPU percent", comparison.Off.AverageCpuPercent, comparison.On.AverageCpuPercent, "%", higherIsBetter: false),
            NumberRow("Available RAM", comparison.Off.AverageAvailableRamMb, comparison.On.AverageAvailableRamMb, " MB", higherIsBetter: true),
            NumberRow("Dedicated VRAM used", comparison.Off.AverageVramUsedMb, comparison.On.AverageVramUsedMb, " MB", higherIsBetter: false)
        };
    }

    private static BenchmarkKpiRow FpsRow(string name, bool offAvailable, bool onAvailable, double off, double on, bool higherIsBetter, string suffix = "")
    {
        if (!offAvailable || !onAvailable)
        {
            return new BenchmarkKpiRow
            {
                Name = name,
                Off = offAvailable ? FormatNumber(off, suffix) : "Unavailable",
                On = onAvailable ? FormatNumber(on, suffix) : "Unavailable",
                Change = "Unavailable"
            };
        }

        return NumberRow(name, off, on, suffix, higherIsBetter);
    }

    private static BenchmarkKpiRow StutterRow(BenchmarkComparison comparison)
    {
        if (!comparison.Off.FpsAvailable || !comparison.On.FpsAvailable)
        {
            return new BenchmarkKpiRow
            {
                Name = "Stutter count",
                Off = comparison.Off.FpsAvailable ? comparison.Off.StutterCount.ToString() : "Unavailable",
                On = comparison.On.FpsAvailable ? comparison.On.StutterCount.ToString() : "Unavailable",
                Change = "Unavailable"
            };
        }

        return NumberRow("Stutter count", comparison.Off.StutterCount, comparison.On.StutterCount, "", higherIsBetter: false);
    }

    private static BenchmarkKpiRow NumberRow(string name, double off, double on, string suffix, bool higherIsBetter)
    {
        var delta = on - off;
        var better = higherIsBetter ? delta > 0.05 : delta < -0.05;
        var worse = higherIsBetter ? delta < -0.05 : delta > 0.05;
        var change = Math.Abs(delta) < 0.05 ? "No change" : $"{(delta > 0 ? "+" : "")}{FormatNumber(delta, suffix)}";
        if (better)
        {
            change += " better";
        }
        else if (worse)
        {
            change += " worse";
        }

        return new BenchmarkKpiRow
        {
            Name = name,
            Off = FormatNumber(off, suffix),
            On = FormatNumber(on, suffix),
            Change = change
        };
    }

    private static string FormatNumber(double value, string suffix) =>
        suffix == " ms" || suffix == "%" || suffix == " MB"
            ? $"{value:0.0}{suffix}"
            : $"{value:0.00}{suffix}";

    private sealed class BenchmarkKpiRow
    {
        public string Name { get; init; } = "";
        public string Off { get; init; } = "";
        public string On { get; init; } = "";
        public string Change { get; init; } = "";
    }

}
