namespace ProjectExporter.Models;

public enum LogLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record LogEntry(DateTime Timestamp, LogLevel Level, string Message)
{
    public string FormattedTimestamp => Timestamp.ToString("HH:mm:ss");
}

public sealed record ExportProgress(int Percent, string Status, bool IsIndeterminate = false);
