using System.Diagnostics;
using System.Windows;
using Optimizer.Core;

namespace Optimizer.App;

public partial class UpdateWindow : Window
{
    private readonly UpdateInfo _update;
    private bool _updating;

    public UpdateWindow(UpdateInfo update)
    {
        InitializeComponent();
        _update = update;
        TitleText.Text = "A new version of O7 Optimizer is available.";
        VersionText.Text = $"Installed: {AppVersion.CurrentText}    Latest: {update.Version.ToString(3)}";
        NotesBox.Text = string.IsNullOrWhiteSpace(update.Notes)
            ? "The latest installer will be downloaded from GitHub and installed automatically."
            : update.Notes.Trim();
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        UpdateButton.IsEnabled = false;
        DownloadBar.Visibility = Visibility.Visible;
        StatusText.Text = "Downloading update...";

        try
        {
            var progress = new Progress<double>(value => DownloadBar.Value = value);
            var setupPath = await UpdateChecker.DownloadAsync(_update, progress);
            StatusText.Text = "Installing update...";
            Process.Start(new ProcessStartInfo
            {
                FileName = setupPath,
                Arguments = "/update",
                UseShellExecute = true
            });
            DialogResult = true;
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _updating = false;
            UpdateButton.IsEnabled = true;
            StatusText.Text = ex.Message;
        }
    }

    private void Later_Click(object sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        DialogResult = false;
    }
}
