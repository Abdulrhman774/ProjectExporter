using System.Windows;
using ProjectExporter.Services;

namespace ProjectExporter.Views;

public partial class PresetNameDialog : Window
{
    public string PresetName => NameBox.Text.Trim();

    public PresetNameDialog(string? initialName = null, string? dialogTitle = null)
    {
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(dialogTitle)) Title = dialogTitle;
        NameBox.Text = initialName ?? string.Empty;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBarTheme(this);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
