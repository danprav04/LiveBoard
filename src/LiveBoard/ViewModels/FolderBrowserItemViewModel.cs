using System.Windows.Media.Imaging;
using LiveBoard.Models;
using LiveBoard.Services;

namespace LiveBoard.ViewModels;

public sealed class FolderBrowserItemViewModel : ObservableObject
{
    private readonly ThumbnailCache _cache;
    private readonly Action<Action> _dispatch;
    private CancellationTokenSource? _loadCts;
    private BitmapSource? _previewThumbnail;
    private bool _isCurrent;

    public FolderBrowserItemViewModel(
        FolderEntry entry,
        bool isCurrent,
        ThumbnailCache cache,
        Action<Action> dispatch)
    {
        Entry = entry;
        _isCurrent = isCurrent;
        _cache = cache;
        _dispatch = dispatch;
    }

    public FolderEntry Entry { get; }

    public string FullPath => Entry.FullPath;
    public string Name => Entry.Name;
    public string BadgeText => Entry.BadgeText;
    public bool HasPreviewSource => Entry.PreviewImage is not null;
    public bool HasDirectImages => Entry.HasDirectImages;
    public bool IsNavigationOnly => Entry.IsNavigationOnly;

    public string LastActivityLabel => FormatRelativeTime(Entry.LastActivityUtc);
    public string TooltipText =>
        $"{BidiText.FormatSegment(Entry.Name)}  •  {Entry.BadgeText}  •  Updated {Entry.LastActivityUtc.ToLocalTime():g}";

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    public BitmapSource? PreviewThumbnail
    {
        get => _previewThumbnail;
        private set => SetProperty(ref _previewThumbnail, value);
    }

    public void RequestPreviewLoad()
    {
        if (Entry.PreviewImage is not { } preview)
        {
            return;
        }

        var key = preview.ToThumbnailKey();
        if (_cache.TryGetCached(key, out var cached) && cached is not null)
        {
            PreviewThumbnail = cached;
            return;
        }

        if (_loadCts is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _loadCts = cts;

        _ = Task.Run(async () =>
        {
            BitmapSource? loaded = null;
            bool cancelled = false;
            try
            {
                loaded = await _cache.GetOrLoadAsync(key, cts.Token).ConfigureAwait(false);
                cancelled = cts.IsCancellationRequested;
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch
            {
                cancelled = cts.IsCancellationRequested;
            }
            finally
            {
                cts.Dispose();
            }

            _dispatch(() =>
            {
                if (!ReferenceEquals(_loadCts, cts))
                {
                    return;
                }

                _loadCts = null;
                if (loaded is not null && !cancelled)
                {
                    PreviewThumbnail = loaded;
                }
            });
        });
    }

    public void ReleasePreview()
    {
        var cts = _loadCts;
        _loadCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }

        PreviewThumbnail = null;
    }

    private static string FormatRelativeTime(DateTime utcTime)
    {
        if (utcTime <= DateTime.MinValue.AddDays(1))
        {
            return string.Empty;
        }

        var local = utcTime.ToLocalTime();
        var delta = DateTime.Now - local;
        if (delta.TotalMinutes < 1) return "Just now";
        if (delta.TotalMinutes < 60) return $"{(int)delta.TotalMinutes}m ago";
        if (delta.TotalHours < 24 && local.Date == DateTime.Today) return $"{(int)delta.TotalHours}h ago";
        if (local.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
        if (delta.TotalDays < 7) return local.ToString("ddd");
        return local.Year == DateTime.Now.Year
            ? local.ToString("MMM d")
            : local.ToString("MMM d, yyyy");
    }
}
