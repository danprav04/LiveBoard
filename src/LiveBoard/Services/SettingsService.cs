using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using LiveBoard.Models;

namespace LiveBoard.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;

    public SettingsService(string? customSettingsPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customSettingsPath))
        {
            _settingsPath = customSettingsPath;
        }
        else
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _settingsPath = Path.Combine(localAppData, "LiveBoard", "settings.json");
        }
    }

    public string SettingsPath => _settingsPath;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(_settingsPath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded is null)
            {
                return new AppSettings();
            }

            Sanitize(loaded);
            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var copy = settings.Clone();
            Sanitize(copy);

            string? dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(copy, JsonOptions);
            string tempPath = _settingsPath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _settingsPath, overwrite: true);
        }
        catch
        {
            // Never crash the viewer if settings storage is temporarily unavailable.
        }
    }

    public static void Sanitize(AppSettings settings)
    {
        if (double.IsNaN(settings.WindowWidth) || double.IsInfinity(settings.WindowWidth) || settings.WindowWidth < 480)
        {
            settings.WindowWidth = 1120;
        }

        if (double.IsNaN(settings.WindowHeight) || double.IsInfinity(settings.WindowHeight) || settings.WindowHeight < 360)
        {
            settings.WindowHeight = 720;
        }

        if (settings.WindowLeft.HasValue && (double.IsNaN(settings.WindowLeft.Value) || double.IsInfinity(settings.WindowLeft.Value)))
        {
            settings.WindowLeft = null;
        }

        if (settings.WindowTop.HasValue && (double.IsNaN(settings.WindowTop.Value) || double.IsInfinity(settings.WindowTop.Value)))
        {
            settings.WindowTop = null;
        }

        if (!Enum.IsDefined(settings.SortMode))
        {
            settings.SortMode = SortMode.Name;
        }

        if (!Enum.IsDefined(settings.Theme))
        {
            settings.Theme = ThemeMode.Dark;
        }
    }

    public static void ClampBoundsToVirtualScreen(AppSettings settings)
    {
        if (!settings.WindowLeft.HasValue || !settings.WindowTop.HasValue)
        {
            return;
        }

        double vsLeft = SystemParameters.VirtualScreenLeft;
        double vsTop = SystemParameters.VirtualScreenTop;
        double vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
        double vsBottom = vsTop + SystemParameters.VirtualScreenHeight;

        double left = settings.WindowLeft.Value;
        double top = settings.WindowTop.Value;
        double width = settings.WindowWidth;
        double height = settings.WindowHeight;

        // Require at least a 120x60 grabbable window header region inside the virtual desktop.
        bool visible =
            left + width > vsLeft + 120 &&
            left < vsRight - 120 &&
            top >= vsTop - 20 &&
            top < vsBottom - 60;

        if (!visible)
        {
            settings.WindowLeft = null;
            settings.WindowTop = null;
        }
    }
}
