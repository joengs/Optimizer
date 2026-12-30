namespace Optimizer.Setup;

internal sealed class InstallForm : Form
{
    private readonly CheckBox _startupBox;
    private readonly CheckBox _desktopBox;
    private readonly Button _installButton;
    private readonly Button _cancelButton;
    private readonly Label _status;

    public InstallForm()
    {
        Text = "O7 Optimizer Setup";
        Width = 480;
        Height = 260;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9F);

        var title = new Label
        {
            Text = "Install O7 Optimizer",
            Left = 16,
            Top = 16,
            Width = 430,
            Height = 24,
            Font = new Font("Segoe UI", 12F, FontStyle.Bold)
        };

        var path = new Label
        {
            Text = $"The app will be installed to:{Environment.NewLine}{Program.InstallDirectory}",
            Left = 16,
            Top = 48,
            Width = 430,
            Height = 40
        };

        _startupBox = new CheckBox
        {
            Text = "Start O7 Optimizer when Windows starts",
            Left = 16,
            Top = 96,
            Width = 430,
            Checked = true
        };

        _desktopBox = new CheckBox
        {
            Text = "Create a desktop shortcut",
            Left = 16,
            Top = 124,
            Width = 430,
            Checked = true
        };

        _status = new Label
        {
            Left = 16,
            Top = 154,
            Width = 430,
            Height = 20,
            ForeColor = Color.FromArgb(80, 80, 80)
        };

        _installButton = new Button
        {
            Text = "Install",
            Left = 268,
            Top = 182,
            Width = 88
        };
        _installButton.Click += (_, _) => InstallClicked();

        _cancelButton = new Button
        {
            Text = "Cancel",
            Left = 364,
            Top = 182,
            Width = 88,
            DialogResult = DialogResult.Cancel
        };

        AcceptButton = _installButton;
        CancelButton = _cancelButton;
        Controls.AddRange([title, path, _startupBox, _desktopBox, _status, _installButton, _cancelButton]);
    }

    private void InstallClicked()
    {
        _installButton.Enabled = false;
        _cancelButton.Enabled = false;
        _startupBox.Enabled = false;
        _desktopBox.Enabled = false;
        _status.Text = "Installing...";
        UseWaitCursor = true;
        Refresh();

        try
        {
            var result = Program.Install(_startupBox.Checked, _desktopBox.Checked);
            if (!string.IsNullOrWhiteSpace(result.StartupWarning))
            {
                MessageBox.Show(result.StartupWarning, "O7 Optimizer Setup", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            var launch = MessageBox.Show("O7 Optimizer is installed. Start it now?", "O7 Optimizer Setup", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (launch == DialogResult.Yes)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = Path.Combine(Program.InstallDirectory, "Optimizer.exe"),
                    WorkingDirectory = Program.InstallDirectory,
                    UseShellExecute = true
                });
            }

            Close();
        }
        catch (Exception ex)
        {
            _status.Text = string.Empty;
            MessageBox.Show(ex.Message, "O7 Optimizer Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _installButton.Enabled = true;
            _cancelButton.Enabled = true;
            _startupBox.Enabled = true;
            _desktopBox.Enabled = true;
        }
        finally
        {
            UseWaitCursor = false;
        }
    }
}
