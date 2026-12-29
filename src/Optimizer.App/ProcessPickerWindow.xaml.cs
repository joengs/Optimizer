using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Optimizer.Core;
using Optimizer.Core.Models;

namespace Optimizer.App;

public partial class ProcessPickerWindow : Window
{
    private readonly IReadOnlyList<LiveProcess> _processes;
    public AllowlistEntry? SelectedEntry { get; private set; }

    public ProcessPickerWindow(IReadOnlyList<LiveProcess> processes)
    {
        InitializeComponent();
        _processes = processes
            .Where(p => p.Id > 4)
            .Where(p => !ProtectedProcessCatalog.IsProtected(p.Id, p.Name, p.Path, p.SessionId))
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        ProcessGrid.ItemsSource = _processes;
        HintText.Text = $"{_processes.Count} processes";
    }

    private void FilterBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var filter = FilterBox.Text.Trim();
        ProcessGrid.ItemsSource = string.IsNullOrWhiteSpace(filter)
            ? _processes
            : _processes.Where(p =>
                p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                (p.Path?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Applications (*.exe)|*.exe",
            Title = "Choose an application"
        };
        if (dialog.ShowDialog(this) == true)
        {
            SelectedEntry = AllowlistEntry.FromPath(dialog.FileName);
            DialogResult = true;
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e) => AcceptSelection();

    private void ProcessGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AcceptSelection();

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void AcceptSelection()
    {
        if (ProcessGrid.SelectedItem is not LiveProcess process)
        {
            HintText.Text = "Select a process first.";
            return;
        }

        SelectedEntry = AllowlistEntry.FromProcess(process.Name, process.Path);
        DialogResult = true;
    }
}
