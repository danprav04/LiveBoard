using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LiveBoard.Models;
using LiveBoard.Services;
using LiveBoard.ViewModels;
using Microsoft.Win32;

namespace LiveBoard;

public partial class MainWindow : Window
{
    private const double MinZoom = 1.0;
    private const double MaxZoom = 12.0;
    private const double ZoomStepFactor = 1.18;
    private const double EdgeZoneWidth = 125.0;
    private static readonly TimeSpan HudIdleDelay = TimeSpan.FromMilliseconds(1500);

    private readonly MainViewModel _viewModel;
    private readonly DispatcherTimer _idleTimer;
    private readonly DispatcherTimer _browserRefreshTimer;
    private readonly Dictionary<FrameworkElement, ThumbnailItemViewModel> _realizedThumbnails = new();
    private readonly Dictionary<FrameworkElement, FolderBrowserItemViewModel> _realizedBrowserPreviews = new();

    private Point _lastPointerPos = new(-100, -100);
    private bool _isPointerOverChrome;
    private bool _isHudVisible;
    private bool _isLeftEdgeActive;
    private bool _isRightEdgeActive;
    private bool _isPanning;
    private Point _panStartPoint;
    private Point _panStartTranslate;
    private long _fadeSequence;
    private long _notificationAnimSequence;
    private bool _suppressFilmstripSelection;
    private string? _displayedImagePath;

    private WindowState _restoreWindowState = WindowState.Normal;
    private WindowStyle _restoreWindowStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode _restoreResizeMode = ResizeMode.CanResize;
    private Rect _restoreBounds;
    private bool _isFullscreenApplied;

    public MainWindow(MainViewModel viewModel, AppSettings initialSettings)
    {
        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();
        ApplyInitialWindowBounds(initialSettings);

        _idleTimer = new DispatcherTimer { Interval = HudIdleDelay };
        _idleTimer.Tick += OnIdleTimerTick;

        _browserRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _browserRefreshTimer.Tick += (_, _) => _viewModel.RefreshBrowserSilentlyIfOpen();

        SourceInitialized += (_, _) => NativeMethods.SetWindowDarkTitleBar(this, _viewModel.IsDarkTheme);
        Loaded += (_, _) => RevealHudTemporarily();

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.SlideDisplayed += OnSlideDisplayed;
        _viewModel.ThemeChanged += OnThemeChanged;
        _viewModel.ZoomResetRequested += (_, _) => ResetZoom();
        _viewModel.ActiveSlideChanged += OnActiveSlideChanged;
    }

    private void ApplyInitialWindowBounds(AppSettings settings)
    {
        Width = settings.WindowWidth;
        Height = settings.WindowHeight;

        if (settings.WindowLeft.HasValue && settings.WindowTop.HasValue)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = settings.WindowLeft.Value;
            Top = settings.WindowTop.Value;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (settings.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsFullscreen))
        {
            ApplyFullscreen(_viewModel.IsFullscreen);
        }
        else if (e.PropertyName == nameof(MainViewModel.HasToast))
        {
            AnimateToast(_viewModel.HasToast);
        }
        else if (e.PropertyName == nameof(MainViewModel.HasDefaultFolderNotification))
        {
            AnimateDefaultFolderNotification(_viewModel.HasDefaultFolderNotification);
        }
        else if (e.PropertyName == nameof(MainViewModel.CanNavigate))
        {
            UpdateEdgeArrowsVisibility();
        }
        else if (e.PropertyName == nameof(MainViewModel.IsFilmstripVisible) && _viewModel.IsFilmstripVisible)
        {
            ScrollActiveThumbnailIntoView();
        }
        else if (e.PropertyName == nameof(MainViewModel.HasFolder) && _viewModel.HasFolder)
        {
            RevealHudTemporarily();
        }
        else if (e.PropertyName == nameof(MainViewModel.CurrentImage) && _viewModel.CurrentImage is null)
        {
            _displayedImagePath = null;
            ApplyZoomState(null);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsSettingsOpen))
        {
            if (_viewModel.IsSettingsOpen)
            {
                _idleTimer.Stop();
                Cursor = Cursors.Arrow;
            }
            else if (_viewModel.HasFolder && !_viewModel.IsFolderBrowserOpen)
            {
                RevealHudTemporarily();
            }
        }
        else if (e.PropertyName == nameof(MainViewModel.IsFolderBrowserOpen))
        {
            if (_viewModel.IsFolderBrowserOpen)
            {
                _idleTimer.Stop();
                SetHudVisible(false);
                Cursor = Cursors.Arrow;
                _browserRefreshTimer.Start();
            }
            else
            {
                _browserRefreshTimer.Stop();
                if (_viewModel.HasFolder)
                {
                    RevealHudTemporarily();
                }
            }
        }
    }

    private void OnThemeChanged(object? sender, ThemeMode theme)
    {
        App.ApplyThemeResources(theme);
        NativeMethods.SetWindowDarkTitleBar(this, theme == ThemeMode.Dark);
    }

    private void OnSlideDisplayed(object? sender, SlideTransitionEventArgs e)
    {
        if (e.ResetZoom)
        {
            ApplyZoomState(e.RestoreZoomState);
        }

        _displayedImagePath = e.ImagePath;

        long seq = ++_fadeSequence;
        CurrImageLayer.BeginAnimation(OpacityProperty, null);

        if (!e.ShouldCrossFade || _viewModel.PreviousImage is null)
        {
            CurrImageLayer.Opacity = 1.0;
            _viewModel.CompleteTransition();
            return;
        }

        CurrImageLayer.Opacity = 0.0;
        var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        fade.Completed += (_, _) =>
        {
            if (seq == _fadeSequence)
            {
                _viewModel.CompleteTransition();
            }
        };

        CurrImageLayer.BeginAnimation(OpacityProperty, fade);
    }

    private void OnActiveSlideChanged(object? sender, int index)
    {
        _suppressFilmstripSelection = true;
        try
        {
            FilmstripListBox.SelectedIndex = index;
        }
        finally
        {
            _suppressFilmstripSelection = false;
        }

        if (_viewModel.IsFilmstripVisible)
        {
            ScrollActiveThumbnailIntoView();
        }
    }

    private void ScrollActiveThumbnailIntoView()
    {
        if (_viewModel.CurrentItem is not { } item) return;
        Dispatcher.BeginInvoke(() =>
        {
            FilmstripListBox.ScrollIntoView(item);
        }, DispatcherPriority.Loaded);
    }

    private void ApplyFullscreen(bool enable)
    {
        if (enable == _isFullscreenApplied) return;
        _isFullscreenApplied = enable;

        if (enable)
        {
            _restoreWindowState = WindowState;
            _restoreWindowStyle = WindowStyle;
            _restoreResizeMode = ResizeMode;
            _restoreBounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            // Transitioning through Normal ensures Windows covers the taskbar cleanly.
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = _restoreWindowStyle;
            ResizeMode = _restoreResizeMode;
            WindowState = WindowState.Normal;
            if (_restoreBounds.Width >= 480 && _restoreBounds.Height >= 360)
            {
                Left = _restoreBounds.Left;
                Top = _restoreBounds.Top;
                Width = _restoreBounds.Width;
                Height = _restoreBounds.Height;
            }

            if (_restoreWindowState == WindowState.Maximized)
            {
                WindowState = WindowState.Maximized;
            }

            Cursor = Cursors.Arrow;
            NativeMethods.SetWindowDarkTitleBar(this, _viewModel.IsDarkTheme);
        }
    }

    #region Auto-Hiding HUD & Edge Arrows

    private void OnWindowPreviewMouseMove(object sender, MouseEventArgs e)
    {
        Point pos = e.GetPosition(RootGrid);
        bool movedEnough = Math.Abs(pos.X - _lastPointerPos.X) >= 2.0 || Math.Abs(pos.Y - _lastPointerPos.Y) >= 2.0;
        if (!movedEnough)
        {
            return;
        }

        _lastPointerPos = pos;

        if (Cursor != Cursors.Arrow)
        {
            Cursor = Cursors.Arrow;
        }

        RevealHudTemporarily();
        UpdateEdgeZones(pos);
    }

    private void OnWindowMouseLeave(object sender, MouseEventArgs e)
    {
        _isLeftEdgeActive = false;
        _isRightEdgeActive = false;
        UpdateEdgeArrowsVisibility();

        if (!_isPointerOverChrome)
        {
            _idleTimer.Stop();
            SetHudVisible(false);
        }
    }

    private void OnChromeMouseEnter(object sender, MouseEventArgs e)
    {
        _isPointerOverChrome = true;
        _idleTimer.Stop();
        SetHudVisible(true);
    }

    private void OnChromeMouseLeave(object sender, MouseEventArgs e)
    {
        _isPointerOverChrome = false;
        _idleTimer.Stop();
        _idleTimer.Start();
    }

    private void RevealHudTemporarily()
    {
        if (!_viewModel.HasFolder || _viewModel.IsFolderBrowserOpen)
        {
            SetHudVisible(false);
            return;
        }

        SetHudVisible(true);
        _idleTimer.Stop();
        if (!_isPointerOverChrome)
        {
            _idleTimer.Start();
        }
    }

    private void OnIdleTimerTick(object? sender, EventArgs e)
    {
        _idleTimer.Stop();
        if (_isPointerOverChrome)
        {
            return;
        }

        SetHudVisible(false);
        _isLeftEdgeActive = false;
        _isRightEdgeActive = false;
        UpdateEdgeArrowsVisibility();

        if (_viewModel.IsFullscreen && !_viewModel.ShowWelcomeState)
        {
            Cursor = Cursors.None;
        }
    }

    private void SetHudVisible(bool visible)
    {
        if (visible && !_viewModel.HasFolder)
        {
            visible = false;
        }

        if (_isHudVisible == visible)
        {
            return;
        }

        _isHudVisible = visible;
        HudBar.IsHitTestVisible = visible;

        var duration = TimeSpan.FromMilliseconds(visible ? 140 : 240);
        var ease = new CubicEase { EasingMode = visible ? EasingMode.EaseOut : EasingMode.EaseIn };

        HudBar.BeginAnimation(OpacityProperty, new DoubleAnimation(visible ? 1.0 : 0.0, duration)
        {
            EasingFunction = ease
        });
        HudTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(visible ? 0.0 : 6.0, duration)
        {
            EasingFunction = ease
        });
    }

    private void UpdateEdgeZones(Point pos)
    {
        double w = RootGrid.ActualWidth;
        double h = RootGrid.ActualHeight;
        bool inVerticalBand = pos.Y > 60 && pos.Y < h - 120;

        bool left = _viewModel.CanNavigate && inVerticalBand && pos.X >= 0 && pos.X <= EdgeZoneWidth;
        bool right = _viewModel.CanNavigate && inVerticalBand && pos.X >= w - EdgeZoneWidth && pos.X <= w;

        if (left != _isLeftEdgeActive || right != _isRightEdgeActive)
        {
            _isLeftEdgeActive = left;
            _isRightEdgeActive = right;
            UpdateEdgeArrowsVisibility();
        }
    }

    private void UpdateEdgeArrowsVisibility()
    {
        AnimateEdgeButton(EdgePrevButton, _isLeftEdgeActive && _viewModel.CanNavigate);
        AnimateEdgeButton(EdgeNextButton, _isRightEdgeActive && _viewModel.CanNavigate);
    }

    private static void AnimateEdgeButton(Button button, bool show)
    {
        button.IsHitTestVisible = show;
        var anim = new DoubleAnimation(show ? 1.0 : 0.0, TimeSpan.FromMilliseconds(show ? 130 : 220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        button.BeginAnimation(OpacityProperty, anim);
    }

    private void AnimateToast(bool show)
    {
        var duration = TimeSpan.FromMilliseconds(show ? 150 : 260);
        var ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };

        ToastPill.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1.0 : 0.0, duration)
        {
            EasingFunction = ease
        });
        ToastTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(show ? 0.0 : -8.0, duration)
        {
            EasingFunction = ease
        });
    }

    private void AnimateDefaultFolderNotification(bool show)
    {
        long seq = ++_notificationAnimSequence;

        if (show)
        {
            DefaultFolderNotificationCard.Visibility = Visibility.Visible;
            DefaultFolderNotificationCard.IsHitTestVisible = true;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(180);

            DefaultFolderNotificationCard.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, duration)
            {
                EasingFunction = ease
            });
            DefaultFolderNotificationTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, duration)
            {
                EasingFunction = ease
            });
            return;
        }

        DefaultFolderNotificationCard.IsHitTestVisible = false;
        var hideEase = new CubicEase { EasingMode = EasingMode.EaseIn };
        var hideDuration = TimeSpan.FromMilliseconds(150);

        var fadeOut = new DoubleAnimation(0.0, hideDuration)
        {
            EasingFunction = hideEase
        };
        fadeOut.Completed += (_, _) =>
        {
            if (seq == _notificationAnimSequence && !_viewModel.HasDefaultFolderNotification)
            {
                DefaultFolderNotificationCard.Visibility = Visibility.Collapsed;
            }
        };

        DefaultFolderNotificationCard.BeginAnimation(OpacityProperty, fadeOut);
        DefaultFolderNotificationTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10.0, hideDuration)
        {
            EasingFunction = hideEase
        });
    }

    #endregion

    #region Keyboard & Mouse Input

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Settings modal shortcuts: Esc closes, Ctrl+, toggles.
        if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _viewModel.IsSettingsOpen = !_viewModel.IsSettingsOpen;
            e.Handled = true;
            return;
        }

        // Alt+Home jumps directly to the default folder from anywhere.
        if (e.Key == Key.System && e.SystemKey == Key.Home && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            if (_viewModel.IsFolderBrowserOpen && !_viewModel.IsSettingsOpen)
            {
                if (_viewModel.CanBrowserJumpToDefault)
                {
                    _viewModel.BrowserGoToDefaultCommand.Execute(null);
                }
            }
            else
            {
                _viewModel.GoToDefaultFolder();
            }

            e.Handled = true;
            return;
        }

        if (_viewModel.IsSettingsOpen)
        {
            if (e.Key == Key.Escape)
            {
                _viewModel.IsSettingsOpen = false;
                e.Handled = true;
            }

            return;
        }

        if (_viewModel.IsFolderBrowserOpen)
        {
            if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
            {
                OpenFolderDialog();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                if (!string.IsNullOrEmpty(_viewModel.BrowserSearchText))
                {
                    _viewModel.BrowserSearchText = string.Empty;
                    e.Handled = true;
                }
                else if (_viewModel.HasFolder)
                {
                    _viewModel.IsFolderBrowserOpen = false;
                    e.Handled = true;
                }
            }

            return;
        }

        // Ctrl+O or bare O opens folder dialog.
        if (e.Key == Key.O && (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == ModifierKeys.None))
        {
            OpenFolderDialog();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
            case Key.PageUp:
                _viewModel.GoPrevious();
                e.Handled = true;
                break;

            case Key.Right:
            case Key.PageDown:
                _viewModel.GoNext();
                e.Handled = true;
                break;

            case Key.Home:
                _viewModel.GoFirst();
                e.Handled = true;
                break;

            case Key.End:
                _viewModel.GoLast();
                e.Handled = true;
                break;

            case Key.A:
                _viewModel.AutoFollow = !_viewModel.AutoFollow;
                e.Handled = true;
                break;

            case Key.L:
                _viewModel.ToggleTheme();
                e.Handled = true;
                break;

            case Key.P:
                _viewModel.AlwaysOnTop = !_viewModel.AlwaysOnTop;
                e.Handled = true;
                break;

            case Key.T:
                _viewModel.IsFilmstripVisible = !_viewModel.IsFilmstripVisible;
                e.Handled = true;
                break;

            case Key.B:
                _viewModel.OpenFolderBrowserSmart();
                e.Handled = true;
                break;

            case Key.H:
                _viewModel.GoToDefaultFolder();
                e.Handled = true;
                break;

            case Key.S:
                _viewModel.ToggleSortMode();
                e.Handled = true;
                break;

            case Key.F:
            case Key.F11:
                _viewModel.IsFullscreen = !_viewModel.IsFullscreen;
                e.Handled = true;
                break;

            case Key.Escape:
                if (_viewModel.IsFullscreen)
                {
                    _viewModel.IsFullscreen = false;
                    e.Handled = true;
                }
                break;

            case Key.D0:
            case Key.NumPad0:
                ResetZoom();
                e.Handled = true;
                break;

            case Key.OemPlus:
            case Key.Add:
                ZoomAtViewportCenter(ZoomStepFactor);
                e.Handled = true;
                break;

            case Key.OemMinus:
            case Key.Subtract:
                ZoomAtViewportCenter(1.0 / ZoomStepFactor);
                e.Handled = true;
                break;
        }
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1)
        {
            _viewModel.GoPrevious();
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.XButton2)
        {
            _viewModel.GoNext();
            e.Handled = true;
        }
    }

    #endregion

    #region Zoom & Pan

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ZoomScale.ScaleX > 1.0)
        {
            ClampPan();
        }
    }

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_viewModel.HasImages || _viewModel.CurrentImage is null)
        {
            return;
        }

        double factor = e.Delta > 0 ? ZoomStepFactor : 1.0 / ZoomStepFactor;
        Point cursor = e.GetPosition(ViewportHost);
        ZoomAtPoint(cursor, factor);
        e.Handled = true;
    }

    private void ZoomAtViewportCenter(double factor)
    {
        if (!_viewModel.HasImages || _viewModel.CurrentImage is null)
        {
            return;
        }

        Point center = new(ViewportHost.ActualWidth / 2.0, ViewportHost.ActualHeight / 2.0);
        ZoomAtPoint(center, factor);
    }

    private void ZoomAtPoint(Point viewportPoint, double factor)
    {
        double oldScale = ZoomScale.ScaleX;
        double newScale = Math.Clamp(oldScale * factor, MinZoom, MaxZoom);

        if (newScale <= 1.02)
        {
            ResetZoom();
            return;
        }

        double contentX = (viewportPoint.X - ZoomTranslate.X) / oldScale;
        double contentY = (viewportPoint.Y - ZoomTranslate.Y) / oldScale;

        ZoomScale.ScaleX = newScale;
        ZoomScale.ScaleY = newScale;
        ZoomTranslate.X = viewportPoint.X - contentX * newScale;
        ZoomTranslate.Y = viewportPoint.Y - contentY * newScale;

        ClampPan();
        _viewModel.ZoomPercent = (int)Math.Round(newScale * 100.0);
        SaveCurrentZoomState();
    }

    private void ClampPan()
    {
        double hostW = ViewportHost.ActualWidth;
        double hostH = ViewportHost.ActualHeight;
        double scale = ZoomScale.ScaleX;

        if (scale <= 1.0 || hostW <= 0 || hostH <= 0)
        {
            ZoomTranslate.X = 0;
            ZoomTranslate.Y = 0;
            return;
        }

        double minX = hostW - hostW * scale;
        double minY = hostH - hostH * scale;
        ZoomTranslate.X = Math.Clamp(ZoomTranslate.X, minX, 0);
        ZoomTranslate.Y = Math.Clamp(ZoomTranslate.Y, minY, 0);
    }

    private void ResetZoom()
    {
        _viewModel.ClearZoomState(_displayedImagePath);
        ApplyZoomState(null);
    }

    private void ApplyZoomState(ImageZoomState? state)
    {
        _isPanning = false;
        if (ViewportHost.IsMouseCaptured)
        {
            ViewportHost.ReleaseMouseCapture();
        }

        if (state is { IsZoomed: true } zoom)
        {
            double scale = Math.Clamp(zoom.Scale, MinZoom, MaxZoom);
            var clampedZoom = new ImageZoomState(scale, zoom.CenterX, zoom.CenterY);
            var (tx, ty) = clampedZoom.ComputeTranslate(ViewportHost.ActualWidth, ViewportHost.ActualHeight);

            ZoomScale.ScaleX = scale;
            ZoomScale.ScaleY = scale;
            ZoomTranslate.X = tx;
            ZoomTranslate.Y = ty;
            _viewModel.ZoomPercent = (int)Math.Round(scale * 100.0);
        }
        else
        {
            ZoomScale.ScaleX = 1.0;
            ZoomScale.ScaleY = 1.0;
            ZoomTranslate.X = 0.0;
            ZoomTranslate.Y = 0.0;
            _viewModel.ZoomPercent = 100;
        }

        if (Cursor == Cursors.SizeAll)
        {
            Cursor = Cursors.Arrow;
        }
    }

    private void SaveCurrentZoomState()
    {
        if (string.IsNullOrEmpty(_displayedImagePath))
        {
            return;
        }

        var state = ImageZoomState.Capture(
            ZoomScale.ScaleX,
            ZoomTranslate.X,
            ZoomTranslate.Y,
            ViewportHost.ActualWidth,
            ViewportHost.ActualHeight);

        if (state.HasValue)
        {
            _viewModel.SaveZoomState(_displayedImagePath, state.Value);
        }
        else
        {
            _viewModel.ClearZoomState(_displayedImagePath);
        }
    }

    private void OnViewportMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ResetZoom();
            e.Handled = true;
            return;
        }

        if (ZoomScale.ScaleX > 1.01 && _viewModel.CurrentImage is not null)
        {
            _isPanning = true;
            _panStartPoint = e.GetPosition(ViewportHost);
            _panStartTranslate = new Point(ZoomTranslate.X, ZoomTranslate.Y);
            ViewportHost.CaptureMouse();
            Cursor = Cursors.SizeAll;
            e.Handled = true;
        }
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPanning) return;

        Point current = e.GetPosition(ViewportHost);
        ZoomTranslate.X = _panStartTranslate.X + (current.X - _panStartPoint.X);
        ZoomTranslate.Y = _panStartTranslate.Y + (current.Y - _panStartPoint.Y);
        ClampPan();
        SaveCurrentZoomState();
    }

    private void OnViewportMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning) return;
        _isPanning = false;
        ViewportHost.ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
    }

    private void OnViewportLostMouseCapture(object sender, MouseEventArgs e)
    {
        _isPanning = false;
        if (Cursor == Cursors.SizeAll)
        {
            Cursor = Cursors.Arrow;
        }
    }

    #endregion

    #region Folder Selection & Drag-and-Drop

    private void OnOpenFolderClick(object sender, RoutedEventArgs e) => OpenFolderDialog();

    private void OpenFolderDialog()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select a folder to watch with LiveBoard",
            Multiselect = false
        };

        string? initialDir = _viewModel.GetPickerInitialDirectory();
        if (!string.IsNullOrWhiteSpace(initialDir))
        {
            dialog.InitialDirectory = initialDir;
        }

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            _viewModel.OpenFolder(dialog.FolderName);
            RevealHudTemporarily();
        }
    }

    private void OnBrowseDefaultFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select default folder for LiveBoard",
            Multiselect = false
        };

        string? initialDir = _viewModel.GetPickerInitialDirectory();
        if (!string.IsNullOrWhiteSpace(initialDir))
        {
            dialog.InitialDirectory = initialDir;
        }

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            _viewModel.DefaultFolder = dialog.FolderName;
        }
    }

    private void OnSettingsBackdropMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, SettingsOverlay))
        {
            _viewModel.IsSettingsOpen = false;
            e.Handled = true;
        }
    }

    private static bool CanAcceptDrop(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return false;

        string first = paths[0];
        return Directory.Exists(first) || (File.Exists(first) && FileFilter.IsSupportedExtension(first));
    }

    private void OnWindowDragEnter(object sender, DragEventArgs e)
    {
        if (CanAcceptDrop(e))
        {
            e.Effects = DragDropEffects.Link;
            DropOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            e.Effects = DragDropEffects.None;
            DropOverlay.Visibility = Visibility.Collapsed;
        }

        e.Handled = true;
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        e.Effects = CanAcceptDrop(e) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDragLeave(object sender, DragEventArgs e)
    {
        Point p = e.GetPosition(RootGrid);
        if (p.X <= 0 || p.Y <= 0 || p.X >= RootGrid.ActualWidth || p.Y >= RootGrid.ActualHeight)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            if (_viewModel.TryOpenPath(paths[0]))
            {
                RevealHudTemporarily();
            }
        }

        e.Handled = true;
    }

    #endregion

    #region Virtualized Filmstrip Handlers

    private void OnFilmstripSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilmstripSelection) return;
        if (FilmstripListBox.SelectedItem is ThumbnailItemViewModel vm)
        {
            _viewModel.SelectItem(vm);
        }
    }

    private void OnFilmstripPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var scrollViewer = FindDescendant<ScrollViewer>(FilmstripListBox);
        if (scrollViewer is null) return;

        scrollViewer.ScrollToHorizontalOffset(scrollViewer.HorizontalOffset - e.Delta * 0.75);
        e.Handled = true;
    }

    private void OnThumbnailContainerLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement el && el.DataContext is ThumbnailItemViewModel vm)
        {
            BindThumbnailContainer(el, vm);
        }
    }

    private void OnThumbnailContainerUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement el && _realizedThumbnails.Remove(el, out var prev))
        {
            prev.ReleaseThumbnail();
        }
    }

    private void OnThumbnailContainerDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement el) return;

        if (_realizedThumbnails.Remove(el, out var prev))
        {
            prev.ReleaseThumbnail();
        }

        if (e.NewValue is ThumbnailItemViewModel next && el.IsLoaded)
        {
            BindThumbnailContainer(el, next);
        }
    }

    private void BindThumbnailContainer(FrameworkElement el, ThumbnailItemViewModel vm)
    {
        if (_realizedThumbnails.TryGetValue(el, out var existing) && !ReferenceEquals(existing, vm))
        {
            existing.ReleaseThumbnail();
        }

        _realizedThumbnails[el] = vm;
        vm.RequestLoad();
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindDescendant<T>(child);
            if (nested is not null) return nested;
        }

        return null;
    }

    #endregion

    private void OnBrowserChooseOtherFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder to browse in LiveBoard",
            Multiselect = false
        };

        string? initialDir = _viewModel.BrowserFolder ?? _viewModel.GetPickerInitialDirectory();
        if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
        {
            dialog.InitialDirectory = initialDir;
        }

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            _viewModel.BrowseFolder(dialog.FolderName);
        }
    }

    private void OnBrowserSetAsDefaultClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_viewModel.BrowserFolder))
        {
            _viewModel.DefaultFolder = _viewModel.BrowserFolder;
        }
    }

    private void OnBrowserFolderCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement el && el.DataContext is FolderBrowserItemViewModel item)
        {
            _viewModel.SelectBrowserFolder(item);
        }
    }

    private void OnBrowserPreviewLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement el && el.DataContext is FolderBrowserItemViewModel vm)
        {
            BindBrowserPreview(el, vm);
        }
    }

    private void OnBrowserPreviewUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement el && _realizedBrowserPreviews.Remove(el, out var prev))
        {
            prev.ReleasePreview();
        }
    }

    private void OnBrowserPreviewDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement el) return;
        if (_realizedBrowserPreviews.Remove(el, out var prev))
        {
            prev.ReleasePreview();
        }

        if (e.NewValue is FolderBrowserItemViewModel next && el.IsLoaded)
        {
            BindBrowserPreview(el, next);
        }
    }

    private void BindBrowserPreview(FrameworkElement el, FolderBrowserItemViewModel vm)
    {
        if (_realizedBrowserPreviews.TryGetValue(el, out var existing) && !ReferenceEquals(existing, vm))
        {
            existing.ReleasePreview();
        }

        _realizedBrowserPreviews[el] = vm;
        vm.RequestPreviewLoad();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        _idleTimer.Stop();
        _browserRefreshTimer.Stop();

        if (_isFullscreenApplied)
        {
            _viewModel.UpdateWindowBounds(
                _restoreBounds.Left,
                _restoreBounds.Top,
                _restoreBounds.Width,
                _restoreBounds.Height,
                _restoreWindowState == WindowState.Maximized);
            return;
        }

        bool isMax = WindowState == WindowState.Maximized;
        Rect bounds = isMax ? RestoreBounds : new Rect(Left, Top, Width, Height);
        _viewModel.UpdateWindowBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height, isMax);
    }
}
