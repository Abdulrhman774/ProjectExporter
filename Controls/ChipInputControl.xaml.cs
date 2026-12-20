using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ProjectExporter.Services;

namespace ProjectExporter.Controls;

public sealed class ChipClearedEventArgs(string fieldName, IReadOnlyList<string> previousItems, ObservableCollection<string> targetCollection, bool wasResetToDefaults = false) : EventArgs
{
    public string FieldName { get; } = fieldName;
    public IReadOnlyList<string> PreviousItems { get; } = previousItems;
    public ObservableCollection<string> TargetCollection { get; } = targetCollection;
    public bool WasResetToDefaults { get; } = wasResetToDefaults;
}

public partial class ChipInputControl : UserControl
{
    public event EventHandler<ChipClearedEventArgs>? ItemsCleared;

    public static readonly DependencyProperty ItemsProperty =
        DependencyProperty.Register(nameof(Items), typeof(ObservableCollection<string>), typeof(ChipInputControl), new PropertyMetadata(null));

    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.Register(nameof(Placeholder), typeof(string), typeof(ChipInputControl), new PropertyMetadata("Type or paste comma-separated items and press Enter..."));

    public static readonly DependencyProperty FieldLabelProperty =
        DependencyProperty.Register(nameof(FieldLabel), typeof(string), typeof(ChipInputControl), new PropertyMetadata("list"));

    public static readonly DependencyProperty NormalizeAsExtensionProperty =
        DependencyProperty.Register(nameof(NormalizeAsExtension), typeof(bool), typeof(ChipInputControl), new PropertyMetadata(false));

    public static readonly DependencyProperty ShowResetDefaultsButtonProperty =
        DependencyProperty.Register(nameof(ShowResetDefaultsButton), typeof(bool), typeof(ChipInputControl), new PropertyMetadata(false));

    public static readonly DependencyProperty DefaultItemsProperty =
        DependencyProperty.Register(nameof(DefaultItems), typeof(IEnumerable<string>), typeof(ChipInputControl), new PropertyMetadata(null));

    public ObservableCollection<string>? Items
    {
        get => (ObservableCollection<string>?)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string FieldLabel
    {
        get => (string)GetValue(FieldLabelProperty);
        set => SetValue(FieldLabelProperty, value);
    }

    public bool NormalizeAsExtension
    {
        get => (bool)GetValue(NormalizeAsExtensionProperty);
        set => SetValue(NormalizeAsExtensionProperty, value);
    }

    public bool ShowResetDefaultsButton
    {
        get => (bool)GetValue(ShowResetDefaultsButtonProperty);
        set => SetValue(ShowResetDefaultsButtonProperty, value);
    }

    public IEnumerable<string>? DefaultItems
    {
        get => (IEnumerable<string>?)GetValue(DefaultItemsProperty);
        set => SetValue(DefaultItemsProperty, value);
    }

    public ChipInputControl()
    {
        InitializeComponent();
        DataObject.AddPastingHandler(InputBox, OnInputBoxPaste);
    }

    private void OnInputBoxPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (Items is null) return;
        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText))
        {
            var pasted = e.DataObject.GetData(DataFormats.UnicodeText) as string;
            if (!string.IsNullOrWhiteSpace(pasted) &&
                (pasted.Contains(',') || pasted.Contains(';') || pasted.Contains('\n')))
            {
                e.CancelCommand();
                ChipListHelper.AddParsedItems(Items, pasted, NormalizeAsExtension);
            }
        }
    }

    private void CommitInput()
    {
        if (Items is null || string.IsNullOrWhiteSpace(InputBox.Text)) return;
        ChipListHelper.AddParsedItems(Items, InputBox.Text, NormalizeAsExtension);
        InputBox.Clear();
    }

    private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter || e.Key == Key.OemComma)
        {
            e.Handled = true;
            CommitInput();
            return;
        }

        // Backspace on empty input removes the last chip
        if (e.Key == Key.Back && string.IsNullOrEmpty(InputBox.Text) && Items is { Count: > 0 })
        {
            e.Handled = true;
            Items.RemoveAt(Items.Count - 1);
        }
    }

    private void InputBox_LostFocus(object sender, RoutedEventArgs e) => CommitInput();

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        CommitInput();
        InputBox.Focus();
    }

    private void RemoveChip_Click(object sender, RoutedEventArgs e)
    {
        if (Items is null) return;
        if (sender is Button { Tag: string item }) Items.Remove(item);
    }

    private void CopyChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: Border { Tag: string item } } })
        {
            try { Clipboard.SetText(item); } catch { }
        }
    }

    private void ContextRemoveChip_Click(object sender, RoutedEventArgs e)
    {
        if (Items is null) return;
        if (sender is MenuItem { Parent: ContextMenu { PlacementTarget: Border { Tag: string item } } })
        {
            Items.Remove(item);
        }
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        if (Items is null || Items.Count == 0) return;
        var snapshot = Items.ToList();
        Items.Clear();
        ItemsCleared?.Invoke(this, new ChipClearedEventArgs(FieldLabel, snapshot, Items, wasResetToDefaults: false));
    }

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (Items is null || DefaultItems is null) return;
        var snapshot = Items.ToList();
        Items.Clear();
        foreach (var d in DefaultItems)
        {
            if (!Items.Any(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase)))
                Items.Add(d);
        }
        ItemsCleared?.Invoke(this, new ChipClearedEventArgs(FieldLabel, snapshot, Items, wasResetToDefaults: true));
    }
}
