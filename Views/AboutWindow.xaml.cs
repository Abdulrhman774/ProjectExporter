using System.Diagnostics;
using System.Reflection;
using System.Windows;
using ProjectExporter.Models;
using ProjectExporter.Services;

namespace ProjectExporter.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var asm = Assembly.GetExecutingAssembly();
        var infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var cleanVer = !string.IsNullOrWhiteSpace(infoVer) ? infoVer.Split('+')[0] : asm.GetName().Version?.ToString(3) ?? "1.0.0";
        VersionText.Text = LocalizationService.Instance.Format("about.version_line", cleanVer, Defaults.PublisherName);
        RepoLinkText.Text = Defaults.RepositoryUrl;
        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBarTheme(this);
    }

    private void RepoLink_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Defaults.RepositoryUrl) { UseShellExecute = true }); }
        catch { /* ignore */ }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
