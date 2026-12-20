using System.IO;
using System.Text;

namespace ProjectExporter.Services;

/// <summary>
/// Robust text file reader:
/// - Supports long Windows paths (>260 chars via \\?\ prefix)
/// - Opens with FileShare.ReadWrite for locked files
/// - Detects UTF-8 BOM, UTF-16 LE/BE BOM, valid UTF-8, and falls back to Windows-1252
/// - Preserves exact 4096-byte binary detection (UTF-16 BOM = text, else 0x00 = binary)
/// </summary>
public static class EncodingDetector
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Windows-1252 characters for bytes 0x80..0x9F (0x00..0x7F and 0xA0..0xFF match Latin-1 / Unicode)
    private static readonly char[] Win1252HighMap =
    [
        '\u20AC', '\u0081', '\u201A', '\u0192', '\u201E', '\u2026', '\u2020', '\u2021',
        '\u02C6', '\u2030', '\u0160', '\u2039', '\u0152', '\u008D', '\u017D', '\u008F',
        '\u0090', '\u2018', '\u2019', '\u201C', '\u201D', '\u2022', '\u2013', '\u2014',
        '\u02DC', '\u2122', '\u0161', '\u203A', '\u0153', '\u009D', '\u017E', '\u0178'
    ];

    public static string ToLongPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;

        var full = Path.GetFullPath(path);
        if (full.Length < 248) return full;

        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return @"\\?\UNC\" + full[2..];
        }

        return @"\\?\" + full;
    }

    public static bool IsBinaryFile(string filePath)
    {
        using var stream = File.Open(ToLongPath(filePath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        byte[] buffer = new byte[4096];
        int bytesRead = stream.Read(buffer, 0, buffer.Length);

        if (bytesRead >= 2)
        {
            // UTF-16 BOM -> text even though it contains zero bytes
            if ((buffer[0] == 0xFF && buffer[1] == 0xFE) ||
                (buffer[0] == 0xFE && buffer[1] == 0xFF))
            {
                return false;
            }
        }

        for (int i = 0; i < bytesRead; i++)
        {
            if (buffer[i] == 0)
            {
                return true;
            }
        }

        return false;
    }

    public static (string Content, string EncodingName) ReadAllTextSmart(string filePath)
    {
        byte[] bytes;
        using (var stream = File.Open(ToLongPath(filePath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var ms = new MemoryStream())
        {
            stream.CopyTo(ms);
            bytes = ms.ToArray();
        }

        return DecodeBytes(bytes);
    }

    public static (string Content, string EncodingName) DecodeBytes(byte[] bytes)
    {
        if (bytes.Length == 0)
            return (string.Empty, "UTF-8");

        // UTF-8 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "UTF-8 BOM");
        }

        // UTF-16 LE BOM
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 LE");
        }

        // UTF-16 BE BOM
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 BE");
        }

        // Try strict UTF-8
        try
        {
            var utf8Text = StrictUtf8.GetString(bytes);
            return (utf8Text, "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            // Fall back to Windows-1252
            return (DecodeWindows1252(bytes), "Windows-1252");
        }
    }

    private static string DecodeWindows1252(byte[] bytes)
    {
        var chars = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            chars[i] = b is >= 0x80 and <= 0x9F ? Win1252HighMap[b - 0x80] : (char)b;
        }
        return new string(chars);
    }
}
