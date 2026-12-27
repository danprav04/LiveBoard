using System.Text;

namespace LiveBoard.Services;

/// <summary>
/// Formats filesystem paths and display names with Unicode directional marks (LRM/RLM)
/// so WPF keeps LTR hierarchy order and preserves RTL punctuation and bracket pairing.
/// Purely LTR strings are returned unchanged.
/// </summary>
public static class BidiText
{
    public const char LeftToRightMark = '\u200E';
    public const char RightToLeftMark = '\u200F';

    private static readonly char[] PathSeparators = { '\\', '/' };

    /// <summary>
    /// Formats a filesystem path (absolute, UNC, or relative) so segments stay in strict
    /// left-to-right hierarchy order while each RTL segment preserves its internal order and brackets.
    /// </summary>
    public static string FormatPath(string? path, bool lastSegmentIsFileName = false)
    {
        if (string.IsNullOrEmpty(path) || !ContainsRtl(path))
        {
            return path ?? string.Empty;
        }

        var sb = new StringBuilder(path.Length + 24);
        sb.Append(LeftToRightMark);

        int start = 0;
        while (start < path.Length)
        {
            int sepIdx = path.IndexOfAny(PathSeparators, start);
            int end = sepIdx < 0 ? path.Length : sepIdx;
            bool isLast = sepIdx < 0;

            if (end > start)
            {
                string segment = path[start..end];
                sb.Append(isLast && lastSegmentIsFileName
                    ? FormatFileNameCore(segment)
                    : FormatSegmentCore(segment));
            }

            if (sepIdx >= 0)
            {
                AppendMarkIfMissing(sb, LeftToRightMark);
                sb.Append(path[sepIdx]);
                sb.Append(LeftToRightMark);
                start = sepIdx + 1;
            }
            else
            {
                break;
            }
        }

        AppendMarkIfMissing(sb, LeftToRightMark);
        return sb.ToString();
    }

    /// <summary>
    /// Formats a standalone folder or display name so RTL brackets/punctuation stay paired
    /// and adjacent LTR text (e.g., tooltips, window titles) does not reorder across it.
    /// </summary>
    public static string FormatSegment(string? text)
    {
        if (string.IsNullOrEmpty(text) || !ContainsRtl(text))
        {
            return text ?? string.Empty;
        }

        return FormatSegmentCore(text);
    }

    /// <summary>
    /// Formats a filename so an RTL stem preserves its brackets while keeping the file extension on the right.
    /// </summary>
    public static string FormatFileName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName) || !ContainsRtl(fileName))
        {
            return fileName ?? string.Empty;
        }

        return FormatFileNameCore(fileName);
    }

    private static string FormatSegmentCore(string segment)
    {
        bool rtlStart = StartsWithRtl(segment);
        bool rtlEnd = EndsWithRtl(segment);

        // Also close RTL bracket context before an ASCII dot-suffix (e.g., "מד״ר מ (104136).v2")
        // so WPF does not split the trailing parenthesis out to the LTR level.
        int dot = segment.LastIndexOf('.');
        if (dot > 0 && dot < segment.Length - 1)
        {
            string prefix = segment[..dot];
            string suffix = segment[dot..];
            if (EndsWithRtl(prefix) && !ContainsRtl(suffix))
            {
                return FormatSegmentCore(prefix) + suffix + LeftToRightMark;
            }
        }

        var sb = new StringBuilder(segment.Length + 3);
        if (rtlStart)
        {
            sb.Append(RightToLeftMark);
        }

        sb.Append(segment);

        if (rtlEnd)
        {
            AppendMarkIfMissing(sb, RightToLeftMark);
        }

        AppendMarkIfMissing(sb, LeftToRightMark);
        return sb.ToString();
    }

    private static string FormatFileNameCore(string fileName)
    {
        int dot = fileName.LastIndexOf('.');
        if (dot > 0 && dot < fileName.Length - 1)
        {
            string stem = fileName[..dot];
            string ext = fileName[dot..];
            if (ContainsRtl(stem) && !ContainsRtl(ext))
            {
                return FormatSegmentCore(stem) + ext + LeftToRightMark;
            }
        }

        return FormatSegmentCore(fileName);
    }

    private static void AppendMarkIfMissing(StringBuilder sb, char mark)
    {
        if (sb.Length == 0 || sb[^1] != mark)
        {
            sb.Append(mark);
        }
    }

    private static bool ContainsRtl(string text)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (IsStrongRtl(rune))
            {
                return true;
            }
        }

        return false;
    }

    private static bool StartsWithRtl(string text)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (IsStrongRtl(rune))
            {
                return true;
            }

            // Keep leading ASCII digits (e.g., "01 - גיליון") and strong LTR text left-to-right.
            if (IsStrongLtr(rune) || (rune.Value >= '0' && rune.Value <= '9'))
            {
                return false;
            }
        }

        return false;
    }

    private static bool EndsWithRtl(string text)
    {
        bool seenStrongRtl = false;
        bool lastStrongIsRtl = false;

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (IsStrongRtl(rune))
            {
                seenStrongRtl = true;
                lastStrongIsRtl = true;
            }
            else if (IsStrongLtr(rune))
            {
                lastStrongIsRtl = false;
            }
        }

        return seenStrongRtl && lastStrongIsRtl;
    }

    private static bool IsStrongRtl(Rune rune)
    {
        int cp = rune.Value;
        return (cp >= 0x0590 && cp <= 0x05FF)   // Hebrew
            || (cp >= 0x0600 && cp <= 0x06FF)   // Arabic
            || (cp >= 0x0700 && cp <= 0x074F)   // Syriac
            || (cp >= 0x0750 && cp <= 0x077F)   // Arabic Supplement
            || (cp >= 0x0780 && cp <= 0x07BF)   // Thaana
            || (cp >= 0x07C0 && cp <= 0x07FF)   // NKo
            || (cp >= 0x0800 && cp <= 0x085F)   // Samaritan / Mandaic
            || (cp >= 0x0860 && cp <= 0x08FF)   // Arabic Extended-A/B
            || (cp >= 0xFB1D && cp <= 0xFB4F)   // Hebrew Presentation Forms
            || (cp >= 0xFB50 && cp <= 0xFDFF)   // Arabic Presentation Forms-A
            || (cp >= 0xFE70 && cp <= 0xFEFF)   // Arabic Presentation Forms-B
            || (cp >= 0x10800 && cp <= 0x10FFF) // Ancient RTL scripts
            || (cp >= 0x1EE00 && cp <= 0x1EEFF); // Arabic Mathematical Alphabetic Symbols
    }

    private static bool IsStrongLtr(Rune rune)
    {
        int cp = rune.Value;
        if ((cp >= 'A' && cp <= 'Z') || (cp >= 'a' && cp <= 'z'))
        {
            return true;
        }

        return cp >= 0x00C0 && cp <= 0x058F; // Latin Extended, Greek, Cyrillic, Armenian
    }
}
