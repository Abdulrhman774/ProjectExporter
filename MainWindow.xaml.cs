using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProjectExporter.Controls;
using ProjectExporter.Models;
using ProjectExporter.Services;
using ProjectExporter.ViewModels;
using ProjectExporter.Views;

namespace ProjectExporter;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private readonly CliArguments? _startupCli;

    public MainWindow() : this(null) { }

    public MainWindow(CliArguments? startupCli)
    {
        _startupCli = startupCli;
        InitializeComponent();
        DataContext = _vm;

        var settings = _vm.LoadSettings();
        RestoreWindowBounds(settings);

        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBarTheme(this);
        Loaded += MainWindow_Loaded;

        _vm.Logs.CollectionChanged += Logs_CollectionChanged;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_startupCli is not null &&
            (_startupCli.Paths.Count > 0 || _startupCli.AutoRun || _startupCli.Tab is not null ||
             _startupCli.PresetName is not null || _startupCli.ProfileId is not null || _startupCli.OutputPath is not null))
        {
            await _vm.ApplyCliArgumentsAsync(_startupCli);
        }
    }

    public Task HandleIncomingCliArgsAsync(CliArguments cli) => _vm.ApplyCliArgumentsAsync(cli);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+Z undoes the last Clear action when not actively editing a TextBox with its own undo buffer
        if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (Keyboard.FocusedElement is TextBox tb && tb.CanUndo)
                return;

            if (_vm.UndoClearCommand.CanExecute(null))
            {
                e.Handled = true;
                _vm.UndoClearCommand.Execute(null);
            }
        }
    }

    private void RestoreWindowBounds(AppSettings settings)
    {
        if (settings.WindowWidth >= MinWidth) Width = settings.WindowWidth;
        if (settings.WindowHeight >= MinHeight) Height = settings.WindowHeight;

        if (settings.WindowLeft.HasValue && settings.WindowTop.HasValue)
        {
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            if (settings.WindowLeft.Value >= vLeft - 50 &&
                settings.WindowLeft.Value < vRight - 100 &&
                settings.WindowTop.Value >= vTop - 20 &&
                settings.WindowTop.Value < vBottom - 100)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = settings.WindowLeft.Value;
                Top = settings.WindowTop.Value;
            }
        }

        if (settings.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void Logs_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && LogListBox.Items.Count > 0)
        {
            LogListBox.ScrollIntoView(LogListBox.Items[^1]);
        }
    }

    private void PathsList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void PathsList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] droppedPaths)
        {
            _vm.AddDroppedPaths(droppedPaths);
        }
    }

    private void ManualPathBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (_vm.AddManualPathCommand.CanExecute(null))
                _vm.AddManualPathCommand.Execute(null);
        }
    }

    private void QuickExtensionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox combo && combo.SelectedItem is ExtensionOption option)
        {
            _vm.AddQuickExtensionOption(option);
            combo.SelectedItem = null;
        }
    }

    private void TaskTemplateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox combo && combo.SelectedItem is string template)
        {
            _vm.FilesVm.TaskInstructions = template;
            combo.SelectedItem = null;
        }
    }

    private void ChipControl_ItemsCleared(object sender, ChipClearedEventArgs e)
    {
        _vm.RegisterUndoableChipClear(e.FieldName, e.PreviousItems, e.TargetCollection, e.WasResetToDefaults);
    }

    private void ExcludePreviewFolder_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewDataGrid.SelectedItem is ScannedFileItem item)
            _vm.ExcludePreviewFolder(item);
    }

    private void ExcludePreviewExtension_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewDataGrid.SelectedItem is ScannedFileItem item)
            _vm.ExcludePreviewExtension(item);
    }

    private void HistoryGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.SelectedHistoryEntry is not null)
            _vm.OpenHistoryFolder(_vm.SelectedHistoryEntry);
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PresetNameDialog(_vm.SelectedPreset?.Name, "Save Preset") { Owner = this };
        if (dialog.ShowDialog() == true)
            _vm.SavePresetWithName(dialog.PresetName);
    }

    private void AddModel_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PresetNameDialog("My Model", "Add Custom Model Profile") { Owner = this, FlowDirection = FlowDirection };
        if (dialog.ShowDialog() == true)
            _vm.AddCustomModel(dialog.PresetName);
    }

    private void RenameModel_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.FilesVm.SelectedTargetProfile is null) return;
        var dialog = new PresetNameDialog(_vm.FilesVm.SelectedTargetProfile.Name, "Rename Model Profile") { Owner = this, FlowDirection = FlowDirection };
        if (dialog.ShowDialog() == true)
            _vm.RenameSelectedModel(dialog.PresetName);
    }

    private void CalibrateProfile_Click(object sender, RoutedEventArgs e)
    {
        var profile = _vm.FilesVm.SelectedTargetProfile;
        if (profile is null) return;
        var dialog = new CalibrationWindow(
            profile,
            _vm.FilesVm.ReadingMode,
            _vm.LastCalibrationManifest,
            _vm.CreatedOutputs.ToList(),
            _vm.LastExportLines,
            _vm.LastExportChars,
            _vm.LastExportTokens,
            _vm.FilesVm.OutputDirectory)
        {
            Owner = this,
            FlowDirection = FlowDirection
        };
        if (dialog.ShowDialog() == true && dialog.AppliedRecord is not null)
            _vm.ApplyCalibrationResult(dialog.AppliedRecord, dialog.ApplySafeFactor);
    }

    private void ScrollToFilesProfile_Click(object sender, RoutedEventArgs e)
    {
        FilesProfileExpander.IsExpanded = true;
        FilesProfileExpander.BringIntoView();
    }

    private void ScrollToStructureProfile_Click(object sender, RoutedEventArgs e)
    {
        StructureProfileExpander.IsExpanded = true;
        StructureProfileExpander.BringIntoView();
    }

    private void ScrollToAllProfile_Click(object sender, RoutedEventArgs e)
    {
        ExportAllProfileExpander.IsExpanded = true;
        ExportAllProfileExpander.BringIntoView();
    }

    private void ReviewSelection_Click(object sender, RoutedEventArgs e)
    {
        _vm.SelectedTabIndex = 0;
        if (_vm.HasPreviewFiles)
            PreviewCard.BringIntoView();
        else if (_vm.ScanPreviewCommand.CanExecute(null))
            _vm.ScanPreviewCommand.Execute(null);
    }

    private async void PickFilesFromTree_Click(object sender, RoutedEventArgs e)
    {
        var roots = await _vm.ScanStructureTreeForPickerAsync();
        if (roots is null || roots.Count == 0) return;

        var picker = new PickFilesWindow(
            roots,
            _vm.StructureVm.RememberedSelectionsByRoot,
            onExcludeFolder: folder =>
            {
                if (!_vm.StructureVm.ExcludedDirectories.Any(d => d.Equals(folder, StringComparison.OrdinalIgnoreCase)))
                    _vm.StructureVm.ExcludedDirectories.Add(folder);
            },
            onExcludeExtension: ext =>
            {
                var glob = $"*{ext}";
                if (!_vm.StructureVm.ExcludedFiles.Any(f => f.Equals(glob, StringComparison.OrdinalIgnoreCase)))
                    _vm.StructureVm.ExcludedFiles.Add(glob);
            })
        {
            Owner = this,
            FlowDirection = FlowDirection
        };

        if (picker.ShowDialog() == true)
        {
            _vm.SendPickedFilesToExportFiles(picker.SelectedFilePaths);
        }
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow { Owner = this, FlowDirection = FlowDirection };
        about.ShowDialog();
    }

    private void HelpMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.ContextMenu is not null)
        {
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.IsOpen = true;
        }
    }

    private void OpenUserGuideEn_Click(object sender, RoutedEventArgs e) => OpenBundledDoc("USER_GUIDE.en.md");
    private void OpenUserGuideAr_Click(object sender, RoutedEventArgs e) => OpenBundledDoc("USER_GUIDE.ar.md");

    private void OpenBundledDoc(string fileName)
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            var candidates = new[]
            {
                System.IO.Path.Combine(baseDir, "docs", fileName),
                System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "docs", fileName),
                System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDir, "..", "docs", fileName))
            };
            var found = candidates.FirstOrDefault(System.IO.File.Exists);
            if (found is not null)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(found) { UseShellExecute = true });
            }
            else
            {
                MessageBox.Show(this,
                    $"Could not find bundled documentation file 'docs\\{fileName}'.\n\nIt is included with the installer and portable ZIP, or available at:\n{ProjectExporter.Models.Defaults.RepositoryUrl}",
                    "User Guide", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open user guide: {ex.Message}", "User Guide", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _vm.SaveSettings(bounds.Width, bounds.Height, bounds.Left, bounds.Top, WindowState == WindowState.Maximized);
        _vm.Dispose();
    }
}
