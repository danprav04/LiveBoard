using System.Windows;
using LiveBoard.Models;
using LiveBoard.Services;
using LiveBoard.ViewModels;

namespace LiveBoard;

public partial class App : Application
{
    private MainViewModel? _viewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            MessageBox.Show(
                $"LiveBoard ran into an unexpected error:\n\n{args.Exception.Message}",
                "LiveBoard",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        };

        var settingsService = new SettingsService();
        AppSettings settings = settingsService.Load();
        SettingsService.ClampBoundsToVirtualScreen(settings);

        ApplyThemeResources(settings.Theme);

        _viewModel = new MainViewModel(
            settingsService: settingsService,
            initialSettings: settings);

        var window = new MainWindow(_viewModel, settings);
        MainWindow = window;
        window.Show();

        string? cliPath = e.Args.Length > 0 ? string.Join(" ", e.Args) : null;
        if (e.Args.Length > 1 && System.IO.Directory.Exists(e.Args[0]))
        {
            cliPath = e.Args[0];
        }

        if (_viewModel.InitializeFromStartup(cliPath))
        {
            window.QueueStartupFolderPicker();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        base.OnExit(e);
    }

    public static void ApplyThemeResources(ThemeMode theme)
    {
        if (Current is null) return;

        string uri = theme == ThemeMode.Light
            ? "Themes/LightTheme.xaml"
            : "Themes/DarkTheme.xaml";

        var merged = Current.Resources.MergedDictionaries;
        var dict = new ResourceDictionary { Source = new Uri(uri, UriKind.Relative) };

        if (merged.Count > 0)
        {
            merged[0] = dict;
        }
        else
        {
            merged.Add(dict);
        }
    }
}
