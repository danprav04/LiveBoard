using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using LiveBoard.Models;
using LiveBoard.Services;

namespace LiveBoard.ViewModels;

public sealed class SlideTransitionEventArgs : EventArgs
{
    public SlideTransitionEventArgs(
        bool shouldCrossFade,
        bool resetZoom,
        string? imagePath = null,
        ImageZoomState? restoreZoomState = null)
    {
        ShouldCrossFade = shouldCrossFade;
        ResetZoom = resetZoom;
        ImagePath = imagePath;
        RestoreZoomState = restoreZoomState;
    }

    public bool ShouldCrossFade { get; }
    public bool ResetZoom { get; }
    public string? ImagePath { get; }
    public ImageZoomState? RestoreZoomState { get; }
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly FolderWatcherService _watcher;
    private readonly FolderWatcherService _defaultFolderWatcher;
    private readonly FolderBrowserService _folderBrowser;
    private readonly ImageLoaderService _imageLoader;
    private readonly ThumbnailCache _thumbnailCache;
    private readonly SettingsService _settingsService;
    private readonly Action<Action> _dispatch;
    private readonly AppSettings _settings;

    private CancellationTokenSource? _activeLoadCts;
    private long _loadRequestId;
    private CancellationTokenSource? _pendingNewLoadCts;
    private long _pendingNewRequestId;
    private CancellationTokenSource? _browserScanCts;
    private long _browserScanId;
    private readonly List<FolderEntry> _allBrowserEntries = new();
    private readonly Dictionary<string, ImageZoomState> _zoomStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DefaultFolderChangeKind> _pendingDefaultFolderChanges = new(StringComparer.OrdinalIgnoreCase);

    private string? _watchedFolder;
    private string? _currentPath;
    private string? _pendingInitialSelectPath;
    private string? _latestAddedPath;
    private int _currentIndex = -1;
    private int _pendingNewCount;

    private BitmapSource? _currentImage;
    private BitmapSource? _previousImage;
    private string? _loadErrorMessage;
    private int _currentPixelWidth;
    private int _currentPixelHeight;
    private long _currentFileSize;
    private DateTime _currentWriteUtc;

    private bool _autoFollow = true;
    private bool _isFilmstripVisible;
    private bool _isFullscreen;
    private bool _isSettingsOpen;
    private bool _isFolderBrowserOpen;
    private string? _browserFolder;
    private string _browserSearchText = string.Empty;
    private FolderSortMode _browserSortMode = FolderSortMode.Recent;
    private bool _isBrowserLoading;
    private bool _browserAutoOpenedForEmptyFolder;
    private int _zoomPercent = 100;

    private bool _hasToast;
    private string _toastText = string.Empty;
    private bool _hasNewImageBanner;
    private string _newImageBannerText = string.Empty;
    private FolderChangeNotification? _defaultFolderNotification;
    private string? _watchedDefaultFolderRoot;
    private int _toastSequence;
    private bool _disposed;

    public MainViewModel(
        FolderWatcherService? watcher = null,
        ImageLoaderService? imageLoader = null,
        ThumbnailCache? thumbnailCache = null,
        SettingsService? settingsService = null,
        Action<Action>? dispatch = null,
        AppSettings? initialSettings = null,
        FolderBrowserService? folderBrowser = null,
        FolderWatcherService? defaultFolderWatcher = null)
    {
        _watcher = watcher ?? new FolderWatcherService();
        _defaultFolderWatcher = defaultFolderWatcher ?? new FolderWatcherService(TimeSpan.FromMilliseconds(2500));
        _folderBrowser = folderBrowser ?? new FolderBrowserService();
        _imageLoader = imageLoader ?? new ImageLoaderService();
        _thumbnailCache = thumbnailCache ?? new ThumbnailCache(_imageLoader);
        _settingsService = settingsService ?? new SettingsService();
        _dispatch = dispatch ?? DefaultDispatch;
        _settings = (initialSettings ?? _settingsService.Load()).Clone();

        Items = new ObservableCollection<ThumbnailItemViewModel>();
        BrowserFolders = new ObservableCollection<FolderBrowserItemViewModel>();

        PrevCommand = new RelayCommand(GoPrevious, () => CanGoPrevious);
        NextCommand = new RelayCommand(GoNext, () => CanGoNext);
        FirstCommand = new RelayCommand(GoFirst, () => CanGoPrevious);
        LastCommand = new RelayCommand(GoLast, () => CanGoNext);
        ToggleAutoFollowCommand = new RelayCommand(() => AutoFollow = !AutoFollow);
        ToggleSortModeCommand = new RelayCommand(ToggleSortMode);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        ToggleAlwaysOnTopCommand = new RelayCommand(() => AlwaysOnTop = !AlwaysOnTop);
        ToggleWatchSubfoldersCommand = new RelayCommand(() => WatchSubfolders = !WatchSubfolders);
        ToggleFilmstripCommand = new RelayCommand(() => IsFilmstripVisible = !IsFilmstripVisible);
        ToggleFullscreenCommand = new RelayCommand(() => IsFullscreen = !IsFullscreen);
        OpenSettingsCommand = new RelayCommand(() => IsSettingsOpen = true);
        CloseSettingsCommand = new RelayCommand(() => IsSettingsOpen = false);
        OpenFolderBrowserCommand = new RelayCommand(OpenFolderBrowserSmart);
        CloseFolderBrowserCommand = new RelayCommand(CloseFolderBrowser, () => HasFolder);
        BrowserGoUpCommand = new RelayCommand(BrowserGoUp, () => CanBrowserGoUp);
        GoToDefaultFolderCommand = new RelayCommand(GoToDefaultFolder, () => CanGoToDefaultFolder);
        BrowserGoToDefaultCommand = new RelayCommand(BrowserGoToDefault, () => CanBrowserJumpToDefault);
        BrowserRefreshCommand = new RelayCommand(() => { if (!string.IsNullOrWhiteSpace(_browserFolder)) _ = RefreshBrowserEntriesAsync(_browserFolder, showSpinner: true); });
        BrowserToggleSortCommand = new RelayCommand(ToggleBrowserSortMode);
        WatchBrowserFolderCommand = new RelayCommand(
            () =>
            {
                if (!string.IsNullOrWhiteSpace(_browserFolder) && Directory.Exists(_browserFolder))
                {
                    OpenFolder(_browserFolder, allowAutoBrowserRedirect: false);
                    IsFolderBrowserOpen = false;
                }
            },
            () => !string.IsNullOrWhiteSpace(_browserFolder) && Directory.Exists(_browserFolder));
        UseCurrentAsDefaultFolderCommand = new RelayCommand(
            () => DefaultFolder = _watchedFolder,
            () => HasFolder);
        ClearDefaultFolderCommand = new RelayCommand(
            () => DefaultFolder = null,
            () => HasDefaultFolder);
        JumpToLatestCommand = new RelayCommand(JumpToLatest);
        JumpToDefaultFolderNotificationCommand = new RelayCommand(
            JumpToDefaultFolderNotification,
            () => _defaultFolderNotification is not null);
        DismissDefaultFolderNotificationCommand = new RelayCommand(
            DismissDefaultFolderNotification,
            () => _defaultFolderNotification is not null);
        ResetZoomCommand = new RelayCommand(() =>
        {
            if (_currentPath is not null)
            {
                _zoomStates.Remove(_currentPath);
            }

            ZoomResetRequested?.Invoke(this, EventArgs.Empty);
        });

        _watcher.SnapshotUpdated += OnWatcherSnapshotUpdated;
        _defaultFolderWatcher.SnapshotUpdated += OnDefaultFolderSnapshotUpdated;
    }

    public event EventHandler<SlideTransitionEventArgs>? SlideDisplayed;
    public event EventHandler<ThemeMode>? ThemeChanged;
    public event EventHandler? ZoomResetRequested;
    public event EventHandler<string>? ToastTriggered;
    public event EventHandler<int>? ActiveSlideChanged;

    public ObservableCollection<ThumbnailItemViewModel> Items { get; }
    public ObservableCollection<FolderBrowserItemViewModel> BrowserFolders { get; }

    public RelayCommand PrevCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand FirstCommand { get; }
    public RelayCommand LastCommand { get; }
    public RelayCommand ToggleAutoFollowCommand { get; }
    public RelayCommand ToggleSortModeCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public RelayCommand ToggleAlwaysOnTopCommand { get; }
    public RelayCommand ToggleWatchSubfoldersCommand { get; }
    public RelayCommand ToggleFilmstripCommand { get; }
    public RelayCommand ToggleFullscreenCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand CloseSettingsCommand { get; }
    public RelayCommand OpenFolderBrowserCommand { get; }
    public RelayCommand CloseFolderBrowserCommand { get; }
    public RelayCommand BrowserGoUpCommand { get; }
    public RelayCommand GoToDefaultFolderCommand { get; }
    public RelayCommand BrowserGoToDefaultCommand { get; }
    public RelayCommand BrowserRefreshCommand { get; }
    public RelayCommand BrowserToggleSortCommand { get; }
    public RelayCommand WatchBrowserFolderCommand { get; }
    public RelayCommand UseCurrentAsDefaultFolderCommand { get; }
    public RelayCommand ClearDefaultFolderCommand { get; }
    public RelayCommand JumpToLatestCommand { get; }
    public RelayCommand JumpToDefaultFolderNotificationCommand { get; }
    public RelayCommand DismissDefaultFolderNotificationCommand { get; }
    public RelayCommand ResetZoomCommand { get; }

    public AppSettings CurrentSettings => _settings.Clone();

    public string? WatchedFolder
    {
        get => _watchedFolder;
        private set
        {
            if (SetProperty(ref _watchedFolder, value))
            {
                OnPropertyChanged(nameof(HasFolder));
                OnPropertyChanged(nameof(ShowWelcomeState));
                OnPropertyChanged(nameof(IsWaitingForImages));
                OnPropertyChanged(nameof(WatchedFolderName));
                OnPropertyChanged(nameof(WindowTitle));
                UseCurrentAsDefaultFolderCommand.RaiseCanExecuteChanged();
                CloseFolderBrowserCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsFolderBrowserOpen
    {
        get => _isFolderBrowserOpen;
        set
        {
            if (SetProperty(ref _isFolderBrowserOpen, value))
            {
                OnPropertyChanged(nameof(ShowBrowserEmptyState));
                if (!value)
                {
                    CancelBrowserScan();
                    ReleaseAllBrowserPreviews();
                }
            }
        }
    }

    public string? BrowserFolder
    {
        get => _browserFolder;
        private set
        {
            if (SetProperty(ref _browserFolder, value))
            {
                OnPropertyChanged(nameof(BrowserFolderName));
                OnPropertyChanged(nameof(CanBrowserGoUp));
                OnPropertyChanged(nameof(CanBrowserJumpToDefault));
                OnPropertyChanged(nameof(CanSetBrowserAsDefault));
                OnPropertyChanged(nameof(BrowserHomeTooltip));
                BrowserGoUpCommand.RaiseCanExecuteChanged();
                BrowserGoToDefaultCommand.RaiseCanExecuteChanged();
                WatchBrowserFolderCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string BrowserFolderName =>
        string.IsNullOrEmpty(_browserFolder)
            ? "Folders"
            : Path.GetFileName(Path.TrimEndingDirectorySeparator(_browserFolder)) is { Length: > 0 } name
                ? name
                : _browserFolder;

    public bool CanBrowserGoUp
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_browserFolder)) return false;
            try
            {
                return Directory.GetParent(_browserFolder) is not null;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool CanBrowserJumpToDefault =>
        TryGetValidDefaultFolder(out string defaultFolder) &&
        !string.Equals(_browserFolder, defaultFolder, StringComparison.OrdinalIgnoreCase);

    public bool CanGoToDefaultFolder => TryGetValidDefaultFolder(out _);

    public string HomeTooltip
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_settings.DefaultFolder))
            {
                return "Home — set a default folder in Settings (Ctrl+,)";
            }

            string? normalized = NormalizeOptionalFolder(_settings.DefaultFolder);
            if (normalized is null || !Directory.Exists(normalized))
            {
                return $"Default folder not found: {BidiText.FormatPath(_settings.DefaultFolder)}";
            }

            return $"Home — {BidiText.FormatPath(normalized)} (H / Alt+Home)";
        }
    }

    public string BrowserHomeTooltip
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_settings.DefaultFolder))
            {
                return "Home — set a default folder in Settings (Ctrl+,)";
            }

            string? normalized = NormalizeOptionalFolder(_settings.DefaultFolder);
            if (normalized is null || !Directory.Exists(normalized))
            {
                return $"Default folder not found: {BidiText.FormatPath(_settings.DefaultFolder)}";
            }

            if (string.Equals(_browserFolder, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return $"At default folder: {BidiText.FormatPath(normalized)}";
            }

            return $"Home — {BidiText.FormatPath(normalized)} (Alt+Home)";
        }
    }

    public bool CanSetBrowserAsDefault =>
        !string.IsNullOrWhiteSpace(_browserFolder) &&
        Directory.Exists(_browserFolder) &&
        !string.Equals(_browserFolder, _settings.DefaultFolder, StringComparison.OrdinalIgnoreCase);

    public string BrowserSearchText
    {
        get => _browserSearchText;
        set
        {
            if (SetProperty(ref _browserSearchText, value))
            {
                ApplyBrowserFilterAndSort();
            }
        }
    }

    public FolderSortMode BrowserSortMode
    {
        get => _browserSortMode;
        set
        {
            if (SetProperty(ref _browserSortMode, value))
            {
                OnPropertyChanged(nameof(BrowserSortLabel));
                ApplyBrowserFilterAndSort();
            }
        }
    }

    public string BrowserSortLabel => _browserSortMode == FolderSortMode.Recent ? "Recent" : "Name";

    public bool IsBrowserLoading
    {
        get => _isBrowserLoading;
        private set
        {
            if (SetProperty(ref _isBrowserLoading, value))
            {
                OnPropertyChanged(nameof(ShowBrowserEmptyState));
            }
        }
    }

    public bool ShowBrowserEmptyState => IsFolderBrowserOpen && !IsBrowserLoading && BrowserFolders.Count == 0;

    public string BrowserEmptyMessage =>
        string.IsNullOrWhiteSpace(_browserSearchText)
            ? "No subfolders in this directory yet"
            : $"No folders matching \"{BidiText.FormatSegment(_browserSearchText.Trim())}\"";

    public string? DefaultFolder
    {
        get => _settings.DefaultFolder;
        set
        {
            string? normalized = NormalizeOptionalFolder(value);
            if (!string.Equals(_settings.DefaultFolder, normalized, StringComparison.OrdinalIgnoreCase))
            {
                _settings.DefaultFolder = normalized;
                OnPropertyChanged();
                NotifyDefaultFolderStateChanged();
                SyncDefaultFolderWatcher(resetNotification: true);
                SaveSettings();
                ShowToast(normalized is null ? "Default folder cleared" : "Default folder saved");
            }
        }
    }

    public bool HasDefaultFolder => !string.IsNullOrWhiteSpace(_settings.DefaultFolder);

    public string DefaultFolderDisplay =>
        string.IsNullOrWhiteSpace(_settings.DefaultFolder)
            ? "Not set (starts at last watched folder)"
            : _settings.DefaultFolder;

    public bool OpenPickerOnLaunch
    {
        get => _settings.OpenPickerOnLaunch;
        set
        {
            if (_settings.OpenPickerOnLaunch != value)
            {
                _settings.OpenPickerOnLaunch = value;
                OnPropertyChanged();
                SaveSettings();
            }
        }
    }

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            if (SetProperty(ref _isSettingsOpen, value) && value)
            {
                NotifyDefaultFolderStateChanged();
            }
        }
    }

    public string SettingsFilePath => _settingsService.SettingsPath;

    public string WatchedFolderName =>
        string.IsNullOrEmpty(_watchedFolder)
            ? string.Empty
            : Path.GetFileName(Path.TrimEndingDirectorySeparator(_watchedFolder)) is { Length: > 0 } name
                ? name
                : _watchedFolder;

    public bool HasFolder => !string.IsNullOrWhiteSpace(_watchedFolder);
    public bool HasImages => Items.Count > 0;
    public bool ShowWelcomeState => !HasFolder;
    public bool IsWaitingForImages => HasFolder && Items.Count == 0;
    public bool HasLoadError => !string.IsNullOrEmpty(_loadErrorMessage) && HasImages;
    public bool CanNavigate => Items.Count > 1;
    public bool CanGoPrevious => _currentIndex > 0;
    public bool CanGoNext => _currentIndex >= 0 && _currentIndex < Items.Count - 1;

    public int CurrentIndex
    {
        get => _currentIndex;
        private set
        {
            if (SetProperty(ref _currentIndex, value))
            {
                OnPropertyChanged(nameof(CounterText));
                OnPropertyChanged(nameof(CanGoPrevious));
                OnPropertyChanged(nameof(CanGoNext));
                OnPropertyChanged(nameof(CurrentItem));
                OnPropertyChanged(nameof(CurrentFileName));
                OnPropertyChanged(nameof(WindowTitle));
                PrevCommand.RaiseCanExecuteChanged();
                NextCommand.RaiseCanExecuteChanged();
                FirstCommand.RaiseCanExecuteChanged();
                LastCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ThumbnailItemViewModel? CurrentItem =>
        _currentIndex >= 0 && _currentIndex < Items.Count ? Items[_currentIndex] : null;

    public string CurrentFileName => CurrentItem?.FileName ?? string.Empty;

    public string CounterText =>
        Items.Count == 0 || _currentIndex < 0 ? "0 / 0" : $"{_currentIndex + 1} / {Items.Count}";

    public BitmapSource? CurrentImage
    {
        get => _currentImage;
        private set => SetProperty(ref _currentImage, value);
    }

    public BitmapSource? PreviousImage
    {
        get => _previousImage;
        private set => SetProperty(ref _previousImage, value);
    }

    public string? LoadErrorMessage
    {
        get => _loadErrorMessage;
        private set
        {
            if (SetProperty(ref _loadErrorMessage, value))
            {
                OnPropertyChanged(nameof(HasLoadError));
            }
        }
    }

    public string CurrentImageTooltip
    {
        get
        {
            var item = CurrentItem;
            if (item is null) return string.Empty;

            var parts = new List<string> { BidiText.FormatPath(item.RelativePath, lastSegmentIsFileName: true) };
            if (_currentPixelWidth > 0 && _currentPixelHeight > 0)
            {
                parts.Add($"{_currentPixelWidth} × {_currentPixelHeight}");
            }

            if (_currentFileSize > 0)
            {
                parts.Add(FormatFileSize(_currentFileSize));
            }

            if (_currentWriteUtc > DateTime.MinValue)
            {
                parts.Add(_currentWriteUtc.ToLocalTime().ToString("g"));
            }

            return string.Join("  •  ", parts);
        }
    }

    public bool AutoFollow
    {
        get => _autoFollow;
        set
        {
            if (SetProperty(ref _autoFollow, value))
            {
                ShowToast(value ? "Auto-Follow on" : "Auto-Follow paused");
                if (value && _hasNewImageBanner && _latestAddedPath is not null)
                {
                    JumpToLatest();
                }
            }
        }
    }

    public SortMode SortMode
    {
        get => _settings.SortMode;
        private set
        {
            if (_settings.SortMode != value)
            {
                _settings.SortMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SortLabel));
                OnPropertyChanged(nameof(SortTooltip));
                OnPropertyChanged(nameof(IsDateSort));
                SaveSettings();
                _watcher.UpdateSortMode(value);
                ShowToast(value == SortMode.Name ? "Sorted by Name" : "Sorted by Date Modified");
            }
        }
    }

    public bool IsDateSort => _settings.SortMode == SortMode.DateModified;
    public string SortLabel => _settings.SortMode == SortMode.DateModified ? "Date" : "Name";
    public string SortTooltip => _settings.SortMode == SortMode.DateModified
        ? "Sort: Date Modified (oldest → newest). Click to sort by Name."
        : "Sort: Name (natural order). Click to sort by Date Modified.";

    public ThemeMode Theme
    {
        get => _settings.Theme;
        private set
        {
            if (_settings.Theme != value)
            {
                _settings.Theme = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsDarkTheme));
                OnPropertyChanged(nameof(ThemeTooltip));
                SaveSettings();
                ThemeChanged?.Invoke(this, value);
                ShowToast(value == ThemeMode.Dark ? "Dark canvas" : "Light whiteboard");
            }
        }
    }

    public bool IsDarkTheme => _settings.Theme == ThemeMode.Dark;
    public string ThemeTooltip => IsDarkTheme ? "Switch to light whiteboard (L)" : "Switch to dark canvas (L)";

    public bool AlwaysOnTop
    {
        get => _settings.AlwaysOnTop;
        set
        {
            if (_settings.AlwaysOnTop != value)
            {
                _settings.AlwaysOnTop = value;
                OnPropertyChanged();
                SaveSettings();
                ShowToast(value ? "Always on top" : "Normal window order");
            }
        }
    }

    public bool WatchSubfolders
    {
        get => _settings.WatchSubfolders;
        set
        {
            if (_settings.WatchSubfolders != value)
            {
                _settings.WatchSubfolders = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SubfoldersTooltip));
                SaveSettings();
                ShowToast(value ? "Watching subfolders" : "Top folder only");
                if (!string.IsNullOrWhiteSpace(_watchedFolder) && Directory.Exists(_watchedFolder))
                {
                    _watcher.StartWatching(_watchedFolder, value, _settings.SortMode);
                }

                if (_defaultFolderNotification is not null &&
                    IsPathActivelyWatched(_defaultFolderNotification.ImagePath))
                {
                    DismissDefaultFolderNotification();
                }
            }
        }
    }

    public string SubfoldersTooltip => WatchSubfolders
        ? "Watching subfolders (click for top folder only)"
        : "Top folder only (click to watch subfolders)";

    public bool IsFilmstripVisible
    {
        get => _isFilmstripVisible;
        set => SetProperty(ref _isFilmstripVisible, value);
    }

    public bool IsFullscreen
    {
        get => _isFullscreen;
        set => SetProperty(ref _isFullscreen, value);
    }

    public int ZoomPercent
    {
        get => _zoomPercent;
        set
        {
            if (SetProperty(ref _zoomPercent, value))
            {
                OnPropertyChanged(nameof(IsZoomed));
                OnPropertyChanged(nameof(ZoomLabel));
            }
        }
    }

    public bool IsZoomed => _zoomPercent != 100;
    public string ZoomLabel => $"{_zoomPercent}%";

    public bool HasToast
    {
        get => _hasToast;
        private set => SetProperty(ref _hasToast, value);
    }

    public string ToastText
    {
        get => _toastText;
        private set => SetProperty(ref _toastText, value);
    }

    public bool HasNewImageBanner
    {
        get => _hasNewImageBanner;
        private set => SetProperty(ref _hasNewImageBanner, value);
    }

    public string NewImageBannerText
    {
        get => _newImageBannerText;
        private set => SetProperty(ref _newImageBannerText, value);
    }

    public FolderChangeNotification? DefaultFolderNotification
    {
        get => _defaultFolderNotification;
        private set
        {
            if (SetProperty(ref _defaultFolderNotification, value))
            {
                OnPropertyChanged(nameof(HasDefaultFolderNotification));
                OnPropertyChanged(nameof(DefaultFolderNotificationTitle));
                OnPropertyChanged(nameof(DefaultFolderNotificationFolder));
                OnPropertyChanged(nameof(DefaultFolderNotificationFile));
                OnPropertyChanged(nameof(DefaultFolderNotificationTooltip));
                JumpToDefaultFolderNotificationCommand.RaiseCanExecuteChanged();
                DismissDefaultFolderNotificationCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasDefaultFolderNotification => _defaultFolderNotification is not null;
    public string DefaultFolderNotificationTitle => _defaultFolderNotification?.Headline ?? string.Empty;
    public string DefaultFolderNotificationFolder =>
        _defaultFolderNotification is null
            ? string.Empty
            : BidiText.FormatPath(_defaultFolderNotification.RelativeFolderPath);
    public string DefaultFolderNotificationFile =>
        _defaultFolderNotification is null
            ? string.Empty
            : BidiText.FormatFileName(_defaultFolderNotification.FileName);
    public string DefaultFolderNotificationTooltip =>
        _defaultFolderNotification is null
            ? string.Empty
            : BidiText.FormatPath(_defaultFolderNotification.ImagePath, lastSegmentIsFileName: true);

    public string WindowTitle
    {
        get
        {
            if (!HasFolder) return "LiveBoard";
            string folder = BidiText.FormatSegment(WatchedFolderName);
            if (!string.IsNullOrEmpty(CurrentFileName))
            {
                return $"{BidiText.FormatFileName(CurrentFileName)} — {folder} — LiveBoard";
            }

            return $"{folder} — LiveBoard";
        }
    }

    /// <summary>
    /// Initializes theme and startup folder state.
    /// When a default folder is configured and OpenPickerOnLaunch is enabled,
    /// opens the built-in in-app Folder Directory showing all lesson subfolders inside it.
    /// </summary>
    public void InitializeFromStartup(string? commandLinePath)
    {
        ThemeChanged?.Invoke(this, _settings.Theme);
        SyncDefaultFolderWatcher(resetNotification: true);

        if (!string.IsNullOrWhiteSpace(commandLinePath) && TryOpenPath(commandLinePath))
        {
            return;
        }

        string? startFolder = GetPreferredStartupFolder();
        if (startFolder is null)
        {
            return;
        }

        bool hasDefault = !string.IsNullOrWhiteSpace(_settings.DefaultFolder) &&
                          Directory.Exists(_settings.DefaultFolder);
        bool hasSubfolders = _folderBrowser.HasVisibleSubfolders(startFolder);
        bool hasDirectImages = _folderBrowser.HasDirectSupportedImages(startFolder);

        if (_settings.OpenPickerOnLaunch && (hasDefault || hasSubfolders))
        {
            BrowseFolder(startFolder);
            return;
        }

        if (!hasDirectImages && hasSubfolders && !_settings.WatchSubfolders)
        {
            BrowseFolder(startFolder);
            return;
        }

        OpenFolder(startFolder, allowAutoBrowserRedirect: true);
    }

    private string? GetPreferredStartupFolder()
    {
        if (!string.IsNullOrWhiteSpace(_settings.DefaultFolder) &&
            Directory.Exists(_settings.DefaultFolder))
        {
            return _settings.DefaultFolder;
        }

        if (!string.IsNullOrWhiteSpace(_settings.LastWatchedFolder) &&
            Directory.Exists(_settings.LastWatchedFolder))
        {
            return _settings.LastWatchedFolder;
        }

        return null;
    }

    public void OpenFolderBrowserSmart()
    {
        if (IsFolderBrowserOpen && HasFolder)
        {
            IsFolderBrowserOpen = false;
            return;
        }

        string? target = ResolveBrowserStartFolder();
        if (target is null)
        {
            return;
        }

        if (!string.IsNullOrEmpty(_browserSearchText))
        {
            _browserSearchText = string.Empty;
            OnPropertyChanged(nameof(BrowserSearchText));
        }

        BrowseFolder(target);
    }

    public void GoToDefaultFolder()
    {
        if (string.IsNullOrWhiteSpace(_settings.DefaultFolder))
        {
            ShowToast("No default folder set");
            return;
        }

        string? defaultFolder = NormalizeOptionalFolder(_settings.DefaultFolder);
        if (defaultFolder is null || !Directory.Exists(defaultFolder))
        {
            NotifyDefaultFolderStateChanged();
            ShowToast("Default folder not found");
            return;
        }

        IsSettingsOpen = false;

        bool hasSubfolders = _folderBrowser.HasVisibleSubfolders(defaultFolder);
        bool shouldBrowse = hasSubfolders && (
            _settings.OpenPickerOnLaunch ||
            (!_settings.WatchSubfolders && !_folderBrowser.HasDirectSupportedImages(defaultFolder)));

        if (shouldBrowse)
        {
            if (!string.IsNullOrEmpty(_browserSearchText))
            {
                _browserSearchText = string.Empty;
                OnPropertyChanged(nameof(BrowserSearchText));
            }

            BrowseFolder(defaultFolder);
            return;
        }

        if (!IsFolderBrowserOpen &&
            !string.IsNullOrWhiteSpace(_watchedFolder) &&
            string.Equals(_watchedFolder, defaultFolder, StringComparison.OrdinalIgnoreCase))
        {
            ShowToast("Already at default folder");
            return;
        }

        OpenFolder(defaultFolder, allowAutoBrowserRedirect: false);
    }

    public void BrowserGoToDefault()
    {
        if (string.IsNullOrWhiteSpace(_settings.DefaultFolder))
        {
            ShowToast("No default folder set");
            return;
        }

        string? defaultFolder = NormalizeOptionalFolder(_settings.DefaultFolder);
        if (defaultFolder is null || !Directory.Exists(defaultFolder))
        {
            NotifyDefaultFolderStateChanged();
            ShowToast("Default folder not found");
            return;
        }

        if (!string.IsNullOrEmpty(_browserSearchText))
        {
            _browserSearchText = string.Empty;
            OnPropertyChanged(nameof(BrowserSearchText));
        }

        BrowseFolder(defaultFolder);
    }

    public void CloseFolderBrowser()
    {
        if (HasFolder)
        {
            IsFolderBrowserOpen = false;
        }
    }

    public void BrowseFolder(string folderPath)
    {
        string? normalized = NormalizeOptionalFolder(folderPath);
        if (normalized is null || !Directory.Exists(normalized))
        {
            return;
        }

        bool changingDir = !string.Equals(_browserFolder, normalized, StringComparison.OrdinalIgnoreCase);
        BrowserFolder = normalized;
        if (changingDir)
        {
            _browserSearchText = string.Empty;
            OnPropertyChanged(nameof(BrowserSearchText));
        }

        IsFolderBrowserOpen = true;
        _ = RefreshBrowserEntriesAsync(normalized, showSpinner: changingDir || _allBrowserEntries.Count == 0);
    }

    public void BrowserGoUp()
    {
        if (string.IsNullOrWhiteSpace(_browserFolder)) return;
        try
        {
            var parent = Directory.GetParent(_browserFolder);
            if (parent is not null && parent.Exists)
            {
                BrowseFolder(parent.FullName);
            }
        }
        catch
        {
        }
    }

    public void SelectBrowserFolder(FolderBrowserItemViewModel? item)
    {
        if (item is null || !Directory.Exists(item.FullPath))
        {
            return;
        }

        if (item.IsNavigationOnly)
        {
            BrowseFolder(item.FullPath);
            return;
        }

        IsFolderBrowserOpen = false;
        OpenFolder(item.FullPath, allowAutoBrowserRedirect: false);
    }

    public void ToggleBrowserSortMode()
    {
        BrowserSortMode = _browserSortMode == FolderSortMode.Recent
            ? FolderSortMode.Name
            : FolderSortMode.Recent;
    }

    public void RefreshBrowserSilentlyIfOpen()
    {
        if (IsFolderBrowserOpen && !string.IsNullOrWhiteSpace(_browserFolder) && Directory.Exists(_browserFolder))
        {
            _ = RefreshBrowserEntriesAsync(_browserFolder, showSpinner: false);
        }
    }

    private string? ResolveBrowserStartFolder()
    {
        // When watching a lesson folder inside DefaultFolder (or any folder), open its parent directory
        // so switching to a sibling lesson takes a single click.
        if (!string.IsNullOrWhiteSpace(_watchedFolder) && Directory.Exists(_watchedFolder))
        {
            if (!_settings.WatchSubfolders &&
                !_folderBrowser.HasDirectSupportedImages(_watchedFolder) &&
                _folderBrowser.HasVisibleSubfolders(_watchedFolder))
            {
                return _watchedFolder;
            }

            if (!string.IsNullOrWhiteSpace(_settings.DefaultFolder) &&
                Directory.Exists(_settings.DefaultFolder) &&
                FileFilter.IsWithinRoot(
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(_settings.DefaultFolder)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(_watchedFolder))))
            {
                try
                {
                    var parent = Directory.GetParent(_watchedFolder);
                    if (parent is not null && parent.Exists)
                    {
                        return parent.FullName;
                    }
                }
                catch
                {
                }

                return _settings.DefaultFolder;
            }

            try
            {
                var parent = Directory.GetParent(_watchedFolder);
                if (parent is not null && parent.Exists)
                {
                    return parent.FullName;
                }
            }
            catch
            {
            }

            return _watchedFolder;
        }

        return GetPreferredStartupFolder();
    }

    private async Task RefreshBrowserEntriesAsync(string folderPath, bool showSpinner)
    {
        CancelBrowserScan();
        var cts = new CancellationTokenSource();
        _browserScanCts = cts;
        long scanId = ++_browserScanId;

        if (showSpinner)
        {
            IsBrowserLoading = true;
        }

        IReadOnlyList<FolderEntry> entries;
        bool cancelled = false;
        try
        {
            entries = await _folderBrowser.ListSubfoldersAsync(folderPath, _browserSortMode, cts.Token)
                .ConfigureAwait(false);
            cancelled = cts.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            entries = Array.Empty<FolderEntry>();
            cancelled = true;
        }
        catch
        {
            entries = Array.Empty<FolderEntry>();
            cancelled = cts.IsCancellationRequested;
        }
        finally
        {
            cts.Dispose();
        }

        _dispatch(() =>
        {
            if (_disposed || scanId != _browserScanId || cancelled)
            {
                return;
            }

            _browserScanCts = null;
            IsBrowserLoading = false;

            if (!string.Equals(_browserFolder, folderPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _allBrowserEntries.Clear();
            _allBrowserEntries.AddRange(entries);
            ApplyBrowserFilterAndSort();
        });
    }

    private void ApplyBrowserFilterAndSort()
    {
        string query = _browserSearchText.Trim();
        var filtered = string.IsNullOrEmpty(query)
            ? _allBrowserEntries.ToList()
            : _allBrowserEntries
                .Where(e => e.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

        FolderBrowserService.SortEntries(filtered, _browserSortMode);

        // Reuse existing VMs for unchanged entries so preview thumbnails don't flicker on silent refresh.
        var existingByPath = new Dictionary<string, FolderBrowserItemViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var vm in BrowserFolders)
        {
            existingByPath[vm.FullPath] = vm;
        }

        var nextList = new List<FolderBrowserItemViewModel>(filtered.Count);
        var keptPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in filtered)
        {
            keptPaths.Add(entry.FullPath);
            bool isCurrent = !string.IsNullOrEmpty(_watchedFolder) &&
                string.Equals(entry.FullPath, _watchedFolder, StringComparison.OrdinalIgnoreCase);

            if (existingByPath.TryGetValue(entry.FullPath, out var existing) &&
                Equals(existing.Entry, entry))
            {
                existing.IsCurrent = isCurrent;
                nextList.Add(existing);
            }
            else
            {
                nextList.Add(new FolderBrowserItemViewModel(entry, isCurrent, _thumbnailCache, _dispatch));
            }
        }

        for (int i = BrowserFolders.Count - 1; i >= 0; i--)
        {
            var old = BrowserFolders[i];
            if (!keptPaths.Contains(old.FullPath) || !nextList.Contains(old))
            {
                old.ReleasePreview();
                BrowserFolders.RemoveAt(i);
            }
        }

        for (int i = 0; i < nextList.Count; i++)
        {
            var target = nextList[i];
            int currentIdx = BrowserFolders.IndexOf(target);
            if (currentIdx < 0)
            {
                BrowserFolders.Insert(i, target);
            }
            else if (currentIdx != i)
            {
                BrowserFolders.Move(currentIdx, i);
            }
        }

        OnPropertyChanged(nameof(ShowBrowserEmptyState));
        OnPropertyChanged(nameof(BrowserEmptyMessage));
    }

    private void CancelBrowserScan()
    {
        var cts = _browserScanCts;
        _browserScanCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private void ReleaseAllBrowserPreviews()
    {
        foreach (var item in BrowserFolders)
        {
            item.ReleasePreview();
        }
    }

    public string? GetPickerInitialDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_settings.DefaultFolder) &&
            Directory.Exists(_settings.DefaultFolder))
        {
            return _settings.DefaultFolder;
        }

        if (!string.IsNullOrWhiteSpace(_watchedFolder) &&
            Directory.Exists(_watchedFolder))
        {
            return _watchedFolder;
        }

        if (!string.IsNullOrWhiteSpace(_settings.LastWatchedFolder) &&
            Directory.Exists(_settings.LastWatchedFolder))
        {
            return _settings.LastWatchedFolder;
        }

        return null;
    }

    private bool TryGetValidDefaultFolder(out string path)
    {
        path = string.Empty;
        string? normalized = NormalizeOptionalFolder(_settings.DefaultFolder);
        if (normalized is null || !Directory.Exists(normalized))
        {
            return false;
        }

        path = normalized;
        return true;
    }

    private void NotifyDefaultFolderStateChanged()
    {
        OnPropertyChanged(nameof(HasDefaultFolder));
        OnPropertyChanged(nameof(DefaultFolderDisplay));
        OnPropertyChanged(nameof(CanGoToDefaultFolder));
        OnPropertyChanged(nameof(HomeTooltip));
        OnPropertyChanged(nameof(CanBrowserJumpToDefault));
        OnPropertyChanged(nameof(CanSetBrowserAsDefault));
        OnPropertyChanged(nameof(BrowserHomeTooltip));
        ClearDefaultFolderCommand.RaiseCanExecuteChanged();
        GoToDefaultFolderCommand.RaiseCanExecuteChanged();
        BrowserGoToDefaultCommand.RaiseCanExecuteChanged();
    }

    private static string? NormalizeOptionalFolder(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath.Trim().Trim('"')));
        }
        catch
        {
            return null;
        }
    }

    public bool TryOpenPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return false;

        string cleaned = rawPath.Trim().Trim('"');
        if (cleaned.Length == 0) return false;

        try
        {
            string full = Path.GetFullPath(cleaned);
            if (Directory.Exists(full))
            {
                OpenFolder(full);
                return true;
            }

            if (File.Exists(full) && FileFilter.IsSupportedExtension(full))
            {
                string? dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    OpenFolder(dir, initialSelectFilePath: full);
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    public void OpenFolder(string folderPath, string? initialSelectFilePath = null, bool allowAutoBrowserRedirect = true)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;

        string normalized;
        try
        {
            normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
        }
        catch
        {
            return;
        }

        if (!Directory.Exists(normalized))
        {
            return;
        }

        // If user opened a container folder with subfolders and no direct images (and Watch Subfolders is off),
        // show the in-app folder directory instead of an empty "waiting for images" screen.
        if (allowAutoBrowserRedirect &&
            initialSelectFilePath is null &&
            !_settings.WatchSubfolders &&
            !_folderBrowser.HasDirectSupportedImages(normalized) &&
            _folderBrowser.HasVisibleSubfolders(normalized))
        {
            _browserAutoOpenedForEmptyFolder = true;
            BrowseFolder(normalized);
            return;
        }

        _browserAutoOpenedForEmptyFolder = false;
        IsFolderBrowserOpen = false;

        CancelAllLoads();
        _thumbnailCache.Clear();
        _zoomStates.Clear();
        ClearNewImageBanner();
        ReleaseAllItemThumbnails();

        Items.Clear();
        _currentPath = null;
        _latestAddedPath = null;
        _pendingInitialSelectPath = initialSelectFilePath;
        CurrentIndex = -1;
        PreviousImage = null;
        CurrentImage = null;
        LoadErrorMessage = null;
        _currentPixelWidth = 0;
        _currentPixelHeight = 0;
        _currentFileSize = 0;
        _currentWriteUtc = DateTime.MinValue;
        OnPropertyChanged(nameof(CurrentImageTooltip));
        NotifyCollectionStateChanged();

        WatchedFolder = normalized;
        _settings.LastWatchedFolder = normalized;
        SaveSettings();

        if (_defaultFolderNotification is not null &&
            IsPathActivelyWatched(_defaultFolderNotification.ImagePath))
        {
            DismissDefaultFolderNotification();
        }

        _watcher.StartWatching(normalized, _settings.WatchSubfolders, _settings.SortMode);
    }

    public void GoPrevious()
    {
        if (CurrentIndex > 0)
        {
            SelectIndex(CurrentIndex - 1, crossFade: true, resetZoom: true);
        }
    }

    public void GoNext()
    {
        if (CurrentIndex >= 0 && CurrentIndex < Items.Count - 1)
        {
            SelectIndex(CurrentIndex + 1, crossFade: true, resetZoom: true);
        }
    }

    public void GoFirst()
    {
        if (Items.Count > 0 && CurrentIndex != 0)
        {
            SelectIndex(0, crossFade: true, resetZoom: true);
        }
    }

    public void GoLast()
    {
        if (Items.Count > 0 && CurrentIndex != Items.Count - 1)
        {
            SelectIndex(Items.Count - 1, crossFade: true, resetZoom: true);
        }
    }

    public void SelectItem(ThumbnailItemViewModel? item)
    {
        if (item is null) return;
        int idx = Items.IndexOf(item);
        if (idx >= 0)
        {
            SelectIndex(idx, crossFade: true, resetZoom: true);
        }
    }

    public void JumpToLatest()
    {
        if (string.IsNullOrEmpty(_latestAddedPath))
        {
            if (Items.Count > 0)
            {
                SelectIndex(Items.Count - 1, crossFade: true, resetZoom: true);
            }

            ClearNewImageBanner();
            return;
        }

        int idx = FindIndexByPath(_latestAddedPath);
        if (idx >= 0)
        {
            SelectIndex(idx, crossFade: true, resetZoom: true);
        }
        else if (Items.Count > 0)
        {
            SelectIndex(Items.Count - 1, crossFade: true, resetZoom: true);
        }

        ClearNewImageBanner();
    }

    public void CompleteTransition()
    {
        PreviousImage = null;
    }

    public void UpdateWindowBounds(double left, double top, double width, double height, bool isMaximized)
    {
        if (!isMaximized)
        {
            _settings.WindowLeft = left;
            _settings.WindowTop = top;
            _settings.WindowWidth = width;
            _settings.WindowHeight = height;
        }

        _settings.IsMaximized = isMaximized;
        SaveSettings();
    }

    public void ToggleSortMode() =>
        SortMode = _settings.SortMode == SortMode.Name ? SortMode.DateModified : SortMode.Name;

    public void ToggleTheme() =>
        Theme = _settings.Theme == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark;

    public void JumpToDefaultFolderNotification()
    {
        var notification = _defaultFolderNotification;
        if (notification is null)
        {
            return;
        }

        DismissDefaultFolderNotification();
        IsSettingsOpen = false;

        bool fileExists = File.Exists(notification.ImagePath);
        bool dirExists = Directory.Exists(notification.FolderPath);

        if (!fileExists)
        {
            if (dirExists)
            {
                OpenFolder(notification.FolderPath, allowAutoBrowserRedirect: false);
                ShowToast("Image was removed — opened folder");
            }
            else
            {
                ShowToast("Folder no longer exists");
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(_watchedFolder) &&
            string.Equals(_watchedFolder, notification.FolderPath, StringComparison.OrdinalIgnoreCase))
        {
            IsFolderBrowserOpen = false;
            int existingIndex = FindIndexByPath(notification.ImagePath);
            if (existingIndex >= 0)
            {
                SelectIndex(existingIndex, crossFade: true, resetZoom: true);
                return;
            }
        }

        OpenFolder(notification.FolderPath, initialSelectFilePath: notification.ImagePath, allowAutoBrowserRedirect: false);
    }

    public void DismissDefaultFolderNotification()
    {
        _pendingDefaultFolderChanges.Clear();
        DefaultFolderNotification = null;
    }

    private void SyncDefaultFolderWatcher(bool resetNotification)
    {
        if (!TryGetValidDefaultFolder(out string defaultFolder))
        {
            _watchedDefaultFolderRoot = null;
            _defaultFolderWatcher.StopWatching();
            DismissDefaultFolderNotification();
            return;
        }

        if (string.Equals(_watchedDefaultFolderRoot, defaultFolder, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _watchedDefaultFolderRoot = defaultFolder;
        if (resetNotification)
        {
            DismissDefaultFolderNotification();
        }

        _defaultFolderWatcher.StartWatching(defaultFolder, watchSubfolders: true, SortMode.DateModified);
    }

    private void OnDefaultFolderSnapshotUpdated(object? sender, FolderSnapshotEventArgs e)
    {
        _dispatch(() =>
        {
            if (_disposed || e.Kind == FolderSnapshotKind.Initial)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(_watchedDefaultFolderRoot) ||
                !string.Equals(e.RootFolder, _watchedDefaultFolderRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ApplyDefaultFolderSnapshot(e, _watchedDefaultFolderRoot);
        });
    }

    private void ApplyDefaultFolderSnapshot(FolderSnapshotEventArgs snapshot, string defaultFolder)
    {
        if (snapshot.DeletedPaths.Count > 0)
        {
            foreach (string deleted in snapshot.DeletedPaths)
            {
                _pendingDefaultFolderChanges.Remove(deleted);
            }
        }

        if (snapshot.RenamedPaths.Count > 0)
        {
            var movedPending = new List<(string NewPath, DefaultFolderChangeKind Kind)>();
            foreach (var (oldPath, newPath) in snapshot.RenamedPaths)
            {
                if (_pendingDefaultFolderChanges.Remove(oldPath, out var existingKind) &&
                    !IsPathActivelyWatched(newPath))
                {
                    movedPending.Add((newPath, existingKind));
                }
            }

            foreach (var (newPath, kind) in movedPending)
            {
                _pendingDefaultFolderChanges[newPath] = kind;
            }
        }

        var unwatchedAdded = snapshot.Added
            .Where(item => !IsPathActivelyWatched(item.FullPath))
            .ToList();
        var unwatchedModified = snapshot.Modified
            .Where(item => !IsPathActivelyWatched(item.FullPath))
            .ToList();

        var addedOrModifiedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in unwatchedAdded)
        {
            addedOrModifiedPaths.Add(item.FullPath);
            _pendingDefaultFolderChanges[item.FullPath] = DefaultFolderChangeKind.Added;
        }

        foreach (var item in unwatchedModified)
        {
            addedOrModifiedPaths.Add(item.FullPath);
            if (!_pendingDefaultFolderChanges.TryGetValue(item.FullPath, out var existing) ||
                existing != DefaultFolderChangeKind.Added)
            {
                _pendingDefaultFolderChanges[item.FullPath] = DefaultFolderChangeKind.Modified;
            }
        }

        var unwatchedRenamed = new List<ImageItem>();
        if (snapshot.RenamedPaths.Count > 0)
        {
            var itemsByPath = snapshot.Items.ToDictionary(i => i.FullPath, StringComparer.OrdinalIgnoreCase);
            foreach (string newPath in snapshot.RenamedPaths.Values)
            {
                if (!addedOrModifiedPaths.Contains(newPath) &&
                    !IsPathActivelyWatched(newPath) &&
                    itemsByPath.TryGetValue(newPath, out var renamedItem))
                {
                    unwatchedRenamed.Add(renamedItem);
                    _pendingDefaultFolderChanges.TryAdd(newPath, DefaultFolderChangeKind.Renamed);
                }
            }
        }

        if (unwatchedAdded.Count == 0 && unwatchedModified.Count == 0 && unwatchedRenamed.Count == 0)
        {
            return;
        }

        ImageItem target;
        DefaultFolderChangeKind targetKind;
        if (unwatchedAdded.Count > 0)
        {
            target = PickNewestItem(unwatchedAdded);
            targetKind = DefaultFolderChangeKind.Added;
        }
        else if (unwatchedModified.Count > 0)
        {
            target = PickNewestItem(unwatchedModified);
            targetKind = DefaultFolderChangeKind.Modified;
        }
        else
        {
            target = PickNewestItem(unwatchedRenamed);
            targetKind = DefaultFolderChangeKind.Renamed;
        }

        string folderPath = GetNormalizedDirectory(target.FullPath) ?? defaultFolder;
        string relativeFolder = Path.GetRelativePath(defaultFolder, folderPath);
        string displayRelativeFolder = relativeFolder == "."
            ? (Path.GetFileName(defaultFolder) is { Length: > 0 } rootName ? rootName : defaultFolder)
            : relativeFolder;
        string folderLeaf = Path.GetFileName(folderPath) is { Length: > 0 } leaf ? leaf : folderPath;

        int changeCount = _pendingDefaultFolderChanges.Count;
        string headline = BuildNotificationHeadline(changeCount, targetKind);

        DefaultFolderNotification = new FolderChangeNotification(
            FolderPath: folderPath,
            ImagePath: target.FullPath,
            FolderDisplayName: folderLeaf,
            RelativeFolderPath: displayRelativeFolder,
            FileName: target.FileName,
            Headline: headline,
            ChangeCount: changeCount);
    }

    private string BuildNotificationHeadline(int totalCount, DefaultFolderChangeKind latestKind)
    {
        if (totalCount <= 1)
        {
            return latestKind switch
            {
                DefaultFolderChangeKind.Added => "New image",
                DefaultFolderChangeKind.Modified => "Image updated",
                DefaultFolderChangeKind.Renamed => "Image renamed",
                _ => "Image changed"
            };
        }

        int folderCount = _pendingDefaultFolderChanges.Keys
            .Select(GetNormalizedDirectory)
            .Where(dir => !string.IsNullOrEmpty(dir))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        bool allAdded = _pendingDefaultFolderChanges.Values.All(k => k == DefaultFolderChangeKind.Added);
        string noun = allAdded ? $"{totalCount} new images" : $"{totalCount} updates";
        return folderCount > 1 ? $"{noun} • {folderCount} folders" : noun;
    }

    private bool IsPathActivelyWatched(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(_watchedFolder) || string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        string watchedRoot;
        string normalizedFull;
        try
        {
            watchedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_watchedFolder));
            normalizedFull = Path.GetFullPath(fullPath);
        }
        catch
        {
            return false;
        }

        if (_settings.WatchSubfolders)
        {
            return FileFilter.IsWithinRoot(watchedRoot, normalizedFull);
        }

        string? parentDir = GetNormalizedDirectory(normalizedFull);
        return parentDir is not null &&
               string.Equals(parentDir, watchedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetNormalizedDirectory(string fullPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(fullPath));
            return string.IsNullOrEmpty(dir) ? null : Path.TrimEndingDirectorySeparator(dir);
        }
        catch
        {
            return null;
        }
    }

    private static ImageItem PickNewestItem(IReadOnlyList<ImageItem> items) =>
        items
            .OrderBy(a => a.LastWriteTimeUtc)
            .ThenBy(a => a.RelativePath, NaturalStringComparer.Instance)
            .Last();

    private void OnWatcherSnapshotUpdated(object? sender, FolderSnapshotEventArgs e)
    {
        _dispatch(() =>
        {
            if (_disposed) return;
            if (!string.Equals(e.RootFolder, _watchedFolder, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ApplySnapshot(e);
        });
    }

    private void ApplySnapshot(FolderSnapshotEventArgs snapshot)
    {
        // Invalidate removed thumbnails and saved zoom states promptly.
        foreach (string deleted in snapshot.DeletedPaths)
        {
            _thumbnailCache.RemovePath(deleted);
            _zoomStates.Remove(deleted);
        }

        if (snapshot.RenamedPaths.Count > 0)
        {
            var renamedZooms = new List<(string NewPath, ImageZoomState State)>();
            foreach (var (oldPath, newPath) in snapshot.RenamedPaths)
            {
                _thumbnailCache.RemovePath(oldPath);
                if (_zoomStates.Remove(oldPath, out var savedZoom))
                {
                    renamedZooms.Add((newPath, savedZoom));
                }
            }

            foreach (var (newPath, savedZoom) in renamedZooms)
            {
                _zoomStates[newPath] = savedZoom;
            }
        }

        // Preserve selection across renames.
        if (_currentPath is not null && snapshot.RenamedPaths.TryGetValue(_currentPath, out string? renamedCurrent))
        {
            _currentPath = renamedCurrent;
        }

        if (_latestAddedPath is not null && snapshot.RenamedPaths.TryGetValue(_latestAddedPath, out string? renamedLatest))
        {
            _latestAddedPath = renamedLatest;
        }

        int previousIndex = _currentIndex;
        bool currentWasDeleted = _currentPath is not null &&
            snapshot.DeletedPaths.Any(p => string.Equals(p, _currentPath, StringComparison.OrdinalIgnoreCase));
        bool currentWasModified = _currentPath is not null &&
            snapshot.Modified.Any(m => string.Equals(m.FullPath, _currentPath, StringComparison.OrdinalIgnoreCase));
        bool latestWasDeleted = _latestAddedPath is not null &&
            snapshot.DeletedPaths.Any(p => string.Equals(p, _latestAddedPath, StringComparison.OrdinalIgnoreCase));

        SyncItemsCollection(snapshot.Items, snapshot.RenamedPaths);
        NotifyCollectionStateChanged();

        if (Items.Count == 0 && _browserAutoOpenedForEmptyFolder)
        {
            return;
        }

        if (Items.Count == 0)
        {
            CancelAllLoads();
            _zoomStates.Clear();
            ClearNewImageBanner();
            _currentPath = null;
            _latestAddedPath = null;
            _pendingInitialSelectPath = null;
            CurrentIndex = -1;
            PreviousImage = null;
            CurrentImage = null;
            LoadErrorMessage = null;
            _currentPixelWidth = 0;
            _currentPixelHeight = 0;
            _currentFileSize = 0;
            _currentWriteUtc = DateTime.MinValue;
            OnPropertyChanged(nameof(CurrentImageTooltip));
            return;
        }

        if (snapshot.Kind == FolderSnapshotKind.Initial)
        {
            int targetIdx = 0;
            if (!string.IsNullOrEmpty(_pendingInitialSelectPath))
            {
                int found = FindIndexByPath(_pendingInitialSelectPath);
                if (found >= 0) targetIdx = found;
                _pendingInitialSelectPath = null;
            }

            SelectIndex(targetIdx, crossFade: false, resetZoom: true);
            return;
        }

        // Update current index cleanly after sorting / additions / deletions.
        if (currentWasDeleted)
        {
            int nextIdx = Math.Clamp(previousIndex, 0, Items.Count - 1);
            if (latestWasDeleted)
            {
                ClearNewImageBanner();
                _latestAddedPath = null;
            }

            SelectIndex(nextIdx, crossFade: true, resetZoom: true);
        }
        else if (_currentPath is not null)
        {
            int newIdx = FindIndexByPath(_currentPath);
            if (newIdx >= 0)
            {
                CurrentIndex = newIdx;
                UpdateActiveFlags();
                if (currentWasModified)
                {
                    StartLoadingSlide(Items[newIdx].Item, crossFade: true, resetZoom: false, toastText: null);
                }
            }
            else
            {
                SelectIndex(Math.Clamp(previousIndex, 0, Items.Count - 1), crossFade: true, resetZoom: true);
            }
        }

        if (latestWasDeleted)
        {
            ClearNewImageBanner();
            _latestAddedPath = null;
        }

        if (snapshot.Added.Count > 0)
        {
            // Pick the newest added item by write timestamp (stable fallback: last in snapshot.Added).
            ImageItem newest = snapshot.Added
                .OrderBy(a => a.LastWriteTimeUtc)
                .ThenBy(a => a.RelativePath, NaturalStringComparer.Instance)
                .Last();

            _latestAddedPath = newest.FullPath;

            // If waiting on an empty folder, always auto-display the first image that arrives.
            if (CurrentIndex < 0 || _currentPath is null)
            {
                StartLoadingNewArrival(newest, showToast: true);
            }
            else if (_autoFollow)
            {
                ClearNewImageBanner();
                StartLoadingNewArrival(newest, showToast: true);
            }
            else
            {
                _pendingNewCount += snapshot.Added.Count;
                NewImageBannerText = _pendingNewCount == 1
                    ? "New image added  →  Jump to latest"
                    : $"{_pendingNewCount} new images added  →  Jump to latest";
                HasNewImageBanner = true;
            }
        }
    }

    private void StartLoadingNewArrival(ImageItem targetItem, bool showToast)
    {
        CancelPendingNewLoad();
        var cts = new CancellationTokenSource();
        _pendingNewLoadCts = cts;
        long reqId = ++_pendingNewRequestId;

        _ = Task.Run(async () =>
        {
            LoadedImageResult result;
            bool cancelled;
            try
            {
                result = await _imageLoader.LoadFullImageAsync(targetItem.FullPath, cts.Token).ConfigureAwait(false);
                cancelled = cts.IsCancellationRequested;
            }
            catch (OperationCanceledException)
            {
                cts.Dispose();
                return;
            }

            cts.Dispose();

            _dispatch(() =>
            {
                if (_disposed || reqId != _pendingNewRequestId || cancelled)
                {
                    return;
                }

                _pendingNewLoadCts = null;

                if (result.FileDisappeared)
                {
                    return;
                }

                int idx = FindIndexByPath(targetItem.FullPath);
                if (idx < 0)
                {
                    return;
                }

                // Cancel any older manual navigation load so the newest decoded frame wins cleanly.
                CancelActiveLoad();

                bool hadPriorImage = CurrentImage is not null;
                _currentPath = targetItem.FullPath;
                CurrentIndex = idx;
                UpdateActiveFlags();
                ActiveSlideChanged?.Invoke(this, idx);
                ApplyLoadedResult(result, crossFade: hadPriorImage, resetZoom: true, targetItem.FullPath);

                if (showToast && result.IsSuccess)
                {
                    ShowToast($"New image  •  {idx + 1} / {Items.Count}");
                }
            });
        });
    }

    private void SelectIndex(int index, bool crossFade, bool resetZoom)
    {
        if (index < 0 || index >= Items.Count) return;

        CancelPendingNewLoad();

        var itemVm = Items[index];
        _currentPath = itemVm.FullPath;
        CurrentIndex = index;
        UpdateActiveFlags();
        ActiveSlideChanged?.Invoke(this, index);

        if (_latestAddedPath is not null &&
            string.Equals(_currentPath, _latestAddedPath, StringComparison.OrdinalIgnoreCase))
        {
            ClearNewImageBanner();
        }

        StartLoadingSlide(itemVm.Item, crossFade, resetZoom, toastText: null);
    }

    private void StartLoadingSlide(ImageItem item, bool crossFade, bool resetZoom, string? toastText)
    {
        CancelActiveLoad();
        var cts = new CancellationTokenSource();
        _activeLoadCts = cts;
        long reqId = ++_loadRequestId;

        _ = Task.Run(async () =>
        {
            LoadedImageResult result;
            bool cancelled;
            try
            {
                result = await _imageLoader.LoadFullImageAsync(item.FullPath, cts.Token).ConfigureAwait(false);
                cancelled = cts.IsCancellationRequested;
            }
            catch (OperationCanceledException)
            {
                cts.Dispose();
                return;
            }

            cts.Dispose();

            _dispatch(() =>
            {
                if (_disposed || reqId != _loadRequestId || cancelled)
                {
                    return;
                }

                _activeLoadCts = null;

                if (result.FileDisappeared)
                {
                    _watcher.RequestImmediateScan();
                    return;
                }

                if (!string.Equals(_currentPath, item.FullPath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                ApplyLoadedResult(result, crossFade && CurrentImage is not null, resetZoom, item.FullPath);
                if (toastText is not null && result.IsSuccess)
                {
                    ShowToast(toastText);
                }
            });
        });
    }

    public void SaveZoomState(string? imagePath, ImageZoomState state)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return;
        }

        if (!state.IsZoomed)
        {
            _zoomStates.Remove(imagePath);
            return;
        }

        _zoomStates[imagePath] = new ImageZoomState(
            state.Scale,
            Math.Clamp(state.CenterX, 0.0, 1.0),
            Math.Clamp(state.CenterY, 0.0, 1.0));
    }

    public void ClearZoomState(string? imagePath)
    {
        if (!string.IsNullOrWhiteSpace(imagePath))
        {
            _zoomStates.Remove(imagePath);
        }
    }

    public ImageZoomState? GetSavedZoomState(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return null;
        }

        return _zoomStates.TryGetValue(imagePath, out var state) ? state : null;
    }

    private void ApplyLoadedResult(LoadedImageResult result, bool crossFade, bool resetZoom, string? imagePath)
    {
        if (result.IsSuccess && result.Image is not null)
        {
            LoadErrorMessage = null;
            _currentPixelWidth = result.PixelWidth;
            _currentPixelHeight = result.PixelHeight;
            _currentFileSize = result.FileSize;
            _currentWriteUtc = result.LastWriteTimeUtc;
            OnPropertyChanged(nameof(CurrentImageTooltip));

            ImageZoomState? restoreZoom = resetZoom && imagePath is not null
                ? GetSavedZoomState(imagePath)
                : null;

            if (crossFade && CurrentImage is not null)
            {
                PreviousImage = CurrentImage;
                CurrentImage = result.Image;
                SlideDisplayed?.Invoke(this, new SlideTransitionEventArgs(shouldCrossFade: true, resetZoom, imagePath, restoreZoom));
            }
            else
            {
                PreviousImage = null;
                CurrentImage = result.Image;
                SlideDisplayed?.Invoke(this, new SlideTransitionEventArgs(shouldCrossFade: false, resetZoom, imagePath, restoreZoom));
            }
        }
        else
        {
            PreviousImage = null;
            CurrentImage = null;
            _currentPixelWidth = 0;
            _currentPixelHeight = 0;
            LoadErrorMessage = result.ErrorMessage ?? "Unable to load image.";
            SlideDisplayed?.Invoke(this, new SlideTransitionEventArgs(shouldCrossFade: false, resetZoom: true, imagePath: null, restoreZoomState: null));
        }
    }

    private void SyncItemsCollection(IReadOnlyList<ImageItem> desired, IReadOnlyDictionary<string, string> renamedPaths)
    {
        var existingByPath = new Dictionary<string, ThumbnailItemViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var vm in Items)
        {
            existingByPath[vm.FullPath] = vm;
        }

        // Map old paths to their existing VMs so renamed items keep their view instance cleanly.
        foreach (var (oldPath, newPath) in renamedPaths)
        {
            if (existingByPath.Remove(oldPath, out var existingVm))
            {
                existingByPath[newPath] = existingVm;
            }
        }

        var desiredSet = new HashSet<string>(desired.Select(d => d.FullPath), StringComparer.OrdinalIgnoreCase);

        // Remove items no longer present.
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            var vm = Items[i];
            if (!existingByPath.ContainsValue(vm) ||
                (!desiredSet.Contains(vm.FullPath) && !renamedPaths.ContainsKey(vm.FullPath)))
            {
                vm.ReleaseThumbnail();
                Items.RemoveAt(i);
            }
        }

        // Reconcile order and update metadata in place.
        for (int targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var item = desired[targetIndex];
            if (existingByPath.TryGetValue(item.FullPath, out var vm))
            {
                vm.UpdateItem(item);
                int currentIdx = Items.IndexOf(vm);
                if (currentIdx < 0)
                {
                    Items.Insert(targetIndex, vm);
                }
                else if (currentIdx != targetIndex)
                {
                    Items.Move(currentIdx, targetIndex);
                }
            }
            else
            {
                var created = new ThumbnailItemViewModel(item, targetIndex, _thumbnailCache, _dispatch);
                Items.Insert(targetIndex, created);
                existingByPath[item.FullPath] = created;
            }

            Items[targetIndex].Index = targetIndex;
        }
    }

    private void UpdateActiveFlags()
    {
        for (int i = 0; i < Items.Count; i++)
        {
            Items[i].IsActive = i == _currentIndex;
        }
    }

    private int FindIndexByPath(string path)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            if (string.Equals(Items[i].FullPath, path, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void NotifyCollectionStateChanged()
    {
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(IsWaitingForImages));
        OnPropertyChanged(nameof(CanNavigate));
        OnPropertyChanged(nameof(CounterText));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        PrevCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
        FirstCommand.RaiseCanExecuteChanged();
        LastCommand.RaiseCanExecuteChanged();
    }

    private void ClearNewImageBanner()
    {
        _pendingNewCount = 0;
        HasNewImageBanner = false;
        NewImageBannerText = string.Empty;
    }

    private void ShowToast(string text)
    {
        int seq = ++_toastSequence;
        ToastText = text;
        HasToast = true;
        ToastTriggered?.Invoke(this, text);

        _ = Task.Run(async () =>
        {
            await Task.Delay(2200).ConfigureAwait(false);
            _dispatch(() =>
            {
                if (!_disposed && _toastSequence == seq)
                {
                    HasToast = false;
                }
            });
        });
    }

    private void SaveSettings() => _settingsService.Save(_settings);

    private void CancelActiveLoad()
    {
        var cts = _activeLoadCts;
        _activeLoadCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private void CancelPendingNewLoad()
    {
        var cts = _pendingNewLoadCts;
        _pendingNewLoadCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private void CancelAllLoads()
    {
        CancelActiveLoad();
        CancelPendingNewLoad();
    }

    private void ReleaseAllItemThumbnails()
    {
        foreach (var item in Items)
        {
            item.ReleaseThumbnail();
        }
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB";
        double mb = kb / 1024.0;
        return $"{mb:0.#} MB";
    }

    private static void DefaultDispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watcher.SnapshotUpdated -= OnWatcherSnapshotUpdated;
        _defaultFolderWatcher.SnapshotUpdated -= OnDefaultFolderSnapshotUpdated;
        CancelAllLoads();
        CancelBrowserScan();
        ReleaseAllItemThumbnails();
        ReleaseAllBrowserPreviews();
        _watcher.Dispose();
        _defaultFolderWatcher.Dispose();
        _thumbnailCache.Dispose();
    }
}
