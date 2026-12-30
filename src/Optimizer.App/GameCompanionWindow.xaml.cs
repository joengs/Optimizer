using System.Windows;
using Optimizer.Core.Models;

namespace Optimizer.App;

public partial class GameCompanionWindow : Window
{
    public IReadOnlyList<GameCompanion> SelectedCompanions { get; private set; } = [];

    public GameCompanionWindow(IReadOnlyList<GameCompanion> companions)
    {
        InitializeComponent();
        CompanionList.ItemsSource = companions;
        Loaded += (_, _) => CompanionList.SelectAll();
        var gameName = companions.Select(companion => companion.GameName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                       ?? "the listed game";
        TitleText.Text = $"{gameName} started {companions.Count} process{(companions.Count == 1 ? "" : "es")} that are not on the allowlist.";
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        SelectedCompanions = CompanionList.SelectedItems.OfType<GameCompanion>().ToList();
        if (SelectedCompanions.Count == 0)
        {
            return;
        }

        DialogResult = true;
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
