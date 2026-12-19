using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using RetroMania.Core.Themes;

namespace RetroMania.App.Views;

/// <summary>Asks for a new theme's name and what it starts from.</summary>
public partial class NewThemeWindow : Window
{
    private IReadOnlyList<Theme> _themes = [];
    private (string Name, Theme? Source)? _answer;

    public NewThemeWindow()
    {
        InitializeComponent();
        Opened += (_, _) => NameBox.Focus();
    }

    /// <summary>
    /// Shows the question. Returns the name and the theme to start from (null for a blank canvas), or null
    /// when the user cancelled.
    /// </summary>
    public static async Task<(string Name, Theme? Source)?> AskAsync(Window owner, IReadOnlyList<Theme> themes, Theme? preferred)
    {
        var window = new NewThemeWindow { _themes = themes };
        window.Sources.ItemsSource = themes.Select(t => t.Name).ToList();
        window.Sources.SelectedIndex = preferred is null ? 0 : System.Math.Max(0, themes.ToList().FindIndex(t => t.Id == preferred.Id));
        await window.ShowDialog(owner);
        return window._answer;
    }

    private void Create_Click(object? sender, RoutedEventArgs e)
    {
        var blank = FromBlank.IsChecked == true;
        var source = blank || Sources.SelectedIndex < 0 ? null : _themes[Sources.SelectedIndex];
        var name = (NameBox.Text ?? "").Trim();
        if (name.Length == 0)
            name = source is null ? "My theme" : $"My {source.Name}";
        _answer = (name, source);
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
