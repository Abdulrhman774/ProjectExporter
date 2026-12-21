using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ProjectExporter.Models;
using ProjectExporter.Services;

namespace ProjectExporter.Views;

public partial class PickFilesWindow : Window
{
    private readonly ObservableCollection<StructureTreeNode> _roots;
    private readonly Action<string>? _onExcludeFolder;
    private readonly Action<string>? _onExcludeExtension;

    public List<string> SelectedFilePaths { get; private set; } = [];

    public PickFilesWindow(
        IEnumerable<StructureTreeNode> rootNodes,
        IReadOnlyDictionary<string, List<string>>? rememberedSelections = null,
        Action<string>? onExcludeFolder = null,
        Action<string>? onExcludeExtension = null)
    {
        InitializeComponent();
        _onExcludeFolder = onExcludeFolder;
        _onExcludeExtension = onExcludeExtension;

        _roots = new ObservableCollection<StructureTreeNode>(rootNodes);

        // Restore remembered selections per root if present
        if (rememberedSelections is { Count: > 0 })
        {
            foreach (var root in _roots)
            {
                if (rememberedSelections.TryGetValue(root.FullPath, out var saved) && saved.Count > 0)
                {
                    var savedSet = new HashSet<string>(saved, StringComparer.OrdinalIgnoreCase);
                    ApplyRememberedSelection(root, savedSet);
                }
            }
        }

        FilesTreeView.ItemsSource = _roots;
        UpdateSummary();

        SourceInitialized += (_, _) => ThemeService.ApplyWindowTitleBarTheme(this);
    }

    private static void ApplyRememberedSelection(StructureTreeNode node, HashSet<string> savedPaths)
    {
        if (!node.IsDirectory)
        {
            node.IsChecked = savedPaths.Contains(node.FullPath);
            return;
        }
        foreach (var c in node.Children)
            ApplyRememberedSelection(c, savedPaths);
        node.RecalculateCheckedFromChildren();
    }

    private void NodeCheckBox_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _roots) r.IsChecked = true;
        UpdateSummary();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _roots) r.IsChecked = false;
        UpdateSummary();
    }

    private void ExpandAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _roots) SetExpandedRecursive(r, true);
    }

    private void CollapseAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _roots) SetExpandedRecursive(r, false);
    }

    private static void SetExpandedRecursive(StructureTreeNode node, bool expanded)
    {
        node.IsExpanded = expanded;
        foreach (var c in node.Children) SetExpandedRecursive(c, expanded);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim();
        foreach (var r in _roots) ApplyFilter(r, query);
    }

    private static bool ApplyFilter(StructureTreeNode node, string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            node.IsVisible = true;
            foreach (var c in node.Children) ApplyFilter(c, query);
            return true;
        }

        bool selfMatch = node.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                         node.RelativePath.Contains(query, StringComparison.OrdinalIgnoreCase);
        bool anyChildMatch = false;
        foreach (var c in node.Children)
        {
            if (ApplyFilter(c, query)) anyChildMatch = true;
        }

        node.IsVisible = selfMatch || anyChildMatch;
        if (anyChildMatch) node.IsExpanded = true;
        return node.IsVisible;
    }

    private void ExcludeFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { Tag: StructureTreeNode node } } })
        {
            string? folderName = node.IsDirectory ? node.Name : node.Parent?.Name;
            if (string.IsNullOrWhiteSpace(folderName)) return;

            _onExcludeFolder?.Invoke(folderName);
            foreach (var r in _roots) RemoveMatchingFolders(r, folderName);
            UpdateSummary();
        }
    }

    private void ExcludeExtension_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { Tag: StructureTreeNode node } } })
        {
            if (node.IsDirectory) return;
            var ext = Path.GetExtension(node.Name);
            if (string.IsNullOrWhiteSpace(ext)) return;

            _onExcludeExtension?.Invoke(ext);
            foreach (var r in _roots) RemoveMatchingExtensions(r, ext);
            UpdateSummary();
        }
    }

    private static void RemoveMatchingFolders(StructureTreeNode parent, string folderName)
    {
        for (int i = parent.Children.Count - 1; i >= 0; i--)
        {
            var c = parent.Children[i];
            if (c.IsDirectory && c.Name.Equals(folderName, StringComparison.OrdinalIgnoreCase))
                parent.Children.RemoveAt(i);
            else if (c.IsDirectory)
                RemoveMatchingFolders(c, folderName);
        }
        parent.RecalculateCheckedFromChildren();
    }

    private static void RemoveMatchingExtensions(StructureTreeNode parent, string ext)
    {
        for (int i = parent.Children.Count - 1; i >= 0; i--)
        {
            var c = parent.Children[i];
            if (!c.IsDirectory && Path.GetExtension(c.Name).Equals(ext, StringComparison.OrdinalIgnoreCase))
                parent.Children.RemoveAt(i);
            else if (c.IsDirectory)
                RemoveMatchingExtensions(c, ext);
        }
        parent.RecalculateCheckedFromChildren();
    }

    private void UpdateSummary()
    {
        int count = 0;
        long bytes = 0;
        long tokens = 0;

        void Walk(StructureTreeNode n)
        {
            if (n.IsAccessDenied || n.IsExcludedSummary) return;
            if (!n.IsDirectory)
            {
                if (n.IsChecked == true)
                {
                    count++;
                    bytes += n.SizeBytes;
                    tokens += n.EstimatedTokens;
                }
                return;
            }
            foreach (var c in n.Children) Walk(c);
        }

        foreach (var r in _roots) Walk(r);
        var loc = LocalizationService.Instance;
        var filesPlural = loc.FormatPlural("plural.files", count);
        SummaryText.Text = tokens > 0
            ? loc.Format("pick.selected_summary_tokens", filesPlural, StructureTreeNode.FormatSize(bytes), StructureTreeNode.FormatTokens(tokens))
            : loc.Format("pick.selected_summary", filesPlural, StructureTreeNode.FormatSize(bytes));
    }

    private void SendToExportFiles_Click(object sender, RoutedEventArgs e)
    {
        var selected = new List<string>();
        void Walk(StructureTreeNode n)
        {
            if (n.IsAccessDenied || n.IsExcludedSummary) return;
            if (!n.IsDirectory)
            {
                if (n.IsChecked == true && !string.IsNullOrWhiteSpace(n.FullPath))
                    selected.Add(n.FullPath);
                return;
            }
            foreach (var c in n.Children) Walk(c);
        }

        foreach (var r in _roots) Walk(r);
        SelectedFilePaths = selected;
        DialogResult = true;
    }
}
