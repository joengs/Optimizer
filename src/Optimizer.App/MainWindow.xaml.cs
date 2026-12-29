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
    private readonly DispatcherTimer _refreshTimer;
    private readonly Forms.NotifyIcon _tray;
    private readonly System.Drawing.Icon _trayIcon;
    private bool _settingsReady;
    private bool _modeBusy;
    private bool? _shownBoosted;

    public MainWindow(OptimizationEngine engine, GameWatcher watcher, string startupMessage)
    {
        InitializeComponent();
        _engine = engine;
        _watcher = watcher;
        HeaderStatus.Text = startupMessage;

        ProtectedBox.ItemsSource = ProtectedProcessCatalog.Names.OrderBy(n => n).ToList();
        LoadProfileIntoUi();

        _engine.StateChanged += (_, _) => Dispatcher.Invoke(RefreshDashboard);
        _watcher.Changed += (_, _) => Dispatcher.Invoke(RefreshDashboard);

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _refreshTimer.Tick += (_, _) => RefreshDashboard();
        _refreshTimer.Start();

        _trayIcon = LoadTrayIcon();
        _tray = new Forms.NotifyIcon
        {
            Text = "Windows Game Optimizer",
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

        base.OnStateChanged(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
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

        base.OnClosing(e);
    }

    private void ShowDashboard_Click(object sender, RoutedEventArgs e) => ShowPage(DashboardPage);
    private void ShowAllowlist_Click(object sender, RoutedEventArgs e) => ShowPage(AllowlistPage);
    private void ShowGames_Click(object sender, RoutedEventArgs e) => ShowPage(GamesPage);
    private void ShowProcesses_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(ProcessesPage);
        RefreshProcessGrid();
    }
    private void ShowSettings_Click(object sender, RoutedEventArgs e) => ShowPage(SettingsPage);

    private void ModeToggle_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_modeBusy)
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
            }
        }
        finally
        {
            ModeToggle.IsHitTestVisible = true;
            _modeBusy = false;
        }
    }

    private void RefreshProcesses_Click(object sender, RoutedEventArgs e) => RefreshProcessGrid();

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
        _engine.SaveProfile(profile);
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
        GamesBox.ItemsSource = null;
        GamesBox.ItemsSource = profile.Games.OrderBy(a => a.DisplayName).ToList();

        _settingsReady = false;
        AutoBoostBox.IsChecked = profile.Settings.AutoBoost;
        RestoreOnExitBox.IsChecked = profile.Settings.RestoreWhenGameExits;
        PauseSearchBox.IsChecked = profile.Settings.PauseSearch;
        PauseSysMainBox.IsChecked = profile.Settings.PauseSysMain;
        _settingsReady = true;
    }

    private void RefreshDashboard()
    {
        var sample = _metrics.Sample();
        CpuValue.Text = $"{sample.CpuPercent:0}%";
        MemoryValue.Text = $"{sample.MemoryLoadPercent}%";
        ModeValue.Text = _engine.IsBoosted ? "Game Mode" : "Idle";
        SuspendedValue.Text = _engine.SuspendedIds.Count.ToString();
        ApplyModeVisual(_engine.IsBoosted);
        HeaderStatus.Text = _engine.IsBoosted
            ? $"Game Mode on{(_engine.ActiveGameName is null ? "" : " for " + _engine.ActiveGameName)}. Switch back to Idle when you are done."
            : "Ready. Add allowed apps, then switch to Game Mode.";
        SessionText.Text = _engine.IsBoosted
            ? "Background apps that are not allowlisted are suspended. Windows, audio, graphics, and your allowed apps stay running."
            : "Add the apps you want to keep, then switch to Game Mode. Everything else that is not required by Windows is suspended until Idle.";
        _tray.Text = _engine.IsBoosted ? "Optimizer: Game Mode on" : "Optimizer: idle";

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

    private void ShowPage(UIElement page)
    {
        DashboardPage.Visibility = Visibility.Collapsed;
        AllowlistPage.Visibility = Visibility.Collapsed;
        GamesPage.Visibility = Visibility.Collapsed;
        ProcessesPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
    }

    private void RestoreNow()
    {
        var result = _engine.Restore();
        HeaderStatus.Text = result.Message;
        NotesList.ItemsSource = result.Notes;
        RefreshDashboard();
        RefreshProcessGrid();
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
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2A, 0x38, 0x46));
        ModeToggle.BorderBrush = boosted
            ? (System.Windows.Media.Brush)FindResource("AccentBrush")
            : (System.Windows.Media.Brush)FindResource("LineBrush");
        ModeIdleLabel.Opacity = boosted ? 0.45 : 1;
        ModeActiveLabel.Opacity = boosted ? 1 : 0.45;
        ModeIdleLabel.Foreground = boosted
            ? (System.Windows.Media.Brush)FindResource("MutedBrush")
            : (System.Windows.Media.Brush)FindResource("TextBrush");
        ModeActiveLabel.Foreground = boosted
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x08, 0x20, 0x16))
            : (System.Windows.Media.Brush)FindResource("MutedBrush");

        SetPulse(ModePulse, boosted);
        SetPulse(DashboardPulse, boosted);
    }

    private static void SetPulse(System.Windows.Shapes.Ellipse pulse, bool boosted)
    {
        pulse.BeginAnimation(OpacityProperty, null);
        pulse.Fill = boosted
            ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3D, 0xDC, 0x97))
            : new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x93, 0xA4, 0xB5));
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

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

}
