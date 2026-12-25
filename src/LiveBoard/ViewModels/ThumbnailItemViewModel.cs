using System.Windows.Media.Imaging;
using LiveBoard.Models;
using LiveBoard.Services;

namespace LiveBoard.ViewModels;

public sealed class ThumbnailItemViewModel : ObservableObject
{
    private readonly ThumbnailCache _cache;
    private readonly Action<Action> _dispatch;
    private CancellationTokenSource? _loadCts;
    private ImageItem _item;
    private BitmapSource? _thumbnail;
    private int _index;
    private bool _isActive;

    public ThumbnailItemViewModel(
        ImageItem item,
        int index,
        ThumbnailCache cache,
        Action<Action> dispatch)
    {
        _item = item;
        _index = index;
        _cache = cache;
        _dispatch = dispatch;
    }

    public ImageItem Item
    {
        get => _item;
        private set => SetProperty(ref _item, value);
    }

    public string FullPath => _item.FullPath;
    public string FileName => _item.FileName;
    public string RelativePath => _item.RelativePath;

    public int DisplayIndex => _index + 1;

    public int Index
    {
        get => _index;
        set
        {
            if (SetProperty(ref _index, value))
            {
                OnPropertyChanged(nameof(DisplayIndex));
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public BitmapSource? Thumbnail
    {
        get => _thumbnail;
        private set => SetProperty(ref _thumbnail, value);
    }

    public void UpdateItem(ImageItem updated)
    {
        bool changedStamp = !_item.HasSameStamp(updated);
        bool renamed = !string.Equals(_item.FullPath, updated.FullPath, StringComparison.OrdinalIgnoreCase);

        Item = updated;
        if (renamed)
        {
            OnPropertyChanged(nameof(FullPath));
            OnPropertyChanged(nameof(FileName));
            OnPropertyChanged(nameof(RelativePath));
        }

        if (changedStamp)
        {
            CancelPendingLoad();
            if (_thumbnail is not null)
            {
                // Keep old thumbnail visible until refreshed if currently realized.
                RequestLoad();
            }
        }
    }

    public void RequestLoad()
    {
        var key = _item.ToThumbnailKey();
        if (_cache.TryGetCached(key, out var cached) && cached is not null)
        {
            Thumbnail = cached;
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
                    Thumbnail = loaded;
                }
            });
        });
    }

    public void CancelPendingLoad()
    {
        var cts = _loadCts;
        _loadCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    public void ReleaseThumbnail()
    {
        CancelPendingLoad();
        Thumbnail = null;
    }
}
