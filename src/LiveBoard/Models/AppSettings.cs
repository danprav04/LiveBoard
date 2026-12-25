using LiveBoard.Models;

namespace LiveBoard.Models;

public sealed class AppSettings
{
    public string? DefaultFolder { get; set; }
    public bool OpenPickerOnLaunch { get; set; } = true;
    public string? LastWatchedFolder { get; set; }
    public SortMode SortMode { get; set; } = SortMode.Name;
    public ThemeMode Theme { get; set; } = ThemeMode.Dark;
    public bool AlwaysOnTop { get; set; }
    public bool WatchSubfolders { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 1120;
    public double WindowHeight { get; set; } = 720;
    public bool IsMaximized { get; set; }

    public AppSettings Clone() => new()
    {
        DefaultFolder = DefaultFolder,
        OpenPickerOnLaunch = OpenPickerOnLaunch,
        LastWatchedFolder = LastWatchedFolder,
        SortMode = SortMode,
        Theme = Theme,
        AlwaysOnTop = AlwaysOnTop,
        WatchSubfolders = WatchSubfolders,
        WindowLeft = WindowLeft,
        WindowTop = WindowTop,
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        IsMaximized = IsMaximized
    };
}
