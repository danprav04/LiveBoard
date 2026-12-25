using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using LiveBoard.Models;

namespace LiveBoard.Services;

public static class NativeMethods
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern int StrCmpLogicalW(string x, string y);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    public static void SetWindowDarkTitleBar(Window window, bool useDarkMode)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        int value = useDarkMode ? 1 : 0;
        int hr = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
        if (hr != 0)
        {
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeBefore20H1, ref value, sizeof(int));
        }
    }
}

public sealed class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int result = NativeMethods.StrCmpLogicalW(x, y);
        return result != 0 ? result : StringComparer.OrdinalIgnoreCase.Compare(x, y);
    }
}

public sealed class ImageItemComparer : IComparer<ImageItem>
{
    private readonly SortMode _sortMode;

    public ImageItemComparer(SortMode sortMode) => _sortMode = sortMode;

    public static ImageItemComparer ByName { get; } = new(SortMode.Name);
    public static ImageItemComparer ByDateModified { get; } = new(SortMode.DateModified);

    public static ImageItemComparer ForMode(SortMode mode) =>
        mode == SortMode.DateModified ? ByDateModified : ByName;

    public int Compare(ImageItem? x, ImageItem? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        if (_sortMode == SortMode.DateModified)
        {
            int dateCmp = x.LastWriteTimeUtc.CompareTo(y.LastWriteTimeUtc);
            if (dateCmp != 0) return dateCmp;
        }

        int relCmp = NaturalStringComparer.Instance.Compare(x.RelativePath, y.RelativePath);
        if (relCmp != 0) return relCmp;

        return StringComparer.OrdinalIgnoreCase.Compare(x.FullPath, y.FullPath);
    }
}
