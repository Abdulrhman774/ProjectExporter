namespace ProjectExporter.Services;

/// <summary>
/// Pure-C# helper for chip/list parsing (paste splitting, normalization, dedupe)
/// and undoable clear/reset operations.
/// </summary>
public static class ChipListHelper
{
    public static List<string> ParsePastedItems(string? rawText, bool normalizeAsExtension = false)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(rawText)) return results;

        var parts = rawText.Split([',', ';', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in parts)
        {
            var val = raw.Trim().Trim('"');
            if (string.IsNullOrEmpty(val)) continue;

            if (normalizeAsExtension && !val.StartsWith('.'))
                val = "." + val;

            if (seen.Add(val))
                results.Add(val);
        }

        return results;
    }

    public static int AddParsedItems(IList<string> target, string? rawText, bool normalizeAsExtension = false)
    {
        int added = 0;
        foreach (var item in ParsePastedItems(rawText, normalizeAsExtension))
        {
            if (!target.Any(x => string.Equals(x, item, StringComparison.OrdinalIgnoreCase)))
            {
                target.Add(item);
                added++;
            }
        }
        return added;
    }
}

public sealed record UndoActionEntry(string Description, Action UndoAction);

/// <summary>
/// Tracks undoable clear/reset actions for the non-blocking Undo bar and Ctrl+Z.
/// </summary>
public sealed class ClearUndoManager
{
    private readonly Stack<UndoActionEntry> _stack = new();

    public bool CanUndo => _stack.Count > 0;
    public string? LatestDescription => _stack.Count > 0 ? _stack.Peek().Description : null;

    public void Push(string description, Action undoAction)
    {
        _stack.Push(new UndoActionEntry(description, undoAction));
    }

    public bool TryUndo(out string? undoneDescription)
    {
        if (_stack.Count == 0)
        {
            undoneDescription = null;
            return false;
        }

        var entry = _stack.Pop();
        entry.UndoAction();
        undoneDescription = entry.Description;
        return true;
    }

    public void ClearHistory() => _stack.Clear();
}
